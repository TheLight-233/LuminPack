using System;
using System.Collections.Generic;

namespace LuminPack.SourceGenerator.Next.Model;

/// <summary>Retains the namespace information necessary to distinguish readable generated owner names.</summary>
internal sealed class TypeNameAmbiguities : IEquatable<TypeNameAmbiguities>
{
    internal static readonly TypeNameAmbiguities Empty = new(null, null);

    private readonly HashSet<string>? _simpleNames;
    private readonly Dictionary<string, string>? _qualifications;
    private readonly HashSet<string>? _reservedAliases;

    /// <summary>Captures the complete ambiguity information for one consuming compilation.</summary>
    /// <param name="simpleNames">The repeated source and framework type names.</param>
    /// <param name="qualifications">The replacements for colliding flattened qualifications.</param>
    /// <param name="reservedAliases">Consumer declarations that can hide a generated alias.</param>
    internal TypeNameAmbiguities(HashSet<string>? simpleNames, Dictionary<string, string>? qualifications, HashSet<string>? reservedAliases = null)
    {
        _simpleNames = simpleNames;
        _qualifications = qualifications;
        _reservedAliases = reservedAliases;
    }

    /// <summary>Copies the consumer's reserved spellings into a publication-local set.</summary>
    /// <returns>An independent set for the generated declarations and bindings.</returns>
    internal HashSet<string> ReservedAliases() => _reservedAliases == null
        ? new(StringComparer.Ordinal) : new(_reservedAliases, StringComparer.Ordinal);

    /// <summary>Checks whether the readable name must include the enclosing namespaces or types.</summary>
    /// <param name="name">The simple source identifier.</param>
    /// <returns>Whether the simple name is ambiguous.</returns>
    internal bool Qualify(string name) => _simpleNames?.Contains(name) == true;

    /// <summary>Gets the distinct owner name for a type whose flattened qualification collides.</summary>
    /// <param name="text">The original type spelling.</param>
    /// <param name="start">The beginning of the qualified type name.</param>
    /// <param name="length">The number of characters before any type arguments.</param>
    /// <returns>The owner name, or null when normal qualification is sufficient.</returns>
    internal string? Replacement(string text, int start, int length) => _qualifications != null &&
        _qualifications.TryGetValue(text.Substring(start, length).Replace("@", string.Empty), out string? replacement)
            ? replacement : null;

    /// <inheritdoc/>
    public bool Equals(TypeNameAmbiguities? other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (other == null || (_simpleNames?.Count ?? 0) != (other._simpleNames?.Count ?? 0) ||
            (_qualifications?.Count ?? 0) != (other._qualifications?.Count ?? 0))
            return false;
        if ((_reservedAliases?.Count ?? 0) != (other._reservedAliases?.Count ?? 0) ||
            _reservedAliases != null && !_reservedAliases.SetEquals(other._reservedAliases!))
            return false;
        if (_simpleNames != null && !_simpleNames.SetEquals(other._simpleNames!))
            return false;
        if (_qualifications != null)
            foreach (var pair in _qualifications)
                if (!other._qualifications!.TryGetValue(pair.Key, out string? value) || value != pair.Value)
                    return false;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as TypeNameAmbiguities);

    /// <inheritdoc/>
    public override int GetHashCode() => (_simpleNames?.Count ?? 0) ^ (_qualifications?.Count ?? 0);
}
