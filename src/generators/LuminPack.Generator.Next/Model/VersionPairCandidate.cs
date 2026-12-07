using System;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Model;

/// <summary>The closed construction and its proven substituted open descriptor table.</summary>
internal sealed class VersionPairCandidate(string definition, string argument, ulong[] descriptors) : IEquatable<VersionPairCandidate>
{
    /// <summary>The opened declaration identity.</summary>
    internal readonly string Definition = definition;

    /// <summary>The source spelling of the closed type argument.</summary>
    internal readonly string Argument = argument;

    /// <summary>The complete table the open writer emits for this construction.</summary>
    internal readonly ulong[] Descriptors = descriptors;

    /// <inheritdoc/>
    public bool Equals(VersionPairCandidate? other) => ReferenceEquals(this, other) || other != null &&
        Definition == other.Definition && Argument == other.Argument && Descriptors.SequenceEqual(other.Descriptors);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as VersionPairCandidate);

    /// <inheritdoc/>
    public override int GetHashCode() => Definition.GetHashCode() ^ Argument.GetHashCode();
}
