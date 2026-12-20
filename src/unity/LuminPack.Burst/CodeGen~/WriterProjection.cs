using System.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static CoreProjection;

/// <summary>Translates writer methods with a pinned window in place of the managed writer owner.</summary>
internal static class WriterProjection
{
    /// <summary>Preserves the encoding loops, the private scratch contract and each complete capacity check.</summary>
    /// <param name="output">Projected source.</param><param name="root">Authoritative source root.</param>
    internal static void Append(StringBuilder output, string root)
    {
        output.AppendLine("""
            internal unsafe struct CoreJsonWriter
            {
                private const byte Quote = 34, Backslash = 92;
                internal WriterWindow Window;
                private ref byte Current => ref *Window.Start;
            """);
        Project("LuminPackJsonWriter.cs", "NeedsJsonEscape", "HexChar");
        Project("LuminPackJsonWriter.Strings.cs", "WriteNonAsciiScalar");
        Project("LuminPackJsonWriter.Utf8.cs", "TryWriteNarrowUtf8", "WritePairGroup", "WriteAsciiEscapeRun",
            "TryWriteUtf8Pairs", "TryWriteUtf8Triples", "StoreMixedGroup", "TryWriteVariableUtf8", "TryWriteMixedUtf8");
        Project("LuminPackJsonWriter.Utf8Arm64.cs", "TryWriteNarrowArm64", "EncodeAsciiPrefixArm64",
            "TryWritePairsArm64", "WriteNarrowGroupArm64", "TryWriteVariableArm64");
        output.AppendLine("}");

        void Project(string file, params string[] names)
        {
            string path = "Core/Json/" + file;
            AppendOrigin(output, root, path);
            var methods = Read(root, path, Modern).DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            foreach (string name in names)
            {
                var source = methods.Single(m => m.Identifier.ValueText == name);
                var body = new MaskProjection.Utf8MaskRewriter(name).Visit(source)!;
                string code = Rewrite(body).Replace("scoped ", "").Replace("private ", "internal ")
                    .Replace("Owner is null", "!Window.Owned")
                    .Replace("HasUtf8Window(", "Window.Fits(").Replace("Advance(", "Window.Advance(")
                    .Replace("(int)Unsafe.ByteOffset(ref Cursor, ref _end)", "Window.Capacity")
                    .Replace("ShortAsciiTranscoder.", "CoreShortAsciiTranscoder.")
                    .Replace("Utf8Runs.PairShuffle.Table[mask]", "Utf8Runs.Utf8Mask(256u + mask)")
                    .Replace("new byte[]", "stackalloc byte[]");
                output.AppendLine(string.Join('\n', code.Split('\n').Where(line =>
                    !line.StartsWith("/// <param name = \"table\">", StringComparison.Ordinal))));
            }
        }
    }
}
