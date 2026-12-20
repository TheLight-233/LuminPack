#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps the exact AVX2 feature query.</summary>
    internal static unsafe class Avx2
    {
        /// <summary>Moves the lower half into the high half with a cleared first lane group.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param>
        /// <param name="control">Constant 0x08.</param><returns>Shifted halves.</returns>
        internal static Vector256<ushort> Permute2x128(Vector256<ushort> a, Vector256<ushort> b, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<ushort> { Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 0x08) };
            return Vector256.Create(default, a.GetLower());
        }

        /// <summary>Concatenates matching halves and extracts their fourteen-byte shifted window.</summary>
        /// <param name="a">High bytes.</param><param name="b">Low bytes.</param><param name="shift">Constant 14.</param>
        /// <returns>The previous UTF-16 code unit for each lane.</returns>
        internal static Vector256<byte> AlignRight(Vector256<byte> a, Vector256<byte> b, byte shift)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte> { Value = X86.Avx2.mm256_alignr_epi8(a.Value, b.Value, 14) };
            Vector256<byte> result = default;
            for (int i = 0; i < 32; i++)
                ((byte*)&result)[i] = (i & 15) < 2 ? b.GetElement(i + 14) : a.GetElement(i - 2);
            return result;
        }

        internal static bool IsSupported => X86.Avx2.IsAvx2Supported;

        /// <summary>Interleaves the low half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector256<T> UnpackLow<T>(Vector256<T> a, Vector256<T> b) where T : unmanaged
        {
            if (!X86.Avx2.IsAvx2Supported)
                return Vector256.Create(Sse2.UnpackLow(a.GetLower(), b.GetLower()), Sse2.UnpackLow(a.GetUpper(), b.GetUpper()));
            return new Vector256<T>
            {
                Value = sizeof(T) switch
                {
                    1 => X86.Avx2.mm256_unpacklo_epi8(a.Value, b.Value),
                    2 => X86.Avx2.mm256_unpacklo_epi16(a.Value, b.Value),
                    4 => X86.Avx2.mm256_unpacklo_epi32(a.Value, b.Value),
                    _ => X86.Avx2.mm256_unpacklo_epi64(a.Value, b.Value)
                }
            };
        }

        /// <summary>Interleaves the high half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector256<T> UnpackHigh<T>(Vector256<T> a, Vector256<T> b) where T : unmanaged
        {
            if (!X86.Avx2.IsAvx2Supported)
                return Vector256.Create(Sse2.UnpackHigh(a.GetLower(), b.GetLower()), Sse2.UnpackHigh(a.GetUpper(), b.GetUpper()));
            return new Vector256<T>
            {
                Value = sizeof(T) switch
                {
                    1 => X86.Avx2.mm256_unpackhi_epi8(a.Value, b.Value),
                    2 => X86.Avx2.mm256_unpackhi_epi16(a.Value, b.Value),
                    4 => X86.Avx2.mm256_unpackhi_epi32(a.Value, b.Value),
                    _ => X86.Avx2.mm256_unpackhi_epi64(a.Value, b.Value)
                }
            };
        }


        /// <summary>Adds wrapping unsigned words.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<uint> Add(Vector256<uint> a, Vector256<uint> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<uint>
                {
                    Value = X86.Avx2.mm256_add_epi32(a.Value, b.Value)
                };
            v256 result = default;
            for (int i = 0; i < 8; i++)
                ((uint*)&result)[i] = a.GetElement(i) + b.GetElement(i);
            return new Vector256<uint>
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
        internal static Vector256<T> And<T>(Vector256<T> a, Vector256<T> b)
            where T : unmanaged => a & b;

        /// <summary>Compares lanes for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> CompareEqual<T>(Vector256<T> a, Vector256<T> b)
            where T : unmanaged => Vector256.Equals(a, b);

        /// <summary>Compares signed lanes.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The signed comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<short> CompareGreaterThan(Vector256<short> a, Vector256<short> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<short>
                {
                    Value = X86.Avx2.mm256_cmpgt_epi16(a.Value, b.Value)
                };
            v256 result = default;
            for (int i = 0; i < 16; i++)
                ((short*)&result)[i] = a.GetElement(i) > b.GetElement(i) ? (short)(-1) : (short)0;
            return new Vector256<short>
            {
                Value = result
            };
        }

        /// <summary>Compares signed lanes.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The signed comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<int> CompareGreaterThan(Vector256<int> a, Vector256<int> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<int>
                {
                    Value = X86.Avx2.mm256_cmpgt_epi32(a.Value, b.Value)
                };
            v256 result = default;
            for (int i = 0; i < 8; i++)
                ((int*)&result)[i] = a.GetElement(i) > b.GetElement(i) ? (int)(-1) : (int)0;
            return new Vector256<int>
            {
                Value = result
            };
        }

        /// <summary>Zero-extends sixteen bytes into sixteen signed word lanes.</summary>
        /// <param name="value">The input bytes.</param>
        /// <returns>The widened nonnegative words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<short> ConvertToVector256Int16(Vector128<byte> value) =>
            Vector256.WidenLower(Vector256.Create(value, default(Vector128<byte>))).AsInt16();

        /// <summary>Decodes one half selector.</summary>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <param name="index">Control nibble.</param>
        /// <returns>Selected half.</returns>
        private static Vector128<ulong> Half(Vector256<ulong> a, Vector256<ulong> b, int index)
        {
            if ((index & 8) != 0)
                return default;
            var pair = (index & 2) == 0 ? a : b;
            return (index & 1) == 0 ? pair.GetLower() : pair.GetUpper();
        }

        /// <summary>Extracts byte sign bits.</summary>
        /// <param name="a">Input.</param>
        /// <returns>The byte mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int MoveMask(Vector256<byte> a) => (int)a.ExtractMostSignificantBits();

        /// <summary>Multiplies the even unsigned lanes, keeping both halves of each product.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Four widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ulong> Multiply(Vector256<uint> a, Vector256<uint> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<ulong>
                {
                    Value = X86.Avx2.mm256_mul_epu32(a.Value, b.Value)
                };
            return Vector256.Create(Sse2.Multiply(a.GetLower(), b.GetLower()), Sse2.Multiply(a.GetUpper(), b.GetUpper()));
        }

        /// <summary>Combines vector bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Or<T>(Vector256<T> a, Vector256<T> b)
            where T : unmanaged => a | b;

        /// <summary>Packs signed words with unsigned saturation in native lane order.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The packed bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> PackUnsignedSaturate(Vector256<short> a, Vector256<short> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte>
                {
                    Value = X86.Avx2.mm256_packus_epi16(a.Value, b.Value)
                };
            v256 result = default;
            for (int h = 0; h < 2; h++)
                for (int i = 0; i < 8; i++)
                {
                    int x = a.GetElement(h * 8 + i), y = b.GetElement(h * 8 + i);
                    ((byte*)&result)[h * 16 + i] = (byte)(x < 0 ? 0 : x > 255 ? 255 : x);
                    ((byte*)&result)[h * 16 + i + 8] = (byte)(y < 0 ? 0 : y > 255 ? 255 : y);
                }

            return new Vector256<byte>
            {
                Value = result
            };
        }

        /// <summary>Chooses or zeroes two independent halves.</summary>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <param name="control">Half selectors.</param>
        /// <returns>Combined halves.</returns>
        internal static Vector256<ulong> Permute2x128(Vector256<ulong> a, Vector256<ulong> b, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (control == 0x20)
                    return new Vector256<ulong>
                    {
                        Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 0x20)
                    };
                if (control == 0x31)
                    return new Vector256<ulong>
                    {
                        Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 0x31)
                    };
            }

            return Vector256.Create(Half(a, b, control), Half(a, b, control >> 4));
        }

        /// <summary>Permutes four 64-bit lanes.</summary>
        /// <param name="a">Input.</param>
        /// <param name="control">Lane selectors.</param>
        /// <returns>The permuted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ulong> Permute4x64(Vector256<ulong> a, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (control == 0x4E)
                    return new Vector256<ulong>
                    {
                        Value = X86.Avx2.mm256_permute4x64_epi64(a.Value, 0x4E)
                    };
                if (control == 0xD8)
                    return new Vector256<ulong>
                    {
                        Value = X86.Avx2.mm256_permute4x64_epi64(a.Value, 0xD8)
                    };
            }

            v256 result = default;
            for (int i = 0; i < 4; i++)
                KernelMemory.WriteUnaligned((byte*)&result + i * sizeof(ulong), a.GetElement((control >> (i * 2)) & 3));
            return new Vector256<ulong>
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
        internal static Vector256<T> ShiftLeftLogical<T>(Vector256<T> a, byte count)
            where T : unmanaged => a << count;

        /// <summary>Shifts integer lanes logically.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">Input.</param>
        /// <param name="count">Bit count.</param>
        /// <returns>The shifted lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> ShiftRightLogical<T>(Vector256<T> a, byte count)
            where T : unmanaged => a >> count;

        /// <summary>Permutes four 32-bit lanes independently in each half.</summary>
        /// <param name="a">Input.</param>
        /// <param name="control">Lane selectors.</param>
        /// <returns>The permuted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<uint> Shuffle(Vector256<uint> a, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (control == 0x39)
                    return new Vector256<uint>
                    {
                        Value = X86.Avx2.mm256_shuffle_epi32(a.Value, 0x39)
                    };
                if (control == 0x4E)
                    return new Vector256<uint>
                    {
                        Value = X86.Avx2.mm256_shuffle_epi32(a.Value, 0x4E)
                    };
                if (control == 0x93)
                    return new Vector256<uint>
                    {
                        Value = X86.Avx2.mm256_shuffle_epi32(a.Value, 0x93)
                    };
            }

            return Vector256.Create(Sse2.Shuffle(a.GetLower(), control), Sse2.Shuffle(a.GetUpper(), control));
        }

        /// <summary>Shuffles bytes independently in each 128-bit lane.</summary>
        /// <param name="a">Input.</param>
        /// <param name="mask">Byte selectors.</param>
        /// <returns>The selected bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> Shuffle(Vector256<byte> a, Vector256<byte> mask)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte>
                {
                    Value = X86.Avx2.mm256_shuffle_epi8(a.Value, mask.Value)
                };
            return Vector256.Create(Ssse3.Shuffle(a.GetLower(), mask.GetLower()), Ssse3.Shuffle(a.GetUpper(), mask.GetUpper()));
        }

        /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param>
        /// <param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes.</returns>
        internal static Vector256<ulong> UnpackHigh(Vector256<ulong> a, Vector256<ulong> b) =>
            X86.Avx2.IsAvx2Supported ? new Vector256<ulong>
        {
            Value = X86.Avx2.mm256_unpackhi_epi64(a.Value, b.Value)
        }

        : Vector256.Create(a.GetElement(1), b.GetElement(1), a.GetElement(3), b.GetElement(3));

        /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param>
        /// <param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes.</returns>
        internal static Vector256<ulong> UnpackLow(Vector256<ulong> a, Vector256<ulong> b) =>
            X86.Avx2.IsAvx2Supported ? new Vector256<ulong>
        {
            Value = X86.Avx2.mm256_unpacklo_epi64(a.Value, b.Value)
        }

        : Vector256.Create(a.GetElement(0), b.GetElement(0), a.GetElement(2), b.GetElement(2));

        /// <summary>Combines vector bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Xor<T>(Vector256<T> a, Vector256<T> b)
            where T : unmanaged => a ^ b;

        /// <summary>Swaps the two halves for the grouped byte shuffle.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param>
        /// <param name="control">Constant one.</param><returns>High then low half of the first input.</returns>
        internal static Vector256<byte> Permute2x128(Vector256<byte> a, Vector256<byte> b, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte> { Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 1) };
            return Vector256.Create(a.GetUpper(), a.GetLower());
        }

        /// <summary>Permutes eight signed words across the register.</summary>
        /// <param name="a">Source.</param><param name="indices">Word indices.</param><returns>Selected words.</returns>
        internal static Vector256<int> PermuteVar8x32(Vector256<int> a, Vector256<int> indices)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<int> { Value = X86.Avx2.mm256_permutevar8x32_epi32(a.Value, indices.Value) };
            Vector256<int> result = default;
            for (int i = 0; i < 8; i++)
                ((int*)&result)[i] = a.GetElement(indices.GetElement(i) & 7);
            return result;
        }

        /// <summary>Selects each byte by the high bit of its mask.</summary>
        /// <param name="a">Clear lanes.</param><param name="b">Set lanes.</param>
        /// <param name="mask">Selection bits.</param><returns>Combined bytes.</returns>
        internal static Vector256<byte> BlendVariable(Vector256<byte> a, Vector256<byte> b, Vector256<byte> mask)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte> { Value = X86.Avx2.mm256_blendv_epi8(a.Value, b.Value, mask.Value) };
            Vector256<byte> result = default;
            for (int i = 0; i < 32; i++)
                ((byte*)&result)[i] = mask.GetElement(i) >= 128 ? b.GetElement(i) : a.GetElement(i);
            return result;
        }
    }
}
#endif
