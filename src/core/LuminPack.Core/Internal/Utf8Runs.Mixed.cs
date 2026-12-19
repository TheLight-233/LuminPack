#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace LuminPack.Internal;

internal static partial class Utf8Runs
{
    /// <summary>Shuffle controls for four UTF-16 input units that each produce one, two or three bytes.</summary>
    internal static class MixedShuffle
    {
        internal static readonly Vector128<byte>[] Table = Create();

        /// <summary>Packs optional leading bytes and a mandatory final byte per unit.</summary>
        /// <returns>One control vector for each combination of the eight optional-byte flags.</returns>
        private static Vector128<byte>[] Create()
        {
            var table = new Vector128<byte>[256];
            Span<byte> lanes = stackalloc byte[16];
            for (int mask = 0; mask < table.Length; mask++)
            {
                lanes.Fill(0x80);
                int n = 0;
                for (int i = 0; i < 4; i++)
                {
                    // Each interleaved dword holds [lead, unused, middle, last].
                    if ((mask & (2 << (i * 2))) != 0)
                        lanes[n++] = (byte)(i * 4);
                    if ((mask & (1 << (i * 2))) != 0)
                        lanes[n++] = (byte)(i * 4 + 2);
                    lanes[n++] = (byte)(i * 4 + 3);
                }
                // Binary records also store the final four bytes at their exact output offset.
                lanes.Slice(n - 4, 4).CopyTo(lanes.Slice(12));
                table[mask] = Vector128.LoadUnsafe(ref lanes[0]);
            }
            return table;
        }
    }

    /// <summary>Packs eight mixed-width units and reports a split surrogate pair for the next group.</summary>
    /// <param name="block">Eight UTF-16 units.</param>
    /// <param name="table">The first mixed-width shuffle control.</param>
    /// <param name="first">Packed bytes of the first four units.</param>
    /// <param name="second">Packed bytes of the last four units.</param>
    /// <param name="left">The first group width.</param>
    /// <param name="right">The second group width, including any pending lead.</param>
    /// <param name="pending">One if the last unit is a high surrogate to retry, otherwise zero.</param>
    /// <returns>Whether every complete pair was valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryPackArm64(Vector128<ushort> block, ref Vector128<byte> table, out Vector128<byte> first,
        out Vector128<byte> second, out int left, out int right, out int pending)
    {
        var wide = Vector128.GreaterThan(block, Vector128.Create((ushort)127));
        var tag = block & Vector128.Create((ushort)0xf800);
        var narrow = Vector128.Equals(tag, Vector128<ushort>.Zero);
        var surrogates = Vector128.Equals(tag, Vector128.Create((ushort)0xd800));
        var triples = ~(narrow | surrogates);
        var lead = (block >> 12) | Vector128.Create((ushort)0xe0);
        var tail = ((block >> 6) & Vector128.Create((ushort)0x3f)) | ((block << 8) & Vector128.Create((ushort)0x3f00)) |
            Vector128.Create((ushort)0x8080) | (narrow & Vector128.Create((ushort)0x40));
        tail = Vector128.ConditionalSelect(wide, tail, block << 8);
        pending = 0;
        if (surrogates != Vector128<ushort>.Zero)
        {
            // A pair contributes two bytes per lane. Retry a trailing high surrogate
            // with the next group so no low surrogate starts a new block on its own.
            var high = Vector128.Equals(block & Vector128.Create((ushort)0xfc00), Vector128.Create((ushort)0xd800));
            var low = surrogates ^ high;
            if (AdvSimd.ExtractVector128(Vector128<ushort>.Zero, high, 7) != low)
            {
                first = second = default;
                left = right = 0;
                return false;
            }
            var previous = AdvSimd.ExtractVector128(Vector128<ushort>.Zero, block, 7);
            var adjusted = block - Vector128.Create((ushort)(0xd800 - 0x40));
            var upper = (adjusted >> 8) | ((adjusted << 6) & Vector128.Create((ushort)0x3f00)) | Vector128.Create((ushort)0x80f0);
            tail = Vector128.ConditionalSelect(low & Vector128.Create((ushort)0x30), previous << 4, tail);
            tail = Vector128.ConditionalSelect(high, upper, tail);
            pending = -high.AsInt16().GetElement(7);
        }

        // Reduce each half independently. The low byte holds eight unique
        // shuffle bits and the high byte counts the optional bytes without carry.
        var pairBits = Vector128.Create((ushort)0x101, 0x104, 0x110, 0x140, 0x101, 0x104, 0x110, 0x140);
        var tripleBits = Vector128.Create((ushort)0x102, 0x108, 0x120, 0x180, 0x102, 0x108, 0x120, 0x180);
        var flags = (wide & pairBits) + (triples & tripleBits);
        var pairs = AdvSimd.Arm64.AddPairwise(flags, flags);
        uint mask = AdvSimd.Arm64.AddPairwise(pairs, pairs).AsUInt32().ToScalar();
        left = 4 + (byte)(mask >> 8);
        right = 4 + (int)(mask >> 24);
        first = AdvSimd.Arm64.VectorTableLookup(AdvSimd.Arm64.ZipLow(lead, tail).AsByte(), Unsafe.Add(ref table, mask & 255));
        second = AdvSimd.Arm64.VectorTableLookup(AdvSimd.Arm64.ZipHigh(lead, tail).AsByte(), Unsafe.Add(ref table, (mask >> 16) & 255));
        return true;
    }

    /// <summary>Stores only the four to twelve bytes of a packed group, using an overlapping final word.</summary>
    /// <param name="output">Exactly the available payload of this group.</param>
    /// <param name="data">The packed group with a duplicate of its last word in the high lane.</param>
    /// <param name="length">The true width in bytes, from four to twelve.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreGroup(ref byte output, Vector128<byte> data, int length)
    {
        if (length >= 8)
            data.GetLower().StoreUnsafe(ref output);
        else
            Unsafe.WriteUnaligned(ref output, data.AsUInt32().ToScalar());
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, length - 4), data.AsUInt32().GetElement(3));
    }

    /// <summary>Continues a bounded binary write at the first change of UTF-8 width.</summary>
    /// <param name="value">The source string.</param>
    /// <param name="output">A disjoint window with three writable bytes per input unit.</param>
    /// <param name="index">The next UTF-16 unit.</param>
    /// <param name="count">The next available output byte.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void EncodeMixedArm64(ReadOnlySpan<char> value, ref byte output, ref int index, ref int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref var table = ref MemoryMarshal.GetArrayDataReference(MixedShuffle.Table);
        int position = index;
        int written = count;
        while (position <= value.Length - 8)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)position);
            if (!TryPackArm64(block, ref table, out var first, out var second, out int left, out int right, out int pending))
                break;
            // Retry a split pair only when its low surrogate is present and valid.
            if (pending != 0 && (position + 8 == value.Length || !char.IsLowSurrogate(value[position + 8])))
                break;
            StoreGroup(ref Unsafe.Add(ref output, written), first, left);
            StoreGroup(ref Unsafe.Add(ref output, written + left), second, right);
            position += 8 - pending;
            written += left + right - 2 * pending;
        }
        index = position;
        count = written;
    }

    /// <summary>Index vectors used by mixed decoding and JSON escape removal.</summary>
    internal static class Compaction
    {
        internal static readonly ulong[] Retained = BuildRetained();

        /// <summary>Compacts each group of eight bytes in source order.</summary>
        /// <returns>One shuffle per mask of bytes to remove.</returns>
        private static ulong[] BuildRetained()
        {
            var table = new ulong[256];
            for (int mask = 0; mask < table.Length; mask++)
            {
                int shift = 0;
                for (int lane = 0; lane < 8; lane++)
                {
                    if ((mask & (1 << lane)) != 0)
                        continue;
                    table[mask] |= (ulong)lane << shift;
                    shift += 8;
                }
            }
            return table;
        }
    }

    /// <summary>Extracts one bit per all-zero or all-one comparison lane.</summary>
    /// <param name="flags">The sixteen comparison results.</param>
    /// <returns>The sixteen-bit mask in source order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint LaneMask(Vector128<byte> flags)
    {
        if (!AdvSimd.Arm64.IsSupported)
            return flags.ExtractMostSignificantBits();
        // Sum the selected powers of two independently in each eight-byte half.
        var bits = flags & Vector128.Create(0x8040201008040201UL).AsByte();
        var pairs = AdvSimd.Arm64.AddPairwise(bits, bits);
        var fours = AdvSimd.Arm64.AddPairwise(pairs, pairs);
        return AdvSimd.Arm64.AddPairwise(fours, fours).AsUInt16().ToScalar();
    }

    /// <summary>Validates and decodes sixteen mixed UTF-8 bytes at a time, including sequences spanning blocks.</summary>
    /// <param name="bytes">The next input block, padded with zeros after a JSON terminator.</param>
    /// <param name="history">The preceding block, or zero at a scalar boundary.</param>
    /// <param name="bad">The accumulated UTF-8 error flags.</param>
    /// <param name="table">The first eight-lane compaction control.</param>
    /// <param name="dst">Private space for sixteen UTF-16 units.</param>
    /// <returns>The negative count of input lanes that produce no output.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DecodeMixedBlockArm64(Vector128<byte> bytes, Vector128<byte> history, ref Vector128<byte> bad,
        ref ulong table, ref ushort dst)
    {
        // A continuation must be one byte after a lead, two bytes after
        // a three- or four-byte lead, or three bytes after a four-byte lead.
        // Zeroing from the quote catches any unfinished sequence at that boundary.
        var previous = AdvSimd.ExtractVector128(history, bytes, 15);
        var twoBack = AdvSimd.ExtractVector128(history, bytes, 14);
        var threeBack = AdvSimd.ExtractVector128(history, bytes, 13);
        var leads = Vector128.GreaterThanOrEqual(bytes, Vector128.Create((byte)0xc0));
        var trails = Vector128.Equals(bytes & Vector128.Create((byte)0xc0), Vector128.Create((byte)0x80));
        var third = Vector128.GreaterThanOrEqual(twoBack, Vector128.Create((byte)0xe0));
        var fourth = Vector128.GreaterThanOrEqual(threeBack, Vector128.Create((byte)0xf0));
        var expected = Vector128.GreaterThanOrEqual(previous, Vector128.Create((byte)0xc0)) | third | fourth;
        // Intersect lead nibbles with the high nibble of the first continuation.
        // Flags identify C0/C1, E0, ED, F0, F4 and F5..FF respectively.
        var byHigh = Vector128.Create((byte)0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 56);
        var byLow = Vector128.Create((byte)11, 1, 0, 0, 16, 32, 32, 32, 32, 32, 32, 32, 32, 36, 32, 32);
        var byNext = Vector128.Create((byte)0, 0, 0, 0, 0, 0, 0, 0, 43, 51, 53, 53, 0, 0, 0, 0);
        var invalid = AdvSimd.Arm64.VectorTableLookup(byHigh, previous >> 4) &
            AdvSimd.Arm64.VectorTableLookup(byLow, previous & Vector128.Create((byte)15)) &
            AdvSimd.Arm64.VectorTableLookup(byNext, bytes >> 4);
        bad |= invalid | (expected ^ trails);

        // Keep ASCII and the last byte of each sequence. Keep one extra lane
        // for a supplementary scalar's high surrogate.
        var skip = leads | Vector128.GreaterThanOrEqual(previous, Vector128.Create((byte)0xe0));
        var upper = Vector128.GreaterThanOrEqual(twoBack, Vector128.Create((byte)0xf0));
        var low = Vector128.ConditionalSelect(trails, (bytes & Vector128.Create((byte)63)) | (previous << 6), bytes);
        var high = Vector128.ConditionalSelect(third | fourth, ((previous >> 2) & Vector128.Create((byte)15)) |
            Vector128.ConditionalSelect(fourth, Vector128.Create((byte)0xdc), twoBack << 4),
            ((previous >> 2) & Vector128.Create((byte)7))) & trails;
        // The third byte carries the end of the high surrogate's ten bits.
        // Subtract U+10000 with a borrow when the second byte is below 0x90.
        var top = (twoBack - Vector128.Create((byte)0x18)) + Vector128.LessThan(previous, Vector128.Create((byte)0x90));
        var bottom = ((previous - Vector128.Create((byte)0x90)) << 2) | ((bytes >> 4) & Vector128.Create((byte)3));
        high = Vector128.ConditionalSelect(upper, top, high);
        low = Vector128.ConditionalSelect(upper, bottom, low);
        // Pack both halves with the same order and overlap only private padding.
        uint mask = LaneMask(skip);
        var order = Vector128.Create(Unsafe.Add(ref table, mask & 255), Unsafe.Add(ref table, mask >> 8) | 0x0808080808080808UL);
        low = AdvSimd.Arm64.VectorTableLookup(low, order.AsByte());
        high = AdvSimd.Arm64.VectorTableLookup(high, order.AsByte());
        int left = AdvSimd.Arm64.AddAcross(skip.GetLower().AsSByte()).ToScalar();
        int total = AdvSimd.Arm64.AddAcross(skip.AsSByte()).ToScalar();
        AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst);
        AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)(8 + left));
        return total;
    }

    /// <summary>Consumes complete scalars while the private destination has room for an all-ASCII block.</summary>
    /// <param name="source">The entire UTF-8 payload.</param>
    /// <param name="chars">A private destination with at least sixteen units remaining.</param>
    /// <param name="read">The first unconsumed byte, with at least sixteen bytes remaining.</param>
    /// <param name="written">The length of the validated UTF-16 prefix.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void DecodeMixedArm64(ReadOnlySpan<byte> source, Span<char> chars, ref int read, ref int written)
    {
        ref byte input = ref MemoryMarshal.GetReference(source);
        ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Compaction.Retained);
        int offset = read;
        int count = written;
        var history = Vector128<byte>.Zero;
        var bad = Vector128<byte>.Zero;
        do
        {
            var bytes = Vector128.LoadUnsafe(ref input, (nuint)offset);
            count += 16 + DecodeMixedBlockArm64(bytes, history, ref bad, ref table, ref Unsafe.Add(ref output, count));
            history = bytes;
            offset += 16;
        }
        while (offset <= source.Length - 16 && count <= chars.Length - 16);
        // Leave both offsets unchanged on a miss. The strict decoder then
        // reports the original status, including a forged character count.
        if (bad != Vector128<byte>.Zero)
            return;

        // Restart the strict tail at a scalar boundary. A pending fourth
        // byte means the block already produced the high surrogate.
        int pending = history.GetElement(15) >= 0xc0 ? 1 : history.GetElement(14) >= 0xe0 ? 2 :
            history.GetElement(13) >= 0xf0 ? 3 : 0;
        read = offset - pending;
        written = pending == 3 ? count - 1 : count;
    }
}
#endif
