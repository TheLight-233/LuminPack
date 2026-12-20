using System.Buffers.Binary;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static CoreProjection;

/// <summary>Maps Core's UTF-8 shuffle tables to Burst's immutable primitive arrays.</summary>
internal static class MaskProjection
{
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
                    byte[] data = new byte[256 * (16 + 16 + 8)];
                    MemoryMarshal.AsBytes(MixedShuffle.Table.AsSpan()).CopyTo(data.AsSpan());
                    MemoryMarshal.AsBytes(PairShuffle.Table.AsSpan()).CopyTo(data.AsSpan(4096));
                    MemoryMarshal.AsBytes(Compaction.Retained.AsSpan()).CopyTo(data.AsSpan(8192));
                    return data;
                }
            }
            """;
        if (!EvaluateMasks(factory, out byte[] bytes))
            return false;
        output.AppendLine("private static readonly ulong[] Utf8Masks = new ulong[] {");
        for (int offset = 0; offset < bytes.Length; offset += 8)
        {
            output.Append("0x").Append(BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(offset, 8)).ToString("X16")).Append("UL,");
            if (offset % 64 == 56)
                output.AppendLine();
        }
        output.AppendLine("};");
        output.AppendLine("""
            /// <summary>Returns a complete eight-unit or four-unit shuffle mask.</summary>
            /// <param name="index">Selected sixteen-byte table entry.</param><returns>Byte selectors.</returns>
            private static Vector128<byte> Utf8Mask(uint index) =>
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
                    "WritePairGroupArm64" => $"Utf8Mask(256u + (uint)({index}))",
                    _ => $"Utf8Masks[1024u + ({index})]"
                });
            }
            var retained = args.Where(a => a.Expression.ToString() != "table");
            return base.VisitInvocationExpression(node.WithArgumentList(node.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(retained))));
        }
    }
}
