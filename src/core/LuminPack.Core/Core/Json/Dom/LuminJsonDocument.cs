using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Runtime.InteropServices;
using LuminPack.Utility;
using LuminPack.Code;

namespace LuminPack;

/// <summary>A validated, read-only JSON document over UTF-8 bytes or UTF-16 text.</summary>
/// <remarks>Dispose after the last reader finishes. Elements, enumerators and borrowed spans share the
/// document lifetime. Use <see cref="LuminJsonElement.Clone"/> to retain a subtree independently.</remarks>
public sealed partial class LuminJsonDocument : IDisposable
{
    /// <summary>Identifies the token representation stored in a row header.</summary>
    internal enum RowKind : byte
    {
        PlainString = 0,
        EscapedString = 1,
        Literal = 2,
        IntegerPositive = 3,
        IntegerNegative = 4,
        Floating = 5,
        Array = 6,
        Object = 7
    }

    // Like yyjson_val and unsafe_yyjson_get_next (yyjson 0.13.0, YaoYuan,
    // MIT, docs/yyjson-LICENSE.txt), every value occupies one 16-byte slot.
    // A container stores its direct count and relative subtree width together
    // in the payload. Source positions stay in the original encoding units.
    // Repeated object headers can also carry a small key map in the high
    // bits of their count word. Offset bit 30 distinguishes those headers.
    internal readonly struct Row
    {
        private const uint LengthMask = (1u << 29) - 1;
        internal const int MaxLength = (1 << 29) - 1;

        internal readonly int Offset;
        internal readonly uint Meta;
        internal readonly ulong Number;

        /// <summary>Creates a row from packed metadata and its kind-specific payload.</summary>
        /// <param name="offset">Source offset with its sign bit set for containers.</param>
        /// <param name="meta">Packed kind and length, or the open frame parent.</param>
        /// <param name="number">Scalar payload, container bounds or parser state.</param>
        internal Row(int offset, uint meta, ulong number = 0)
        {
            Offset = offset;
            Meta = meta;
            Number = number;
        }

        internal bool Container => Offset < 0;
        internal int Start => Offset & MaxLength;
        internal bool HasKeyMap => (Offset & (1 << 30)) != 0;
        internal RowKind Kind => (RowKind)(Meta >> 29);
        internal int Length => (int)(Meta & LengthMask);
        internal bool IsObject => Kind == RowKind.Object;
        internal bool IsEscapedString => Kind == RowKind.EscapedString;
        internal bool IsNumber => (uint)(Kind - RowKind.IntegerPositive) <= (uint)(RowKind.Floating - RowKind.IntegerPositive);
        internal bool IsFloating => Kind == RowKind.Floating;
        internal bool IsNegative => Kind == RowKind.IntegerNegative;
        internal int UnpackedCount => (int)(Number >> 32);
        internal int ChildCount => HasKeyMap ? (byte)(Number >> 32) : UnpackedCount;
        internal int Width => (int)(uint)Number;
        internal int DecodedStart => (int)(Number >> 32);
        internal int DecodedLength => (int)(uint)Number;
        internal int Step
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Offset < 0 ? (int)(uint)Number : 1;
        }

        /// <summary>Creates a scalar token row with its kind and decoded payload.</summary>
        /// <param name="start">First source code unit of the token.</param>
        /// <param name="length">Complete token length including quotes and escapes.</param>
        /// <param name="kind">Scalar representation kind.</param>
        /// <param name="number">Decoded integer magnitude, floating-point bits or optional string data.</param>
        /// <returns>The initialized token row.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Row Token(int start, int length, RowKind kind, ulong number = 0) =>
            new(start, ((uint)kind << 29) | (uint)length, number);

        /// <summary>Creates an object or array row.</summary>
        /// <param name="start">First source code unit of the container.</param>
        /// <param name="length">Complete container span including brackets or braces.</param>
        /// <param name="isObject">Whether the container is an object rather than an array.</param>
        /// <param name="width">Rows from the header through the last descendant, inclusive.</param>
        /// <param name="count">Immediate array items or object properties.</param>
        /// <returns>The initialized container row.</returns>
        internal static Row ContainerRow(int start, int length, bool isObject, int width, int count) =>
            new(start | int.MinValue, ((uint)(isObject ? RowKind.Object : RowKind.Array) << 29) | (uint)length,
                ((ulong)(uint)count << 32) | (uint)width);
    }

    private Row[]? _rows;
    private ReadOnlyMemory<byte> _utf8;
    // A validated input always has at least one code unit. Only a UTF-16
    // document owns a string and only a UTF-8 document has decoded bytes.
    private object? _textStorage;
    private int _decodedLength;
    // Called for escaped UTF-8 tokens and reusable UTF-8 storage only.
    private byte[]? DecodedBytes => Unsafe.As<byte[]>(_textStorage);
    // Only a detached document is unreachable through a public IDisposable owner.
    // Sharing its root on Clone is safe even after a generated field has been replaced.
    private enum Storage : byte { Detached, ManagedDocument, RentedIndex, RentedInputAndIndex }
    private readonly Storage _storage;

    private bool Pooled => _storage >= Storage.RentedIndex;

    /// <summary>Attaches complete input storage to its finished index.</summary>
    /// <param name="rows">Only fully validated rows are published.</param>
    /// <param name="utf8">The UTF-8 window, empty for character input.</param>
    /// <param name="text">The source string for UTF-16 input.</param>
    /// <param name="storage">The ownership and lifetime of the source and metadata.</param>
    /// <param name="decoded">Packed text for escaped UTF-8 strings, empty for all other input.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private LuminJsonDocument(Row[] rows, ReadOnlyMemory<byte> utf8, string? text, Storage storage, DecodedBuffer decoded = default)
    {
        _rows = rows;
        _utf8 = utf8;
        _textStorage = (object?)text ?? decoded.Buffer;
        _storage = storage;
        _decodedLength = decoded.Used;
    }

    /// <summary>Gets the single top-level JSON value.</summary>
    public LuminJsonElement RootElement
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            _ = Rows;
            return new LuminJsonElement(this, 0);
        }
    }

    /// <summary>Parses an immutable string without transcoding or copying its content.</summary>
    /// <param name="json">One complete UTF-16 JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A document owning a pooled index.</returns>
    public static LuminJsonDocument Parse(string json, int maxDepth = 1024)
    {
        if (json is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(json));
        return new LuminJsonDocument(Index(json.AsSpan(), maxDepth, true, out _), default, json, Storage.RentedIndex);
    }

    /// <summary>Copies a character window into an immutable string and parses it.</summary>
    /// <param name="json">One complete UTF-16 JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A document independent of the input.</returns>
    public static LuminJsonDocument Parse(ReadOnlySpan<char> json, int maxDepth = 1024) =>
        Parse(new string(json), maxDepth);

    /// <summary>Copies UTF-8 bytes into private pooled storage and parses them.</summary>
    /// <param name="utf8Json">One complete UTF-8 JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A document independent of the input.</returns>
    public static LuminJsonDocument Parse(ReadOnlySpan<byte> utf8Json, int maxDepth = 1024)
    {
        byte[] bytes = ArrayPool<byte>.Shared.Rent(utf8Json.Length);
        utf8Json.CopyTo(bytes);
        return ParseRental(bytes, utf8Json.Length, maxDepth);
    }

    /// <summary>Copies a possibly segmented UTF-8 input into one private window.</summary>
    /// <param name="utf8Json">One complete UTF-8 JSON document.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A document independent of the segments.</returns>
    public static LuminJsonDocument Parse(in ReadOnlySequence<byte> utf8Json, int maxDepth = 1024)
    {
        if (utf8Json.IsSingleSegment)
            return Parse(utf8Json.First.Span, maxDepth);
        int length = checked((int)utf8Json.Length);
        byte[] bytes = ArrayPool<byte>.Shared.Rent(length);
        bool copied = false;
        try
        {
            utf8Json.CopyTo(bytes.AsSpan(0, length));
            copied = true;
        }
        finally
        {
            if (!copied)
                ReturnBytes(bytes, length);
        }
        return ParseRental(bytes, length, maxDepth);
    }

    /// <summary>Indexes a caller-owned UTF-8 window without copying it.</summary>
    /// <param name="utf8Json">Keep this memory alive and unchanged until disposal.</param>
    /// <param name="maxDepth">Maximum nested containers, or a nonpositive value for no limit.</param>
    /// <returns>A document owning only its index.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static LuminJsonDocument ParseBorrowed(ReadOnlyMemory<byte> utf8Json, int maxDepth = 1024) =>
        new(Index(utf8Json.Span, maxDepth, true, out var decoded), utf8Json, null, Storage.RentedIndex, decoded);

    /// <summary>Transfers an initialized byte rental to a document only after successful validation.</summary>
    /// <param name="bytes">The private lease.</param>
    /// <param name="length">The initialized byte count.</param>
    /// <param name="maxDepth">The document depth limit.</param>
    /// <returns>The owner of both rentals.</returns>
    private static LuminJsonDocument ParseRental(byte[] bytes, int length, int maxDepth)
    {
        LuminJsonDocument? result = null;
        try
        {
            var memory = new ReadOnlyMemory<byte>(bytes, 0, length);
            result = new LuminJsonDocument(Index(memory.Span, maxDepth, true, out var decoded),
                memory, null, Storage.RentedInputAndIndex, decoded);
            return result;
        }
        finally
        {
            if (result is null)
                ReturnBytes(bytes, length);
        }
    }

    /// <summary>Builds an independently retained element from immutable text.</summary>
    /// <param name="json">A complete JSON value.</param>
    /// <param name="maxDepth">The document depth limit.</param>
    /// <returns>The root of a managed, non-pooled document.</returns>
    internal static LuminJsonElement Own(string json, int maxDepth)
    {
        if (json is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(json));
        return new LuminJsonDocument(Index(json.AsSpan(), maxDepth, false, out _), default, json, Storage.Detached).RootElement;
    }

    /// <summary>Builds an independently retained element from private UTF-8 bytes.</summary>
    /// <param name="json">An exclusively owned array containing a complete JSON value.</param>
    /// <param name="maxDepth">The document depth limit.</param>
    /// <returns>The root of a managed, non-pooled document.</returns>
    internal static LuminJsonElement Own(byte[] json, int maxDepth) =>
        new LuminJsonDocument(Index<byte>(json, maxDepth, false, out var decoded),
            json, null, Storage.Detached, decoded).RootElement;

    /// <summary>Copies exactly one subtree and rebases its existing index without parsing again.</summary>
    /// <param name="index">The selected token row.</param>
    /// <returns>A detached element independent of the source document.</returns>
    internal LuminJsonElement Clone(int index)
    {
        var rows = Rows;
        if (_storage == Storage.Detached && index == 0)
            return RootElement;
        Row root = At(index);
        int count = Next(rows, index) - index;
        ref Row original = ref MemoryMarshal.GetReference(rows.AsSpan(index, count));
        var copy = new Row[count];
        ref Row destination = ref LuminPackMarshal.GetNotNullArrayReference(copy);
        int start = root.Start;
        int decodedLength = 0;
        for (int i = 0; i < copy.Length; i++)
        {
            Row row = Unsafe.Add(ref original, i);
            if (row.IsEscapedString && Utf8)
                decodedLength += row.DecodedLength;
            Unsafe.Add(ref destination, i) = new Row(row.Offset - start, row.Meta, row.Number);
        }
        // Repeated records may share immutable decoded text. The clone takes
        // only the strings it needs, independent of their original order.
        DecodedBuffer decoded = decodedLength == 0 ? default :
            new DecodedBuffer { Buffer = DecodedBytes }.CopyRows(copy, decodedLength);
        return Utf8
            ? new LuminJsonDocument(copy, _utf8.Slice(start, root.Length).ToArray(), null, Storage.Detached, decoded).RootElement
            : new LuminJsonDocument(copy, default, ((string)_textStorage!).Substring(start, root.Length), Storage.Detached).RootElement;
    }

    internal Row[] Rows
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            Row[]? rows = _rows;
            if (rows is null)
                LuminPackExceptionHelper.ThrowJsonDocumentDisposed();
            return rows;
        }
    }

    /// <summary>Resolves a token row only within the live metadata allocation.</summary>
    /// <param name="index">A row obtained from the document or a validated iterator.</param>
    /// <returns>The selected token.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref readonly Row At(int index)
    {
        var rows = Rows;
        if ((uint)index >= (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index);
        return ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(rows), index);
    }

    internal bool Utf8 => !_utf8.IsEmpty;
    internal ReadOnlySpan<byte> Bytes => _utf8.Span;
    internal ReadOnlySpan<char> Text => (_textStorage as string).AsSpan();

    /// <summary>Reuses the immutable source string when a token covers it completely.</summary>
    /// <param name="row">A token row from the live document.</param>
    /// <returns>The original spelling of the token.</returns>
    internal string RawText(Row row) => Utf8
        ? Core.LuminPackJsonReader.CreateUtf8String(Bytes.Slice(row.Start, row.Length))
        : ((string)_textStorage!).Substring(row.Start, row.Length);

    /// <summary>Finds the next sibling in constant time, including across a nested subtree.</summary>
    /// <param name="rows">The live index.</param>
    /// <param name="index">The current value row.</param>
    /// <returns>The first row after this value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Next(Row[] rows, int index)
    {
        if ((uint)index >= (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index);
        ref Row row = ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(rows), index);
        return index + row.Step;
    }

    /// <summary>Releases private storage. All readers must be finished before disposal.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        Row[]? rows = Interlocked.Exchange(ref _rows, null);
        if (rows is null)
            return;
        if (Pooled)
            ArrayPool<Row>.Shared.Return(rows);
        if (_storage == Storage.RentedInputAndIndex)
            ReturnInput();
        if (_firstTable is not null)
            ReleaseTables();
        if (_textStorage is not null)
        {
            if (Utf8 && Pooled)
                ReturnBytes(DecodedBytes!, _decodedLength);
            _textStorage = null;
        }
        _utf8 = default;
    }

    /// <summary>Returns an owned UTF-8 lease outside the borrowed document disposal path.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReturnInput()
    {
        if (MemoryMarshal.TryGetArray(_utf8, out var segment))
            ReturnBytes(segment.Array!, _utf8.Length);
    }

    /// <summary>Clears the initialized payload before returning its lease.</summary>
    /// <param name="bytes">The private byte array.</param>
    /// <param name="length">The portion holding caller data.</param>
    private static void ReturnBytes(byte[] bytes, int length)
    {
        bytes.AsSpan(0, length).Clear();
        ArrayPool<byte>.Shared.Return(bytes);
    }
}
