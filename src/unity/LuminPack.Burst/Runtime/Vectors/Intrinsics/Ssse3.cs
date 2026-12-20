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
    }
}
#endif
