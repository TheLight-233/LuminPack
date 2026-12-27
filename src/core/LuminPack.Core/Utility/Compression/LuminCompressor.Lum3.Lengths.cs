using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Utility;

public static partial class LuminCompressor
{
    private static partial class Lum3
    {
        private static class Lengths
        {
            private const int Trailer = 8;
            private const byte Escape = 15;
            internal const int Minimum = 128;

#if NET8_0_OR_GREATER
            private static class Masks
            {
                internal static readonly byte[] Gather = Build(true);
                internal static readonly byte[] Scatter = Build(false);

                // Each row maps the selected bits in a comparison mask to a dense prefix or back.
                // 0x80 is outside both shuffle tables, including after adding eight for the upper half.
                /// <summary>Precomputes byte indices for all eight-bit exception masks.</summary>
                /// <param name="gather">True for gathering and false for scattering.</param>
                /// <returns>The reusable shuffle indices.</returns>
                private static byte[] Build(bool gather)
                {
                    byte[] data = new byte[256 * 8];
                    Array.Fill(data, (byte)0x80);
                    ref byte first = ref LuminPackMarshal.GetArrayDataReference(data);
                    for (int mask = 0; mask < 256; mask++)
                    {
                        int index = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            if (((mask >> i) & 1) == 0)
                                continue;
                            At(ref first, mask * 8 + (gather ? index : i)) = (byte)(gather ? i : index);
                            index++;
                        }
                    }
                    return data;
                }
            }

            /// <summary>Gathers or scatters exceptions independently in each half of the vector.</summary>
            /// <param name="data">The sixteen bytes to permute.</param>
            /// <param name="masks">The first entry of the shuffle table.</param>
            /// <param name="bits">The exception mask for sixteen bytes.</param>
            /// <returns>The permuted exception bytes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static Vector128<byte> Permute(Vector128<byte> data, ref byte masks, uint bits)
            {
                var left = Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref masks, 8 * (int)(bits & 255)));
                var right = Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref masks, 8 * (int)(bits >> 8)));
                var indices = Vector128.Create(left, right + Vector64.Create((byte)8));
                return Vector128.Shuffle(data, indices);
            }

            /// <summary>Collects the two eight-bit escape masks and counts in a single reduction.</summary>
            /// <param name="full">An all-ones byte for each escape and zero elsewhere.</param>
            /// <param name="left">The number of escapes in the first eight lanes.</param>
            /// <param name="total">The number of escapes in all sixteen lanes.</param>
            /// <returns>Two consecutive eight-bit shuffle indices.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static uint EscapeMask(Vector128<byte> full, out int left, out int total)
            {
                if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
                {
                    // Each half sums distinct powers of two to form a mask. In parallel
                    // sum one per escape. The four result bytes are mask0, mask1, n0, n1.
                    var weights = Vector128.Create(0x8040201008040201UL).AsByte();
                    var pairs = AdvSimd.Arm64.AddPairwise(full & weights, full >> 7);
                    var fours = AdvSimd.Arm64.AddPairwise(pairs, pairs);
                    uint packed = AdvSimd.Arm64.AddPairwise(fours, fours).AsUInt32().ToScalar();
                    left = (int)(packed >> 16) & 255;
                    total = left + (int)(packed >> 24);
                    return packed & 0xFFFF;
                }
                uint bits = Vector128.ExtractMostSignificantBits(full);
                left = BitOperations.PopCount(bits & 255);
                total = BitOperations.PopCount(bits);
                return bits;
            }

#endif
            /// <summary>The scratch span holds n bytes, even when no compressed block is returned.</summary>
            /// <param name="src">The first input byte.</param>
            /// <param name="n">The number of bytes in the logical block.</param>
            /// <param name="scratch">The temporary output buffer with room for the raw bytes.</param>
            /// <returns>The encoded byte count, or zero to select a fallback.</returns>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            internal static int Pack(ReadOnlySpan<byte> src, int n, Span<byte> scratch)
            {
                if (n < Minimum || n > (1 << 18) || scratch.Length < n)
                    return 0;
                int count = n & ~15;
                ref byte input = ref MemoryMarshal.GetReference(src);
                ref byte output = ref MemoryMarshal.GetReference(scratch);
                int pos = count / 2;
#if NET8_0_OR_GREATER
                if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported))
                {
                    ref byte masks = ref LuminPackMarshal.GetArrayDataReference(Masks.Gather);
                    var max = Vector128.Create(Escape);
                    for (int i = 0; i < count; i += 16)
                    {
                        if (pos > n - 16)
                            return 0;
                        var data = Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref input, i));
                        var clamped = Vector128.Min(data, max);
                        Unsafe.WriteUnaligned(ref At(ref output, i >> 1), clamped.GetLower() | (clamped.GetUpper() << 4));
                        uint bits = EscapeMask(Vector128.Equals(clamped, max), out int left, out int total);
                        var bytes = Permute(data, ref masks, bits);
                        Unsafe.WriteUnaligned(ref At(ref output, pos), bytes.GetLower());
                        Unsafe.WriteUnaligned(ref At(ref output, pos + left), bytes.GetUpper());
                        pos += total;
                    }
                }
                else
#endif
                {
                    for (int i = 0; i < count; i += 16)
                    {
                        if (pos > n - 16)
                            return 0;
                        for (int j = 0; j < 8; j++)
                        {
                            int low = Math.Min(Escape, At(ref input, i + j));
                            int high = Math.Min(Escape, At(ref input, i + 8 + j));
                            At(ref output, (i >> 1) + j) = (byte)(low | (high << 4));
                        }
                        for (int j = 0; j < 16; j++)
                            if (At(ref input, i + j) >= Escape)
                                At(ref output, pos++) = At(ref input, i + j);
                    }
                }
                if (pos >= count - Trailer)
                    return 0;
                for (int i = count; i < n; i++)
                    At(ref output, pos++) = At(ref input, i);
                scratch.Slice(pos, Trailer).Clear();
                return pos + Trailer;
            }

            /// <summary>The final eight zeros cover both speculative exception loads, even with no exceptions.</summary>
            /// <param name="src">The first input byte.</param>
            /// <param name="dst">The first destination byte.</param>
            /// <param name="n">The number of bytes in the logical block.</param>
            /// <returns>True on success.</returns>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            internal static bool Unpack(ReadOnlySpan<byte> src, Span<byte> dst, int n)
            {
                int count = n & ~15;
                if (n < Minimum || n > (1 << 18) || src.Length >= n || src.Length < count / 2 + (n - count) + Trailer
                    || !IsZero(src.Slice(src.Length - Trailer)))
                    return false;
                ref byte input = ref MemoryMarshal.GetReference(src);
                ref byte output = ref MemoryMarshal.GetReference(dst);
                int pos = count / 2;
                int end = src.Length - Trailer - (n - count);
#if NET8_0_OR_GREATER
                if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported))
                {
                    ref byte masks = ref LuminPackMarshal.GetArrayDataReference(Masks.Scatter);
                    var max = Vector128.Create(Escape);
                    if (src.Slice(count / 2, end - pos).IndexOfAnyInRange((byte)0, (byte)14) >= 0)
                        return false;
                    for (int i = 0; i < count; i += 16)
                    {
                        var pair = Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref input, i >> 1));
                        var small = Vector128.Create(pair & max.GetLower(), pair >> 4);
                        var full = Vector128.Equals(small, max);
                        uint bits = EscapeMask(full, out int k, out int total);
                        int q = pos;
                        pos += total;
                        if (pos > end)
                            return false;
                        var bytes = Vector128.Create(Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref input, q)),
                            Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref input, q + k)));
                        var wide = Permute(bytes, ref masks, bits);
                        Unsafe.WriteUnaligned(ref At(ref output, i), Vector128.Max(wide, small));
                    }
                }
                else
#endif
                {
                    for (int i = 0; i < count; i += 16)
                    {
                        for (int j = 0; j < 16; j++)
                        {
                            int value = (At(ref input, (i >> 1) + (j & 7)) >> (j >> 3) * 4) & 15;
                            if (value == Escape)
                            {
                                if (pos == end || At(ref input, pos) < Escape)
                                    return false;
                                value = At(ref input, pos++);
                            }
                            At(ref output, i + j) = (byte)value;
                        }
                    }
                }
                if (pos != end)
                    return false;
                for (int i = count; i < n; i++)
                    At(ref output, i) = At(ref input, pos++);
                return true;
            }
        }

        /// <summary>Checks that every padding byte is zero.</summary>
        /// <param name="bytes">The complete padding range.</param>
        /// <returns>True if all padding bytes are zero.</returns>
        private static bool IsZero(ReadOnlySpan<byte> bytes)
        {
            foreach (byte value in bytes)
                if (value != 0)
                    return false;
            return true;
        }
    }
}
