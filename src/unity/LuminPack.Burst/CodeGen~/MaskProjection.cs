using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static CoreProjection;

/// <summary>Maps Core's UTF-8 shuffle tables to Burst's immutable primitive arrays.</summary>
internal static class MaskProjection
{
    /// <summary>Packs eight evaluated mask bytes into a little-endian vector lane constant.</summary>
    /// <param name="bytes">The evaluated mask bytes, starting at the lane to pack.</param>
    /// <returns>The constant whose low byte is the first mask byte.</returns>
    internal static ulong ReadMaskWord(ReadOnlySpan<byte> bytes)
    {
        ulong word = 0;
        for (int i = 0; i < sizeof(ulong); i++)
            word |= (ulong)bytes[i] << (8 * i);
        return word;
    }

    /// <summary>Evaluates the two scalar escape tables using the actual Core declarations.</summary>
    /// <param name="output">Projected reader.</param><param name="root">Source root.</param>
    /// <returns>Whether both byte tables were generated.</returns>
    internal static bool AppendEscapes(StringBuilder output, string root)
    {
        var simple = Read(root, "Core/Json/LuminPackJsonReader.Strings.cs", Modern).DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(t => t.Identifier.ValueText == "Utf8EscapeTables");
        var hex = Read(root, "Core/Json/LuminPackJsonReader.cs", Modern).DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(t => t.Identifier.ValueText == "HexDigits");
        string source = "using System; using System.Runtime.CompilerServices; public static class MaskFactory { " +
            simple + " " + hex + """
            public static byte[] Flatten()
            {
                var bytes = new byte[512];
                Utf8EscapeTables.Simple.CopyTo(bytes, 0);
                HexDigits.Values.CopyTo(bytes.AsSpan(256));
                return bytes;
            }}
            """;
        if (!EvaluateMasks(source, out byte[] bytes))
            return false;
        output.AppendLine("private static readonly byte[] Simple = new byte[] { " + string.Join(", ", bytes.Take(256)) + " };");
        output.AppendLine("private static readonly byte[] Hex = new byte[] { " + string.Join(", ", bytes.Skip(256)) + " };");
        return true;
    }

    /// <summary>Maps UTF-8 literals and read-only table loads to Burst-compatible constants.</summary>
    /// <param name="body">Projected method.</param><param name="method">Source syntax.</param>
    /// <returns>Equivalent constant loads.</returns>
    internal static string MapEscapes(string body, MethodDeclarationSyntax method)
    {
        foreach (var token in method.DescendantTokens().Where(t => t.IsKind(SyntaxKind.Utf8StringLiteralToken)))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(token.ValueText);
            if (bytes.Length != 16)
            {
                Console.Error.WriteLine("Escape lookup must occupy exactly one vector.");
                Environment.Exit(1);
            }
            body = body.Replace($"Vector128.LoadUnsafe(ref MemoryMarshal.GetReference({token.Text}))",
                $"Vector128.Create(0x{ReadMaskWord(bytes):X16}UL, " +
                $"0x{ReadMaskWord(bytes.AsSpan(8)):X16}UL).AsByte()");
        }
        return body.Replace("ref ulong table = ref MemoryMarshal.GetArrayDataReference(Utf8Runs.Compaction.Retained);", "")
            .Replace("Unsafe.Add(ref table, left)", "Utf8Runs.Utf8Masks[1024u + left]")
            .Replace("Unsafe.Add(ref table, starts >> 8)", "Utf8Runs.Utf8Masks[1024u + (starts >> 8)]")
            .Replace("Utf8EscapeTables.Simple[", "Simple[").Replace("HexDigits.Values[", "Hex[")
            .Replace("ReadEscapeHex(", "PortableSearch.ReadEscapeHex(");
    }

    /// <summary>Evaluates the original factories once and emits their exact byte order.</summary>
    /// <param name="output">The projected kernel class.</param><param name="root">The Core source root.</param>
    /// <returns>Whether the mask factories compiled.</returns>
    internal static bool Append(StringBuilder output, string root)
    {
        var tables = new[] { "Internal/Utf8Runs.Mixed.cs", "Internal/Utf8Runs.Pairs.cs" }
            .SelectMany(file => Read(root, file, Modern).DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Where(type => type.Identifier.ValueText is "MixedShuffle" or "PairShuffle" or "Compaction");
        string factory = """
            using System;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using System.Runtime.Intrinsics;
            public static class MaskFactory {
            """ + string.Join("\n", tables.Select(t => t.ToString())) + """
                public static byte[] Flatten()
                {
                    byte[] data = new byte[256 * (16 + 16 + 8 + 16)];
                    MemoryMarshal.AsBytes(MixedShuffle.Table.AsSpan()).CopyTo(data.AsSpan());
                    MemoryMarshal.AsBytes(PairShuffle.Table.AsSpan()).CopyTo(data.AsSpan(4096));
                    MemoryMarshal.AsBytes(Compaction.Retained.AsSpan()).CopyTo(data.AsSpan(8192));
                    MemoryMarshal.AsBytes(PairShuffle.Create(true).AsSpan()).CopyTo(data.AsSpan(10240));
                    return data;
                }
            }
            """;
        if (!EvaluateMasks(factory, out byte[] bytes))
            return false;
        output.AppendLine("internal static readonly ulong[] Utf8Masks = new ulong[] {");
        for (int offset = 0; offset < bytes.Length; offset += 8)
        {
            output.Append("0x").Append(ReadMaskWord(bytes.AsSpan(offset, 8)).ToString("X16")).Append("UL,");
            if (offset % 64 == 56)
                output.AppendLine();
        }
        output.AppendLine("};");
        output.AppendLine("""
            /// <summary>Returns a complete eight-unit or four-unit shuffle mask.</summary>
            /// <param name="index">Selected sixteen-byte table entry.</param><returns>Byte selectors.</returns>
            internal static Vector128<byte> Utf8Mask(uint index) =>
                Vector128.Create(Utf8Masks[index * 2], Utf8Masks[index * 2 + 1]).AsByte();
            """);
        return true;
    }

    /// <summary>Replaces table references with direct constant loads while retaining the Core indices.</summary>
    internal sealed class Utf8MaskRewriter(string name) : CSharpSyntaxRewriter
    {
        /// <inheritdoc/>
        public override SyntaxNode? VisitLocalDeclarationStatement(LocalDeclarationStatementSyntax node) =>
            node.Declaration.Variables.Any(v => v.Identifier.ValueText == "table") ? null : base.VisitLocalDeclarationStatement(node);

        /// <inheritdoc/>
        public override SyntaxNode? VisitParameterList(ParameterListSyntax node) =>
            node.WithParameters(SyntaxFactory.SeparatedList(node.Parameters.Where(p => p.Identifier.ValueText != "table")));

        /// <inheritdoc/>
        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var args = node.ArgumentList.Arguments;
            if (node.Expression.ToString() == "Unsafe.Add" && args[0].Expression.ToString() == "table")
            {
                var index = args[1].Expression;
                return SyntaxFactory.ParseExpression(name switch
                {
                    "TryPackArm64" => $"Utf8Mask({index})",
                    "WritePairGroupArm64" => $"Utf8Mask((padded ? 640u : 256u) + (uint)({index}))",
                    "StoreMixedGroup" => "Utf8Runs.Utf8Mask(mask)",
                    _ => $"Utf8Masks[1024u + ({index})]"
                });
            }
            var retained = args.Where(a => a.Expression.ToString() != "table");
            return base.VisitInvocationExpression(node.WithArgumentList(node.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(retained))));
        }
    }
}
