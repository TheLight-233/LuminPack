using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static CoreProjection;

/// <summary>Projects the managed layout cache into fixed-size register storage for a native call.</summary>
internal static class LayoutProjection
{
    /// <summary>Uses the same group selection, map precedence, block limits and permutation loops as Core.</summary>
    /// <param name="output">Projected declarations.</param><param name="root">Core root.</param>
    internal static void Append(StringBuilder output, string root)
    {
        const string file = "Utility/Layout/Simd/LuminGroupedLayout.cs";
        AppendOrigin(output, root, file);
        var type = Read(root, file, Modern).DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        output.AppendLine("internal unsafe struct CoreGroupedLayout\n{");
        foreach (var field in type.Members.OfType<FieldDeclarationSyntax>())
        {
            if (field.Declaration.Variables.Any(v => v.Identifier.ValueText == "Mapping"))
                continue;
            string declaration = Rewrite(field).Replace("readonly ", "", StringComparison.Ordinal);
            // At most four NEON tables, two AVX tables, or two banks of four AVX shuffle masks.
            declaration = Regex.Replace(declaration, @"(int|Vector128<byte>)\[\]", "RegisterBank<$1>");
            declaration = Regex.Replace(declaration, @"(Vector(?:256|512)<\w+>)\[\]", "RegisterPair<$1>");
            output.AppendLine(declaration.Replace("Vector256<byte>[, ]", "ShuffleBanks", StringComparison.Ordinal));
        }

        var constructor = type.Members.OfType<ConstructorDeclarationSyntax>().Single();
        string body = Rewrite(constructor);
        // The managed owner caches jagged maps and register arrays. The native owner needs only a bounded
        // temporary map. All indexing below comes from the same validated width and stride expressions.
        int arrays = body.IndexOf("Mapping = new int[OutputVectors][];", StringComparison.Ordinal);
        int fill = body.IndexOf("for (int e = 0;", arrays, StringComparison.Ordinal);
        int storage = body.IndexOf("Banks = new int[OutputVectors];", fill, StringComparison.Ordinal);
        int build = body.IndexOf("for (int v = 0;", storage, StringComparison.Ordinal);
        body = body[..arrays] + """
            Span<int> mapping = stackalloc int[128];
            for (int lane = 0; lane < OutputVectors * width; lane++)
                mapping[lane] = -1;

            """ + body[fill..storage] + body[build..];
        output.AppendLine(body.Replace("private LuminGroupedLayout(", "private CoreGroupedLayout(", StringComparison.Ordinal)
            .Replace("Width = width;", "this = default; Width = width;", StringComparison.Ordinal)
            .Replace("Mapping[to / width][to % width]", "mapping[to]", StringComparison.Ordinal)
            .Replace("foreach (var map in Mapping)", "for (int v = 0; v < OutputVectors; v++) { var map = mapping.Slice(v * width, width);", StringComparison.Ordinal)
            .Replace("_kind = width", "} _kind = width", StringComparison.Ordinal)
            .Replace("var map = Mapping[v];", "var map = mapping.Slice(v * width, width);", StringComparison.Ordinal));
        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>())
        {
            string code = Rewrite(method).Replace("LuminGroupedLayout?", "CoreGroupedLayout", StringComparison.Ordinal)
                .Replace("LuminGroupedLayout(", "CoreGroupedLayout(", StringComparison.Ordinal)
                .Replace("null", "default", StringComparison.Ordinal)
                .Replace("masks.Fill(byte.MaxValue)", "KernelMemory.InitBlockUnaligned(ref MemoryMarshal.GetReference(masks), byte.MaxValue, 128)", StringComparison.Ordinal);
            output.AppendLine(code);
        }
        output.AppendLine("}");
        AppendPortable(output, root);
    }

    /// <summary>Substitutes the pinned, precomputed portable plan for the closed generic static fields.</summary>
    /// <param name="output">Generated source.</param><param name="root">Core root.</param>
    private static void AppendPortable(StringBuilder output, string root)
    {
        const string file = "Utility/Layout/LuminPortable.cs";
        AppendOrigin(output, root, file);
        var syntax = Read(root, file, Modern);
        output.AppendLine("internal unsafe struct CorePortable\n{");
        foreach (var field in syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText is "Mode" or "PerBlock" or "Reserve" or "Pack0" or "Unpack0") ||
                f.Declaration.Variables.Count == 2 && f.Declaration.Variables[0].Identifier.ValueText == "Size"))
            output.AppendLine(Rewrite(field).Replace("private static readonly ", "internal ", StringComparison.Ordinal));
        foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "PackCore" or "UnpackCore" or "Blocks" or "Shuffle"))
            output.AppendLine(Rewrite(method).Replace("private static ", "internal ", StringComparison.Ordinal));
        output.AppendLine("}");
    }
}
