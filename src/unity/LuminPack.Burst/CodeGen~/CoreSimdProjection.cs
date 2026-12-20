using Microsoft.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Projects bounded Core kernels that do not own managed allocations or cursors.</summary>
internal static partial class CoreTextProjection
{
    /// <summary>Emits the shared text and storage loops with Burst-compatible types.</summary>
    /// <param name="output">The generated file.</param>
    /// <param name="root">The authoritative Core source directory.</param>
    /// <returns>Whether the original shuffle tables compiled.</returns>
    private static bool AppendSimd(StringBuilder output, string root)
    {
        output.AppendLine("internal static unsafe class CoreSimd\n{");
        AppendVerbatim(output, root, "Internal/Utf8Runs.Prefix.cs", "EncodePrefix", "DecodePrefix", "MatchPrefix");
        Project("Internal/Utf8Runs.cs", "WidenAscii", "DecodeTriples", "EncodeTriples", "DecodeSupplementary",
            "PackSupplementary", "MatchSupplementaryPrefix", "EncodeSupplementary");
        if (!AppendUtf8Masks(output, root))
            return false;
        Project("Internal/Utf8Runs.Pairs.cs", "EncodePairs", "DecodePairs", "WritePairGroupArm64",
            "EncodeShortWidthsArm64", "DecodeShortWidthsArm64");
        Project("Internal/Utf8Runs.Mixed.cs", "TryPackArm64", "StoreGroup", "EncodeMixedArm64", "LaneMask",
            "DecodeMixedBlockArm64", "DecodeMixedArm64");
        Project("Core/Json/LuminPackJsonReader.UnicodeRun.cs", "TryReadFourEscapes", "DecodeUnicodeRun");
        Project("Core/Json/LuminPackJsonReader.Utf8Escapes.cs", "ShuffleEscapes");
        Project("Core/Json/LuminPackJsonReader.Strings.cs", "WriteUtf8Scalar");
        Project("Core/Json/LuminPackJsonReader.Guid.cs", "TryParseDashedGuid", "LoadGuidDigits", "DecodeGuidDigits");
        Project("Core/Json/LuminPackJsonReader.cs", "LoadPlainNumberCodeUnit");
        Project("Security/LuminPackInputPolicy.cs", "AreCanonicalBooleans");
        Project("Utility/Memory/LuminPackMarshal.BigInteger.cs", "IsZeroBigIntegerMagnitude", "ComplementBigIntegerMagnitude");
        const string hash = "Internal/XxHash3Algorithm.cs";
        output.AppendLine("// XXH3 adapted from dotnet/runtime and xxHash. See docs/xxhash-LICENSE.txt.");
        foreach (var field in Read(root, hash, Modern).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText is "AccumulatorCount" or "Prime32_1" or
                "StripeLengthBytes" or "SecretLengthBytes" or "SecretConsumeRateBytes" or "SecretLastAccStartBytes")))
            output.AppendLine(Rewrite(field));
        Project(hash, "HashInternalLoop", "Accumulate", "Accumulate512", "Accumulate512Inlined", "ScrambleAccumulators",
            "Accumulate256", "Accumulate128", "MultiplyWideningLower", "ScrambleAccumulator256", "ScrambleAccumulator128",
            "Multiply32To64", "XorShift");
        output.AppendLine("}");
        return true;

        void Project(string file, params string[] names)
        {
            AppendOrigin(output, root, file);
            var methods = Read(root, file, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().GroupBy(m => m.Identifier.ValueText)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            foreach (string name in names)
            {
                foreach (var original in methods[name])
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
                    bool usesMasks = file is "Internal/Utf8Runs.Mixed.cs" or "Internal/Utf8Runs.Pairs.cs";
                    if (usesMasks)
                        method = (MethodDeclarationSyntax)new Utf8MaskRewriter(name).Visit(method)!;
                    string body = Rewrite(method).Replace("scoped ", "", StringComparison.Ordinal)
                        .Replace("typeof(TUnit) == typeof(byte)", "Unsafe.SizeOf<TUnit>() == 1", StringComparison.Ordinal)
                        .Replace("Vector128<byte>.AllBitsSet", "Vector128.Create(byte.MaxValue)", StringComparison.Ordinal);
                    if (usesMasks)
                    {
                        // The native table is static, so the removed parameter has no caller-facing documentation.
                        body = string.Join('\n', body.Split('\n').Where(line =>
                            !line.StartsWith("/// <param name = \"table\">", StringComparison.Ordinal)));
                    }
                    // The Boolean mask repeats in every byte, so the byte order of a scalar load is immaterial.
                    if (name == "AreCanonicalBooleans")
                        body = body.Replace("BinaryPrimitives.ReadUInt32LittleEndian", "KernelMemory.ReadWord<uint>", StringComparison.Ordinal)
                            .Replace("BinaryPrimitives.ReadUInt64LittleEndian", "KernelMemory.ReadWord<ulong>", StringComparison.Ordinal);
                    if (name == "TryParseDashedGuid")
                    {
                        // Core already arranged the fields in little-endian Guid memory order.
                        const string construct = "new Guid(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<Vector128<byte>, byte>(ref bytes), 16))";
                        body = body.Replace("out Guid value", "out Vector128<byte> value", StringComparison.Ordinal)
                            .Replace(construct, "bytes", StringComparison.Ordinal);
                    }
                    if (file == hash)
                    {
                        // The ABI checks the long-input and little-endian preconditions before entry.
                        body = body.Replace("ReadUInt64LE(", "KernelMemory.ReadUnaligned<ulong>(", StringComparison.Ordinal)
                            .Replace("Vector128.ShiftRightLogical(", "Sse2.ShiftRightLogical(", StringComparison.Ordinal)
                            .Replace("Vector256.ShiftRightLogical(", "Avx2.ShiftRightLogical(", StringComparison.Ordinal);
                    }
                    output.AppendLine(body);
                }
            }
        }
    }
}
