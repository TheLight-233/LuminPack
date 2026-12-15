extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks optional BCL JSON operations against the consumer's exact runtime surface.</summary>
internal static class SerializerBclJsonRunRegression
{
    /// <summary>Exercises incremental removal, restoration and execution of the Next reader and writer paths.</summary>
    /// <param name="references">The current consumer references.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var missingVersion = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.ReadVersion"));
        var missingBits = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadBitArray"));
        var missingWrite = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.WriteBitArrayItems"));
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("BclJson" + mode + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "BclJson.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true,
                    optimizationLevel: OptimizationLevel.Release));
            GeneratorDriver driver = Create();
            foreach (var reference in new[] { original, missingVersion, missingBits, missingWrite, original })
            {
                var input = reference == original ? current : current.ReplaceReference(original, reference);
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));
                string[] generated = Sources(driver);
                if (!generated.SequenceEqual(Sources(Create().RunGenerators(input))))
                    throw new InvalidOperationException("Stale BCL JSON operation in " + mode);
                string all = string.Join("\n", generated);
                if (all.Contains("reader.ReadVersion<", StringComparison.Ordinal) != (reference != missingVersion))
                    throw new InvalidOperationException("Incorrect version member selection in " + mode);
                if (all.Contains("reader.TryReadBitArray<", StringComparison.Ordinal) != (reference != missingBits) ||
                    all.Contains("writer.WriteBitArrayItems<", StringComparison.Ordinal) != (reference != missingWrite))
                    throw new InvalidOperationException("Incorrect bit array operation in " + mode);
                if (reference == original)
                    Assembly.Load(image.ToArray()).GetType("BclEntry")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified Next BCL JSON operations and fallback in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System;
        using System.Text;
        using System.Collections;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        [LuminPackable]
        public class BclGraph
        {
            public Version Value;
            public Version[] Items;
        }

        public static class BclEntry
        {
            public static void Check()
            {
                var bits = new BitArray(33, true);
                bits[4] = false;
                string flags = LuminPackSerializer.SerializeJson(bits);
                var priorBits = bits;
                LuminPackSerializer.DeserializeJson(flags, ref bits);
                if (ReferenceEquals(bits, priorBits) || bits.Length != 33 || bits[4] || !bits[32] || flags != LuminPackSerializer.SerializeJson(bits))
                    throw new Exception("Bit array JSON round trip changed.");

                var version = new Version(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
                var graph = new BclGraph { Value = version, Items = new[] { version, new Version(1, 2) } };
                var prior = graph;
                byte[] data = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson<BclGraph, LuminPackUtf8LengthOptions>(graph));
                LuminPackSerializer.DeserializeJson<BclGraph, LuminPackUtf8LengthOptions>(data, ref graph);
                if (!ReferenceEquals(prior, graph) || !ReferenceEquals(version, graph.Value) || !ReferenceEquals(version, graph.Items[0]))
                    throw new Exception("Version identity changed during a matching graph refill.");
                string text = LuminPackSerializer.SerializeJson(graph);
                LuminPackSerializer.DeserializeJson(text, ref graph);
                if (!ReferenceEquals(version, graph.Value) || text != LuminPackSerializer.SerializeJson(graph))
                    throw new Exception("Version JSON round trip changed.");
            }
        }
        """;
}
