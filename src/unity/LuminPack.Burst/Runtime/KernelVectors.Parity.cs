#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Maps the ARM polynomial product used by Core's JSON quote-prefix scan.</summary>
    internal static class ArmAes
    {
        // The Burst intrinsic API has no matching feature probe. Core selects its word prefix sum.
        internal static bool IsSupported => false;

        /// <summary>Returns a widened polynomial product.</summary>
        /// <param name="a">First lane.</param><param name="b">Second lane.</param><returns>Both halves.</returns>
        internal static Vector128<ulong> PolynomialMultiplyWideningLower(Vector64<ulong> a, Vector64<ulong> b) =>
            Pclmulqdq.Product(a.Value, b.Value);
    }

    /// <summary>Provides the two-lane polynomial product contract for JSON quote parity.</summary>
    internal static class Pclmulqdq
    {
        internal static class X64
        {
            internal static bool IsSupported => false;
        }

        /// <summary>Selects two 64-bit lanes and returns their carryless product.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param>
        /// <param name="control">Lane selectors.</param><returns>Widened result.</returns>
        internal static Vector128<ulong> CarrylessMultiply(Vector128<ulong> a, Vector128<ulong> b, byte control) =>
            Product(a.GetElement(control & 1), b.GetElement((control >> 4) & 1));

        /// <summary>Implements the primitive's bit semantics independently of native availability.</summary>
        /// <param name="a">First lane.</param><param name="b">Second lane.</param><returns>Full product.</returns>
        internal static Vector128<ulong> Product(ulong a, ulong b)
        {
            ulong low = (b & 1) != 0 ? a : 0, high = 0;
            for (int i = 1; i < 64; i++)
            {
                if (((b >> i) & 1) == 0)
                    continue;
                low ^= a << i;
                high ^= a >> (64 - i);
            }
            return Vector128.Create(low, high);
        }
    }
}
#endif
