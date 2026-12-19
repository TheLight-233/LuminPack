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
        int index = EncodeAsciiPrefixArm64(value, ref Current);
        if (index != value.Length)
            return value.Length <= int.MaxValue / 3 && TryWritePairsArm64(value.Slice(index), index);
        Advance(value.Length);
        return true;
    }

    /// <summary>Narrows bounded literal blocks without publishing a partial value.</summary>
    /// <param name="value">The entire input with at least 32 characters.</param>
    /// <param name="output">A private disjoint window of at least the same byte length.</param>
    /// <returns>The first unverified character, or the complete length.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int EncodeAsciiPrefixArm64(scoped ReadOnlySpan<char> value, ref byte output)
    {
        ref short input = ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(value));
        int index = 0;
        int last = value.Length - 32;
        while (true)
        {
            if (!ShortAsciiTranscoder.TryEncodeJsonArm64(ref Unsafe.Add(ref input, index), ref Unsafe.Add(ref output, index), 16))
                return index;
            if (index == last)
                return value.Length;
            index = Math.Min(last, index + 32);
        }
    }

    /// <summary>Controls for one padded store within an owned ARM64 output window.</summary>
    private static class Arm64PairShuffle
    {
        internal static readonly Vector128<byte>[] Table = Utf8Runs.PairShuffle.Create(true);
    }

    /// <summary>Encodes eight ASCII or two-byte characters per native table lookup.</summary>
    /// <param name="value">The unencoded suffix of a disjoint private write.</param>
    /// <param name="count">The length of the uncommitted ASCII prefix.</param>
    /// <returns>Whether the prefix and suffix were committed together.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWritePairsArm64(scoped ReadOnlySpan<char> value, int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        ref var table = ref MemoryMarshal.GetArrayDataReference(Arm64PairShuffle.Table);
        int room = (int)Unsafe.ByteOffset(ref Cursor, ref _end);
        int index = 0;
        while (index <= value.Length - 16 && count <= room - 32)
        {
            var first = Vector128.LoadUnsafe(ref input, (nuint)index);
            var second = Vector128.LoadUnsafe(ref input, (nuint)index + 8);
            // Build sixteen candidate pairs at once. The continuation bit keeps
            // the low bytes of non-ASCII units from aliasing quotes and controls.
            var low = AdvSimd.Arm64.UnzipEven(first.AsByte(), second.AsByte());
            var high = AdvSimd.Arm64.UnzipOdd(first.AsByte(), second.AsByte());
            var lead = AdvSimd.ShiftRightLogicalNarrowingUpper(AdvSimd.ShiftRightLogicalNarrowingLower(first, 6), second, 6);
            var wide = Vector128.GreaterThan(lead, Vector128.Create((byte)1));
            var tail = Vector128.ConditionalSelect(wide, (low & Vector128.Create((byte)63)) | Vector128.Create((byte)0x80), low);
            var escape = Vector128.LessThan(tail, Vector128.Create((byte)32)) |
                Vector128.Equals(tail, Vector128.Create(Quote)) | Vector128.Equals(tail, Vector128.Create(Backslash));
            var longer = Vector128.GreaterThan(high, Vector128.Create((byte)7));
            if ((escape | longer) != Vector128<byte>.Zero)
                return longer != Vector128<byte>.Zero && TryWriteVariableArm64(value.Slice(index), count);

            lead |= Vector128.Create((byte)0xc0);
            var left = Vector128.WidenLower(wide.AsSByte()).AsUInt16();
            var right = Vector128.WidenUpper(wide.AsSByte()).AsUInt16();
            count += Utf8Runs.WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, count), AdvSimd.Arm64.ZipLow(lead, tail), left, padded: true);
            count += Utf8Runs.WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, count), AdvSimd.Arm64.ZipHigh(lead, tail), right, padded: true);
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
        return Utf8Runs.WritePairGroupArm64(ref table, ref output, pairs, wide, padded: true);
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
        ref var table = ref MemoryMarshal.GetArrayDataReference(Utf8Runs.MixedShuffle.Table);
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

            if (!Utf8Runs.TryPackArm64(block, ref table, out var first, out var second, out int left, out int right, out int pending))
                break;
            first.StoreUnsafe(ref output, (nuint)count);
            second.StoreUnsafe(ref output, (nuint)(count + left));
            index += 8 - pending;
            count += left + right - 2 * pending;
        }
        return count <= room - 3 * (value.Length - index) && TryWriteMixedUtf8(value.Slice(index), count);
    }
}
#endif
