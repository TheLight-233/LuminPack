#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    internal static unsafe partial class Vector128
    {
        /// <summary>Stores two complete words.</summary><param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        internal static void StoreUnsafe(Vector128<ulong> value, ref ulong destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores two complete words.</summary><param name="value">Input.</param>
        /// <param name="destination">Output base.</param><param name="offset">Word offset.</param>
        internal static void StoreUnsafe(Vector128<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        /// <summary>Permutes words with zero for out-of-bounds selectors.</summary>
        /// <param name="source">Input.</param><param name="indices">Word selectors.</param><returns>The selected words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Shuffle(Vector128<uint> source, Vector128<uint> indices)
        {
            if (indices == Create(2u, 3, 0, 1))
            {
                if (Arm.Neon.IsNeonSupported)
                    return new Vector128<uint> { Value = Arm.Neon.vextq_u32(source.Value, source.Value, 2) };
                return Sse2.Shuffle(source, 0x4e);
            }
            if (X86.Sse2.IsSse2Supported && indices == Create(1u, 0, 3, 0))
                return new Vector128<uint> { Value = X86.Sse2.shuffle_epi32(source.Value, 0x31) };
            v128 result = default;
            for (int i = 0; i < 4; i++)
            {
                uint index = indices.GetElement(i);
                if (index < 4)
                    ((uint*)&result)[i] = source.GetElement((int)index);
            }
            return new Vector128<uint> { Value = result };
        }
    }

    internal static unsafe partial class Vector256
    {
        /// <summary>Stores four complete words.</summary><param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        internal static void StoreUnsafe(Vector256<ulong> value, ref ulong destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores four complete words.</summary><param name="value">Input.</param>
        /// <param name="destination">Output base.</param><param name="offset">Word offset.</param>
        internal static void StoreUnsafe(Vector256<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        /// <summary>Permutes words with zero for out-of-bounds selectors.</summary>
        /// <param name="source">Input.</param><param name="indices">Word selectors.</param><returns>The selected words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<uint> Shuffle(Vector256<uint> source, Vector256<uint> indices)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                var selected = X86.Avx2.mm256_permutevar8x32_epi32(source.Value, indices.Value);
                return new Vector256<uint> { Value = selected } & LessThan(indices, Create(8u));
            }
            v256 result = default;
            for (int i = 0; i < 8; i++)
            {
                uint index = indices.GetElement(i);
                if (index < 8)
                    ((uint*)&result)[i] = source.GetElement((int)index);
            }
            return new Vector256<uint> { Value = result };
        }
    }

    internal static unsafe partial class Sse2
    {
        /// <summary>Multiplies the even unsigned lanes, keeping both halves of each product.</summary>
        /// <param name="a">First factors.</param><param name="b">Second factors.</param><returns>Two widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ulong> Multiply(Vector128<uint> a, Vector128<uint> b)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<ulong> { Value = X86.Sse2.mul_epu32(a.Value, b.Value) };
            return Vector128.Create((ulong)a.Value.UInt0 * b.Value.UInt0, (ulong)a.Value.UInt2 * b.Value.UInt2);
        }
    }

    internal static unsafe partial class Avx2
    {
        /// <summary>Multiplies the even unsigned lanes, keeping both halves of each product.</summary>
        /// <param name="a">First factors.</param><param name="b">Second factors.</param><returns>Four widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ulong> Multiply(Vector256<uint> a, Vector256<uint> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<ulong> { Value = X86.Avx2.mm256_mul_epu32(a.Value, b.Value) };
            return Vector256.Create(Sse2.Multiply(a.GetLower(), b.GetLower()), Sse2.Multiply(a.GetUpper(), b.GetUpper()));
        }
    }

    internal static partial class AdvSimd
    {
        /// <summary>Multiplies two pairs of unsigned words into double words.</summary>
        /// <param name="a">First factors.</param><param name="b">Second factors.</param><returns>Two widened products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ulong> MultiplyWideningLower(Vector64<uint> a, Vector64<uint> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<ulong> { Value = Arm.Neon.vmull_u32(new v64(a.Value), new v64(b.Value)) };
            return Vector128.Create((ulong)(uint)a.Value * (uint)b.Value, (a.Value >> 32) * (b.Value >> 32));
        }
    }

    internal unsafe partial struct Vector128<T> where T : unmanaged
    {
        /// <summary>Multiplies integer lanes modulo the lane width.</summary>
        /// <param name="a">First factors.</param><param name="b">Second factors.</param><returns>Low product bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator *(Vector128<T> a, Vector128<T> b)
        {
            if (sizeof(T) == 8 && X86.Sse2.IsSse2Supported)
            {
                var low = X86.Sse2.mul_epu32(a.Value, b.Value);
                var ab = X86.Sse2.mul_epu32(X86.Sse2.srli_epi64(a.Value, 32), b.Value);
                var ba = X86.Sse2.mul_epu32(X86.Sse2.srli_epi64(b.Value, 32), a.Value);
                var high = X86.Sse2.slli_epi64(X86.Sse2.add_epi64(ab, ba), 32);
                return new Vector128<T> { Value = X86.Sse2.add_epi64(low, high) };
            }
            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&a.Value + i, sizeof(T)) *
                    LaneBits.Read((byte*)&b.Value + i, sizeof(T))));
            return new Vector128<T> { Value = result };
        }
    }

    internal unsafe partial struct Vector256<T> where T : unmanaged
    {
        /// <summary>Adds integer lanes modulo the lane width.</summary>
        /// <param name="a">First addends.</param><param name="b">Second addends.</param><returns>The lane sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator +(Vector256<T> a, Vector256<T> b)
        {
            if (sizeof(T) == 8 && X86.Avx2.IsAvx2Supported)
                return new Vector256<T> { Value = X86.Avx2.mm256_add_epi64(a.Value, b.Value) };
            return Vector256.Create(a.GetLower() + b.GetLower(), a.GetUpper() + b.GetUpper());
        }

        /// <summary>Multiplies integer lanes modulo the lane width.</summary>
        /// <param name="a">First factors.</param><param name="b">Second factors.</param><returns>Low product bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator *(Vector256<T> a, Vector256<T> b)
        {
            if (sizeof(T) == 8 && X86.Avx2.IsAvx2Supported)
            {
                var low = X86.Avx2.mm256_mul_epu32(a.Value, b.Value);
                var ab = X86.Avx2.mm256_mul_epu32(X86.Avx2.mm256_srli_epi64(a.Value, 32), b.Value);
                var ba = X86.Avx2.mm256_mul_epu32(X86.Avx2.mm256_srli_epi64(b.Value, 32), a.Value);
                var high = X86.Avx2.mm256_slli_epi64(X86.Avx2.mm256_add_epi64(ab, ba), 32);
                return new Vector256<T> { Value = X86.Avx2.mm256_add_epi64(low, high) };
            }
            return Vector256.Create(a.GetLower() * b.GetLower(), a.GetUpper() * b.GetUpper());
        }
    }
}
#endif
