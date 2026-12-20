#if LUMINPACK_BURST
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps AVX lane shuffles and aligned writes independently of AVX2.</summary>
    internal static unsafe class Avx
    {
        /// <summary>Selects priority words from packed children in each 128-bit half.</summary>
        /// <param name="a">Low pairs.</param><param name="b">High pairs.</param>
        /// <param name="control">Selection immediate.</param><returns>Shuffled lanes.</returns>
        internal static Vector256<float> Shuffle(Vector256<float> a, Vector256<float> b, byte control)
        {
            if (X86.Avx.IsAvxSupported)
            {
                if (control == 0xdd)
                    return new Vector256<float> { Value = X86.Avx.mm256_shuffle_ps(a.Value, b.Value, 0xdd) };
            }
            return Vector256.Create(Sse.Shuffle(a.GetLower(), b.GetLower(), control),
                Sse.Shuffle(a.GetUpper(), b.GetUpper(), control));
        }

        /// <summary>Stores a 32-byte aligned register through the hardware streaming instruction where available.</summary>
        /// <param name="target">Aligned destination.</param><param name="value">Register.</param>
        internal static void StoreAlignedNonTemporal(byte* target, Vector256<byte> value)
        {
            if (X86.Avx.IsAvxSupported)
                X86.Avx.mm256_stream_si256(target, value.Value);
            else
                value.StoreUnsafe(ref *target);
        }
    }
}
#endif
