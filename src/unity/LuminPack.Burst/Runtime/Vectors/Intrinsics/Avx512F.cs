#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>AVX-512F mappings. Burst 1.8 exposes no AVX-512F feature query or register type.</summary>
    internal static class Avx512F
    {
        internal static bool IsSupported => false;

        /// <summary>Interleaves the low half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector512<T> UnpackLow<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            Vector512.Create(Avx2.UnpackLow(a.Low, b.Low), Avx2.UnpackLow(a.High, b.High));

        /// <summary>Interleaves the high half of each 128-bit group.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param>
        /// <returns>Interleaved lanes in their original groups.</returns>
        internal static Vector512<T> UnpackHigh<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            Vector512.Create(Avx2.UnpackHigh(a.Low, b.Low), Avx2.UnpackHigh(a.High, b.High));


        /// <summary>Adds corresponding lanes.</summary>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Lane sums.</returns>
        internal static Vector512<uint> Add(Vector512<uint> a, Vector512<uint> b) =>
            Vector512.Create(Avx2.Add(a.Low, b.Low), Avx2.Add(a.High, b.High));

        /// <summary>Selects lanes from the concatenation of two wide vectors.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="indices">Selectors.</param>
        /// <param name="b">Second vector.</param>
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

        /// <summary>Selects lanes from the concatenation of two wide vectors.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="indices">Selectors.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>Selected lanes in index order.</returns>
        internal static Vector512<ulong> PermuteVar8x64x2(Vector512<ulong> a, Vector512<ulong> indices, Vector512<ulong> b)
        {
            Vector512<ulong> result = default;
            ref byte output = ref KernelMemory.As<Vector512<ulong>, byte>(ref result);
            for (int i = 0; i < 8; i++)
            {
                int index = (int)(indices.GetElement(i) & 15);
                KernelMemory.WriteUnaligned(ref KernelMemory.Add(ref output, i * sizeof(ulong)),
                    index < 8 ? a.GetElement(index) : b.GetElement(index - 8));
            }

            return result;
        }

        /// <summary>Permutes eight 64-bit lanes by the low three bits of each index.</summary>
        /// <param name="value">Source lanes.</param><param name="indices">Lane indices.</param>
        /// <returns>Selected lanes.</returns>
        internal static Vector512<ulong> PermuteVar8x64(Vector512<ulong> value, Vector512<ulong> indices) =>
            PermuteVar8x64x2(value, indices, value);

        /// <summary>Rotates each lane.</summary>
        /// <param name="a">Input.</param>
        /// <param name="bits">Rotation count.</param>
        /// <returns>Rotated lanes.</returns>
        internal static Vector512<uint> RotateLeft(Vector512<uint> a, byte bits) => (a << bits) | (a >> (32 - bits));

        /// <summary>Permutes lanes within each quarter.</summary>
        /// <param name="a">Input.</param>
        /// <param name="control">Indices.</param>
        /// <returns>Shuffled lanes.</returns>
        internal static Vector512<uint> Shuffle(Vector512<uint> a, byte control) =>
            Vector512.Create(Avx2.Shuffle(a.Low, control), Avx2.Shuffle(a.High, control));

        /// <summary>Computes bitwise XOR.</summary>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>XOR.</returns>
        internal static Vector512<uint> Xor(Vector512<uint> a, Vector512<uint> b) => a ^ b;

        /// <summary>Selects signed words from two registers.</summary>
        /// <param name="a">Low table.</param><param name="indices">Selectors.</param><param name="b">High table.</param>
        /// <returns>Selected lanes.</returns>
        internal static Vector512<int> PermuteVar16x32x2(Vector512<int> a, Vector512<int> indices, Vector512<int> b) =>
            PermuteVar16x32x2(a.AsUInt32(), indices.AsUInt32(), b.AsUInt32()).AsInt32();

        /// <summary>Selects signed words within a register.</summary>
        /// <param name="a">Table.</param><param name="indices">Selectors.</param><returns>Selected lanes.</returns>
        internal static Vector512<int> PermuteVar16x32(Vector512<int> a, Vector512<int> indices) =>
            PermuteVar16x32x2(a, indices, a);

        /// <summary>Stores both halves of an aligned cache line.</summary>
        /// <param name="target">Aligned destination.</param><param name="value">Complete cache line.</param>
        internal static unsafe void StoreAlignedNonTemporal(byte* target, Vector512<byte> value)
        {
            Avx.StoreAlignedNonTemporal(target, value.GetLower());
            Avx.StoreAlignedNonTemporal(target + 32, value.GetUpper());
        }
    }
}
#endif
