using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string repository = Path.GetFullPath(args.Length == 0 ? "../../.." : args[0]);
string directory = Path.Combine(repository, "src/unity/LuminPack.Burst/Runtime/Generated");
bool verify = args.Contains("--verify", StringComparer.Ordinal);
string coreRoot = Path.Combine(repository, "src/core/LuminPack.Core");
int sourceArgument = Array.IndexOf(args, "--core-source-root");
if (sourceArgument >= 0)
    coreRoot = Path.GetFullPath(args[sourceArgument + 1]);
bool textOnly = args.Contains("--text-only", StringComparer.Ordinal);
var audit = new ProjectionAudit(coreRoot);
int reportIndex = Array.IndexOf(args, "--audit");
string? reportPath = reportIndex < 0 ? null : args[reportIndex + 1];
var files = new ProjectionFiles(directory, audit);
if (!CoreProjection.Generate(coreRoot, files))
    return 1;
if (textOnly)
    return files.Finish(verify, reportPath, textOnly) ? 0 : 1;

var inputs = new (string Type, string File, string[] Methods)[]
{
    ("CoreCopy", "Utility/Memory/Simd/LuminPackMarshal.Copy.cs", ["CopyWordPair", "CopyScalarBlock", "CopyShortBlock", "CopyShortCollection", "CopyMediumBlockCore", "CopyWideBlock", "CopyStreamingBlock"]),
    ("CoreCompression", "Utility/Compression/LuminCompressor.cs", ["CopyMatch", "CopyLongMatch", "CopyPeriodicVector", "CopyMatchCore8", "CopyMatch512", "CopyMatch256", "CopyMatch128", "ExtendMatch", "ExtendMatch512", "ExtendMatch256", "CountEqualBytes", "ExtendMatch128", "ExtendMatchScalar", "ReadU64", "TrailingZeroBytes"]),
    ("CoreXor", "Cryptography/LuminChaCha20Poly1305.cs", ["XorKeystream"]),
    ("CoreBooleanCopy", "Security/LuminPackInputPolicy.cs", ["CopyBooleans"])
};
var builder = new StringBuilder(CoreProjection.Header);
var options = CoreProjection.Modern;
foreach (var input in inputs)
{
    builder.Append("internal static unsafe class ").AppendLine(input.Type).AppendLine("{");
    string path = Path.Combine(coreRoot, input.File);
    string source = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
    builder.Append("// Core source SHA256: ").Append(input.File).Append(' ').Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))).Append('\n');
    var root = CSharpSyntaxTree.ParseText(source, options).GetRoot();
    foreach (string name in input.Methods)
    {
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);
        method = (MethodDeclarationSyntax)new RemoveInactiveBranches().Visit(method)!;
        method = method.WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.InternalKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword)));
        string body = method.NormalizeWhitespace().ToFullString()
            .Replace("LuminPackMarshal.CopyBlockUnaligned", "KernelMemory.CopyBlockUnaligned", StringComparison.Ordinal)
            .Replace("Unsafe.CopyBlockUnaligned", "KernelMemory.CopyBlockUnaligned", StringComparison.Ordinal)
            .Replace("CopyBlockUnaligned(ref *target,", "KernelMemory.CopyBlockUnaligned(ref *target,", StringComparison.Ordinal)
            .Replace("Environment.Is64BitProcess", "KernelMemory.Is64Bit", StringComparison.Ordinal);
        builder.AppendLine(body);
    }
    builder.AppendLine("}");
}
builder.Append("}\n#endif\n");
if (!files.Add(builder.ToString()))
    return 1;
int inventory = Array.IndexOf(args, "--inventory");
if (!audit.CheckInventory(inventory < 0 ? null : args[inventory + 1]))
    return 1;
return files.Finish(verify, reportPath, textOnly) ? 0 : 1;

/// <summary>Removes disabled text and directives after Roslyn has selected the modern Core algorithm branches.</summary>
internal sealed class RemoveInactiveBranches : CSharpSyntaxRewriter
{
    /// <summary>Preserves active algorithm syntax and documentation while dropping preprocessing trivia.</summary>
    /// <param name="trivia">The source trivia.</param>
    /// <returns>The active trivia, or an empty trivia for a disabled branch/directive.</returns>
    public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia)
        => trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia) ? default : base.VisitTrivia(trivia);
}
