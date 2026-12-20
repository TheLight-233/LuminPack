#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Maps the ARM polynomial product used by Core's JSON quote-prefix scan.</summary>
    internal static class ArmAes
    {
        // The Burst intrinsic API has no matching feature probe. Core selects its word prefix sum.
        internal static bool IsSupported => false;

        /// <summary>Returns a widened polynomial product.</summary>
        /// <param name="a">First lane.</param>
        /// <param name="b">Second lane.</param>
        /// <returns>Both halves.</returns>
        internal static Vector128<ulong> PolynomialMultiplyWideningLower(Vector64<ulong> a, Vector64<ulong> b) =>
            Pclmulqdq.Product(a.Value, b.Value);
    }
}
#endif
