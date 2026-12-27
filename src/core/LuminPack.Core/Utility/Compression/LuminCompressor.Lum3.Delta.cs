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
            ref int histogram = ref MemoryMarshal.GetReference(h);
            ref byte source = ref MemoryMarshal.GetReference(data);
            for (int k = 1; k <= 4; k++)
            {
                int start = (int)((long)k * (n - 512) / 5) & ~1;
                for (int i = start; i < start + 512; i += 2)
                {
                    At(ref histogram, At(ref source, i))++;
                    At(ref histogram, At(ref source, i + 1))++;
                    At(ref histogram, 256 + (byte)(At(ref source, i) - At(ref source, i - 2)))++;
                    At(ref histogram, 512 + (byte)(At(ref source, i + 1) - At(ref source, i - 1)))++;
                }
            }
            double gain = 2048 * (1 - 0.15);
            // sum f*log(f/N) for two 1,024 symbol samples vs one 2,048 symbol sample
            for (int i = 0; i < 256; i++)
            {
                int plain = At(ref histogram, i);
                if (plain > 0)
                    gain -= plain * LogTwo(plain);
                int even = At(ref histogram, i + 256);
                if (even > 0)
                    gain += even * LogTwo(even);
                int odd = At(ref histogram, i + 512);
                if (odd > 0)
                    gain += odd * LogTwo(odd);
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
            ref byte a = ref MemoryMarshal.GetReference(outp);
            ref byte b = ref At(ref a, (n + 1) >> 1);
            ref byte raw = ref MemoryMarshal.GetReference(p);
            a = raw;
            b = At(ref raw, 1);
            int i = 1;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Sse2.IsSupported))
            {
                for (; i <= count - 16; i += 16)
                {
                    ref byte s = ref At(ref raw, 2 * i);
                    var x = Unsafe.ReadUnaligned<Vector128<byte>>(ref s) - Unsafe.ReadUnaligned<Vector128<byte>>(ref Unsafe.Subtract(ref s, 2));
                    var y = Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref s, 16)) - Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref s, 14));
                    if (AdvSimd.Arm64.IsSupported)
                    {
                        Unsafe.WriteUnaligned(ref At(ref a, i), AdvSimd.Arm64.UnzipEven(x, y));
                        Unsafe.WriteUnaligned(ref At(ref b, i), AdvSimd.Arm64.UnzipOdd(x, y));
                    }
                    else
                    {
                        var mask = Vector128.Create((ushort)255);
                        Unsafe.WriteUnaligned(ref At(ref a, i), Sse2.PackUnsignedSaturate((x.AsUInt16() & mask).AsInt16(), (y.AsUInt16() & mask).AsInt16()));
                        Unsafe.WriteUnaligned(ref At(ref b, i), Sse2.PackUnsignedSaturate((x.AsUInt16() >> 8).AsInt16(), (y.AsUInt16() >> 8).AsInt16()));
                    }
                }
            }
#endif
            for (; i < count; i++)
            {
                At(ref a, i) = (byte)(At(ref raw, i * 2) - At(ref raw, i * 2 - 2));
                At(ref b, i) = (byte)(At(ref raw, i * 2 + 1) - At(ref raw, i * 2 - 1));
            }
            if ((n & 1) != 0)
                At(ref a, count) = (byte)(At(ref raw, n - 1) - At(ref raw, n - 3));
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
            ref byte a = ref MemoryMarshal.GetReference(planes);
            ref byte b = ref At(ref a, (n + 1) >> 1);
            ref byte raw = ref MemoryMarshal.GetReference(p);
            int count = n >> 1;
            int i = 0;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Sse2.IsSupported))
            {
                var ca = Vector128<byte>.Zero;
                var cb = ca;
                for (; i <= count - 16; i += 16)
                {
                    var x = Prefix(Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref a, i))) + ca;
                    var y = Prefix(Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref b, i))) + cb;
                    if (AdvSimd.Arm64.IsSupported)
                    {
                        ca = AdvSimd.DuplicateSelectedScalarToVector128(x, 15);
                        cb = AdvSimd.DuplicateSelectedScalarToVector128(y, 15);
                        Unsafe.WriteUnaligned(ref At(ref raw, i * 2), AdvSimd.Arm64.ZipLow(x, y));
                        Unsafe.WriteUnaligned(ref At(ref raw, i * 2 + 16), AdvSimd.Arm64.ZipHigh(x, y));
                    }
                    else
                    {
                        ca = Vector128.Create(x.GetElement(15));
                        cb = Vector128.Create(y.GetElement(15));
                        Unsafe.WriteUnaligned(ref At(ref raw, i * 2), Sse2.UnpackLow(x, y));
                        Unsafe.WriteUnaligned(ref At(ref raw, i * 2 + 16), Sse2.UnpackHigh(x, y));
                    }
                }
            }
#endif
            if (i == 0)
            {
                raw = a;
                At(ref raw, 1) = b;
                i = 1;
            }
            for (; i < count; i++)
            {
                At(ref raw, i * 2) = (byte)(At(ref a, i) + At(ref raw, i * 2 - 2));
                At(ref raw, i * 2 + 1) = (byte)(At(ref b, i) + At(ref raw, i * 2 - 1));
            }
            if ((n & 1) != 0)
                At(ref raw, n - 1) = (byte)(At(ref a, count) + At(ref raw, n - 3));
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
