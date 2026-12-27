extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks the Next text allocation shapes across profile, mode and runtime metadata changes.</summary>
internal static class SerializerBclTextRegression
{
    /// <summary>Compiles and executes mixed-profile calls with and without the runtime allocator.</summary>
    /// <param name="references">The consumer's actual references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string helper = "AllocateUtf16Record";
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var single = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadShortStringPair"));
        var reduced = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, helper, "AllocateUtf16Field",
            "TryReadShortStringWindow"));
        var scalar = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "WriteReservedUtf16Record",
            "TryReadShortStringWindow", "TryReadMatchedStringWindow"));
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("Text" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Text.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
            foreach (var runtime in new[] { original, single, reduced, scalar, original })
            {
                bool present = runtime != reduced;
                var input = runtime == original ? current : current.ReplaceReference(original, runtime);
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));
                string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()));
                bool decodesWindow = runtime == original || runtime == single;
                if (generated.Contains(".TryReadShortStringPair<", StringComparison.Ordinal) != (runtime == original) ||
                    generated.Contains(".TryReadShortStringWindow<", StringComparison.Ordinal) != decodesWindow ||
                    generated.Contains(".TryReadMatchedStringWindow<", StringComparison.Ordinal) != (runtime == reduced))
                    throw new InvalidOperationException("Incorrect positional string window capability in " + mode);
                var rowReader = driver.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes())
                    .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == "Read" &&
                        method.Parent is TypeDeclarationSyntax owner && owner.Identifier.ValueText == "TextRowFormatter" &&
                        method.ParameterList.Parameters.Any(parameter => parameter.Identifier.ValueText == "clearSlot"));
                if (rowReader.AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal) != (runtime != scalar))
                    throw new InvalidOperationException("Unexpected checked text prefix budget in " + mode);
                bool reservedWrite = generated.Contains(".WriteReservedUtf16Record(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref start,", StringComparison.Ordinal) ||
                    generated.Contains(".WriteReservedUtf16Record(ref Unsafe.Add(ref start,", StringComparison.Ordinal);
                if (generated.Contains("." + helper + "(", StringComparison.Ordinal) != present ||
                    generated.Contains(".AllocateUtf16Field(", StringComparison.Ordinal) != present ||
                    generated.Contains(".AllocateCompound_", StringComparison.Ordinal) != present ||
                    reservedWrite != decodesWindow)
                    throw new InvalidOperationException("Incorrect text allocation capability in " + mode);
                Assembly.Load(image.ToArray()).GetType("TextCases")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified allocating BCL text and optional API selection in four tiers.");
    }

    private const string Source = """
        using System;
        using System.Globalization;
        using System.Linq;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]

        [LuminPackable]
        public sealed class TextRow
        {
            public int Id;
            public float Weight;
            public int Count;
            public string Name;
            public bool Ready;
        }

        [LuminPackable]
        public sealed class TextPair
        {
            public int Id;
            public string First;
            public int Level;
            public string Second;
            public bool Ready;
        }

        public static class TextCases
        {
            public static void Check()
            {
                var row = new TextRow { Id = 42, Weight = 1.5f, Count = 8, Name = "retained", Ready = true };
                var wire = LuminPackSerializer.Serialize(row);
                var copy = new TextRow { Id = 12, Name = "replaced" };
                if (LuminPackSerializer.Deserialize(wire, ref copy) != wire.Length || copy.Id != 42 ||
                    copy.Weight != 1.5f || copy.Count != 8 || copy.Name != row.Name || !copy.Ready)
                    throw new Exception("A positional text window lost a field.");
                var kept = new string('é', 9);
                var rowPair = new TextPair { First = kept, Second = "old" };
                var encoded = LuminPackSerializer.Serialize(new TextPair
                {
                    Id = 5, First = new string('é', 9), Level = 17, Second = "test\u4E2D", Ready = true
                });
                if (LuminPackSerializer.Deserialize(encoded, ref rowPair) != encoded.Length ||
                    rowPair.Id != 5 || !ReferenceEquals(rowPair.First, kept) || rowPair.Level != 17 || rowPair.Second != "test\u4E2D" || !rowPair.Ready)
                    throw new Exception("A paired text window lost a field.");
                var uri = new Uri("relative/path", UriKind.Relative);
                var culture = CultureInfo.GetCultureInfo("en-US");
                var bare = LuminPackSerializer.Serialize("relative/path");
                var profiled = LuminPackSerializer.Serialize<string, LuminPackUtf8VarIntOptions>("relative/path");
                var prefix = new byte[] { 0 };
                if (bare.Length != 17 || profiled.Length != 15 ||
                    !LuminPackSerializer.Serialize(uri).SequenceEqual(prefix.Concat(bare)) ||
                    !LuminPackSerializer.Serialize<Uri, LuminPackUtf8VarIntOptions>(uri).SequenceEqual(prefix.Concat(profiled)) ||
                    !LuminPackSerializer.Serialize(culture).SequenceEqual(prefix.Concat(LuminPackSerializer.Serialize(culture.Name))))
                    throw new Exception("The text profile or object header changed.");
                var pair = new System.Collections.Generic.KeyValuePair<string, long>("relative/path", -9);
                var reference = Tuple.Create(11, "relative/path", true);
                var tuple = (11, "relative/path", true);
                var pairBytes = bare.Concat(BitConverter.GetBytes(-9L)).ToArray();
                var tupleBytes = BitConverter.GetBytes(11).Concat(bare).Append((byte)1).ToArray();
                if (!LuminPackSerializer.Serialize(pair).SequenceEqual(pairBytes) ||
                    !LuminPackSerializer.Serialize(tuple).SequenceEqual(tupleBytes) ||
                    !LuminPackSerializer.Serialize(reference).SequenceEqual(tupleBytes.Prepend((byte)3)) ||
                    !LuminPackSerializer.Serialize(new[] { pair, pair }).SequenceEqual(BitConverter.GetBytes(2).Concat(pairBytes).Concat(pairBytes)) ||
                    !LuminPackSerializer.Serialize<(int, string, bool), LuminPackUtf8VarIntOptions>(tuple)
                        .SequenceEqual(BitConverter.GetBytes(11).Concat(profiled).Append((byte)1)))
                    throw new Exception("A compound field used the wrong profile, width or header.");
                var lazy = new Lazy<string>(() => null);
                var first = LuminPackSerializer.Serialize(lazy);
                if (!first.SequenceEqual(new byte[] { 0, 255, 255, 255, 255 }) ||
                    !LuminPackSerializer.Serialize(lazy).SequenceEqual(first) ||
                    !LuminPackSerializer.Serialize((Lazy<string>)null).SequenceEqual(new byte[] { 255 }) ||
                    !LuminPackSerializer.Serialize((string)null).SequenceEqual(new byte[] { 255, 255, 255, 255 }) ||
                    !LuminPackSerializer.Serialize((Uri)null).SequenceEqual(new byte[] { 255 }))
                    throw new Exception("Nullable text framing changed.");
                var zone = TimeZoneInfo.CreateCustomTimeZone(TimeZoneInfo.Utc.Id, TimeSpan.Zero, "Custom", "Local");
                var system = LuminPackSerializer.Serialize(TimeZoneInfo.Utc);
                var snapshot = LuminPackSerializer.Serialize(zone);
                if (system[0] != 1 || snapshot[0] != 0 || !snapshot.SequenceEqual(LuminPackSerializer.Serialize(zone)) ||
                    !system.SequenceEqual(LuminPackSerializer.Serialize(TimeZoneInfo.Utc)))
                    throw new Exception("System and custom zones with the same id were confused.");
            }
        }
        """;
}
