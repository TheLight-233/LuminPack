using System;
using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Connects observed, source-owned version readers that publish distinct exact contracts.</summary>
internal sealed class GeneratedVersionPairs
{
    [ThreadStatic] private static GeneratedVersionPairs? _current;
    private readonly Dictionary<string, Family> _opens = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Family> _closed = new(StringComparer.Ordinal);

    /// <summary>Tests whether the existing generated reader can safely hand off an already parsed header.</summary>
    /// <param name="model">The binary receiver.</param>
    /// <returns>Whether this receiver has no observable work before its mapped branch.</returns>
    internal static bool IsSupported(PayloadRenderModel model) =>
        model is { Version: not null, IsStruct: false, Rejection: null, HasCallbacks: false, TrackReferences: false,
            SequenceBase: null, CollectionBase: null, Rent: null, ConstructorArguments: null } &&
        Array.TrueForAll(model.Members, static member => !member.Property || member.Mirrored);

    /// <summary>Records a proved open and closed receiver while both will be emitted.</summary>
    /// <param name="open">The emitted open receiver.</param>
    /// <param name="closed">The emitted closed receiver.</param>
    /// <param name="candidate">The independently proved substituted open table.</param>
    internal void Add(PayloadRenderModel open, PayloadRenderModel closed, VersionPairCandidate candidate)
    {
        if (_closed.ContainsKey(closed.GlobalName))
            return;

        if (!_opens.TryGetValue(open.GlobalName, out var family))
        {
            family = new Family(open.Readable, open.TypeParameters[0],
                GeneratedHelperNames.Resolve(open.GlobalName, open.Version!.Schema), open.Version);
            _opens.Add(open.GlobalName, family);
        }

        family.IntersectLegacyFields(closed.Version!);
        family.Closed.Add((closed.GlobalName, closed.Readable, candidate.Argument,
            GeneratedHelperNames.Resolve(closed.GlobalName, closed.Version!.Schema), BinaryEmitter.ExactVersionUsesProfile(closed)));
        _closed.Add(closed.GlobalName, family);
    }

    /// <summary>Gets the selected reader family, if a compatible owner is available.</summary>
    /// <param name="type">The exact rendered payload name.</param>
    /// <returns>The family for a known open or closed receiver.</returns>
    internal static Family? For(string type) => _current?.Find(type);

    /// <summary>Looks up the open family of a published receiver.</summary>
    /// <param name="type">The exact rendered payload name.</param>
    /// <returns>The compatible family, if any.</returns>
    private Family? Find(string type) =>
        _opens.TryGetValue(type, out var family) || _closed.TryGetValue(type, out family) ? family : null;

    /// <summary>Compares publication dependencies for generated version pairing.</summary>
    /// <param name="left">The previous publication's pairs.</param>
    /// <param name="right">The current publication's pairs.</param>
    /// <returns>Whether every emitted dependency is unchanged.</returns>
    internal static bool Same(GeneratedVersionPairs? left, GeneratedVersionPairs? right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null || left._opens.Count != right._opens.Count)
            return false;
        foreach (var entry in left._opens)
            if (!right._opens.TryGetValue(entry.Key, out var family) || !entry.Value.Same(family))
                return false;
        return true;
    }

    /// <summary>Activates the paired readers until this publication completes.</summary>
    /// <param name="pairs">The current immutable publication dependencies.</param>
    /// <returns>The preceding scope to restore on exit.</returns>
    internal static Scope Use(GeneratedVersionPairs? pairs)
    {
        var previous = _current;
        _current = pairs;
        return new Scope(previous);
    }

    /// <summary>Restores the surrounding generator publication.</summary>
    internal readonly struct Scope(GeneratedVersionPairs? prior) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => _current = prior;
    }

    /// <summary>The emitted open reader and its compatible closed receivers.</summary>
    internal sealed class Family(string readable, string parameter, string schema, VersionSchemaModel open)
    {
        internal readonly string Readable = readable;
        internal readonly string Parameter = parameter;
        internal readonly string Schema = schema;
        internal readonly List<(string Type, string Readable, string Argument, string Schema, bool ExactUsesProfile)> Closed = new();
        internal readonly string?[] SharedLegacyFields = StaticLegacyFields(open);

        /// <summary>Collects legacy fields whose exact construction is independent of the generic arguments.</summary>
        /// <param name="open">The emitted open schema.</param>
        /// <returns>The eligible field expressions at their original positions.</returns>
        private static string?[] StaticLegacyFields(VersionSchemaModel open)
        {
            var fields = new string?[open.FieldEntries.Length];
            for (int index = 0; index < fields.Length; index++)
                if (!open.RuntimeContracts[index])
                    fields[index] = open.FieldEntries[index];
            return fields;
        }

        /// <summary>Keeps only legacy fields constructed identically by every emitted receiver in the family.</summary>
        /// <param name="closed">The additional receiver's schema.</param>
        internal void IntersectLegacyFields(VersionSchemaModel closed)
        {
            for (int index = 0; index < SharedLegacyFields.Length; index++)
                if (index >= closed.FieldEntries.Length || closed.RuntimeContracts[index] ||
                    SharedLegacyFields[index] != closed.FieldEntries[index])
                    SharedLegacyFields[index] = null;
        }

        /// <summary>Spells a non-generic companion for the already disambiguated open schema.</summary>
        /// <returns>The helper identifier when there are shared legacy fields, otherwise null.</returns>
        internal string? SharedLegacyName()
        {
            if (!Array.Exists(SharedLegacyFields, static field => field != null))
                return null;
            string name = VersionSchemaModel.UnqualifiedName(Schema);
            return "Legacy_" + name.Substring(0, name.LastIndexOf('<'));
        }

        /// <summary>Checks whether the emitted receiver dependencies are unchanged.</summary>
        /// <param name="other">The current publication's family.</param>
        /// <returns>Whether the complete family has the same emitted dependencies.</returns>
        internal bool Same(Family other) => Readable == other.Readable && Parameter == other.Parameter &&
            Schema == other.Schema && Closed.SequenceEqual(other.Closed) && SharedLegacyFields.SequenceEqual(other.SharedLegacyFields);

        /// <summary>Spells the open schema class with one observed closed argument.</summary>
        /// <param name="argument">The closed type argument.</param>
        /// <returns>The qualified constructed schema type.</returns>
        internal string ClosedSchema(string argument) => Schema.Substring(0, Schema.LastIndexOf('<')) + "<" + argument + ">";
    }
}
