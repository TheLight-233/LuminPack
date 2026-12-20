using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Produces one deterministic, independently checked file per projected Core type.</summary>
internal sealed class ProjectionFiles(string directory, ProjectionAudit audit)
{
    private readonly SortedDictionary<string, string> _files = new(StringComparer.Ordinal);

    /// <summary>Separates top-level declarations while retaining each source marker and the original aliases.</summary>
    /// <param name="source">Complete namespace containing the projected types.</param>
    /// <returns>Whether every emitted overload matches Core.</returns>
    internal bool Add(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp9,
            preprocessorSymbols: ["LUMINPACK_BURST"]));
        var scope = tree.GetRoot().DescendantNodes().OfType<NamespaceDeclarationSyntax>().Single();
        foreach (var type in scope.Members.OfType<TypeDeclarationSyntax>())
        {
            string name = type.Identifier.ValueText + ".g.cs";
            var used = type.DescendantTokens().Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal);
            var imports = scope.Usings.Where(import => import.Alias == null || used.Contains(import.Alias.Name.Identifier.ValueText));
            var unit = scope.WithUsings(SyntaxFactory.List(imports))
                .WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(type));
            var compilation = (CompilationUnitSyntax)tree.GetRoot();
            var required = compilation.Usings.Where(import => import.Alias != null
                ? used.Contains(import.Alias.Name.Identifier.ValueText)
                : import.Name?.ToString() switch
                {
                    "System.Buffers.Binary" => used.Contains("BinaryPrimitives"),
                    "System.Buffers" => used.Contains("OperationStatus"),
                    "System.Runtime.InteropServices" => used.Overlaps(["MemoryMarshal", "StructLayout", "LayoutKind"]),
                    "System.Runtime.CompilerServices" => used.Contains("MethodImpl"),
                    _ => true
                });
            var root = compilation.WithUsings(SyntaxFactory.List(required))
                .WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(unit));
            string result = root.NormalizeWhitespace("    ", "\n").ToFullString().TrimEnd() + "\n";
            result = Regex.Replace(result, @"(name|cref) = """, "$1=\"");
            result = Regex.Replace(result, @"(?m)^( +)/// (.+)$", match =>
                Regex.Replace(match.Groups[2].Value, @">(?=<(param|typeparam|returns|remarks)\b)",
                    ">\n" + match.Groups[1].Value + "/// ").Insert(0, match.Groups[1].Value + "/// "));
            // Keep the byte mask constants reviewable in a diff.
            result = Regex.Replace(result, @"(?m)^( +)(0x[0-9A-F]{16}UL, ){4,}.*$", WrapConstants);
            if (!audit.Check(result))
                return false;
            _files.Add(name, result);
        }
        return true;
    }

    /// <summary>Wraps the generated read-only lookup data in groups of four words.</summary>
    /// <param name="line">One constant array line.</param><returns>The same values in the same order.</returns>
    private static string WrapConstants(Match line)
    {
        string indent = line.Groups[1].Value;
        return string.Join(",\n", line.Value.Trim().Split(", ").Chunk(4).Select(chunk => indent + string.Join(", ", chunk)));
    }

    /// <summary>Verifies or writes all files after the entire translation has passed the independent checks.</summary>
    /// <param name="verify">Require exact on-disk matches.</param><param name="report">Optional per-method audit file.</param>
    /// <param name="textOnly">Whether the standalone block kernels were omitted.</param><returns>Whether all requested files match.</returns>
    internal bool Finish(bool verify, string? report, bool textOnly)
    {
        audit.Report(report);
        if (!verify)
            Directory.CreateDirectory(directory);
        if (!textOnly && Directory.Exists(directory))
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.g.cs"))
            {
                if (!_files.ContainsKey(Path.GetFileName(path)))
                {
                    Console.Error.WriteLine($"Unexpected Burst projection {path}.");
                    return false;
                }
            }
        }
        foreach (var (name, source) in _files)
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path) && File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal) == source)
                continue;
            if (verify)
            {
                Console.Error.WriteLine($"Missing or stale Burst projection {path}.");
                return false;
            }
            File.WriteAllText(path, source, new UTF8Encoding(false));
        }
        Console.WriteLine($"{(verify ? "Verified" : "Projected")} {_files.Count} Burst source files.");
        return true;
    }
}
