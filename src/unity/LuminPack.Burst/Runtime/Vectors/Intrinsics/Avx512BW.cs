#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>AVX-512BW mappings. Burst 1.8 exposes no AVX-512BW feature query or register type.</summary>
    internal static class Avx512BW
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


        /// <summary>Packs signed words with unsigned saturation per quarter.</summary>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Packed bytes.</returns>
        internal static Vector512<byte> PackUnsignedSaturate(Vector512<short> a, Vector512<short> b) =>
            Vector512.Create(Avx2.PackUnsignedSaturate(a.Low, b.Low), Avx2.PackUnsignedSaturate(a.High, b.High));

        /// <summary>Shuffles within each 16-byte quarter.</summary>
        /// <param name="a">Source.</param>
        /// <param name="mask">Indices.</param>
        /// <returns>Shuffled bytes.</returns>
        internal static Vector512<byte> Shuffle(Vector512<byte> a, Vector512<byte> mask) =>
            Vector512.Create(Avx2.Shuffle(a.Low, mask.Low), Avx2.Shuffle(a.High, mask.High));
    }
}
#endif
