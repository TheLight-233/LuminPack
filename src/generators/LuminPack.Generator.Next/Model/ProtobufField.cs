using System;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Model;

/// <summary>The Protobuf scalar or nested message selected for one field.</summary>
internal enum ProtobufKind
{
    Invalid, Int32, UInt32, Int64, UInt64, Bool, Enum, Float, Double, String, Bytes, Message, Struct,
    SInt32, SInt64, Fixed32, Fixed64,
}

/// <summary>How the field is collected or tracks presence.</summary>
internal enum ProtobufCardinality
{
    Singular, Nullable, Optional, List, Array, Map, Inline,
}

/// <summary>One normalized field in number order. The CLR spelling retains enum and nested message identities.</summary>
internal sealed class ProtobufField : IEquatable<ProtobufField>
{
    internal readonly uint Number;
    internal readonly ProtobufCardinality Cardinality;
    internal readonly string Type;
    internal readonly ProtobufKind Kind;
    internal readonly bool Packed;
    /// <summary>Whether the field can be matched on a private cursor without observable construction.</summary>
    internal readonly bool CanMatch;
    /// <summary>Whether a single embedded value type can supply previously published references.</summary>
    internal readonly bool SeedStruct;
    /// <summary>Whether the selected writer has the typed packed integer helper.</summary>
    internal readonly bool TypedPacked;
    /// <summary>Whether this runtime supports writing a scalar into a reserved field run.</summary>
    internal readonly bool CanReserve;
    /// <summary>Sorted case numbers for an inline or wrapped oneof, or null for an ordinary field.</summary>
    internal readonly uint[]? OneOf;
    /// <summary>The name of an explicitly numbered scalar or mixed oneof group.</summary>
    internal readonly string? Group;
    /// <summary>Whether this singular message can stage adjacent segments in one bounded read.</summary>
    internal readonly bool MergeSegments;
    internal readonly string? KeyType;
    internal readonly ProtobufKind KeyKind;

    /// <summary>Captures the field's complete wire and storage identity.</summary>
    /// <param name="number">The explicit field number.</param>
    /// <param name="cardinality">The collection or presence contract.</param>
    /// <param name="type">The CLR value type.</param>
    /// <param name="kind">The element encoding.</param>
    /// <param name="packed">Whether to use packed output.</param>
    /// <param name="keyType">The CLR map key type.</param>
    /// <param name="keyKind">The map key encoding.</param>
    /// <param name="canMatch">Whether a checked read can compare this field without application code.</param>
    /// <param name="seedStruct">Whether the value type contains references eligible for reuse.</param>
    /// <param name="typedPacked">Whether to preserve the integer type for bulk varint writes.</param>
    /// <param name="canReserve">Whether the generated writer may use a checked scalar run.</param>
    /// <param name="oneOf">The accepted branch numbers, or null for ordinary fields.</param>
    /// <param name="group">The optional oneof group shared by separately numbered members.</param>
    /// <param name="mergeSegments">Whether a nested reader may consume adjacent occurrences.</param>
    internal ProtobufField(uint number, ProtobufCardinality cardinality, string type, ProtobufKind kind, bool packed,
        string? keyType, ProtobufKind keyKind, bool canMatch, bool seedStruct, bool typedPacked, bool canReserve, uint[]? oneOf = null,
        string? group = null, bool mergeSegments = false)
    {
        Number = number;
        OneOf = oneOf;
        Group = group;
        MergeSegments = mergeSegments;
        Cardinality = cardinality;
        Type = type;
        Kind = kind;
        Packed = packed;
        KeyType = keyType;
        KeyKind = keyKind;
        CanMatch = canMatch;
        SeedStruct = canMatch && seedStruct;
        TypedPacked = typedPacked;
        CanReserve = canReserve;
    }

    /// <inheritdoc/>
    public bool Equals(ProtobufField? other) => other != null && Number == other.Number && Cardinality == other.Cardinality &&
        Group == other.Group && MergeSegments == other.MergeSegments && Type == other.Type && Kind == other.Kind &&
        Packed == other.Packed && KeyType == other.KeyType && KeyKind == other.KeyKind &&
        (ReferenceEquals(OneOf, other.OneOf) || OneOf != null && other.OneOf != null && OneOf.SequenceEqual(other.OneOf)) &&
        CanMatch == other.CanMatch && SeedStruct == other.SeedStruct && TypedPacked == other.TypedPacked && CanReserve == other.CanReserve;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as ProtobufField);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)Number;
}
