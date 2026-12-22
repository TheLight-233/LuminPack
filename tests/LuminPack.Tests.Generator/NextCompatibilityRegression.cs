extern alias ModelBasedAnalyzer;

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using LuminPack.Build;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Verifies Next against the span-cursor runtime on portable compiler hosts.</summary>
internal static class NextCompatibilityRegression
{
    /// <summary>Compiles C# 9 and 10 fixtures and executes their IL-rewritten and registered entries.</summary>
    internal static void Run()
    {
#if LUMINPACK_ROSLYN_38
        LanguageVersion[] languages = [LanguageVersion.CSharp9];
        static ISourceGenerator CreateGenerator() => new ModelBasedGenerator();
#else
        LanguageVersion[] languages = [LanguageVersion.CSharp9, LanguageVersion.CSharp10];
        static ISourceGenerator CreateGenerator() => new ModelBasedGenerator().AsSourceGenerator();
        if (typeof(ModelBasedGenerator).Assembly.GetName().Name ==
            typeof(LuminPack.SourceGenerator.LuminPackSourceGenerator).Assembly.GetName().Name)
            throw new InvalidOperationException("The model-based and legacy analyzers must have distinct assembly names.");
#endif

        MetadataReference[] references = CompatibilityCompilationReferences.Create();
        string[] paths = Array.ConvertAll(references, reference => ((PortableExecutableReference)reference).FilePath!);
        string runtime = Array.Find(paths, path => Path.GetFileName(path) == "LuminPack.Core.dll")!;
        var context = new AssemblyLoadContext("NextPortableCompatibility", isCollectible: true);
        try
        {
            context.LoadFromAssemblyPath(runtime);
            foreach (LanguageVersion language in languages)
            foreach (bool rewrite in new[] { false, true })
            {
                var parse = new CSharpParseOptions(language);
                if (rewrite)
                    parse = parse.WithPreprocessorSymbols("LUMINPACK_IL_REWRITE");
                string name = "NextPortable_" + language + (rewrite ? "_IL" : "_Registered");
                string source = Fixture.Replace("REGISTRATION", rewrite ? "Disabled" : "Auto");
                var tree = CSharpSyntaxTree.ParseText(source, parse, name + ".cs", Encoding.UTF8);
                var input = CSharpCompilation.Create(name, new[] { tree }, references,
                    new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: false, optimizationLevel: OptimizationLevel.Release));
                GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { CreateGenerator() }, parseOptions: parse)
                    .RunGeneratorsAndUpdateCompilation(input, out Compilation output, out var diagnostics);
                foreach (Diagnostic diagnostic in diagnostics)
                    if (diagnostic.Severity == DiagnosticSeverity.Error)
                        throw new InvalidOperationException(name + ": " + diagnostic);
                foreach (GeneratorRunResult result in driver.GetRunResult().Results)
                {
                    if (result.Exception != null)
                        throw new InvalidOperationException(name, result.Exception);
                    foreach (GeneratedSourceResult file in result.GeneratedSources)
                        if (file.HintName.IndexOf('/') >= 0)
                            throw new InvalidOperationException(name + ": a portable source hint retained a directory separator.");

                    var hints = result.GeneratedSources.Select(file => file.HintName).ToHashSet(StringComparer.Ordinal);
                    if (!hints.Contains("LuminPack.SourceGenerator.LuminPackSourceGenerator.LuminPackGen.LuminPackSerializer.g.cs") ||
                        !hints.Contains("LuminPack.SourceGenerator.LuminPackJsonGenerator.LuminPackGen.LuminPackSerializer.g.cs") ||
                        !hints.Contains("LuminPack.SourceGenerator.LuminPackFormatterGenerator.LuminPackGen.FormatterDispatch.g.cs"))
                        throw new InvalidOperationException(name + ": a portable source hint is missing its legacy category prefix.");
                }
                VerifyScalarArrayReservation(driver, name);
                using var pe = new MemoryStream();
                using var pdb = new MemoryStream();
                var emitted = output.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
                if (!emitted.Success)
                    throw new InvalidOperationException(name + ": " + string.Join(Environment.NewLine, emitted.Diagnostics));
                byte[] image = pe.ToArray(), symbols = pdb.ToArray();
                var rewritten = StaticCallAssembly.Rewrite(image, symbols, paths);
                if (rewrite ? rewritten is not { Calls: 19, Pdb.Length: > 0 } : rewritten != null)
                    throw new InvalidOperationException(name + ": unexpected static rewrite.");
                if (rewrite && language == LanguageVersion.CSharp9)
                    VerifyEmbeddedSymbols(output, paths, name);
                using var execution = new MemoryStream(rewritten?.Pe ?? image);
                var assembly = context.LoadFromStream(execution);
                if (assembly.GetType("Entry")!.GetMethod("Exercise", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null) is not true)
                    throw new InvalidOperationException(name + ": binary or JSON round trip failed.");
            }
        }
        finally
        {
            context.Unload();
        }
        Console.WriteLine($"Next portable compatibility passed on Roslyn {typeof(Compilation).Assembly.GetName().Version}.");
#if !LUMINPACK_ROSLYN_38
        NextOperationOwnershipRegression.Run(references);
#endif
    }

    /// <summary>Preserves the compiler's embedded source mapping when applying the same portable call rewrites.</summary>
    /// <param name="compilation">The generated compilation that emits the mappings.</param>
    /// <param name="paths">The compiler's resolved reference paths.</param>
    /// <param name="name">The fixture configuration and source filename stem.</param>
    private static void VerifyEmbeddedSymbols(Compilation compilation, string[] paths, string name)
    {
        using var emittedImage = new MemoryStream();
        var emitted = compilation.Emit(emittedImage, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded));
        if (!emitted.Success)
            throw new InvalidOperationException(name + ": " + string.Join(Environment.NewLine, emitted.Diagnostics));
        byte[] image = emittedImage.ToArray();
        var rewritten = StaticCallAssembly.Rewrite(image, Array.Empty<byte>(), paths);
        if (rewritten is not { Calls: 19, Pdb.Length: 0 })
            throw new InvalidOperationException(name + ": unexpected rewrite result for embedded symbols.");

        var before = SourceMapping(image);
        var after = SourceMapping(rewritten.Pe);
        if (before.Hash.Length == 0 || before.Points == 0 || before != after)
            throw new InvalidOperationException(name + ": embedded source mapping changed.");

        (string Hash, int Points) SourceMapping(byte[] pe)
        {
            using var reader = new PEReader(new MemoryStream(pe));
            var embedded = reader.ReadDebugDirectory().Single(entry => entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
            using var provider = reader.ReadEmbeddedPortablePdbDebugDirectoryData(embedded);
            var metadata = provider.GetMetadataReader();
            var document = metadata.Documents.Single(handle => metadata.GetString(metadata.GetDocument(handle).Name) == name + ".cs");
            int points = metadata.MethodDebugInformation
                .SelectMany(handle => metadata.GetMethodDebugInformation(handle).GetSequencePoints())
                .Count(point => point.Document == document && !point.IsHidden);
            return (Convert.ToHexString(metadata.GetBlobBytes(metadata.GetDocument(document).Hash)), points);
        }
    }

    /// <summary>Checks that scalar arrays consume the same reservation in the portable record body.</summary>
    /// <param name="driver">The completed generator driver.</param>
    /// <param name="name">The fixture configuration.</param>
    private static void VerifyScalarArrayReservation(GeneratorDriver driver, string name)
    {
        var write = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .Where(file => file.HintName.Contains("Payload", StringComparison.Ordinal))
            .SelectMany(file => file.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Select(method => method.Body?.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is MemberAccessExpressionSyntax).ToArray())
            .FirstOrDefault(calls => calls?.Any(call => Name(call) == "ReserveRecord") == true);
        if (write == null || write.Count(call => Name(call) == "WriteReservedSpanInline") != 2 ||
            write.Any(call => Name(call) == "WriteRecordSpan") ||
            !write.Any(call => Name(call) == "ReserveRecord" &&
                call.ArgumentList.Arguments[1].Expression.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Count(term => term.Name.Identifier.ValueText == "Bound") == 2))
            throw new InvalidOperationException(name + ": the scalar arrays lost their shared reservation." + Environment.NewLine +
                (write == null ? "No reservation was emitted." : string.Join(Environment.NewLine, write.Select(call => call.ToString()))));

        static string Name(InvocationExpressionSyntax call) => ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.ValueText;
    }

    private const string Fixture = """
        using System;
        using LuminPack.Core;
        using System.Linq;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackRegisterMode.REGISTRATION)]

        [LuminPackable]
        public struct SnapshotOnly { public byte Kind; public int Id; }

        [LuminPackable]
        public sealed class SnapshotRecord { public string Label; public SnapshotOnly Value; }

        [LuminPackable]
        public sealed class Score { public int Points; }

        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
        public sealed class SnapshotGraph
        {
            public SnapshotGraph Next;
            [LuminPackCompress] public int[] Values;
        }

        [LuminPackable]
        public sealed class DocumentFields
        {
            public LuminJsonElement Item;
            public LuminJsonNode Tree;
        }

        [LuminPackable]
        public sealed class Payload
        {
            public long Wide;
            public int[] Numbers;
            public bool[] Flags;
            public int? Optional;
            public string Text;
            public string First, Second, Third, Fourth, Fifth, Sixth;
            public volatile string Cleared;
            public string Label { get; set; }
        }

        [LuminPackable, LuminPackUnion(1, typeof(KnownCase))]
        public abstract partial class UnionRoot { }

        [LuminPackable]
        public partial class KnownCase : UnionRoot { public int Number; }

        public sealed class UnregisteredCase : KnownCase { }

        public static class Entry
        {
            public static void Main() => Exercise();

            public static bool Exercise()
            {
                const string data = "{\"Item\":[42],\"Tree\":{\"ok\":false}}";
                var element = LuminJsonElement.Parse(data);
                var fields = element.Deserialize<DocumentFields>();
                var utf8 = element.Deserialize<DocumentFields, LuminPackUtf8LengthOptions>();
                if (fields.Item[0].GetInt32() != 42 || utf8.Tree["ok"].GetBoolean() || !utf8.Item.IsUtf8 ||
                    LuminPackSerializer.SerializeJson(utf8) != data)
                    return false;

                // Both inferred locals depend on the generated DOM extension. Neither hash call has a typed buffer.
                var score = LuminJsonElement.Parse("{\"Points\":42}").Deserialize<Score>();
                var record = LuminPackSerializer.Serialize(score);
                var initial = LuminPackSerializer.BinaryHash<Score>(record);
                score.Points++;
                if (initial == LuminPackSerializer.BinaryHash<Score>(LuminPackSerializer.Serialize(score)))
                    return false;

                // Independent XXH64 vectors for the five field bytes and the enclosing record.
                byte[] storage = new byte[8];
                storage[1] = 42;
                ulong snapshot = LuminPackSerializer.BinaryHash<SnapshotOnly>(storage);
                if (snapshot != 0x00F4F72FB7A8C648UL)
                    return false;
                byte[] container = new byte[13];
                container[0] = 2;
                container[1] = container[2] = container[3] = container[4] = 255;
                container[6] = 1;
                if (LuminPackSerializer.BinaryHash<SnapshotRecord>(container) != 0x94E2D7BD73734809UL)
                    return false;
                storage[4] = 1;
                if (snapshot == LuminPackSerializer.BinaryHash<SnapshotOnly>(storage))
                    return false;
                foreach (int[] numbers in new[] { null, Array.Empty<int>(), Enumerable.Range(0, 20000).ToArray() })
                {
                    var value = new Payload { Wide = 0x102030405060708L, Numbers = numbers, Flags = new[] { true, false }, Optional = 23, Text = "\u4E2D", Label = "label" };
                    byte[] bytes = LuminPackSerializer.Serialize<Payload, LuminPackUtf8VarIntOptions>(value);
                    var binary = LuminPackSerializer.Deserialize<Payload, LuminPackUtf8VarIntOptions>(bytes);
                    string text = LuminPackSerializer.SerializeJson<Payload, LuminPackUtf8LengthOptions>(value);
                    var json = LuminPackSerializer.DeserializeJson<Payload, LuminPackUtf8LengthOptions>(text);
                    if (binary.Wide != value.Wide || binary.Optional != 23 || binary.Text != value.Text ||
                        (numbers == null ? binary.Numbers != null : !numbers.SequenceEqual(binary.Numbers)) ||
                        !value.Flags.SequenceEqual(binary.Flags) ||
                        json.Wide != value.Wide || json.Optional != 23 || json.Text != value.Text ||
                        json.Cleared != null || json.Label != value.Label)
                        return false;
                }
                byte[] unionBytes = WriteUnion(new KnownCase { Number = 41 });
                byte[] missing = new byte[] { 255 };
                _ = LuminPackSerializer.BinaryHash<UnionRoot>(unionBytes);
                _ = LuminPackSerializer.BinaryHash<SnapshotGraph>(missing);
                const uint knownCaseHash = 0xBBC92100u; // FNV-1a of the canonical name KnownCase.
                if (LuminPackReader.Read<uint>(ref unionBytes.AsSpan(0, sizeof(uint))[0]) != knownCaseHash ||
                    LuminPackSerializer.Deserialize<UnionRoot, LuminPackUtf8VarIntOptions>(unionBytes) is not KnownCase { Number: 41 })
                    return false;
                try
                {
                    WriteUnion(new UnregisteredCase());
                    return false;
                }
                catch (Exception error) when (error.Message.Contains(nameof(UnregisteredCase)))
                {
                    return true;
                }
            }

            private static byte[] WriteUnion(UnionRoot value)
                => LuminPackSerializer.Serialize<UnionRoot, LuminPackUtf8VarIntOptions>(value);
        }
        """;
}
