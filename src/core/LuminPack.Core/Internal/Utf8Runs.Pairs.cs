#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace LuminPack.Internal;

internal static partial class Utf8Runs
{
    /// <summary>Writes eight validated two-byte UTF-8 sequences per register.</summary>
    /// <param name="value">The source text.</param>
    /// <param name="output">A disjoint window with two writable bytes per input unit.</param>
    /// <returns>The number of UTF-16 units encoded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int EncodePairs(ReadOnlySpan<char> value, ref byte output)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        int index = 0;
        while (index <= value.Length - 8)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)index);
            if (Vector128.GreaterThanAny(block - Vector128.Create((ushort)0x80), Vector128.Create((ushort)0x77f)))
                break;
            var encoded = (block >> 6) | ((block & Vector128.Create((ushort)63)) << 8) | Vector128.Create((ushort)0x80c0);
            encoded.AsByte().StoreUnsafe(ref output, (nuint)(2 * index));
            index += 8;
        }
        return index;
    }

    /// <summary>Checks both tags and the minimum scalar before widening each pair.</summary>
    /// <param name="bytes">An exact payload with two bytes per destination unit.</param>
    /// <param name="chars">The private destination.</param>
    /// <returns>The number of validated UTF-16 units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DecodePairs(ReadOnlySpan<byte> bytes, Span<char> chars)
    {
        ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref byte input = ref MemoryMarshal.GetReference(bytes);
        int count = 0;
        int last = chars.Length - 8;
        while (count <= last)
        {
            var raw = Vector128.LoadUnsafe(ref input, (nuint)(2 * count)).AsUInt16();
            var value = ((raw & Vector128.Create((ushort)31)) << 6) | ((raw >> 8) & Vector128.Create((ushort)63));
            var invalid = ((raw & Vector128.Create((ushort)0xc0e0)) ^ Vector128.Create((ushort)0x80c0)) |
                Vector128.LessThan(value, Vector128.Create((ushort)128));
            if (invalid != Vector128<ushort>.Zero)
                break;
            value.StoreUnsafe(ref output, (nuint)count);
            if (count == last)
                return chars.Length;
            count = Math.Min(count + 8, last);
        }
        return count;
    }

    /// <summary>Holds the shuffle masks for groups of eight one- or two-byte sequences.</summary>
    internal static class PairShuffle
    {
        internal static readonly Vector128<byte>[] Table = Create(false);

        /// <summary>Builds contiguous or overlapping shuffle masks for eight one- or two-byte characters.</summary>
        /// <param name="contiguous">Whether private room allows one padded store.</param>
        /// <returns>One shuffle per mask of two-byte output sequences.</returns>
        internal static Vector128<byte>[] Create(bool contiguous)
        {
            var result = new Vector128<byte>[256];
            Span<byte> indices = stackalloc byte[16];
            for (int mask = 0; mask < result.Length; mask++)
            {
                int n = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    // The mask selects the optional first byte of each pair.
                    if ((mask & (1 << bit)) != 0)
                        indices[n++] = (byte)(2 * bit);
                    indices[n++] = (byte)(2 * bit + 1);
                }
                if (contiguous)
                {
                    indices.Slice(n).Fill(0x80);
                    result[mask] = Vector128.LoadUnsafe(ref indices[0]);
                }
                else
                    result[mask] = Vector128.Create(Vector64.LoadUnsafe(ref indices[0]), Vector64.LoadUnsafe(ref indices[n - 8]));
            }
            return result;
        }
    }

    /// <summary>Compacts eight optional lead bytes using one reduction for the mask and length.</summary>
    /// <param name="table">The first of 256 pair shuffle controls.</param>
    /// <param name="output">The next sixteen writable bytes.</param>
    /// <param name="pairs">One optional and one required output byte per character.</param>
    /// <param name="wide">All bits set for each two-byte output.</param>
    /// <param name="padded">Whether the table stores consecutive indices and the full private window is writable.</param>
    /// <returns>The exact number of bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WritePairGroupArm64(ref Vector128<byte> table, ref byte output, Vector128<byte> pairs, Vector128<ushort> wide, bool padded = false)
    {
        // Unique powers of two cannot carry into the high byte, which counts the selected lanes.
        var weights = Vector128.Create((ushort)0x101, 0x102, 0x104, 0x108, 0x110, 0x120, 0x140, 0x180);
        int packed = AdvSimd.Arm64.AddAcross(wide & weights).ToScalar();
        var bytes = AdvSimd.Arm64.VectorTableLookup(pairs, Unsafe.Add(ref table, packed & 255));
        int extra = packed >> 8;
        if (padded)
            bytes.StoreUnsafe(ref output);
        else
        {
            bytes.GetLower().StoreUnsafe(ref output);
            bytes.GetUpper().StoreUnsafe(ref output, (nuint)extra);
        }
        return 8 + extra;
    }

    /// <summary>Encodes ASCII and two-byte groups without JSON escape checks.</summary>
    /// <param name="value">The source string.</param>
    /// <param name="output">A disjoint window with two writable bytes per input unit.</param>
    /// <param name="count">The number of bytes written.</param>
    /// <returns>The number of source units encoded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int EncodeShortWidthsArm64(ReadOnlySpan<char> value, ref byte output, out int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        int index = 0;
        int written = 0;
        ref var table = ref MemoryMarshal.GetArrayDataReference(PairShuffle.Table);
        while (index <= value.Length - 16)
        {
            var a = Vector128.LoadUnsafe(ref input, (nuint)index);
            var b = Vector128.LoadUnsafe(ref input, (nuint)index + 8);
            var low = AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte());
            var both = a | b;
            if ((both & Vector128.Create((ushort)0xff80)) == Vector128<ushort>.Zero)
            {
                low.StoreUnsafe(ref output, (nuint)written);
                written += 16;
            }
            else
            {
                if ((both & Vector128.Create((ushort)0xf800)) != Vector128<ushort>.Zero)
                    break;
                var lead = AdvSimd.ShiftRightLogicalNarrowingUpper(AdvSimd.ShiftRightLogicalNarrowingLower(a, 6), b, 6);
                var wide = Vector128.GreaterThan(lead, Vector128.Create((byte)1));
                var tail = Vector128.ConditionalSelect(wide, (low & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80), low);
                lead |= Vector128.Create((byte)0xc0);
                written += WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, written), AdvSimd.Arm64.ZipLow(lead, tail), Vector128.WidenLower(wide.AsSByte()).AsUInt16());
                written += WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, written), AdvSimd.Arm64.ZipHigh(lead, tail), Vector128.WidenUpper(wide.AsSByte()).AsUInt16());
            }
            index += 16;
        }
        count = written;
        return index;
    }

    /// <summary>Decodes mixed one- and two-byte sequences using the short escape compaction masks.</summary>
    /// <param name="source">A complete token.</param>
    /// <param name="chars">The private destination. Each iteration requires space for sixteen units.</param>
    /// <param name="read">The first unread byte.</param>
    /// <param name="written">The number of complete UTF-16 units.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void DecodeShortWidthsArm64(ReadOnlySpan<byte> source, Span<char> chars, ref int read, ref int written)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Compaction.Retained);
        while (read <= source.Length - 16 && written <= chars.Length - 16)
        {
            var bytes = Vector128.LoadUnsafe(ref src, (nuint)read);
            var leaders = Vector128.GreaterThanOrEqual(bytes, Vector128.Create((byte)0xc0));
            var trails = Vector128.Equals(bytes & Vector128.Create((byte)0xc0), Vector128.Create((byte)0x80));
            // Only C2..DF may lead a pair. A continuation must follow exactly one lead.
            var invalid = Vector128.GreaterThan(bytes, Vector128.Create((byte)0xdf)) |
                Vector128.Equals(bytes & Vector128.Create((byte)0xfe), Vector128.Create((byte)0xc0));
            var expected = AdvSimd.ExtractVector128(Vector128<byte>.Zero, leaders, 15);
            if ((invalid | (expected ^ trails)) != Vector128<byte>.Zero)
                break;

            var previous = AdvSimd.ExtractVector128(Vector128<byte>.Zero, bytes, 15);
            var low = Vector128.ConditionalSelect(trails, (bytes & Vector128.Create((byte)63)) | (previous << 6), bytes);
            var high = (previous >> 2) & trails & Vector128.Create((byte)7);
            uint mask = LaneMask(leaders);
            var order = Vector128.Create(Unsafe.Add(ref table, mask & 255), Unsafe.Add(ref table, mask >> 8) | 0x0808080808080808UL);
            low = AdvSimd.Arm64.VectorTableLookup(low, order.AsByte());
            high = AdvSimd.Arm64.VectorTableLookup(high, order.AsByte());
            // The loop checks room for both stores, including any private padding.
            // Sum the -1 flags directly. Retry a lead in lane 15 with its continuation.
            int left = AdvSimd.Arm64.AddAcross(leaders.GetLower().AsSByte()).ToScalar();
            int total = AdvSimd.Arm64.AddAcross(leaders.AsSByte()).ToScalar();
            AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)written);
            AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)(written + 8 + left));
            written += 16 + total;
            read += 16 + leaders.AsSByte().GetElement(15);
        }
    }
}
#endif
