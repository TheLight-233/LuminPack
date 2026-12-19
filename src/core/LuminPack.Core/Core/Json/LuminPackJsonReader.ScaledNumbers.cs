#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Limits the arithmetic shortcuts to built-in JSON number codecs.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <returns>Whether the profile uses the built-in floating-point parser.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanReadBuiltInFloat<TOptions>() where TOptions : struct, ILuminPackOptions =>
        CanReadQuotedScalarToken<TOptions>() ||
        typeof(TOptions) == typeof(LuminPackUtf8VarIntOptions) || typeof(TOptions) == typeof(LuminPackUtf16VarIntOptions) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf8VarIntOptions>) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf16VarIntOptions>);

    /// <summary>Rounds a wide decimal mantissa away from the inlined shortcut branches.</summary>
    /// <param name="mantissa">Up to nineteen leading digits of the checked decimal.</param>
    /// <param name="power">The signed decimal exponent after accounting for fractional and omitted digits.</param>
    /// <param name="bits">The positive finite bit pattern when the complete rounding interval agrees.</param>
    /// <returns>False for an uncovered exponent, a range boundary or an ambiguous midpoint.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryRoundDocumentDouble(ulong mantissa, int power, out ulong bits) =>
        TryRoundScaled<double>(mantissa, power, true, out bits);

    /// <summary>Rounds a scanned decimal when a bounded high product determines the normal IEEE result.</summary>
    /// <typeparam name="T">The target Single or Double precision.</typeparam>
    /// <param name="mantissa">Up to nineteen leading digits of the checked decimal.</param>
    /// <param name="power">The signed decimal exponent after accounting for fractional and omitted digits.</param>
    /// <param name="exact">Whether the scanner retained every digit.</param>
    /// <param name="bits">The positive finite bit pattern when the complete rounding interval agrees.</param>
    /// <returns>False for an uncovered exponent, a range boundary or an ambiguous midpoint.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryRoundScaled<T>(ulong mantissa, int power, bool exact, out ulong bits)
    {
        bits = 0;
        if (mantissa == 0)
            return exact;
        if (power is < -293 or > 308)
            return false;

        // The existing high word is floor(10^power * 2^(63 - scale)), with scale = floor(log2(10^power)).
        // Both factors have bit 63 set. Omitting the fractional part of the multiplier contributes less than
        // one high-word unit, and dropping the low product contributes less than one more.
        int leading = BitOperations.LeadingZeroCount(mantissa);
        ulong multiplier = XjbFloat64Tables.Pow10[(power + 293) * 2];
        ulong high = XjbUIntMath.MulHi64(mantissa << leading, multiplier);
        int top = (int)(high >> 63);
        int fraction = typeof(T) == typeof(float) ? 23 : 52;
        int bias = typeof(T) == typeof(float) ? 127 : 1023;
        // The fixed-point log2(10) gives the exact floor across this table's range.
        int exponent = ((power * 217707) >> 16) + 63 + top - leading + bias;
        if (exponent <= 0 || exponent >= 2 * bias)
            return false;

        // In high-word units an exact input lies in [high, high + 2). Omitted decimal digits
        // contribute less than 2^leading more. Require the whole interval to stay on one side
        // of the midpoint. Bounding the extra width also rules out crossing the next midpoint.
        int shift = 62 + top - fraction;
        if (!exact && leading > shift - 2)
            return false;
        ulong uncertainty = exact ? 2UL : 2UL + (1UL << leading);
        ulong midpoint = 1UL << (shift - 1);
        ulong remainder = high & ((midpoint << 1) - 1);
        if (remainder <= midpoint && midpoint - remainder < uncertainty)
            return false;

        ulong rounded = (high >> shift) + (remainder > midpoint ? 1UL : 0UL);
        // Include the leading bit in rounded so that a carry increments the exponent.
        bits = ((ulong)(exponent - 1) << fraction) + rounded;
        return true;
    }
}
#endif
