extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>Checks Unity Union dispatch and the binary framing of concrete objects and Union payloads.</summary>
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
        [LuminPackable] public sealed partial class TextCase : Root { public int Id; public string Text = ""; }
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
                var text = new TextCase { Id = 42, Text = "text" };
                var ordinary = LuminPackSerializer.Serialize(text);
                var tagged = LuminPackSerializer.Serialize<Root>(text);
                if (ordinary[0] != 2 || !ordinary.AsSpan(1).SequenceEqual(tagged.AsSpan(4)))
                    throw new Exception("The Union tag must replace the object header and retain the same fields.");
                var seed = new TextCase();
                var copy = seed;
                LuminPackSerializer.Deserialize(ordinary, ref copy);
                if (!ReferenceEquals(copy, seed) || copy is not { Id: 42, Text: "text" })
                    throw new Exception("Concrete object reuse or field read changed.");
                var empty = LuminPackSerializer.Serialize<TextCase>(null!);
                if (empty is not [255] || LuminPackSerializer.Serialize<Root>(null!) is not [0, 0, 0, 0])
                    throw new Exception("Null object or Union marker changed.");
                LuminPackSerializer.Deserialize(empty, ref copy);
                if (!ReferenceEquals(copy, seed))
                    throw new Exception("A null object root discarded the seed.");
                Root[] roots =
                {
                    new SealedCase { Value = 11 },
                    new OpenCase { Value = 12 },
                    new OpenDerived { Value = 13, Extra = 14 },
                    text
                };
                foreach (Root root in roots)
                {
                    Root restored = null!;
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(root), ref restored);
                    if (restored == null || restored.GetType() != root.GetType())
                        throw new Exception("Binary case changed: " + root.GetType().Name + " -> " + (restored == null ? "null" : restored.GetType().Name));
                    string json = LuminPackSerializer.SerializeJson(root);
                    Root fromJson = null!;
                    LuminPackSerializer.DeserializeJson(json, ref fromJson);
                    if (fromJson == null || fromJson.GetType() != root.GetType())
                        throw new Exception("JSON case changed: " + root.GetType().Name + " -> " + (fromJson == null ? "null" : fromJson.GetType().Name));
                    if (root is OpenDerived && ((OpenDerived)restored).Extra != 14)
                        throw new Exception("OpenDerived payload changed.");
                    if (root is TextCase && restored is not TextCase { Id: 42, Text: "text" })
                        throw new Exception("Union payload field read changed.");
                }
                // UNKNOWN_CHECK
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
        Console.WriteLine("Passed Unity and non-Unity dispatch, object and payload framing, root reuse and binary/JSON round trips.");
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
        const string unityUnknown = """
                Root unknown = new UnknownOpen { Value = 15 };
                Root unknownCopy = null!;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(unknown), ref unknownCopy);
                if (unknownCopy is not OpenCase { Value = 15 })
                    throw new Exception("A Unity type pattern did not match a derived subtype as its case.");
                if (unknownCopy.GetType() != typeof(OpenCase))
                    throw new Exception("A Unity type pattern did not dispatch a derived subtype as its base case.");
            """;
        const string exactUnknown = """
                bool rejected = false;
                try { LuminPackSerializer.Serialize<Root>(new UnknownOpen { Value = 15 }); }
                catch (Exception) { rejected = true; }
                if (!rejected)
                    throw new Exception("A derived instance of a non-sealed case matched an exact branch.");
            """;
        string source = Source.Replace("                // UNKNOWN_CHECK", unity ? unityUnknown : exactUnknown, StringComparison.Ordinal);
        var compilation = TestCompilation.Create(name, [CSharpSyntaxTree.ParseText(source, parse, "Models.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        Require(errors.Length == 0, string.Join(Environment.NewLine, errors));
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees);
        if (unity)
        {
            Require(!generated.Contains("typeof(TLuminFraming)", StringComparison.Ordinal),
                "Unity retained a runtime framing comparison in a binary record.");
            Require(generated.Contains("value is global::SealedCase", StringComparison.Ordinal) &&
                generated.Contains("value is global::OpenCase", StringComparison.Ordinal) &&
                generated.Contains("value is global::OpenDerived", StringComparison.Ordinal) &&
                generated.Contains("value is global::HiddenCase", StringComparison.Ordinal),
                "Unity missed a Union type pattern.");
            Require(generated.IndexOf("value is global::OpenDerived", StringComparison.Ordinal) <
                generated.IndexOf("value is global::OpenCase", StringComparison.Ordinal),
                "Unity did not place a derived Union case before its base case.");
            Require(!generated.Contains("GetType() == typeof(global::SealedCase)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::OpenCase)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::OpenDerived)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::HiddenCase)", StringComparison.Ordinal),
                "Unity retained a GetType comparison for a Union case.");
            Require(!generated.Contains("object caseValue = value;", StringComparison.Ordinal),
                "Unity retained a hidden GetType receiver for an all-pattern Union.");
        }
        else
        {
            Require(generated.Contains("typeof(TLuminFraming)", StringComparison.Ordinal),
                "Non-Unity records lost their shared framing implementation.");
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
