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
                    for (int mask = 0; mask < 256; mask++)
                    {
                        int index = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            if (((mask >> i) & 1) == 0)
                                continue;
                            data[mask * 8 + (gather ? index : i)] = (byte)(gather ? i : index);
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
                if (AdvSimd.Arm64.IsSupported)
                    return Vector128.Create(Vector64.Shuffle(data.GetLower(), left), Vector64.Shuffle(data.GetUpper(), right));
                var indices = Vector128.Create(left, right + Vector64.Create((byte)8));
                return Vector128.Shuffle(data, indices);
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
                Span<byte> dst = scratch;
                int pos = count / 2;
#if NET8_0_OR_GREATER
                if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported))
                {
                    var max = Vector128.Create(Escape);
                    for (int i = 0; i < count; i += 16)
                    {
                        if (pos > n - 16)
                            return 0;
                        var data = Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref MemoryMarshal.GetReference(src), i));
                        var clamped = Vector128.Min(data, max);
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(dst), i / 2), clamped.GetLower() | (clamped.GetUpper() << 4));
                        uint bits = Vector128.ExtractMostSignificantBits(Vector128.Equals(clamped, max));
                        var bytes = Permute(data, ref Masks.Gather[0], bits);
                        Unsafe.WriteUnaligned(ref dst[pos], bytes.GetLower());
                        Unsafe.WriteUnaligned(ref dst[pos + BitOperations.PopCount(bits & 255)], bytes.GetUpper());
                        pos += BitOperations.PopCount(bits);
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
                            dst[i / 2 + j] = (byte)(Math.Min(Escape, src[i + j]) | (Math.Min(Escape, src[i + 8 + j]) << 4));
                        for (int j = 0; j < 16; j++)
                            if (src[i + j] >= Escape)
                                dst[pos++] = src[i + j];
                    }
                }
                if (pos >= count - Trailer)
                    return 0;
                for (int i = count; i < n; i++)
                    dst[pos++] = src[i];
                dst.Slice(pos, Trailer).Clear();
                return (int)(pos) + Trailer;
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
                ReadOnlySpan<byte> sig = src;
                int pos = count / 2;
                int end = src.Length - Trailer - (n - count);
#if NET8_0_OR_GREATER
                if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported))
                {
                    var max = Vector128.Create(Escape);
                    if (src.Slice(count / 2, (int)(end - pos)).IndexOfAnyInRange((byte)0, (byte)14) >= 0)
                        return false;
                    for (int i = 0; i < count; i += 16)
                    {
                        var pair = Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref MemoryMarshal.GetReference(sig), i / 2));
                        var small = Vector128.Create(pair & max.GetLower(), pair >> 4);
                        var full = Vector128.Equals(small, max);
                        uint bits = Vector128.ExtractMostSignificantBits(full);
                        int q = pos;
                        int k = BitOperations.PopCount(bits & 255);
                        pos += BitOperations.PopCount(bits);
                        if (pos > end)
                            return false;
                        var bytes = Vector128.Create(Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref MemoryMarshal.GetReference(sig), q)),
                            Unsafe.ReadUnaligned<Vector64<byte>>(ref At(ref MemoryMarshal.GetReference(sig), q + k)));
                        var wide = Permute(bytes, ref Masks.Scatter[0], bits);

                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(dst), i), Vector128.Max(wide, small));
                    }

                }
                else
#endif
                {
                    for (int i = 0; i < count; i += 16)
                    {
                        for (int j = 0; j < 16; j++)
                        {
                            int value = (sig[i / 2 + (j & 7)] >> (j >> 3) * 4) & 15;
                            if (value == Escape)
                            {
                                if (pos == end || sig[pos] < Escape)
                                    return false;
                                value = sig[pos++];
                            }
                            dst[i + j] = (byte)value;
                        }
                    }
                }
                if (pos != end)
                    return false;
                for (int i = count; i < n; i++)
                    dst[i] = sig[pos++];
                return true;
            }
        }

        /// <summary>Checks that every padding byte is zero.</summary>
        /// <param name="bytes">The byte count of the reassembled wide commands.</param>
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
