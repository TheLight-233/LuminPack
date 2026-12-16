using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering;

/// <summary>Shortens qualified names after all target-specific projections and formatter joins.</summary>
internal sealed class SourceAliases
{
    private static readonly Dictionary<string, string> Namespaces = new(StringComparer.Ordinal)
    {
        ["global::System"] = "Bcl",
        ["global::System.Collections.Generic"] = "Generic",
        ["global::System.Collections.Concurrent"] = "Concurrent",
        ["global::System.Collections.Immutable"] = "Immutable",
        ["global::System.Collections.ObjectModel"] = "ObjectModel",
        ["global::System.Runtime.CompilerServices"] = "CompilerServices",
        ["global::System.Runtime.InteropServices"] = "Interop",
        ["global::System.Buffers"] = "Buffers",
        ["global::LuminPack.Code"] = "PackCode",
        ["global::LuminPack.Core"] = "PackCore",
        ["global::LuminPack.Option"] = "Profiles",
        ["global::LuminPack.Utility"] = "PackUtility",
        ["global::LuminPack.Generated"] = "PackGenerated",
    };
    private static readonly Regex Qualified = new(@"(?<![\w@])global::[\w@]+(?:\.[\w@]+)+", RegexOptions.Compiled);
    private readonly HashSet<string> _reserved;
    private readonly HashSet<string> _modelNamespaces;
    private readonly string _extensions;
    private readonly Dictionary<string, string> _types = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<string, string> _files = new();

    /// <summary>Records exact type targets separately from namespace prefixes that can also qualify generic types.</summary>
    /// <param name="extensions">The fully qualified extension container.</param>
    /// <param name="modelNamespaces">Namespaces known to contain retained models.</param>
    /// <param name="reserved">Names already claimed by declarations.</param>
    private SourceAliases(string extensions, HashSet<string> modelNamespaces, HashSet<string> reserved)
    {
        _extensions = extensions;
        _modelNamespaces = modelNamespaces;
        _reserved = reserved;
        for (int i = 0; i < PublicationLayout.AliasCount; i++)
            _types.Add(PublicationLayout.AliasTarget(i), PublicationLayout.AliasName(i));
        _types.Add(extensions, "GeneratedExtensions");
    }

    /// <summary>Checks whether a declaration could shadow a presentation alias.</summary>
    /// <param name="name">The declared identifier.</param>
    /// <returns>Whether this name affects the final source text.</returns>
    internal static bool IsCandidate(string name) => name is "Models" or "GeneratedExtensions" || Namespaces.ContainsValue(name);

    /// <summary>Reuses shortened files only while all name selection facts remain equal.</summary>
    /// <param name="assembly">The consumer's assembly name.</param>
    /// <param name="models">Retained payloads with known namespaces.</param>
    /// <param name="reserved">The declaration names excluded from aliasing.</param>
    /// <param name="prior">The preceding publication's presentation cache.</param>
    /// <returns>The spelling rules for this compilation.</returns>
    internal static SourceAliases Create(string assembly, List<TypeModel> models, HashSet<string> reserved, SourceAliases? prior)
    {
        string extensions = "global::LuminPack.Generated." + GeneratedNames.Extension(assembly);
        var spaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in models)
            if (model.Identity.Namespace is { Length: > 0 } space && space.Contains(".") && space != "LuminPack.Generated")
                spaces.Add("global::" + space);
        return prior != null && prior._extensions == extensions && prior._modelNamespaces.SetEquals(spaces) &&
            prior._reserved.SetEquals(reserved) ? prior : new SourceAliases(extensions, spaces, reserved);
    }

    /// <summary>Reuses presentation by identity for unchanged source contributions.</summary>
    /// <param name="source">The final projected file.</param>
    /// <returns>The file with its used aliases.</returns>
    internal string Apply(string source) => _files.GetValue(source, Shorten);

    /// <summary>Rewrites only qualified code tokens. Alias targets remain independent of other using directives.</summary>
    /// <param name="source">The final projected file.</param>
    /// <returns>The file with a deterministic header and short references in its body.</returns>
    private string Shorten(string source)
    {
        int body = source.IndexOf("namespace ", StringComparison.Ordinal);
        if (body < 0 || source.IndexOf("global::", body, StringComparison.Ordinal) < 0)
            return source;
        var existing = new Dictionary<string, string>(StringComparer.Ordinal);
        for (Match import = CompactPublication.Imports.Match(source, 0, body); import.Success; import = import.NextMatch())
            if (import.Groups[1].Success)
                existing[import.Groups[1].Value] = import.Groups[2].Value;
        var aliases = new PublicationAliases(_reserved, existing);
        using var output = new PooledTextBuffer(source.Length);
        int copied = body;
        for (Match match = Qualified.Match(source, body); match.Success; match = match.NextMatch())
        {
            int start = match.Index;
            int line = source.LastIndexOf('\n', start) + 1;
            if (source.AsSpan(line, start - line).Trim().SequenceEqual("using".AsSpan()))
                continue;
            // Only literal-bearing lines need lexical disambiguation. Generated literals occupy a single line.
            if (GeneratedText.MayContainLiteral(source, line, start - line))
            {
                int end = source.IndexOf('\n', start);
                var root = GeneratedText.ParseLiteralLine(source, line, (end < 0 ? source.Length : end) - line)!;
                if (root.FindToken(start - line).Text != "global")
                    continue;
            }
            string path = match.Value;
            for (int length = path.Length; length > 0; length = path.LastIndexOf('.', length - 1))
            {
                string prefix = path.Substring(0, length);
                if (!_types.TryGetValue(prefix, out string? alias) || start + length < source.Length && source[start + length] == '<')
                {
                    if (length == path.Length)
                        continue;
                    if (!Namespaces.TryGetValue(prefix, out alias))
                    {
                        if (!_modelNamespaces.Contains(prefix))
                            continue;
                        alias = "Models";
                    }
                }
                string name = aliases.Bind(alias, prefix);
                if (name == prefix)
                    continue;
                output.Append(source, copied, start - copied);
                if (prefix.EndsWith("Attribute", StringComparison.Ordinal))
                    output.Append('@');
                output.Append(name);
                copied = start + length;
                break;
            }
        }
        if (copied == body)
            return source;
        output.Append(source, copied, source.Length - copied);
        using var header = new PooledTextBuffer(body + 256);
        header.Append(source, 0, body);
        foreach (var alias in aliases.Imports)
            header.Append("using ").Append(alias.Key).Append(" = ").Append(alias.Value).Append(";\n");
        if (aliases.Imports.Count != 0)
            header.Append('\n');
        output.Prepend(header);
        return output.ToString();
    }
}
