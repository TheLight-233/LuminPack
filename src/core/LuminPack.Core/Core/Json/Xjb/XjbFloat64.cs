using System.Runtime.CompilerServices;

namespace LuminPack.Core
{
    /// <summary>
    /// xjb binary64 -> shortest decimal core (scalar port of the x64 path of xjb64_v2_f64_to_dec).
    ///
    /// Reference: https://github.com/xjb714/xjb @ 80cc89574a8f8457ffbf951afa2fd27c2459bd4a
    ///   bench/xjb/float_to_decimal/xjb64_i.cpp, function xjb64_v2_f64_to_dec.
    /// Modern targets cache the regular exponent and shift as a pair. The h + 7 component
    /// matches the upstream aarch64 table for every binary exponent (see JsonXjbFormatterTest).
    /// </summary>
    internal static class XjbFloat64
    {
        private const int Offset = 6;
        private const int Pow10Bias = 584; // index of 10^(-k-1) for k == 0: 2 * (293 - 1)

#if NET8_0_OR_GREATER
        private static readonly short[] s_regularScales = BuildRegularScales();

        /// <summary>Combines the signed decimal exponent and the biased shift in one lookup.</summary>
        /// <returns>One packed scale for every eleven-bit binary exponent.</returns>
        private static short[] BuildRegularScales()
        {
            var scales = new short[2048];
            for (int exp = 0; exp < scales.Length; exp++)
            {
                CalculateRegularScale(exp, out int k, out int h);
                // k is in [-324, 292]. The low nibble holds h + 7, including subnormals.
                scales[exp] = (short)((k << 4) + (h + 7));
            }
            return scales;
        }
#endif

        /// <summary>Computes the regular Xjb scale, including the adjusted subnormal shift.</summary>
        /// <param name="exp">The eleven-bit binary exponent.</param>
        /// <param name="k">The decimal exponent.</param>
        /// <param name="h">The binary shift adjustment.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CalculateRegularScale(int exp, out int k, out int h)
        {
            int q = exp == 0 ? -1074 : exp - 1075;
            k = ((exp - 1075) * 78913) >> 18;
            h = q + ((-1 - k) * 217707 >> 16);
        }

        /// <summary>Gets both scale components for a regular significand.</summary>
        /// <param name="exp">The eleven-bit binary exponent.</param>
        /// <param name="k">The decimal exponent.</param>
        /// <param name="h">The binary shift adjustment.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void GetRegularScale(int exp, out int k, out int h)
        {
#if NET8_0_OR_GREATER
            int scale = s_regularScales[exp];
            k = scale >> 4;
            h = (scale & 15) - 7;
#else
            CalculateRegularScale(exp, out k, out h);
#endif
        }

        /// <summary>Converts a finite binary64 bit pattern to the shortest decimal <c>digits * 10^exponent10</c>.</summary>
        /// <param name="bits">The bits used by this operation.</param>
        /// <param name="digits">Receives the digits produced by the operation.</param>
        /// <param name="exponent10">Receives the exponent10 produced by the operation.</param>
        internal static void Convert(ulong bits, out ulong digits, out int exponent10)
        {
            ConvertUntrimmed(bits, out digits, out exponent10);
            if (digits != 0)
                XjbUIntMath.NormalizeDecimal(ref digits, ref exponent10);
        }

        /// <summary>Returns the rounded coefficient before removing trailing decimal zeroes.</summary>
        /// <param name="bits">The finite magnitude bits.</param>
        /// <param name="digits">The untrimmed coefficient, including zero for zero input.</param>
        /// <param name="exponent10">The exponent paired with that coefficient.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void ConvertUntrimmed(ulong bits, out ulong digits, out int exponent10)
        {
            ulong sig = bits & ((1UL << 52) - 1);
            int exp = (int)((bits << 1) >> 53);

            if (sig == 0)
            {
                if (exp == 0)
                {
                    digits = 0;
                    exponent10 = 0;
                    return;
                }

                int q = exp - 1075;
                // Only 2046 values: c == 1 << 52 with exp in [1, 2046]; asymmetric rounding interval.
                int kIrr = (q * 315653 - 131072) >> 20;
                int hIrr = q + ((kIrr * -217707 - 217707) >> 16);
                ulong pow10HiIrr = XjbFloat64Tables.Pow10[Pow10Bias - (kIrr << 1)];

                ulong halfUlpIrr = pow10HiIrr >> (-hIrr);
                ulong dotOneIrr = pow10HiIrr << (53 + hIrr);
                ulong tenIrr = (pow10HiIrr >> (11 - hIrr)) * 10;
                ulong oneIrr = ((dotOneIrr >> (53 + hIrr)) * 5 + (1UL << (9 - hIrr))) >> (10 - hIrr);

                if ((((dotOneIrr >> 54) * 5) & ((1UL << 9) - 1)) > ((halfUlpIrr >> 55) * 5))
                    oneIrr = (((dotOneIrr >> 54) * 5) >> 9) + 1;
                if (dotOneIrr == (1UL << 62))
                    oneIrr = 2;

                oneIrr = (halfUlpIrr >> 1) > dotOneIrr ? 0UL : oneIrr;
                oneIrr = halfUlpIrr > ulong.MaxValue - dotOneIrr ? 10UL : oneIrr;

                digits = tenIrr + oneIrr;
                exponent10 = kIrr;
            }
            else
            {
                // Regular values retain the original products and rounding expressions.
                ulong c = exp != 0 ? sig | (1UL << 52) : sig;
                GetRegularScale(exp, out int k, out int h);
                ulong cb = c << (h + 1 + Offset); // h in [-4, 0], so the shift stays in [3, 6]

                int p = Pow10Bias - (k << 1);
                ulong pow10Hi = XjbFloat64Tables.Pow10[p];
                ulong pow10Lo = XjbFloat64Tables.Pow10[p + 1];

                XjbUIntMath.Mul64x64(cb, pow10Hi, out ulong hiA, out ulong loA);
                XjbUIntMath.Mul64x64(cb, pow10Lo, out ulong hiB, out _);

                ulong lo = loA + hiB;
                ulong hi = hiA + (lo < loA ? 1UL : 0UL);

                ulong dotOne = (lo >> Offset) | (hi << (64 - Offset));
                ulong halfUlp = (pow10Hi >> (-h)) + ((bits + 1) & 1UL);
                ulong ten = (hi >> Offset) * 10; // upstream: (hi128 >> (offset + 64)) * 10

                XjbUIntMath.Mul64x64(dotOne, 10, out ulong oneHi, out ulong oneLo);
                ulong addend = dotOne == (1UL << 62) ? 0UL : (1UL << 63) + 6;
                ulong sumLo = oneLo + addend;
                ulong one = oneHi + (sumLo < oneLo ? 1UL : 0UL);

                one = dotOne < halfUlp ? 0UL : one;
                one = ulong.MaxValue - dotOne < halfUlp ? 10UL : one;

                digits = ten + one;
                exponent10 = k;
            }
        }
    }
}
