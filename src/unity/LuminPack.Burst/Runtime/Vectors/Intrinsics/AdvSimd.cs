#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps ARM64 narrowing and table lookup operations used by Core.</summary>
    internal static class AdvSimd
    {
        /// <summary>Saturates signed words into unsigned bytes.</summary>
        /// <param name="value">Input words.</param><returns>Eight bytes.</returns>
        internal static Vector64<byte> ExtractNarrowingSaturateUnsignedLower(Vector128<short> value)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector64<byte> { Value = Arm.Neon.vqmovun_s16(value.Value).ULong0 };
            return Sse2.PackUnsignedSaturate(value, value).GetLower();
        }

        /// <summary>Appends eight narrowed bytes to a lower half.</summary>
        /// <param name="low">First bytes.</param><param name="value">Remaining words.</param><returns>Sixteen bytes.</returns>
        internal static Vector128<byte> ExtractNarrowingSaturateUnsignedUpper(Vector64<byte> low, Vector128<short> value) =>
            Vector128.Create(low, ExtractNarrowingSaturateUnsignedLower(value));

        internal static bool IsSupported => Arm.Neon.IsNeonSupported;

        /// <summary>Truncates each word to its low byte.</summary>
        /// <param name="value">Eight unsigned words.</param>
        /// <returns>The low byte of every lane in order.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector64<byte> ExtractNarrowingLower(Vector128<ushort> value) =>
            Vector128.Narrow(value, default).GetLower();

        /// <summary>Zero-extends the low eight bytes to eight unsigned words.</summary>
        /// <param name="value">Eight bytes.</param>
        /// <returns>Eight widened words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> ZeroExtendWideningLower(Vector64<byte> value) =>
            Vector128.WidenLower(Vector128.Create(value, default));

        /// <summary>Narrows unsigned code units to bytes, saturating values above 255.</summary>
        /// <param name="value">Eight unsigned UTF-16 units.</param>
        /// <returns>Eight saturated bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector64<byte> ExtractNarrowingSaturateLower(Vector128<ushort> value)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector64<byte>
                {
                    Value = Arm.Neon.vqmovn_u16(value.Value).ULong0
                };
            ulong packed = 0;
            for (int i = 0; i < 8; i++)
            {
                uint lane = value.GetElement(i);
                packed |= (ulong)(lane < 256 ? lane : 255) << (8 * i);
            }

            return new Vector64<byte>
            {
                Value = packed
            };
        }

        /// <summary>Appends eight unsigned words saturated to bytes.</summary>
        /// <param name="low">First eight bytes.</param>
        /// <param name="high">Last eight words.</param>
        /// <returns>Sixteen packed bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> ExtractNarrowingSaturateUpper(Vector64<byte> low, Vector128<ushort> high) =>
            Vector128.Create(low, ExtractNarrowingSaturateLower(high));

        /// <summary>Extracts a window across two registers.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <param name="index">First lane.</param>
        /// <returns>The sixteen-byte window.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe Vector128<T> ExtractVector128<T>(Vector128<T> a, Vector128<T> b, int index)
            where T : unmanaged
        {
            int start = sizeof(T) * index;
            if (Arm.Neon.IsNeonSupported)
            {
                if (start == 13)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vextq_u8(a.Value, b.Value, 13)
                    };
                if (start == 14)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vextq_u8(a.Value, b.Value, 14)
                    };
                if (start == 15)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vextq_u8(a.Value, b.Value, 15)
                    };
            }

            var both = new v256(a.Value, b.Value);
            return KernelMemory.ReadUnaligned<Vector128<T>>((byte*)&both + start);
        }

        /// <summary>Multiplies two pairs of unsigned words into double words.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Two widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ulong> MultiplyWideningLower(Vector64<uint> a, Vector64<uint> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<ulong>
                {
                    Value = Arm.Neon.vmull_u32(new v64(a.Value), new v64(b.Value))
                };
            return Vector128.Create((ulong)(uint)a.Value * (uint)b.Value, (a.Value >> 32) * (b.Value >> 32));
        }

        /// <summary>Shifts words and keeps their low bytes.</summary>
        /// <param name="a">Input words.</param>
        /// <param name="shift">Bit count.</param>
        /// <returns>Eight bytes.</returns>
        internal static Vector64<byte> ShiftRightLogicalNarrowingLower(Vector128<ushort> a, byte shift) =>
            Vector128.Narrow(a >> shift, default).GetLower();

        /// <summary>Appends the low bytes of shifted words.</summary>
        /// <param name="low">Initial bytes.</param>
        /// <param name="b">Input words.</param>
        /// <param name="shift">Bit count.</param>
        /// <returns>Sixteen bytes.</returns>
        internal static Vector128<byte> ShiftRightLogicalNarrowingUpper(Vector64<byte> low, Vector128<ushort> b, byte shift) =>
            Vector128.Create(low, ShiftRightLogicalNarrowingLower(b, shift));

        /// <summary>Multiplies byte lanes modulo 256.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Low eight bits of each product.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Multiply(Vector128<byte> a, Vector128<byte> b) => a * b;

        /// <summary>Exposes the exact 64-bit Neon execution requirement.</summary>
        internal static unsafe class Arm64
        {
            /// <summary>Reduces eight unsigned words to their maximum.</summary>
            /// <param name="value">The input words.</param>
            /// <returns>The maximum in the first lane.</returns>
            internal static Vector64<ushort> MaxAcross(Vector128<ushort> value)
            {
                if (IsSupported)
                    return new Vector64<ushort> { Value = Arm.Neon.vmaxvq_u16(value.Value) };
                ushort maximum = 0;
                for (int i = 0; i < 8; i++)
                {
                    ushort lane = value.GetElement(i);
                    if (lane > maximum)
                        maximum = lane;
                }
                return new Vector64<ushort> { Value = maximum };
            }

            internal static bool IsSupported => KernelMemory.Is64Bit && Arm.Neon.IsNeonSupported;

            /// <summary>Reads three interleaved vectors with exactly three bounded loads.</summary>
            /// <param name="input">Forty-eight readable bytes.</param>
            /// <returns>The three streams in lane order.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static (Vector128<byte>, Vector128<byte>, Vector128<byte>) Load3xVector128AndUnzip(byte* input)
            {
                var a = Vector128.LoadUnsafe(ref *input);
                var b = Vector128.LoadUnsafe(ref *input, 16);
                var c = Vector128.LoadUnsafe(ref *input, 32);
                var indices = Vector128.Create((byte)0, 3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45);
                return (Lookup3(a, b, c, indices), Lookup3(a, b, c, indices + Vector128.Create((byte)1)),
                    Lookup3(a, b, c, indices + Vector128.Create((byte)2)));
            }

            /// <summary>Interleaves three byte streams into exactly three adjacent stores.</summary>
            /// <param name="output">Forty-eight writable bytes.</param>
            /// <param name="data">Three byte vectors.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static void StoreVectorAndZip(byte* output, (Vector128<byte>, Vector128<byte>, Vector128<byte>) data)
            {
                var low = Vector128.Create((byte)0, 16, 32, 1, 17, 33, 2, 18, 34, 3, 19, 35, 4, 20, 36, 5);
                var mid = Vector128.Create((byte)21, 37, 6, 22, 38, 7, 23, 39, 8, 24, 40, 9, 25, 41, 10, 26);
                var high = Vector128.Create((byte)42, 11, 27, 43, 12, 28, 44, 13, 29, 45, 14, 30, 46, 15, 31, 47);
                Lookup3(data.Item1, data.Item2, data.Item3, low).StoreUnsafe(ref *output);
                Lookup3(data.Item1, data.Item2, data.Item3, mid).StoreUnsafe(ref *output, 16);
                Lookup3(data.Item1, data.Item2, data.Item3, high).StoreUnsafe(ref *output, 32);
            }

            /// <summary>Sums signed short lanes modulo the lane width.</summary>
            /// <param name="value">Input.</param><returns>The low signed sum.</returns>
            internal static Vector64<short> AddAcross(Vector128<short> value) =>
                new Vector64<short> { Value = AddAcross(value.AsUInt16()).Value };

            /// <summary>Sums unsigned word lanes.</summary>
            /// <param name="value">Eight words.</param>
            /// <returns>Low word of the sum.</returns>
            internal static Vector64<ushort> AddAcross(Vector128<ushort> value)
            {
                // Burst needs a separate feature branch to recognize Neon in unoptimized Editor IL.
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector64<ushort>
                        {
                            Value = Arm.Neon.vaddvq_u16(value.Value)
                        };
                }
                uint sum = 0;
                for (int i = 0; i < 8; i++)
                    sum += value.GetElement(i);
                return new Vector64<ushort>
                {
                    Value = unchecked((ushort)sum)
                };
            }

            /// <summary>Sums signed byte lanes.</summary>
            /// <param name="value">Eight bytes.</param>
            /// <returns>Low byte of the sum.</returns>
            internal static Vector64<sbyte> AddAcross(Vector64<sbyte> value)
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector64<sbyte>
                        {
                            Value = unchecked((byte)Arm.Neon.vaddv_s8(new v64(value.Value)))
                        };
                }
                int sum = 0;
                for (int i = 0; i < 8; i++)
                    sum += (sbyte)(value.Value >> (i * 8));
                return new Vector64<sbyte>
                {
                    Value = unchecked((byte)sum)
                };
            }

            /// <summary>Sums signed byte lanes.</summary>
            /// <param name="value">Sixteen bytes.</param>
            /// <returns>Low byte of the sum.</returns>
            internal static Vector64<sbyte> AddAcross(Vector128<sbyte> value)
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector64<sbyte>
                        {
                            Value = unchecked((byte)Arm.Neon.vaddvq_s8(value.Value))
                        };
                }
                return new Vector64<sbyte>
                {
                    Value = unchecked((byte)(AddAcross(value.GetLower()).Value + AddAcross(value.GetUpper()).Value))
                };
            }

            /// <summary>Reduces adjacent pairs in each input and concatenates the results.</summary>
            /// <param name="a">First sixteen bytes.</param>
            /// <param name="b">Next sixteen bytes.</param>
            /// <returns>Sixteen pairwise sums.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<byte> AddPairwise(Vector128<byte> a, Vector128<byte> b)
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector128<byte>
                        {
                            Value = Arm.Neon.vpaddq_u8(a.Value, b.Value)
                        };
                }
                v128 result = default;
                for (int i = 0; i < 8; i++)
                {
                    ((byte*)&result)[i] = unchecked((byte)(a.GetElement(i * 2) + a.GetElement(i * 2 + 1)));
                    ((byte*)&result)[8 + i] = unchecked((byte)(b.GetElement(i * 2) + b.GetElement(i * 2 + 1)));
                }

                return new Vector128<byte>
                {
                    Value = result
                };
            }

            /// <summary>Adds adjacent word pairs.</summary>
            /// <param name="a">First vector.</param>
            /// <param name="b">Second vector.</param>
            /// <returns>Eight sums.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<ushort> AddPairwise(Vector128<ushort> a, Vector128<ushort> b)
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector128<ushort>
                        {
                            Value = Arm.Neon.vpaddq_u16(a.Value, b.Value)
                        };
                }
                v128 result = default;
                for (int i = 0; i < 4; i++)
                {
                    ((ushort*)&result)[i] = unchecked((ushort)(a.GetElement(2 * i) + a.GetElement(2 * i + 1)));
                    ((ushort*)&result)[4 + i] = unchecked((ushort)(b.GetElement(2 * i) + b.GetElement(2 * i + 1)));
                }

                return new Vector128<ushort>
                {
                    Value = result
                };
            }

            /// <summary>Looks up a byte from three adjacent tables with zero outside their combined range.</summary>
            /// <param name="a">First table.</param>
            /// <param name="b">Second table.</param>
            /// <param name="c">Third table.</param>
            /// <param name="indices">Byte indices.</param>
            /// <returns>Selected bytes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static Vector128<byte> Lookup3(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, Vector128<byte> indices) =>
                VectorTableLookup(a, indices) | VectorTableLookup(b,
                indices - Vector128.Create((byte)16)) | VectorTableLookup(c, indices - Vector128.Create((byte)32));

            /// <summary>Collects even byte lanes in input order.</summary>
            /// <param name="a">First vector.</param>
            /// <param name="b">Second vector.</param>
            /// <returns>Sixteen bytes.</returns>
            internal static Vector128<byte> UnzipEven(Vector128<byte> a, Vector128<byte> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<byte>
            {
                Value = Arm.Neon.vuzp1q_u8(a.Value, b.Value)
            }

            : Vector128.Narrow(a.AsUInt16(), b.AsUInt16());

            /// <summary>Collects odd byte lanes in input order.</summary>
            /// <param name="a">First vector.</param>
            /// <param name="b">Second vector.</param>
            /// <returns>Sixteen bytes.</returns>
            internal static Vector128<byte> UnzipOdd(Vector128<byte> a, Vector128<byte> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<byte>
            {
                Value = Arm.Neon.vuzp2q_u8(a.Value, b.Value)
            }

            : Vector128.Narrow(a.AsUInt16() >> 8, b.AsUInt16() >> 8);

            /// <summary>Selects in-range table bytes and zeroes all other indices.</summary>
            /// <param name="source">Table.</param>
            /// <param name="indices">Selectors.</param>
            /// <returns>The selected bytes.</returns>
            internal static Vector128<byte> VectorTableLookup(Vector128<byte> source, Vector128<byte> indices)
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                        return new Vector128<byte>
                        {
                            Value = Arm.Neon.vqtbl1q_u8(source.Value, indices.Value)
                        };
                }

                v128 result = default;
                for (int i = 0; i < 16; i++)
                {
                    byte index = indices.GetElement(i);
                    ((byte*)&result)[i] = index < 16 ? source.GetElement(index) : (byte)0;
                }

                return new Vector128<byte>
                {
                    Value = result
                };
            }

            /// <summary>Looks up indices in a four-register byte table with zero for out-of-range lanes.</summary>
            /// <param name="tables">Consecutive tables.</param><param name="indices">Byte selectors.</param>
            /// <returns>Selected bytes.</returns>
            internal static Vector128<byte> VectorTableLookup(
                (Vector128<byte>, Vector128<byte>, Vector128<byte>, Vector128<byte>) tables, Vector128<byte> indices) =>
                VectorTableLookup((tables.Item1, tables.Item2), indices) |
                VectorTableLookup((tables.Item3, tables.Item4), indices - Vector128.Create((byte)32));

            /// <summary>Looks up a byte in two consecutive tables, clearing out-of-range selectors.</summary>
            /// <param name="tables">Two sixteen-byte tables.</param>
            /// <param name="indices">Byte selectors.</param>
            /// <returns>Sixteen selected bytes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<byte> VectorTableLookup((Vector128<byte>, Vector128<byte>) tables, Vector128<byte> indices) =>
                VectorTableLookup(tables.Item1, indices) | VectorTableLookup(tables.Item2, indices - Vector128.Create((byte)16));

            /// <summary>Interleaves the selected halves.</summary>
            /// <typeparam name="T">Integer lane type.</typeparam>
            /// <param name="a">Even lanes.</param>
            /// <param name="b">Odd lanes.</param>
            /// <param name="high">Use upper halves.</param>
            /// <returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static Vector128<T> Zip<T>(Vector128<T> a, Vector128<T> b, bool high)
                where T : unmanaged
            {
                if (Arm.Neon.IsNeonSupported)
                {
                    if (KernelMemory.Is64Bit)
                    {
                        if (sizeof(T) == 1)
                            return new Vector128<T>
                            {
                                Value = high ? Arm.Neon.vzip2q_u8(a.Value, b.Value) : Arm.Neon.vzip1q_u8(a.Value, b.Value)
                            };
                        if (sizeof(T) == 2)
                            return new Vector128<T>
                            {
                                Value = high ? Arm.Neon.vzip2q_u16(a.Value, b.Value) : Arm.Neon.vzip1q_u16(a.Value, b.Value)
                            };
                        if (sizeof(T) == 4)
                            return new Vector128<T>
                            {
                                Value = high ? Arm.Neon.vzip2q_u32(a.Value, b.Value) : Arm.Neon.vzip1q_u32(a.Value, b.Value)
                            };
                    }
                }

                v128 result = default;
                int start = high ? 8 / sizeof(T) : 0;
                for (int i = 0; i < 8 / sizeof(T); i++)
                {
                    KernelMemory.WriteUnaligned((byte*)&result + 2 * i * sizeof(T), a.GetElement(start + i));
                    KernelMemory.WriteUnaligned((byte*)&result + (2 * i + 1) * sizeof(T), b.GetElement(start + i));
                }

                return new Vector128<T>
                {
                    Value = result
                };
            }

            /// <summary>Interleaves the high lanes.</summary>
            /// <typeparam name="T">Integer lane type.</typeparam>
            /// <param name="a">Even lanes.</param>
            /// <param name="b">Odd lanes.</param>
            /// <returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<T> ZipHigh<T>(Vector128<T> a, Vector128<T> b)
                where T : unmanaged => Zip(a, b, true);

            /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
            /// <param name="a">Even lanes.</param>
            /// <param name="b">Odd lanes.</param>
            /// <returns>Interleaved lanes.</returns>
            internal static Vector128<ulong> ZipHigh(Vector128<ulong> a, Vector128<ulong> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<ulong>
            {
                Value = Arm.Neon.vzip2q_u64(a.Value, b.Value)
            }

            : Vector128.Create(a.GetElement(1), b.GetElement(1));

            /// <summary>Interleaves the low lanes.</summary>
            /// <typeparam name="T">Integer lane type.</typeparam>
            /// <param name="a">Even lanes.</param>
            /// <param name="b">Odd lanes.</param>
            /// <returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<T> ZipLow<T>(Vector128<T> a, Vector128<T> b)
                where T : unmanaged => Zip(a, b, false);

            /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
            /// <param name="a">Even lanes.</param>
            /// <param name="b">Odd lanes.</param>
            /// <returns>Interleaved lanes.</returns>
            internal static Vector128<ulong> ZipLow(Vector128<ulong> a, Vector128<ulong> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<ulong>
            {
                Value = Arm.Neon.vzip1q_u64(a.Value, b.Value)
            }

            : Vector128.Create(a.GetElement(0), b.GetElement(0));

            /// <summary>Adds neighboring 32-bit lanes from each input.</summary>
            /// <param name="a">First two sums.</param>
            /// <param name="b">Last two sums.</param>
            /// <returns>Four pair sums.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<uint> AddPairwise(Vector128<uint> a, Vector128<uint> b)
            {
                if (Arm.Neon.IsNeonSupported)
                    return new Vector128<uint> { Value = Arm.Neon.vpaddq_u32(a.Value, b.Value) };
                return Vector128.Create(a.GetElement(0) + a.GetElement(1), a.GetElement(2) + a.GetElement(3),
                    b.GetElement(0) + b.GetElement(1), b.GetElement(2) + b.GetElement(3));
            }
        }
    }
}
#endif
