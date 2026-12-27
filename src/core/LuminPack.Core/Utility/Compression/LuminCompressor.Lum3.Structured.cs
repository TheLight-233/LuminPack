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

        /// <summary>Samples only to select candidates. A candidate must verify the entire block before publication.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="mode">The representation selected by the frame header.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TryStructured(ReadOnlySpan<byte> input, Span<byte> output, out Mode mode)
        {
            int n = input.Length;
            ref byte s = ref MemoryMarshal.GetReference(input);
            ref byte body = ref MemoryMarshal.GetReference(output);
            mode = Mode.Period;
#if NET8_0_OR_GREATER
            if (U64(ref s, 0) == 0x0101010101010101UL * s && input.IndexOfAnyExcept(s) < 0)
            {
                body = s;
                return 1;
            }
#endif
            int repeated = TryRepeated(input, output, ref mode);
            if (repeated != 0)
                return repeated;
            if ((n & 3) == 0)
            {
                bool counted = n >= 68 && U32(ref s, 0) == (uint)(n / 4 - 1);
                ref byte values = ref At(ref s, counted ? 4 : 0);
                int length = counted ? n - 4 : n;
                uint first = U32(ref values, 0);
                uint step = unchecked(U32(ref values, 4) - first);
                bool progression = U32(ref values, 8) == unchecked(first + 2 * step)
                    && U32(ref values, 12) == unchecked(first + 3 * step);
                if (progression && (step != 0 || counted) && Progression(ref values, length, first, step, true))
                {
                    mode = (counted ? Mode.CountedProgression : Mode.Progression);
                    W32(ref body, 0, first);
                    W32(ref body, 4, step);
                    return 8;
                }
                // Limit the full column scan to plausible integer ranges.
                int maxSpan = length >= 512 ? 1 << 29 : 65536;
                if (Math.Abs((long)(int)first - (int)U32(ref values, 4)) < maxSpan
                    && Math.Abs((long)(int)first - (int)U32(ref s, n - 4)) < maxSpan)
                {
                    int size = Pack(ref values, length, ref body);
                    if (size != 0)
                    {
                        mode = (counted ? Mode.CountedColumns : Mode.Columns);
                        return size;
                    }
                }
            }

            mode = Mode.Template;
            return n >= TemplateMinimum ? TryTemplate(input, n, output) : 0;
        }

        /// <summary>An eight-byte anchor distinguishes repeated rows from isolated common bytes.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="body">The frame body without its header.</param>
        /// <param name="mode">The representation selected by the frame header.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
        private static int TryRepeated(ReadOnlySpan<byte> input, Span<byte> body, ref Mode mode)
        {
            int n = input.Length;
            int stride = input.Slice(1, Math.Min(n / 2, 512) + 7).IndexOf(input.Slice(0, 8)) + 1;
            if (stride == 0)
                return 0;
            ref byte s = ref MemoryMarshal.GetReference(input);
            int common = 8 + ExtendMatch(ref At(ref s, stride + 8), ref At(ref s, 8), ref At(ref s, n));
            if (common == n - stride)
            {
                input.Slice(0, stride).CopyTo(body);
                return stride;
            }
            if (stride < 9 || n % stride != 0 || n / stride < 4)
                return 0;
            int prefix = 8 + ExtendMatch(ref At(ref s, stride * 2 + 8), ref At(ref s, 8), ref At(ref s, stride * 2 + Math.Min(stride, common)));
            if (prefix == stride || prefix * 2 < stride && stride - prefix > 32)
                return 0;
            int width = stride - prefix;
            mode = Mode.Records;
            W32(ref MemoryMarshal.GetReference(body), 0, (uint)(stride | (prefix << 16)));
            var pattern = input.Slice(0, prefix);
            pattern.CopyTo(body.Slice(4));
            int target = 4 + prefix;
            for (int row = 0; row < n; row += stride)
            {
                if (!input.Slice(row, prefix).SequenceEqual(pattern))
                    return 0;
                input.Slice(row + prefix, width).CopyTo(body.Slice(target));
                target += width;
            }
            return target;
        }

        /// <summary>Validates and restores the selected structured representation.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="mode">The representation selected by the frame header.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="inspect">True to validate the structure without expanding matches into output.</param>
        private static void RestoreStructured(ReadOnlySpan<byte> input, Span<byte> output, Mode mode, int n, bool inspect)
        {
            int size = input.Length;
            if (mode == Mode.Template)
            {
                RestoreTemplate(input, output, n, inspect);
                return;
            }
            if (mode == Mode.Period)
            {
                if (size > 512 || size > n / 2)
                    ThrowInvalidData();
                if (!inspect)
                {
                    input.CopyTo(output);
                    ref byte target = ref MemoryMarshal.GetReference(output);
                    CopyMatch(ref At(ref target, size), ref target, n - size, size);
                }
                return;
            }
            if (mode == Mode.Records)
            {
                if (size < 4)
                    ThrowInvalidData();
                int stride = BinaryPrimitives.ReadUInt16LittleEndian(input);
                int prefix = BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(2));
                if (stride < 9 || stride > 512 || prefix < 8 || prefix >= stride || n % stride != 0 ||
                    size != 4 + prefix + (long)(n / stride) * (stride - prefix))
                    ThrowInvalidData();
                if (inspect)
                    return;
                int p = 4 + prefix;
                for (int i = 0; i < n; i += stride)
                {
                    input.Slice(4, prefix).CopyTo(output.Slice(i));
                    input.Slice(p, stride - prefix).CopyTo(output.Slice(i + prefix));
                    p += stride - prefix;
                }
                return;
            }
            if ((n & 3) != 0)
                ThrowInvalidData();
            if (mode == Mode.CountedColumns || mode == Mode.CountedProgression)
            {
                if (n < 68)
                    ThrowInvalidData();
                n -= 4;
                if (!inspect)
                {
                    W32(ref MemoryMarshal.GetReference(output), 0, (uint)n / 4);
                    output = output.Slice(4);
                }
            }
            ref byte s = ref MemoryMarshal.GetReference(input);
            if (mode == Mode.Progression || mode == Mode.CountedProgression)
            {
                if (size != 8)
                    ThrowInvalidData();
                if (!inspect)
                    Progression(ref MemoryMarshal.GetReference(output), n, U32(ref s, 0), U32(ref s, 4), false);
                return;
            }
            if (size < 5 || s == 0 || s > 30 || size != ColumnSize(n, s))
                ThrowInvalidData();
            if (!inspect)
                BitStream(ref MemoryMarshal.GetReference(output), ref At(ref s, 5), n, s, U32(ref s, 1), false);
        }

        /// <summary>Checks or synthesizes a wrapping 32-bit arithmetic sequence.</summary>
        /// <param name="p">The unfiltered byte range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="start">The first integer in the progression.</param>
        /// <param name="step">The wrapping difference between consecutive values.</param>
        /// <param name="check">Whether to verify the candidate before advancing.</param>
        /// <returns>False on a mismatch and true otherwise.</returns>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static bool Progression(ref byte p, int n, uint start, uint step, bool check)
        {
            unchecked
            {
                int i = 0;
#if NET8_0_OR_GREATER
                if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
                {
                    var value = Vector128.Create(start, start + step, start + 2 * step, start + 3 * step);
                    var delta = Vector128.Create(4 * step);

                    var delta4 = Vector128.Create(16 * step);
                    var second = value + delta;
                    var third = second + delta;
                    var fourth = third + delta;
                    for (; i <= n - 64; i += 64)
                    {
                        if (check)
                        {
                            var mismatch = (Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref p, i)) ^ value)
                                | (Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref p, i + 16)) ^ second)
                                | (Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref p, i + 32)) ^ third)
                                | (Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref p, i + 48)) ^ fourth);
                            if (mismatch != Vector128<uint>.Zero)
                                return false;
                        }
                        else
                        {
                            Unsafe.WriteUnaligned(ref At(ref p, i), value);
                            Unsafe.WriteUnaligned(ref At(ref p, i + 16), second);
                            Unsafe.WriteUnaligned(ref At(ref p, i + 32), third);
                            Unsafe.WriteUnaligned(ref At(ref p, i + 48), fourth);
                        }
                        value += delta4;
                        second += delta4;
                        third += delta4;
                        fourth += delta4;
                    }
                    for (; i <= n - 16; i += 16)
                    {
                        if (check)
                        {
                            if (Unsafe.ReadUnaligned<Vector128<uint>>(ref At(ref p, i)) != value)
                                return false;
                        }
                        else
                            Unsafe.WriteUnaligned(ref At(ref p, i), value);
                        value += delta;
                    }
                    start = value.GetElement(0);
                }
#endif
                for (; i < n; i += 4)
                {
                    if (check)
                    {
                        if (U32(ref p, i) != start)
                            return false;
                    }
                    else
                        W32(ref p, i, start);
                    start += step;
                }
                return true;
            }
        }

        /// <summary>Finds the signed base and the exact number of bits needed by each delta.</summary>
        /// <param name="s">The beginning of the input range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="body">The frame body without its header.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static int Pack(ref byte s, int n, ref byte body)
        {
            int min = int.MaxValue, max = int.MinValue;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
            {
                var low = Unsafe.ReadUnaligned<Vector128<int>>(ref s);
                var high = low;
                int pos = 16;
                if (n >= 256)
                {
                    // A broad range in the first and last cache lines rules out this representation.
                    var probe = Unsafe.ReadUnaligned<Vector128<int>>(ref At(ref s, n - 16));
                    var minProbe = Vector128.Min(low, probe);
                    var maxProbe = Vector128.Max(low, probe);
                    var span = (maxProbe.AsUInt32() - minProbe.AsUInt32());
                    if (Vector128.GreaterThanOrEqualAny(span, Vector128.Create(1u << 30)))
                        return 0;
                    var minV = Unsafe.ReadUnaligned<Vector512<int>>(ref s);
                    var maxV = minV;
                    pos = 64;
                    for (; pos <= n - 64; pos += 64)
                    {
                        var v = Unsafe.ReadUnaligned<Vector512<int>>(ref At(ref s, pos));
                        minV = Vector512.Min(minV, v);
                        maxV = Vector512.Max(maxV, v);
                    }
                    var minH = Vector256.Min(minV.GetLower(), minV.GetUpper());
                    var maxH = Vector256.Max(maxV.GetLower(), maxV.GetUpper());
                    low = Vector128.Min(minH.GetLower(), minH.GetUpper());
                    high = Vector128.Max(maxH.GetLower(), maxH.GetUpper());
                }
                for (; pos <= n - 16; pos += 16)
                {
                    var v = Unsafe.ReadUnaligned<Vector128<int>>(ref At(ref s, pos));
                    low = Vector128.Min(low, v);
                    high = Vector128.Max(high, v);
                }
                min = Math.Min(Math.Min(low.GetElement(0), low.GetElement(1)), Math.Min(low.GetElement(2), low.GetElement(3)));
                max = Math.Max(Math.Max(high.GetElement(0), high.GetElement(1)), Math.Max(high.GetElement(2), high.GetElement(3)));
            }
            else
#endif
            {
                for (int i = 0; i <= n - 16; i += 16)
                    for (int j = i; j < i + 16; j += 4)
                    {
                        int value = (int)U32(ref s, j);
                        min = Math.Min(min, value);
                        max = Math.Max(max, value);
                    }
            }
            if ((long)max - min >= (n >= 512 ? 1 << 30 : 65536) || min == max)
                return 0;
            int width = 1;
            while ((max - min) >> width != 0)
                width++;
            int size = ColumnSize(n, width);
            if (size >= n)
                return 0;
            body = (byte)width;
            W32(ref body, 1, unchecked((uint)min));
            BitStream(ref s, ref At(ref body, 5), n, width, unchecked((uint)min), true);
            return size;
        }

        // The product uses 64 bits since even a valid managed span can contain over 2^30 bits.
        /// <summary>Counts complete packed words, the five-byte column header and the raw tail.</summary>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="width">The number of bits per integer delta.</param>
        /// <returns>The size in bytes including the column header.</returns>
        private static int ColumnSize(int n, int width) =>
            5 + (int)((((n >> 4) * (long)width + 31) >> 5) * 16) + (n & 15);

        /// <summary>Packs or unpacks integer packets with a common signed base.</summary>
        /// <param name="raw">The uncompressed integer storage.</param>
        /// <param name="coded">The packed column storage.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="width">The number of bits per integer delta.</param>
        /// <param name="origin">The signed column minimum as a wrapping unsigned word.</param>
        /// <param name="encode">True for packing and false for reconstruction.</param>
        private static void BitStream(ref byte raw, ref byte coded, int n, int width, uint origin, bool encode)
        {
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
            {
                VectorColumns(ref raw, ref coded, n, width, origin, encode);
                return;
            }
#endif
            int p = 0, q = 0;
            while (n >= 16)
            {
                int step = n >= 2048 ? 64 : 16, rows = n >= 2048 ? 32 : n / 16;
                for (int j = 0; j < step; j += 4)
                {
                    ulong bits = 0;
                    int used = 0, pos = q + j;
                    for (int r = 0; r < rows; r++)
                    {
                        int offset = p + j + r * step;
                        if (encode)
                        {
                            bits |= (ulong)unchecked(U32(ref raw, offset) - origin) << used;
                            used += width;
                            if (used >= 32)
                            {
                                W32(ref coded, pos, (uint)bits);
                                pos += step;
                                bits >>= 32;
                                used -= 32;
                            }
                        }
                        else
                        {
                            if (used < width)
                            {
                                bits |= (ulong)U32(ref coded, pos) << used;
                                pos += step;
                                used += 32;
                            }
                            W32(ref raw, offset, unchecked(origin + ((uint)bits & ((1u << width) - 1))));
                            bits >>= width;
                            used -= width;
                        }
                    }
                    if (encode && used != 0)
                        W32(ref coded, pos, (uint)bits);
                    if (!encode && bits != 0)
                        ThrowInvalidData();
                }
                p += step * rows;
                n -= step * rows;
                q += step * ((rows * width + 31) / 32);
            }
            if (n == 0)
                return;
            if (encode)
                LuminPackMarshal.CopyBlockUnaligned(ref At(ref coded, q), ref At(ref raw, p), (uint)n);
            else
                LuminPackMarshal.CopyBlockUnaligned(ref At(ref raw, p), ref At(ref coded, q), (uint)n);
        }

#if NET8_0_OR_GREATER
        /// <summary>Each full packet stores 32 rows of 16 deltas. Smaller tails use four lanes.
        /// Portable vector operations also cover hosts with narrower registers.</summary>
        /// <param name="raw">The uncompressed integer storage.</param>
        /// <param name="coded">The packed column storage.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="width">The number of bits per integer delta.</param>
        /// <param name="origin">The signed column minimum as a wrapping unsigned word.</param>
        /// <param name="encode">True for packing and false for reconstruction.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void VectorColumns(ref byte raw, ref byte coded, int n, int width, uint origin, bool encode)
        {
            while (n >= 2048)
            {
                if (encode)
                    Pack512(ref raw, ref coded, width, origin);
                else
                    Unpack512(ref coded, ref raw, width, origin);
                raw = ref At(ref raw, 2048);
                coded = ref At(ref coded, 64 * width);
                n -= 2048;
            }
            int bit = 0;
            var bias = Vector128.Create(origin);
            if (encode)
            {
                var acc = Vector128<uint>.Zero;
                for (; n >= 16; n -= 16, raw = ref At(ref raw, 16))
                {
                    var value = Unsafe.ReadUnaligned<Vector128<uint>>(ref raw) - bias;
                    acc |= value << bit;
                    bit += width;
                    if (bit < 32)
                        continue;
                    Unsafe.WriteUnaligned(ref coded, acc);
                    coded = ref At(ref coded, 16);
                    bit -= 32;
                    acc = bit == 0 ? Vector128<uint>.Zero : value >> (width - bit);
                }
                if (bit != 0)
                {
                    Unsafe.WriteUnaligned(ref coded, acc);
                    coded = ref At(ref coded, 16);
                }
                if (n > 0)
                    LuminPackMarshal.CopyBlockUnaligned(ref coded, ref raw, (uint)n);
            }
            else
            {
                var mask = Vector128.Create((1u << width) - 1);
                for (; n >= 16; n -= 16, raw = ref At(ref raw, 16))
                {
                    var value = Unsafe.ReadUnaligned<Vector128<uint>>(ref coded) >> bit;
                    bit += width;
                    if (bit >= 32)
                    {
                        coded = ref At(ref coded, 16);
                        bit -= 32;
                        if (bit > 0)
                            value |= Unsafe.ReadUnaligned<Vector128<uint>>(ref coded) << (width - bit);
                    }
                    Unsafe.WriteUnaligned(ref raw, (value & mask) + bias);
                }
                if (bit != 0)
                {
                    if ((Unsafe.ReadUnaligned<Vector128<uint>>(ref coded) >> bit) != Vector128<uint>.Zero)
                        ThrowInvalidData();
                    coded = ref At(ref coded, 16);
                }
                if (n > 0)
                    LuminPackMarshal.CopyBlockUnaligned(ref raw, ref coded, (uint)n);
            }
        }

        /// <summary>Packs thirty-two rows of sixteen unsigned deltas.</summary>
        /// <param name="src">The first input byte.</param>
        /// <param name="dst">The first destination byte.</param>
        /// <param name="width">The number of bits per integer delta.</param>
        /// <param name="origin">The signed column minimum as a wrapping unsigned word.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Pack512(ref byte src, ref byte dst, int width, uint origin)
        {
            var bias = Vector512.Create(origin);
            int bit = 0;
            var acc = Vector512<uint>.Zero;
            for (int j = 0; j < 32; j++, src = ref At(ref src, 64))
            {
                var value = Unsafe.ReadUnaligned<Vector512<uint>>(ref src) - bias;
                acc |= value << bit;
                bit += width;
                if (bit >= 32)
                {
                    Unsafe.WriteUnaligned(ref dst, acc);
                    dst = ref At(ref dst, 64);
                    bit -= 32;
                    acc = bit > 0 ? value >> (width - bit) : Vector512<uint>.Zero;
                }
            }
        }

        /// <summary>Reconstructs thirty-two rows of sixteen integer words.</summary>
        /// <param name="src">The first input byte.</param>
        /// <param name="dst">The first destination byte.</param>
        /// <param name="width">The number of bits per integer delta.</param>
        /// <param name="origin">The signed column minimum as a wrapping unsigned word.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void Unpack512(ref byte src, ref byte dst, int width, uint origin)
        {
            var bias = Vector512.Create(origin);
            int bit = 0;
            var mask = Vector512.Create((1u << width) - 1);
            for (int j = 0; j < 32; j++, dst = ref At(ref dst, 64))
            {
                var value = Unsafe.ReadUnaligned<Vector512<uint>>(ref src) >> bit;
                bit += width;
                if (bit >= 32)
                {
                    src = ref At(ref src, 64);
                    bit -= 32;
                    if (bit != 0)
                    {
                        value |= Unsafe.ReadUnaligned<Vector512<uint>>(ref src) << (width - bit);
                    }
                }
                Unsafe.WriteUnaligned(ref dst, (value & mask) + bias);
            }
        }

#endif
    }
}
