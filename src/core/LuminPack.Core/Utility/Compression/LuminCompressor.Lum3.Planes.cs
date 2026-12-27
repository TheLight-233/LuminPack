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
        /// <summary>Separates four byte planes. The command buffer holds four bytes per position.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        /// <param name="n">The command count and length of each plane.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Split(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches, int n)
        {
            int i = 0;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian)
            {
                if (Vector512.IsHardwareAccelerated && Avx512F.IsSupported && Avx512BW.IsSupported)
                    for (; i <= n - 64; i += 64)
                        Split512(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
                if (Avx2.IsSupported)
                    for (; i <= n - 32; i += 32)
                        Split256(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
                if (Sse2.IsSupported || AdvSimd.Arm64.IsSupported)
                    for (; i <= n - 16; i += 16)
                        Split128(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
            }
#endif
            for (; i < n; i++)
            {
                At(ref low, i) = At(ref commands, 4 * i);
                At(ref high, i) = At(ref commands, 4 * i + 1);
                At(ref literals, i) = At(ref commands, 4 * i + 2);
                At(ref matches, i) = At(ref commands, 4 * i + 3);
            }
        }

        /// <summary>Interleaves four byte planes. The command buffer holds four bytes per position.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        /// <param name="n">The command count and length of each plane.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Join(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches, int n)
        {
            int i = 0;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian)
            {
                if (Vector512.IsHardwareAccelerated && Avx512F.IsSupported && Avx512BW.IsSupported)
                    for (; i <= n - 64; i += 64)
                        Join512(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
                if (Avx2.IsSupported)
                    for (; i <= n - 32; i += 32)
                        Join256(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
                if (Sse2.IsSupported || AdvSimd.Arm64.IsSupported)
                    for (; i <= n - 16; i += 16)
                        Join128(ref At(ref commands, 4 * i), ref At(ref low, i), ref At(ref high, i),
                            ref At(ref literals, i), ref At(ref matches, i));
            }
#endif
            for (; i < n; i++)
            {
                At(ref commands, 4 * i) = At(ref low, i);
                At(ref commands, 4 * i + 1) = At(ref high, i);
                At(ref commands, 4 * i + 2) = At(ref literals, i);
                At(ref commands, 4 * i + 3) = At(ref matches, i);
            }
        }

#if NET8_0_OR_GREATER
        /// <summary>Truncating narrows extract each byte position from 16 complete words.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Split128(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var a = Unsafe.ReadUnaligned<Vector128<uint>>(ref commands);
            var b = Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref commands, 16));
            var c = Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref commands, 32));
            var d = Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref commands, 48));
            if (AdvSimd.Arm64.IsSupported)
            {
                var even0 = AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte());
                var even1 = AdvSimd.Arm64.UnzipEven(c.AsByte(), d.AsByte());
                var odd0 = AdvSimd.Arm64.UnzipOdd(a.AsByte(), b.AsByte());
                var odd1 = AdvSimd.Arm64.UnzipOdd(c.AsByte(), d.AsByte());
                Unsafe.WriteUnaligned(ref low, AdvSimd.Arm64.UnzipEven(even0, even1));
                Unsafe.WriteUnaligned(ref high, AdvSimd.Arm64.UnzipEven(odd0, odd1));
                Unsafe.WriteUnaligned(ref literals, AdvSimd.Arm64.UnzipOdd(even0, even1));
                Unsafe.WriteUnaligned(ref matches, AdvSimd.Arm64.UnzipOdd(odd0, odd1));
                return;
            }
            var ab = Vector128.Narrow(a, b);
            var cd = Vector128.Narrow(c, d);
            var abHigh = Vector128.Narrow(a >> 16, b >> 16);
            var cdHigh = Vector128.Narrow(c >> 16, d >> 16);
            Unsafe.WriteUnaligned(ref low, Vector128.Narrow(ab, cd));
            Unsafe.WriteUnaligned(ref high, Vector128.Narrow(ab >> 8, cd >> 8));
            Unsafe.WriteUnaligned(ref literals, Vector128.Narrow(abHigh, cdHigh));
            Unsafe.WriteUnaligned(ref matches, Vector128.Narrow(abHigh >> 8, cdHigh >> 8));
        }

        /// <summary>Rebuilds 16 complete words without reading beyond the last plane.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Join128(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var lo = Unsafe.ReadUnaligned<Vector128<byte>>(ref low);
            var hi = Unsafe.ReadUnaligned<Vector128<byte>>(ref high);
            var x = Unsafe.ReadUnaligned<Vector128<byte>>(ref literals);
            var y = Unsafe.ReadUnaligned<Vector128<byte>>(ref matches);
            if (AdvSimd.Arm64.IsSupported)
            {
                var even0 = AdvSimd.Arm64.ZipLow(lo, x);
                var even1 = AdvSimd.Arm64.ZipHigh(lo, x);
                var odd0 = AdvSimd.Arm64.ZipLow(hi, y);
                var odd1 = AdvSimd.Arm64.ZipHigh(hi, y);
                Unsafe.WriteUnaligned(ref commands, AdvSimd.Arm64.ZipLow(even0, odd0));
                Unsafe.WriteUnaligned(ref At(ref commands, 16), AdvSimd.Arm64.ZipHigh(even0, odd0));
                Unsafe.WriteUnaligned(ref At(ref commands, 32), AdvSimd.Arm64.ZipLow(even1, odd1));
                Unsafe.WriteUnaligned(ref At(ref commands, 48), AdvSimd.Arm64.ZipHigh(even1, odd1));
                return;
            }
            var ab = Vector128.WidenLower(lo) | (Vector128.WidenLower(hi) << 8);
            var cd = Vector128.WidenUpper(lo) | (Vector128.WidenUpper(hi) << 8);
            var abHigh = Vector128.WidenLower(x) | (Vector128.WidenLower(y) << 8);
            var cdHigh = Vector128.WidenUpper(x) | (Vector128.WidenUpper(y) << 8);
            Unsafe.WriteUnaligned(ref commands, Vector128.WidenLower(ab) | (Vector128.WidenLower(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 16), Vector128.WidenUpper(ab) | (Vector128.WidenUpper(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 32), Vector128.WidenLower(cd) | (Vector128.WidenLower(cdHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 48), Vector128.WidenUpper(cd) | (Vector128.WidenUpper(cdHigh) << 16));
        }

        /// <summary>Truncating narrows extract each byte position from 32 complete words.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Split256(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var a = Unsafe.ReadUnaligned<Vector256<uint>>(ref commands);
            var b = Unsafe.ReadUnaligned<Vector256<uint>>(ref At(ref commands, 32));
            var c = Unsafe.ReadUnaligned<Vector256<uint>>(ref At(ref commands, 64));
            var d = Unsafe.ReadUnaligned<Vector256<uint>>(ref At(ref commands, 96));
            var ab = Vector256.Narrow(a, b);
            var cd = Vector256.Narrow(c, d);
            var abHigh = Vector256.Narrow(a >> 16, b >> 16);
            var cdHigh = Vector256.Narrow(c >> 16, d >> 16);
            Unsafe.WriteUnaligned(ref low, Vector256.Narrow(ab, cd));
            Unsafe.WriteUnaligned(ref high, Vector256.Narrow(ab >> 8, cd >> 8));
            Unsafe.WriteUnaligned(ref literals, Vector256.Narrow(abHigh, cdHigh));
            Unsafe.WriteUnaligned(ref matches, Vector256.Narrow(abHigh >> 8, cdHigh >> 8));
        }

        /// <summary>Rebuilds 32 complete words without reading beyond the last plane.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Join256(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var lo = Unsafe.ReadUnaligned<Vector256<byte>>(ref low);
            var hi = Unsafe.ReadUnaligned<Vector256<byte>>(ref high);
            var x = Unsafe.ReadUnaligned<Vector256<byte>>(ref literals);
            var y = Unsafe.ReadUnaligned<Vector256<byte>>(ref matches);
            var ab = Vector256.WidenLower(lo) | (Vector256.WidenLower(hi) << 8);
            var cd = Vector256.WidenUpper(lo) | (Vector256.WidenUpper(hi) << 8);
            var abHigh = Vector256.WidenLower(x) | (Vector256.WidenLower(y) << 8);
            var cdHigh = Vector256.WidenUpper(x) | (Vector256.WidenUpper(y) << 8);
            Unsafe.WriteUnaligned(ref commands, Vector256.WidenLower(ab) | (Vector256.WidenLower(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 32), Vector256.WidenUpper(ab) | (Vector256.WidenUpper(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 64), Vector256.WidenLower(cd) | (Vector256.WidenLower(cdHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 96), Vector256.WidenUpper(cd) | (Vector256.WidenUpper(cdHigh) << 16));
        }

        /// <summary>Truncating narrows extract each byte position from 64 complete words.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Split512(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var a = Unsafe.ReadUnaligned<Vector512<uint>>(ref commands);
            var b = Unsafe.ReadUnaligned<Vector512<uint>>(ref At(ref commands, 64));
            var c = Unsafe.ReadUnaligned<Vector512<uint>>(ref At(ref commands, 128));
            var d = Unsafe.ReadUnaligned<Vector512<uint>>(ref At(ref commands, 192));
            var ab = Vector512.Narrow(a, b);
            var cd = Vector512.Narrow(c, d);
            var abHigh = Vector512.Narrow(a >> 16, b >> 16);
            var cdHigh = Vector512.Narrow(c >> 16, d >> 16);
            Unsafe.WriteUnaligned(ref low, Vector512.Narrow(ab, cd));
            Unsafe.WriteUnaligned(ref high, Vector512.Narrow(ab >> 8, cd >> 8));
            Unsafe.WriteUnaligned(ref literals, Vector512.Narrow(abHigh, cdHigh));
            Unsafe.WriteUnaligned(ref matches, Vector512.Narrow(abHigh >> 8, cdHigh >> 8));
        }

        /// <summary>Rebuilds 64 complete words without reading beyond the last plane.</summary>
        /// <param name="commands">The first interleaved command byte.</param>
        /// <param name="low">The low distance bytes.</param>
        /// <param name="high">The high distance bytes.</param>
        /// <param name="literals">The literal length bytes.</param>
        /// <param name="matches">The match length bytes.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Join512(ref byte commands, ref byte low, ref byte high, ref byte literals, ref byte matches)
        {
            var lo = Unsafe.ReadUnaligned<Vector512<byte>>(ref low);
            var hi = Unsafe.ReadUnaligned<Vector512<byte>>(ref high);
            var x = Unsafe.ReadUnaligned<Vector512<byte>>(ref literals);
            var y = Unsafe.ReadUnaligned<Vector512<byte>>(ref matches);
            var ab = Vector512.WidenLower(lo) | (Vector512.WidenLower(hi) << 8);
            var cd = Vector512.WidenUpper(lo) | (Vector512.WidenUpper(hi) << 8);
            var abHigh = Vector512.WidenLower(x) | (Vector512.WidenLower(y) << 8);
            var cdHigh = Vector512.WidenUpper(x) | (Vector512.WidenUpper(y) << 8);
            Unsafe.WriteUnaligned(ref commands, Vector512.WidenLower(ab) | (Vector512.WidenLower(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 64), Vector512.WidenUpper(ab) | (Vector512.WidenUpper(abHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 128), Vector512.WidenLower(cd) | (Vector512.WidenLower(cdHigh) << 16));
            Unsafe.WriteUnaligned(ref At(ref commands, 192), Vector512.WidenUpper(cd) | (Vector512.WidenUpper(cdHigh) << 16));
        }
#endif
    }
}
