extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks generated formatter interfaces against the scoped declarations in portable Core.</summary>
internal static class SerializerPortableScopeRegression
{
    /// <summary>Compiles portable collection and intercepted document formatters with a scoped-aware compiler.</summary>
    internal static void Run()
    {
        const string source = """
            using LuminPack;
            using LuminPack.Attribute;

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
            public partial struct Packed { public byte Kind; public long Wide; }

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Tagged)]
            public partial struct Tagged { public byte Kind; public long Wide; }

            public static class Entry
            {
                public static void Exercise(Packed[] packed, Tagged[] tagged)
                {
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(packed), ref packed);
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(tagged), ref tagged);
                    LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(packed), ref packed);
                    LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(tagged), ref tagged);
                }
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.CSharp13, preprocessorSymbols: ["NETSTANDARD2_1"])
            .WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        var input = CSharpCompilation.Create("PortableScopedFormatters",
            [CSharpSyntaxTree.ParseText(source, parse, "PortableScopedFormatters.cs")], CompatibilityCompilationReferences.Create(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create([new NextGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var generatorDiagnostics);
        var files = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).ToArray();
        if (!files.Any(file => file.HintName.EndsWith("LuminPackGen.FormatterStrategies.g.cs", StringComparison.Ordinal)) ||
            !files.Any(file => file.HintName.EndsWith("LuminPackGen.DocumentFormatters.g.cs", StringComparison.Ordinal)))
            throw new InvalidOperationException("The portable fixture did not emit both formatter interface families.");

        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        var errors = generatorDiagnostics.Concat(emitted.Diagnostics).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0 || !emitted.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        Console.WriteLine("Portable C# 13 scoped formatter interfaces compiled.");
    }
}
