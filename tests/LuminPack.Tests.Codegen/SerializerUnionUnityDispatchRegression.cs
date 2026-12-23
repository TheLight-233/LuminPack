extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>Checks Unity type-pattern dispatch for sealed Union cases and exact fallbacks for open cases.</summary>
internal static class SerializerUnionUnityDispatchRegression
{
    private const string Source = """
        using System;
        using LuminPack;
        using LuminPack.Attribute;

        [LuminPackable]
        [LuminPackUnion(1, typeof(SealedCase))]
        [LuminPackUnion(2, typeof(OpenCase))]
        [LuminPackUnion(3, typeof(OpenDerived))]
        [LuminPackUnion(4, typeof(TextCase))]
        public abstract partial class Root { }
        [LuminPackable] public sealed partial class SealedCase : Root { public int Value; }
        [LuminPackable] public partial class OpenCase : Root { public int Value; }
        [LuminPackable] public sealed partial class OpenDerived : OpenCase { public int Extra; }
        [LuminPackable] public sealed partial class TextCase : Root { public string Text = ""; }
        public sealed class UnknownOpen : OpenCase { }

        [LuminPackable]
        [LuminPackUnion(1, typeof(HiddenCase))]
        public abstract partial class HiddenRoot
        {
            public new Type GetType() => typeof(HiddenRoot);
        }
        [LuminPackable] public sealed partial class HiddenCase : HiddenRoot { public int Value; }

        public static class Entry
        {
            public static void Check()
            {
                Root[] roots =
                {
                    new SealedCase { Value = 11 },
                    new OpenCase { Value = 12 },
                    new OpenDerived { Value = 13, Extra = 14 },
                    new TextCase { Text = "text" }
                };
                foreach (Root root in roots)
                {
                    Root restored = null!;
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(root), ref restored);
                    if (restored == null || restored.GetType() != root.GetType())
                        throw new Exception("Binary case changed.");
                    string json = LuminPackSerializer.SerializeJson(root);
                    Root fromJson = null!;
                    LuminPackSerializer.DeserializeJson(json, ref fromJson);
                    if (fromJson == null || fromJson.GetType() != root.GetType())
                        throw new Exception("JSON case changed.");
                    if (root is OpenDerived && ((OpenDerived)restored).Extra != 14)
                        throw new Exception("OpenDerived payload changed.");
                }
                bool rejected = false;
                try { LuminPackSerializer.Serialize<Root>(new UnknownOpen { Value = 15 }); }
                catch (Exception) { rejected = true; }
                if (!rejected)
                    throw new Exception("A derived instance of a non-sealed case matched an exact branch.");
                HiddenRoot hidden = new HiddenCase { Value = 21 };
                HiddenRoot hiddenCopy = null!;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(hidden), ref hiddenCopy);
                if (hiddenCopy is not HiddenCase { Value: 21 })
                    throw new Exception("Hidden GetType binary dispatch failed.");
                HiddenRoot hiddenJson = null!;
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(hidden), ref hiddenJson);
                if (hiddenJson is not HiddenCase { Value: 21 })
                    throw new Exception("Hidden GetType JSON dispatch failed.");
            }
        }
        """;

    /// <summary>Compiles and executes the fixture with and without Unity symbols.</summary>
    /// <param name="references">Platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        Verify(references, unity: true, "UnionUnityDispatch");
        Verify(references, unity: false, "UnionDefaultDispatch");
        Console.WriteLine("Passed Unity sealed-case type-pattern dispatch, non-sealed exact fallback, hidden GetType handling and binary/JSON wire parity.");
    }

    /// <summary>Verifies one generated fixture and its emitted runtime behavior.</summary>
    /// <param name="references">Platform and runtime references.</param>
    /// <param name="unity">Whether the consuming project defines Unity symbols.</param>
    /// <param name="name">The unique compilation name.</param>
    private static void Verify(MetadataReference[] references, bool unity, string name)
    {
        string[] symbols = unity
            ? ["NET5_0_OR_GREATER", "UNITY_2022_3_OR_NEWER"]
            : ["NET5_0_OR_GREATER", "NET8_0_OR_GREATER", "NET9_0_OR_GREATER"];
        var parse = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse, preprocessorSymbols: symbols);
        var compilation = TestCompilation.Create(name, [CSharpSyntaxTree.ParseText(Source, parse, "Models.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        Require(errors.Length == 0, string.Join(Environment.NewLine, errors));
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees);
        if (unity)
        {
            Require(generated.Contains("value is global::SealedCase", StringComparison.Ordinal) &&
                generated.Contains("value is global::OpenDerived", StringComparison.Ordinal) &&
                generated.Contains("value is global::HiddenCase", StringComparison.Ordinal),
                "Unity missed a sealed Union type pattern.");
            Require(generated.Contains("value.GetType() == typeof(global::OpenCase)", StringComparison.Ordinal),
                "Unity lost the exact comparison for a non-sealed Union case.");
            Require(!generated.Contains("GetType() == typeof(global::SealedCase)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::OpenDerived)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::HiddenCase)", StringComparison.Ordinal),
                "Unity retained a GetType comparison for a sealed Union case.");
            Require(!generated.Contains("object caseValue = value;", StringComparison.Ordinal),
                "Unity retained a hidden GetType receiver for an all-sealed Union.");
        }
        else
        {
            foreach (string sealedCase in new[] { "SealedCase", "OpenCase", "OpenDerived", "TextCase" })
                Require(generated.Contains("GetType() == typeof(global::" + sealedCase + ")", StringComparison.Ordinal),
                    "Non-Unity lost the exact comparison for " + sealedCase + ".");
            Require(generated.Contains("object caseValue = value;", StringComparison.Ordinal) &&
                generated.Contains("caseValue.GetType() == typeof(global::HiddenCase)", StringComparison.Ordinal),
                "Non-Unity lost the hidden GetType receiver.");
            Require(!generated.Contains("value is global::SealedCase", StringComparison.Ordinal),
                "Non-Unity changed to a type pattern for a sealed Union case.");
        }
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
    }

    /// <summary>Reports a failed Union dispatch contract.</summary>
    /// <param name="condition">The required invariant.</param>
    /// <param name="message">The failure detail.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
