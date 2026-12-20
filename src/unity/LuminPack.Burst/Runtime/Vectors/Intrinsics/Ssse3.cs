#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps SSSE3 byte shuffle with a bounded primitive fallback.</summary>
    internal static unsafe class Ssse3
    {
        internal static bool IsSupported => X86.Ssse3.IsSsse3Supported;

        /// <summary>Selects bytes according to the pshufb primitive semantics.</summary>
        /// <param name="a">Input.</param>
        /// <param name="mask">Selectors.</param>
        /// <returns>The selected bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Shuffle(Vector128<byte> a, Vector128<byte> mask)
        {
            if (X86.Ssse3.IsSsse3Supported)
                return new Vector128<byte>
                {
                    Value = X86.Ssse3.shuffle_epi8(a.Value, mask.Value)
                };
            v128 result = default;
            for (int i = 0; i < 16; i++)
            {
                byte k = mask.GetElement(i);
                ((byte*)&result)[i] = (k & 128) != 0 ? (byte)0 : a.GetElement(k & 15);
            }

            return new Vector128<byte>
            {
                Value = result
            };
        }

        /// <summary>Multiplies unsigned and signed bytes, then saturates adjacent sums.</summary>
        /// <param name="a">Unsigned factors.</param>
        /// <param name="b">Signed factors.</param>
        /// <returns>Eight signed 16-bit sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<short> MultiplyAddAdjacent(Vector128<byte> a, Vector128<sbyte> b)
        {
            if (X86.Ssse3.IsSsse3Supported)
                return new Vector128<short> { Value = X86.Ssse3.maddubs_epi16(a.Value, b.Value) };
            v128 result = default;
            for (int i = 0; i < 16; i += 2)
            {
                int sum = a.GetElement(i) * b.GetElement(i) + a.GetElement(i + 1) * b.GetElement(i + 1);
                ((short*)&result)[i / 2] = sum > short.MaxValue ? short.MaxValue : sum < short.MinValue ? short.MinValue : (short)sum;
            }
            return new Vector128<short> { Value = result };
        }
    }
}
#endif
