extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks the optional binary and JSON queue writers for closed roots and nested members.</summary>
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
        string[] operations = ["TryWriteConcurrentQueueItems", "TryBeginPriorityStringRefill", "PriorityStringRefill`1.Enqueue",
            "PriorityStringRefill`1.Finish", "TryReadRawConcurrentQueue", "TryAllocateQueueRecord",
            "TryWriteBlockingQueueItems", "TryAllocateBlockingRecord", "EnumerateJsonConcurrentQueue", "EnumerateJsonBlockingCollection",
            "TryWriteIntegerConcurrentQueueJson", "TryWriteIntegerBlockingCollectionJson", "JsonQueueTraversal`1.MoveNext"];
        var variants = operations.Select(name => MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, name))).ToArray();
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("QueueObservation" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Observed.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = Create();
            for (int missing = -1; missing <= variants.Length; missing++)
            {
                var input = (uint)missing < (uint)variants.Length ? current.ReplaceReference(original, variants[missing]) : current;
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
                bool expected = missing != 0;
                if (all.Contains(".EnumerateJsonConcurrentQueue(value)", StringComparison.Ordinal) != (missing is not (8 or 12)) ||
                    all.Contains(".EnumerateJsonBlockingCollection(value)", StringComparison.Ordinal) != (missing is not (9 or 12)) ||
                    all.Contains(".TryWriteIntegerConcurrentQueueJson<", StringComparison.Ordinal) != (missing != 10) ||
                    all.Contains(".TryWriteIntegerBlockingCollectionJson<", StringComparison.Ordinal) != (missing != 11))
                    throw new InvalidOperationException("Incorrect JSON queue observation in " + mode + " with omission " + missing);
                if (all.Contains(".TryWriteBlockingQueueItems(ref writer,", StringComparison.Ordinal) != (missing != 6) ||
                    all.Contains(".TryAllocateBlockingRecord(value)", StringComparison.Ordinal) != (missing is not (6 or 7)))
                    throw new InvalidOperationException("Incorrect blocking queue writer in " + mode + " with omission " + missing);
                if (all.Contains(".TryAllocateQueueRecord(value)", StringComparison.Ordinal) != (missing is not (0 or 5)))
                    throw new InvalidOperationException("Incorrect allocating queue writer in " + mode + " with omission " + missing);
                if (all.Contains(".TryBeginPriorityStringRefill(", StringComparison.Ordinal) != (missing is not (1 or 2 or 3)))
                    throw new InvalidOperationException("Unexpected priority queue refill after changing helper " + missing + " in " + mode);
                if (all.Contains(".TryReadRawConcurrentQueue<int>(ref operationState,", StringComparison.Ordinal) != (missing != 4) ||
                    all.Contains(".TryReadRawConcurrentQueue<int>(ref reader,", StringComparison.Ordinal) != (missing != 4) ||
                    all.Contains(".TryReadRawConcurrentQueue<bool>", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect raw queue reader selection in " + mode + " with omission " + missing);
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
            public BlockingCollection<int> Blocking;
            public ConcurrentQueue<string> Text;
            public BlockingCollection<string> Words;
            public long Last;
        }

        public static class Calls
        {
            public static void Heap(byte[] data, string json, ref System.Collections.Generic.PriorityQueue<string, int> queue,
                ref System.Collections.ObjectModel.ReadOnlyDictionary<string, string> words)
            {
                LuminPackSerializer.Deserialize(data, ref queue);
                LuminPackSerializer.DeserializeJson(json, ref queue);
                LuminPackSerializer.DeserializeJson(json, ref words);
            }

            public static void Read(byte[] data, ref ConcurrentQueue<int> numbers, ref ConcurrentQueue<bool> flags,
                ref BlockingCollection<int> blocking)
            {
                LuminPackSerializer.Deserialize(data, ref numbers);
                LuminPackSerializer.Deserialize(data, ref flags);
                LuminPackSerializer.Deserialize(data, ref blocking);
            }

            public static void Check(Queues value)
            {
                LuminPackSerializer.Serialize(value.Numbers);
                LuminPackSerializer.Serialize(value.Blocking);
                LuminPackSerializer.Serialize(value.Text);
                LuminPackSerializer.Serialize(value);
                LuminPackSerializer.SerializeJson(value.Numbers);
                LuminPackSerializer.SerializeJson(value.Blocking);
                LuminPackSerializer.SerializeJson(value.Text);
                LuminPackSerializer.SerializeJson(value.Words);
            }
        }
        """;
}
