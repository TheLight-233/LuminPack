using System.Globalization;
using System.Runtime.CompilerServices;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    // When an exponent exceeds the framework parser's saturation limit, only a long
    // significand can bring the value back into the representable range.
    private const int LongNumberThreshold = 512;

    /// <summary>Rebalances a validated decimal token before a large exponent can saturate in the framework parser.</summary>
    /// <typeparam name="TUnit">An ASCII byte or UTF-16 code unit.</typeparam>
    /// <typeparam name="TNumber">The requested floating-point or decimal type.</typeparam>
    /// <param name="token">One complete nonempty JSON number.</param>
    /// <param name="value">The parsed value, with the original sign and rounding.</param>
    /// <returns>Whether the target parser accepted the normalized token.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryParseLongNumber<TUnit, TNumber>(ReadOnlySpan<TUnit> token, out TNumber value)
        where TUnit : unmanaged
#if NET8_0_OR_GREATER
        where TNumber : struct, System.Numerics.INumberBase<TNumber>
#else
        where TNumber : struct
#endif
    {
        // Every binary64 midpoint has at most 768 significant decimal digits. Even at
        // the finest spacing, its numerator in decimal is less than 2^54 * 5^1075.
        // An extra nonzero digit distinguishes an exact tie from a greater magnitude.
        const int Precision = 768;
        Span<char> normalized = stackalloc char[Precision + 8];
        bool negative = NumberUnit(token[0]) == '-';
        int start = negative ? 1 : 0;
        if (negative)
            normalized[0] = '-';
        int index = start;
        int fraction = 0;
        int significant = 0;
        int end = start;
        bool point = false;
        bool sticky = false;
        for (; index < token.Length; index++)
        {
            char ch = NumberUnit(token[index]);
            if (ch is 'e' or 'E')
                break;
            if (ch == '.')
            {
                point = true;
                continue;
            }
            if (point)
                fraction++;
            if (significant == 0 && ch == '0')
                continue;
            if (significant < Precision)
            {
                if (significant == 1)
                    normalized[end++] = '.';
                normalized[end++] = ch;
            }
            else
                sticky |= ch != '0';
            significant++;
        }

        long exponent = 0;
        if (index < token.Length)
        {
            char sign = NumberUnit(token[++index]);
            if (sign is '-' or '+')
                index++;
            // Any larger magnitude exceeds the longest possible token plus the binary64 range.
            for (; index < token.Length && exponent <= (long)int.MaxValue + 400; index++)
                exponent = exponent * 10 + (NumberUnit(token[index]) - '0');
            if (sign == '-')
                exponent = -exponent;
        }

        if (significant == 0)
            normalized[end++] = '0';
        else if (sticky)
            normalized[end++] = '1';
        exponent += (long)Math.Max(0, significant - 1) - fraction;
        int adjusted = (int)Math.Clamp(exponent, -400L, 400L);
        normalized[end++] = 'e';
        adjusted.TryFormat(normalized.Slice(end), out int written, provider: NumberFormatInfo.InvariantInfo);
        ReadOnlySpan<char> input = normalized.Slice(0, end + written);
#if NET8_0_OR_GREATER
        return TNumber.TryParse(input, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value);
#else
        value = default;
        if (typeof(TNumber) == typeof(double))
            return double.TryParse(input, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out Unsafe.As<TNumber, double>(ref value));
        if (typeof(TNumber) == typeof(float))
            return float.TryParse(input, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out Unsafe.As<TNumber, float>(ref value));
        return typeof(TNumber) == typeof(decimal) &&
            decimal.TryParse(input, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out Unsafe.As<TNumber, decimal>(ref value));
#endif
    }

    /// <summary>Widens one already validated ASCII digit or punctuation mark.</summary>
    /// <typeparam name="TUnit">The document code unit.</typeparam>
    /// <param name="unit">The next unit.</param>
    /// <returns>The corresponding ASCII character.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static char NumberUnit<TUnit>(TUnit unit) where TUnit : unmanaged =>
        Unsafe.SizeOf<TUnit>() == 1 ? (char)Unsafe.As<TUnit, byte>(ref unit) : Unsafe.As<TUnit, char>(ref unit);
}
