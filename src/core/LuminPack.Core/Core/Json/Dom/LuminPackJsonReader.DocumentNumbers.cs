using System.Buffers.Text;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif
using LuminPack.Code;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads a complete indexed token without creating a reader or throwing on type and range mismatches.</summary>
    /// <typeparam name="TUnit">Byte or char.</typeparam>
    /// <typeparam name="T">The requested numeric type.</typeparam>
    /// <param name="token">A nonempty validated scalar token.</param>
    /// <param name="value">The result, or zero on failure.</param>
    /// <returns>Whether the conversion was successful.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryDocumentNumber<TUnit, T>(ReadOnlySpan<TUnit> token, out T value)
        where TUnit : unmanaged where T : struct
    {
        ref TUnit first = ref MemoryMarshal.GetReference(token);
        int head = LuminJsonDocument.Unit(ref first, 0);
        bool negative = head == '-';
        if ((uint)(head - '0') > 9 && !negative)
        {
            value = default;
            return false;
        }
        if (typeof(T) == typeof(double) || typeof(T) == typeof(float) || typeof(T) == typeof(decimal))
            return TryDocumentReal(token, negative, out value);
        int start = negative ? 1 : 0;
        int length = token.Length - start;
        if ((typeof(T) == typeof(int) || typeof(T) == typeof(uint)) && (uint)(length - 1) < 9)
        {
            int number = DocumentSmallInteger(token);
            value = default;
            if (number == int.MinValue || (typeof(T) == typeof(uint) && number < 0))
                return false;
            Unsafe.As<T, int>(ref value) = number;
            return true;
        }
        if ((uint)(length - 1) >= 20)
        {
            value = default;
            return false;
        }

        // Any nineteen digits fit in UInt64. Check the twentieth before multiplying.
        ulong magnitude = 0;
        int end = start + Math.Min(length, 19);
        for (int i = start; i < end; i++)
        {
            uint digit = (uint)(LuminJsonDocument.Unit(ref first, i) - '0');
            if (digit > 9)
            {
                value = default;
                return false;
            }
            magnitude = magnitude * 10 + digit;
        }
        if (length == 20)
        {
            uint digit = (uint)(LuminJsonDocument.Unit(ref first, end) - '0');
            if (digit > 9 || magnitude > ulong.MaxValue / 10 ||
                (magnitude == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10))
            {
                value = default;
                return false;
            }
            magnitude = magnitude * 10 + digit;
        }
        return TryDocumentInteger(negative, magnitude, out value);
    }

    /// <summary>Accumulates at most nine decimal digits, reserving the minimum integer as a fallback signal.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="token">A complete, nonempty token of at most ten units.</param>
    /// <returns>The signed integer or a request for the full numeric reader.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DocumentSmallInteger<T>(ReadOnlySpan<T> token) where T : unmanaged
    {
        ref T source = ref MemoryMarshal.GetReference(token);
        int head = LuminJsonDocument.Unit(ref source, 0);
        bool negative = head == '-';
        int i = negative ? 1 : 0;
        if ((uint)(token.Length - i - 1) >= 9)
            return int.MinValue;
        int result = 0;
#if NET8_0_OR_GREATER
        if (typeof(T) == typeof(byte) && BitConverter.IsLittleEndian && token.Length - i >= 4)
        {
            ref byte input = ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, i));
            if (!TryReadDigitQuad(ref input, 1, out uint quad))
                return int.MinValue;
            result = (int)quad;
            i += 4;
        }
#endif
        for (; i < token.Length; i++)
        {
            uint digit = (uint)(LuminJsonDocument.Unit(ref source, i) - '0');
            if (digit > 9)
                return int.MinValue;
            result = result * 10 + (int)digit;
        }
        return negative ? -result : result;
    }

    /// <summary>Applies the target range before narrowing an original or edited integer.</summary>
    /// <typeparam name="T">Int32, UInt32, Int64 or UInt64.</typeparam>
    /// <param name="negative">Whether the source has a negative sign.</param>
    /// <param name="magnitude">The unsigned absolute value, including the magnitude of Int64.MinValue.</param>
    /// <param name="value">The result, or zero on failure.</param>
    /// <returns>Whether the requested integer can represent the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryDocumentInteger<T>(bool negative, ulong magnitude, out T value) where T : struct
    {
        value = default;
        if (typeof(T) == typeof(int))
        {
            if (magnitude > (negative ? 2147483648UL : int.MaxValue))
                return false;
            Unsafe.As<T, int>(ref value) = unchecked(negative ? -(int)magnitude : (int)magnitude);
        }
        else if (typeof(T) == typeof(long))
        {
            if (magnitude > (negative ? 1UL << 63 : long.MaxValue))
                return false;
            Unsafe.As<T, long>(ref value) = unchecked(negative ? -(long)magnitude : (long)magnitude);
        }
        else if (negative && magnitude != 0)
            return false;
        else if (typeof(T) == typeof(uint) && magnitude <= uint.MaxValue)
            Unsafe.As<T, uint>(ref value) = (uint)magnitude;
        else if (typeof(T) == typeof(ulong))
            Unsafe.As<T, ulong>(ref value) = magnitude;
        else
            return false;
        return true;
    }

    /// <summary>Composes a short decoded mantissa and power using the scalar reader's rounding path.</summary>
    /// <param name="mantissa">All significant and fractional digits as one unsigned value.</param>
    /// <param name="power">Decimal exponent applied to the mantissa.</param>
    /// <param name="negative">Whether the original token starts with a minus sign.</param>
    /// <param name="value">The rounded finite double on success.</param>
    /// <returns>Whether the composition succeeded without the long-token fallback.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryComposeDouble(ulong mantissa, int power, bool negative, out double value)
    {
        double number;
        if (power == 0 && mantissa <= long.MaxValue)
            number = (long)mantissa;
        else if (mantissa <= 1UL << 53 && (uint)(power + 22) <= 44)
        {
            ref double scale = ref LuminPackMarshal.GetNotNullArrayReference(s_pow10Double);
            number = power < 0 ? (double)(long)mantissa / Unsafe.Add(ref scale, -power)
                : (double)(long)mantissa * Unsafe.Add(ref scale, power);
        }
#if NET8_0_OR_GREATER
        else if (IntPtr.Size == 8 && TryRoundDocumentDouble(mantissa, power, out ulong rounded) &&
            rounded < 0x7ff0000000000000UL)
            number = BitConverter.UInt64BitsToDouble(rounded);
#endif
        else
        {
            value = default;
            return false;
        }
        value = negative ? -number : number;
        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Removes a known decimal point from a bounded seventeen-byte window and reduces sixteen digits.</summary>
    /// <remarks>Requires little-endian ARM64 with AdvSimd and dot-product support.
    /// Sixteen digits fit the significand. Wider vectors would exceed the nineteen-digit budget.</remarks>
    /// <param name="input">First digit of the window.</param>
    /// <param name="point">Zero-based position of the decimal point inside the first sixteen bytes.</param>
    /// <param name="value">The sixteen decimal digits on success.</param>
    /// <returns>Whether all sixteen remaining bytes were ASCII digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReadDecimalBlock(ref byte input, int point, out ulong value)
    {
        var lanes = Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        var digits = Vector128.ConditionalSelect(Vector128.LessThan(lanes, Vector128.Create((byte)point)),
            Vector128.LoadUnsafe(ref input), Vector128.LoadUnsafe(ref input, 1)) - Vector128.Create((byte)'0');
        if (Vector128.GreaterThanAny(digits, Vector128.Create((byte)9)))
        {
            value = 0;
            return false;
        }
        value = ReduceSixteenDigitsArm64(digits);
        return true;
    }
#endif

    /// <summary>Converts a validated decimal using the same long-token and rounding rules as the scalar reader.</summary>
    /// <typeparam name="TUnit">Byte or char.</typeparam>
    /// <param name="token">A validated number.</param>
    /// <param name="value">The decimal result, or zero on failure.</param>
    /// <returns>Whether the decimal is representable.</returns>
    private static bool TryDocumentDecimal<TUnit>(ReadOnlySpan<TUnit> token, out decimal value) where TUnit : unmanaged
    {
        bool success;
        if (token.Length >= LongNumberThreshold)
            success = TryParseLongNumber(token, out value);
        else if (typeof(TUnit) == typeof(byte))
            success = Utf8Parser.TryParse(MemoryMarshal.AsBytes(token), out value, out int used) && used == token.Length;
        else
            success = decimal.TryParse(MemoryMarshal.Cast<TUnit, char>(token), NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value);
        if (!success)
            value = default;
        return success;
    }

    /// <summary>Accumulates up to nineteen validated digits and scales them once when rounding is unambiguous.</summary>
    /// <typeparam name="TUnit">Byte or char.</typeparam>
    /// <typeparam name="T">Single, Double or Decimal.</typeparam>
    /// <param name="token">One validated number, with no whitespace or delimiter.</param>
    /// <param name="negative">Whether the number starts with a minus.</param>
    /// <param name="value">The rounded result, or zero on overflow.</param>
    /// <returns>Whether the requested type can represent a finite result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryDocumentReal<TUnit, T>(ReadOnlySpan<TUnit> token, bool negative, out T value)
        where TUnit : unmanaged where T : struct
    {
        value = default;
        ref TUnit first = ref MemoryMarshal.GetReference(token);
        int start = negative ? 1 : 0;
        int i = start;
        // The bounded path accepts nineteen digits, a point, e, a sign and up to three exponent digits.
        if (token.Length - start > 25)
            return TryDocumentRealSlow(token, out value);
        ulong mantissa = 0;
        int fraction = 0;
#if NET8_0_OR_GREATER
        if (typeof(TUnit) == typeof(byte) && AdvSimd.Arm64.IsSupported && Dp.IsSupported &&
            BitConverter.IsLittleEndian && token.Length - start >= 17)
        {
            // Both overlapping windows are inside this token. Drop the point before
            // reducing sixteen decimal digits with the integer reader's dot products.
            ref byte input = ref Unsafe.As<TUnit, byte>(ref Unsafe.Add(ref first, start));
            var head = Vector128.LoadUnsafe(ref input);
            var dots = Vector128.Equals(head, Vector128.Create((byte)'.'));
            ulong mask = AdvSimd.ShiftRightLogicalNarrowingLower(dots.AsUInt16(), 4).AsUInt64().ToScalar();
            int point = BitOperations.TrailingZeroCount(mask) >> 2;
            if (point < 16 && TryReadDecimalBlock(ref input, point, out mantissa))
            {
                i += 17;
                fraction = start + point + 1;
                goto Fraction;
            }
        }
        if (typeof(TUnit) == typeof(byte) && BitConverter.IsLittleEndian && token.Length - i >= 4 &&
            TryReadDigitQuad(ref Unsafe.As<TUnit, byte>(ref Unsafe.Add(ref first, i)), 1, out uint group))
        {
            mantissa = group;
            i += 4;
        }
#endif
        while (i < token.Length)
        {
            uint digit = (uint)(LuminJsonDocument.Unit(ref first, i) - '0');
            if (digit > 9)
                break;
            mantissa = unchecked(mantissa * 10 + digit);
            i++;
        }
        if (i < token.Length && LuminJsonDocument.Unit(ref first, i) == '.')
            fraction = ++i;
#if NET8_0_OR_GREATER
    Fraction:
#endif
        int power = 0;
        if (fraction != 0)
        {
#if NET8_0_OR_GREATER
            if (typeof(TUnit) == typeof(byte) && BitConverter.IsLittleEndian && token.Length - i >= 4 &&
                TryReadDigitQuad(ref Unsafe.As<TUnit, byte>(ref Unsafe.Add(ref first, i)), 1, out uint quad))
            {
                mantissa = unchecked(mantissa * 10000 + quad);
                i += 4;
            }
#endif
            while (i < token.Length)
            {
                uint digit = (uint)(LuminJsonDocument.Unit(ref first, i) - '0');
                if (digit > 9)
                    break;
                mantissa = unchecked(mantissa * 10 + digit);
                i++;
            }
            power = fraction - i;
        }
        // Only nineteen digits fit unconditionally. Discard any wrapped
        // significand and use the original token for exact rounding.
        if (i - start > (fraction != 0 ? 20 : 19))
            return TryDocumentRealSlow(token, out value);
        if (typeof(T) == typeof(decimal))
        {
            // Preserve the original scale. The framework parser handles the sign
            // and scale of zero, as well as exponent notation and longer inputs.
            if (i < token.Length || mantissa == 0)
                return TryDocumentRealSlow(token, out value);
            Unsafe.As<T, decimal>(ref value) = new decimal(unchecked((int)mantissa),
                unchecked((int)(mantissa >> 32)), 0, negative, (byte)-power);
            return true;
        }
        if (i < token.Length)
        {
            // The grammar check at indexing already proved the exponent and its first digit.
            if (++i == token.Length)
                return false;
            int sign = LuminJsonDocument.Unit(ref first, i);
            if (sign is '-' or '+')
                i++;
            if (token.Length - i > 3)
                return TryDocumentRealSlow(token, out value);
            int exponent = 0;
            for (; i < token.Length; i++)
                exponent = exponent * 10 + LuminJsonDocument.Unit(ref first, i) - '0';
            power += sign == '-' ? -exponent : exponent;
        }

        if (typeof(T) == typeof(double))
        {
            double number;
            if (power == 0 && mantissa <= long.MaxValue)
                number = (long)mantissa;
            else if (mantissa <= 1UL << 53 && (uint)(power + 22) <= 44)
            {
                ref double scale = ref LuminPackMarshal.GetNotNullArrayReference(s_pow10Double);
                number = power < 0 ? (double)(long)mantissa / Unsafe.Add(ref scale, -power)
                    : (double)(long)mantissa * Unsafe.Add(ref scale, power);
            }
#if NET8_0_OR_GREATER
            else if (IntPtr.Size == 8 && TryRoundScaled<double>(mantissa, power, true, out ulong bits) && bits < 0x7ff0000000000000UL)
                number = BitConverter.UInt64BitsToDouble(bits);
#endif
            else
                return TryDocumentRealSlow(token, out value);
            Unsafe.As<T, double>(ref value) = negative ? -number : number;
        }
        else
        {
            float number;
            if (power == 0 && mantissa <= long.MaxValue)
                number = (long)mantissa;
            else if (mantissa <= 1UL << 24 && (uint)(power + 10) <= 20)
            {
                ref float scale = ref LuminPackMarshal.GetNotNullArrayReference(s_pow10Float);
                number = power < 0 ? (float)(int)mantissa / Unsafe.Add(ref scale, -power)
                    : (float)(int)mantissa * Unsafe.Add(ref scale, power);
            }
#if NET8_0_OR_GREATER
            else if (IntPtr.Size == 8 && TryRoundScaled<float>(mantissa, power, true, out ulong bits) && bits < 0x7f800000)
                number = BitConverter.UInt32BitsToSingle((uint)bits);
#endif
            else
                return TryDocumentRealSlow(token, out value);
            Unsafe.As<T, float>(ref value) = negative ? -number : number;
        }
        return true;
    }

    /// <summary>Preserves midpoint rounding and signed underflow on the original numeric token.</summary>
    /// <typeparam name="TUnit">Byte or char.</typeparam>
    /// <typeparam name="T">Single, Double or Decimal.</typeparam>
    /// <param name="token">A complete validated number.</param>
    /// <param name="value">The finite result, or zero on failure.</param>
    /// <returns>Whether the conversion succeeded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryDocumentRealSlow<TUnit, T>(ReadOnlySpan<TUnit> token, out T value)
        where TUnit : unmanaged where T : struct
    {
        value = default;
        if (typeof(T) == typeof(decimal))
            return TryDocumentDecimal(token, out Unsafe.As<T, decimal>(ref value));
        ref double wide = ref Unsafe.As<T, double>(ref value);
        ref float narrow = ref Unsafe.As<T, float>(ref value);
        var format = NumberFormatInfo.InvariantInfo;
        bool success;
        if (token.Length >= LongNumberThreshold)
            success = typeof(T) == typeof(double) ? TryParseLongNumber(token, out wide) : TryParseLongNumber(token, out narrow);
        else if (typeof(TUnit) == typeof(byte))
        {
            var bytes = MemoryMarshal.AsBytes(token);
#if NET8_0_OR_GREATER
            if (CanParseShortFloatingPointUtf8(bytes))
            {
                int consumed;
                success = (typeof(T) == typeof(double)
                    ? Utf8Parser.TryParse(bytes, out wide, out consumed)
                    : Utf8Parser.TryParse(bytes, out narrow, out consumed)) && consumed == bytes.Length;
            }
            else
                success = typeof(T) == typeof(double) ? double.TryParse(bytes, NumberStyles.Float, format, out wide)
                    : float.TryParse(bytes, NumberStyles.Float, format, out narrow);
#else
            Span<char> chars = stackalloc char[bytes.Length];
            ref char target = ref MemoryMarshal.GetReference(chars);
            ref byte first = ref MemoryMarshal.GetReference(bytes);
            for (int i = 0; i < bytes.Length; i++)
                Unsafe.Add(ref target, i) = (char)Unsafe.Add(ref first, i);
            success = typeof(T) == typeof(double) ? double.TryParse(chars, NumberStyles.Float, format, out wide)
                : float.TryParse(chars, NumberStyles.Float, format, out narrow);
#endif
        }
        else
        {
            var chars = MemoryMarshal.Cast<TUnit, char>(token);
            success = typeof(T) == typeof(double) ? double.TryParse(chars, NumberStyles.Float, format, out wide)
                : float.TryParse(chars, NumberStyles.Float, format, out narrow);
        }
        if (success && (typeof(T) == typeof(double) ? double.IsFinite(wide) : float.IsFinite(narrow)))
            return true;
        value = default;
        return false;
    }
}
