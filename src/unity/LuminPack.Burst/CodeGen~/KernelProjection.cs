using Microsoft.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static CoreProjection;

/// <summary>Projects bounded Core kernels that do not own managed allocations or cursors.</summary>
internal static class KernelProjection
{
    /// <summary>Emits the shared text and storage loops with Burst-compatible types.</summary>
    /// <param name="output">The generated file.</param>
    /// <param name="root">The authoritative Core source directory.</param>
    /// <returns>Whether the original shuffle tables compiled.</returns>
    internal static bool Append(StringBuilder output, string root)
    {
        const string scan = "Core/Json/LuminPackJsonStringScan.cs";
        output.AppendLine("internal static unsafe class CoreJsonString\n{");
        AppendVerbatim(output, root, scan, "StopMask", "LiteralLength", "Utf16SpecialLanes", "Utf16Stop");
        Project(scan, "IndexOfSpecial", "IndexOfSpecialInRun");
        output.AppendLine("}");
        output.AppendLine("internal static unsafe class CoreUtf8Runs\n{");
        AppendVerbatim(output, root, "Internal/Utf8Runs.Prefix.cs", "EncodePrefix", "DecodePrefix", "MatchPrefix");
        Project("Internal/Utf8Runs.cs", "TryCreateTriplesArm64", "WriteTriplesArm64", "DecodeTriplesArm64",
            "MatchesTriplesArm64", "WidenAscii", "DecodeTriples", "EncodeTriples", "DecodeSupplementary",
            "PackSupplementary", "MatchSupplementaryPrefix", "EncodeSupplementary");
        if (!MaskProjection.Append(output, root))
            return false;
        Project("Internal/Utf8Runs.Pairs.cs", "EncodePairs", "DecodePairs", "WritePairGroupArm64",
            "EncodeShortWidthsArm64", "DecodeShortWidthsArm64");
        Project("Internal/Utf8Runs.Mixed.cs", "TryPackArm64", "StoreGroup", "EncodeMixedArm64", "LaneMask",
            "DecodeMixedBlockArm64", "DecodeMixedArm64");
        output.AppendLine("}\ninternal static unsafe class CoreJsonReader\n{");
        Project("Core/Json/LuminPackJsonReader.FloatingRun.cs", "FirstDecimalPointArm64");
        Project("Core/Json/LuminPackJsonReader.Digits.cs", "TryReadSixteenDigits", "TryReadDecimalBlock",
            "TryReduceSixteen", "ReduceSixteenDigitsArm64", "TryReadEightDigits", "TryReduceEight", "TryReadDigitQuad");
        Project("Core/Json/LuminPackJsonReader.Hex.cs", "TryReadHexQuad");
        Project("Core/Json/LuminPackJsonReader.UnicodeRun.cs", "TryReadEscapeWord", "TryReadEscapeWords",
            "DecodeEscapeWords", "TryReadFourEscapes", "DecodeUnicodeRun");
        if (!MaskProjection.AppendEscapes(output, root))
            return false;
        Project("Core/Json/LuminPackJsonReader.Utf8Escapes.cs", "ShuffleEscapes", "DecodeEscapedBlocks");
        const string strings = "Core/Json/LuminPackJsonReader.Strings.cs";
        foreach (var field in Read(root, strings, Modern).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText is "DenseLiteralProbe" or "EarlyLiteralProbe")))
            output.AppendLine(Rewrite(field));
        Project(strings, "WriteUtf8Scalar", "ScanEscapedBlocks", "FindUtf8StringSpecial", "FindPlainUtf16Quote");
        const string utf8 = "Core/Json/LuminPackJsonReader.Utf8.cs";
        Project(utf8, "FindUtf8Arm64", "Utf8AsciiStops", "FirstAsciiStop");
        output.AppendLine(Rewrite(Read(root, utf8, Modern).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.ValueText == "UseUtf8StringScan")));
        Project("Core/Json/LuminPackJsonReader.Utf8Arm64.cs", "DecodeMixedLiteral");
        const string document = "Core/Json/Dom/LuminPackJsonReader.Document.cs";
        var stops = Read(root, document, Modern).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.ValueText == "DocumentStops");
        output.AppendLine("private static readonly byte[] DocumentStops = " + Rewrite(stops.ExpressionBody!.Expression) + ";");
        Project(document, "DocumentLiteralPrefix", "ShortDocumentKey", "ShortDocumentString", "ContinueDocumentString", "SpecialDocumentString", "DocumentAsciiPrefix");
        Project("Core/Json/LuminPackJsonReader.Guid.cs", "TryParseGuidBytes", "TryReadGuidVector", "LoadGuidDigits", "DecodeGuidDigits");
        Project("Core/Json/LuminPackJsonReader.cs", "LoadPlainNumberCodeUnit");
        output.AppendLine("}\ninternal static unsafe class CoreBooleanValidation\n{");
        Project("Security/LuminPackInputPolicy.cs", "AreCanonicalBooleans");
        output.AppendLine("}\ninternal static unsafe class CoreBigInteger\n{");
        Project("Utility/Memory/LuminPackMarshal.BigInteger.cs", "IsZeroBigIntegerMagnitude", "ComplementBigIntegerMagnitude");
        output.AppendLine("}\ninternal static unsafe class CoreXxHash3\n{");
        const string hash = "Internal/XxHash3Algorithm.cs";
        output.AppendLine("// XXH3 adapted from dotnet/runtime and xxHash. See docs/xxhash-LICENSE.txt.");
        foreach (var field in Read(root, hash, Modern).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText is "AccumulatorCount" or "Prime32_1" or
                "StripeLengthBytes" or "SecretLengthBytes" or "SecretConsumeRateBytes" or "SecretLastAccStartBytes")))
            output.AppendLine(Rewrite(field));
        Project(hash, "ReadUInt64LE", "ReverseBytes", "HashInternalLoop", "Accumulate", "Accumulate512", "Accumulate512Inlined", "ScrambleAccumulators",
            "Accumulate256", "Accumulate128", "MultiplyWideningLower", "ScrambleAccumulator256", "ScrambleAccumulator128",
            "Multiply32To64", "XorShift");
        output.AppendLine("}");
        return true;

        void Project(string file, params string[] names)
        {
            AppendOrigin(output, root, file);
            var methods = Read(root, file, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().GroupBy(m => m.Identifier.ValueText)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            // Keep the vectorized traversal and target-width load; only the endian swap needs the portable body.
            if (file == hash)
            {
                var portableHash = Modern.WithPreprocessorSymbols(Modern.PreprocessorSymbolNames.Append("LUMINPACK_XXHASH3_PORTABLE"));
                methods["ReverseBytes"] = Read(root, file, portableHash).DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Where(m => m.Identifier.ValueText == "ReverseBytes").ToArray();
            }
            foreach (string name in names)
            {
                if (!methods.TryGetValue(name, out var overloads))
                {
                    Console.Error.WriteLine($"Missing active Core method {file}::{name}.");
                    Environment.Exit(1);
                }
                foreach (var original in overloads)
                {
                    var method = original.WithModifiers(SyntaxFactory.TokenList(
                        SyntaxFactory.Token(SyntaxKind.InternalKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword),
                        SyntaxFactory.Token(SyntaxKind.UnsafeKeyword)));
                    // Map the variable-width System.Numerics vector to a fixed native register.
                    if (name is "IsZeroBigIntegerMagnitude" or "ComplementBigIntegerMagnitude")
                        method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(method.NormalizeWhitespace()
                            .ToFullString().Replace("Vector<", "Vector128<", StringComparison.Ordinal)
                            .Replace("Vector.", "Vector128.", StringComparison.Ordinal))!;
                    if (name == "HashInternalLoop")
                    {
                        var assertion = method.Body!.Statements.OfType<ExpressionStatementSyntax>().Single(statement =>
                            statement.Expression is InvocationExpressionSyntax call && call.Expression.ToString() == "Debug.Assert");
                        method = method.WithBody(method.Body.WithStatements(method.Body.Statements.Remove(assertion)));
                    }
                    bool usesMasks = name == "DecodeMixedLiteral" || file is "Internal/Utf8Runs.Mixed.cs" or "Internal/Utf8Runs.Pairs.cs";
                    if (usesMasks)
                        method = (MethodDeclarationSyntax)new MaskProjection.Utf8MaskRewriter(name).Visit(method)!;
                    string body = Rewrite(method).Replace("scoped ", "", StringComparison.Ordinal)
                        .Replace("typeof(TUnit) == typeof(byte)", "Unsafe.SizeOf<TUnit>() == 1", StringComparison.Ordinal)
                        .Replace("Vector128<byte>.AllBitsSet", "Vector128.Create(byte.MaxValue)", StringComparison.Ordinal);
                    if (name is "IndexOfSpecial" or "IndexOfSpecialInRun")
                        body = body.Replace("input.IndexOfAny(NumberCharLookup.Utf8.StringSpecial)", "PortableSearch.IndexOfSpecial(input)")
                            .Replace("input.IndexOfAny(NumberCharLookup.Utf16.StringSpecial)", "PortableSearch.IndexOfSpecial(input)")
                            .Replace("input.IndexOfAny(LuminPackJsonWriter.StringEscapeBytes)", "PortableSearch.IndexOfSpecial(input)")
                            .Replace("input.IndexOfAny(LuminPackJsonWriter.StringEscapeCharacters)", "PortableSearch.IndexOfSpecial(input)")
                            .Replace("input.Slice(prefix).IndexOfAny(LuminPackJsonWriter.StringEscapeCharacters)", "PortableSearch.IndexOfSpecial(input.Slice(prefix))")
                            .Replace("MemoryMarshal.Cast<char, ushort>", "PortableSearch.Units");
                    if (name == "DocumentAsciiPrefix")
                    {
                        body = body.Replace("ref byte stops = ref MemoryMarshal.GetReference(DocumentStops);", "")
                            .Replace("Unsafe.Add(ref stops, first)", "DocumentStops[first]");
                        for (int lane = 1; lane < 16; lane++)
                            body = body.Replace($"Unsafe.Add(ref stops, Unsafe.Add(ref first, {lane}))", $"DocumentStops[Unsafe.Add(ref first, {lane})]");
                    }
                    if (name == "DecodeEscapedBlocks")
                        body = MaskProjection.MapEscapes(body, method);
                    if (name == "FindUtf8Arm64")
                        body = body.Replace("source.Slice(index).IndexOfAny(NumberCharLookup.Utf8.StringSpecial)",
                            "CoreJsonString.IndexOfSpecialInRun(source.Slice(index))", StringComparison.Ordinal);
                    if (name == "ScanEscapedBlocks")
                        body = body.Replace("RemoveEscapedQuotes(", "CoreJsonCapacity.RemoveEscapedQuotes(", StringComparison.Ordinal);
                    if (usesMasks)
                    {
                        // The native table is static, so the removed parameter has no caller-facing documentation.
                        body = string.Join('\n', body.Split('\n').Where(line =>
                            !line.StartsWith("/// <param name = \"table\">", StringComparison.Ordinal)));
                    }
                    // The Boolean mask repeats in every byte, so the byte order of a scalar load is immaterial.
                    if (name == "AreCanonicalBooleans")
                        body = body.Replace("LuminPackReader.ReadUInt32LittleEndian", "KernelMemory.ReadWord<uint>", StringComparison.Ordinal)
                            .Replace("LuminPackReader.ReadUInt64LittleEndian", "KernelMemory.ReadWord<ulong>", StringComparison.Ordinal);
                    output.AppendLine(body);
                }
            }
        }
    }
}
