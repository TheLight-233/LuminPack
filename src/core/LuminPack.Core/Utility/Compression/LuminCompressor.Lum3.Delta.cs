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
        /// <summary>Estimates the entropy saving from differencing the even and odd streams separately.</summary>
        /// <param name="data">The bytes to inspect.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <returns>True when the sampled gain exceeds the filter threshold.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Wins(ReadOnlySpan<byte> data, int n)
        {
            if (n < 16384)
                return false;
            Span<int> h = stackalloc int[768];
            h.Clear();
            for (int k = 1; k <= 4; k++)
            {
                int start = (int)((long)k * (n - 512) / 5) & ~1;
                for (int i = start; i < start + 512; i += 2)
                {
                    h[data[i]]++;
                    h[data[i + 1]]++;
                    h[256 + (byte)(data[i] - data[i - 2])]++;
                    h[512 + (byte)(data[i + 1] - data[i - 1])]++;
                }
            }
            double gain = 2048 * (1 - 0.15);
            // sum f*log(f/N) for two 1,024 symbol samples vs one 2,048 symbol sample
            for (int i = 0; i < 256; i++)
            {
                if (h[i] > 0)
                    gain -= h[i] * LogTwo(h[i]);
                if (h[i + 256] > 0)
                    gain += h[i + 256] * LogTwo(h[i + 256]);
                if (h[i + 512] > 0)
                    gain += h[i + 512] * LogTwo(h[i + 512]);
            }
            return gain > 0;
        }

        /// <summary>Separates alternating bytes and subtracts the previous value in each lane.</summary>
        /// <param name="p">The unfiltered byte range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="outp">The filtered planes.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Filter(ReadOnlySpan<byte> p, int n, Span<byte> outp)
        {
            int count = n >> 1;
            var a = outp;
            var b = outp.Slice((n + 1) >> 1);
            a[0] = p[0];
            b[0] = p[1];
            int i = 1;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Sse2.IsSupported))
            {
                for (; i <= count - 16; i += 16)
                {
                    ref byte s = ref Unsafe.Add(ref MemoryMarshal.GetReference(p), 2 * i);
                    var x = Unsafe.ReadUnaligned<Vector128<byte>>(ref s) - Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref s, -2));
                    var y = Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref s, 16)) - Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref s, 14));
                    if (AdvSimd.Arm64.IsSupported)
                    {
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(a), i), AdvSimd.Arm64.UnzipEven(x, y));
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(b), i), AdvSimd.Arm64.UnzipOdd(x, y));
                    }
                    else
                    {
                        var mask = Vector128.Create((ushort)255);
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(a), i), Sse2.PackUnsignedSaturate((x.AsUInt16() & mask).AsInt16(), (y.AsUInt16() & mask).AsInt16()));
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(b), i), Sse2.PackUnsignedSaturate((x.AsUInt16() >> 8).AsInt16(), (y.AsUInt16() >> 8).AsInt16()));
                    }
                }
            }
#endif
            for (; i < count; i++)
            {
                a[i] = (byte)(p[i * 2] - p[i * 2 - 2]);
                b[i] = (byte)(p[i * 2 + 1] - p[i * 2 - 1]);
            }
            if ((n & 1) != 0)
                a[count] = (byte)(p[n - 1] - p[n - 3]);
        }
#if NET8_0_OR_GREATER
        /// <summary>Computes inclusive byte prefix sums within one vector.</summary>
        /// <param name="x">The input vector.</param>
        /// <returns>The vector of partial sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> Prefix(Vector128<byte> x)
        {
            if (AdvSimd.Arm64.IsSupported)
            {
                var z = Vector128<byte>.Zero;
                x += AdvSimd.ExtractVector128(z, x, 15);
                x += AdvSimd.ExtractVector128(z, x, 14);
                x += AdvSimd.ExtractVector128(z, x, 12);
                x += AdvSimd.ExtractVector128(z, x, 8);
            }
            else
            {
                x += Sse2.ShiftLeftLogical128BitLane(x, 1);
                x += Sse2.ShiftLeftLogical128BitLane(x, 2);
                x += Sse2.ShiftLeftLogical128BitLane(x, 4);
                x += Sse2.ShiftLeftLogical128BitLane(x, 8);
            }
            return x;
        }
#endif
        /// <summary>Integrates the two difference streams and interleaves their values.</summary>
        /// <param name="planes">The contiguous byte planes in low-to-high order.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="p">The unfiltered byte range.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Invert(ReadOnlySpan<byte> planes, int n, Span<byte> p)
        {
            var a = planes;
            var b = planes.Slice((n + 1) >> 1);
            int count = n >> 1;
            int i = 0;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Sse2.IsSupported))
            {
                var ca = Vector128<byte>.Zero;
                var cb = ca;
                for (; i <= count - 16; i += 16)
                {
                    var x = Prefix(Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref MemoryMarshal.GetReference(a), i))) + ca;
                    var y = Prefix(Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref MemoryMarshal.GetReference(b), i))) + cb;
                    if (AdvSimd.Arm64.IsSupported)
                    {
                        ca = AdvSimd.DuplicateSelectedScalarToVector128(x, 15);
                        cb = AdvSimd.DuplicateSelectedScalarToVector128(y, 15);
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(p), i * 2), AdvSimd.Arm64.ZipLow(x, y));
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(p), i * 2 + 16), AdvSimd.Arm64.ZipHigh(x, y));
                    }
                    else
                    {
                        ca = Vector128.Create(x.GetElement(15));
                        cb = Vector128.Create(y.GetElement(15));
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(p), i * 2), Sse2.UnpackLow(x, y));
                        Unsafe.WriteUnaligned(ref At(ref MemoryMarshal.GetReference(p), i * 2 + 16), Sse2.UnpackHigh(x, y));
                    }
                }
            }
#endif
            if (i == 0)
            {
                p[0] = a[0];
                p[1] = b[0];
                i = 1;
            }
            for (; i < count; i++)
            {
                p[i * 2] = (byte)(a[i] + p[i * 2 - 2]);
                p[i * 2 + 1] = (byte)(b[i] + p[i * 2 - 1]);
            }
            if ((n & 1) != 0)
                p[n - 1] = (byte)(a[count] + p[n - 3]);
        }

        /// <summary>Computes the binary logarithm of a nonzero histogram count.</summary>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <returns>The logarithm in bits.</returns>
        private static double LogTwo(int n)
        {
#if NET8_0_OR_GREATER
            return Math.Log2(n);
#else
            return Math.Log(n, 2);
#endif
        }
    }
}
