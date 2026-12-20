#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps unsigned byte dot products to the optional Neon dot-product extension.</summary>
    internal static unsafe class Dp
    {
        internal static bool IsSupported => Arm.Neon.IsNeonDotProdSupported;

        /// <summary>Accumulates the four adjacent byte products in each 32-bit lane.</summary>
        /// <param name="accumulator">Initial sums.</param>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Four accumulated dot products.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> DotProduct(Vector128<uint> accumulator, Vector128<byte> a, Vector128<byte> b)
        {
            if (Arm.Neon.IsNeonDotProdSupported)
                return new Vector128<uint> { Value = Arm.Neon.vdotq_u32(accumulator.Value, a.Value, b.Value) };
            v128 result = accumulator.Value;
            for (int i = 0; i < 16; i++)
                ((uint*)&result)[i / 4] += (uint)(a.GetElement(i) * b.GetElement(i));
            return new Vector128<uint> { Value = result };
        }
    }
}
#endif
