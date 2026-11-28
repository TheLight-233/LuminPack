extern alias ModelBasedAnalyzer;

using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using LuminPack.Build;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that Next only excludes the facade sources it injected for binding.</summary>
internal static class NextOperationOwnershipRegression
{
    /// <summary>Checks write-only selection, user paths and calls published by another generator.</summary>
    /// <param name="references">The portable platform and LuminPack references.</param>
    internal static void Run(MetadataReference[] references)
    {
        string[] paths = references.OfType<PortableExecutableReference>().Select(reference => reference.FilePath!).ToArray();
        string runtime = paths.Single(path => Path.GetFileName(path) == "LuminPack.Core.dll");
        foreach (LanguageVersion language in new[] { LanguageVersion.CSharp9, LanguageVersion.CSharp10 })
        foreach (bool withOtherGenerator in new[] { false, true })
        {
            var parse = new CSharpParseOptions(language, preprocessorSymbols: new[] { "LUMINPACK_IL_REWRITE" });
            // A user may use a folder or filename that matches the analyzer and a generated hint.
            string path = Path.Combine("LuminPack.Generator.Next", "LuminPack.SourceGenerator",
                "LuminPack.SourceGenerator.LuminPackSourceGenerator", "LuminPackGen.LuminPackSerializer.g.cs");
            var input = CSharpCompilation.Create("OperationOwnership" + language + withOtherGenerator,
                new[] { CSharpSyntaxTree.ParseText(Fixture, parse, path, Encoding.UTF8) }, references,
                new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release));
            ISourceGenerator[] generators = withOtherGenerator
                ? new[] { new ModelBasedGenerator().AsSourceGenerator(), new GeneratedConsumer().AsSourceGenerator() }
                : new[] { new ModelBasedGenerator().AsSourceGenerator() };
            var driver = CSharpGeneratorDriver.Create(generators, parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(input, out Compilation output, out _);
            var result = driver.GetRunResult().Results[0];
            if (result.Exception != null)
                throw new InvalidOperationException("The operation ownership fixture did not generate.", result.Exception);

            string writer = JsonSource("OwnWriter") ?? throw new InvalidOperationException("The user path lost its JSON writer.");
            string? reader = JsonSource("ForeignReader");
            if (writer.Contains("GetJsonPropertyIndex", StringComparison.Ordinal) || writer.Contains("DeserializeJson", StringComparison.Ordinal) ||
                (withOtherGenerator ? reader == null || !reader.Contains("GetJsonPropertyIndex", StringComparison.Ordinal) : reader != null))
                throw new InvalidOperationException("Own facade calls or another generator's calls changed selected operations.");
            if (result.GeneratedSources.Any(source => source.HintName.EndsWith(".OwnWriter.g.cs", StringComparison.Ordinal) &&
                source.HintName.Contains("LuminPackSourceGenerator.LuminPackGen", StringComparison.Ordinal) &&
                source.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Any()))
                throw new InvalidOperationException("A JSON-only user call retained binary operations.");

            using var image = new MemoryStream();
            using var symbols = new MemoryStream();
            var emitted = output.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            if (!emitted.Success)
                throw new InvalidOperationException(string.Join(Environment.NewLine, emitted.Diagnostics));
            var rewritten = StaticCallAssembly.Rewrite(image.ToArray(), symbols.ToArray(), paths);
            if (rewritten == null || rewritten.Calls != (withOtherGenerator ? 2 : 1))
                throw new InvalidOperationException("The selected portable facade calls did not rewrite.");
            var context = new AssemblyLoadContext(input.AssemblyName!, isCollectible: true);
            try
            {
                context.LoadFromAssemblyPath(runtime);
                using var rewrittenImage = new MemoryStream(rewritten.Pe);
                var assembly = context.LoadFromStream(rewrittenImage);
                object? wire = assembly.GetType("Entry")!.GetMethod("Write", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
                if (!Equals(wire, "{\"Number\":37}") || withOtherGenerator &&
                    !Equals(assembly.GetType("OtherGeneratorEntry")!.GetMethod("Read")!.Invoke(null, null), 41))
                    throw new InvalidOperationException("The selected facade operations changed their output.");
            }
            finally
            {
                context.Unload();
            }

            string? JsonSource(string name) => result.GeneratedSources
                .SingleOrDefault(source => source.HintName.EndsWith("." + name + ".g.cs", StringComparison.Ordinal) &&
                    source.HintName.Contains("LuminPackJsonGenerator", StringComparison.Ordinal)).SourceText?.ToString();
        }
        Console.WriteLine("Next operation ownership: user and other-generator calls retained their directions on C# 9/10.");
    }

    private const string Fixture = """
        using LuminPack;
        using LuminPack.Attribute;
        [assembly: LuminPackGeneratorOptions(LuminPackRegisterMode.Disabled)]
        [LuminPackable] public sealed class OwnWriter { public int Number = 37; }
        [LuminPackable] public sealed class ForeignReader { public int Number; }
        public static class Entry
        {
            public static void Main() { }
            public static string Write() => LuminPackSerializer.SerializeJson(new OwnWriter());
        }
        """;

    /// <summary>Publishes a second generator's consumer using the same hint leaf as the serializer facade.</summary>
    private sealed class GeneratedConsumer : IIncrementalGenerator
    {
        /// <inheritdoc/>
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterPostInitializationOutput(static production => production.AddSource("LuminPackGen.LuminPackSerializer.g.cs", """
                public static class OtherGeneratorEntry
                {
                    public static int Read()
                    {
                        global::ForeignReader value = null;
                        const string document = "{\"Number\":41}";
                        global::LuminPack.LuminPackSerializer.DeserializeJson(document, ref value);
                        return value?.Number ?? -1;
                    }
                }
                """));
    }
}
