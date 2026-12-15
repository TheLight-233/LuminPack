extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks the optional staged commit and the original publication path with a retained Next driver.</summary>
internal static class SerializerStableStringDictionaryRegression
{
    /// <summary>Removes and restores the runtime capability without changing the consumer source.</summary>
    /// <param name="references">The runtime and framework assemblies for the test compilation.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        var compilation = CSharpCompilation.Create("StagedDictionary",
            [CSharpSyntaxTree.ParseText(Source, parse, "StagedDictionary.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var previous = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryCommitStableStringKeys")));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        foreach (var input in new[] { compilation, previous, compilation })
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            using var stream = new MemoryStream();
            var emit = output.Emit(stream);
            if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                    .Where(item => item.Severity == DiagnosticSeverity.Error)));

            string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()));
            bool expected = input == compilation;
            if (generated.Contains(".TryCommitStableStringKeys(destination, items, count)", StringComparison.Ordinal) != expected ||
                generated.Contains(".TryCommitStableStringKeys(value, pairs, length)", StringComparison.Ordinal) != expected ||
                generated.Contains(".TryGetDenseDictionaryView(seedSource, out var slots)", StringComparison.Ordinal) != expected ||
                !generated.Contains("destination.Add(slot.Key, slot.Value)", StringComparison.Ordinal) ||
                !generated.Contains("value.Add(pair.Key, pair.Value)", StringComparison.Ordinal) ||
                !generated.Contains("value.TryGetValue(key, out var existing)", StringComparison.Ordinal))
                throw new InvalidOperationException("The staged string dictionary did not follow the referenced Core or lost its fallback.");
        }
        Console.WriteLine("Verified staged dictionary publication and older Core fallback.");
    }

    private const string Source = """
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;

        [LuminPackable]
        public sealed class Entry
        {
            public int Number;
            [LuminPackOnDeserialized] public void After() { }
        }

        public static class Calls
        {
            public static void Read(byte[] bytes, ref Dictionary<string, int> numbers,
                ref Dictionary<string, string> text, ref Dictionary<string, Entry> objects)
            {
                LuminPackSerializer.Deserialize(bytes, ref numbers);
                LuminPackSerializer.Deserialize(bytes, ref text);
                LuminPackSerializer.Deserialize(bytes, ref objects);
            }
        }
        """;
}
