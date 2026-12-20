#if NET8_0_OR_GREATER
using LuminPack.Internal;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Validates UTF-8 and decodes literal text in the same pass as the closing quote search.</summary>
    /// <param name="source">At least sixteen bytes following the opening quote.</param>
    /// <param name="length">Checked byte count through the closing quote.</param>
    /// <returns>A decoded literal, or null to resume the regular reader.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? TryReadMixedArm64(ReadOnlySpan<byte> source, out int length)
    {
        Span<char> chars = stackalloc char[Utf8LocalChars];
        int count = DecodeMixedLiteral(source, chars, out length);
        return count < 0 ? null : count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
    }

    /// <summary>Validates and decodes into a private buffer, reporting only completed strings.</summary>
    /// <param name="source">At least sixteen bytes after the opening quote.</param>
    /// <param name="chars">Private scratch, at least sixteen code units.</param>
    /// <param name="length">Bytes through the closing quote, or zero.</param>
    /// <returns>Character count or minus one for a retry in the full reader.</returns>
    private static int DecodeMixedLiteral(ReadOnlySpan<byte> source, Span<char> chars, out int length)
    {
        length = 0;
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Utf8Runs.Compaction.Retained);
        var history = Vector128<byte>.Zero;
        var bad = Vector128<byte>.Zero;
        int index = 0;
        int count = 0;
        if (source[0] >= 0xf0 && source[4] >= 0xf0)
        {
            count = Utf8Runs.DecodeSupplementary(source, chars.Slice(0, chars.Length - 8));
            index = 2 * count;
        }

        var lanes = Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        while (index < source.Length && count <= chars.Length - 16 && index < 3 * chars.Length)
        {
            int remaining = source.Length - index;
            // The last short group uses a load ending exactly at the input boundary.
            // TBL supplies zero for the unused lanes, which cannot end a valid string.
            var bytes = remaining >= 16 ? Vector128.LoadUnsafe(ref src, (nuint)index) :
                AdvSimd.Arm64.VectorTableLookup(Vector128.LoadUnsafe(ref src, (nuint)(source.Length - 16)),
                    lanes + Vector128.Create((byte)(16 - remaining)));
            var stops = Vector128.LessThan(bytes, Vector128.Create((byte)32)) |
                Vector128.Equals(bytes, Vector128.Create((byte)'"')) | Vector128.Equals(bytes, Vector128.Create((byte)'\\'));
            ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stops.AsUInt16(), 4).AsUInt64().ToScalar();
            int consumed = 16;
            if (flags != 0)
            {
                consumed = BitOperations.TrailingZeroCount(flags) >> 2;
                if (consumed >= remaining || Unsafe.Add(ref src, index + consumed) != '"')
                    return -1;
                bytes &= Vector128.LessThan(lanes, Vector128.Create((byte)consumed));
            }
            count += consumed + Utf8Runs.DecodeMixedBlockArm64(bytes, history, ref bad, ref table, ref Unsafe.Add(ref dst, count));
            index += consumed;
            if (consumed != 16)
            {
                if (bad != Vector128<byte>.Zero)
                    return -1;
                length = index + 1;
                return count;
            }
            history = bytes;
        }
        return -1;
    }
}
#endif
