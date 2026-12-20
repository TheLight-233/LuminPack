using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Samples large inputs for the presence of strings among the values.</summary>
    /// <param name="input">A UTF-8 window of at least 16 KiB.</param>
    /// <returns>Whether to probe completed subtrees in this parse.</returns>
    /// <remarks>Numeric arrays and compact arrays of adjacent records have their own
    /// scanners. Sampling selects a strategy and never bypasses input validation.</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UseRecordHistory(ReadOnlySpan<byte> input)
    {
        if (input[0] == '[' && input[1] > ' ')
            return false;
        int stride = input.Length >> 2;
        return input.Slice(stride, 128).IndexOf((byte)'"') >= 0 ||
            input.Slice(stride * 2, 128).IndexOf((byte)'"') >= 0 ||
            input.Slice(stride * 3, 128).IndexOf((byte)'"') >= 0;
    }

    /// <summary>Indexes a bounded prefix for a previously completed subtree candidate.</summary>
    /// <param name="start">The beginning of at least 64 readable bytes on a 64-bit host.</param>
    /// <param name="wide">Whether the entire 128-byte sample window is readable.</param>
    /// <returns>A table index. Slot zero is reserved for skipped candidates.</returns>
    /// <remarks>The prefix only selects a candidate. Reuse requires matching the
    /// complete input range and the exact same enclosing depth.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SubtreeSlot(ref byte start, bool wide)
    {
        // Compact keys and punctuation share the beginning of many records.
        // Spread the probes further apart when there is no indentation.
        bool compact = wide && Unsafe.Add(ref start, 1) > ' ';
        ulong a = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, 8));
        ulong b = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, compact ? 24 : 20));
        ulong c = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, compact ? 56 : 36));
        ulong d = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, compact ? 120 : 48));
        return (uint)(unchecked(((a ^ b) + (c ^ d)) * 11400714819323198485UL) >> 56);
    }

    /// <summary>Extends an array using the first complete record as a checked template.</summary>
    /// <param name="input">The bounded source window.</param>
    /// <param name="rows">The reserved row window.</param>
    /// <param name="first">The original row index.</param>
    /// <param name="start">The first record's source position.</param>
    /// <param name="size">Its raw byte length.</param>
    /// <param name="width">Its row width.</param>
    /// <param name="decoded">Shared UTF-8 string storage.</param>
    /// <returns>The end position in the upper word and the number of additional records below.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ParseRecordRun(ReadOnlySpan<byte> input, Row[] rows, int first, int start,
        int size, int width, ref DecodedBuffer decoded)
    {
        int position = start + size;
        int destination = first + width;
        int copies = 0;
        Row record = rows[first];
        if (record.IsObject && (uint)(record.ChildCount - 4) <= 12 && record.ChildCount * 2 + 1 != width)
            rows[first] = PrepareKeyMap(input, rows, first, record, decoded);
        var previous = input.Slice(start, size);
        ref byte source = ref MemoryMarshal.GetReference(input);
        while (position < input.Length - 1 && input[position] == ',' && destination <= rows.Length - width)
        {
            int next = position + 1;
            if (input[next] <= ' ')
                next = SkipSpaceUtf8(ref source, input.Length, next);
            if (next >= input.Length || input[next] != previous[0])
                break;
            if (next <= input.Length - size && previous.SequenceEqual(input.Slice(next, size)))
            {
                CopyRecord(rows, first, destination, width, next - start);
                position = next + size;
            }
            else
            {
                if (!record.IsObject)
                    break;
                int saved = decoded.Used;
                int end = record.ChildCount * 2 + 1 == width
                    ? ParseFlatRecord(input, rows, first, destination, width, next, ref decoded)
#if NET8_0_OR_GREATER
                    : width <= 128 ? ParseNestedRecord(input, rows, first, destination, width, next, ref decoded)
#endif
                    : -1;
                if (end < 0)
                {
                    // Nothing in the candidate range is published on a mismatch.
                    if (decoded.Used > saved)
                    {
                        decoded.Buffer.AsSpan(saved, decoded.Used - saved).Clear();
                        decoded.Used = saved;
                    }
                    break;
                }
                position = end;
            }
            copies++;
            destination += width;
        }
        return ((ulong)(uint)position << 32) | (uint)copies;
    }

#if NET8_0_OR_GREATER
    /// <summary>Replays matching byte ranges and reparses the differing scalars in a nested record.</summary>
    /// <param name="input">The bounded document.</param>
    /// <param name="rows">The validated template and reserved output rows.</param>
    /// <param name="first">The template's first row.</param>
    /// <param name="destination">The unpublished candidate's first row.</param>
    /// <param name="width">The common row count.</param>
    /// <param name="start">The candidate's first input byte.</param>
    /// <param name="decoded">The document's decoded UTF-8 buffer.</param>
    /// <returns>The new end, or minus one if any structural byte changed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ParseNestedRecord(ReadOnlySpan<byte> input, Row[] rows, int first, int destination,
        int width, int start, ref DecodedBuffer decoded)
    {
        ref Row template = ref rows[first];
        ref Row target = ref rows[destination];
        ref byte source = ref MemoryMarshal.GetReference(input);
        int origin = template.Start;
        int end = origin + template.Length;
        int delta = start - origin;
        int matched = origin + input.Slice(origin, end - origin).CommonPrefixLength(input.Slice(start));
        int parent = 0;
        int close = width;
        for (int i = 1; i < width; i++)
        {
            while (i == close)
            {
                ref Row pending = ref Unsafe.Add(ref target, parent);
                Row old = Unsafe.Add(ref template, parent);
                if (old.Start + old.Length > matched)
                    return -1;
                parent = (int)pending.Meta;
                close = parent + Unsafe.Add(ref template, parent).Width;
                pending = new Row(pending.Offset, unchecked(old.Meta + (uint)(old.Start + delta - pending.Start)), old.Number);
            }
            Row row = Unsafe.Add(ref template, i);
            ref Row output = ref Unsafe.Add(ref target, i);
            if (row.Start > matched)
                return -1;
            int limit = row.Start + row.Length;
            // A number can continue with more digits, a decimal point or an
            // exponent even when every byte of the old token matched.
            if (limit < matched || (limit == matched && !row.IsNumber))
            {
                output = new Row(row.Offset + delta, row.Meta, row.Number);
                continue;
            }
            if (row.Container)
            {
                if (row.Start == matched)
                    return -1;
                output = new Row(row.Offset + delta, (uint)parent);
                parent = i;
                close = i + row.Width;
                continue;
            }
            int position = row.Start + delta;
            if ((uint)position >= (uint)input.Length)
                return -1;
            int head = Unsafe.Add(ref source, position);
            if (head == '"' && row.Kind is RowKind.PlainString or RowKind.EscapedString)
            {
                // A changed name invalidates the shared map, including when
                // an escape would make it an alias of a later duplicate.
                if (template.HasKeyMap && parent == 0)
                {
                    int after = limit;
                    if (HeadUtf8(ref source, end, ref after) == ':')
                        return -1;
                }
                output = StringRowUtf8(ref source, input.Length, ref position, ref decoded, false);
            }
            else if (row.IsNumber && ((uint)(head - '0') <= 9 || head == '-'))
            {
                int after = NumberEndUtf8(ref source, input.Length, position, head, out bool floating, out ulong number);
                RowKind kind = floating ? RowKind.Floating :
                    head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
                output = Row.Token(position, after - position, kind, number);
                position = after;
            }
            else
                return -1;
            delta = position - limit;
            matched = limit + input.Slice(limit, end - limit).CommonPrefixLength(input.Slice(position));
        }
        if (matched != end)
            return -1;
        while (parent != 0)
        {
            ref Row pending = ref Unsafe.Add(ref target, parent);
            Row old = Unsafe.Add(ref template, parent);
            parent = (int)pending.Meta;
            pending = new Row(pending.Offset, unchecked(old.Meta + (uint)(old.Start + delta - pending.Start)), old.Number);
        }
        target = new Row(template.Offset + start - origin, ((uint)RowKind.Object << 29) | (uint)(end + delta - start),
            template.Number);
        return end + delta;
    }
#endif

    /// <summary>Checks keys and separators against an earlier object and parses changed scalars.</summary>
    /// <param name="input">The bounded source.</param>
    /// <param name="rows">The row storage for both records.</param>
    /// <param name="first">Start of a previously validated flat object.</param>
    /// <param name="destination">The reserved, unpublished candidate rows.</param>
    /// <param name="width">Row width of both records.</param>
    /// <param name="start">Opening brace of the candidate.</param>
    /// <param name="decoded">The append-only decoded bytes.</param>
    /// <returns>The new end or minus one to resume normal parsing at the opening brace.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ParseFlatRecord(ReadOnlySpan<byte> input, Row[] rows, int first, int destination,
        int width, int start, ref DecodedBuffer decoded)
    {
        ref Row template = ref rows[first];
        ref Row target = ref rows[destination];
        ref byte source = ref MemoryMarshal.GetReference(input);
        int previous = template.Start;
        int position = start;
        for (int i = 1; i < width; i += 2)
        {
            Row key = Unsafe.Add(ref template, i);
            Row value = Unsafe.Add(ref template, i + 1);
            int prefix = value.Start - previous;
            if (prefix >= input.Length - position ||
                !input.Slice(previous, prefix).SequenceEqual(input.Slice(position, prefix)))
                return -1;
            Unsafe.Add(ref target, i) = new Row(key.Offset + position - previous, key.Meta, key.Number);
            position += prefix;
            previous = value.Start + value.Length;
            int head = Unsafe.Add(ref source, position);
            ref Row next = ref Unsafe.Add(ref target, i + 1);
            if (head == '"')
            {
                if (value.IsEscapedString && value.Length <= input.Length - position &&
                    input.Slice(value.Start, value.Length).SequenceEqual(input.Slice(position, value.Length)))
                {
                    next = new Row(position, value.Meta, value.Number);
                    position += value.Length;
                }
                else
                    next = StringRowUtf8(ref source, input.Length, ref position, ref decoded, false);
            }
            else if ((uint)(head - '0') <= 9 || head == '-')
            {
                int end = NumberEndUtf8(ref source, input.Length, position, head, out bool floating, out ulong number);
                RowKind kind = floating ? RowKind.Floating :
                    head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
                next = Row.Token(position, end - position, kind, number);
                position = end;
            }
            else if (head is 'n' or 't' or 'f')
            {
                int size = LiteralLengthUtf8(ref source, input.Length, position, head);
                next = Row.Token(position, size, RowKind.Literal);
                position += size;
            }
            else
                return -1;
        }
        if (position >= input.Length || Unsafe.Add(ref source, position) != '}')
            return -1;
        position++;
        target = new Row(template.Offset + start - template.Start,
            ((uint)RowKind.Object << 29) | (uint)(position - start), template.Number);
        return position;
    }

    /// <summary>Packs eight checked positions for a recurring small object into its header.</summary>
    /// <param name="input">The UTF-8 source.</param>
    /// <param name="rows">The completed index.</param>
    /// <param name="first">The object row.</param>
    /// <param name="record">The original header for a small recurring object.</param>
    /// <param name="decoded">Text for escaped keys.</param>
    /// <returns>A header with the same width and count and last-occurrence hints.</returns>
    private static Row PrepareKeyMap(ReadOnlySpan<byte> input, Row[] rows, int first,
        Row record, DecodedBuffer decoded)
    {
        // The low byte of the count word is enough for a small object.
        // Use the remaining 24 bits for eight positions near its start.
        // An out-of-range occurrence clears its slot to preserve last wins.
        uint slots = 0;
        int end = first + record.Width;
        for (int i = first + 1; i < end; i = Next(rows, i + 1))
        {
            Row key = rows[i];
            var text = key.IsEscapedString ? decoded.Buffer.AsSpan(key.DecodedStart, key.DecodedLength)
                : input.Slice(key.Offset + 1, key.Length - 2);
            if (text.IsEmpty)
                continue;
            int shift = ((text.Length + text[0]) & 7) * 3;
            uint relative = (uint)(i - first);
            slots = (slots & ~(7u << shift)) | ((relative <= 7 ? relative : 0) << shift);
        }
        return new Row(record.Offset | (1 << 30), record.Meta,
            ((ulong)slots << 40) | record.Number);
    }

    /// <summary>Copies a validated subtree after a complete byte comparison.</summary>
    /// <param name="rows">The checked input and output row ranges.</param>
    /// <param name="first">First row of the completed item.</param>
    /// <param name="destination">First row of the new item.</param>
    /// <param name="width">Row count including the container header.</param>
    /// <param name="delta">The displacement between the two input windows.</param>
    /// <remarks>Relative widths and decoded ranges can be shared. Source offsets
    /// must point at each distinct occurrence for edits and raw slicing.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyRecord(Row[] rows, int first, int destination, int width, int delta)
    {
        ref int source = ref Unsafe.As<Row, int>(ref rows[first]);
        ref int target = ref Unsafe.As<Row, int>(ref rows[destination]);
#if NETSTANDARD2_1
        int i = global::LuminPack.Core.LuminPackBurst.TryCopyRows(ref source, ref target, width, delta);
#else
        int i = CopyRecordPrefix(ref source, ref target, width, delta);
#endif
        for (; i < width; i++)
        {
            Row row = rows[first + i];
            rows[destination + i] = new Row(row.Offset + delta, row.Meta, row.Number);
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Rebases the first integer of each complete sequential row.</summary>
    /// <param name="source">First source offset.</param><param name="target">First output offset.</param>
    /// <param name="width">Row count.</param><param name="delta">Displacement between document windows.</param>
    /// <returns>The number of completed rows.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CopyRecordPrefix(ref int source, ref int target, int width, int delta)
    {
        int i = 0;
        if (Vector128.IsHardwareAccelerated)
        {
            var offset = Vector128.Create(delta, 0, 0, 0);
            if (Vector512.IsHardwareAccelerated)
            {
                var pair = Vector256.Create(offset, offset);
                var four = Vector512.Create(pair, pair);
                for (; i <= width - 4; i += 4)
                {
                    nuint lane = (nuint)(uint)i * 4;
                    (Vector512.LoadUnsafe(ref source, lane) + four).StoreUnsafe(ref target, lane);
                }
            }
            if (Vector256.IsHardwareAccelerated)
            {
                var pair = Vector256.Create(offset, offset);
                for (; i <= width - 2; i += 2)
                {
                    nuint lane = (nuint)(uint)i * 4;
                    (Vector256.LoadUnsafe(ref source, lane) + pair).StoreUnsafe(ref target, lane);
                }
            }
            for (; i < width; i++)
            {
                nuint lane = (nuint)(uint)i * 4;
                (Vector128.LoadUnsafe(ref source, lane) + offset).StoreUnsafe(ref target, lane);
            }
        }
        return i;
    }
#endif
}
