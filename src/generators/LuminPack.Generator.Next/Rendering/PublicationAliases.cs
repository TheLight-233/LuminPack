using System;
using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering;

/// <summary>Chooses unambiguous file aliases for resolved formatter calls.</summary>
internal sealed class PublicationAliases
{
    private readonly HashSet<string> _reserved;
    private readonly Dictionary<string, string> _existing;
    internal readonly SortedDictionary<string, string> Imports = new(StringComparer.Ordinal);

    /// <summary>Starts a file with its original helper imports and the compilation-wide exclusions.</summary>
    /// <param name="reserved">Names hidden by declarations or shared by different owners.</param>
    /// <param name="existing">Aliases already present in this contribution.</param>
    internal PublicationAliases(HashSet<string> reserved, Dictionary<string, string> existing)
    {
        _reserved = reserved;
        _existing = existing;
    }

    /// <summary>Checks only names the generator can use as aliases.</summary>
    /// <param name="name">A declaration in the consumer or a generated partial type.</param>
    /// <returns>Whether the spelling can affect alias selection.</returns>
    internal static bool IsCandidate(string name) =>
        name.EndsWith("Writer", StringComparison.Ordinal) || name.EndsWith("Reader", StringComparison.Ordinal) ||
        name.EndsWith("WriterJson", StringComparison.Ordinal) || name.EndsWith("ReaderJson", StringComparison.Ordinal) ||
        name.EndsWith("Binding", StringComparison.Ordinal) ||
        SourceAliases.IsCandidate(name) || name != "LuminPackSerializer" && PublicationLayout.IsAlias(name);

    /// <summary>Removes only the suffix appended by publication, keeping words from the model name.</summary>
    /// <param name="owner">The published owner name.</param>
    /// <returns>The readable prefix of its reader and writer aliases.</returns>
    internal static string Stem(string owner) => owner.EndsWith("Formatter", StringComparison.Ordinal)
        ? owner.Substring(0, owner.Length - "Formatter".Length) : owner;

    /// <summary>Reserves ambiguous stems before independently rendered contributions can be joined.</summary>
    /// <param name="owners">All published formatter and state owners.</param>
    /// <param name="reserved">The aliases excluded for this publication.</param>
    internal static void ReserveConflicts(IEnumerable<string> owners, HashSet<string> reserved)
    {
        var stems = new HashSet<string>(StringComparer.Ordinal);
        foreach (string owner in owners)
        {
            string stem = Stem(owner);
            if (stems.Add(stem))
                continue;
            reserved.Add(stem + "Writer");
            reserved.Add(stem + "Reader");
            reserved.Add(stem + "WriterJson");
            reserved.Add(stem + "ReaderJson");
        }
    }

    /// <summary>Uses a short name only when it identifies exactly one target.</summary>
    /// <param name="alias">The preferred spelling.</param>
    /// <param name="target">The fully qualified type, including closed generic arguments.</param>
    /// <returns>The alias or the original target when the spelling is unavailable.</returns>
    internal string Bind(string alias, string target)
    {
        if (_reserved.Contains(alias) || PublicationLayout.IsAlias(alias) &&
            PublicationLayout.AliasTarget(PublicationLayout.AliasIndex(alias)) != target)
            return target;
        if (_existing.TryGetValue(alias, out string? prior) || Imports.TryGetValue(alias, out prior))
            return prior == target ? alias : target;
        Imports.Add(alias, target);
        return alias;
    }
}
