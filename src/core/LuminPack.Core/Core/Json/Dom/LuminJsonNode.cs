using System.Diagnostics.CodeAnalysis;
using LuminPack.Code;

namespace LuminPack;

/// <summary>A mutable JSON tree. Parsed nodes retain immutable source ranges until a child changes.</summary>
/// <remarks>Each node has at most one parent. Remove it or use <see cref="DeepClone"/> before reparenting.
/// A null assignment stores a JSON null node. Use property removal to delete an entry.</remarks>
public abstract partial class LuminJsonNode
{
    internal LuminJsonElement Source;
    internal bool Changed;

    /// <summary>Initializes an original subtree or an independently constructed node.</summary>
    /// <param name="source">The original value, or an undefined element for a newly constructed node.</param>
    private protected LuminJsonNode(LuminJsonElement source)
    {
        Source = source;
        Changed = !source.IsDefined;
    }

    /// <summary>The containing object or array, or null at the root.</summary>
    public LuminJsonContainer? Parent { get; internal set; }

    /// <summary>The kind of this node.</summary>
    public abstract LuminJsonValueKind ValueKind { get; }

    /// <summary>Gets or replaces the last named property, adding a missing property at the end.</summary>
    [AllowNull]
    public LuminJsonNode this[string name]
    {
        get => AsObject().Get(name);
        set => AsObject().Set(name, value);
    }

    /// <summary>Gets or replaces an array item at a zero-based position.</summary>
    [AllowNull]
    public LuminJsonNode this[int index]
    {
        get => AsArray().Get(index);
        set => AsArray().Set(index, value);
    }

    /// <summary>Parses an independently owned mutable tree without creating wrappers for its children.</summary>
    /// <param name="json">The complete JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>The mutable root.</returns>
    public static LuminJsonNode Parse(string json, int maxDepth = 1024) => Wrap(LuminJsonElement.Parse(json, maxDepth));

    /// <summary>Parses a private UTF-8 snapshot, deferring child materialization.</summary>
    /// <param name="utf8Json">The complete UTF-8 JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>The mutable root.</returns>
    public static LuminJsonNode Parse(ReadOnlySpan<byte> utf8Json, int maxDepth = 1024) =>
        Wrap(LuminJsonElement.Parse(utf8Json, maxDepth));

    /// <summary>Creates a single wrapper over an owned subtree.</summary>
    /// <param name="source">An independently retained original element.</param>
    /// <returns>The wrapper matching the element kind.</returns>
    internal static LuminJsonNode Wrap(LuminJsonElement source) => source.ValueKind switch
    {
        LuminJsonValueKind.Array => new LuminJsonArray(source),
        LuminJsonValueKind.Object => new LuminJsonObject(source),
        LuminJsonValueKind.Undefined => LuminPackExceptionHelper.ThrowInvalidOperationException<LuminJsonNode>("Undefined JSON value."),
        _ => new LuminJsonValue(source)
    };

    /// <summary>Gets an independent read-only snapshot of the current subtree.</summary>
    /// <returns>An element unaffected by later edits.</returns>
    public LuminJsonElement ToElement() => Changed ? LuminJsonElement.Parse(ToJsonString(), 0) : Source.Clone();

    /// <summary>Copies the current subtree without retaining any mutable children.</summary>
    /// <returns>A new, unparented root.</returns>
    public LuminJsonNode DeepClone() => Wrap(ToElement());

    /// <summary>Accesses the object operations of this node.</summary>
    /// <returns>This object.</returns>
    public LuminJsonObject AsObject() => this as LuminJsonObject ??
        LuminPackExceptionHelper.ThrowInvalidOperationException<LuminJsonObject>("Expected a JSON object.");

    /// <summary>Accesses the array operations of this node.</summary>
    /// <returns>This array.</returns>
    public LuminJsonArray AsArray() => this as LuminJsonArray ??
        LuminPackExceptionHelper.ThrowInvalidOperationException<LuminJsonArray>("Expected a JSON array.");

    /// <summary>Accesses the scalar operations of this node.</summary>
    /// <returns>This scalar.</returns>
    public LuminJsonValue AsValue() => this as LuminJsonValue ??
        LuminPackExceptionHelper.ThrowInvalidOperationException<LuminJsonValue>("Expected a JSON scalar.");

    /// <summary>Reads the scalar as <c>int</c>.</summary>
    /// <returns>The decoded value.</returns>
    public int GetInt32() => AsValue().ReadInt32();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Int32 value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(int value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>long</c>.</summary>
    /// <returns>The decoded value.</returns>
    public long GetInt64() => AsValue().ReadInt64();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Int64 value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(long value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>uint</c>.</summary>
    /// <returns>The decoded value.</returns>
    public uint GetUInt32() => AsValue().ReadUInt32();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The UInt32 value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(uint value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>ulong</c>.</summary>
    /// <returns>The decoded value.</returns>
    public ulong GetUInt64() => AsValue().ReadUInt64();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The UInt64 value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(ulong value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>float</c>.</summary>
    /// <returns>The decoded value.</returns>
    public float GetSingle() => AsValue().ReadSingle();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Single value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(float value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>double</c>.</summary>
    /// <returns>The decoded value.</returns>
    public double GetDouble() => AsValue().ReadDouble();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Double value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(double value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>decimal</c>.</summary>
    /// <returns>The decoded value.</returns>
    public decimal GetDecimal() => AsValue().ReadDecimal();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Decimal value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(decimal value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>bool</c>.</summary>
    /// <returns>The decoded value.</returns>
    public bool GetBoolean() => AsValue().ReadBoolean();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The Boolean value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(bool value) => LuminJsonValue.Create(value);

    /// <summary>Reads the scalar as <c>string?</c>.</summary>
    /// <returns>The decoded value.</returns>
    public string? GetString() => AsValue().ReadString();

    /// <summary>Creates an independent scalar node.</summary>
    /// <param name="value">The String value.</param>
    /// <returns>The new node.</returns>
    public static implicit operator LuminJsonNode(string? value) => LuminJsonValue.Create(value);
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Creates a mutable tree independent of the document and its lifetime.</summary>
    /// <returns>An editable subtree.</returns>
    public LuminJsonNode ToNode() => LuminJsonNode.Wrap(Clone());
}
