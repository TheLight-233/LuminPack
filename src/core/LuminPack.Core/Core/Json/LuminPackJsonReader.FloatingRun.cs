#if NET8_0_OR_GREATER
using System;
using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Stages a complete array of built-in Single or Double values on a private reader.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The exact floating-point element type.</typeparam>
    /// <param name="storage">The successful lease to return to the shared pool.</param>
    /// <param name="count">The number of initialized elements.</param>
    /// <returns>True only after a complete array, otherwise the original reader remains unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRentFloatingPointArray<TOptions, T>(out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions
    {
        storage = null!;
        count = 0;
        if ((typeof(T) != typeof(float) && typeof(T) != typeof(double)) || Depth <= 0)
            return false;
        return TryRentCompactArray<TOptions, T>(out storage, out count);
    }

    /// <summary>Validates numeric tokens and separators in one pass before publishing the array end.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <typeparam name="T">The supported element type.</typeparam>
    /// <typeparam name="TCodeUnit">The encoding's code unit.</typeparam>
    /// <param name="capacity">Bounded storage estimate for the current array.</param>
    /// <param name="storage">The complete lease on success.</param>
    /// <param name="count">Number of valid values.</param>
    /// <returns>Whether all elements and the closing delimiter were consumed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryStageFloatingPoints<TOptions, T, TCodeUnit>(int capacity, out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
    {
        count = 0;
        storage = null!;
        int step = Unsafe.SizeOf<TCodeUnit>();
        int limit = Buffer.Length - step;
        int position = Position;
        ref byte source = ref MemoryMarshal.GetReference(Buffer);
        var rented = ArrayPool<T>.Shared.Rent(capacity);
        try
        {
            int index = 0;
            while (index < rented.Length && position <= limit)
            {
                if (step == 1 && BitConverter.IsLittleEndian && IntPtr.Size == 8 &&
                    TryReadCompactDecimal(ref Unsafe.Add(ref source, (nint)(uint)position), Buffer.Length - position,
                        out T value, out int length))
                {
                    rented[index++] = value;
                    position += length;
                }
                else
                {
                    if (!TryReadStagedFloat<TOptions, T, TCodeUnit>(ref rented[index], ref position) || position > limit)
                        break;
                    index++;
                }
                int separator = LoadPlainNumberCodeUnit(ref source, position, step);
                position += step;
                if (separator == ',')
                    continue;
                if (separator != ']')
                    break;
                Position = position;
                Depth--;
                CurrentTokenType = JsonTokenType.ArrayEnd;
                count = index;
                storage = rented;
                return true;
            }
        }
        finally
        {
            if (storage is null)
                ArrayPool<T>.Shared.Return(rented);
        }
        return false;
    }

    /// <summary>Uses the ordinary checked number reader for short tails and hard rounding cases.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="T">The floating-point element type.</typeparam>
    /// <typeparam name="TCodeUnit">The document code unit.</typeparam>
    /// <param name="item">An unpublished slot in the private lease.</param>
    /// <param name="position">Local cursor at the beginning of a possible number.</param>
    /// <returns>Whether a valid, finite number was read.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryReadStagedFloat<TOptions, T, TCodeUnit>(ref T item, ref int position)
        where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
    {
        int first = LoadPlainNumberCodeUnit(ref MemoryMarshal.GetReference(Buffer), position, Unsafe.SizeOf<TCodeUnit>());
        if ((uint)(first - '0') > 9 && first != '-')
            return false;
        var scan = this;
        scan.Position = position;
        scan.CurrentTokenType = JsonTokenType.Number;
        try
        {
            if (typeof(T) == typeof(double))
                Unsafe.As<T, double>(ref item) = scan.ReadDoubleEncoded<TOptions, TCodeUnit>();
            else
                Unsafe.As<T, float>(ref item) = scan.ReadFloatEncoded<TOptions, TCodeUnit>();
            position = scan.Position;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Accumulates a bounded decimal in one pass and accepts only proven rounding results.</summary>
    /// <typeparam name="T">The exact floating-point element type.</typeparam>
    /// <param name="first">First byte of the candidate number.</param>
    /// <param name="remaining">Available bytes starting at the first byte.</param>
    /// <param name="result">The decoded signed value on success.</param>
    /// <param name="length">Number of bytes before the checked separator.</param>
    /// <returns>False if the normal scanner must handle the number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadCompactDecimal<T>(ref byte first, int remaining, out T result, out int length)
    {
        result = default!;
        length = 0;
        // Like yyjson's read_num, stop the hot path at 19 digits. The widest probe includes
        // a sign, 19 digits, a decimal point and a separator. Exponents have separate bounds.
        if (remaining < 22)
            return false;
        bool negative = first == '-';
        int start = negative ? 1 : 0;
        ref byte input = ref Unsafe.Add(ref first, start);
        uint digit = (uint)(input - '0');
        if (digit > 9)
            return false;
        ulong number = digit;
        int position = 1;
        if (digit == 0)
            goto IntegerDone;
        if (TryReadDigitQuad(ref input, 1, out uint quad))
        {
            number = quad;
            position = 4;
            digit = (uint)(Unsafe.Add(ref input, 4) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 5;
            digit = (uint)(Unsafe.Add(ref input, 5) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 6;
            digit = (uint)(Unsafe.Add(ref input, 6) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 7;
            digit = (uint)(Unsafe.Add(ref input, 7) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 8;
            if ((uint)(Unsafe.Add(ref input, 8) - '0') <= 9)
                return false;
        }
        else
        {
            digit = (uint)(Unsafe.Add(ref input, 1) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 2;
            digit = (uint)(Unsafe.Add(ref input, 2) - '0');
            if (digit > 9)
                goto IntegerDone;
            number = number * 10 + digit;
            position = 3;
        }
    IntegerDone:
        int exponent = 0;
        if (Unsafe.Add(ref input, position) == '.')
        {
            int point = ++position;
            if (TryReadEightDigits(ref Unsafe.Add(ref input, position), out uint eight))
            {
                number = number * 100_000_000 + eight;
                position += 8;
            }
            if (position <= 16 && TryReadDigitQuad(ref Unsafe.Add(ref input, position), 1, out quad))
            {
                number = number * 10_000 + quad;
                position += 4;
            }
            while ((digit = (uint)(Unsafe.Add(ref input, position) - '0')) <= 9)
            {
                if (position >= 20)
                    return false;
                number = number * 10 + digit;
                position++;
            }
            if (position == point)
                return false;
            exponent = point - position;
        }
        position += start;
        byte separator = Unsafe.Add(ref first, position);
        if ((separator | 0x20) == 'e')
        {
            if (remaining - position < 3)
                return false;
            int sign = Unsafe.Add(ref first, ++position);
            if (sign is '+' or '-')
                position++;
            int power = 0;
            int digits = position;
            while (position < remaining)
            {
                digit = (uint)(Unsafe.Add(ref first, position) - '0');
                if (digit > 9)
                    break;
                if (power > 400)
                    return false;
                power = power * 10 + (int)digit;
                position++;
            }
            if (position == digits || position >= remaining)
                return false;
            exponent += sign == '-' ? -power : power;
            separator = Unsafe.Add(ref first, position);
        }
        if (separator is not ((byte)',' or (byte)']'))
            return false;
        // Exact powers permit a single correctly rounded operation at the target precision.
        if (typeof(T) == typeof(double))
        {
            double value;
            if (number <= (1UL << 53) && exponent is >= -22 and <= 22)
                value = exponent < 0 ? (double)(long)number / s_pow10Double[-exponent] : (double)(long)number * s_pow10Double[exponent];
            else if (TryRoundScaled<double>(number, exponent, true, out ulong bits))
                value = BitConverter.UInt64BitsToDouble(bits);
            else
                return false;
            Unsafe.As<T, double>(ref result) = negative ? -value : value;
        }
        else
        {
            float value;
            if (number <= (1UL << 24) && exponent is >= -10 and <= 10)
                value = exponent < 0 ? (float)(int)number / s_pow10Float[-exponent] : (float)(int)number * s_pow10Float[exponent];
            else if (TryRoundScaled<float>(number, exponent, true, out ulong bits))
                value = BitConverter.UInt32BitsToSingle((uint)bits);
            else
                return false;
            Unsafe.As<T, float>(ref result) = negative ? -value : value;
        }
        length = position;
        return true;
    }
}
#endif
