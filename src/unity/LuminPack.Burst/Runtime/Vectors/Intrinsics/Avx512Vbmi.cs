#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Models byte permutations with paired registers. Burst 1.8 has no native VBMI query.</summary>
    internal static unsafe class Avx512Vbmi
    {
        internal static bool IsSupported => false;

        /// <summary>Permutes a pair of byte tables.</summary>
        /// <param name="a">Low bytes.</param><param name="indices">Selectors.</param>
        /// <param name="b">High bytes.</param><returns>Selected lanes.</returns>
        internal static Vector512<byte> PermuteVar64x8x2(Vector512<byte> a, Vector512<byte> indices, Vector512<byte> b)
        {
            Vector512<byte> result = default;
            for (int i = 0; i < 64; i++)
            {
                int index = indices.GetElement(i) & 127;
                ((byte*)&result)[i] = index < 64 ? a.GetElement(index) : b.GetElement(index - 64);
            }
            return result;
        }

        /// <summary>Permutes one byte table.</summary>
        /// <param name="a">Bytes.</param><param name="indices">Selectors.</param><returns>Selected lanes.</returns>
        internal static Vector512<byte> PermuteVar64x8(Vector512<byte> a, Vector512<byte> indices) =>
            PermuteVar64x8x2(a, indices, a);
    }
}
#endif
