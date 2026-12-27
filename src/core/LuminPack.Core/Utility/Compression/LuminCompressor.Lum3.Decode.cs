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

        /// <summary>Reads a canonical one-byte or escaped 32-bit length and adds its mode bias.</summary>
        /// <param name="source">The input to process.</param>
        /// <param name="p">The current byte position.</param>
        /// <param name="end">The exclusive input bound.</param>
        /// <param name="bias">The saturated length represented by the command.</param>
        /// <returns>The full decoded length.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadLength(ref byte source, ref int p, int end, int bias)
        {
            if (p >= end)
                ThrowInvalidData();
            int value = At(ref source, p++);
            if (value == 255)
            {
                if (end - p < 4)
                    ThrowInvalidData();
                value = (int)U32(ref source, p);
                if (value < 255 || value > int.MaxValue - bias)
                    ThrowInvalidData();
                p += 4;
            }
            return value + bias;
        }

#if NET8_0_OR_GREATER
        private static class Repeat
        {
            internal static readonly byte[] Indices = Build();

            /// <summary>Maps the last 16 initialized bytes to two complete copies of the periodic sequence.</summary>
            /// <returns>The reusable shuffle indices.</returns>
            private static byte[] Build()
            {
                var masks = new byte[16 * 32];
                ref byte first = ref LuminPackMarshal.GetArrayDataReference(masks);
                for (int distance = 1; distance < 16; distance++)
                {
                    // Distance zero is invalid. Reuse its row for the first period multiple at least 16.
                    At(ref first, distance) = (byte)((15 / distance + 1) * distance);
                    for (int i = 0; i < 32; i++)
                        At(ref first, distance * 32 + i) = (byte)(16 - distance + i % distance);
                }
                return masks;
            }
        }

        /// <summary>Expands a verified distance below 16 with an initialized 16-byte prefix and 31 bytes of slack.</summary>
        /// <param name="target">The destination range.</param>
        /// <param name="distance">The backward match distance.</param>
        /// <param name="length">The number of bytes to reproduce.</param>
        /// <param name="masks">The repeat table used only by the SIMD short-distance path.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ShufflePeriod(ref byte target, int distance, int length, ref byte masks)
        {
            var seed = Unsafe.ReadUnaligned<Vector128<byte>>(ref Unsafe.Subtract(ref target, 16));
            ref byte index = ref At(ref masks, distance * 32);
            var low = Unsafe.ReadUnaligned<Vector128<byte>>(ref index);
            var high = Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref index, 16));
            Unsafe.WriteUnaligned(ref target, Vector128.Shuffle(seed, low));
            Unsafe.WriteUnaligned(ref At(ref target, 16), Vector128.Shuffle(seed, high));
            if (length > 32)
            {
                int step = At(ref masks, distance);
                for (int i = 32; i < length; i += 16)
                    Move16(ref At(ref target, i), ref At(ref target, i - step));
            }
        }

#endif
        /// <summary>Only called after reserving the complete window and 31 extra bytes.</summary>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="pos">The position of the next output byte.</param>
        /// <param name="distance">The backward match distance.</param>
        /// <param name="length">The number of bytes to reproduce.</param>
        /// <param name="masks">The repeat table used only by the SIMD short-distance path.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Expand(ref byte output, int pos, int distance, int length, ref byte masks)
        {
            ref byte target = ref At(ref output, pos);
            ref byte from = ref Unsafe.Subtract(ref target, (nint)(uint)distance);
            if (distance >= 16)
            {
                Move16(ref target, ref from);
                Move16(ref At(ref target, 16), ref At(ref from, 16));
                for (int i = 32; i < length; i += 32)
                {
                    Move16(ref At(ref target, i), ref At(ref from, i));
                    Move16(ref At(ref target, i + 16), ref At(ref from, i + 16));
                }
            }
#if NET8_0_OR_GREATER
            else if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported) && pos >= 16)
                ShufflePeriod(ref target, distance, length, ref masks);
#endif
            else
                CopyMatch(ref target, ref from, length, distance);
        }

        private readonly struct WideProfile { }

        /// <summary>On an extended length leave both cursors untouched for the checked slow path.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="word">The loaded command word.</param>
        /// <param name="src">The first input byte.</param>
        /// <param name="p">The current byte position.</param>
        /// <param name="dst">The first destination byte.</param>
        /// <param name="t">The current output cursor.</param>
        /// <param name="masks">The repeat table used only by the SIMD short-distance path.</param>
        /// <param name="check">Whether to verify the candidate before advancing.</param>
        /// <returns>True when both cursors advanced without an extended length.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Step<T>(uint word, ref byte src, ref int p, ref byte dst, ref int t, ref byte masks, bool check = true) where T : struct
        {
            int literals, length, distance;
            int data = p;
            if (typeof(T) == typeof(WideProfile))
            {
                literals = (int)(word >> 16) & 255;
                length = (int)(word >> 24) + 4;
                distance = (int)(word & 65535) + 1;
                if ((literals == 255) | (length == 259))
                    return false;
            }
            else
            {
                bool narrow = typeof(T) == typeof(NarrowProfile);
                if (narrow)
                {
                    int extra = (int)(word >> 31);
                    int high = At(ref src, data) & -extra;
                    if (high < extra)
                        ThrowInvalidData();
                    distance = (int)((word >> 16) & 255) + 1 + (high << 8);
                    data += extra;
                    literals = (int)(word >> 24) & 7;
                    length = (int)(word >> 27 & 15) + 6;
                }
                else
                {
                    literals = (int)(word >> 8) & 15;
                    length = (int)(word >> 12 & 15) + 4;
                    distance = (int)(word >> 16);
                }
                if (literals == (narrow ? 7 : 15))
                {
                    int extra = At(ref src, data++);
                    if (extra == 255)
                        return false;
                    literals += extra;
                }
                if (length == (narrow ? 21 : 19))
                {
                    int extra = At(ref src, data++);
                    if (extra == 255)
                        return false;
                    length += extra;
                }
            }
            if (check && (uint)(distance - 1) >= (uint)(t + literals))
                ThrowInvalidData();
            if (typeof(T) == typeof(WideProfile))
            {
                Literal32(ref At(ref dst, t), ref At(ref src, data));
                for (int j = 32; j < literals; j += 32)
                    Literal32(ref At(ref dst, t + j), ref At(ref src, data + j));
            }
            else
            {
                Move16(ref At(ref dst, t), ref At(ref src, data));
                for (int j = 16; j < literals; j += 16)
                    Move16(ref At(ref dst, t + j), ref At(ref src, data + j));
            }
            p = data + literals;
            Expand(ref dst, t + literals, distance, length, ref masks);
            t += literals + length;
            return true;
        }

        /// <summary>Walk commands backward. Inspection validates the same arithmetic without touching output.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="inspect">True to validate the structure without expanding matches into output.</param>
        /// <param name="bytes">The byte count of the reassembled wide commands.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Decode<T>(ReadOnlySpan<byte> input, Span<byte> output, int n, bool inspect, int bytes = 0) where T : struct
        {
            bool wide = typeof(T) == typeof(WideProfile);
            bool narrow = typeof(T) == typeof(NarrowProfile);
            int stride = wide ? 4 : narrow ? 2 : 3;
            int command = input.Length;
            if (!wide)
            {
                if (command < 4)
                    ThrowInvalidData();
                command -= 4;
                bytes = BinaryPrimitives.ReadInt32LittleEndian(input.Slice(command));
            }
            if (bytes <= 0 || bytes > command - 5 || bytes % stride != 0)
                ThrowInvalidData();
            int end = command - bytes, p = 0, t = 0;
            ref byte src = ref MemoryMarshal.GetReference(input);
            ref byte dst = ref MemoryMarshal.GetReference(output);
            // Resolve the shuffle table once per block, outside the unrolled steps.
            ref byte masks = ref MemoryMarshal.GetReference(ReadOnlySpan<byte>.Empty);
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && (AdvSimd.Arm64.IsSupported || Ssse3.IsSupported) && !inspect)
                masks = ref LuminPackMarshal.GetArrayDataReference(Repeat.Indices);
#endif
            // Two narrow commands consume at most 2*(261+3) bytes and emit at most 2*(261+275).
            // Split and wide commands stay within the larger bound below.
            while (command > end)
            {
                // A wide command cannot refer back more than 65536 bytes. After
                // producing that prefix, the complete distance domain is valid.
                if (wide && !inspect)
                {
                    while ((command - end >= 16) & (end - p >= 4 * 254 + 31) & (n - t >= 4 * 512 + 31) & (t >= 65536))
                    {
                        uint a = U32(ref src, command - 4), b = U32(ref src, command - 8);
                        uint c = U32(ref src, command - 12), d = U32(ref src, command - 16);
                        if (!Step<T>(a, ref src, ref p, ref dst, ref t, ref masks, false))
                            goto Tail;
                        command -= 4;
                        if (!Step<T>(b, ref src, ref p, ref dst, ref t, ref masks, false))
                            goto Tail;
                        command -= 4;
                        if (!Step<T>(c, ref src, ref p, ref dst, ref t, ref masks, false))
                            goto Tail;
                        command -= 4;
                        if (!Step<T>(d, ref src, ref p, ref dst, ref t, ref masks, false))
                            goto Tail;
                        command -= 4;
                    }
                }
                while (!inspect && (!wide || t < 65536) && ((command - end >= 2 * stride) & (end - p >= 2 * 271 + 31) & (n - t >= 2 * 542 + 31)))
                {
                    uint first = U32(ref src, command - 4), second = U32(ref src, command - stride - 4);
                    if (!Step<T>(first, ref src, ref p, ref dst, ref t, ref masks))
                        break;
                    command -= stride;
                    if (!Step<T>(second, ref src, ref p, ref dst, ref t, ref masks))
                        break;
                    command -= stride;
                }
            Tail:
                if (command == end)
                    break;
                uint word = U32(ref src, command - 4);
                command -= stride;
                int tag = (int)(word >> (narrow ? 24 : 8)) & 255;
                int literals = wide ? (int)(word >> 16) & 255 : tag & (narrow ? 7 : 15);
                int length = wide ? (int)(word >> 24) + 4 : narrow ? ((tag >> 3) & 15) + 6 : (tag >> 4) + 4;
                int distance = wide ? (int)(word & 65535) + 1 : narrow ? ((int)(word >> 16) & 255) + 1 : (int)(word >> 16);
                if (narrow && tag >= 128)
                {
                    if (p >= end || At(ref src, p) == 0)
                        ThrowInvalidData();
                    distance += At(ref src, p++) << 8;
                }
                if (literals == (wide ? 255 : narrow ? 7 : 15))
                    literals = ReadLength(ref src, ref p, end, literals);
                if (length == (wide ? 259 : narrow ? 21 : 19))
                    length = ReadLength(ref src, ref p, end, length);
                if (end - p < literals || n - t - literals < length || (uint)(distance - 1) >= (uint)(t + literals))
                    ThrowInvalidData();
                if (!inspect)
                {
                    int pos = t + literals;
#if NET8_0_OR_GREATER
                    // Tail commands lack the batch reservation. Check the input and
                    // output windows separately before issuing either widened copy.
                    if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated
                        && literals <= 16 && end - p >= 16 && n - t >= 16)
                        Move16(ref At(ref dst, t), ref At(ref src, p));
                    else
#endif
                        LuminPackMarshal.CopyBlockUnaligned(ref At(ref dst, t), ref At(ref src, p), (uint)literals);
#if NET8_0_OR_GREATER
                    if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated
                        && length <= 258 && n - pos - length >= 31)
                        Expand(ref dst, pos, distance, length, ref masks);
                    else
#endif
                        CopyMatch(ref At(ref dst, pos), ref At(ref dst, pos - distance), length, distance);
                }
                t += literals + length;
                p += literals;
            }
            if (end - p < 5 || end - p != n - t)
                ThrowInvalidData();
            if (!inspect)
                input.Slice(p, end - p).CopyTo(output.Slice(t));
        }
    }
}
