#if NET8_0_OR_GREATER
using System;
using System.Buffers;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads a fresh compact floating-point array with a bounded local prefix.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="T">Single or Double.</typeparam>
    /// <param name="values">The complete owned array on success.</param>
    /// <returns>False to resume ordinary array handling with the original reader.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadFreshFloatingPointArray<TOptions, T>(out T[] values)
        where TOptions : struct, ILuminPackOptions
    {
        values = null!;
        bool strict = IsBuiltInStrictJson<TOptions>();
        if ((typeof(T) != typeof(double) && typeof(T) != typeof(float)) || IntPtr.Size != 8 || !BitConverter.IsLittleEndian ||
            (!strict && !CanStageCollection<TOptions>(includeTokens: true)) || Depth <= 0 ||
            CurrentTokenType != JsonTokenType.ArrayStart || default(TOptions).JsonByteCount(1) != 1 ||
            (strict && (GrammarState != JsonStateValueOrEnd || IsCurrentContainerObject())) ||
            !HasArrayCapacityInput<TOptions>(1))
            return false;
        return TryReadFreshNumbers<TOptions, T>(strict, out values);
    }

    /// <summary>Reads complete adjacent floating-point arrays into private staging slots.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="TRow">An array of built-in Single or Double values.</typeparam>
    /// <param name="rows">Unused slots in the outer array's lease.</param>
    /// <returns>The number of complete rows, or zero with the reader unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public int ReadFreshFloatingPointRows<TOptions, TRow>(scoped Span<TRow> rows)
        where TOptions : struct, ILuminPackOptions
    {
        if (rows.IsEmpty || IntPtr.Size != 8 || !BitConverter.IsLittleEndian ||
            !IsBuiltInStrictJson<TOptions>() || default(TOptions).JsonByteCount(1) != 1 ||
            CurrentTokenType != JsonTokenType.ArrayStart || Depth < 2 ||
            GrammarState != JsonStateValueOrEnd || IsCurrentContainerObject() || !HasArrayCapacityInput<TOptions>(1))
            return 0;
        ref TRow first = ref MemoryMarshal.GetReference(rows);
        if (typeof(TRow) == typeof(double[]))
            return ReadFloatingRows<TOptions, double>(ref Unsafe.As<TRow, double[]>(ref first), rows.Length);
        if (typeof(TRow) == typeof(float[]))
            return ReadFloatingRows<TOptions, float>(ref Unsafe.As<TRow, float[]>(ref first), rows.Length);
        return 0;
    }

    /// <summary>Advances through checked sibling arrays, committing only through the last complete one.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <typeparam name="T">The proven element type.</typeparam>
    /// <param name="first">First writable slot in private storage.</param>
    /// <param name="capacity">Number of slots remaining in that storage.</param>
    /// <returns>Number of fully initialized slots.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadFloatingRows<TOptions, T>(scoped ref T[] first, int capacity)
        where TOptions : struct, ILuminPackOptions
    {
        // Siblings have the same parent, depth and array mark as the selected row.
        var parent = this;
        parent.Depth--;
        if (parent.IsCurrentContainerObject())
            return 0;
        int depth = Depth;
        int count = 0;
        int end = Position;
        int position = end;
        ref byte input = ref MemoryMarshal.GetReference(Buffer);
        Unsafe.SkipInit(out FloatingPrefix<T> local);
        do
        {
            int width = 0;
            do
            {
                if (width == LocalFloatingCapacity || position == Buffer.Length ||
                    !TryReadCompactDecimal(ref Unsafe.Add(ref input, position), Buffer.Length - position, true, out T value, out int length))
                    goto Done;
                local[width++] = value;
                position += length;
            } while (Unsafe.Add(ref input, position++) == ',');
            Unsafe.Add(ref first, count++) = CopyFloatingPrefix(ref local, width);
            end = position;
            depth--;
            if (count == capacity || Buffer.Length - position < 2 + CompactDecimalWindow ||
                Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, position)) != 0x5b2c)
                break;

            // A comma followed by '[' starts a sibling. Check depth immediately after
            // consuming the opener. A failed sibling leaves the separator for Read.
            position += 2;
            default(TOptions).CheckJsonDepth(++depth);
        } while (true);
    Done:
        if (count != 0)
        {
            Position = end;
            Depth--;
            GrammarState = JsonStateAfterValue;
            CompleteValue();
        }
        return count;
    }

    private const int LocalFloatingCapacity = 32;
    private const int CompactDecimalWindow = 22;

    /// <summary>The first few values of a private, uncommitted run.</summary>
    /// <typeparam name="T">Single or Double.</typeparam>
    [InlineArray(LocalFloatingCapacity)]
    private struct FloatingPrefix<T>
    {
        private T _first;
    }

    /// <summary>Stages the first values without a pool rental or a separate count scan.</summary>
    /// <typeparam name="TOptions">The built-in UTF-8 profile.</typeparam>
    /// <typeparam name="T">The validated floating-point element type.</typeparam>
    /// <param name="strict">Whether to update the enclosing grammar on success.</param>
    /// <param name="values">The complete result on success.</param>
    /// <returns>Whether all values and the closing delimiter were consumed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryReadFreshNumbers<TOptions, T>(bool strict, out T[] values)
        where TOptions : struct, ILuminPackOptions
    {
        values = null!;
        int position = Position;
        ref byte input = ref MemoryMarshal.GetReference(Buffer);
        // Only Single and Double enter this method, bounding stack use to 256 bytes.
        Unsafe.SkipInit(out FloatingPrefix<T> local);
        int count = 0;
        do
        {
            if (TryReadCompactDecimal(ref Unsafe.Add(ref input, position), Buffer.Length - position, wide: true, out T item, out int length))
                position += length;
            else if (position == Buffer.Length ||
                !TryReadStagedFloat<TOptions, T, byte>(ref item, ref position) || position >= Buffer.Length ||
                Unsafe.Add(ref input, position) is not ((byte)',' or (byte)']'))
                return false;

            local[count++] = item;
            if (Unsafe.Add(ref input, position++) == ']')
            {
                values = CopyFloatingPrefix(ref local, count);
                goto Complete;
            }
        } while (count < LocalFloatingCapacity);

        if (!TryCompleteFloatingArray<TOptions, T>(local, ref position, out values))
            return false;

    Complete:
        Position = position;
        Depth--;
        CurrentTokenType = JsonTokenType.ArrayEnd;
        if (strict)
            GrammarState = JsonStateAfterValue;
        return true;
    }

    /// <summary>Copies an initialized prefix of a checked row into its final array.</summary>
    /// <typeparam name="T">Single or Double.</typeparam>
    /// <param name="local">The private prefix storage.</param>
    /// <param name="count">The verified number of initialized elements.</param>
    /// <returns>A distinct exact-size array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T[] CopyFloatingPrefix<T>(ref FloatingPrefix<T> local, int count) =>
        count switch
        {
            1 => new T[] { local[0] },
            2 => new T[] { local[0], local[1] },
            3 => new T[] { local[0], local[1], local[2] },
            4 => new T[] { local[0], local[1], local[2], local[3] },
            _ => ((ReadOnlySpan<T>)local).Slice(0, count).ToArray()
        };

    /// <summary>Continues a larger array at the first unread value on a private cursor.</summary>
    /// <typeparam name="TOptions">The built-in UTF-8 profile.</typeparam>
    /// <typeparam name="T">The validated floating-point element type.</typeparam>
    /// <param name="prefix">The initialized local values.</param>
    /// <param name="position">The first unread byte, advanced only after a complete match.</param>
    /// <param name="values">The exact-size owned result.</param>
    /// <returns>Whether the remainder and closing delimiter were verified.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryCompleteFloatingArray<TOptions, T>(scoped ReadOnlySpan<T> prefix, ref int position, out T[] values)
        where TOptions : struct, ILuminPackOptions
    {
        values = null!;
        var scan = this;
        scan.Position = position;
        if (Buffer.Length - position < 2 || !scan.TryStageCompactArray<TOptions, T>(out var run, out int count))
            return false;
        try
        {
            if (count > 65536 - prefix.Length)
                return false;
            var result = new T[prefix.Length + count];
            prefix.CopyTo(result);
            run.AsSpan(0, count).CopyTo(result.AsSpan(prefix.Length));
            position = scan.Position;
            values = result;
            return true;
        }
        finally
        {
            ArrayPool<T>.Shared.Return(run);
        }
    }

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
    /// <param name="wide">Whether the structural hint favors long decimal significands.</param>
    /// <param name="capacity">Bounded storage estimate for the current array.</param>
    /// <param name="storage">The complete lease on success.</param>
    /// <param name="count">Number of valid values.</param>
    /// <returns>Whether all elements and the closing delimiter were consumed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryStageFloatingPoints<TOptions, T, TCodeUnit>(int capacity, bool wide, out T[] storage, out int count)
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
                    TryReadCompactDecimal(ref Unsafe.Add(ref source, (nint)(uint)position), Buffer.Length - position, wide,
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
    /// <param name="wide">Whether to probe for sixteen-digit significands.</param>
    /// <param name="first">First byte of the candidate number.</param>
    /// <param name="remaining">Available bytes starting at the first byte.</param>
    /// <param name="result">The decoded signed value on success.</param>
    /// <param name="length">Number of bytes before the checked separator.</param>
    /// <returns>False if the normal scanner must handle the number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadCompactDecimal<T>(ref byte first, int remaining, bool wide, out T result, out int length)
    {
        result = default!;
        length = 0;
        // Like yyjson's read_num, stop the hot path at 19 digits. The widest probe includes
        // a sign, 19 digits, a decimal point and a separator. Exponents have separate bounds.
        if (remaining < CompactDecimalWindow)
            return false;
        bool negative = first == '-';
        int start = negative ? 1 : 0;
        ref byte input = ref Unsafe.Add(ref first, start);
        uint digit = (uint)(input - '0');
        if (digit > 9)
            return false;
        int exponent = 0;
        ulong number = digit;
        int position = 1;
        if (typeof(T) == typeof(double) && AdvSimd.Arm64.IsSupported && Dp.IsSupported && wide)
        {
            // The bounded significand window includes both overlapping loads. Remove
            // exactly one decimal point and validate all remaining lanes as digits.
            var head = Vector128.LoadUnsafe(ref input);
            var dots = Vector128.Equals(head, Vector128.Create((byte)'.'));
            ulong mask = AdvSimd.ShiftRightLogicalNarrowingLower(dots.AsUInt16(), 4).AsUInt64().ToScalar();
            int point = BitOperations.TrailingZeroCount(mask) >> 2;
            if (point < 16 && (digit != 0 || point == 1))
            {
                var lanes = Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
                var compact = Vector128.ConditionalSelect(Vector128.LessThan(lanes, Vector128.Create((byte)point)),
                    head, Vector128.LoadUnsafe(ref input, 1));
                var digits = compact - Vector128.Create((byte)'0');
                if (!Vector128.GreaterThanAny(digits, Vector128.Create((byte)9)))
                {
                    number = ReduceSixteenDigitsArm64(digits);
                    position = 17;
                    exponent = point - 16;
                    while ((digit = (uint)(Unsafe.Add(ref input, position) - '0')) <= 9)
                    {
                        if (position == 20)
                            return false;
                        number = number * 10 + digit;
                        position++;
                        exponent--;
                    }
                    goto SignificandDone;
                }
            }
        }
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
            {
                // Continue through the 19-digit cutoff of yyjson's read_num.
                // Only complete groups fit here. The last digits keep their own width check.
                if (TryReadEightDigits(ref Unsafe.Add(ref input, 8), out uint eight))
                {
                    number = number * 100_000_000 + eight;
                    position = 16;
                }
                else if (TryReadDigitQuad(ref Unsafe.Add(ref input, 8), 1, out uint next))
                {
                    number = number * 10_000 + next;
                    position = 12;
                }
                while ((digit = (uint)(Unsafe.Add(ref input, position) - '0')) <= 9)
                {
                    if (position == 19)
                        return false;
                    number = number * 10 + digit;
                    position++;
                }
            }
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
        if (Unsafe.Add(ref input, position) == '.')
        {
            int point = ++position;
            // For short fractions, stop at the first separator without trying both
            // the eight- and four-digit probes. Keep the 19-digit budget including the integer.
            if (typeof(T) == typeof(double) && !wide && position <= 18)
            {
                uint a = (uint)(Unsafe.Add(ref input, position) - '0');
                uint b = (uint)(Unsafe.Add(ref input, position + 1) - '0');
                if (a <= 9 && b <= 9 && (uint)(Unsafe.Add(ref input, position + 2) - '0') > 9)
                {
                    number = number * 100 + a * 10 + b;
                    position += 2;
                    exponent = -2;
                    goto SignificandDone;
                }
            }
            // The point occupies one byte of the 20-byte significand window.
            if (position <= 12 && TryReadEightDigits(ref Unsafe.Add(ref input, position), out uint eight))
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
    SignificandDone:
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
