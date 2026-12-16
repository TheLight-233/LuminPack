extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks compatibility between the original closed and registered open generic version writers.</summary>
internal static class SerializerGenericVersionPairRegression
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;

        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
        public sealed class OldSlot { public int Count; }

        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
        public sealed class Bundle<T>
        {
            [LuminPackOldName("Id")] public int Ix;
            public T Payload = default!;
        }

        // A System.Version formatter alongside a writer-only version slot used to collide on the VersionWriter alias.
        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
        public sealed class VersionCarrier { public Version? Api; }

        public static class Entry
        {
            private delegate int Read<T>(byte[] bytes, ref Bundle<T> value);
            private static byte[] WriteRegistered<T>(T value) => LuminPackSerializer.Serialize(value);
            private static byte[] WriteVersionCarrier(VersionCarrier value) => LuminPackSerializer.Serialize(value);
            private static byte[] WriteVersionRoot(Version value) => LuminPackSerializer.Serialize(value);
            private static int ReadRegistered<T>(byte[] bytes, ref T value) =>
                LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value);

            public static void Verify(bool compatible)
            {
                Check(new Bundle<List<OldSlot>> { Ix = 17, Payload = new List<OldSlot> { new() { Count = 31 }, new() { Count = 47 } } },
                    static value => LuminPackSerializer.Serialize(value),
                    static (byte[] bytes, ref Bundle<List<OldSlot>> value) => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value),
                    static value => value.Count == 2 && value[0].Count == 31 && value[1].Count == 47,
                    "FB4202C2961172693045F400B9E8365FF80B04459763A0B2EA98FF110000002200000002000000FB42016488DDA2C4A09F3294B8E7E15FF80B041F000000FB52012F000000",
                    "FB42025FFA5821CBEE777400B9E8365FF80B04459763A098611EFF110000002200000002000000FB42016488DDA2C4A09F3294B8E7E15FF80B041F000000FB52012F000000");
                Check(new Bundle<int> { Ix = 17, Payload = 31 },
                    static value => LuminPackSerializer.Serialize(value),
                    static (byte[] bytes, ref Bundle<int> value) => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value),
                    static value => value == 31,
                    "FB42027BD76EA8E79EDBAB00B9E8365FF80B04459763A05FF80B04110000001F000000",
                    "FB42029BF6876540E035E400B9E8365FF80B04459763A0CEC9B8FF11000000040000001F000000");
                Check(new Bundle<int?> { Ix = 17, Payload = 31 },
                    static value => LuminPackSerializer.Serialize(value),
                    static (byte[] bytes, ref Bundle<int?> value) => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value),
                    static value => value == 31,
                    "FB4202B1B6B342D968C41500B9E8365FF80B04459763A0DCEB680511000000001F000000",
                    "FB4202833DB542D94EC51500B9E8365FF80B04459763A0DCEB68FF1100000005000000001F000000");
                Check(new Bundle<int?> { Ix = 17, Payload = null },
                    static value => LuminPackSerializer.Serialize(value),
                    static (byte[] bytes, ref Bundle<int?> value) => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value),
                    static value => value == null,
                    "FB4202B1B6B342D968C41500B9E8365FF80B04459763A0DCEB680511000000FF00000000",
                    "FB4202833DB542D94EC51500B9E8365FF80B04459763A0DCEB68FF1100000001000000FF");

                // Revision 1 names the same field using its accepted alias instead of its written name.
                byte[] legacyClosed = { 0xFB, 1, 2, 2, 2, 0x49, 0x78, 1, 0x40,
                    7, 0x50, 0x61, 0x79, 0x6C, 0x6F, 0x61, 0x64, 1, 0x40,
                    4, 4, 0xEF, 0xFF, 0xFF, 0xFF, 0x1F, 0, 0, 0x80 };
                byte[] legacyOpen = { 0xFB, 1, 2, 2, 2, 0x49, 0x78, 1, 0x40,
                    7, 0x50, 0x61, 0x79, 0x6C, 0x6F, 0x61, 0x64, 4, 0x53, 0x23, 0x69, 0x34,
                    4, 4, 0xEF, 0xFF, 0xFF, 0xFF, 0x1F, 0, 0, 0x80 };
                var retainedLegacy = new Bundle<int>();
                var legacyTarget = retainedLegacy;
                Read<int> readLegacyOpen = ReadRegistered;
                if (LuminPackSerializer.Deserialize(legacyClosed.AsSpan(), ref legacyTarget) != legacyClosed.Length ||
                    !ReferenceEquals(legacyTarget, retainedLegacy) || legacyTarget.Ix != -17 || legacyTarget.Payload != int.MinValue + 31)
                    throw new InvalidOperationException("The closed legacy reader lost its alias or type contract.");
                legacyTarget.Ix = 5;
                if (readLegacyOpen(legacyOpen, ref legacyTarget) != legacyOpen.Length ||
                    !ReferenceEquals(legacyTarget, retainedLegacy) || legacyTarget.Ix != -17 || legacyTarget.Payload != int.MinValue + 31)
                    throw new InvalidOperationException("The registered legacy reader lost its alias or type contract.");

                var boolean = new Bundle<bool> { Ix = 17, Payload = true };
                byte[] binary = LuminPackSerializer.Serialize(boolean);
                Func<Bundle<bool>, byte[]> writeRegistered = WriteRegistered;
                byte[] registered = writeRegistered(boolean);
                if (compatible)
                {
                    Read<bool> readRegistered = ReadRegistered;
                    var target = new Bundle<bool>();
                    if (readRegistered(binary, ref target) != binary.Length || target.Ix != 17 || !target.Payload ||
                        LuminPackSerializer.Deserialize(registered.AsSpan(), ref target) != registered.Length || !target.Payload)
                        throw new InvalidOperationException("The fixed Boolean codec did not read both routes.");

                    binary[binary.Length - 1] = 2;
                    target = new Bundle<bool> { Ix = -1 };
                    var original = target;
                    try
                    {
                        _ = readRegistered(binary, ref target);
                        throw new InvalidOperationException("The alternate fixed Boolean codec accepted 2.");
                    }
                    catch (System.IO.InvalidDataException)
                    {
                        if (!ReferenceEquals(target, original) || target.Ix != -1 || target.Payload)
                            throw new InvalidOperationException("The invalid Boolean was published.");
                    }
                }

                void Check<T>(Bundle<T> value, Func<Bundle<T>, byte[]> writeClosed,
                    Read<T> readClosed, Func<T, bool> matches, string expectedClosed, string expectedOpen)
                {
                    Func<Bundle<T>, byte[]> writeOpen = WriteRegistered;
                    Read<T> readOpen = ReadRegistered;
                    byte[] closed = writeClosed(value), open = writeOpen(value);
                    if (BitConverter.ToString(closed).Replace("-", "") != expectedClosed ||
                        BitConverter.ToString(open).Replace("-", "") != expectedOpen)
                        throw new InvalidOperationException("An established writer changed its exact bytes.");

                    VerifyRead(closed, readClosed);
                    VerifyRead(open, readOpen);
                    if (compatible)
                    {
                        VerifyRead(open, readClosed);
                        VerifyRead(closed, readOpen);
                    }
                    else
                    {
                        Reject(open, readClosed);
                        Reject(closed, readOpen);
                    }

                    byte[] wrongProfile = (byte[])open.Clone();
                    wrongProfile[1] = 0x43;
                    Reject(wrongProfile, readClosed);
                    byte[] changedTable = (byte[])open.Clone();
                    changedTable[19] ^= 1;
                    Reject(changedTable, readClosed);

                    void VerifyRead(byte[] bytes, Read<T> read)
                    {
                        var retained = new Bundle<T> { Ix = -1 };
                        var target = retained;
                        if (read(bytes, ref target) != bytes.Length || target.Ix != 17 ||
                            !ReferenceEquals(target, retained) || !matches(target.Payload))
                            throw new InvalidOperationException("The selected decoder changed data, cursor or retention.");

                        target = null!;
                        if (read(bytes, ref target) != bytes.Length || target.Ix != 17 || !matches(target.Payload))
                            throw new InvalidOperationException("The selected decoder failed for a fresh receiver.");
                    }

                    static void Reject(byte[] bytes, Read<T> read)
                    {
                        var retained = new Bundle<T> { Ix = -1 };
                        var target = retained;
                        try
                        {
                            read(bytes, ref target);
                        }
                        catch (FormatException)
                        {
                            if (ReferenceEquals(target, retained) && target.Ix == -1) return;
                            throw new InvalidOperationException("Header rejection changed the receiver.");
                        }
                        throw new InvalidOperationException("Unexpected acceptance of a version table.");
                    }
                }
            }
        }
        """;

    /// <summary>Executes current SDK publication and checks compilation against the older cache surface.</summary>
    /// <param name="references">The reference assemblies and unmodified Core.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER",
            "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"]).WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        var tree = CSharpSyntaxTree.ParseText(Source, parse, "VersionPair.cs");
        var compiler = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true);
        var full = CSharpCompilation.Create("VersionPair", [tree], references, compiler);
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = Verify(driver, full, compatible: true);
        var openOnlySource = Source.Substring(0, Source.IndexOf("public static class Entry", StringComparison.Ordinal)) + """
            public static class Entry
            {
                public static byte[] Write<T>(Bundle<T> value) => LuminPackSerializer.Serialize(value);
                public static int Read<T>(byte[] input, ref Bundle<T> value) =>
                    LuminPackSerializer.Deserialize(input.AsSpan(), ref value);
            }
            """;
        const string closedReader = """
                public static int ReadClosed(byte[] input, ref Bundle<int> value) =>
                    LuminPackSerializer.Deserialize(input.AsSpan(), ref value);

            """;
        var lastClosedTree = tree.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(
            openOnlySource.Insert(openOnlySource.LastIndexOf('}'), closedReader)));
        driver = Verify(driver, full.ReplaceSyntaxTree(tree, lastClosedTree), compatible: true, execute: false);
        var openOnlyTree = tree.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(openOnlySource));
        driver = Verify(driver, full.ReplaceSyntaxTree(tree, openOnlyTree), compatible: false, execute: false);
        driver = Verify(driver, full.ReplaceSyntaxTree(tree, lastClosedTree), compatible: true, execute: false);
        driver = Verify(driver, full, compatible: true, execute: false);

        var core = references.Single(reference => Path.GetFileName(reference.Display) == "LuminPack.Core.dll");
        using var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(core.Display!);
        var cache = assembly.MainModule.GetType("LuminPack.Core.LuminPackVersionMapCache");
        cache.Methods.Remove(cache.Methods.Single(method => method.IsConstructor && method.Parameters.Count == 2));
        assembly.MainModule.Mvid = Guid.NewGuid();
        using var image = new MemoryStream();
        assembly.Write(image);
        var old = MetadataReference.CreateFromImage(image.ToArray(), filePath: "CoreWithoutVersionPair.dll");
        var fallback = full.ReplaceReference(core, old);
        driver = Verify(driver, fallback, compatible: false);
        _ = Verify(driver, full, compatible: true, execute: false);

        var portableParse = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: ["NETSTANDARD2_1", "UNITY_2022_3_OR_NEWER"]);
        var portable = CSharpCompilation.Create("VersionPairPortable",
            [CSharpSyntaxTree.ParseText(Source, portableParse, "VersionPairPortable.cs")], CompatibilityCompilationReferences.Create(), compiler);
        _ = Verify(CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: portableParse),
            portable, compatible: true, execute: false);
        VerifyWriteOnly(references, parse);
        VerifyAliases(references, parse, compiler);
        Console.WriteLine("Passed exact closed/open generic version wire, writer-only slots, incremental reader changes and older Core fallback.");
    }

    /// <summary>Checks writer slots, consumer declarations and model names containing Formatter on a retained driver.</summary>
    /// <param name="references">Platform assemblies and Core.</param>
    /// <param name="parse">Compiler options including interception support.</param>
    /// <param name="compiler">Options for the consumer compilation.</param>
    private static void VerifyAliases(MetadataReference[] references, CSharpParseOptions parse, CSharpCompilationOptions compiler)
    {
        const string source = """
            using System;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly: LuminPackGeneratorOptions(LuminPackRegisterMode.Disabled)]
            namespace Example.Contracts
            {
                [LuminPackable] public sealed class VersionSlot { public string Name = ""; }
                [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
                public sealed class Sample
                {
                    [LuminPackOldName("global::System.Collections.Generic.List")]
                    public string Name = "";
                    public System.Collections.Generic.List<int> Items = new();
                }
                [LuminPackable] public sealed class SampleFormatter { public int Count; }
                [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
                public sealed class Record
                {
                    public System.Version Api = new(1, 2);
                    public VersionSlot Slot = new();
                    public Sample Value = new();
                    public SampleFormatter Other = new();
                }
                public static class Entry
                {
                    public static void Main() { }
                    public static byte[] Write(Record value) => LuminPackSerializer.Serialize(value);
                    public static byte[] WriteVersion(System.Version value) => LuminPackSerializer.Serialize(value);
                    public static byte[] WriteSlot(VersionSlot value) => LuminPackSerializer.Serialize(value);
                    public static byte[] WriteSample(Sample value) => LuminPackSerializer.Serialize(value);
                    public static string WriteJson(Sample value) => LuminPackSerializer.SerializeJson(value);
                    public static void ReadJson(string text, ref Sample value) => LuminPackSerializer.DeserializeJson(text, ref value);
                    public static byte[] WriteFormatter(SampleFormatter value) => LuminPackSerializer.Serialize(value);
                    public static void Read(byte[] bytes, ref Sample value) => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref value);
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, parse, "Models.cs");
        var input = CSharpCompilation.Create("AliasChecks", [tree], references, compiler.WithOutputKind(OutputKind.ConsoleApplication));
        var collision = CSharpSyntaxTree.ParseText("""
            global using SampleWriter = System.String;
            global using Models = System.String;
            global using Generic = System.String;
            global using Unsafe = System.String;
            global using CompilerServices = System.String;
            global using MemoryMarshal = System.String;
            namespace LuminPack
            {
                public static partial class LuminPackSerializer
                {
                    private sealed class SampleReader { }
                    private sealed class VersionWriter { }
                    private sealed class GeneratedExtensions { }
                }
            }
            """, parse, "Conflicts.cs");
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        var before = Check(input, false);
        Check(input.AddSyntaxTrees(collision), true);
        if (!before.SequenceEqual(Check(input, false)))
            throw new InvalidOperationException("Removing consumer alias conflicts did not restore the original source.");

        string[] Check(CSharpCompilation compilation, bool conflict)
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            if (!emitted.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(emitted.Diagnostics)
                    .Where(item => item.Severity == DiagnosticSeverity.Error).Take(8)));
            var trees = driver.GetRunResult().GeneratedTrees;
            var aliases = trees.SelectMany(item => item.GetCompilationUnitRoot().Usings)
                .Select(item => item.Alias?.Name.Identifier.ValueText).ToHashSet();
            if (!trees.Any(item => item.ToString().Contains("class VersionSlotWriter", StringComparison.Ordinal)) ||
                aliases.Contains("VersionSlotWriter") || !aliases.Contains("SampleFormatterWriter") ||
                new[] { "SampleReader", "SampleWriter", "VersionWriter", "Models", "Generic", "GeneratedExtensions" }
                    .Any(name => aliases.Contains(name) == conflict) ||
                conflict && (aliases.Contains("Unsafe") || aliases.Contains("MemoryMarshal") || aliases.Contains("CompilerServices")))
                throw new InvalidOperationException("Unexpected formatter alias selection: " + string.Join(", ", aliases));
            if (trees.Any(item => item.GetText().Lines.Any(line => line.ToString().TakeWhile(char.IsWhiteSpace).Contains('\t'))))
                throw new InvalidOperationException("A generated continuation mixed tabs with spaces.");
            if (!trees.Any(item => item.GetRoot().DescendantTokens().Any(token =>
                token.ValueText == "global::System.Collections.Generic.List")))
                throw new InvalidOperationException("Shortening a qualified name changed a wire name literal.");
            return trees.Select(item => item.ToString()).ToArray();
        }
    }

    /// <summary>Checks shared writer slots, scoped ordinals and restoration of an indirect reader on the retained driver.</summary>
    /// <param name="references">The reference assemblies and Core.</param>
    /// <param name="parse">The generator's SDK parser options.</param>
    private static void VerifyWriteOnly(MetadataReference[] references, CSharpParseOptions parse)
    {
        const string write = """
            public static class Entry
            {
                public static void Main() { }
                private static void Write<T>(ref LuminPackWriter writer, Bundle<T> value) => writer.Write(in value);

                public static byte[] Verify()
                {
                    var item = new Bundle<OldSlot> { Ix = 17, Payload = new OldSlot { Count = 31 } };
                    var bytes = new byte[128];
                    Span<byte> span = bytes;
                    using var state = new LuminPackWriterOptionalState();
                    var writer = new LuminPackWriter(ref span, state);
                    Write(ref writer, item);
                    int second = writer.Position;
                    Write(ref writer, item);
                    if (span[0] != 251 || span[1] >> 4 != 4 || span[second] != 251 || span[second + 1] >> 4 != 5 || span[second + 2] != 0)
                        throw new InvalidOperationException("The scoped schema lost its ordinal.");
                    return span.Slice(0, writer.Position).ToArray();
                }
            }
            """;
        const string read = """
                public static void VerifyRead(byte[] wire)
                {
                    using var state = new LuminPackReaderOptionalState();
                    ReadOnlySpan<byte> source = wire;
                    var reader = new LuminPackReader(ref source, state);
                    Bundle<OldSlot> value = null!;
                    Read(ref reader, ref value);
                    var original = value;
                    Read(ref reader, ref value);
                    if (!ReferenceEquals(original, value) || value.Ix != 17 || value.Payload.Count != 31 || reader.Position != wire.Length)
                        throw new InvalidOperationException("The indirect reader lost the scoped record.");
                }
                private static void Read<T>(ref LuminPackReader reader, ref Bundle<T> item) => reader.Read(ref item);

            """;
        string source = "using LuminPack.Core; using LuminPack.Option;\n" +
            Source.Substring(0, Source.IndexOf("public static class Entry", StringComparison.Ordinal)) + write;
        var tree = CSharpSyntaxTree.ParseText(source, parse, "VersionWriter.cs");
        var input = CSharpCompilation.Create("VersionWriter", [tree], references,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true));
        var readerTree = CSharpSyntaxTree.ParseText(source.Insert(source.LastIndexOf('}'), read), parse, tree.FilePath);
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        byte[]? priorWire = null;
        Verify(input, emitsWriterSlot: true);
        Verify(input.ReplaceSyntaxTree(tree, readerTree), emitsWriterSlot: false);
        Verify(input, emitsWriterSlot: true);
        Verify(input.WithAssemblyName("OtherVersionWriter"), emitsWriterSlot: true);

        void Verify(CSharpCompilation compilation, bool emitsWriterSlot)
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            var shared = output.GetTypeByMetadataName("LuminPack.LuminPackSerializer+VersionSlotWriter");
            var trees = driver.GetRunResult().GeneratedTrees;
            int writers = trees.Count(item => item.ToString().Contains("VersionSlotWriter.Slot", StringComparison.Ordinal));
            int readerSlots = trees.Count(item => item.ToString().Contains("int SlotOf", StringComparison.Ordinal));
            if (emitsWriterSlot ? shared == null || writers < 2 || readerSlots != 0 : shared != null || writers != 0 || readerSlots < 2)
                throw new InvalidOperationException("The shared version writer slot disagrees with the inferred binary operations.");

            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            if (!emitted.Success)
                throw new InvalidOperationException(string.Join(Environment.NewLine, emitted.Diagnostics));
            var entry = Assembly.Load(image.ToArray()).GetType("Entry")!;
            var wire = (byte[])entry.GetMethod("Verify")!.Invoke(null, null)!;
            if (priorWire != null && !wire.AsSpan().SequenceEqual(priorWire))
                throw new InvalidOperationException("Changing the retained operations changed the version record bytes.");
            priorWire = wire;
            if (!emitsWriterSlot)
                entry.GetMethod("VerifyRead")!.Invoke(null, [wire]);
        }
    }

    /// <summary>Checks source selection and executes the fixture's public facade.</summary>
    /// <param name="driver">The actual incremental driver.</param>
    /// <param name="input">The real consumer compilation.</param>
    /// <param name="compatible">Whether this Core exposes the paired cache constructor.</param>
    /// <param name="execute">Whether this fixture has native compiler interception and runs on the test host.</param>
    /// <returns>The completed driver for an incremental reference update.</returns>
    private static GeneratorDriver Verify(GeneratorDriver driver, CSharpCompilation input, bool compatible, bool execute = true)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        using var bytes = new MemoryStream();
        var emit = output.Emit(bytes);
        if (!emit.Success || diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(emit.Diagnostics)));

        var generated = driver.GetRunResult().GeneratedTrees;
        int legacyOwners = generated.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Count(type => type.Identifier.ValueText.StartsWith("Legacy_Version_global_Bundle_", StringComparison.Ordinal) && type.Arity == 0);
        if (legacyOwners != (compatible ? 1 : 0))
            throw new InvalidOperationException("The shared legacy owner was duplicated or left behind after an incremental change.");
        if (generated.Any(tree => tree.ToString().Contains("IsExactAlternate", StringComparison.Ordinal)) != compatible ||
            generated.Any(tree => tree.ToString().Contains("ReadExactVersion", StringComparison.Ordinal)) != compatible)
            throw new InvalidOperationException("The alternate read was emitted for the wrong Core scope.");
        foreach (var tree in generated)
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                         .Where(method => method.Identifier.ValueText == "ReadExactVersion"))
            {
                var symbol = (IMethodSymbol)output.GetSemanticModel(tree).GetDeclaredSymbol(method)!;
                var payload = ((INamedTypeSymbol)symbol.Parameters[1].Type).TypeArguments[0];
                bool usesProfile = payload.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Boolean);
                if (symbol.TypeParameters.Any(parameter => parameter.Name == "TLuminProfile") != usesProfile)
                    throw new InvalidOperationException("Only profile-independent fixed payloads can omit the operation profile.");
            }
        if (execute)
            Assembly.Load(bytes.ToArray()).GetType("Entry")!.GetMethod("Verify")!.Invoke(null, [compatible]);
        return driver;
    }
}
