extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that type name lookups follow the actual Core surface through incremental edits.</summary>
internal static class SerializerCoreTypeNameRegression
{
    /// <summary>Compiles the type name reads with individual reader operations omitted and restored.</summary>
    /// <param name="references">The consumer's framework and runtime metadata.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        string[] helpers = ["LuminPackCoreTypeName.Seed", "LuminPackCoreTypeName.Match", "LuminPackCoreTypeName.Remember"];
        var variants = helpers.Select(name => MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, name))).ToArray();
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("CoreTypeName" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "TypeNames.cs")],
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
                    throw new InvalidOperationException("Stale type name capability in " + mode);
                string all = string.Join("\n", generated);
                bool intact = (uint)missing >= (uint)helpers.Length;
                if (!all.Contains("RuntimeFeature.IsDynamicCodeSupported", StringComparison.Ordinal) ||
                    !all.Contains("Type.GetType(typeName, throwOnError: true)", StringComparison.Ordinal) ||
                    helpers.Any(helper => all.Contains(helper + "(", StringComparison.Ordinal) != intact))
                    throw new InvalidOperationException("Incorrect framework name resolution in " + mode + " at step " + missing);
            }
        }
        Console.WriteLine("Verified fallback and recovery for the core type name helpers in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        public static class TypeEntry
        {
            public static void Read(byte[] bytes, string json, ref Type type)
            {
                LuminPackSerializer.Deserialize(bytes, ref type);
                LuminPackSerializer.DeserializeJson(json, ref type);
                _ = LuminPackSerializer.Serialize(type);
                _ = LuminPackSerializer.SerializeJson(type);
            }
        }
        """;
}
