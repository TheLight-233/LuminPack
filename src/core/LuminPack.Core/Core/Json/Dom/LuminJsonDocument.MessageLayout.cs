using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif
using LuminPack.Code;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Maintains a small working set for streams that interleave different message widths.</summary>
    internal struct MessageLayouts
    {
        private MessageLayout _active;
        private MessageLayout[]? _others;
        private int _evict;
        private int _churn;
        internal bool Reading;

        /// <summary>Clears structural information on failure or returns all storage on disposal.</summary>
        /// <param name="release">Whether the parser is disposing its working storage.</param>
        internal void Reset(bool release)
        {
            _active.Reset(release);
            if (_others is not null)
                for (int i = 0; i < _others.Length; i++)
                    _others[i].Reset(release);
            if (release)
                _others = null;
        }

        /// <summary>Uses matching widths to select a layout, then verifies the actual bytes.</summary>
        /// <param name="input">Complete new message.</param>
        /// <param name="rows">The previous unpublished rows.</param>
        /// <param name="maxDepth">The required depth limit.</param>
        /// <param name="decoded">The current string storage.</param>
        /// <param name="clearHints">Whether any previously cached root position could be stale.</param>
        /// <returns>Whether the verified structure and all scalar positions were reusable.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Read(ReadOnlySpan<byte> input, Row[] rows, int maxDepth, ref DecodedBuffer decoded, out bool clearHints)
        {
            bool switched = _active.Length != input.Length && (uint)(input.Length - 16) <= 240 &&
                _active.Length >= 16 && input[0] == '{' && Select(input.Length, rows);
            if (_active.Read(input, rows, maxDepth, ref decoded))
            {
                _churn = 0;
                clearHints = switched || _active.VariableNames;
                return true;
            }
            clearHints = true;
            return false;
        }

        /// <summary>Admits another validated message after ordinary parsing.</summary>
        /// <param name="input">The complete message.</param>
        /// <param name="rows">The new validated row array.</param>
        /// <param name="maxDepth">The limit used for the new message.</param>
        internal void Capture(ReadOnlySpan<byte> input, Row[] rows, int maxDepth) =>
            _active.Capture(input, rows, maxDepth);

        /// <summary>Switches templates without holding a reference to any earlier input.</summary>
        /// <param name="length">The new byte count.</param>
        /// <param name="rows">The active index lease.</param>
        /// <returns>Whether the active template changed.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Select(int length, Row[] rows)
        {
            if (_churn >= 6)
                return false;
            var entries = _others ??= new MessageLayout[3];
            int chosen = -1;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Length == length)
                {
                    chosen = i;
                    break;
                }
            }
            if (chosen < 0)
            {
                _churn++;
                chosen = _evict;
                _evict = chosen == entries.Length - 1 ? 0 : chosen + 1;
                entries[chosen].Reset(false);
            }
            _active.Save(rows);
            var previous = _active;
            _active = entries[chosen];
            entries[chosen] = previous;
            _active.Restore(rows);
            return true;
        }
    }

    /// <summary>Retains the structure of one short UTF-8 message between sequential reads.</summary>
    /// <remarks>Only names and structural bytes are retained. A mask ignores the scalar
    /// bodies, which are parsed again on every call. No old input is read after reload.</remarks>
    internal struct MessageLayout
    {
        private const int Limit = 256;
        private byte[]? _plan;
        private int _length;
        private int _limit;
        private int _count;
        private int _skip;
        private int _delay;
        private bool _matched;
        internal bool VariableNames { get; private set; }
        internal readonly int Length => _length;
        private Row[]? _headers;
        private int _width;

        /// <summary>Saves only structure, fixed keys and scalar boundaries on the first switch.</summary>
        /// <param name="rows">A validated index for this layout.</param>
        internal void Save(Row[] rows)
        {
            if (_width != 0)
                return;
            int width = rows[0].Width;
            var copy = _headers ??= ArrayPool<Row>.Shared.Rent(128);
            rows.AsSpan(0, width).CopyTo(copy);
            for (int i = 0; i < _count; i++)
            {
                int slot = _plan![2 * Limit + i] & 127;
                Row original = copy[slot];
                copy[slot] = new Row(original.Offset, (uint)original.Length);
            }
            _width = width;
        }

        /// <summary>Restores the token boundaries before a fresh structural check.</summary>
        /// <param name="rows">The target lease with at least 256 slots.</param>
        internal readonly void Restore(Row[] rows)
        {
            if (_width > 0)
                _headers.AsSpan(0, _width).CopyTo(rows);
        }

        /// <summary>Clears names before giving up the plan or returning a lease.</summary>
        /// <param name="release">Whether to return the working buffer as well.</param>
        internal void Reset(bool release)
        {
            if (_plan is { } plan)
            {
                plan.AsSpan(0, _length).Clear();
                if (release)
                {
                    ArrayPool<byte>.Shared.Return(plan);
                    _plan = null;
                }
            }
            if (_headers is { } headers)
            {
                headers.AsSpan(0, _width).Clear();
                if (release)
                {
                    ArrayPool<Row>.Shared.Return(headers);
                    _headers = null;
                }
            }
            _width = _length = _count = 0;
            _matched = false;
            VariableNames = false;
        }

        /// <summary>Records key ranges and the row numbers of all scalar values.</summary>
        /// <param name="input">The validated message.</param>
        /// <param name="rows">The current validated index, preserved until the next message.</param>
        /// <param name="maxDepth">The nesting policy under which this structure passed.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Capture(ReadOnlySpan<byte> input, Row[] rows, int maxDepth)
        {
            bool names = false;
            if (_length != 0)
            {
                // If only fixed-width names vary, keep the punctuation and
                // validate every name as a new string on the next attempt.
                names = !_matched && !VariableNames && input.Length == _length && _limit == maxDepth;
                _delay = _matched || names ? 0 : Math.Min(31, 2 * _delay + 1);
                _skip = _delay;
                Reset(false);
            }
            if (_skip != 0)
            {
                _skip--;
                return;
            }
            if ((uint)(input.Length - 3) > Limit - 3 ||
                (input[0] != '{' && (input[0] != '[' || rows[0].Width > 8)))
                return;
            int end = rows[0].Width;
            // Reserve the high bit of each slot number to mark a required key.
            if ((uint)end > 128)
                return;
            // Three disjoint windows hold masked bytes, the mask itself
            // and scalar row numbers. A position fits in one byte.
            var plan = _plan ??= ArrayPool<byte>.Shared.Rent(3 * Limit);
            VariableNames = names;
            int count = 0;
            var mask = plan.AsSpan(Limit, input.Length);
            mask.Fill(0xff);
            _length = input.Length;
            input.CopyTo(plan);
            for (int i = 1; i < end; i++)
            {
                Row row = rows[i];
                if (row.Container)
                    continue;
                int slot = i;
                int after = row.Start + row.Length;
                if (row.Kind is RowKind.PlainString or RowKind.EscapedString)
                {
                    int p = after;
                    while (p < input.Length && input[p] <= ' ')
                        p++;
                    if (p < input.Length && input[p] == ':')
                    {
                        // Escaped names belong to the previous decoded arena.
                        if (!names && !row.IsEscapedString)
                            continue;
                        slot |= 128;
                        VariableNames = true;
                    }
                }
                plan[2 * Limit + count++] = (byte)slot;
                mask.Slice(row.Start, row.Length).Clear();
                plan.AsSpan(row.Start, row.Length).Clear();
            }
            _limit = maxDepth;
            _count = count;
        }

        /// <summary>Checks all structural bytes, then reparses the variable slots in place.</summary>
        /// <remarks>Short documents use the reserved parser and have no embedded key maps.
        /// Each variable field must still be one scalar of exactly the original width.
        /// The next delimiter belongs to the structural mask. If verification fails, the
        /// normal parser overwrites the unpublished rows from the beginning.</remarks>
        /// <param name="input">The complete new input.</param>
        /// <param name="rows">The previous validated index, now unpublished.</param>
        /// <param name="maxDepth">The current limit.</param>
        /// <param name="decoded">The reset string arena.</param>
        /// <returns>True only when all bytes were checked under the same depth policy.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Read(ReadOnlySpan<byte> input, Row[] rows, int maxDepth, ref DecodedBuffer decoded)
        {
            if (_length == 0 || input.Length != _length || _limit != maxDepth)
                return false;
            byte[] plan = _plan!;
            ref byte source = ref MemoryMarshal.GetReference(input);
            ref byte expected = ref LuminPackMarshal.GetNotNullArrayReference(plan);
            ref byte mask = ref Unsafe.Add(ref expected, Limit);
            if (!Matches(ref source, ref expected, ref mask, input.Length))
                return false;
            ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
            for (int i = 0; i < _count; i++)
            {
                int slot = Unsafe.Add(ref expected, 2 * Limit + i);
                ref Row row = ref Unsafe.Add(ref first, slot & 127);
                int start = row.Start;
                int size = row.Length;
                int head = Unsafe.Add(ref source, start);
                if (head == '"')
                {
                    int p = start;
                    row = StringRowUtf8(ref source, input.Length, ref p, ref decoded, false);
                    if (p - start != size)
                        return false;
                }
                else if (slot >= 128)
                    return false;
                else if ((uint)(head - '0') <= 9 || head == '-')
                {
                    int end = NumberEndUtf8(ref source, input.Length, start, head, out bool floating, out ulong number);
                    if (end - start != size)
                        return false;
                    RowKind kind = floating ? RowKind.Floating :
                        head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
                    row = Row.Token(start, size, kind, number);
                }
                else if (head is 't' or 'f' or 'n')
                {
                    if (LiteralLengthUtf8(ref source, input.Length, start, head) != size)
                        return false;
                    row = Row.Token(start, size, RowKind.Literal);
                }
                else
                    return false;
            }
            _matched = true;
            return true;
        }

        /// <summary>Compares all structural bytes of a fixed-width message.</summary>
        /// <param name="source">The current bytes.</param>
        /// <param name="expected">The previous structural bytes with value bodies zeroed.</param>
        /// <param name="mask">One byte of selection bits per input byte.</param>
        /// <param name="length">Common validated extent of the three windows.</param>
        /// <returns>Whether delimiters, whitespace and property names are unchanged.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Matches(ref byte source, ref byte expected, ref byte mask, int length)
        {
#if NETSTANDARD2_1
            if (length >= 16)
            {
                int match = global::LuminPack.Core.LuminPackBurst.TryMaskedEqual(ref source, ref expected, ref mask, length);
                if (match >= 0)
                    return match != 0;
            }
#endif
            int i = 0;
#if NET8_0_OR_GREATER
            if (Vector512.IsHardwareAccelerated)
            {
                for (; i <= length - 64; i += 64)
                {
                    nuint offset = (nuint)(uint)i;
                    var bytes = Vector512.LoadUnsafe(ref source, offset);
                    var wanted = Vector512.LoadUnsafe(ref expected, offset);
                    var select = Vector512.LoadUnsafe(ref mask, offset);
                    if (!Vector512.EqualsAll(bytes & select, wanted))
                        return false;
                }
            }
            if (Vector256.IsHardwareAccelerated)
            {
                for (; i <= length - 32; i += 32)
                {
                    nuint offset = (nuint)(uint)i;
                    var bytes = Vector256.LoadUnsafe(ref source, offset);
                    var wanted = Vector256.LoadUnsafe(ref expected, offset);
                    var select = Vector256.LoadUnsafe(ref mask, offset);
                    if (!Vector256.EqualsAll(bytes & select, wanted))
                        return false;
                }
            }
            if (Vector128.IsHardwareAccelerated && i < length && length >= 16)
            {
                int last = length - 16;
                i = Math.Min(i, last);
                while (true)
                {
                    nuint offset = (nuint)(uint)i;
                    var bytes = Vector128.LoadUnsafe(ref source, offset);
                    var wanted = Vector128.LoadUnsafe(ref expected, offset);
                    var select = Vector128.LoadUnsafe(ref mask, offset);
                    if (!Vector128.EqualsAll(bytes & select, wanted))
                        return false;
                    if (i == last)
                        return true;
                    i = Math.Min(i + 16, last);
                }
            }
#endif
            if (Unsafe.SizeOf<IntPtr>() == 8)
            {
                for (; i <= length - 8; i += 8)
                    if ((Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, i)) &
                        Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref mask, i))) !=
                        Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref expected, i)))
                        return false;
            }
            for (; i <= length - 4; i += 4)
                if ((Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, i)) &
                    Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref mask, i))) !=
                    Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref expected, i)))
                    return false;
            for (; i < length; i++)
                if ((Unsafe.Add(ref source, i) & Unsafe.Add(ref mask, i)) != Unsafe.Add(ref expected, i))
                    return false;
            return true;
        }
    }
}
