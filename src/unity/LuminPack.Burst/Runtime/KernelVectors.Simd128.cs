#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
namespace LuminPack.Burst
{
    /// <summary>Maps Core byte primitives to the instruction families exposed by the Burst target.</summary>
    internal static partial class Simd128
    {
        /// <summary>Whether a byte table lookup with a high-bit zero selector is available.</summary>
        internal static bool CanShuffle => Ssse3.IsSupported || AdvSimd.Arm64.IsSupported;

        /// <summary>Looks up bytes and clears padding selectors.</summary>
        /// <param name="table">The sixteen source bytes.</param>
        /// <param name="indices">Selectors 0 through 15 or a high-bit padding marker.</param>
        /// <returns>The selected bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Shuffle(Vector128<byte> table, Vector128<byte> indices) =>
            Ssse3.IsSupported ? Ssse3.Shuffle(table, indices) : AdvSimd.Arm64.VectorTableLookup(table, indices);
    }
}
#endif
