#if LUMINPACK_BURST
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    internal unsafe partial struct Vector128<T> where T : unmanaged
    {
        /// <summary>Views the same bits as single precision lanes.</summary><returns>Unchanged storage.</returns>
        internal Vector128<float> AsSingle() => new Vector128<float> { Value = Value };
    }

    internal unsafe partial struct Vector512<T> where T : unmanaged
    {
        /// <summary>Stores both halves starting at the first lane.</summary><param name="destination">Output.</param>
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores both halves at the specified lane offset.</summary>
        /// <param name="destination">Output.</param><param name="offset">Lane offset.</param>
        internal void StoreUnsafe(ref T destination, nuint offset)
        {
            Low.StoreUnsafe(ref destination, offset);
            High.StoreUnsafe(ref destination, offset + (nuint)Vector256<T>.Count);
        }
    }

    internal static unsafe partial class Vector256
    {
        /// <summary>Permutes pairs of adjacent 32-bit lanes as one 64-bit lane.</summary>
        /// <param name="value">Input.</param><param name="indices">Selectors.</param><returns>Selected lanes.</returns>
        internal static Vector256<ulong> Shuffle(Vector256<ulong> value, Vector256<ulong> indices)
        {
            if (X86.Avx2.IsAvx2Supported && indices.GetElement(0) == 3 && indices.GetElement(1) == 2 &&
                indices.GetElement(2) == 1 && indices.GetElement(3) == 0)
                return new Vector256<ulong> { Value = X86.Avx2.mm256_permute4x64_epi64(value.Value, 0x1B) };
            v256 result = default;
            for (int i = 0; i < 4; i++)
            {
                ulong index = indices.GetElement(i);
                if (index < 4)
                    ((ulong*)&result)[i] = value.GetElement((int)index);
            }
            return new Vector256<ulong> { Value = result };
        }
    }

    internal static partial class Vector512
    {
        /// <summary>Permutes both halves using full-vector selectors.</summary>
        /// <typeparam name="T">Unsigned integer lane type.</typeparam>
        /// <param name="value">Input.</param><param name="indices">Selectors.</param><returns>Selected lanes.</returns>
        internal static unsafe Vector512<T> Shuffle<T>(Vector512<T> value, Vector512<T> indices) where T : unmanaged
        {
            Vector512<T> result = default;
            ref T output = ref KernelMemory.As<Vector512<T>, T>(ref result);
            for (int i = 0; i < Vector512<T>.Count; i++)
            {
                T lane = indices.GetElement(i);
                ulong index = sizeof(T) == 1 ? KernelMemory.As<T, byte>(ref lane) :
                    sizeof(T) == 2 ? KernelMemory.As<T, ushort>(ref lane) :
                    sizeof(T) == 4 ? KernelMemory.As<T, uint>(ref lane) : KernelMemory.As<T, ulong>(ref lane);
                if (index < (ulong)Vector512<T>.Count)
                    KernelMemory.Add(ref output, i) = value.GetElement((int)index);
            }
            return result;
        }

        /// <summary>Stores a full pair of vectors.</summary>
        /// <param name="value">Input.</param><param name="destination">Output.</param><param name="offset">Lane offset.</param>
        internal static void StoreUnsafe(Vector512<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        /// <summary>Joins 8 lanes in order.</summary><returns>Combined vector.</returns>
        /// <param name="x0">Lane 0.</param><param name="x1">Lane 1.</param><param name="x2">Lane 2.</param><param name="x3">Lane 3.</param>
        /// <param name="x4">Lane 4.</param><param name="x5">Lane 5.</param><param name="x6">Lane 6.</param><param name="x7">Lane 7.</param>
        internal static Vector512<ulong> Create(
            ulong x0, ulong x1, ulong x2, ulong x3,
            ulong x4, ulong x5, ulong x6, ulong x7) =>
            Create(Vector256.Create(x0, x1, x2, x3), Vector256.Create(x4, x5, x6, x7));

        /// <summary>Joins 16 lanes in order.</summary><returns>Combined vector.</returns>
        /// <param name="x0">Lane 0.</param><param name="x1">Lane 1.</param><param name="x2">Lane 2.</param><param name="x3">Lane 3.</param>
        /// <param name="x4">Lane 4.</param><param name="x5">Lane 5.</param><param name="x6">Lane 6.</param><param name="x7">Lane 7.</param>
        /// <param name="x8">Lane 8.</param><param name="x9">Lane 9.</param><param name="x10">Lane 10.</param><param name="x11">Lane 11.</param>
        /// <param name="x12">Lane 12.</param><param name="x13">Lane 13.</param><param name="x14">Lane 14.</param><param name="x15">Lane 15.</param>
        internal static Vector512<uint> Create(
            uint x0, uint x1, uint x2, uint x3, uint x4, uint x5, uint x6, uint x7,
            uint x8, uint x9, uint x10, uint x11, uint x12, uint x13, uint x14, uint x15) =>
            Create(Vector256.Create(x0, x1, x2, x3, x4, x5, x6, x7), Vector256.Create(x8, x9, x10, x11, x12, x13, x14, x15));
    }

    internal static partial class Avx512F
    {
        /// <summary>Selects lanes from the concatenation of two wide vectors.</summary>
        /// <param name="a">First vector.</param><param name="indices">Selectors.</param><param name="b">Second vector.</param>
        /// <returns>Selected lanes in index order.</returns>
        internal static Vector512<ulong> PermuteVar8x64x2(Vector512<ulong> a, Vector512<ulong> indices, Vector512<ulong> b)
        {
            Vector512<ulong> result = default;
            ref ulong output = ref KernelMemory.As<Vector512<ulong>, ulong>(ref result);
            for (int i = 0; i < 8; i++)
            {
                int index = (int)(indices.GetElement(i) & 15);
                KernelMemory.Add(ref output, i) = index < 8 ? a.GetElement(index) : b.GetElement(index - 8);
            }
            return result;
        }

        /// <summary>Selects lanes from the concatenation of two wide vectors.</summary>
        /// <param name="a">First vector.</param><param name="indices">Selectors.</param><param name="b">Second vector.</param>
        /// <returns>Selected lanes in index order.</returns>
        internal static Vector512<uint> PermuteVar16x32x2(Vector512<uint> a, Vector512<uint> indices, Vector512<uint> b)
        {
            Vector512<uint> result = default;
            ref uint output = ref KernelMemory.As<Vector512<uint>, uint>(ref result);
            for (int i = 0; i < 16; i++)
            {
                int index = (int)(indices.GetElement(i) & 31);
                KernelMemory.Add(ref output, i) = index < 16 ? a.GetElement(index) : b.GetElement(index - 16);
            }
            return result;
        }
    }

    internal static class Sse
    {
        internal static bool IsSupported => X86.Sse.IsSseSupported;

        /// <summary>Shuffles two pairs of single precision bit patterns.</summary>
        /// <param name="a">Low input.</param><param name="b">High input.</param><param name="control">Lane selectors.</param>
        /// <returns>Selected lanes.</returns>
        internal static Vector128<float> Shuffle(Vector128<float> a, Vector128<float> b, byte control)
        {
            if (X86.Sse.IsSseSupported && control == 0xCC)
                return new Vector128<float> { Value = X86.Sse.shuffle_ps(a.Value, b.Value, 0xCC) };
            var x = a.AsUInt32();
            var y = b.AsUInt32();
            return Vector128.Create(x.GetElement(control & 3), x.GetElement((control >> 2) & 3),
                y.GetElement((control >> 4) & 3), y.GetElement(control >> 6)).AsSingle();
        }
    }

    internal static unsafe partial class Vector128
    {
        /// <summary>Stores all packed 32-bit lanes.</summary>
        /// <param name="value">Input.</param><param name="destination">First writable lane.</param>
        internal static void StoreUnsafe(Vector128<uint> value, ref uint destination) => value.StoreUnsafe(ref destination);
    }

    internal static unsafe partial class Vector256
    {
        /// <summary>Stores all packed 32-bit lanes.</summary>
        /// <param name="value">Input.</param><param name="destination">First writable lane.</param>
        internal static void StoreUnsafe(Vector256<uint> value, ref uint destination) => value.StoreUnsafe(ref destination);
    }

    internal static unsafe partial class Sse2
    {
        /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
        internal static Vector128<ulong> UnpackLow(Vector128<ulong> a, Vector128<ulong> b) =>
            X86.Sse2.IsSse2Supported ? new Vector128<ulong> { Value = X86.Sse2.unpacklo_epi64(a.Value, b.Value) }
                : Vector128.Create(a.GetElement(0), b.GetElement(0));

        /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
        internal static Vector128<ulong> UnpackHigh(Vector128<ulong> a, Vector128<ulong> b) =>
            X86.Sse2.IsSse2Supported ? new Vector128<ulong> { Value = X86.Sse2.unpackhi_epi64(a.Value, b.Value) }
                : Vector128.Create(a.GetElement(1), b.GetElement(1));
    }

    internal static unsafe partial class Avx2
    {
        /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
        internal static Vector256<ulong> UnpackLow(Vector256<ulong> a, Vector256<ulong> b) =>
            X86.Avx2.IsAvx2Supported ? new Vector256<ulong> { Value = X86.Avx2.mm256_unpacklo_epi64(a.Value, b.Value) }
                : Vector256.Create(a.GetElement(0), b.GetElement(0), a.GetElement(2), b.GetElement(2));

        /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
        internal static Vector256<ulong> UnpackHigh(Vector256<ulong> a, Vector256<ulong> b) =>
            X86.Avx2.IsAvx2Supported ? new Vector256<ulong> { Value = X86.Avx2.mm256_unpackhi_epi64(a.Value, b.Value) }
                : Vector256.Create(a.GetElement(1), b.GetElement(1), a.GetElement(3), b.GetElement(3));

        /// <summary>Chooses or zeroes two independent halves.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param>
        /// <param name="control">Half selectors.</param><returns>Combined halves.</returns>
        internal static Vector256<ulong> Permute2x128(Vector256<ulong> a, Vector256<ulong> b, byte control)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (control == 0x20)
                    return new Vector256<ulong> { Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 0x20) };
                if (control == 0x31)
                    return new Vector256<ulong> { Value = X86.Avx2.mm256_permute2x128_si256(a.Value, b.Value, 0x31) };
            }
            return Vector256.Create(Half(a, b, control), Half(a, b, control >> 4));
        }

        /// <summary>Decodes one half selector.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param>
        /// <param name="index">Control nibble.</param><returns>Selected half.</returns>
        private static Vector128<ulong> Half(Vector256<ulong> a, Vector256<ulong> b, int index)
        {
            if ((index & 8) != 0)
                return default;
            var pair = (index & 2) == 0 ? a : b;
            return (index & 1) == 0 ? pair.GetLower() : pair.GetUpper();
        }
    }

    internal static partial class AdvSimd
    {
        internal static unsafe partial class Arm64
        {
            /// <summary>Interleaves the low 64-bit lanes in each 128-bit group.</summary>
            /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
            internal static Vector128<ulong> ZipLow(Vector128<ulong> a, Vector128<ulong> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<ulong> { Value = Arm.Neon.vzip1q_u64(a.Value, b.Value) }
                    : Vector128.Create(a.GetElement(0), b.GetElement(0));

            /// <summary>Interleaves the high 64-bit lanes in each 128-bit group.</summary>
            /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
            internal static Vector128<ulong> ZipHigh(Vector128<ulong> a, Vector128<ulong> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<ulong> { Value = Arm.Neon.vzip2q_u64(a.Value, b.Value) }
                    : Vector128.Create(a.GetElement(1), b.GetElement(1));
        }
    }
}
#endif
