using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Checks the emitted algorithms against a separate parse of the current Core framework, without invoking the projector.</summary>
internal sealed class ProjectionAudit(string root)
{
    // Do not reuse the generator's symbol list. A stale preprocessor selection must fail this check.
    private static readonly CSharpParseOptions Framework = new(LanguageVersion.Preview,
        preprocessorSymbols: Enumerable.Range(5, Environment.Version.Major - 4)
            .Select(i => $"NET{i}_0_OR_GREATER").Append("NETCOREAPP").Append("LUMINPACK_BURST"));
    private static readonly CSharpParseOptions PortableHash = Framework.WithPreprocessorSymbols(
        Framework.PreprocessorSymbolNames.Append("LUMINPACK_XXHASH3_PORTABLE"));
    private readonly Dictionary<(string File, bool Portable), SyntaxNode> _sources = new();
    private readonly List<string> _rows = new();
    private readonly HashSet<(string, int)> _projected = new();

    /// <summary>Checks for previously unclassified SIMD entry points across Core.</summary>
    /// <param name="path">Optional report path.</param><returns>Whether every owner is known.</returns>
    internal bool CheckInventory(string? path) => SimdInventory.Check(root, Framework, _projected, path);

    /// <summary>Checks overload identity, parameter types, returns and all active body tokens.</summary>
    /// <param name="content">A complete generated file.</param><returns>Whether all emitted methods match.</returns>
    internal bool Check(string content)
    {
        var generated = CSharpSyntaxTree.ParseText(content, Framework).GetRoot();
        var origins = Regex.Matches(content, @"^ *// Core source SHA256: (\S+) ", RegexOptions.Multiline);
        var used = new HashSet<MethodDeclarationSyntax>();
        var selected = new HashSet<(string File, string Name)>();
        bool valid = CheckMemoryMappings(generated);
        foreach (var method in generated.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            string owner = ((TypeDeclarationSyntax)method.Parent!).Identifier.ValueText;
            string name = method.Identifier.ValueText;
            var origin = origins.LastOrDefault(mark => mark.Index < method.SpanStart);
            if (origin == null)
            {
                Console.Error.WriteLine($"Missing Core origin for {owner}.{name}.");
                return false;
            }
            string file = origin.Groups[1].Value;
            var source = Read(file, name);
            string label = owner + "." + name;
            string actual = Tokens(method.Body ?? (SyntaxNode)method.ExpressionBody!);
            string? adapter = Adapter(label, method, source);
            if (adapter != null)
            {
                if (actual != adapter)
                {
                    Console.Error.WriteLine($"Unreviewed adapter change in {label}.");
                    valid = false;
                }
                _rows.Add($"{file}\t{label}\tadapter");
                continue;
            }

            selected.Add((file, name));
            var matches = source.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == name && !used.Contains(m) &&
                    Map(Signature(m), name) == Signature(method)).ToArray();
            var original = matches.SingleOrDefault(m =>
            {
                string expected = Tokens(m.Body ?? (SyntaxNode)m.ExpressionBody!);
                return actual == expected || actual == Map(expected, name);
            });
            if (original == null)
            {
                Console.Error.WriteLine($"No matching Core body for {file} -> {label}{method.ParameterList}.");
                valid = false;
                continue;
            }
            used.Add(original);
            _projected.Add((file, original.SpanStart));
            string kind = Tokens(original.Body ?? (SyntaxNode)original.ExpressionBody!) == actual &&
                Signature(original) == Signature(method) ? "identical" : "mapped";
            int line = original.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            _rows.Add($"{file}:{line}\t{label}{Tokens(original.ParameterList)}\t{kind}");
        }

        foreach (var (file, name) in selected)
        {
            foreach (var original in Read(file, name).DescendantNodes().OfType<MethodDeclarationSyntax>()
                         .Where(m => m.Identifier.ValueText == name && !used.Contains(m)))
            {
                // A string facade becomes the exact same signature as the projected span overload.
                if (name == "IsLatin1" && Tokens(original.ParameterList) == "( string value )" &&
                    original.ExpressionBody != null && Tokens(original.ExpressionBody) == "=> IsLatin1 ( value . AsSpan ( ) )")
                    continue;
                Console.Error.WriteLine($"Missing Core overload {file} -> {name}{original.ParameterList}.");
                valid = false;
            }
        }
        return valid;
    }

    /// <summary>Checks the memory aliases separately because changing a using directive leaves every method token intact.</summary>
    /// <param name="generated">Active Burst source.</param>
    /// <returns>Whether all unaligned operations use the native copy or vector mappings.</returns>
    private static bool CheckMemoryMappings(SyntaxNode generated)
    {
        var aliases = generated.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(directive => directive.Alias != null &&
                directive.Name?.ToString() is "LuminPack.Burst.KernelMemory" or "global::LuminPack.Burst.KernelMemory")
            .Select(directive => directive.Alias!.Name.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        foreach (var access in generated.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            string name = access.Name.Identifier.ValueText;
            if (name is not ("ReadUnaligned" or "WriteUnaligned" or "CopyBlockUnaligned" or "InitBlockUnaligned" or "ReadWord"))
                continue;
            string receiver = access.Expression.ToString();
            if (receiver == "KernelMemory" || aliases.Contains(receiver) ||
                (name == "ReadUnaligned" && receiver is "Vector128" or "Vector256" or "Vector512"))
                continue;
            string? owner = access.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText;
            Console.Error.WriteLine($"Unmapped memory operation in {owner} at line {access.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {access}.");
            return false;
        }
        return true;
    }

    /// <summary>Reports every checked overload and its source location.</summary>
    /// <param name="path">Optional tab-separated report path.</param>
    internal void Report(string? path)
    {
        if (path != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllLines(path, _rows.Prepend("Core source\tBurst method\tComparison"));
        }
        Console.WriteLine($"Checked {_rows.Count} projected methods against Core: " +
            string.Join(", ", _rows.GroupBy(row => row.Split('\t')[2]).Select(group => $"{group.Count()} {group.Key}")) + ".");
    }

    /// <summary>Reads a Core file once, preserving all active tokens.</summary>
    /// <param name="file">Core-relative path.</param>
    /// <param name="name">The projected method, which may select a portable Core branch.</param>
    /// <returns>Current framework syntax, with the portable XXH3 byte swap where required.</returns>
    private SyntaxNode Read(string file, string name)
    {
        var key = (file, file == "Internal/XxHash3Algorithm.cs" && name == "ReverseBytes");
        if (!_sources.TryGetValue(key, out var syntax))
        {
            syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file)), key.Item2 ? PortableHash : Framework).GetRoot();
            _sources.Add(key, syntax);
        }
        return syntax;
    }

    /// <summary>Preserves token boundaries while ignoring trivia and inactive branches.</summary>
    /// <param name="node">Active syntax.</param><returns>Token sequence.</returns>
    private static string Tokens(SyntaxNode node) => string.Join(" ", node.DescendantTokens().Select(t => t.Text));

    /// <summary>Includes generic constraints, default values, parameter modifiers and return types.</summary>
    /// <param name="method">One overload.</param><returns>Signature independent of accessibility.</returns>
    private static string Signature(MethodDeclarationSyntax method) =>
        Tokens(method.ReturnType) + " " + (method.TypeParameterList == null ? "" : Tokens(method.TypeParameterList)) +
        Tokens(method.ParameterList) + string.Concat(method.ConstraintClauses.Select(Tokens));

    /// <summary>Validates table accessors, the portable encoder and host-owned layout descriptors separately.</summary>
    /// <param name="label">Generated member.</param><param name="method">Generated declaration.</param>
    /// <param name="source">Originating Core source.</param><returns>Required tokens for an adapter, otherwise null.</returns>
    private string? Adapter(string label, MethodDeclarationSyntax method, SyntaxNode source)
    {
        if (label is "CoreUtf8Latin1Transcoder.ReadShuffleMask" or "CoreUtf8Runs.Utf8Mask")
        {
            string table = label == "CoreUtf8Runs.Utf8Mask" ? "Utf8Masks" : "ShuffleMaskWords";
            return $"=> Vector128 . Create ( {table} [ index * 2 ] , {table} [ index * 2 + 1 ] ) . AsByte ( )";
        }
        if (label == "CoreUtf8Fallback.Encode")
        {
            var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Utility/Text/StringSerializer.cs"))).GetRoot();
            var portable = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "SerializeAsUtf8Slow");
            string loop = Tokens(portable.Body!.Statements.OfType<FixedStatementSyntax>().Single());
            return "{ " + loop.Replace("TranscodeToUtf8 (", "CoreStringSerializer . TranscodeToUtf8Scalar (") + " }";
        }
        if (label != "CoreLayout.Initialize")
            return null;
        var constructor = source.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single(c => c.Identifier.ValueText == "LuminLayout");
        string body = Tokens(constructor.Body!);
        if (method.ParameterList.Parameters.Count == 1)
        {
            int start = body.IndexOf("_mode = plan", StringComparison.Ordinal);
            int end = body.LastIndexOf("_grouped =", StringComparison.Ordinal);
            return "{ if ( ! Simd128 . CanShuffle ) return ; _sourceStride = plan . SourceStride ; " +
                "_destinationStride = plan . DestinationStride ; " + body[start..end] + "}";
        }
        return body.Replace("_segments = BuildSegments ( source , destination )", "int segmentCount = CountSegments ( source , destination , out _ )")
            .Replace("_segments . Length", "segmentCount").Replace("Internal . Simd128", "Simd128")
            .Replace("LuminLayoutPlan . Create", "CoreLayoutPlan . Create")
            .Replace("if ( Math . Max ( sourceStride , destinationStride ) > 32 ) ", "")
            .Replace("_grouped = LuminGroupedLayout . Create ( source , sourceStride , destination , destinationStride ) ; ", "");
    }

    /// <summary>Allows only reviewed primitive substitutions. Conditions, arithmetic and traversal must survive intact.</summary>
    /// <param name="value">Original Core tokens.</param><param name="name">Method name.</param><returns>Expected tokens.</returns>
    private static string Map(string value, string name)
    {
        if (name is "IsZeroBigIntegerMagnitude" or "ComplementBigIntegerMagnitude")
            value = value.Replace("Vector <", "Vector128 <").Replace("Vector .", "Vector128 .");
        if (name == "HashInternalLoop")
            value = value.Replace("Debug . Assert ( length > 240 ) ; ", "");
        if (name is "WriteShortUtf16Record" or "WriteMediumUtf16Record" or "TryWriteShortLatin1Pair" or "TryWriteLatin1Pair" or "StoreShortLatin1")
        {
            value = value.Replace("Write ( ref ", "KernelMemory . WriteUnaligned ( ref ")
                .Replace("StringSerializer . Latin1Header (", "Latin1Header (")
                .Replace("StringSerializer . Utf16RecordPayload (", "Utf16RecordPayload (")
                .Replace("StringSerializer . WriteMediumUtf16RecordPayload128 (", "WriteMediumUtf16RecordPayload128 (");
            foreach (string arg in new[] { "value", "first", "second" })
                value = value.Replace("string " + arg, "ReadOnlySpan < char > " + arg)
                    .Replace($"Unsafe . AsRef ( in {arg} . GetPinnableReference ( ) )", $"MemoryMarshal . GetReference ( {arg} )");
        }
        if (name == "DecodeMixedLiteral")
            value = value.Replace("ref ulong table = ref MemoryMarshal . GetArrayDataReference ( Utf8Runs . Compaction . Retained ) ; ", "")
                .Replace("ref table , ", "");
        if (name is "IndexOfSpecial" or "IndexOfSpecialInRun")
            value = Regex.Replace(value, @"input \. IndexOfAny \( (NumberCharLookup \. Utf(8|16) \. StringSpecial|LuminPackJsonWriter \. StringEscape(Bytes|Characters)) \)",
                    "PortableSearch . IndexOfSpecial ( input )")
                .Replace("input . Slice ( prefix ) . IndexOfAny ( LuminPackJsonWriter . StringEscapeCharacters )",
                    "PortableSearch . IndexOfSpecial ( input . Slice ( prefix ) )")
                .Replace("MemoryMarshal . Cast < char , ushort >", "PortableSearch . Units");
        if (name == "DocumentAsciiPrefix")
            value = Regex.Replace(value.Replace("ref byte stops = ref MemoryMarshal . GetReference ( DocumentStops ) ; ", "")
                    .Replace("Unsafe . Add ( ref stops , first )", "DocumentStops [ first ]"),
                @"Unsafe \. Add \( ref stops , (Unsafe \. Add \( ref first , \d+ \)) \)", "DocumentStops [ $1 ]");
        if (name == "DecodeEscapedBlocks")
            value = value.Replace("ref ulong table = ref MemoryMarshal . GetArrayDataReference ( Utf8Runs . Compaction . Retained ) ; ", "")
                .Replace("Vector128 . LoadUnsafe ( ref MemoryMarshal . GetReference ( \"r/tf//\\\"\\\\////n/b/\"u8 ) )",
                    "Vector128 . Create ( 0x5C222F2F66742F72UL , 0x2F622F6E2F2F2F2FUL ) . AsByte ( )")
                .Replace("Vector128 . LoadUnsafe ( ref MemoryMarshal . GetReference ( \"\\r\\0\\t\\f\\0/\\\"\\\\\\0\\0\\0\\0\\n\\0\\b\\0\"u8 ) )",
                    "Vector128 . Create ( 0x5C222F000C09000DUL , 0x0008000A00000000UL ) . AsByte ( )")
                .Replace("Unsafe . Add ( ref table , left )", "Utf8Runs . Utf8Masks [ 1024u + left ]")
                .Replace("Unsafe . Add ( ref table , starts >> 8 )", "Utf8Runs . Utf8Masks [ 1024u + ( starts >> 8 ) ]")
                .Replace("Utf8EscapeTables . Simple [", "Simple [").Replace("HexDigits . Values [", "Hex [")
                .Replace("ReadEscapeHex (", "PortableSearch . ReadEscapeHex (");
        if (name is "TryWriteNarrowUtf8" or "WritePairGroup" or "WriteAsciiEscapeRun" or "TryWriteUtf8Pairs" or
            "TryWriteUtf8Triples" or "StoreMixedGroup" or "TryWriteVariableUtf8" or "TryWriteMixedUtf8" or
            "TryWriteNarrowArm64" or "EncodeAsciiPrefixArm64" or "TryWritePairsArm64" or "WriteNarrowGroupArm64" or "TryWriteVariableArm64")
        {
            value = Regex.Replace(value, @"ref var table = ref MemoryMarshal \. GetArrayDataReference \( (Utf8Runs \. )?(MixedShuffle|PairShuffle|Arm64PairShuffle) \. Table \) ; ", "")
                .Replace("ref Vector128 < byte > table , ", "").Replace("Unsafe . Add ( ref table , ( nuint ) mask )", "Utf8Runs . Utf8Mask ( mask )")
                .Replace("ref table , ", "").Replace("Owner is null", "! Window . Owned")
                .Replace("HasUtf8Window (", "Window . Fits (").Replace("Advance (", "Window . Advance (")
                .Replace("( int ) Unsafe . ByteOffset ( ref Cursor , ref _end )", "Window . Capacity")
                .Replace("ShortAsciiTranscoder .", "CoreShortAsciiTranscoder .")
                .Replace("Utf8Runs . PairShuffle . Table [ mask ]", "Utf8Runs . Utf8Mask ( 256u + mask )")
                .Replace("Internal . Simd128 .", "Simd128 .").Replace("new byte [  ]", "stackalloc byte [  ]");
        }
        if (name is "EncodeShortWidthsArm64" or "DecodeShortWidthsArm64" or "TryPackArm64" or "WritePairGroupArm64" or
            "EncodeMixedArm64" or "DecodeMixedArm64" or "DecodeMixedBlockArm64")
            value = MapTables(value, name);
        if (name == "EncodePrefix")
            value = Regex.Replace(value, @"ShuffleMasks \[ ([^\]]+) \]", "ReadShuffleMask ( $1 )");
        if (name is "ShuffleEscapes" or "DecodeUnicodeRun" or "TryParseGuidBytes" or "TryReadGuidVector" or "LoadGuidDigits" or "Shuffle" or "FindPlainUtf16Quote" or "DocumentLiteralPrefix")
            value = value.Replace("Internal . Simd128 .", "Simd128 .");
        if (name == "LoadGuidDigits")
            value = value.Replace("typeof ( TUnit ) == typeof ( byte )", "Unsafe . SizeOf < TUnit > ( ) == 1");
        if (name == "AreCanonicalBooleans")
            value = value.Replace("LuminPackReader . ReadUInt32LittleEndian", "KernelMemory . ReadWord < uint >")
                .Replace("LuminPackReader . ReadUInt64LittleEndian", "KernelMemory . ReadWord < ulong >");
        if (name == "Create" && value.Contains("LuminGroupedLayout", StringComparison.Ordinal))
            value = value.Replace("LuminGroupedLayout ?", "CoreGroupedLayout").Replace("LuminGroupedLayout", "CoreGroupedLayout")
                .Replace("null", "default");
        if (name == "CopyStreamingBlock")
            value = value.Replace("CopyBlockUnaligned ( ref * target", "KernelMemory . CopyBlockUnaligned ( ref * target");
        if (name == "Build256")
            value = value.Replace("masks . Fill ( byte . MaxValue )",
                "KernelMemory . InitBlockUnaligned ( ref MemoryMarshal . GetReference ( masks ) , byte . MaxValue , 128 )");
        if (name == "FindUtf8Arm64")
            value = value.Replace("source . Slice ( index ) . IndexOfAny ( NumberCharLookup . Utf8 . StringSpecial )",
                "CoreJsonString . IndexOfSpecialInRun ( source . Slice ( index ) )");
        if (name == "ScanEscapedBlocks")
            value = value.Replace("RemoveEscapedQuotes (", "CoreJsonCapacity . RemoveEscapedQuotes (");
        if (name is "CopyMatch" or "CopyLongMatch" or "CopyMatchCore8" or "ReadU64")
            value = value.Replace("LuminPackMarshal . CopyBlockUnaligned", "KernelMemory . CopyBlockUnaligned");
        value = Regex.Replace(value, @"Unsafe \. ReadUnaligned < Vector(128|256) < (\w+) > >", "Vector$1 . ReadUnaligned < $2 >");
        return value.Replace("global :: System . Runtime . Intrinsics . X86 . ", "")
            .Replace("global :: LuminPack . Internal . ShortAsciiTranscoder", "CoreShortAsciiTranscoder")
            .Replace("global :: LuminPack . Internal . Utf8Latin1Transcoder", "CoreUtf8Latin1Transcoder")
            .Replace("Utf8TwoByteComparer .", "CoreUtf8TwoByteComparer .").Replace("StringSerializer .", "CoreStringSerializer .")
            .Replace("LuminPackWriter . Write (", "KernelMemory . WriteUnaligned (")
            .Replace("LuminPackReader . Read <", "KernelMemory . ReadUnaligned <")
            .Replace("LuminPackMarshal . MemoryCompare (", "CoreEquality . CompareBytes (")
            .Replace("LuminByteShuffle .", "CoreByteShuffle .").Replace("LuminLayoutPlan", "CoreLayoutPlan")
            .Replace("masks . Fill ( 0xFF )", "KernelMemory . InitBlockUnaligned ( ref MemoryMarshal . GetReference ( masks ) , 0xFF , ( uint ) masks . Length )")
            .Replace("Vector128 < byte > . AllBitsSet", "Vector128 . Create ( byte . MaxValue )")
            .Replace("string text", "ReadOnlySpan < char > text").Replace("string value", "ReadOnlySpan < char > value")
            .Replace("Serialize < LuminPackUtf8LengthOptions > (", "SerializeAsUtf8 (")
            .Replace("! MemoryMarshal . AsBytes ( value ) . Overlaps ( destination )", "KernelMemory . Disjoint ( value , destination )")
            .Replace("text . AsSpan ( matched )", "text . Slice ( matched )")
            .Replace("encoded . Slice ( 0 , written ) . SequenceEqual ( bytes )", "KernelMemory . SequenceEqual < byte > ( encoded . Slice ( 0 , written ) , bytes )")
            .Replace("buffer . Slice ( 0 , used ) . SequenceEqual ( bytes . Slice ( 0 , used ) )", "KernelMemory . SequenceEqual < byte > ( buffer . Slice ( 0 , used ) , bytes . Slice ( 0 , used ) )")
            .Replace("text . AsSpan ( )", "text").Replace("value . AsSpan ( )", "value")
            .Replace("decoded . Slice ( 0 , written ) . SequenceEqual ( text )", "KernelMemory . SequenceEqual < char > ( decoded . Slice ( 0 , written ) , text )")
            .Replace("encoded . Slice ( 0 , written ) . SequenceEqual ( bytes . Slice ( 0 , written ) )", "KernelMemory . SequenceEqual < byte > ( encoded . Slice ( 0 , written ) , bytes . Slice ( 0 , written ) )")
            .Replace("scoped ", "");
    }

    /// <summary>Checks constant table offsets and selector expressions independently of the Roslyn table rewriter.</summary>
    /// <param name="value">Active tokens.</param><param name="name">Table consumer.</param><returns>Expected constant loads.</returns>
    private static string MapTables(string value, string name)
    {
        value = value.Replace("ref var table = ref MemoryMarshal . GetArrayDataReference ( PairShuffle . Table ) ; ", "")
            .Replace("ref var table = ref MemoryMarshal . GetArrayDataReference ( MixedShuffle . Table ) ; ", "")
            .Replace("ref ulong table = ref MemoryMarshal . GetArrayDataReference ( Compaction . Retained ) ; ", "")
            .Replace("ref Vector128 < byte > table , ", "").Replace("ref ulong table , ", "")
            .Replace("Unsafe . Add ( ref table , packed & 255 )", "Utf8Mask ( ( padded ? 640u : 256u ) + ( uint ) ( packed & 255 ) )");
        if (name == "TryPackArm64")
            value = value.Replace("Unsafe . Add ( ref table , mask & 255 )", "Utf8Mask ( mask & 255 )")
                .Replace("Unsafe . Add ( ref table , ( mask >> 16 ) & 255 )", "Utf8Mask ( ( mask >> 16 ) & 255 )");
        return value.Replace("Unsafe . Add ( ref table , mask & 255 )", "Utf8Masks [ 1024u + ( mask & 255 ) ]")
            .Replace("Unsafe . Add ( ref table , mask >> 8 )", "Utf8Masks [ 1024u + ( mask >> 8 ) ]")
            .Replace("ref table , ", "").Replace(", ref table )", ")");
    }
}
