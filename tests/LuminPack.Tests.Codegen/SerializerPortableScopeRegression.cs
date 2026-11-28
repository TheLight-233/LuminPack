extern alias ModelBasedAnalyzer;

using System.Runtime.Loader;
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
        VerifyFormerNames();
    }

    /// <summary>Checks that older language targets keep exact names in the legacy Binary reader.</summary>
    private static void VerifyFormerNames()
    {
        const string source = """
            using System;
            using System.Buffers.Binary;
            using System.Text;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
            public sealed class Payload
            {
                [LuminPackOldName("ship scoped ref cost"), LuminPackOldName("dock scoped in")]
                [LuminPackOldName("quoted \"scoped ref fee\""), LuminPackOldName("safe scoped referee")]
                public int Current;
            }

            public static class Entry
            {
                public static void Check()
                {
                    Read("ship scoped ref cost", 89);
                    Read("dock scoped in", 89);
                    Read("quoted \"scoped ref fee\"", 89);
                    Read("safe scoped referee", 89);
                    Read("Current", 89);
                    Read("ship ref cost", 0);
                    Read("dock in", 0);
                    Read("quoted \"ref fee\"", 0);
                }

                private static void Read(string name, int expected)
                {
                    byte[] text = Encoding.UTF8.GetBytes(name);
                    // Revision 1, one UTF-8 metadata name, the Int32 contract and its payload length.
                    var bytes = new byte[12 + text.Length];
                    bytes[0] = 251;
                    bytes[1] = 1;
                    bytes[2] = default(LuminPackUtf16LengthOptions).BinaryProfile;
                    bytes[3] = 1;
                    bytes[4] = checked((byte)text.Length);
                    text.CopyTo(bytes, 5);
                    int end = 5 + text.Length;
                    bytes[end] = 1;
                    bytes[end + 1] = (byte)'@';
                    bytes[end + 2] = sizeof(int);
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(end + 3), 89);
                    if (LuminPackSerializer.Deserialize<Payload>(bytes).Current != expected)
                        throw new InvalidOperationException("Changed former member name: " + name);
                }
            }
            """;
        MetadataReference[] references = CompatibilityCompilationReferences.Create();
        string[] paths = references.OfType<PortableExecutableReference>().Select(reference => reference.FilePath!).ToArray();
        foreach (var language in new[] { LanguageVersion.CSharp9, LanguageVersion.CSharp10 })
        {
            var parse = new CSharpParseOptions(language, preprocessorSymbols: ["NETSTANDARD2_1", "LUMINPACK_IL_REWRITE"]);
            var input = CSharpCompilation.Create("PortableFormerNames" + language, [CSharpSyntaxTree.ParseText(source, parse)],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            CSharpGeneratorDriver.Create([new NextGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            if (!emitted.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(emitted.Diagnostics)
                    .Where(item => item.Severity == DiagnosticSeverity.Error)));
            var rewritten = LuminPack.Build.StaticCallAssembly.Rewrite(image.ToArray(), [], paths);
            if (rewritten is not { Calls: 1 })
                throw new InvalidOperationException("The portable legacy document read was not rewritten.");

            var context = new AssemblyLoadContext(input.AssemblyName!, isCollectible: true);
            try
            {
                context.LoadFromAssemblyPath(paths.Single(path => Path.GetFileName(path) == "LuminPack.Core.dll"));
                using var portable = new MemoryStream(rewritten.Pe);
                context.LoadFromStream(portable).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
            }
            finally
            {
                context.Unload();
            }
        }
        Console.WriteLine("Portable C# 9 and 10 IL-rewritten readers retain exact revision-1 field names.");
    }
}
