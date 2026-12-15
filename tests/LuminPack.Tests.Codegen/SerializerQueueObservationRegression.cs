extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks the optional binary queue writer for closed roots and nested members.</summary>
internal static class SerializerQueueObservationRegression
{
    /// <summary>Changes only the Core metadata and compares retained generation to a fresh driver in every tier.</summary>
    /// <param name="references">The consumer's framework and runtime metadata.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var without = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "TryWriteConcurrentQueueItems"));
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("QueueObservation" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Observed.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = Create();
            foreach (var input in new[] { current, current.ReplaceReference(original, without), current })
            {
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));

                var generated = Sources(driver);
                if (!generated.SequenceEqual(Sources(Create().RunGenerators(input))))
                    throw new InvalidOperationException("Stale queue observation capability in " + mode);
                string all = string.Join("\n", generated);
                bool expected = input == current;
                if (all.Contains(".TryWriteConcurrentQueueItems(ref operationState,", StringComparison.Ordinal) != expected ||
                    !all.Contains(".Write(ref writer, value.Numbers)", StringComparison.Ordinal) ||
                    !all.Contains("foreach (var item in value)", StringComparison.Ordinal) ||
                    !all.Contains(".EndCollection(countPosition, count)", StringComparison.Ordinal))
                    throw new InvalidOperationException("Unexpected queue observation selection or lost framing in " + mode +
                        " (available " + expected + ")\n" + string.Join("\n", all.Split('\n').Where(line =>
                            line.Contains("TryWriteConcurrentQueueItems") || line.Contains("EndCollection(") ||
                            line.Contains("foreach (var item in") || line.Contains("value.Numbers"))));
            }
        }
        Console.WriteLine("Verified queue roots, member forwarding and optional snapshot APIs in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static IEnumerable<string> Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString());
    }

    private const string Source = """
        using System.Collections.Concurrent;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]

        [LuminPackable]
        public sealed class Queues
        {
            public int First;
            public ConcurrentQueue<int> Numbers;
            public ConcurrentQueue<string> Text;
            public long Last;
        }

        public static class Calls
        {
            public static void Check(Queues value)
            {
                LuminPackSerializer.Serialize(value.Numbers);
                LuminPackSerializer.Serialize(value.Text);
                LuminPackSerializer.Serialize(value);
                LuminPackSerializer.SerializeJson(value.Numbers);
            }
        }
        """;
}
