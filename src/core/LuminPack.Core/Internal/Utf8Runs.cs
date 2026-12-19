#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace LuminPack.Internal;

/// <summary>Bounded UTF-8 runs shared by binary records and JSON literals.</summary>
/// <remarks>
/// SSSE3 shuffles and ARM64 table lookups act on 128-bit lanes. AVX2 packs two independent lanes.
/// ARM64 LD3 and ST3 work on three byte vectors at once. Each caller checks its instruction set,
/// supplies disjoint windows and retains the scalar or platform decoder at the first unmatched group.
/// </remarks>
internal static partial class Utf8Runs
{
    /// <summary>Widens an ASCII run in full groups, ending the last load at the exact payload boundary.</summary>
    /// <param name="first">The checked input bytes.</param>
    /// <param name="output">An unpublished string with one slot per input byte.</param>
    /// <param name="length">At least sixteen bytes.</param>
    /// <param name="validate">Whether the caller still needs to check for non-ASCII bytes.</param>
    /// <returns>Whether the entire run was widened.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool WidenAscii(ref byte first, ref ushort output, int length, bool validate)
    {
        int last = length - 16;
        int start = 0;
        while (true)
        {
            var block = Vector128.LoadUnsafe(ref first, (nuint)start);
            if (validate && (block & Vector128.Create((byte)0x80)) != Vector128<byte>.Zero)
                return false;
            Vector128.WidenLower(block).StoreUnsafe(ref output, (nuint)start);
            Vector128.WidenUpper(block).StoreUnsafe(ref output, (nuint)start + 8);
            if (start == last)
                return true;
            start = Math.Min(start + 16, last);
        }
    }

    /// <summary>Validates and decodes three-byte UTF-8 sequences in groups of eight.</summary>
    /// <param name="source">A bounded input window.</param>
    /// <param name="chars">The available UTF-16 destination.</param>
    /// <returns>The number of UTF-16 code units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DecodeTriples(ReadOnlySpan<byte> source, Span<char> chars)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        int limit = Math.Min(source.Length / 3, chars.Length);
        if (limit < 8)
            return 0;
        int written = 0;
        const byte X = 0x80; // A shuffle lane that contributes zero.
        // As in yyjson's read_str_opt, stay in one sequence width until the first miss.
        // The two overlapping loads cover exactly 24 bytes. Put one leading byte and a pair of
        // continuations in each word, then combine their 4, 6 and 6 payload bits.
        do
        {
            // A short tail reuses the end of the preceding complete group.
            // Only a fully checked group may overwrite any previously decoded units.
            int offset = Math.Min(written, limit - 8);
            int position = 3 * offset;
            var a = Vector128.LoadUnsafe(ref src, (nuint)position);
            var b = Vector128.LoadUnsafe(ref src, (nuint)position + 8);
            Vector128<byte> lead;
            Vector128<byte> tail;
            Vector128<ushort> payload;
            if (AdvSimd.Arm64.IsSupported)
            {
                // TBL can address both registers at once. The second register starts at byte eight.
                lead = AdvSimd.Arm64.VectorTableLookup((a, b),
                    Vector128.Create((byte)0, X, 3, X, 6, X, 9, X, 20, X, 23, X, 26, X, 29, X));
                tail = AdvSimd.Arm64.VectorTableLookup((a, b),
                    Vector128.Create((byte)1, 2, 4, 5, 7, 8, 10, 11, 21, 22, 24, 25, 27, 28, 30, 31));
                var pair = tail.AsUInt16() & Vector128.Create((ushort)0x3f3f);
                payload = ((pair << 6) & Vector128.Create((ushort)0x0fc0)) | (pair >> 8);
            }
            else
            {
                lead = Ssse3.Shuffle(a, Vector128.Create((byte)0, X, 3, X, 6, X, 9, X, X, X, X, X, X, X, X, X)) |
                    Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 4, X, 7, X, 10, X, 13, X));
                tail = Ssse3.Shuffle(a, Vector128.Create((byte)1, 2, 4, 5, 7, 8, 10, 11, X, X, X, X, X, X, X, X)) |
                    Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 5, 6, 8, 9, 11, 12, 14, 15));
                payload = Ssse3.MultiplyAddAdjacent(tail & Vector128.Create((byte)0x3f),
                    Vector128.Create((ushort)0x0140).AsSByte()).AsUInt16();
            }
            var values = (lead.AsUInt16() << 12) | payload;
            var tag = values & Vector128.Create((ushort)0xf800);
            // Require 1110xxxx 10xxxxxx 10xxxxxx, rejecting overlong values and UTF-16 surrogates.
            var invalid = ((lead.AsUInt16() & Vector128.Create((ushort)0xf0)) ^ Vector128.Create((ushort)0xe0)) |
                ((tail.AsUInt16() & Vector128.Create((ushort)0xc0c0)) ^ Vector128.Create((ushort)0x8080)) |
                Vector128.Equals(tag, Vector128<ushort>.Zero) | Vector128.Equals(tag, Vector128.Create((ushort)0xd800));
            if (invalid != Vector128<ushort>.Zero)
                break;
            values.StoreUnsafe(ref dst, (nuint)offset);
            written = offset + 8;
        } while (written < limit);
        return written;
    }

#if NET9_0_OR_GREATER
    /// <summary>Splits sixteen UTF-16 units into three UTF-8 byte vectors after checking their widths.</summary>
    /// <param name="input">The start of the UTF-16 source.</param>
    /// <param name="offset">A position with at least sixteen available units.</param>
    /// <param name="lead">The initial bytes.</param>
    /// <param name="middle">The first continuation bytes.</param>
    /// <param name="last">The final continuation bytes.</param>
    /// <returns>Whether all units are non-surrogate scalars of at least U+0800.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryCreateTriplesArm64(ref ushort input, int offset, out Vector128<byte> lead,
        out Vector128<byte> middle, out Vector128<byte> last)
    {
        var a = Vector128.LoadUnsafe(ref input, (nuint)offset);
        var b = Vector128.LoadUnsafe(ref input, (nuint)offset + 8);
        var first = a & Vector128.Create((ushort)0xf800);
        var second = b & Vector128.Create((ushort)0xf800);
        var invalid = Vector128.Equals(first, Vector128<ushort>.Zero) | Vector128.Equals(second, Vector128<ushort>.Zero) |
            Vector128.Equals(first, Vector128.Create((ushort)0xd800)) | Vector128.Equals(second, Vector128.Create((ushort)0xd800));
        if (invalid != Vector128<ushort>.Zero)
        {
            lead = middle = last = default;
            return false;
        }

        var high = AdvSimd.Arm64.UnzipOdd(a.AsByte(), b.AsByte());
        var low = AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte());
        lead = (high >> 4) | Vector128.Create((byte)0xe0);
        middle = AdvSimd.ShiftRightLogicalNarrowingUpper(AdvSimd.ShiftRightLogicalNarrowingLower(a, 6), b, 6);
        middle = (middle & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80);
        last = (low & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80);
        return true;
    }

    /// <summary>Checks an exact three-byte-per-unit payload without materializing its canonical bytes.</summary>
    /// <param name="bytes">A payload of exactly three bytes per input unit.</param>
    /// <param name="text">At least sixteen UTF-16 units.</param>
    /// <returns>Whether all units have the expected width and every byte matches.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static unsafe bool MatchesTriplesArm64(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text)
    {
        // Three bytes is the maximum per UTF-16 unit. No shorter sequence or
        // surrogate pair can match this length, even if the other units are triples.
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(text));
        int index = 0;
        fixed (byte* source = bytes)
        {
            while (index < text.Length)
            {
                int offset = Math.Min(index, text.Length - 16);
                if (!TryCreateTriplesArm64(ref input, offset, out var lead, out var middle, out var last))
                    return false;
                var (x, y, z) = AdvSimd.Arm64.Load3xVector128AndUnzip(source + 3 * offset);
                if (((lead ^ x) | (middle ^ y) | (last ^ z)) != Vector128<byte>.Zero)
                    return false;
                index = offset + 16;
            }
        }
        return true;
    }

    /// <summary>Writes sixteen validated three-byte sequences with one interleaved ARM64 store.</summary>
    /// <param name="input">A bounded UTF-16 source.</param>
    /// <param name="output">Private output space for three bytes per UTF-16 unit.</param>
    /// <param name="length">The complete input length, at least sixteen code units.</param>
    /// <returns>The number of UTF-16 units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe int WriteTriplesArm64(ref ushort input, ref byte output, int length)
    {
        int index = 0;
        fixed (byte* destination = &output)
        {
            while (index < length)
            {
                // In a short tail, re-encode the final full vector. Any overlap
                // contains identical triples and stays inside the checked window.
                int offset = Math.Min(index, length - 16);
                if (!TryCreateTriplesArm64(ref input, offset, out var lead, out var middle, out var last))
                    break;
                AdvSimd.Arm64.StoreVectorAndZip(destination + 3 * offset, (lead, middle, last));
                index = offset + 16;
            }
        }
        return index;
    }
#endif

    /// <summary>Encodes complete groups of three-byte UTF-8 scalars up to the first mixed group.</summary>
    /// <param name="value">The source characters.</param>
    /// <param name="output">A disjoint window with three writable bytes per source character.</param>
    /// <returns>The count of encoded UTF-16 code units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int EncodeTriples(ReadOnlySpan<char> value, ref byte output)
    {
        int index = 0;
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));

#if NET9_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && value.Length >= 16)
        {
            index = WriteTriplesArm64(ref input, ref output, value.Length);
            if (index == value.Length)
                return index;
        }
#endif
        // Each lane produces 24 bytes. Store [0, 16) and [8, 24) with identical
        // overlap. A high shuffle bit contributes zero for the other vector.
        const byte X = 0x80;
        var leadStart = Vector128.Create((byte)0, X, X, 2, X, X, 4, X, X, 6, X, X, 8, X, X, 10);
        var tailStart = Vector128.Create(X, 0, 1, X, 2, 3, X, 4, 5, X, 6, 7, X, 8, 9, X);
        var leadEnd = Vector128.Create(X, 6, X, X, 8, X, X, 10, X, X, 12, X, X, 14, X, X);
        var tailEnd = Vector128.Create((byte)5, X, 6, 7, X, 8, 9, X, 10, 11, X, 12, 13, X, 14, 15);

        while (Avx2.IsSupported && index <= value.Length - 16)
        {
            var block = Vector256.LoadUnsafe(ref input, (nuint)index);
            var tag = block & Vector256.Create((ushort)0xf800);
            if ((Vector256.Equals(tag, Vector256<ushort>.Zero) |
                Vector256.Equals(tag, Vector256.Create((ushort)0xd800))) != Vector256<ushort>.Zero)
                break;

            var lead = ((block >> 12) | Vector256.Create((ushort)0xe0)).AsByte();
            var tail = (((block >> 6) & Vector256.Create((ushort)0x003f)) | ((block << 8) & Vector256.Create((ushort)0x3f00)) |
                Vector256.Create((ushort)0x8080)).AsByte();
            var start = Avx2.Shuffle(lead, Vector256.Create(leadStart, leadStart)) |
                Avx2.Shuffle(tail, Vector256.Create(tailStart, tailStart));
            var end = Avx2.Shuffle(lead, Vector256.Create(leadEnd, leadEnd)) |
                Avx2.Shuffle(tail, Vector256.Create(tailEnd, tailEnd));
            int count = 3 * index;
            start.GetLower().StoreUnsafe(ref output, (nuint)count);
            end.GetLower().StoreUnsafe(ref output, (nuint)count + 8);
            start.GetUpper().StoreUnsafe(ref output, (nuint)count + 24);
            end.GetUpper().StoreUnsafe(ref output, (nuint)count + 32);
            index += 16;
        }

        while (value.Length >= 8 && index < value.Length)
        {
            int offset = Math.Min(index, value.Length - 8);
            var block = Vector128.LoadUnsafe(ref input, (nuint)offset);
            var tag = block & Vector128.Create((ushort)0xf800);
            if ((Vector128.Equals(tag, Vector128<ushort>.Zero) |
                Vector128.Equals(tag, Vector128.Create((ushort)0xd800))) != Vector128<ushort>.Zero)
                break;

            var lead = ((block >> 12) | Vector128.Create((ushort)0xe0)).AsByte();
            var tail = (((block >> 6) & Vector128.Create((ushort)0x003f)) | ((block << 8) & Vector128.Create((ushort)0x3f00)) |
                Vector128.Create((ushort)0x8080)).AsByte();
            // ARM64 looks up the lead bytes and continuation pairs in two consecutive registers.
            var start = AdvSimd.Arm64.IsSupported
                ? AdvSimd.Arm64.VectorTableLookup((lead, tail), Vector128.Create((byte)0, 16, 17, 2, 18, 19, 4, 20, 21, 6, 22, 23, 8, 24, 25, 10))
                : Vector128.Shuffle(lead, leadStart) | Vector128.Shuffle(tail, tailStart);
            var end = AdvSimd.Arm64.IsSupported
                ? AdvSimd.Arm64.VectorTableLookup((lead, tail), Vector128.Create((byte)21, 6, 22, 23, 8, 24, 25, 10, 26, 27, 12, 28, 29, 14, 30, 31))
                : Vector128.Shuffle(lead, leadEnd) | Vector128.Shuffle(tail, tailEnd);
            start.StoreUnsafe(ref output, (nuint)(3 * offset));
            end.StoreUnsafe(ref output, (nuint)(3 * offset) + 8);
            index = offset + 8;
        }
        return index;
    }

#if NET9_0_OR_GREATER
    /// <summary>Validates and widens complete triples, stopping at the exact lane of the first miss.</summary>
    /// <param name="source">At least 48 readable bytes.</param>
    /// <param name="chars">A private destination with at least sixteen characters. Discard lanes after the returned prefix.</param>
    /// <returns>The number of validated characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe int DecodeTriplesArm64(ReadOnlySpan<byte> source, Span<char> chars)
    {
        int last = Math.Min(source.Length / 3, chars.Length) - 16;
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        int count = 0;
        fixed (byte* input = source)
        {
            do
            {
                // LD3 separates sixteen sequences. Any non-triple interrupts the run.
                var (lead, middle, end) = AdvSimd.Arm64.Load3xVector128AndUnzip(input + count * 3);
                var high = (lead << 4) | ((middle >> 2) & Vector128.Create((byte)15));
                var low = (middle << 6) | (end & Vector128.Create((byte)63));
                var tag = high & Vector128.Create((byte)0xf8);
                var invalid = ((lead & Vector128.Create((byte)0xf0)) ^ Vector128.Create((byte)0xe0)) |
                    (((middle ^ Vector128.Create((byte)0x80)) | (end ^ Vector128.Create((byte)0x80))) & Vector128.Create((byte)0xc0)) |
                    Vector128.Equals(tag, Vector128<byte>.Zero) | Vector128.Equals(tag, Vector128.Create((byte)0xd8));
                AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)count);
                AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)count + 8);
                // Normalize to full lanes before narrowing. Only the validated prefix
                // can escape the private buffer, even when another token shares this load.
                var stop = ~Vector128.Equals(invalid, Vector128<byte>.Zero);
                ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar();
                if (flags != 0)
                {
                    count += BitOperations.TrailingZeroCount(flags) >> 2;
                    break;
                }
                if (count == last)
                    return count + 16;
                count = Math.Min(count + 16, last);
            } while (true);
        }

        return count;
    }
#endif

    /// <summary>Expands four supplementary scalars at a time into pairs of UTF-16 code units.</summary>
    /// <param name="source">At least sixteen readable bytes.</param>
    /// <param name="chars">At least eight available code units.</param>
    /// <returns>The number of UTF-16 code units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DecodeSupplementary(ReadOnlySpan<byte> source, Span<char> chars)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        int index = 0;
        int count = 0;
        // One little-endian word per supplementary scalar. Validate the byte
        // domains before removing the 0x10000 bias and forming surrogate pairs.
        do
        {
            var raw = Vector128.LoadUnsafe(ref src, (nuint)index).AsUInt32();
            if ((raw & Vector128.Create(0xc0c0c0f8u)) != Vector128.Create(0x808080f0u))
                break;
            var scalar = ((raw & Vector128.Create(7u)) << 18) | ((raw & Vector128.Create(0x3f00u)) << 4) |
                ((raw >> 10) & Vector128.Create(0xfc0u)) | ((raw >> 24) & Vector128.Create(63u));
            var payload = scalar - Vector128.Create(0x10000u);
            if (Vector128.GreaterThanAny(payload, Vector128.Create(0xfffffu)))
                break;
            var pairs = Vector128.Create(0xdc00d800u) | (payload >> 10) | ((payload & Vector128.Create(0x3ffu)) << 16);
            pairs.AsUInt16().StoreUnsafe(ref dst, (nuint)count);
            index += 16;
            count += 8;
        } while (index <= source.Length - 16 && count <= chars.Length - 8);
        return count;
    }

    /// <summary>Encodes the four validated pairs including the U+10000 offset.</summary>
    /// <param name="pairs">Four little-endian high and low surrogate pairs.</param>
    /// <returns>Four words containing the canonical UTF-8 sequences.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> PackSupplementary(Vector128<uint> pairs)
    {
        var high = (pairs & Vector128.Create(0x3ffu)) + Vector128.Create(0x40u);
        return Vector128.Create(0x808080f0u) | (high >> 8) | ((high << 6) & Vector128.Create(0x3f00u)) |
            ((high << 20) & Vector128.Create(0x300000u)) | ((pairs >> 6) & Vector128.Create(0xf0000u)) |
            ((pairs << 8) & Vector128.Create(0x3f000000u));
    }

    /// <summary>Checks the canonical bytes of consecutive supplementary scalars.</summary>
    /// <param name="bytes">A payload with twice as many bytes as the text has units.</param>
    /// <param name="text">The existing text.</param>
    /// <returns>The length of the matched UTF-16 prefix, or -1 for a definite mismatch.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int MatchSupplementaryPrefix(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(text));
        ref byte source = ref MemoryMarshal.GetReference(bytes);
        int index = 0;
        int end = (text.Length & ~1) - 8;
        while (index <= end)
        {
            var pairs = Vector128.LoadUnsafe(ref input, (nuint)index).AsUInt32();
            if ((pairs & Vector128.Create(0xfc00fc00u)) != Vector128.Create(0xdc00d800u))
                return index;
            if (PackSupplementary(pairs) != Vector128.LoadUnsafe(ref source, (nuint)(2 * index)).AsUInt32())
                return -1;
            if (index == end)
                return index + 8;
            index = Math.Min(index + 8, end);
        }
        return index;
    }

    /// <summary>Validates pairs of UTF-16 code units before forming four-byte UTF-8 sequences.</summary>
    /// <param name="value">A bounded UTF-16 source.</param>
    /// <param name="output">A disjoint destination with two writable bytes per code unit.</param>
    /// <returns>The number of UTF-16 code units encoded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int EncodeSupplementary(ReadOnlySpan<char> value, ref byte output)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        int index = 0;
        while (index <= value.Length - 8)
        {
            var pairs = Vector128.LoadUnsafe(ref input, (nuint)index).AsUInt32();
            if ((pairs & Vector128.Create(0xfc00fc00u)) != Vector128.Create(0xdc00d800u))
                break;
            var raw = PackSupplementary(pairs);
            raw.AsByte().StoreUnsafe(ref output, 2 * (nuint)index);
            index += 8;
        }
        return index;
    }
}
#endif
