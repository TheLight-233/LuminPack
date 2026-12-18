#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Internal;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Checks printable ASCII and stores thirty-two bytes at a time in a private output window.</summary>
    /// <param name="value">The entire disjoint input, at least thirty-two characters.</param>
    /// <returns>Whether the complete content was committed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteNarrowArm64(scoped ReadOnlySpan<char> value)
    {
        ref short input = ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        int index = 0;
        int last = value.Length - 32;
        while (true)
        {
            if (!ShortAsciiTranscoder.TryEncodeJsonArm64(ref Unsafe.Add(ref input, index), ref Unsafe.Add(ref output, index), 16))
                return value.Length <= int.MaxValue / 3 && TryWritePairsArm64(value.Slice(index), index);
            if (index == last)
                break;
            index = Math.Min(last, index + 32);
        }
        Advance(value.Length);
        return true;
    }

#if NET9_0_OR_GREATER
    /// <summary>Writes sixteen validated three-byte sequences with one interleaved ARM64 store.</summary>
    /// <param name="input">A bounded UTF-16 source.</param>
    /// <param name="output">Private output space for three bytes per UTF-16 unit.</param>
    /// <param name="length">The complete input length.</param>
    /// <returns>The number of UTF-16 units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe int WriteTriplesArm64(ref ushort input, ref byte output, int length)
    {
        int index = 0;
        fixed (byte* destination = &output)
        {
            while (index <= length - 16)
            {
                var a = Vector128.LoadUnsafe(ref input, (nuint)index);
                var b = Vector128.LoadUnsafe(ref input, (nuint)index + 8);
                var first = a & Vector128.Create((ushort)0xf800);
                var second = b & Vector128.Create((ushort)0xf800);
                var invalid = Vector128.Equals(first, Vector128<ushort>.Zero) | Vector128.Equals(second, Vector128<ushort>.Zero) |
                    Vector128.Equals(first, Vector128.Create((ushort)0xd800)) | Vector128.Equals(second, Vector128.Create((ushort)0xd800));
                if (invalid != Vector128<ushort>.Zero)
                    break;

                var high = AdvSimd.Arm64.UnzipOdd(a.AsByte(), b.AsByte());
                var low = AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte());
                var lead = (high >> 4) | Vector128.Create((byte)0xe0);
                var middle = AdvSimd.ShiftRightLogicalNarrowingUpper(AdvSimd.ShiftRightLogicalNarrowingLower(a, 6), b, 6);
                middle = (middle & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80);
                var last = (low & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80);
                AdvSimd.Arm64.StoreVectorAndZip(destination + 3 * index, (lead, middle, last));
                index += 16;
            }
        }
        return index;
    }
#endif

    /// <summary>Encodes eight ASCII or two-byte characters per native table lookup.</summary>
    /// <param name="value">The unencoded suffix of a disjoint private write.</param>
    /// <param name="count">The length of the uncommitted ASCII prefix.</param>
    /// <returns>Whether the prefix and suffix were committed together.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWritePairsArm64(scoped ReadOnlySpan<char> value, int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        ref var table = ref MemoryMarshal.GetArrayDataReference(Utf8PairShuffle.Table);
        int room = (int)Unsafe.ByteOffset(ref Cursor, ref _end);
        int index = 0;
        while (index <= value.Length - 16 && count <= room - 32)
        {
            var first = Vector128.LoadUnsafe(ref input, (nuint)index);
            var second = Vector128.LoadUnsafe(ref input, (nuint)index + 8);
            // Saturate before looking for ASCII escapes so non-ASCII lanes never alias a quote.
            var bytes = AdvSimd.ExtractNarrowingSaturateUpper(
                AdvSimd.ExtractNarrowingSaturateLower(first), second);
            var escape = Vector128.LessThan(bytes, Vector128.Create((byte)32)) |
                Vector128.Equals(bytes, Vector128.Create(Quote)) | Vector128.Equals(bytes, Vector128.Create(Backslash));
            if (escape != Vector128<byte>.Zero)
                return false;
            if (((first | second) & Vector128.Create((ushort)0xf800)) != Vector128<ushort>.Zero)
                return TryWriteVariableArm64(value.Slice(index), count);

            count += WriteNarrowGroupArm64(ref table, ref Unsafe.Add(ref output, count), first);
            count += WriteNarrowGroupArm64(ref table, ref Unsafe.Add(ref output, count), second);
            index += 16;
        }
        if (index <= value.Length - 8 && count <= room - 16)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)index);
            var invalid = Vector128.GreaterThan(block - Vector128.Create((ushort)32), Vector128.Create((ushort)(0x7ff - 32))) |
                Vector128.Equals(block, Vector128.Create((ushort)Quote)) | Vector128.Equals(block, Vector128.Create((ushort)Backslash));
            if (invalid == Vector128<ushort>.Zero)
            {
                count += WriteNarrowGroupArm64(ref table, ref Unsafe.Add(ref output, count), block);
                index += 8;
            }
        }
        return count <= room - 3 * (value.Length - index) && TryWriteMixedUtf8(value.Slice(index), count);
    }

    /// <summary>Expands one- and two-byte scalars to pairs before packing the optional lead bytes.</summary>
    /// <param name="table">The first shuffle control.</param>
    /// <param name="output">The next sixteen writable bytes.</param>
    /// <param name="block">Eight checked, non-escaping characters below U+0800.</param>
    /// <returns>The exact number of bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteNarrowGroupArm64(ref Vector128<byte> table, ref byte output, Vector128<ushort> block)
    {
        var wide = Vector128.GreaterThan(block, Vector128.Create((ushort)127));
        var lead = (block >> 6) | Vector128.Create((ushort)0xc0);
        var tail = ((block << 8) & Vector128.Create((ushort)0x3f00)) | Vector128.Create((ushort)0x8000);
        var pairs = Vector128.ConditionalSelect(wide, lead | tail, block << 8).AsByte();
        return WritePairGroupArm64(ref table, ref output, pairs, wide);
    }

    /// <summary>Compacts eight optional lead bytes using one reduction for the mask and length.</summary>
    /// <param name="table">The first of 256 pair shuffle controls.</param>
    /// <param name="output">The next sixteen writable bytes.</param>
    /// <param name="pairs">One optional and one required output byte per character.</param>
    /// <param name="wide">All bits set for each two-byte output.</param>
    /// <returns>The exact number of bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WritePairGroupArm64(ref Vector128<byte> table, ref byte output, Vector128<byte> pairs, Vector128<ushort> wide)
    {
        // Unique powers of two cannot carry into the high byte, which counts the selected lanes.
        var weights = Vector128.Create((ushort)0x101, 0x102, 0x104, 0x108, 0x110, 0x120, 0x140, 0x180);
        int packed = AdvSimd.Arm64.AddAcross(wide & weights).ToScalar();
        var bytes = AdvSimd.Arm64.VectorTableLookup(pairs, Unsafe.Add(ref table, packed & 255));
        int extra = packed >> 8;
        bytes.GetLower().StoreUnsafe(ref output);
        bytes.GetUpper().StoreUnsafe(ref output, (nuint)extra);
        return 8 + extra;
    }

    /// <summary>Encodes changes of width in groups of eight UTF-16 units on ARM64.</summary>
    /// <param name="value">The remaining input from a private non-overlapping string window.</param>
    /// <param name="count">The length of the uncommitted prefix.</param>
    /// <returns>Whether all bytes were committed together.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteVariableArm64(scoped ReadOnlySpan<char> value, int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        ref var table = ref MemoryMarshal.GetArrayDataReference(Utf8MixedShuffle.Table);
        int room = (int)Unsafe.ByteOffset(ref Cursor, ref _end);
        int index = 0;
        // Two 16-byte stores into private room, the second at most 12 bytes after the first.
        while (index <= value.Length - 8 && count <= room - 28)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)index);
            var escape = Vector128.LessThan(block, Vector128.Create((ushort)32)) |
                Vector128.Equals(block, Vector128.Create((ushort)Quote)) |
                Vector128.Equals(block, Vector128.Create((ushort)Backslash));
            if (escape != Vector128<ushort>.Zero)
                return false;

            var wide = Vector128.GreaterThan(block, Vector128.Create((ushort)127));
            var tag = block & Vector128.Create((ushort)0xf800);
            var narrow = Vector128.Equals(tag, Vector128<ushort>.Zero);
            var surrogates = Vector128.Equals(tag, Vector128.Create((ushort)0xd800));
            var triples = ~(narrow | surrogates);
            var lead = (block >> 12) | Vector128.Create((ushort)0xe0);
            var tail = ((block >> 6) & Vector128.Create((ushort)0x3f)) | ((block << 8) & Vector128.Create((ushort)0x3f00)) |
                Vector128.Create((ushort)0x8080) | (narrow & Vector128.Create((ushort)0x40));
            tail = Vector128.ConditionalSelect(wide, tail, block << 8);
            int pending = 0;
            if (surrogates != Vector128<ushort>.Zero)
            {
                // A pair contributes two bytes per lane. Retry a trailing high surrogate
                // with the next group so no low surrogate starts a new block on its own.
                var high = Vector128.Equals(block & Vector128.Create((ushort)0xfc00), Vector128.Create((ushort)0xd800));
                var low = surrogates ^ high;
                if (AdvSimd.ExtractVector128(Vector128<ushort>.Zero, high, 7) != low)
                    break;
                var previous = AdvSimd.ExtractVector128(Vector128<ushort>.Zero, block, 7);
                var adjusted = block - Vector128.Create((ushort)(0xd800 - 0x40));
                var upper = (adjusted >> 8) | ((adjusted << 6) & Vector128.Create((ushort)0x3f00)) | Vector128.Create((ushort)0x80f0);
                tail = Vector128.ConditionalSelect(low & Vector128.Create((ushort)0x30), previous << 4, tail);
                tail = Vector128.ConditionalSelect(high, upper, tail);
                pending = -high.AsInt16().GetElement(7);
            }

            // Each lane owns two adjacent bits. The same comparisons also yield its byte count.
            var weights = Vector128.Create((ushort)1, 4, 16, 64, 256, 1024, 4096, 16384);
            int mask = AdvSimd.Arm64.AddAcross((wide & weights) | (triples & (weights << 1))).ToScalar();
            var lengths = Vector128.Create((ushort)1) - wide - triples;
            int left = AdvSimd.Arm64.AddAcross(lengths.GetLower()).ToScalar();
            int total = AdvSimd.Arm64.AddAcross(lengths).ToScalar();
            var first = AdvSimd.Arm64.ZipLow(lead, tail).AsByte();
            var second = AdvSimd.Arm64.ZipHigh(lead, tail).AsByte();
            AdvSimd.Arm64.VectorTableLookup(first, Unsafe.Add(ref table, mask & 255)).StoreUnsafe(ref output, (nuint)count);
            AdvSimd.Arm64.VectorTableLookup(second, Unsafe.Add(ref table, mask >> 8)).StoreUnsafe(ref output, (nuint)(count + left));
            index += 8 - pending;
            count += total - 2 * pending;
        }
        return count <= room - 3 * (value.Length - index) && TryWriteMixedUtf8(value.Slice(index), count);
    }
}
#endif
