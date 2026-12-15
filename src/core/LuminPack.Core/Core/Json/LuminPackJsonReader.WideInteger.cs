#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Parses up to 39 decimal digits without overflowing a partial result.</summary>
    /// <typeparam name="T">The requested signed or unsigned 128-bit integer.</typeparam>
    /// <typeparam name="TUnit">A UTF-8 byte or UTF-16 character.</typeparam>
    /// <param name="text">The complete unescaped token.</param>
    /// <param name="value">The result when the token has a supported form and fits.</param>
    /// <returns>Whether the ordinary invariant parser can be skipped.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseWideInteger<T, TUnit>(scoped ReadOnlySpan<TUnit> text, out T value)
        where T : struct where TUnit : unmanaged
    {
        value = default;
        if (!BitConverter.IsLittleEndian || (uint)(text.Length - 1) >= 40)
            return false;
        int step = Unsafe.SizeOf<TUnit>();
        ref byte first = ref Unsafe.As<TUnit, byte>(ref MemoryMarshal.GetReference(text));
        bool negative = typeof(T) == typeof(Int128) && LoadPlainNumberCodeUnit(ref first, 0, step) == '-';
        int length = text.Length - (negative ? 1 : 0);
        if ((uint)(length - 1) >= 39)
            return false;
        ref byte digits = ref Unsafe.Add(ref first, negative ? step : 0);
        if (length <= 19)
        {
            if (!TryReadDecimalPart(ref digits, length, step, out ulong part))
                return false;
            UInt128 small = negative ? unchecked((UInt128)(-(Int128)part)) : part;
            value = Unsafe.As<UInt128, T>(ref small);
            return true;
        }

        // Each 19-digit part is below 10^19. Only a 39th digit could overflow the unsigned sum.
        const ulong Scale = 10_000_000_000_000_000_000;
        int leading = length == 39 ? 1 : 0;
        if (!TryReadDecimalPart(ref Unsafe.Add(ref digits, leading * step), length - 19 - leading, step, out ulong high) ||
            !TryReadDecimalPart(ref Unsafe.Add(ref digits, (length - 19) * step), 19, step, out ulong low))
            return false;
        UInt128 bits = (UInt128)high * Scale + low;
        if (leading != 0)
        {
            uint digit = (uint)(LoadPlainNumberCodeUnit(ref digits, 0, step) - '0');
            if (digit > 3)
                return false;
            UInt128 prefix = (UInt128)digit * Scale * Scale;
            if (bits > UInt128.MaxValue - prefix)
                return false;
            bits += prefix;
        }
        if (typeof(T) == typeof(Int128))
        {
            if (bits > (UInt128)Int128.MaxValue + (negative ? 1u : 0u))
                return false;
            if (negative)
                bits = unchecked(0 - bits);
        }
        value = Unsafe.As<UInt128, T>(ref bits);
        return true;
    }

    /// <summary>Reads a validated span of one to nineteen code units as an unsigned decimal part.</summary>
    /// <param name="first">The first byte in a bounded little-endian window.</param>
    /// <param name="length">The available units in the part.</param>
    /// <param name="step">Bytes per code unit.</param>
    /// <param name="number">The parsed digits.</param>
    /// <returns>Whether every code unit was a decimal digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadDecimalPart(ref byte first, int length, int step, out ulong number)
    {
        number = 0;
        int position = 0;
        while (position <= length - 4)
        {
            if (!TryReadDigitQuad(ref Unsafe.Add(ref first, position * step), step, out uint quad))
                return false;
            number = number * 10000 + quad;
            position += 4;
        }
        while (position < length)
        {
            uint digit = (uint)(LoadPlainNumberCodeUnit(ref first, position * step, step) - '0');
            if (digit > 9)
                return false;
            number = number * 10 + digit;
            position++;
        }
        return true;
    }
}
#endif
