#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace LuminPack.Internal;

internal static partial class Utf8Runs
{
    /// <summary>Encodes complete groups into a disjoint bounded destination before the strict or streaming tail.</summary>
    /// <param name="text">Source units.</param><param name="output">Writable bytes.</param>
    /// <param name="bytes">Number of encoded bytes.</param><returns>Number of consumed characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int EncodePrefix(ReadOnlySpan<char> text, Span<byte> output, out int bytes)
    {
        bytes = 0;
        if (!Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian || text.Length < 8 || output.Length < 16)
            return 0;
        ref byte target = ref MemoryMarshal.GetReference(output);
        int count = 0;
        if (text[0] >= 128)
        {
            var units = text.Slice(0, Math.Min(text.Length, output.Length / 2));
            if (text[0] < 0x800)
                count = EncodePairs(units, ref target);
            else if (text[0] >= 0xd800 && text[0] < 0xdc00)
                count = EncodeSupplementary(units, ref target);
            else if (Simd128.CanShuffle && output.Length >= 24)
                count = EncodeTriples(text.Slice(0, Math.Min(text.Length, output.Length / 3)), ref target);
            bytes = count * (text[0] >= 0x800 && (text[0] < 0xd800 || text[0] >= 0xdc00) ? 3 : 2);
        }
        if (AdvSimd.Arm64.IsSupported && text.Length <= output.Length / 3 && text.Length - count >= 8)
        {
            if (text.Length - count >= 16 && text[count] < 0x800)
            {
                count += EncodeShortWidthsArm64(text.Slice(count), ref Unsafe.Add(ref target, bytes), out int narrow);
                bytes += narrow;
            }
            if (text.Length - count >= 8)
                EncodeMixedArm64(text, ref target, ref count, ref bytes);
        }
        return count;
    }

    /// <summary>Decodes complete groups, reserving temporary mixed-width writes for unpublished strings.</summary>
    /// <param name="input">Complete input bytes.</param><param name="output">Disjoint character window.</param>
    /// <param name="privateOutput">Whether strict final decoding verifies the exact length before publication.</param>
    /// <param name="bytes">Consumed byte count.</param><returns>Produced UTF-16 units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DecodePrefix(ReadOnlySpan<byte> input, Span<char> output, bool privateOutput, out int bytes)
    {
        bytes = 0;
        if (!Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian || input.Length < 16 || output.Length < 8)
            return 0;
        int count = 0;
        if (input[0] >= 0xc2)
        {
            if (input[0] < 0xe0)
                count = DecodePairs(input, output.Slice(0, Math.Min(output.Length, input.Length / 2)));
            else if (input[0] >= 0xf0)
                count = DecodeSupplementary(input, output);
            else if (Simd128.CanShuffle && input.Length >= 24)
            {
#if NET9_0_OR_GREATER
                if (privateOutput && AdvSimd.Arm64.IsSupported && output.Length >= 16 && input.Length >= 48)
                    count = DecodeTriplesArm64(input, output);
                else
#endif
                    count = DecodeTriples(input, output);
            }
            bytes = count * (input[0] >= 0xe0 && input[0] < 0xf0 ? 3 : 2);
        }
        if (privateOutput && AdvSimd.Arm64.IsSupported && input.Length - bytes >= 32 &&
            output.Length - count >= 16 && input.Length > output.Length)
        {
            if (input[bytes] < 0xe0)
                DecodeShortWidthsArm64(input, output, ref bytes, ref count);
            if (input.Length - bytes >= 16 && output.Length - count >= 16)
                DecodeMixedArm64(input, output, ref bytes, ref count);
        }
        return count;
    }

    /// <summary>Compares an exact triple-width record or complete supplementary groups before the regular tail.</summary>
    /// <param name="bytes">Input bytes.</param><param name="text">Candidate units.</param>
    /// <returns>Matched units, zero for no groups or minus one on mismatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int MatchPrefix(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text)
    {
#if NET9_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && text.Length >= 16 && bytes.Length == text.Length * 3L)
            return MatchesTriplesArm64(bytes, text) ? text.Length : -1;
#endif
        return Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && text.Length >= 8 &&
            bytes.Length == 2L * text.Length && bytes[0] >= 0xf0 ? MatchSupplementaryPrefix(bytes, text) : 0;
    }
}
#endif
