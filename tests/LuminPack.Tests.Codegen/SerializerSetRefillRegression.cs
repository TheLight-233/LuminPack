extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that retained set readers follow the actual Core surface through incremental edits.</summary>
internal static class SerializerSetRefillRegression
{
    /// <summary>Compiles the public set forms with individual reader operations omitted and restored.</summary>
    /// <param name="references">The consumer's framework and runtime metadata.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        string[] helpers = ["TryRefillStringSet", "TryReadJsonStringSet", "ClearSortedSet", "TryRefillSortedSet",
            "ClearSortedDictionary", "RefillSortedDictionary", "TryCopyTo", "TryReadRetainedIntegerSetJson", "TryReadPreparedStringSet",
            "TryReadPreparedStringMap", "LuminFrozenConstruction.RentSet", "LuminFrozenConstruction.ReturnDictionary",
            "TryGetSortedTraversal", "SortedTraversal`1.TryTake"];
        var variants = helpers.Select(name => MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, name))).ToArray();
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("SetRefill" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Sets.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = Create();
            for (int missing = -1; missing <= helpers.Length; missing++)
            {
                var input = (uint)missing < (uint)helpers.Length ? current.ReplaceReference(original, variants[missing]) : current;
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));
                string[] generated = Sources(driver);
                if (!generated.SequenceEqual(Sources(Create().RunGenerators(input))))
                    throw new InvalidOperationException("Stale set refill capability in " + mode);
                string all = string.Join("\n", generated);
                for (int i = 0; i < 2; i++)
                    if (all.Contains("." + helpers[i] + "<", StringComparison.Ordinal) != (missing != i))
                        throw new InvalidOperationException("Incorrect selection of " + helpers[i] + " in " + mode);
                string removed = (uint)missing < (uint)helpers.Length ? helpers[missing] : "";
                bool prepared = removed is not ("TryRefillStringSet" or "TryReadPreparedStringSet");
                static bool RentsFrozenSet(string source) => source.Contains("LuminFrozenConstruction.RentSet<", StringComparison.Ordinal);
                bool frozenMap = removed is not ("TryReadPreparedStringMap" or "LuminFrozenConstruction.ReturnDictionary");
                bool frozenSet = removed is not ("TryReadPreparedStringSet" or "LuminFrozenConstruction.RentSet" or
                    "LuminFrozenConstruction.ReturnDictionary");
                if (all.Contains(".TryReadPreparedStringMap<", StringComparison.Ordinal) != frozenMap ||
                    generated.Any(s => RentsFrozenSet(s) && s.Contains(".TryReadPreparedStringSet<", StringComparison.Ordinal)) != frozenSet)
                    throw new InvalidOperationException("Incomplete frozen builder contract in " + mode + " without " + removed);
                if (generated.Any(s => !RentsFrozenSet(s) && s.Contains(".TryReadPreparedStringSet<", StringComparison.Ordinal)) != prepared)
                    throw new InvalidOperationException("Incomplete prepared string set contract in " + mode + " without " + removed);
                bool sortedTraversal = removed is not ("TryGetSortedTraversal" or "SortedTraversal`1.TryTake");
                if (all.Contains(".TryGetSortedTraversal(value, out var traversal)", StringComparison.Ordinal) != sortedTraversal ||
                    all.Contains("traversal.TryTake(out var item)", StringComparison.Ordinal) != sortedTraversal)
                    throw new InvalidOperationException("Incomplete sorted JSON traversal in " + mode + " without " + removed);
                bool reuseSet = removed is not ("ClearSortedSet" or "TryRefillSortedSet" or "TryCopyTo");
                bool reuseMap = removed is not ("ClearSortedDictionary" or "RefillSortedDictionary" or "TryCopyTo");
                if (all.Contains(".TryReadRetainedIntegerSetJson<", StringComparison.Ordinal) != (removed != "TryReadRetainedIntegerSetJson") ||
                    all.Contains(".TryRefillSortedSet(", StringComparison.Ordinal) != reuseSet ||
                    all.Contains(".RefillSortedDictionary(", StringComparison.Ordinal) != reuseMap ||
                    all.Contains("retained.TryCopyTo(", StringComparison.Ordinal) != (reuseSet || reuseMap))
                    throw new InvalidOperationException("Incomplete sorted tree contract in " + mode + " without " + removed);
            }
        }
        Console.WriteLine("Verified set refill and independent runtime helper changes in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System.Collections.Frozen;
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        public static class SetEntry
        {
            public static void ReadFrozen(byte[] bytes, ref FrozenSet<string> items, ref FrozenDictionary<string, int> map)
            {
                LuminPackSerializer.Deserialize(bytes, ref items);
                LuminPackSerializer.Deserialize(bytes, ref map);
            }
            public static void Read(byte[] bytes, string json, ref HashSet<string> set, ref ISet<string> mutable,
                ref IReadOnlySet<string> readOnly, ref ISet<long> numbers)
            {
                LuminPackSerializer.Deserialize(bytes, ref set);
                LuminPackSerializer.Deserialize(bytes, ref mutable);
                LuminPackSerializer.Deserialize(bytes, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref set);
                LuminPackSerializer.DeserializeJson(json, ref mutable);
                LuminPackSerializer.DeserializeJson(json, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref numbers);
            }

            public static void Trees(byte[] bytes, string json, ref SortedSet<int> numbers, ref SortedSet<string> words,
                ref SortedDictionary<string, int> map, ref SortedDictionary<long, string> other, ref SortedList<int, string> list)
            {
                _ = LuminPackSerializer.SerializeJson(words);
                _ = LuminPackSerializer.SerializeJson(map);
                _ = LuminPackSerializer.SerializeJson(other);
                LuminPackSerializer.Deserialize(bytes, ref numbers);
                LuminPackSerializer.Deserialize(bytes, ref words);
                LuminPackSerializer.Deserialize(bytes, ref map);
                LuminPackSerializer.Deserialize(bytes, ref other);
                LuminPackSerializer.DeserializeJson(json, ref numbers);
                LuminPackSerializer.DeserializeJson(json, ref words);
                LuminPackSerializer.DeserializeJson(json, ref map);
                LuminPackSerializer.DeserializeJson(json, ref other);
                LuminPackSerializer.DeserializeJson(json, ref list);
            }
        }
        """;
}
