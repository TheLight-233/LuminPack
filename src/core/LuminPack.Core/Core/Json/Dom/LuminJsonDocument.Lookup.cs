using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    // Small objects stay linear. Repeated random accesses can justify an index
    // for a wide container. Sequential enumeration never builds one.
    private const int IndexThreshold = 32;
    private int _recent;
    private int[]? _firstTable;
    private ConcurrentDictionary<int, int[]>? _otherTables;

    /// <summary>Classifies a token from its first unit. Only validated token rows are addressable.</summary>
    /// <param name="index">A value or property row.</param>
    /// <returns>The JSON kind.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LuminJsonValueKind Kind(int index)
    {
        Row token = At(index);
        if (token.Container)
            return token.IsObject ? LuminJsonValueKind.Object : LuminJsonValueKind.Array;
        RowKind kind = token.Kind;
        if (kind is RowKind.IntegerPositive or RowKind.IntegerNegative or RowKind.Floating)
            return LuminJsonValueKind.Number;
        if (kind is RowKind.PlainString or RowKind.EscapedString)
            return LuminJsonValueKind.String;
        int head = Utf8 ? MemoryMarshal.GetReference(Bytes.Slice(token.Offset, 1)) :
            MemoryMarshal.GetReference(Text.Slice(token.Offset, 1));
        return head switch
        {
            't' => LuminJsonValueKind.True,
            'f' => LuminJsonValueKind.False,
            'n' => LuminJsonValueKind.Null,
            _ => LuminJsonValueKind.Number
        };
    }

    /// <summary>Validates a container operation and reads its continuation row.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="expected">The required kind.</param>
    /// <returns>The exclusive subtree end and child count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Row Container(int index, LuminJsonValueKind expected)
    {
        var rows = Rows;
        if ((uint)index >= (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index);
        ref Row token = ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(rows), index);
        if (!token.Container || token.IsObject != (expected == LuminJsonValueKind.Object))
            LuminPackExceptionHelper.ThrowInvalidOperationException(expected == LuminJsonValueKind.Array
                ? "Expected a JSON array." : "Expected a JSON object.");
        if (index >= rows.Length - 1)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index + 1);
        return Unsafe.Add(ref token, 1);
    }

    /// <summary>Indexes a flat array by arithmetic and skips nested subtrees for mixed arrays.</summary>
    /// <param name="parent">The array row.</param>
    /// <param name="index">The zero-based item index.</param>
    /// <returns>The selected item.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LuminJsonElement ArrayItem(int parent, int index)
    {
        Row link = Container(parent, LuminJsonValueKind.Array);
        int count = link.ChildCount;
        if ((uint)index >= (uint)count)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        int first = parent + 2;
        if (link.Offset - first == count || index == 0)
            return new LuminJsonElement(this, first + index);
        return ArrayItemSlow(parent, first, count, index);
    }

    /// <summary>Indexes mixed arrays through a lookup table or skipped subtrees.</summary>
    /// <param name="parent">The array row.</param>
    /// <param name="first">The first item row.</param>
    /// <param name="count">Immediate item count.</param>
    /// <param name="index">The zero-based item index.</param>
    /// <returns>The selected item.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuminJsonElement ArrayItemSlow(int parent, int first, int count, int index)
    {
        if (count >= IndexThreshold && Table(parent, count, false) is { } table)
            return new LuminJsonElement(this, Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(table), index + 1));
        Row[] rows = Rows;
        for (int i = 0; i < index; i++)
            first = Next(rows, first);
        return new LuminJsonElement(this, first);
    }

    /// <summary>Returns a view of the last matching property, if present.</summary>
    /// <typeparam name="T">The input code unit.</typeparam>
    /// <param name="index">The object row.</param>
    /// <param name="name">The decoded name.</param>
    /// <param name="value">The last matching value or an undefined element.</param>
    /// <returns>Whether the property exists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Find<T>(int index, ReadOnlySpan<T> name, out LuminJsonElement value) where T : unmanaged
    {
        int match = FindIndex(index, name);
        value = match < 0 ? default : new LuminJsonElement(this, match);
        return match >= 0;
    }

    /// <summary>Finds the last matching row, transcoding the query at most once.</summary>
    /// <typeparam name="T">The query code unit.</typeparam>
    /// <param name="index">The object row.</param>
    /// <param name="name">The decoded property name.</param>
    /// <returns>The last matching value row, or minus one.</returns>
    // Keep the search loop out of callers that walk many properties. Only the
    // row index crosses this boundary, leaving the element in caller registers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal int FindIndex<T>(int index, ReadOnlySpan<T> name) where T : unmanaged
    {
        Row link = Container(index, LuminJsonValueKind.Object);
        return Utf8 == (typeof(T) == typeof(byte))
            ? Search(index, link, MemoryMarshal.AsBytes(name), typeof(T) == typeof(byte) ? 0 : 1)
            : typeof(T) == typeof(char) && name.Length <= 32
                ? FindShortName(index, link, MemoryMarshal.Cast<T, char>(name))
                : TranscodeQuery(index, link, name);
    }

    /// <summary>Compares unquoted string content without constructing a managed string.</summary>
    /// <typeparam name="T">The input code unit.</typeparam>
    /// <param name="index">The string row.</param>
    /// <param name="text">The decoded query text.</param>
    /// <returns>Whether the decoded string matches.</returns>
    internal bool StringEquals<T>(int index, ReadOnlySpan<T> text) where T : unmanaged
    {
        ref readonly Row token = ref At(index);
        if (token.Kind is not (RowKind.PlainString or RowKind.EscapedString))
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON string.");
        if (Utf8 != (typeof(T) == typeof(byte)))
            return TranscodeQuery(index, default, text) >= 0;
        return Matches(token, typeof(T) == typeof(byte) ? Bytes : MemoryMarshal.AsBytes(Text),
            MemoryMarshal.AsBytes(text), text.Length, typeof(T) == typeof(byte) ? 0 : 1);
    }

    /// <summary>Packs a short ASCII query once for direct comparison with UTF-8 names.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="link">The object bounds.</param>
    /// <param name="name">At most 32 characters.</param>
    /// <returns>The matching value row, or minus one.</returns>
    private int FindShortName(int index, Row link, ReadOnlySpan<char> name)
    {
        Span<byte> local = stackalloc byte[32];
#if NET8_0_OR_GREATER
        if (ShortAsciiTranscoder.IsSupported && name.Length >= 4)
        {
            if (!ShortAsciiTranscoder.TryEncode(name, local, false))
                return TranscodeQuery(index, link, name);
        }
        else
#endif
        {
            ref char source = ref MemoryMarshal.GetReference(name);
            ref byte bytes = ref MemoryMarshal.GetReference(local);
            for (int i = 0; i < name.Length; i++)
            {
                char c = Unsafe.Add(ref source, i);
                if (c > 127)
                    return TranscodeQuery(index, link, name);
                Unsafe.Add(ref bytes, i) = (byte)c;
            }
        }
        return Search(index, link, local.Slice(0, name.Length), 0);
    }

    /// <summary>Converts a cross-encoding query into the native encoding of the document.</summary>
    /// <typeparam name="T">The query code unit.</typeparam>
    /// <param name="index">The object or string row.</param>
    /// <param name="link">The object link, or a default row for string comparison.</param>
    /// <param name="query">The decoded query.</param>
    /// <returns>The matching index or minus one.</returns>
    private int TranscodeQuery<T>(int index, Row link, ReadOnlySpan<T> query) where T : unmanaged
    {
        byte[]? rental = null;
        int length = 0;
        try
        {
            int capacity = query.Length <= 128 ? 384 : QuerySize(query);
            Span<byte> buffer = capacity <= 384 ? stackalloc byte[384] :
                (rental = ArrayPool<byte>.Shared.Rent(capacity));
            if (typeof(T) == typeof(char))
            {
                var chars = MemoryMarshal.Cast<T, char>(query);
                LuminPackJsonReader.ValidateDocumentText(chars);
                length = Encoding.UTF8.GetBytes(chars, buffer);
            }
            else
            {
                var bytes = MemoryMarshal.AsBytes(query);
                LuminPackJsonPolicy.ValidateUtf8(bytes);
                length = Encoding.UTF8.GetChars(bytes, MemoryMarshal.Cast<byte, char>(buffer)) * 2;
            }
            var encoded = buffer.Slice(0, length);
            if (link.Offset == 0)
                return Matches(At(index), encoded) ? index : -1;
            return Search(index, link, encoded, typeof(T) == typeof(char) ? 0 : 1);
        }
        finally
        {
            if (rental is not null)
                ReturnBytes(rental, length);
        }
    }

    /// <summary>Sizes a query exceeding the bounded stack window.</summary>
    /// <typeparam name="T">The query code unit.</typeparam>
    /// <param name="query">The complete query.</param>
    /// <returns>The encoded byte count.</returns>
    private static int QuerySize<T>(ReadOnlySpan<T> query) where T : unmanaged =>
        typeof(T) == typeof(char)
            ? Encoding.UTF8.GetByteCount(MemoryMarshal.Cast<T, char>(query))
            : checked(Encoding.UTF8.GetCharCount(MemoryMarshal.AsBytes(query)) * 2);

    /// <summary>Searches the object's property rows in document encoding, skipping complete child values.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="link">The exclusive end and property count.</param>
    /// <param name="name">Decoded query in the document's encoding.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Search(int index, Row link, ReadOnlySpan<byte> name, int shift)
    {
        Row[] rows = Rows;
        int count = link.ChildCount;
        if (count >= IndexThreshold && Table(index, count, true) is { } table)
            return Lookup(table, count, name);

        var source = shift == 0 ? Bytes : MemoryMarshal.AsBytes(Text);
        int units = name.Length >> shift;
        int result = -1;
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        int end = link.Offset;
        if ((uint)end > (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(end);
        // A flat object uses exactly two rows per property. Scan it backward
        // so a hit already selects the last occurrence of a repeated name.
        if (end - index - 2 == 2 * count)
        {
            for (int i = end - 2; i > index; i -= 2)
                if (Matches(Unsafe.Add(ref first, i), source, name, units, shift))
                    return i + 1;
            return -1;
        }
        for (int i = index + 2; (uint)i < (uint)(end - 1);)
        {
            // The checked extent contains a name and at least one value row.
            if (Matches(Unsafe.Add(ref first, i), source, name, units, shift))
                result = i + 1;
            if (Unsafe.Add(ref first, i + 1).Container)
            {
                if (i > end - 3)
                    LuminPackExceptionHelper.ThrowSpanOutOfRange(i + 2);
                i = Unsafe.Add(ref first, i + 2).Offset;
            }
            else
                i += 2;
        }
        return result;
    }

    /// <summary>Compares a name against one checked source window shared by the entire search.</summary>
    /// <param name="row">The validated name token.</param>
    /// <param name="source">The original document as bytes.</param>
    /// <param name="name">The query in document encoding.</param>
    /// <param name="units">The number of query code units.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <returns>Whether the complete ordinal name matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Matches(in Row row, ReadOnlySpan<byte> source, ReadOnlySpan<byte> name, int units, int shift)
    {
        // Plain strings have no kind bits set. Every escape contracts in its
        // original encoding, including surrogate pairs.
        if (row.Meta != (uint)units + 2 || units > Row.MaxLength - 2)
            return row.IsEscapedString && units != 0 && row.Length - 2 > units &&
                MatchesEscaped(row, source, name, shift);
        var body = source.Slice((row.Offset + 1) << shift, name.Length);
        if ((uint)(name.Length - 4) <= 4)
        {
            // Two bounded words cover the entire name, overlapping for shorter lengths.
            ref byte a = ref MemoryMarshal.GetReference(body);
            ref byte b = ref MemoryMarshal.GetReference(name);
            int last = name.Length - 4;
            return (Unsafe.ReadUnaligned<uint>(ref a) == Unsafe.ReadUnaligned<uint>(ref b)) &
                (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref a, last)) == Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref b, last)));
        }
        if (name.Length == 2)
            return Unsafe.ReadUnaligned<ushort>(ref MemoryMarshal.GetReference(body)) ==
                Unsafe.ReadUnaligned<ushort>(ref MemoryMarshal.GetReference(name));
        return body.SequenceEqual(name);
    }

    /// <summary>Probes an immutable bucket chain, verifying every name before returning its value.</summary>
    /// <param name="table">The table built for this object.</param>
    /// <param name="count">The object's validated property count.</param>
    /// <param name="name">The query in document encoding.</param>
    /// <returns>The last matching value, or minus one.</returns>
    private int Lookup(int[] table, int count, ReadOnlySpan<byte> name)
    {
        int bucket = Bucket(name, count);
        ref int slots = ref LuminPackMarshal.GetNotNullArrayReference(table);
        // Each bucket links to a pair in the initialized suffix or the zero sentinel.
        int entry = Unsafe.Add(ref slots, bucket);
        while (entry != 0)
        {
            if ((uint)entry >= (uint)(table.Length - 1))
                LuminPackExceptionHelper.ThrowSpanOutOfRange(entry);
            int key = Unsafe.Add(ref slots, entry);
            if (Matches(At(key), name))
                return key + 1;
            entry = Unsafe.Add(ref slots, entry + 1);
        }
        return -1;
    }

    /// <summary>Compares complete decoded content, including after a hash hit.</summary>
    /// <param name="row">The quoted token.</param>
    /// <param name="name">The decoded comparison bytes.</param>
    /// <returns>Whether both sequences are equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Matches(in Row row, ReadOnlySpan<byte> name)
    {
        int shift = Utf8 ? 0 : 1;
        return Matches(row, Utf8 ? Bytes : MemoryMarshal.AsBytes(Text), name, name.Length >> shift, shift);
    }

    /// <summary>Compares an escaped token against a nonempty query in the same encoding.</summary>
    /// <param name="row">The validated token.</param>
    /// <param name="source">The complete source in bytes.</param>
    /// <param name="name">The decoded query.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <returns>Whether both sequences are equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchesEscaped(in Row row, ReadOnlySpan<byte> source, ReadOnlySpan<byte> name, int shift)
    {
        var body = source.Slice((row.Offset + 1) << shift, (row.Length - 2) << shift);
        if (shift != 0)
            return LuminPackJsonReader.DocumentTextEquals(MemoryMarshal.Cast<byte, char>(body), MemoryMarshal.Cast<byte, char>(name));
        byte initial = MemoryMarshal.GetReference(body);
        return (initial == '\\' || initial == MemoryMarshal.GetReference(name)) &&
            LuminPackJsonReader.DocumentTextEquals(body, name);
    }

    /// <summary>Decodes one string or property name on demand.</summary>
    /// <param name="index">The string row.</param>
    /// <returns>The unquoted text.</returns>
    internal string Decode(int index)
    {
        using var decoded = new DecodedText(this, At(index));
        return Utf8 ? LuminPackJsonReader.CreateUtf8String(decoded.Bytes) :
            new string(MemoryMarshal.Cast<byte, char>(decoded.Bytes));
    }

    /// <summary>Copies the decoded string into a caller-provided span with at most one transcoding operation.</summary>
    /// <typeparam name="T">The destination code unit.</typeparam>
    /// <param name="index">The selected string row.</param>
    /// <param name="destination">Space for all decoded code units.</param>
    /// <returns>The number of initialized destination units.</returns>
    internal int CopyString<T>(int index, Span<T> destination) where T : unmanaged
    {
        if (Kind(index) != LuminJsonValueKind.String)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON string.");
        using var decoded = new DecodedText(this, At(index));
        if (Utf8 == (typeof(T) == typeof(byte)))
        {
            var text = MemoryMarshal.Cast<byte, T>(decoded.Bytes);
            text.CopyTo(destination);
            return text.Length;
        }
        if (Utf8)
            return Encoding.UTF8.GetChars(decoded.Bytes, MemoryMarshal.Cast<T, char>(destination));
        return Encoding.UTF8.GetBytes(MemoryMarshal.Cast<byte, char>(decoded.Bytes), MemoryMarshal.AsBytes(destination));
    }

    /// <summary>Borrows plain text and owns scratch only when a token contains an escape.</summary>
    private readonly ref struct DecodedText
    {
        private readonly byte[]? _bytes;
        private readonly char[]? _chars;
        internal readonly ReadOnlySpan<byte> Bytes;

        /// <summary>Acquires decoded text in the document's encoding.</summary>
        /// <param name="document">The document owner.</param>
        /// <param name="row">The complete quoted token.</param>
        internal DecodedText(LuminJsonDocument document, Row row)
        {
            int length = row.Length - 2;
            int start = row.Offset + 1;
            if (document.Utf8)
            {
                var source = document.Bytes.Slice(start, length);
                if (!row.IsEscapedString)
                    Bytes = source;
                else
                {
                    byte[] bytes = ArrayPool<byte>.Shared.Rent(length);
                    try
                    {
                        Bytes = bytes.AsSpan(0, LuminPackJsonReader.DecodeDocumentText(source, bytes));
                        _bytes = bytes;
                    }
                    finally
                    {
                        if (_bytes is null)
                            ReturnBytes(bytes, length);
                    }
                }
            }
            else
            {
                var source = document.Text.Slice(start, length);
                if (!row.IsEscapedString)
                    Bytes = MemoryMarshal.AsBytes(source);
                else
                {
                    char[] chars = ArrayPool<char>.Shared.Rent(length);
                    try
                    {
                        Bytes = MemoryMarshal.AsBytes(chars.AsSpan(0, LuminPackJsonReader.DecodeDocumentText(source, chars)));
                        _chars = chars;
                    }
                    finally
                    {
                        if (_chars is null)
                        {
                            chars.AsSpan(0, length).Clear();
                            ArrayPool<char>.Shared.Return(chars);
                        }
                    }
                }
            }
        }

        /// <summary>Returns any unescape lease after the final comparison or copy.</summary>
        public void Dispose()
        {
            if (_bytes is not null)
                ReturnBytes(_bytes, Bytes.Length);
            if (_chars is not null)
            {
                _chars.AsSpan(0, Bytes.Length / 2).Clear();
                ArrayPool<char>.Shared.Return(_chars);
            }
        }
    }

    /// <summary>Retrieves an immutable lookup table for repeated random access to a wide container.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="count">The number of children.</param>
    /// <param name="isObject">Whether to build name buckets or array offsets.</param>
    /// <returns>The published table, or null while linear probes are cheaper.</returns>
    private int[]? Table(int index, int count, bool isObject)
    {
        var first = Volatile.Read(ref _firstTable);
        if (first is not null && LuminPackMarshal.GetNotNullArrayReference(first) == index)
            return first;
        var others = Volatile.Read(ref _otherTables);
        if (others is not null && others.TryGetValue(index, out var existing))
            return existing;

        // Two recent fingerprints let a repeated array/object path qualify both
        // levels. A collision can only build a table early. Published tables
        // always use the complete row index and compare the complete name.
        // Store a small probe count in each fingerprint. Name hashing and
        // decoding cost more to build than the ordinal offsets of an array.
        const int probeMask = 7;
        const int tagMask = 0xffff & ~probeMask;
        int tag = (int)(unchecked((uint)index * 2654435769u) >> 16) & tagMask;
        int recent = Volatile.Read(ref _recent);
        int older = (int)((uint)recent >> 16);
        bool newest = (recent & tagMask) == tag;
        int hits = newest ? recent & probeMask : (older & tagMask) == tag ? older & probeMask : 0;
        if (hits < (isObject ? 4 : 1))
        {
            int previous = newest ? recent & ~0xffff : recent << 16;
            Volatile.Write(ref _recent, previous | tag | (hits + 1));
            return null;
        }

        return PublishTable(index, count, isObject);
    }

    /// <summary>Returns private storage on a failed build or a lost race with another reader.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="count">The exact validated child count.</param>
    /// <param name="isObject">Whether to index property names.</param>
    /// <returns>The winning table for this container.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int[] PublishTable(int index, int count, bool isObject)
    {
        int length = checked(1 + count * (isObject ? 3 : 1));
        int[] table = Pooled ? ArrayPool<int>.Shared.Rent(length) : new int[length];
        bool keep = false;
        try
        {
            BuildTable(index, count, isObject, table, length);
            int[]? first = Interlocked.CompareExchange(ref _firstTable, table, null);
            if (first is null)
            {
                keep = true;
                return table;
            }
            if (LuminPackMarshal.GetNotNullArrayReference(first) == index)
                return first;

            var others = Volatile.Read(ref _otherTables);
            if (others is null)
            {
                var created = new ConcurrentDictionary<int, int[]>(1, 4);
                others = Interlocked.CompareExchange(ref _otherTables, created, null) ?? created;
            }
            var published = others.GetOrAdd(index, table);
            keep = ReferenceEquals(published, table);
            return published;
        }
        finally
        {
            if (!keep && Pooled)
                ArrayPool<int>.Shared.Return(table);
        }
    }

    /// <summary>Builds a flat ordinal table or chained hash table, newest duplicate first.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="count">The exact validated count.</param>
    /// <param name="isObject">Whether to index property names.</param>
    /// <param name="table">Storage sized for the header and all entries.</param>
    /// <param name="length">The initialized prefix including the owner row.</param>
    private void BuildTable(int index, int count, bool isObject, int[] table, int length)
    {
        Row[] rows = Rows;
        ref int first = ref LuminPackMarshal.GetNotNullArrayReference(table);
        first = index;
        int row = index + 2;
        if (!isObject)
        {
            for (int i = 1; i <= count; i++)
            {
                Unsafe.Add(ref first, i) = row;
                row = Next(rows, row);
            }
            return;
        }
        table.AsSpan(1, count).Clear();
        int shift = Utf8 ? 0 : 1;
        var source = Utf8 ? Bytes : MemoryMarshal.AsBytes(Text);
        for (int entry = count + 1; entry < length; entry += 2)
        {
            ref readonly Row token = ref At(row);
            int bucket = token.IsEscapedString ? EscapedBucket(token, count) :
                Bucket(source.Slice((token.Offset + 1) << shift, (token.Length - 2) << shift), count);
            ref int head = ref Unsafe.Add(ref first, bucket);
            Unsafe.Add(ref first, entry) = row;
            Unsafe.Add(ref first, entry + 1) = head;
            head = entry;
            row = Next(rows, row + 1);
        }
    }

    /// <summary>Acquires decoding scratch only for escaped names during table construction.</summary>
    /// <param name="row">The escaped name token.</param>
    /// <param name="count">Number of hash buckets.</param>
    /// <returns>The bucket for the decoded name.</returns>
    private int EscapedBucket(Row row, int count)
    {
        using var decoded = new DecodedText(this, row);
        return Bucket(decoded.Bytes, count);
    }

    /// <summary>Maps native name bytes to one of the occupied hash table buckets.</summary>
    /// <param name="bytes">The decoded name in its document encoding.</param>
    /// <param name="count">The bucket count.</param>
    /// <returns>A one-based bucket number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Bucket(ReadOnlySpan<byte> bytes, int count) =>
        1 + (int)(((ulong)(uint)XxHash3.Hash64Utf8(bytes) * (uint)count) >> 32);

    /// <summary>Releases lookup leases when all readers are finished.</summary>
    private void ReleaseTables()
    {
        if (Pooled && _firstTable is { } first)
        {
            if (LuminPackMarshal.GetNotNullArrayReference(first) < 0)
                first.AsSpan().Clear();
            ArrayPool<int>.Shared.Return(first);
            if (_otherTables is not null)
                foreach (var pair in _otherTables)
                    ArrayPool<int>.Shared.Return(pair.Value);
        }
        _firstTable = null;
        _otherTables = null;
    }
}
