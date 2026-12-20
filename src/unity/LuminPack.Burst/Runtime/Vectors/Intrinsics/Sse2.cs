#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps the exact SSE2 feature query.</summary>
    internal static unsafe class Sse2
    {
        internal static bool IsSupported => X86.Sse2.IsSse2Supported;

        /// <summary>Interleaves the low half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector128<T> UnpackLow<T>(Vector128<T> a, Vector128<T> b) where T : unmanaged
        {
            if (!X86.Sse2.IsSse2Supported)
                return AdvSimd.Arm64.ZipLow(a, b);
            return new Vector128<T>
            {
                Value = sizeof(T) switch
                {
                    1 => X86.Sse2.unpacklo_epi8(a.Value, b.Value),
                    2 => X86.Sse2.unpacklo_epi16(a.Value, b.Value),
                    4 => X86.Sse2.unpacklo_epi32(a.Value, b.Value),
                    _ => X86.Sse2.unpacklo_epi64(a.Value, b.Value)
                }
            };
        }

        /// <summary>Interleaves the high half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector128<T> UnpackHigh<T>(Vector128<T> a, Vector128<T> b) where T : unmanaged
        {
            if (!X86.Sse2.IsSse2Supported)
                return AdvSimd.Arm64.ZipHigh(a, b);
            return new Vector128<T>
            {
                Value = sizeof(T) switch
                {
                    1 => X86.Sse2.unpackhi_epi8(a.Value, b.Value),
                    2 => X86.Sse2.unpackhi_epi16(a.Value, b.Value),
                    4 => X86.Sse2.unpackhi_epi32(a.Value, b.Value),
                    _ => X86.Sse2.unpackhi_epi64(a.Value, b.Value)
                }
            };
        }


        /// <summary>Loads a complete unaligned vector.</summary>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> LoadVector128(uint* source) => Vector128.Load(source);

        /// <summary>Stores a complete unaligned vector.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="value">Vector.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Store(uint* destination, Vector128<uint> value) => value.Store(destination);

        /// <summary>Adds wrapping unsigned words.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Add(Vector128<uint> a, Vector128<uint> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<uint>
                {
                    Value = X86.Sse2.add_epi32(a.Value, b.Value)
                };
            v128 result = default;
            for (int i = 0; i < 4; i++)
                ((uint*)&result)[i] = a.GetElement(i) + b.GetElement(i);
            return new Vector128<uint>
            {
                Value = result
            };
        }

        /// <summary>Combines vector bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> And<T>(Vector128<T> a, Vector128<T> b)
            where T : unmanaged => a & b;

        /// <summary>Compares lanes for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> CompareEqual<T>(Vector128<T> a, Vector128<T> b)
            where T : unmanaged => Vector128.Equals(a, b);

        /// <summary>Compares signed lanes.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The signed comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<short> CompareGreaterThan(Vector128<short> a, Vector128<short> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<short>
                {
                    Value = X86.Sse2.cmpgt_epi16(a.Value, b.Value)
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
                ((short*)&result)[i] = a.GetElement(i) > b.GetElement(i) ? (short)(-1) : (short)0;
            return new Vector128<short>
            {
                Value = result
            };
        }

        /// <summary>Compares signed lanes.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The signed comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<int> CompareGreaterThan(Vector128<int> a, Vector128<int> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<int>
                {
                    Value = X86.Sse2.cmpgt_epi32(a.Value, b.Value)
                };
            v128 result = default;
            for (int i = 0; i < 4; i++)
                ((int*)&result)[i] = a.GetElement(i) > b.GetElement(i) ? (int)(-1) : (int)0;
            return new Vector128<int>
            {
                Value = result
            };
        }

        /// <summary>Extracts byte sign bits.</summary>
        /// <param name="a">Input.</param>
        /// <returns>The byte mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int MoveMask(Vector128<byte> a) => (int)a.ExtractMostSignificantBits();

        /// <summary>Multiplies the even unsigned lanes, keeping both halves of each product.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Two widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ulong> Multiply(Vector128<uint> a, Vector128<uint> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<ulong>
                {
                    Value = X86.Sse2.mul_epu32(a.Value, b.Value)
                };
            return Vector128.Create((ulong)a.Value.UInt0 * b.Value.UInt0, (ulong)a.Value.UInt2 * b.Value.UInt2);
        }

        /// <summary>Combines vector bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Or<T>(Vector128<T> a, Vector128<T> b)
            where T : unmanaged => a | b;

        /// <summary>Packs signed words with unsigned saturation in native lane order.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The packed bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> PackUnsignedSaturate(Vector128<short> a, Vector128<short> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<byte>
                {
                    Value = X86.Sse2.packus_epi16(a.Value, b.Value)
                };
            v128 result = default;
            for (int h = 0; h < 1; h++)
                for (int i = 0; i < 8; i++)
                {
                    int x = a.GetElement(h * 8 + i), y = b.GetElement(h * 8 + i);
                    ((byte*)&result)[h * 16 + i] = (byte)(x < 0 ? 0 : x > 255 ? 255 : x);
                    ((byte*)&result)[h * 16 + i + 8] = (byte)(y < 0 ? 0 : y > 255 ? 255 : y);
                }

            return new Vector128<byte>
            {
                Value = result
            };
        }

        /// <summary>Shifts integer lanes logically.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">Input.</param>
        /// <param name="count">Bit count.</param>
        /// <returns>The shifted lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ShiftLeftLogical<T>(Vector128<T> a, byte count)
            where T : unmanaged => a << count;

        /// <summary>Shifts integer lanes logically.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">Input.</param>
        /// <param name="count">Bit count.</param>
        /// <returns>The shifted lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ShiftRightLogical<T>(Vector128<T> a, byte count)
            where T : unmanaged => a >> count;

        /// <summary>Permutes four 32-bit lanes.</summary>
        /// <param name="a">Input.</param>
        /// <param name="control">Lane selectors.</param>
        /// <returns>The permuted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Shuffle(Vector128<uint> a, byte control)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (control == 0x1B)
                    return new Vector128<uint>
                    {
                        Value = X86.Sse2.shuffle_epi32(a.Value, 0x1B)
                    };
                if (control == 0x39)
                    return new Vector128<uint>
                    {
                        Value = X86.Sse2.shuffle_epi32(a.Value, 0x39)
                    };
                if (control == 0x4E)
                    return new Vector128<uint>
                    {
                        Value = X86.Sse2.shuffle_epi32(a.Value, 0x4E)
                    };
                if (control == 0x93)
                    return new Vector128<uint>
                    {
                        Value = X86.Sse2.shuffle_epi32(a.Value, 0x93)
                    };
            }

            v128 result = default;
            for (int i = 0; i < 4; i++)
                ((uint*)&result)[i] = a.GetElement((control >> (i * 2)) & 3);
            return new Vector128<uint>
            {
                Value = result
            };
        }

        /// <summary>Subtracts unsigned words with saturation.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The differences.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> SubtractSaturate(Vector128<ushort> a, Vector128<ushort> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<ushort>
                {
                    Value = X86.Sse2.subs_epu16(a.Value, b.Value)
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
            {
                int x = a.GetElement(i) - b.GetElement(i);
                ((ushort*)&result)[i] = (ushort)(x > 0 ? x : 0);
            }

            return new Vector128<ushort>
            {
                Value = result
            };
        }

        /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param>
        /// <param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes.</returns>
        internal static Vector128<ulong> UnpackHigh(Vector128<ulong> a, Vector128<ulong> b) =>
            X86.Sse2.IsSse2Supported ? new Vector128<ulong>
        {
            Value = X86.Sse2.unpackhi_epi64(a.Value, b.Value)
        }

        : Vector128.Create(a.GetElement(1), b.GetElement(1));

        /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param>
        /// <param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes.</returns>
        internal static Vector128<ulong> UnpackLow(Vector128<ulong> a, Vector128<ulong> b) =>
            X86.Sse2.IsSse2Supported ? new Vector128<ulong>
        {
            Value = X86.Sse2.unpacklo_epi64(a.Value, b.Value)
        }

        : Vector128.Create(a.GetElement(0), b.GetElement(0));

        /// <summary>Combines vector bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Xor<T>(Vector128<T> a, Vector128<T> b)
            where T : unmanaged => a ^ b;

        /// <summary>Reports 64-bit SSE2 only when the target supports both prerequisites.</summary>
        internal static class X64
        {
            internal static bool IsSupported => KernelMemory.Is64Bit && X86.Sse2.IsSse2Supported;
        }

        /// <summary>Multiplies signed 16-bit lanes and sums adjacent products.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Four signed sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<int> MultiplyAddAdjacent(Vector128<short> a, Vector128<short> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<int> { Value = X86.Sse2.madd_epi16(a.Value, b.Value) };
            v128 result = default;
            for (int i = 0; i < 8; i += 2)
                ((int*)&result)[i / 2] = unchecked(a.GetElement(i) * b.GetElement(i) + a.GetElement(i + 1) * b.GetElement(i + 1));
            return new Vector128<int> { Value = result };
        }

        /// <summary>Narrows two vectors of signed words with saturation.</summary>
        /// <param name="a">Low half.</param>
        /// <param name="b">High half.</param>
        /// <returns>Eight signed 16-bit lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<short> PackSignedSaturate(Vector128<int> a, Vector128<int> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<short> { Value = X86.Sse2.packs_epi32(a.Value, b.Value) };
            v128 result = default;
            for (int i = 0; i < 8; i++)
            {
                int value = i < 4 ? a.GetElement(i) : b.GetElement(i - 4);
                ((short*)&result)[i] = value > short.MaxValue ? short.MaxValue : value < short.MinValue ? short.MinValue : (short)value;
            }
            return new Vector128<short> { Value = result };
        }
    }
}
#endif
