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
    private const uint ProbeCostMask = 31u;
    private const uint ProbeTagMask = 0xFFE0u;
    private const int ProbeCostMax = (int)ProbeCostMask;
    private const int ProbeThreshold = 24;
    private int _recent;
    private int[]? _firstTable;
    private ConcurrentDictionary<int, int[]>? _otherTables;

    // Adapt yyjson_obj_iter_getn's cursor reuse to immutable, last-wins lookup
    // (yyjson 0.13.0, docs/yyjson-LICENSE.txt). The three byte-sized hints fit
    // alongside Storage. Only a full search publishes a row, and every hit
    // checks the entire plain key again. A racing reader can only lose a hit.
    private byte _rootKey0;
    private byte _rootKey1;
    private byte _rootKey2;

    /// <summary>Selects a last-match hint for a short UTF-8 name in the root object.</summary>
    /// <param name="length">The query length in bytes.</param>
    /// <returns>The property row slot. Zero means no saved position.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref byte RootCursor(int length)
    {
        int slot = length % 3;
        if (slot == 0)
            return ref _rootKey0;
        return ref slot == 1 ? ref _rootKey1 : ref _rootKey2;
    }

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
        return ArrayItemSlow(parent, first, count, index, link.Offset);
    }

    /// <summary>Indexes mixed arrays through a lookup table or skipped subtrees.</summary>
    /// <param name="parent">The array row.</param>
    /// <param name="first">The first item row.</param>
    /// <param name="count">Immediate item count.</param>
    /// <param name="index">The zero-based item index.</param>
    /// <param name="end">The exclusive subtree end.</param>
    /// <returns>The selected item.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuminJsonElement ArrayItemSlow(int parent, int first, int count, int index, int end)
    {
        if (count >= IndexThreshold && Table(parent, count, false) is { } table)
            return new LuminJsonElement(this, Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(table), index + 1));
        Row[] rows = Rows;
        if ((uint)end > (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(end);
        ref Row rowRef = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        int current = first;
        for (int i = 0; i < index; i++)
        {
            // The returned link bounds every item in this validated array.
            if ((uint)current >= (uint)end)
                LuminPackExceptionHelper.ThrowSpanOutOfRange(current);
            ref Row row = ref Unsafe.Add(ref rowRef, current);
            if (!row.Container)
                current++;
            else
            {
                if ((uint)(current + 1) >= (uint)end)
                    LuminPackExceptionHelper.ThrowSpanOutOfRange(current + 2);
                current = Unsafe.Add(ref row, 1).Offset;
            }
        }
        if ((uint)current >= (uint)end)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(current);
        return new LuminJsonElement(this, current);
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int FindIndex<T>(int index, ReadOnlySpan<T> name) where T : unmanaged
    {
        Row[] rows = Rows;
        if ((uint)index >= (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index);
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        ref Row token = ref Unsafe.Add(ref first, index);
        if (!token.Container || !token.IsObject)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON object.");
        if (index >= rows.Length - 1)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(index + 1);
        Row link = Unsafe.Add(ref token, 1);
        if (Utf8 == (typeof(T) == typeof(byte)))
        {
            var bytes = MemoryMarshal.AsBytes(name);
            if (typeof(T) == typeof(byte) && bytes.Length <= 16)
            {
                int count = link.ChildCount;
                if (count == 0)
                    return -1;
                if (count < IndexThreshold)
                {
                    if (index == 0)
                    {
                        int last = Volatile.Read(ref RootCursor(bytes.Length));
                        if (last != 0)
                        {
                            ref readonly Row key = ref rows[last];
                            if (key.Meta == (uint)bytes.Length + 2 && PlainTextEquals(in key, bytes))
                                return last + 1;
                        }
                    }
                    ref byte src = ref MemoryMarshal.GetReference(Bytes);
                    int match = SearchUtf8(index, link, ref first, rows, ref src, bytes);
                    if (index == 0 && (uint)(match - 1) <= byte.MaxValue)
                        Volatile.Write(ref RootCursor(bytes.Length), (byte)(match - 1));
                    return match;
                }
            }
            return SearchRow(index, link, ref first, rows, bytes, typeof(T) == typeof(byte) ? 0 : 1);
        }
        return typeof(T) == typeof(char) && name.Length <= 32
            ? FindShortName(index, link, MemoryMarshal.Cast<T, char>(name))
            : TranscodeQuery(index, link, name);
    }

    /// <summary>Checks a plain UTF-8 string after an exact header and byte length match.</summary>
    /// <param name="row">The validated token.</param>
    /// <param name="query">The decoded query of the same length.</param>
    /// <returns>Whether every byte of the query matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool PlainTextEquals(in Row row, ReadOnlySpan<byte> query)
    {
        if (row.Number != 0 && (uint)(query.Length - 4) <= 4)
            return row.Number == ShortTextWords(ref MemoryMarshal.GetReference(query), query.Length);
        return Bytes.Slice(row.Offset + 1, query.Length).SequenceEqual(query);
    }

    /// <summary>Combines the first and last four bytes, covering the entire short UTF-8 body.</summary>
    /// <param name="first">The first byte of the bounded body.</param>
    /// <param name="length">The validated length of four to eight bytes.</param>
    /// <returns>All bytes in the body. A plain JSON string cannot contain a zero byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ShortTextWords(ref byte first, int length) =>
        ((ulong)Unsafe.ReadUnaligned<uint>(ref first) << 32) |
        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref first, length - 4));

    /// <summary>Compares unquoted string content without constructing a managed string.</summary>
    /// <typeparam name="T">The input code unit.</typeparam>
    /// <param name="index">The string row.</param>
    /// <param name="text">The decoded query text.</param>
    /// <returns>Whether the decoded string matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool StringEquals<T>(int index, ReadOnlySpan<T> text) where T : unmanaged
    {
        ref readonly Row token = ref At(index);
        if (token.Kind is not (RowKind.PlainString or RowKind.EscapedString))
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON string.");
        if (Utf8 != (typeof(T) == typeof(byte)))
            return TranscodeQuery(index, default, text) >= 0;
        if (text.Length > Row.MaxLength - 2)
            return false;
        // Like unsafe_yyjson_equals_strn, compare the length before the bytes.
        // The raw length is exact only when no escape has to be decoded.
        if (token.Kind == RowKind.PlainString)
        {
            if (token.Meta != (uint)text.Length + 2)
                return false;
            return typeof(T) == typeof(byte)
                ? PlainTextEquals(in token, MemoryMarshal.AsBytes(text))
                : Text.Slice(token.Offset + 1, text.Length).SequenceEqual(MemoryMarshal.Cast<T, char>(text));
        }
        if (text.Length == 0 || token.Length - 2 <= text.Length)
            return false;
        return typeof(T) == typeof(byte)
            ? MatchesEscapedUtf8(in token, ref MemoryMarshal.GetReference(Bytes), MemoryMarshal.AsBytes(text))
            : MatchesEscaped(in token, MemoryMarshal.AsBytes(Text), MemoryMarshal.AsBytes(text), 1);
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
            int shift = typeof(T) == typeof(char) ? 0 : 1;
            if (link.Offset == 0)
            {
                int units = encoded.Length >> shift;
                if (units > Row.MaxLength - 2)
                    return -1;
                return Matches(At(index), shift == 0 ? Bytes : MemoryMarshal.AsBytes(Text), encoded,
                    units, shift, (uint)units + 2) ? index : -1;
            }
            return Search(index, link, encoded, shift);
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
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        return SearchRow(index, link, ref first, rows, name, shift);
    }

    /// <summary>Searches a validated object whose row storage is already loaded by the caller.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="link">The exclusive end and property count.</param>
    /// <param name="first">The first row of the live index.</param>
    /// <param name="rows">The live index.</param>
    /// <param name="name">Decoded query in the document's encoding.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int SearchRow(int index, Row link, ref Row first, Row[] rows, ReadOnlySpan<byte> name, int shift)
    {
        int count = link.ChildCount;
        if (count == 0)
            return -1;
        var source = shift == 0 ? Bytes : MemoryMarshal.AsBytes(Text);
        int units = name.Length >> shift;
        // No validated token can decode to more units than the row length field holds.
        if (units > Row.MaxLength - 2)
            return -1;
        uint expected = (uint)units + 2;
        if (count >= IndexThreshold && Table(index, count, true) is { } table)
            return Lookup(table, count, name, source, units, shift, expected, ref first, rows.Length);
        int match = shift == 0
            ? SearchUtf8(index, link, ref first, rows, ref MemoryMarshal.GetReference(source), name)
            : SearchUtf16(index, link, ref first, rows, source, name, units, expected);
        if (count >= IndexThreshold)
            RecordProbe(index, link, count, match);
        return match;
    }

    /// <summary>Scans UTF-8 names in one pass, checking escapes only on possible matches.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="link">The exclusive end and property count.</param>
    /// <param name="first">The first row of the live index.</param>
    /// <param name="rows">The live index.</param>
    /// <param name="src">The first UTF-8 document byte.</param>
    /// <param name="name">Decoded UTF-8 query in document encoding.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SearchUtf8(int index, Row link, ref Row first, Row[] rows, ref byte src, ReadOnlySpan<byte> name)
    {
        int count = link.ChildCount;
        int end = link.Offset;
        if ((uint)end > (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(end);
        uint expected = (uint)name.Length + 2;
        // A flat object uses exactly two rows per property. Scan it backward
        // so a hit already selects the last occurrence of a repeated name.
        if (end - index - 2 == 2 * count)
        {
            if (count >= IndexThreshold && (uint)(name.Length - 4) <= 4)
                return SearchShortFlatUtf8(index, end, ref first, ref src, name);
            int i = end - 2;
            ref Row row = ref Unsafe.Add(ref first, i);
            while (i > index)
            {
                uint meta = row.Meta;
                if (meta == expected)
                {
                    if (PlainEquals(ref src, row.Offset + 1, name))
                        return i + 1;
                }
                else if ((meta & (1u << 29)) != 0 && name.Length != 0 && row.Length - 2 > name.Length &&
                    MatchesEscapedUtf8(in row, ref src, name))
                    return i + 1;
                i -= 2;
                row = ref Unsafe.Add(ref row, -2);
            }
            return -1;
        }
        return SearchMixedUtf8(index + 2, end, ref first, ref src, name);
    }

    /// <summary>Searches a wide flat object in pairs using two preloaded query words.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="end">The checked exclusive end of the object.</param>
    /// <param name="first">The first row of the document.</param>
    /// <param name="src">The first UTF-8 source byte.</param>
    /// <param name="name">A decoded name of four through eight bytes.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SearchShortFlatUtf8(int index, int end, ref Row first, ref byte src, ReadOnlySpan<byte> name)
    {
        uint expected = (uint)name.Length + 2;
        int last = name.Length - 4;
        ref byte query = ref MemoryMarshal.GetReference(name);
        // For four to eight bytes the first and last words cover the entire
        // name, with any overlap confined to the two validated bodies.
        uint a = Unsafe.ReadUnaligned<uint>(ref query);
        uint b = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref query, last));
        int i = end - 2;
        ref Row row = ref Unsafe.Add(ref first, i);
        while (i > index + 2)
        {
            if (MatchesShortKey(in row, ref src, name, expected, last, a, b))
                return i + 1;
            if (MatchesShortKey(in Unsafe.Add(ref row, -2), ref src, name, expected, last, a, b))
                return i - 1;
            i -= 4;
            row = ref Unsafe.Add(ref row, -4);
        }
        if (i > index && MatchesShortKey(in row, ref src, name, expected, last, a, b))
            return i + 1;
        return -1;
    }

    /// <summary>Checks a complete four- to eight-byte name or an escaped equivalent.</summary>
    /// <param name="row">The candidate property row.</param>
    /// <param name="src">The first UTF-8 source byte.</param>
    /// <param name="name">The decoded name.</param>
    /// <param name="expected">The exact header of a plain string of this length.</param>
    /// <param name="last">Offset of the final four-byte word.</param>
    /// <param name="a">The first query word.</param>
    /// <param name="b">The final query word.</param>
    /// <returns>Whether the complete name matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchesShortKey(in Row row, ref byte src, ReadOnlySpan<byte> name,
        uint expected, int last, uint a, uint b)
    {
        uint meta = row.Meta;
        if (meta == expected)
        {
            ref byte body = ref Unsafe.Add(ref src, row.Offset + 1);
            return Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref body, last)) == b &&
                Unsafe.ReadUnaligned<uint>(ref body) == a;
        }
        return (meta & (1u << 29)) != 0 && row.Length - 2 > name.Length && MatchesEscapedUtf8(in row, ref src, name);
    }

    /// <summary>Walks all direct properties, skipping each value subtree and retaining the last match.</summary>
    /// <param name="next">The first property name.</param>
    /// <param name="end">The checked exclusive end of the object.</param>
    /// <param name="first">The first row of the document.</param>
    /// <param name="src">The first UTF-8 source byte.</param>
    /// <param name="name">The decoded query bytes.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SearchMixedUtf8(int next, int end, ref Row first, ref byte src, ReadOnlySpan<byte> name)
    {
        uint expected = (uint)name.Length + 2;
        int result = -1;
        int limit = end - 1;
        ref Row current = ref Unsafe.Add(ref first, next);
        while ((uint)next < (uint)limit)
        {
            // The checked extent contains a name and at least one value row.
            uint meta = current.Meta;
            if (meta == expected)
            {
                if (PlainEquals(ref src, current.Offset + 1, name))
                    result = next + 1;
            }
            else if ((meta & (1u << 29)) != 0 && name.Length != 0 && current.Length - 2 > name.Length &&
                MatchesEscapedUtf8(in current, ref src, name))
                result = next + 1;
            ref Row value = ref Unsafe.Add(ref current, 1);
            if (value.Container)
            {
                if (next > end - 3)
                    LuminPackExceptionHelper.ThrowSpanOutOfRange(next + 2);
                next = Unsafe.Add(ref value, 1).Offset;
                current = ref Unsafe.Add(ref first, next);
            }
            else
            {
                next += 2;
                current = ref Unsafe.Add(ref current, 2);
            }
        }
        return result;
    }

    /// <summary>Checks an escaped UTF-8 token without restarting the property scan.</summary>
    /// <param name="row">The validated quoted token.</param>
    /// <param name="src">The first UTF-8 source byte.</param>
    /// <param name="name">A nonempty decoded query.</param>
    /// <returns>Whether every decoded byte matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchesEscapedUtf8(in Row row, ref byte src, ReadOnlySpan<byte> name)
    {
        ref byte body = ref Unsafe.Add(ref src, row.Offset + 1);
#if NET8_0_OR_GREATER
        if (row.Length == 4 && name.Length == 1)
            return LuminPackJsonReader.SingleDocumentByte(Unsafe.Add(ref body, 1)) == MemoryMarshal.GetReference(name);
#endif
        if (body != '\\' && body != MemoryMarshal.GetReference(name))
            return false;
        var raw = MemoryMarshal.CreateReadOnlySpan(ref body, row.Length - 2);
        return row.Number != 0
            ? LuminPackJsonReader.MatchCachedEscape(raw, name, row.Number)
            : LuminPackJsonReader.DocumentTextEquals(raw, name);
    }

    /// <summary>Scans UTF-16 property names including escaped text.</summary>
    /// <param name="index">The object row.</param>
    /// <param name="link">The exclusive end and property count.</param>
    /// <param name="first">The first row of the live index.</param>
    /// <param name="rows">The live index.</param>
    /// <param name="source">The document source as bytes.</param>
    /// <param name="name">Decoded query in the document's encoding.</param>
    /// <param name="units">The number of query code units.</param>
    /// <param name="expected">The plain-string row header for the query length.</param>
    /// <returns>The last matching value row or minus one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SearchUtf16(int index, Row link, ref Row first, Row[] rows, ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> name, int units, uint expected)
    {
        int count = link.ChildCount;
        int result = -1;
        int end = link.Offset;
        if ((uint)end > (uint)rows.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(end);
        if (end - index - 2 == 2 * count)
        {
            int i = end - 2;
            ref Row row = ref Unsafe.Add(ref first, i);
            while (i > index)
            {
                if (Matches(in row, source, name, units, 1, expected))
                    return i + 1;
                i -= 2;
                row = ref Unsafe.Add(ref row, -2);
            }
            return -1;
        }
        int next = index + 2;
        int limit = end - 1;
        ref Row current = ref Unsafe.Add(ref first, next);
        while ((uint)next < (uint)limit)
        {
            // The checked extent contains a name and at least one value row.
            if (Matches(in current, source, name, units, 1, expected))
                result = next + 1;
            ref Row value = ref Unsafe.Add(ref current, 1);
            if (value.Container)
            {
                if (next > end - 3)
                    LuminPackExceptionHelper.ThrowSpanOutOfRange(next + 2);
                next = Unsafe.Add(ref value, 1).Offset;
                current = ref Unsafe.Add(ref first, next);
            }
            else
            {
                next += 2;
                current = ref Unsafe.Add(ref current, 2);
            }
        }
        return result;
    }

    /// <summary>Compares a name against one shared source window with a prepared plain-name header.</summary>
    /// <param name="row">The validated name token.</param>
    /// <param name="source">The original document as bytes.</param>
    /// <param name="name">The query in document encoding.</param>
    /// <param name="units">The number of query code units.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <param name="expected">The plain-string row header for the query length.</param>
    /// <returns>Whether the complete ordinal name matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Matches(in Row row, ReadOnlySpan<byte> source, ReadOnlySpan<byte> name, int units, int shift, uint expected)
    {
        // Plain strings have no kind bits set. Every escape contracts in its
        // original encoding, including surrogate pairs. Property name rows are
        // always plain or escaped strings, so bit 29 alone identifies escapes.
        if (row.Meta == expected)
            return PlainEquals(ref MemoryMarshal.GetReference(source), (row.Offset + 1) << shift, name);
        return (row.Meta & (1u << 29)) != 0 && units != 0 && row.Length - 2 > units &&
            MatchesEscaped(row, source, name, shift);
    }

    /// <summary>Compares unescaped body bytes, using bounded overlapping word loads for short queries.</summary>
    /// <param name="source">The original document as bytes.</param>
    /// <param name="offset">The first body byte in the source.</param>
    /// <param name="name">The query bytes in document encoding.</param>
    /// <returns>Whether every query byte equals the body.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PlainEquals(ref byte source, int offset, ReadOnlySpan<byte> name)
    {
        int length = name.Length;
        if (length == 0)
            return true;
        ref byte body = ref Unsafe.Add(ref source, offset);
        ref byte query = ref MemoryMarshal.GetReference(name);
        // Each branch reads only inside both spans.
        if ((uint)(length - 1) <= 2)
        {
            if (length == 1)
                return body == query;
            if (Unsafe.ReadUnaligned<ushort>(ref body) != Unsafe.ReadUnaligned<ushort>(ref query))
                return false;
            return length == 2 || Unsafe.Add(ref body, 2) == Unsafe.Add(ref query, 2);
        }
        if ((uint)(length - 4) <= 4)
        {
            if (length == 8)
                return LuminPackReader.Read<ulong>(ref body) == LuminPackReader.Read<ulong>(ref query);
            int last = length - 4;
            return (Unsafe.ReadUnaligned<uint>(ref body) == Unsafe.ReadUnaligned<uint>(ref query)) &
                (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref body, last)) == Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref query, last)));
        }
        if ((uint)(length - 9) <= 7)
        {
            int last = length - 8;
            return (LuminPackReader.Read<ulong>(ref body) == LuminPackReader.Read<ulong>(ref query)) &
                (LuminPackReader.Read<ulong>(ref Unsafe.Add(ref body, last)) == LuminPackReader.Read<ulong>(ref Unsafe.Add(ref query, last)));
        }
        return MemoryMarshal.CreateReadOnlySpan(ref body, length).SequenceEqual(name);
    }

    /// <summary>Probes an immutable bucket chain, verifying every name before returning its value.</summary>
    /// <param name="table">The table built for this object.</param>
    /// <param name="count">The object's validated property count.</param>
    /// <param name="name">The query in document encoding.</param>
    /// <param name="source">The document source as bytes.</param>
    /// <param name="units">The number of query code units.</param>
    /// <param name="shift">Zero for bytes, one for UTF-16 code units.</param>
    /// <param name="expected">The plain-string row header for the query length.</param>
    /// <param name="first">The first row of the live index.</param>
    /// <param name="rowCount">The row count of the live index.</param>
    /// <returns>The last matching value, or minus one.</returns>
    private int Lookup(int[] table, int count, ReadOnlySpan<byte> name, ReadOnlySpan<byte> source,
        int units, int shift, uint expected, ref Row first, int rowCount)
    {
        ref int slots = ref LuminPackMarshal.GetNotNullArrayReference(table);
        // Each bucket links to a pair in the initialized suffix or the zero sentinel.
        int entry = Unsafe.Add(ref slots, Bucket(ref MemoryMarshal.GetReference(name), name.Length, count));
        if (entry == 0)
            return -1;
        int limit = table.Length - 1;
        ref byte sourceRef = ref MemoryMarshal.GetReference(source);
        while (entry != 0)
        {
            if ((uint)entry >= (uint)limit)
                LuminPackExceptionHelper.ThrowSpanOutOfRange(entry);
            int key = Unsafe.Add(ref slots, entry);
            if ((uint)key >= (uint)rowCount)
                LuminPackExceptionHelper.ThrowSpanOutOfRange(key);
            ref readonly Row row = ref Unsafe.Add(ref first, key);
            if (row.Meta == expected)
            {
                // Only short plain UTF-8 names have a nonzero payload here.
                // UTF-16 and uncached rows still compare the source window.
                if (row.Number != 0 && (uint)(name.Length - 4) <= 4
                    ? row.Number == ShortTextWords(ref MemoryMarshal.GetReference(name), name.Length)
                    : PlainEquals(ref sourceRef, (row.Offset + 1) << shift, name))
                    return key + 1;
            }
            else if ((row.Meta & (1u << 29)) != 0 && units != 0 && row.Length - 2 > units &&
                MatchesEscaped(row, source, name, shift))
                return key + 1;
            entry = Unsafe.Add(ref slots, entry + 1);
        }
        return -1;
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
        if (shift == 0)
            return MatchesEscapedUtf8(in row, ref MemoryMarshal.GetReference(source), name);
        var body = source.Slice((row.Offset + 1) << 1, (row.Length - 2) << 1);
        return LuminPackJsonReader.DocumentTextEquals(MemoryMarshal.Cast<byte, char>(body), MemoryMarshal.Cast<byte, char>(name));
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
        // Objects record the cumulative keys scanned by linear probes, so early
        // hits keep linear search while misses or late hits justify an index.
        // Arrays store a small access count because their table build is linear.
        uint tag = ProbeTag(index);
        int recent = Volatile.Read(ref _recent);
        uint newest = (uint)recent & 0xFFFFu;
        uint older = (uint)recent >> 16;
        int cost = (newest & ProbeTagMask) == tag ? (int)(newest & ProbeCostMask) :
            (older & ProbeTagMask) == tag ? (int)(older & ProbeCostMask) : 0;
        if (isObject)
        {
            if (cost < ProbeThreshold)
                return null;
        }
        else if (cost < 1)
        {
            AddProbe(index, 1);
            return null;
        }
        return PublishTable(index, count, isObject);
    }

    /// <summary>Maps a container row to a compact fingerprint tag.</summary>
    /// <param name="index">The container row.</param>
    /// <returns>An eleven-bit tag aligned to the slot cost bits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ProbeTag(int index) => (uint)unchecked((uint)index * 2654435769u) >> 16 & ProbeTagMask;

    /// <summary>Records cumulative linear-scan work for one object fingerprint.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="link">The exclusive end and property count.</param>
    /// <param name="count">The object's validated property count.</param>
    /// <param name="result">The matching value row, or minus one.</param>
    private void RecordProbe(int index, Row link, int count, int result)
    {
        int scanned = count;
        int end = link.Offset;
        // A flat object scans backward and stops at the matching value.
        if (result >= 0 && end - index - 2 == 2 * count)
            scanned = ((end - result - 1) >> 1) + 1;
        // Eighths of the property count approximate the share of a full scan.
        int delta = (int)(((long)scanned * 8 + (count >> 1)) / count);
        if (delta != 0)
            AddProbe(index, delta);
    }

    /// <summary>Adds saturated probe work to the newest matching fingerprint slot.</summary>
    /// <param name="index">The container row.</param>
    /// <param name="delta">The added work in eighths of a full scan or accesses.</param>
    private void AddProbe(int index, int delta)
    {
        uint tag = ProbeTag(index);
        int recent = Volatile.Read(ref _recent);
        uint newest = (uint)recent & 0xFFFFu;
        uint older = (uint)recent >> 16;
        uint updated;
        uint previous;
        if ((newest & ProbeTagMask) == tag)
        {
            int cost = (int)(newest & ProbeCostMask) + delta;
            updated = tag | (uint)(cost > ProbeCostMax ? ProbeCostMax : cost);
            previous = older;
        }
        else
        {
            int cost = ((older & ProbeTagMask) == tag ? (int)(older & ProbeCostMask) : 0) + delta;
            updated = tag | (uint)(cost > ProbeCostMax ? ProbeCostMax : cost);
            previous = newest;
        }
        Volatile.Write(ref _recent, (int)((previous << 16) | updated));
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
        ref Row rowRef = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        ref int first = ref LuminPackMarshal.GetNotNullArrayReference(table);
        first = index;
        bool flat = Unsafe.Add(ref rowRef, index + 1).Offset - index - 2 == (isObject ? 2 : 1) * count;
        if (!isObject)
        {
            if (flat)
            {
                for (int i = 1; i <= count; i++)
                    Unsafe.Add(ref first, i) = index + 1 + i;
                return;
            }
            int row = index + 2;
            for (int i = 1; i <= count; i++)
            {
                Unsafe.Add(ref first, i) = row;
                row = Next(rows, row);
            }
            return;
        }
        table.AsSpan(1, count).Clear();
        int shift = Utf8 ? 0 : 1;
        var sourceSpan = Utf8 ? Bytes : MemoryMarshal.AsBytes(Text);
        ref byte source = ref MemoryMarshal.GetReference(sourceSpan);
        if (flat)
        {
            int row = index + 2;
            for (int entry = count + 1; entry < length; entry += 2, row += 2)
            {
                ref readonly Row token = ref Unsafe.Add(ref rowRef, row);
                uint meta = token.Meta;
                int bucket = (meta & (1u << 29)) != 0 ? EscapedBucket(token, count) :
                    Bucket(ref Unsafe.Add(ref source, (token.Offset + 1) << shift),
                        (int)((meta & 0x1FFFFFFFu) - 2) << shift, count);
                ref int head = ref Unsafe.Add(ref first, bucket);
                Unsafe.Add(ref first, entry) = row;
                Unsafe.Add(ref first, entry + 1) = head;
                head = entry;
            }
            return;
        }
        int current = index + 2;
        for (int entry = count + 1; entry < length; entry += 2)
        {
            ref readonly Row token = ref Unsafe.Add(ref rowRef, current);
            uint meta = token.Meta;
            int bucket = (meta & (1u << 29)) != 0 ? EscapedBucket(token, count) :
                Bucket(ref Unsafe.Add(ref source, (token.Offset + 1) << shift),
                    (int)((meta & 0x1FFFFFFFu) - 2) << shift, count);
            ref int head = ref Unsafe.Add(ref first, bucket);
            Unsafe.Add(ref first, entry) = current;
            Unsafe.Add(ref first, entry + 1) = head;
            head = entry;
            current = Next(rows, current + 1);
        }
    }

    /// <summary>Acquires decoding scratch only for escaped names during table construction.</summary>
    /// <param name="row">The escaped name token.</param>
    /// <param name="count">Number of hash buckets.</param>
    /// <returns>The bucket for the decoded name.</returns>
    private int EscapedBucket(Row row, int count)
    {
        using var decoded = new DecodedText(this, row);
        return Bucket(ref MemoryMarshal.GetReference(decoded.Bytes), decoded.Bytes.Length, count);
    }

    /// <summary>Maps native name bytes to one of the occupied hash table buckets.</summary>
    /// <param name="bytes">The first decoded name byte.</param>
    /// <param name="length">The decoded name byte count.</param>
    /// <param name="count">The bucket count.</param>
    /// <returns>A one-based bucket number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Bucket(ref byte bytes, int length, int count)
    {
        ulong hash;
        if (length >= 8)
        {
            if (length <= 16)
            {
                ulong tail = LuminPackReader.Read<ulong>(ref Unsafe.Add(ref bytes, length - 8));
                hash = LuminPackReader.Read<ulong>(ref bytes) ^ ((tail << 23) | (tail >> 41)) ^ (ulong)length;
            }
            else
            {
                ulong mixed = 0x9E3779B97F4A7C15UL ^ (ulong)length;
                int index = 0;
                for (; index + 8 <= length; index += 8)
                {
                    mixed ^= LuminPackReader.Read<ulong>(ref Unsafe.Add(ref bytes, index));
                    mixed *= 0xBF58476D1CE4E5B9UL;
                    mixed = (mixed << 31) | (mixed >> 33);
                }
                ulong tail = LuminPackReader.Read<ulong>(ref Unsafe.Add(ref bytes, length - 8));
                hash = mixed ^ ((tail << 17) | (tail >> 47));
            }
        }
        else if (length >= 4)
        {
            uint head = Unsafe.ReadUnaligned<uint>(ref bytes);
            uint tail = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref bytes, length - 4));
            hash = (((ulong)tail << 32) | head) ^ (ulong)length;
        }
        else if (length != 0)
        {
            byte first = bytes;
            byte middle = Unsafe.Add(ref bytes, length >> 1);
            byte last = Unsafe.Add(ref bytes, length - 1);
            hash = ((ulong)first << 16) | ((ulong)middle << 8) | last | ((ulong)length << 24);
        }
        else
            hash = 0x9E3779B97F4A7C15UL;
        // The two words are identical for four-byte keys. XORing them before
        // multiplication would erase the name. Use the high half of the product
        // so both words contribute to the bucket, including overlapping loads.
        hash = unchecked(hash * 0x9E3779B97F4A7C15UL);
        return 1 + (int)(((hash >> 32) * (uint)count) >> 32);
    }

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
