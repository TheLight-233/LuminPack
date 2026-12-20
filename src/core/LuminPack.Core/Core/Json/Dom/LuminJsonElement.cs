using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Row = LuminPack.LuminJsonDocument.Row;
using RowKind = LuminPack.LuminJsonDocument.RowKind;

namespace LuminPack;

/// <summary>The JSON value visible at an element or a mutable node.</summary>
public enum LuminJsonValueKind : byte
{
    /// <summary>A default element with no value.</summary>
    Undefined,
    /// <summary>An ordered sequence of named properties.</summary>
    Object,
    /// <summary>An ordered sequence of values.</summary>
    Array,
    /// <summary>A quoted string.</summary>
    String,
    /// <summary>A JSON number with its original spelling.</summary>
    Number,
    /// <summary>The true literal.</summary>
    True,
    /// <summary>The false literal.</summary>
    False,
    /// <summary>The null literal.</summary>
    Null
}

/// <summary>A read-only view of one JSON value. Copies refer to the same document.</summary>
public readonly partial struct LuminJsonElement
{
    private readonly LuminJsonDocument? _document;
    internal readonly int Index;
    private readonly uint _version;

    /// <summary>Constructs a view over a validated row.</summary>
    /// <param name="document">The owner of the indexed input.</param>
    /// <param name="index">The value row.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LuminJsonElement(LuminJsonDocument document, int index)
    {
        _document = document;
        Index = index;
        _version = document.Version;
    }

    internal bool IsDefined => _document is not null;

    private LuminJsonDocument? Owner
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            _document?.EnsureVersion(_version);
            return _document;
        }
    }

    internal LuminJsonDocument Document
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var document = _document ??
                LuminPackExceptionHelper.ThrowInvalidOperationException<LuminJsonDocument>("The JSON element is undefined.");
            document.EnsureVersion(_version);
            return document;
        }
    }

    /// <summary>Parses a string as an independently retained JSON value, without a disposal obligation.</summary>
    /// <param name="json">The complete JSON value.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A standalone element.</returns>
    public static LuminJsonElement Parse(string json, int maxDepth = 1024) => LuminJsonDocument.Own(json, maxDepth);

    /// <summary>Parses a private copy of a UTF-8 JSON value.</summary>
    /// <param name="utf8Json">The complete JSON value.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A standalone element.</returns>
    public static LuminJsonElement Parse(ReadOnlySpan<byte> utf8Json, int maxDepth = 1024) =>
        LuminJsonDocument.Own(utf8Json.ToArray(), maxDepth);

    /// <summary>Detaches this value from its document, retaining just the selected subtree.</summary>
    /// <returns>An independently owned element with no disposal obligation.</returns>
    public LuminJsonElement Clone() => Document.Clone(Index);

    /// <summary>Gets the token kind. An uninitialized element has kind Undefined.</summary>
    public LuminJsonValueKind ValueKind => _document is null ? LuminJsonValueKind.Undefined : Document.Kind(Index);

    /// <summary>Whether the raw representation is UTF-8.</summary>
    public bool IsUtf8
    {
        get
        {
            var document = Document;
            _ = document.Rows;
            return document.Utf8;
        }
    }

    /// <summary>Returns the last occurrence of the given ordinal property name.</summary>
    public LuminJsonElement this[string name] => GetProperty(name);

    /// <summary>Returns an array element at a zero-based index.</summary>
    public LuminJsonElement this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Document.ArrayItem(Index, index);
    }

    /// <summary>Gets the number of immediate array items without traversing them.</summary>
    /// <returns>The number of items.</returns>
    public int GetArrayLength() => Document.ContainerAtValidated(Index, LuminJsonValueKind.Array).UnpackedCount;

    /// <summary>Gets the number of immediate properties, including duplicate names.</summary>
    /// <returns>The number of properties.</returns>
    public int GetPropertyCount() => Document.ContainerAtValidated(Index, LuminJsonValueKind.Object).ChildCount;

    /// <summary>Gets a property by its decoded ordinal name.</summary>
    /// <param name="name">The property name.</param>
    /// <returns>The last matching value.</returns>
    public LuminJsonElement GetProperty(string name)
    {
        if (name is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(name));
        return GetProperty(name.AsSpan());
    }

    /// <summary>Gets a property by its decoded ordinal name.</summary>
    /// <param name="name">The property name.</param>
    /// <returns>The last matching value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuminJsonElement GetProperty(ReadOnlySpan<char> name)
    {
        var doc = Document;
        int match = doc.FindIndex(Index, name);
        return match >= 0 ? new LuminJsonElement(doc, match) : LuminPackExceptionHelper.ThrowKeyNotFoundException<LuminJsonElement>();
    }

    /// <summary>Gets a property by its decoded UTF-8 name.</summary>
    /// <param name="utf8Name">The unquoted UTF-8 name.</param>
    /// <returns>The last matching value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuminJsonElement GetProperty(ReadOnlySpan<byte> utf8Name)
    {
        var doc = Document;
        int match = doc.FindIndex(Index, utf8Name);
        return match >= 0 ? new LuminJsonElement(doc, match) : LuminPackExceptionHelper.ThrowKeyNotFoundException<LuminJsonElement>();
    }

    /// <summary>Tries to locate a property by its decoded ordinal name.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="value">The last matching value, or an undefined element.</param>
    /// <returns>Whether the property exists, even if its value is JSON null.</returns>
    public bool TryGetProperty(string name, out LuminJsonElement value)
    {
        if (name is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(name));
        return TryGetProperty(name.AsSpan(), out value);
    }

    /// <summary>Tries to locate a property by its decoded ordinal name.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="value">The last matching value, or an undefined element.</param>
    /// <returns>Whether the property exists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetProperty(ReadOnlySpan<char> name, out LuminJsonElement value) =>
        Document.Find(Index, name, out value);

    /// <summary>Tries to locate a property by its decoded UTF-8 name.</summary>
    /// <param name="utf8Name">The unquoted UTF-8 name.</param>
    /// <param name="value">The last matching value, or an undefined element.</param>
    /// <returns>Whether the property exists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetProperty(ReadOnlySpan<byte> utf8Name, out LuminJsonElement value) =>
        Document.Find(Index, utf8Name, out value);

    /// <summary>Enumerates immediate array items in source order.</summary>
    /// <returns>A value-type enumerator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ArrayEnumerator EnumerateArray()
    {
        var document = Document;
        return new(document, Index, document.ContainerAtValidated(Index, LuminJsonValueKind.Array));
    }

    /// <summary>Enumerates properties in source order, retaining duplicate names.</summary>
    /// <returns>A value-type enumerator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ObjectEnumerator EnumerateObject()
    {
        var document = Document;
        return new(document, Index, Index + document.ContainerAtValidated(Index, LuminJsonValueKind.Object).Width);
    }

    /// <summary>Returns the original JSON text including quotes, escapes and interior whitespace.</summary>
    /// <returns>The raw text excluding surrounding whitespace.</returns>
    public string GetRawText()
    {
        var doc = Document;
        return doc.RawText(doc.At(Index));
    }

    /// <summary>Borrows the exact UTF-8 token until the owner is disposed.</summary>
    /// <returns>A UTF-8 slice. Throws for UTF-16 input.</returns>
    public ReadOnlySpan<byte> GetRawUtf8()
    {
        var doc = Document;
        Row row = doc.At(Index);
        if (!doc.Utf8)
            LuminPackExceptionHelper.ThrowInvalidOperationException("The JSON input is UTF-16.");
        return doc.Bytes.Slice(row.Start, row.Length);
    }

    /// <summary>Borrows the exact UTF-16 token until the owner is disposed.</summary>
    /// <returns>A character slice. Throws for UTF-8 input.</returns>
    public ReadOnlySpan<char> GetRawUtf16()
    {
        var doc = Document;
        Row row = doc.At(Index);
        if (doc.Utf8)
            LuminPackExceptionHelper.ThrowInvalidOperationException("The JSON input is UTF-8.");
        return doc.Text.Slice(row.Start, row.Length);
    }

    /// <summary>Decodes a string value, or returns null for JSON null.</summary>
    /// <returns>The decoded text.</returns>
    public string? GetString()
    {
        var kind = ValueKind;
        if (kind == LuminJsonValueKind.Null)
            return null;
        if (kind != LuminJsonValueKind.String)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON string or null.");
        return Document.Decode(Index);
    }

    /// <summary>Borrows the decoded bytes of a UTF-8 string until document disposal.</summary>
    /// <param name="value">The decoded, unquoted content, or an empty span on failure.</param>
    /// <returns>True for any UTF-8 string, including escaped and empty strings.</returns>
    public bool TryGetStringUtf8(out ReadOnlySpan<byte> value)
    {
        value = default;
        if (!IsDefined)
            return false;
        var doc = Document;
        Row row = doc.At(Index);
        if (!doc.Utf8 || row.Kind is not (RowKind.PlainString or RowKind.EscapedString))
            return false;
        value = doc.StringUtf8(row);
        return true;
    }

    /// <summary>Borrows an unquoted, unescaped UTF-16 string body until its document is disposed.</summary>
    /// <param name="value">The original content, or an empty span on failure.</param>
    /// <returns>True for an unescaped UTF-16 string, including an empty one.</returns>
    public bool TryGetStringUtf16(out ReadOnlySpan<char> value)
    {
        value = default;
        if (!IsDefined)
            return false;
        var doc = Document;
        Row row = doc.At(Index);
        if (doc.Utf8 || row.Kind != RowKind.PlainString || row.Length < 2)
            return false;
        var raw = doc.Text.Slice(row.Offset, row.Length);
        if (MemoryMarshal.GetReference(raw) != '"')
            return false;
        value = raw.Slice(1, row.Length - 2);
        return true;
    }

    /// <summary>Decodes a string token into caller-owned UTF-8 storage, including escaped or UTF-16 input.</summary>
    /// <param name="destination">A window large enough for the decoded bytes.</param>
    /// <returns>The number of bytes written.</returns>
    public int CopyString(Span<byte> destination) => Document.CopyString(Index, destination);

    /// <summary>Decodes a string token into caller-owned character storage, including escaped or UTF-8 input.</summary>
    /// <param name="destination">A window large enough for the decoded characters.</param>
    /// <returns>The number of UTF-16 code units written.</returns>
    public int CopyString(Span<char> destination) => Document.CopyString(Index, destination);

    /// <summary>Compares a string token without allocating a decoded string.</summary>
    /// <param name="text">The decoded text.</param>
    /// <returns>Whether the text is ordinally equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ValueEquals(ReadOnlySpan<char> text) => Document.StringEquals(Index, text);

    /// <summary>Compares a string token with unescaped UTF-8 bytes.</summary>
    /// <param name="utf8Text">The decoded text in UTF-8.</param>
    /// <returns>Whether the bytes encode the same text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ValueEquals(ReadOnlySpan<byte> utf8Text) => Document.StringEquals(Index, utf8Text);

    /// <summary>Reads a Boolean literal.</summary>
    /// <returns>The Boolean value.</returns>
    public bool GetBoolean() => ValueKind switch
    {
        LuminJsonValueKind.True => true,
        LuminJsonValueKind.False => false,
        _ => LuminPackExceptionHelper.ThrowInvalidOperationException<bool>("Expected a JSON Boolean.")
    };

    /// <summary>Reads an exact signed 32-bit integer.</summary>
    /// <returns>The integer value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetInt32()
    {
        var doc = Document;
        ref readonly Row row = ref doc.RowAtValidated(Index);
        return AsInt32(in row);
    }

    /// <summary>Reads a numeric row with the corresponding element conversion rules.</summary>
    /// <param name="row">The currently validated row.</param>
    /// <returns>The converted number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int AsInt32(in Row row)
    {
        uint kind = row.Meta >> 29;
        ulong magnitude = row.Number;
        if (kind == (uint)RowKind.IntegerPositive && magnitude <= int.MaxValue)
            return (int)magnitude;
        if (kind == (uint)RowKind.IntegerNegative && magnitude <= 2147483648UL)
            return unchecked(-(int)magnitude);
        // Every valid Int32 already fitted one of the two integer cases above.
        // Other numbers are either floating tokens or outside the Int32 range.
        if (row.IsNumber)
            LuminPackExceptionHelper.ThrowFormatException("Invalid JSON integer");
        LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON number.");
        return default;
    }

    /// <summary>Reads an exact unsigned 32-bit integer.</summary>
    /// <returns>The integer value.</returns>
    public uint GetUInt32() => TryGetUInt32(out var value) ? value : Number<uint>(Document, Index);

    /// <summary>Reads an exact signed 64-bit integer.</summary>
    /// <returns>The integer value.</returns>
    public long GetInt64() => TryGetInt64(out var value) ? value : Number<long>(Document, Index);

    /// <summary>Reads an exact unsigned 64-bit integer.</summary>
    /// <returns>The integer value.</returns>
    public ulong GetUInt64() => TryGetUInt64(out var value) ? value : Number<ulong>(Document, Index);

    /// <summary>Reads a finite single-precision number.</summary>
    /// <returns>The rounded number.</returns>
    public float GetSingle() => TryGetSingle(out var value) ? value : Number<float>(Document, Index);

    /// <summary>Reads a finite double-precision number.</summary>
    /// <returns>The rounded number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double GetDouble()
    {
        var doc = Document;
        ref readonly Row row = ref doc.RowAtValidated(Index);
        return AsDouble(in row);
    }

    /// <summary>Reads a numeric row with the corresponding element conversion rules.</summary>
    /// <param name="row">The currently validated row.</param>
    /// <returns>The converted number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double AsDouble(in Row row)
    {
        uint kind = row.Meta >> 29;
        if (kind == (uint)RowKind.Floating)
            return BitConverter.Int64BitsToDouble(unchecked((long)row.Number));
        if (kind == (uint)RowKind.IntegerPositive)
            return row.Number;
        if (kind == (uint)RowKind.IntegerNegative)
            return -(double)row.Number;
        LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON number.");
        return default;
    }

    /// <summary>Reads the original decimal token without passing through double precision.</summary>
    /// <returns>The decimal value.</returns>
    public decimal GetDecimal() => TryGetDecimal(out var value) ? value : Number<decimal>(Document, Index);

    /// <summary>Decodes a number through the same bounded scalar kernel as a generated model.</summary>
    /// <typeparam name="T">The target numeric type.</typeparam>
    /// <param name="doc">The owner of the token.</param>
    /// <param name="index">The token row.</param>
    /// <returns>The decoded value.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T Number<T>(LuminJsonDocument doc, int index) where T : struct
    {
        Row row = doc.At(index);
        var input = doc.Utf8 ? doc.Bytes.Slice(row.Start, row.Length) :
            MemoryMarshal.AsBytes(doc.Text.Slice(row.Start, row.Length));
        int head = doc.Utf8 ? MemoryMarshal.GetReference(input) : MemoryMarshal.GetReference(MemoryMarshal.Cast<byte, char>(input));
        if ((uint)(head - '0') > 9 && head != '-')
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON number.");
        var reader = new LuminPackJsonReader(ref input, null!) { CurrentTokenType = LuminPackJsonReader.JsonTokenType.Number };
        return doc.Utf8 ? reader.Read<T, LuminPackUtf8LengthOptions>() : reader.Read<T, LuminPackUtf16LengthOptions>();
    }

    /// <summary>Returns the original JSON spelling of this value.</summary>
    /// <returns>The raw text, or an empty string for an undefined element.</returns>
    public override string ToString() => _document is null ? string.Empty : GetRawText();
}
