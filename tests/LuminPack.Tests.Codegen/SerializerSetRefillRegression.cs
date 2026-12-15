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
        string[] helpers = ["TryRefillStringSet", "TryReadJsonStringSet"];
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
                for (int i = 0; i < helpers.Length; i++)
                    if (all.Contains("." + helpers[i] + "<", StringComparison.Ordinal) != (missing != i))
                        throw new InvalidOperationException("Incorrect selection of " + helpers[i] + " in " + mode);
            }
        }
        Console.WriteLine("Verified set refill and independent runtime helper changes in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        public static class SetEntry
        {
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
        }
        """;
}
