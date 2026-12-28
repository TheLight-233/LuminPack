using System.Security.Cryptography;
using System.Text;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Projects Core text traversal into Burst while mapping unsupported platform primitives to Core's portable fallback.</summary>
internal static class CoreProjection
{
    // Select current Core paths, including newer overloads behind framework guards.
    // The standalone pointer adapters also use the absence of NET and NETSTANDARD.
    internal static readonly CSharpParseOptions Modern = new(LanguageVersion.Preview, preprocessorSymbols:
        ["NETCOREAPP", "NET5_0_OR_GREATER", "NET6_0_OR_GREATER", "NET7_0_OR_GREATER", "NET8_0_OR_GREATER",
            "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"]);
    private static readonly CSharpParseOptions Portable = new(LanguageVersion.Preview);

    /// <summary>Builds the projected algorithms from the selected Core tree.</summary>
    /// <param name="coreRoot">Authoritative Core source directory.</param>
    /// <param name="files">Checked output files.</param><returns>Whether all projections were validated.</returns>
    internal static bool Generate(string coreRoot, ProjectionFiles files)
    {
        string file = "Utility/Text/StringSerializer.cs";
        var modern = Read(coreRoot, file, Modern);
        var portable = Read(coreRoot, file, Portable);
        string[] methods = ["PreferCustomSimd", "IsUniformUtf8Run", "SerializeAsUtf8", "TryEncodeTinyAscii", "SerializeAsciiRun", "NarrowValidatedLatin1", "TryWidenAscii", "SerializeAsUtf8Slow", "DeserializeFromUtf8", "TranscodeToUtf8", "EncodeAsciiRun", "TranscodeToUtf8Scalar", "TranscodeToUtf16", "IsBmp3", "IsUtf8ContinuationByte", "GetInvalidUtf8SequenceLength", "TryEncodeVectorRun", "MatchesUtf8", "MatchesShortUtf8", "MatchesUtf8Chunks",
            "SerializeUtf16", "CopyShortUtf16", "MatchesAsciiRecord", "MatchesUtf16Record", "MatchesShortUtf16", "MatchesUtf16Payload"];
        var output = new StringBuilder(Header);
        output.AppendLine("    internal static unsafe class CoreStringSerializer\n    {");
        AppendOrigin(output, coreRoot, file);
        foreach (string name in methods)
        {
            foreach (var method in modern.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText == name))
                AppendMethod(output, method);
        }
        foreach (var field in modern.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Skip" || v.Identifier.ValueText.StartsWith("Bmp", StringComparison.Ordinal))))
            output.AppendLine(Rewrite(field));
        const string records = "Utility/Text/StringSerializer.BinaryUtf8.cs";
        AppendOrigin(output, coreRoot, records);
        var binary = Read(coreRoot, records, Modern);
        output.AppendLine(Rewrite(binary.DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == "UseUtf8Runs")));
        foreach (var method in binary.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "EncodeUtf8Record" or "MatchesUtf8Record" or "MatchesNarrowRecord" or
                "MatchesWideRecord" or "IsWideUtf8Record" or "ShouldEncodeRun" or "HasDensePrefix" or "CopyAsciiArm64" or
                "WriteUtf8Run" or "CompareUtf8Run"))
            AppendMethod(output, method);
        const string wideText = "Utility/Text/StringSerializer.Vector512.cs";
        AppendOrigin(output, coreRoot, wideText);
        AppendMethod(output, Read(coreRoot, wideText, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().Single());
        AppendOrigin(output, coreRoot, "Utility/Text/StringSerializer.Latin1.cs");
        foreach (var method in Read(coreRoot, "Utility/Text/StringSerializer.Latin1.cs", Modern).DescendantNodes().OfType<MethodDeclarationSyntax>())
            AppendMethod(output, method);
        output.AppendLine("    }");
        output.AppendLine("    internal static unsafe class CoreUtf8Fallback\n    {");
        AppendOrigin(output, coreRoot, file);
        // Project Core's bounded replacement/final-block loop; complete-capacity dispatch stays in the Core host.
        var fallback = portable.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "SerializeAsUtf8Slow");
        var originalFixed = fallback.Body!.Statements.OfType<FixedStatementSyntax>().Single();
        fallback = fallback.WithIdentifier(SyntaxFactory.Identifier("Encode")).WithBody(SyntaxFactory.Block(originalFixed))
            .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.InternalKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword), SyntaxFactory.Token(SyntaxKind.UnsafeKeyword)));
        string fallbackText = Rewrite(fallback).Replace("TranscodeToUtf8(", "CoreStringSerializer.TranscodeToUtf8Scalar(", StringComparison.Ordinal);
        output.AppendLine(fallbackText);
        output.AppendLine("    }");
        foreach (var item in new[] { ("Internal/ShortAsciiTranscoder.cs", "CoreShortAsciiTranscoder", new[] { "TryEncode", "TryEncodeMedium", "TryEncodeJsonArm64", "NeedsJsonEscape" }), ("Internal/Utf8Latin1Transcoder.cs", "CoreUtf8Latin1Transcoder", new[] { "CreateShuffleMasks", "EncodePrefix", "StoreLane" }), ("Internal/Utf8TwoByteComparer.cs", "CoreUtf8TwoByteComparer", new[] { "Matches" }) })
        {
            var syntax = Read(coreRoot, item.Item1, Modern);
            AppendOrigin(output, coreRoot, item.Item1);
            output.AppendLine("    internal static unsafe class " + item.Item2 + "\n    {");
            if (item.Item2 == "CoreUtf8Latin1Transcoder")
            {
                if (!AppendLatinMasks(output, syntax))
                    return false; }
            else
                foreach (var field in syntax.DescendantNodes().OfType<FieldDeclarationSyntax>())
                    output.AppendLine(Rewrite(field));
            foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => item.Item3.Contains(m.Identifier.ValueText) && m.Identifier.ValueText != "CreateShuffleMasks"))
            {
                AppendMethod(output, method);
            }
            if (item.Item2 == "CoreShortAsciiTranscoder")
                AppendVerbatim(output, coreRoot, "Internal/ShortAsciiTranscoder.Words.cs", "TryEncodeWords");
            output.AppendLine("    }");
        }
        AppendOrigin(output, coreRoot, "Core/Json/LuminPackJsonReader.Capacity.cs");
        output.AppendLine("internal static unsafe class CoreJsonCapacity");
        output.AppendLine("{");
        var capacityNames = new HashSet<string> { "ScanHintArm64", "NarrowHintCharsArm64", "MatchHintArm64", "ScanHintByte", "ScanHintChar", "RemoveEscapedQuotes", "ExactZero64", "ExactZero32", "PackByte64", "PackChar64", "PackByte32", "PackChar32", "CountHintBits", "HintTrailingZero", "FindHintByte", "FindHintChar" };
        foreach (var method in Read(coreRoot, "Core/Json/LuminPackJsonReader.Capacity.cs", Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => capacityNames.Contains(m.Identifier.ValueText)))
            AppendMethod(output, method);
        AppendVerbatim(output, coreRoot, "Core/Json/LuminPackJsonReader.Capacity.cs", "GetQuotePrefix");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreDocument\n{");
        AppendVerbatim(output, coreRoot, "Core/Json/Dom/LuminPackJsonReader.Document.cs",
            "ScanDocumentStringUtf8", "MatchDocumentLiteralUtf16");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreEquality\n{");
        AppendVerbatim(output, coreRoot, "Utility/Memory/LuminPackMarshal.cs", "CompareBytes", "EqualBlocks", "EqualBlock", "Difference64", "Difference128", "BothHalvesZero");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreCollections\n{");
        AppendVerbatim(output, coreRoot, "Code/LuminPackNullableRectangle.cs", "ValidNullableFlags", "ValidStridedPresence");
        AppendVerbatim(output, coreRoot, "Utility/Collections/LuminPackCollectionAccess.PriorityQueue.cs", "AcceptPackedInt32Children");
        AppendVerbatim(output, coreRoot, "Utility/Collections/LuminPackMarshal.DictionaryPairs.cs",
            "CopyPairWord", "CopyVersionPairLanes", "CopyPackedDensePairLanes", "ExpandPairs");
        AppendVerbatim(output, coreRoot, "Utility/Collections/LuminConcurrentBagSnapshot.cs",
            "CanReverseBagVectors", "ReverseElements");
        AppendVerbatim(output, coreRoot, "Utility/Memory/LuminPackMarshal.HashSet.cs",
            "WriteDenseHashSetInt32", "ReadFourDenseHashSetInt32");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreTreePairs\n{");
        AppendVerbatim(output, coreRoot, "Utility/Collections/Trees/LuminTreeStorage.PairKernels.cs",
            "ValidPairFields", "TransferPaddedPairs", "TransferPairWords", "Pack", "Unpack", "CreateMask", "StoreLanes", "LoadLanes", "Shuffle");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreInterleavedPairs\n{");
        AppendVerbatim(output, coreRoot, "Utility/Collections/LuminFrozenConstruction.PairKernels.cs",
            "TransferInterleaved", "TransferInterleavedWords", "SpreadPairFields", "GatherPairFields",
            "ReadInterleavedPrefix", "WriteInterleavedAs", "WriteInterleaved");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreLiteralBytes\n{");
        AppendVerbatim(output, coreRoot, "Internal/JsonLiteralBytes.cs",
            "Copy", "Copy64", "EqualPrefix");
        AppendVerbatim(output, coreRoot, "Core/Json/Dom/LuminJsonDocument.MessageLayout.cs",
            "Matches");
        AppendVerbatim(output, coreRoot, "Core/Json/Dom/LuminJsonDocument.Records.cs", "CopyRecordPrefix");
        output.AppendLine("}");
        if (!KernelProjection.Append(output, coreRoot))
            return false;
        AppendCrypto(output, coreRoot);
        AppendLayout(output, coreRoot);
        LayoutProjection.Append(output, coreRoot);
        WriterProjection.Append(output, coreRoot);
        AppendLatin1Records(output, coreRoot);
        output.AppendLine("}\n#endif");
        string content = output.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
        if (content.Contains("System.Runtime.Intrinsics.", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("A Core intrinsic has no reviewed Burst primitive mapping.");
            return false;
        }
        return files.Add(content);
    }

    internal const string Header = "// <auto-generated/>\n// Generated from LuminPack.Core. Edit the source methods listed below.\n#if LUMINPACK_BURST\nusing System;\nusing System.Buffers;\nusing System.Runtime.CompilerServices;\nusing System.Runtime.InteropServices;\nusing LuminPackJsonWriter = LuminPack.Core.LuminPackJsonWriter;\nusing LuminPackJsonStringScan = LuminPack.Burst.CoreJsonString;\nusing Unsafe = LuminPack.Burst.KernelMemory;\nusing BitOperations = LuminPack.Burst.KernelBits;\nusing Utf8 = LuminPack.Burst.PortableUtf8;\nusing Ascii = LuminPack.Burst.PortableAscii;\nnamespace LuminPack.Burst\n{\nusing Utf8Runs = global::LuminPack.Burst.CoreUtf8Runs;\nusing Internal = global::LuminPack.Burst;\nusing LuminPackMarshal = global::LuminPack.Burst.KernelMemory;\n";

    /// <summary>Projects compact-record kernels directly from Core without framing or allocation ownership.</summary>
    /// <param name="output">Generated declarations.</param><param name="root">Authoritative Core root.</param>
    private static void AppendLatin1Records(StringBuilder output, string root)
    {
        const string file = "Utility/Text/StringSerializer.Latin1Record.cs";
        AppendOrigin(output, root, file);
        output.AppendLine("internal static unsafe class CoreLatin1Records\n{");
        var methods = Read(root, file, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        bool hasSpanClassifier = methods.Any(m => m.Identifier.ValueText == "IsLatin1" &&
            m.ParameterList.Parameters.FirstOrDefault()?.Type is GenericNameSyntax { Identifier.ValueText: "ReadOnlySpan" });
        foreach (var method in methods.Where(m => m.Identifier.ValueText is "IsLatin1" or "IsLatin1Range" or "IsLatin1Long" or "TryNarrowLatin1" or "TryNarrowLatin1Long" or "PackLatin1" or "WritePackedLatin1" or "WidenLatin1" or "WidenShortLatin1" or "WidenFourLatin1" or "WidenLatin1Long" or "WidenLatin1Block" or "MatchesLatin1" or "MatchesLatin1Long"
            or "Utf16RecordPayload" or "Latin1Header" or "WriteUtf16RecordPayload" or "TryWriteShortUtf16RecordPayload"
            or "WriteSmallUtf16Payload" or "WriteUtf16RecordPayloadSlow" or "WriteLongUtf16RecordPayload"
            or "WriteLongUtf16Blocks" or "WriteRawUtf16RecordPayload" or "WriteMediumUtf16RecordPayload128"
            or "WriteMediumUtf16RecordPayload256" or "CopyMediumUtf16PayloadOutlined" or "CopyMediumUtf16Payload"
            or "TryNarrowLatin1Block64" or "WidenLatin1Block128" or "Latin1Difference"
            or "WidenEightLatin1" or "MatchesShortLatin1" or "Latin1Medium"))
        {
            // Mapping the string forwarder to a span would duplicate the canonical span overload.
            if (hasSpanClassifier && method.Identifier.ValueText == "IsLatin1" &&
                method.ParameterList.Parameters.FirstOrDefault()?.Type is PredefinedTypeSyntax type && type.Keyword.IsKind(SyntaxKind.StringKeyword))
                continue;
            var projected = method.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.InternalKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword), SyntaxFactory.Token(SyntaxKind.UnsafeKeyword)));
            output.AppendLine(Rewrite(projected).Replace("string value", "ReadOnlySpan<char> value", StringComparison.Ordinal).Replace("value.AsSpan()", "value", StringComparison.Ordinal));
        }
        const string writer = "Core/LuminPackWriter.Strings.cs";
        AppendOrigin(output, root, writer);
        foreach (var method in Read(root, writer, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "WriteShortUtf16Record" or "WriteMediumUtf16Record" or "TryWriteShortLatin1Pair" or "TryWriteLatin1Pair" or "StoreShortLatin1"))
        {
            string code = Rewrite(method).Replace("private static ", "internal static ")
                .Replace("Write(ref ", "KernelMemory.WriteUnaligned(ref ")
                .Replace("CoreStringSerializer.Latin1Header(", "Latin1Header(")
                .Replace("CoreStringSerializer.Utf16RecordPayload(", "Utf16RecordPayload(")
                .Replace("CoreStringSerializer.WriteMediumUtf16RecordPayload128(", "WriteMediumUtf16RecordPayload128(");
            foreach (string name in new[] { "value", "first", "second" })
                code = code.Replace("string " + name, "ReadOnlySpan<char> " + name)
                    .Replace($"Unsafe.AsRef(in {name}.GetPinnableReference())", $"MemoryMarshal.GetReference({name})");
            output.AppendLine(code);
        }
        AppendVerbatim(output, root, "Core/LuminPackReader.Strings.cs", "ValidateTokenSurrogatesAvx2");
        output.AppendLine("}");
    }

    /// <summary>Evaluates the exact Core table builder and emits a Burst-supported primitive constant array.</summary>
    /// <param name="output">The generated source.</param><param name="syntax">The authoritative table builder syntax.</param>
    /// <returns>Whether the original builder compiled and its constants were generated.</returns>
    private static bool AppendLatinMasks(StringBuilder output, SyntaxNode syntax)
    {
        var builder = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "CreateShuffleMasks");
        string source = "using System; using System.Runtime.Intrinsics; public static class MaskFactory { " + builder.ToFullString() + " public static byte[] Flatten() { var vectors = CreateShuffleMasks(); var bytes = new byte[vectors.Length * 16]; for (int i=0; i<vectors.Length; i++) vectors[i].CopyTo(bytes.AsSpan(i*16,16)); return bytes; } }";
        if (!EvaluateMasks(source, out byte[] bytes))
            return false;
        output.AppendLine("private static readonly ulong[] ShuffleMaskWords = new ulong[] {");
        for (int offset = 0; offset < bytes.Length; offset += 8)
            output.Append("0x").Append(MaskProjection.ReadMaskWord(bytes.AsSpan(offset, 8)).ToString("X16")).Append("UL,");
        output.AppendLine("};");
        output.AppendLine("/// <summary>Loads a constant mask evaluated from Core's original table builder.</summary><param name=\"index\">Eight-character classification.</param><returns>The exact original sixteen mask bytes.</returns>\nprivate static Vector128<byte> ReadShuffleMask(uint index) => Vector128.Create(ShuffleMaskWords[index * 2], ShuffleMaskWords[index * 2 + 1]).AsByte();");
        return true;
    }

    /// <summary>Compiles the original Core table factories in a collectible context.</summary>
    /// <param name="source">A standalone factory exposing Flatten.</param>
    /// <param name="bytes">Flattened masks in table order.</param>
    /// <returns>Whether compilation succeeded.</returns>
    internal static bool EvaluateMasks(string source, out byte[] bytes)
    {
        bytes = [];
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("CoreMaskProjection", [CSharpSyntaxTree.ParseText(source, Modern)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            Console.Error.WriteLine("Core mask projection failed: " + string.Join("\n", result.Diagnostics));
            return false; }
        stream.Position = 0;
        var context = new AssemblyLoadContext("Core mask projection", isCollectible: true);
        try
        {
            bytes = (byte[])context.LoadFromStream(stream).GetType("MaskFactory")!.GetMethod("Flatten")!.Invoke(null, null)!; }
        finally
        {
            context.Unload(); }
        return true;
    }

    /// <summary>Projects the existing one-, two- and four-block cipher dispatch and round bodies.</summary>
    /// <param name="output">The generated source.</param><param name="root">The fixed Core source root.</param>
    private static void AppendCrypto(StringBuilder output, string root)
    {
        const string file = "Cryptography/ChaCha20.cs";
        var syntax = Read(root, file, Modern);
        AppendOrigin(output, root, file);
        output.AppendLine("internal static unsafe class CoreChaCha20\n{");
        foreach (var field in syntax.DescendantNodes().OfType<FieldDeclarationSyntax>())
            foreach (var variable in field.Declaration.Variables.Where(v => v.Identifier.ValueText is "UseSse2" or "UseAvx2" or "UseAvx512"))
                output.AppendLine($"private static bool {variable.Identifier} => {variable.Initializer!.Value};");
        foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            string name = method.Identifier.ValueText;
            if (name is "Initialize" or "LoadKeyStore")
                continue;
            AppendMethod(output, method);
        }
        output.AppendLine("}");
    }

    /// <summary>Projects Core's layout plan and shuffle prefix with unmanaged descriptors replacing owned managed arrays.</summary>
    /// <param name="output">The generated source.</param><param name="root">The fixed Core source root.</param>
    private static void AppendLayout(StringBuilder output, string root)
    {
        const string file = "Utility/Layout/LuminLayout.cs";
        var syntax = Read(root, file, Modern);
        var type = syntax.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "LuminLayout");
        AppendOrigin(output, root, file);
        output.AppendLine("internal unsafe struct CoreLayout\n{");
        foreach (var field in type.Members.OfType<FieldDeclarationSyntax>().Where(f => !f.Declaration.Variables.Any(v => v.Identifier.ValueText is "_segments" or "_grouped")))
            output.AppendLine(Rewrite(field).Replace("readonly ", "", StringComparison.Ordinal));
        var constructor = type.Members.OfType<ConstructorDeclarationSyntax>().Single();
        // Grouped layouts stay in Core. Remove their guards too so they cannot capture the following return.
        var grouped = constructor.Body!.DescendantNodes().OfType<ExpressionStatementSyntax>()
            .Where(statement => statement.Expression is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "_grouped" } })
            .Select(statement => statement.Parent is IfStatementSyntax { Else: null } guard ? (StatementSyntax)guard : statement);
        string body = Rewrite(constructor.Body.RemoveNodes(grouped, SyntaxRemoveOptions.KeepNoTrivia)!);
        body = body.Replace("LuminLayoutPlan.Create", "CoreLayoutPlan.Create", StringComparison.Ordinal);
        body = body.Replace("_segments = BuildSegments(source, destination);", "int segmentCount = CountSegments(source, destination, out _);", StringComparison.Ordinal)
            .Replace("_segments.Length", "segmentCount", StringComparison.Ordinal);
        output.AppendLine("/// <summary>Builds Core's shuffle plan over complete native offset descriptors.</summary><param name=\"source\">Source offsets.</param><param name=\"sourceStride\">Input stride.</param><param name=\"destination\">Destination offsets.</param><param name=\"destinationStride\">Output stride.</param><param name=\"allowVectors\">Original vector policy.</param>");
        output.AppendLine("internal void Initialize(ReadOnlySpan<int> source, int sourceStride, ReadOnlySpan<int> destination, int destinationStride, bool allowVectors) " + body);
        // The cached descriptor must copy the same assignments as the freshly computed plan.
        var assignments = constructor.Body.Statements.OfType<ExpressionStatementSyntax>()
            .Where(statement => statement.Expression is AssignmentExpressionSyntax
                { Left: IdentifierNameSyntax { Identifier.ValueText: not ("_segments" or "_grouped" or "_sourceStride" or "_destinationStride") } });
        output.AppendLine("/// <summary>Loads a precomputed layout descriptor.</summary><param name=\"plan\">Pinned Core plan.</param>");
        output.AppendLine("internal void Initialize(in global::LuminPack.Utility.LuminLayoutPlan plan) {");
        output.AppendLine("    if (!Simd128.CanShuffle) return;");
        output.AppendLine("    _sourceStride = plan.SourceStride;");
        output.AppendLine("    _destinationStride = plan.DestinationStride;");
        foreach (var statement in assignments)
            output.Append("    ").AppendLine(Rewrite(statement));
        output.AppendLine("}");
        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText is "CountSegments" or "EndOfRun"))
            AppendMethod(output, method);
        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.ValueText is "Shuffle" or "Blocks" or "Prefix"))
            output.AppendLine(Rewrite(method).Replace("private ", "internal ", StringComparison.Ordinal));
        output.AppendLine("}");
        const string planFile = "Utility/Layout/LuminLayoutPlan.cs";
        AppendOrigin(output, root, planFile);
        var planSyntax = Read(root, planFile, Modern).DescendantNodes().OfType<StructDeclarationSyntax>().Single();
        output.AppendLine(Rewrite(planSyntax).Replace("LuminLayoutPlan", "CoreLayoutPlan", StringComparison.Ordinal));
        const string wideFile = "Utility/Layout/Simd/LuminByteShuffle.cs";
        AppendOrigin(output, root, wideFile);
        output.AppendLine("internal static unsafe class CoreByteShuffle\n{");
        foreach (var method in Read(root, wideFile, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>())
            AppendMethod(output, method);
        output.AppendLine("}");
    }

    /// <summary>Reads a selected conditional Core syntax tree.</summary>
    /// <param name="root">The Core source root.</param><param name="file">The relative source path.</param><param name="options">The desired original target branch.</param>
    /// <returns>The selected syntax.</returns>
    internal static SyntaxNode Read(string root, string file, CSharpParseOptions options) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)), options).GetRoot();

    /// <summary>Records the exact originating source content.</summary>
    /// <param name="output">The generated source.</param><param name="root">The source root.</param><param name="file">The Core relative file.</param>
    internal static void AppendOrigin(StringBuilder output, string root, string file) => output.Append("// Core source SHA256: ").Append(file).Append(' ').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, file))))).Append('\n');

    /// <summary>Copies complete active algorithm bodies with only the declaration visibility changed.</summary>
    /// <param name="output">Generated class.</param><param name="root">Core source root.</param>
    /// <param name="file">Relative Core file.</param><param name="names">Methods with mapped primitive dependencies.</param>
    internal static void AppendVerbatim(StringBuilder output, string root, string file, params string[] names)
    {
        AppendOrigin(output, root, file);
        var methods = Read(root, file, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        foreach (string name in names)
        {
            var source = methods.Single(m => m.Identifier.ValueText == name);
            var active = (MethodDeclarationSyntax)new RemoveInactiveBranches().Visit(source)!;
            // Core JIT hints are not part of the algorithm and reference internal Core attributes.
            if (active.AttributeLists.ToString().Contains("LuminPackJit", StringComparison.Ordinal))
                active = active.WithAttributeLists(default).WithLeadingTrivia(active.GetLeadingTrivia());
            var emitted = active.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.InternalKeyword),
                SyntaxFactory.Token(SyntaxKind.StaticKeyword))).NormalizeWhitespace().ToFullString();
            var parsed = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(emitted)!;
            if (!SyntaxFactory.AreEquivalent(source.Body, parsed.Body) ||
                !SyntaxFactory.AreEquivalent(source.ExpressionBody, parsed.ExpressionBody))
            {
                Console.Error.WriteLine($"Projected algorithm diverged from {file}::{name}.");
                Environment.Exit(1);
            }
            output.AppendLine(emitted);
        }
    }

    /// <summary>Projects one unchanged Core method body with primitive substitutions.</summary>
    /// <param name="output">The generated source.</param><param name="method">The original method.</param>
    private static void AppendMethod(StringBuilder output, MethodDeclarationSyntax method)
    {
        method = method.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.InternalKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword), SyntaxFactory.Token(SyntaxKind.UnsafeKeyword)));
        output.AppendLine(Rewrite(method));
    }

    /// <summary>Maps native primitives while retaining the width checks selected by Core.</summary>
    /// <param name="node">The selected Core declaration.</param><returns>The mapped source.</returns>
    internal static string Rewrite(SyntaxNode node)
    {
        string text = new ProjectionRewriter().Visit(node)!.NormalizeWhitespace().ToFullString();
        return text.Replace("global::LuminPack.Internal.ShortAsciiTranscoder", "CoreShortAsciiTranscoder", StringComparison.Ordinal)
            .Replace("global::LuminPack.Internal.Utf8Latin1Transcoder", "CoreUtf8Latin1Transcoder", StringComparison.Ordinal)
            .Replace("Internal.Simd128.", "Simd128.", StringComparison.Ordinal)
            .Replace("Utf8TwoByteComparer", "CoreUtf8TwoByteComparer", StringComparison.Ordinal)
            .Replace("StringSerializer.", "CoreStringSerializer.", StringComparison.Ordinal)
            .Replace(" | LuminPackJit.Optimized", string.Empty, StringComparison.Ordinal)
            .Replace("LuminPackMarshal.MemoryCompare(", "CoreEquality.CompareBytes(", StringComparison.Ordinal)
            .Replace("LuminByteShuffle.", "CoreByteShuffle.", StringComparison.Ordinal)
            .Replace("masks.Fill(0xFF)", "KernelMemory.InitBlockUnaligned(ref MemoryMarshal.GetReference(masks), 0xFF, (uint)masks.Length)", StringComparison.Ordinal)
            .Replace("string text", "ReadOnlySpan<char> text", StringComparison.Ordinal)
            .Replace("Serialize<LuminPackUtf8LengthOptions>(", "SerializeAsUtf8(")
            .Replace("!MemoryMarshal.AsBytes(value).Overlaps(destination)", "KernelMemory.Disjoint(value, destination)")
            .Replace("text.AsSpan(matched)", "text.Slice(matched)")
            .Replace("encoded.Slice(0, written).SequenceEqual(bytes)", "KernelMemory.SequenceEqual<byte>(encoded.Slice(0, written), bytes)")
            .Replace("buffer.Slice(0, used).SequenceEqual(bytes.Slice(0, used))", "KernelMemory.SequenceEqual<byte>(buffer.Slice(0, used), bytes.Slice(0, used))")
            .Replace("text.AsSpan()", "text", StringComparison.Ordinal)
            .Replace("LuminPackReader.Read<", "KernelMemory.ReadUnaligned<", StringComparison.Ordinal)
            .Replace("global::LuminPack.Core.KernelMemory.", "KernelMemory.", StringComparison.Ordinal)
            .Replace("LuminPackWriter.Write(", "KernelMemory.WriteUnaligned(", StringComparison.Ordinal)
            .Replace("encoded.Slice(0, written).SequenceEqual(bytes.Slice(0, written))", "KernelMemory.SequenceEqual<byte>(encoded.Slice(0, written), bytes.Slice(0, written))", StringComparison.Ordinal)
            .Replace("decoded.Slice(0, written).SequenceEqual(text)", "KernelMemory.SequenceEqual<char>(decoded.Slice(0, written), text)", StringComparison.Ordinal)
            .Replace("Deserialize<LuminPackUtf8LengthOptions>", "Utf8.ToUtf16", StringComparison.Ordinal)
            .Replace("Unsafe.CopyBlockUnaligned", "KernelMemory.CopyBlockUnaligned", StringComparison.Ordinal);
    }

    /// <summary>Maps primitive operations and table access without removing ISA branches.</summary>
    private sealed class ProjectionRewriter : CSharpSyntaxRewriter
    {
        /// <inheritdoc/>
        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.ToString() == "global::System.Runtime.Intrinsics.X86.Avx2")
                return SyntaxFactory.IdentifierName("Avx2").WithTriviaFrom(node);
            if (node.ToString() == "global::System.Runtime.Intrinsics.X86.Sse2")
                return SyntaxFactory.IdentifierName("Sse2").WithTriviaFrom(node);
            return base.VisitMemberAccessExpression(node);
        }

        /// <inheritdoc/>
        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax name } && name.Identifier.ValueText == "ReadUnaligned" && name.TypeArgumentList.Arguments.SingleOrDefault() is GenericNameSyntax vector && vector.Identifier.ValueText is "Vector128" or "Vector256")
                return node.WithExpression(SyntaxFactory.ParseExpression(vector.Identifier.ValueText + ".ReadUnaligned" + vector.TypeArgumentList));
            return base.VisitInvocationExpression(node);
        }

        /// <inheritdoc/>
        public override SyntaxNode? VisitElementAccessExpression(ElementAccessExpressionSyntax node)
        {
            if (node.Expression.ToString() == "ShuffleMasks")
                return SyntaxFactory.InvocationExpression(SyntaxFactory.IdentifierName("ReadShuffleMask"), SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(node.ArgumentList.Arguments[0])));
            return base.VisitElementAccessExpression(node);
        }
        /// <inheritdoc/>
        public override SyntaxNode? VisitAttributeList(AttributeListSyntax node)
        {
            var attributes = node.Attributes.Where(a => a.Name.ToString() != "SkipLocalsInit");
            return attributes.Any() ? base.VisitAttributeList(node.WithAttributes(SyntaxFactory.SeparatedList(attributes))) : null;
        }

        /// <inheritdoc/>
        public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia) => trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia) ? default : base.VisitTrivia(trivia);
    }
}
