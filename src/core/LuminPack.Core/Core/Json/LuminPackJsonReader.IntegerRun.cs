#if NET8_0_OR_GREATER
using System;
using System.Runtime.Intrinsics;
using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads a complete compact array of built-in integers into a temporary lease.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The exact integer element type.</typeparam>
    /// <param name="storage">On success the caller must return this array to the shared pool.</param>
    /// <param name="count">The number of initialized elements on success.</param>
    /// <returns>True after consuming the closing bracket, or false with the reader unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRentIntegerArray<TOptions, T>(out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions
    {
        storage = null!;
        count = 0;
        if (!LuminPackMarshal.IsFixedInteger<T>())
            return false;
        return TryRentCompactArray<TOptions, T>(out storage, out count);
    }

    /// <summary>Checks a complete compact integer array in private local storage before publishing the cursor.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="T">The exact built-in integer type.</typeparam>
    /// <param name="scratch">Private staging slots, which may be modified even on a miss.</param>
    /// <param name="count">The number of complete staged values, or zero on failure.</param>
    /// <returns>True after validating and consuming the closing bracket. A miss leaves the reader unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadLocalIntegerRun<TOptions, T>(scoped Span<T> scratch, out int count)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        count = 0;
        bool strict = IsBuiltInStrictJson<TOptions>();
        if (!LuminPackMarshal.IsFixedInteger<T>() || scratch.Length is 0 or > 64 ||
            (!strict && !CanStageCollection<TOptions>(includeTokens: true)) ||
            CurrentTokenType != JsonTokenType.ArrayStart || Depth <= 0 ||
            (strict && (GrammarState != JsonStateValueOrEnd || IsCurrentContainerObject())) ||
            !HasArrayCapacityInput<TOptions>(2))
            return false;

        int width = default(TOptions).JsonByteCount(1);
        int window = 2 * scratch.Length * width;
        int available = Buffer.Length - Position;
        if (available > window)
        {
            var prefix = Buffer.Slice(Position, Math.Min(available, 2 * window));
            if (width == 1 ? !FitsLocalIntegerRun(prefix, (byte)']', (byte)',', scratch.Length) :
                !FitsLocalIntegerRun(MemoryMarshal.Cast<byte, char>(prefix), ']', ',', scratch.Length))
                return false;
        }
        if (Buffer.Overlaps(MemoryMarshal.AsBytes(scratch)))
            return false;
        bool complete = width == 1
            ? TryStageIntegerRun<byte, T, byte>(scratch, Position, 0, out count)
            : TryStageIntegerRun<char, T, byte>(scratch, Position, 0, out count);
        if (complete && strict)
            GrammarState = JsonStateAfterValue;
        return complete;
    }

    /// <summary>Checks a short prefix for an array that fits the private staging span.</summary>
    /// <typeparam name="TCodeUnit">The document code unit.</typeparam>
    /// <param name="prefix">At most four code units per available slot.</param>
    /// <param name="close">The closing bracket.</param>
    /// <param name="comma">The integer separator.</param>
    /// <param name="capacity">The number of private slots.</param>
    /// <returns>Whether a complete compact integer array can fit without renting storage.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool FitsLocalIntegerRun<TCodeUnit>(ReadOnlySpan<TCodeUnit> prefix, TCodeUnit close, TCodeUnit comma,
        int capacity) where TCodeUnit : IEquatable<TCodeUnit>
    {
        int length = prefix.IndexOf(close);
        // Require at least a digit and a delimiter per item. Only a longer prefix needs a comma count.
        return length >= 0 && (length < 2 * capacity || prefix.Slice(0, length).Count(comma) < capacity);
    }

    /// <summary>Stages a complete compact array of Booleans or nullable integral or Boolean values.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The exact supported element type, including its nullability.</typeparam>
    /// <param name="storage">The successful lease to return to the shared pool.</param>
    /// <param name="count">The number of initialized elements.</param>
    /// <returns>Whether the entire array was consumed. A failure leaves the reader unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRentPrimitiveArray<TOptions, T>(out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions
    {
        if (BitConverter.IsLittleEndian && (typeof(T) == typeof(bool) || typeof(T) == typeof(bool?) ||
            typeof(T) == typeof(int?) || typeof(T) == typeof(long?) || typeof(T) == typeof(uint?) || typeof(T) == typeof(ulong?) ||
            typeof(T) == typeof(sbyte?) || typeof(T) == typeof(byte?) || typeof(T) == typeof(short?) || typeof(T) == typeof(ushort?)))
            return TryRentCompactArray<TOptions, T>(out storage, out count);
        storage = null!;
        count = 0;
        return false;
    }

    /// <summary>Bounds an array lease before consuming any tokens from the current input.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The validated built-in element type.</typeparam>
    /// <param name="storage">The successful lease.</param>
    /// <param name="count">The number of initialized elements.</param>
    /// <returns>Whether the compact array was fully staged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryRentCompactArray<TOptions, T>(out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions
    {
        storage = null!;
        count = 0;
        bool strict = IsBuiltInStrictJson<TOptions>();
        if ((!strict && !CanStageCollection<TOptions>(includeTokens: true)) ||
            CurrentTokenType != JsonTokenType.ArrayStart ||
            (strict && (Depth <= 0 || GrammarState != JsonStateValueOrEnd || IsCurrentContainerObject())) ||
            !HasArrayCapacityInput<TOptions>(24))
            return false;

        bool complete = TryStageCompactArray<TOptions, T>(out storage, out count);
        if (strict && complete)
            GrammarState = JsonStateAfterValue;
        return complete;
    }

    /// <summary>Chooses a bounded lease and digit width without publishing an incomplete run.</summary>
    /// <typeparam name="TOptions">The admitted document profile.</typeparam>
    /// <typeparam name="T">The exact built-in element type.</typeparam>
    /// <param name="storage">The successful lease to return to the shared pool.</param>
    /// <param name="count">The number of initialized elements.</param>
    /// <returns>Whether all elements and the closing bracket were consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryStageCompactArray<TOptions, T>(out T[] storage, out int count)
        where TOptions : struct, ILuminPackOptions
    {
        // One digit and one delimiter are the smallest record. Cap larger leases using a structural hint.
        bool wide = false;
        int available = (Buffer.Length - Position) / (2 * default(TOptions).JsonByteCount(1));
        if (available > 4096)
        {
            var tail = Buffer.Slice(Position);
            int length;
            int hint = default(TOptions).JsonByteCount(1) == 1
                ? CompactArrayCapacity(tail, (byte)']', (byte)',', out length)
                : CompactArrayCapacity(MemoryMarshal.Cast<byte, char>(tail), ']', ',', out length);
            if (hint is <= 0 or > 65536)
            {
                storage = null!;
                count = 0;
                return false;
            }
            available = Math.Min(hint, available);
            wide = length >= 16 * hint;
            // Use the structural hint to keep wide decoding out of short-number loops.
            if (BitConverter.IsLittleEndian && length >= 8 * hint &&
                (typeof(T) == typeof(int) || typeof(T) == typeof(uint) || typeof(T) == typeof(long) || typeof(T) == typeof(ulong) ||
                 typeof(T) == typeof(int?) || typeof(T) == typeof(uint?) || typeof(T) == typeof(long?) || typeof(T) == typeof(ulong?)))
                return default(TOptions).JsonByteCount(1) == 1
                    ? TryRentIntegerArrayCore<byte, T, uint>(available, out storage, out count)
                    : TryRentIntegerArrayCore<char, T, uint>(available, out storage, out count);
        }
        if (typeof(T) == typeof(double) || typeof(T) == typeof(float))
            return default(TOptions).JsonByteCount(1) == 1
                ? TryStageFloatingPoints<TOptions, T, byte>(available, wide, out storage, out count)
                : TryStageFloatingPoints<TOptions, T, char>(available, false, out storage, out count);
        return default(TOptions).JsonByteCount(1) == 1
            ? TryRentIntegerArrayCore<byte, T, byte>(available, out storage, out count)
            : TryRentIntegerArrayCore<char, T, byte>(available, out storage, out count);
    }

    /// <summary>Estimates a large compact array count without trusting delimiters for syntax or input bounds.</summary>
    /// <typeparam name="TCodeUnit">The document's code unit type.</typeparam>
    /// <param name="tail">Input following the opening bracket.</param>
    /// <param name="close">The closing bracket.</param>
    /// <param name="comma">The element separator.</param>
    /// <returns>The speculative count or zero beyond the lookahead limit.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CompactArrayCapacity<TCodeUnit>(ReadOnlySpan<TCodeUnit> tail, TCodeUnit close, TCodeUnit comma)
        where TCodeUnit : IEquatable<TCodeUnit> => CompactArrayCapacity(tail, close, comma, out _);

    /// <summary>Estimates the element count and length of the current bounded array.</summary>
    /// <typeparam name="TCodeUnit">The active code unit.</typeparam>
    /// <param name="tail">Remaining input after the opening token.</param>
    /// <param name="close">The closing delimiter.</param>
    /// <param name="comma">The element separator.</param>
    /// <param name="length">The offset of the first closing delimiter, or a negative value on a miss.</param>
    /// <returns>The bounded estimate used only for storage and decoder selection.</returns>
    private static int CompactArrayCapacity<TCodeUnit>(ReadOnlySpan<TCodeUnit> tail, TCodeUnit close, TCodeUnit comma, out int length)
        where TCodeUnit : IEquatable<TCodeUnit>
    {
        // Bound the lookahead independently of a potentially much larger enclosing document.
        length = tail.Slice(0, Math.Min(262144, tail.Length)).IndexOf(close);
        return length <= 0 ? 0 : tail.Slice(0, length).Count(comma) + 1;
    }

    /// <summary>Validates the staged elements before publishing any position, depth or array changes.</summary>
    /// <typeparam name="TCodeUnit">The current document's byte or character code unit.</typeparam>
    /// <typeparam name="T">The exact integer element type.</typeparam>
    /// <typeparam name="TDigits">A byte selects scalar digits. A uint also permits wide decimal blocks.</typeparam>
    /// <param name="capacity">The bounded rental size. Every store still checks the actual array length.</param>
    /// <param name="storage">The caller-owned lease on success.</param>
    /// <param name="count">The number of staged elements.</param>
    /// <returns>Whether the entire array fits the bounded run.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryRentIntegerArrayCore<TCodeUnit, T, TDigits>(int capacity, out T[] storage, out int count)
        where TCodeUnit : unmanaged
    {
        var rented = ArrayPool<T>.Shared.Rent(capacity);
        // Keep small local runs on the scalar path. Only the private cursor
        // advances here. The scalar loop still checks the final value and delimiter.
        int initial = Position;
        int prefix = 0;
        int step = Unsafe.SizeOf<TCodeUnit>();
        if (typeof(TDigits) == typeof(byte) && LuminPackMarshal.IsFixedInteger<T>() && Unsafe.SizeOf<IntPtr>() == 8 &&
            Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && rented.Length >= 128 &&
            initial <= Buffer.Length - 16 * step && LoadPlainNumberCodeUnit(ref MemoryMarshal.GetReference(Buffer), initial + step, step) == ',')
        {
            prefix = StageDigitPairs<TCodeUnit, T>(Buffer.Slice(initial), rented);
            initial += prefix * (2 * step);
        }
        if (TryStageIntegerRun<TCodeUnit, T, TDigits>(rented, initial, prefix, out count))
        {
            storage = rented;
            return true;
        }
        ArrayPool<T>.Shared.Return(rented);
        storage = null!;
        return false;
    }

    /// <summary>Stages complete groups of eight single decimal digits followed by commas.</summary>
    /// <typeparam name="TCodeUnit">A UTF-8 byte or a UTF-16 character.</typeparam>
    /// <typeparam name="T">The exact fixed-width integer destination.</typeparam>
    /// <param name="input">The remaining document starting at the first digit.</param>
    /// <param name="destination">The private element buffer.</param>
    /// <returns>The number of validated elements before the first incomplete or different group.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int StageDigitPairs<TCodeUnit, T>(ReadOnlySpan<byte> input, scoped Span<T> destination)
        where TCodeUnit : unmanaged
    {
        int width = 2 * Unsafe.SizeOf<TCodeUnit>();
        int bound = Math.Min(input.Length / width, destination.Length) - 8;
        ref byte source = ref MemoryMarshal.GetReference(input);
        int index = 0;
        while (index <= bound)
        {
            ref byte cursor = ref Unsafe.Add(ref source, (nint)(uint)(index * width));
            // On little-endian input each lane holds a digit in its low half and
            // a comma in its high half. Subtracting the pair "0," gives 0..9 only
            // when both code units match, including the high bytes of UTF-16.
            Vector128<ushort> digits;
            if (Unsafe.SizeOf<TCodeUnit>() == 1)
            {
                digits = Vector128.LoadUnsafe(ref cursor).AsUInt16() - Vector128.Create((ushort)0x2C30);
                if (!Vector128.LessThanOrEqualAll(digits, Vector128.Create((ushort)9)))
                    break;
            }
            else
            {
                var bias = Vector128.Create(0x002C0030u);
                var a = Vector128.LoadUnsafe(ref cursor).AsUInt32() - bias;
                var b = Vector128.LoadUnsafe(ref cursor, 16).AsUInt32() - bias;
                if (!Vector128.LessThanOrEqualAll(Vector128.Max(a, b), Vector128.Create(9u)))
                    break;
                digits = Vector128.Narrow(a, b);
            }
            ref T slot = ref Unsafe.Add(ref MemoryMarshal.GetReference(destination), (nint)(uint)index);
            if (Unsafe.SizeOf<T>() == 1)
                Vector128.Narrow(digits, digits).GetLower().StoreUnsafe(ref Unsafe.As<T, byte>(ref slot));
            else if (Unsafe.SizeOf<T>() == 2)
                digits.StoreUnsafe(ref Unsafe.As<T, ushort>(ref slot));
            else if (Unsafe.SizeOf<T>() == 4)
            {
                Vector128.WidenLower(digits).StoreUnsafe(ref Unsafe.As<T, uint>(ref slot));
                Vector128.WidenUpper(digits).StoreUnsafe(ref Unsafe.As<T, uint>(ref slot), 4);
            }
            else
            {
                var first = Vector128.WidenLower(digits);
                var last = Vector128.WidenUpper(digits);
                Vector128.WidenLower(first).StoreUnsafe(ref Unsafe.As<T, ulong>(ref slot));
                Vector128.WidenUpper(first).StoreUnsafe(ref Unsafe.As<T, ulong>(ref slot), 2);
                Vector128.WidenLower(last).StoreUnsafe(ref Unsafe.As<T, ulong>(ref slot), 4);
                Vector128.WidenUpper(last).StoreUnsafe(ref Unsafe.As<T, ulong>(ref slot), 6);
            }
            index += 8;
        }
        return index;
    }

    /// <summary>Decodes into private storage and commits the cursor only after the closing bracket.</summary>
    /// <typeparam name="TCodeUnit">The document character width.</typeparam>
    /// <typeparam name="T">The checked primitive or nullable element type.</typeparam>
    /// <typeparam name="TDigits">Whether to use scalar digits or wide decimal blocks.</typeparam>
    /// <param name="destination">The local or rented staging span.</param>
    /// <param name="position">The private byte offset following any verified prefix.</param>
    /// <param name="index">The number of elements already validated in the destination.</param>
    /// <param name="count">The completed element count, or zero on failure.</param>
    /// <returns>Whether every element and its delimiter were valid.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryStageIntegerRun<TCodeUnit, T, TDigits>(scoped Span<T> destination, int position, int index, out int count)
        where TCodeUnit : unmanaged
    {
        int step = Unsafe.SizeOf<TCodeUnit>();
        int limit = Buffer.Length - step;
        bool boolean = typeof(T) == typeof(bool) || typeof(T) == typeof(bool?);
        bool optional = typeof(T) == typeof(int?) || typeof(T) == typeof(long?) || typeof(T) == typeof(uint?) ||
            typeof(T) == typeof(ulong?) || typeof(T) == typeof(sbyte?) || typeof(T) == typeof(byte?) ||
            typeof(T) == typeof(short?) || typeof(T) == typeof(ushort?);
        int width = !optional ? Unsafe.SizeOf<T>() :
            typeof(T) == typeof(long?) || typeof(T) == typeof(ulong?) ? 8 :
            typeof(T) == typeof(int?) || typeof(T) == typeof(uint?) ? 4 :
            typeof(T) == typeof(short?) || typeof(T) == typeof(ushort?) ? 2 : 1;
        bool signed = typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(short) || typeof(T) == typeof(sbyte) ||
            typeof(T) == typeof(int?) || typeof(T) == typeof(long?) || typeof(T) == typeof(short?) || typeof(T) == typeof(sbyte?);
        ulong maximum = (signed ? (ulong)long.MaxValue : ulong.MaxValue) >> (8 * (8 - width));
        ref byte source = ref MemoryMarshal.GetReference(Buffer);
        while (index < destination.Length && position <= limit)
        {
            int unit = LoadPlainNumberCodeUnit(ref source, position, step);
            if (boolean || (optional && unit == 'n'))
            {
                if (position > limit - 4 * step)
                    break;
                ref byte literal = ref Unsafe.Add(ref source, (nint)(uint)position);
                ulong prefix = step == 1 ? LuminPackReader.Read<uint>(ref literal) : LuminPackReader.Read<ulong>(ref literal);
                position += 4 * step;
                if (typeof(T) != typeof(bool) && prefix == (step == 1 ? 0x6C6C756EUL : 0x006C006C0075006EUL))
                    destination[index++] = default!;
                else if (boolean)
                {
                    bool value = prefix == (step == 1 ? 0x65757274UL : 0x0065007500720074UL);
                    if (!value)
                    {
                        if (prefix != (step == 1 ? 0x736C6166UL : 0x0073006C00610066UL) ||
                            position > limit - step || LoadPlainNumberCodeUnit(ref source, position, step) != 'e')
                            break;
                        position += step;
                    }
                    if (typeof(T) == typeof(bool))
                        Unsafe.As<T, bool>(ref destination[index++]) = value;
                    else
                        Unsafe.As<T, bool?>(ref destination[index++]) = value;
                }
                else
                    break;
                unit = LoadPlainNumberCodeUnit(ref source, position, step);
            }
            else
            {
                bool negative = unit == '-';
                if (negative)
                {
                    if (!signed)
                        break;
                    position += step;
                    if (position > limit)
                        break;
                    unit = LoadPlainNumberCodeUnit(ref source, position, step);
                }
                uint first = (uint)(unit - '0');
                if (first > 9)
                    break;
                ulong number = first;
                int start = position;
                if (typeof(TDigits) == typeof(uint) && first != 0)
                {
                    if (width == 8 && position <= limit - 16 * step &&
                        TryReadSixteenDigits(ref Unsafe.Add(ref source, (nint)(uint)position), step, out ulong block))
                    {
                        number = block;
                        position += 15 * step;
                    }
                    else if (Unsafe.SizeOf<IntPtr>() == 8 && step == 1 && position <= limit - 8 &&
                        TryReadEightDigits(ref Unsafe.Add(ref source, (nint)(uint)position), out uint eight))
                    {
                        number = eight;
                        position += 7;
                    }
                    else if (position <= limit - 4 * step &&
                        TryReadDigitQuad(ref Unsafe.Add(ref source, (nint)(uint)position), step, out uint quad))
                    {
                        number = quad;
                        position += 4 * step;
                        while (position - start < 16 * step && position <= limit - 4 * step &&
                            TryReadDigitQuad(ref Unsafe.Add(ref source, (nint)(uint)position), step, out quad))
                        {
                            number = number * 10000 + quad;
                            position += 4 * step;
                        }
                        position -= step;
                    }
                }
                // One window check covers the trailing digits and their delimiter. A wide prefix
                // can already contain 16 digits, so it may only take three more before the
                // overflow-checked tail. A scalar prefix has just the first digit.
                bool scalar = typeof(TDigits) == typeof(byte) && width >= 4;
                if (first != 0 && position <= limit - (scalar ? 8 : 4) * step)
                {
                    unit = LoadPlainNumberCodeUnit(ref source, position + step, step);
                    uint next = (uint)(unit - '0');
                    if (next > 9)
                    {
                        position += step;
                        goto DigitEnd;
                    }
                    number = number * 10 + next;
                    unit = LoadPlainNumberCodeUnit(ref source, position + 2 * step, step);
                    next = (uint)(unit - '0');
                    if (next > 9)
                    {
                        position += 2 * step;
                        goto DigitEnd;
                    }
                    number = number * 10 + next;
                    unit = LoadPlainNumberCodeUnit(ref source, position + 3 * step, step);
                    next = (uint)(unit - '0');
                    if (next > 9)
                    {
                        position += 3 * step;
                        goto DigitEnd;
                    }
                    number = number * 10 + next;
                    if (scalar)
                    {
                        unit = LoadPlainNumberCodeUnit(ref source, position + 4 * step, step);
                        next = (uint)(unit - '0');
                        if (next > 9)
                        {
                            position += 4 * step;
                            goto DigitEnd;
                        }
                        number = number * 10 + next;
                        unit = LoadPlainNumberCodeUnit(ref source, position + 5 * step, step);
                        next = (uint)(unit - '0');
                        if (next > 9)
                        {
                            position += 5 * step;
                            goto DigitEnd;
                        }
                        number = number * 10 + next;
                        unit = LoadPlainNumberCodeUnit(ref source, position + 6 * step, step);
                        next = (uint)(unit - '0');
                        if (next > 9)
                        {
                            position += 6 * step;
                            goto DigitEnd;
                        }
                        number = number * 10 + next;
                        unit = LoadPlainNumberCodeUnit(ref source, position + 7 * step, step);
                        next = (uint)(unit - '0');
                        if (next > 9)
                        {
                            position += 7 * step;
                            goto DigitEnd;
                        }
                        number = number * 10 + next;
                        position += 7 * step;
                    }
                    else
                        position += 3 * step;
                }
                while (true)
                {
                    position += step;
                    if (position > limit)
                        goto Fallback;
                    unit = LoadPlainNumberCodeUnit(ref source, position, step);
                    uint digit = (uint)(unit - '0');
                    if (digit > 9)
                        break;
                    if (first == 0)
                        goto Fallback;
                    // A twentieth digit is possible only for UInt64. Check the final multiply before it can overflow.
                    if (position - start >= 19 * step &&
                        ((typeof(T) != typeof(ulong) && typeof(T) != typeof(ulong?)) || position - start > 19 * step ||
                         number > ulong.MaxValue / 10 || (number == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10)))
                        goto Fallback;
                    number = number * 10 + digit;
                }
            DigitEnd:
                if (number > maximum + (negative ? 1UL : 0UL))
                    break;
                ulong bits = negative ? unchecked(0UL - number) : number;
                ref T slot = ref destination[index++];
                if (optional)
                    StoreOptionalInteger(ref slot, bits);
                else
                    StoreIntegerBits(ref slot, bits);
            }
            position += step;
            if (unit == ',')
                continue;
            if (unit != ']')
                break;

            Position = position;
            Depth--;
            CurrentTokenType = JsonTokenType.ArrayEnd;
            count = index;
            return true;
        }
    Fallback:
        count = 0;
        return false;
    }

    /// <summary>Stores the checked bits of a non-nullable integer without a conversion through object.</summary>
    /// <typeparam name="T">One of the eight exact built-in integer types.</typeparam>
    /// <param name="slot">The result slot.</param>
    /// <param name="bits">The two's complement representation after range validation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreIntegerBits<T>(ref T slot, ulong bits)
    {
        if (Unsafe.SizeOf<T>() == sizeof(int))
            Unsafe.As<T, uint>(ref slot) = unchecked((uint)bits);
        else if (Unsafe.SizeOf<T>() == sizeof(long))
            Unsafe.As<T, ulong>(ref slot) = bits;
        else if (Unsafe.SizeOf<T>() == sizeof(short))
            Unsafe.As<T, ushort>(ref slot) = unchecked((ushort)bits);
        else
            Unsafe.As<T, byte>(ref slot) = unchecked((byte)bits);
    }

    /// <summary>Publishes the checked integer with its exact nullable payload type.</summary>
    /// <typeparam name="T">One of the eight nullable integer types.</typeparam>
    /// <param name="slot">The leased destination.</param>
    /// <param name="bits">The two's complement representation after range validation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreOptionalInteger<T>(ref T slot, ulong bits)
    {
        if (typeof(T) == typeof(int?))
            Unsafe.As<T, int?>(ref slot) = unchecked((int)bits);
        else if (typeof(T) == typeof(long?))
            Unsafe.As<T, long?>(ref slot) = unchecked((long)bits);
        else if (typeof(T) == typeof(uint?))
            Unsafe.As<T, uint?>(ref slot) = unchecked((uint)bits);
        else if (typeof(T) == typeof(ulong?))
            Unsafe.As<T, ulong?>(ref slot) = bits;
        else if (typeof(T) == typeof(short?))
            Unsafe.As<T, short?>(ref slot) = unchecked((short)bits);
        else if (typeof(T) == typeof(ushort?))
            Unsafe.As<T, ushort?>(ref slot) = unchecked((ushort)bits);
        else if (typeof(T) == typeof(byte?))
            Unsafe.As<T, byte?>(ref slot) = unchecked((byte)bits);
        else
            Unsafe.As<T, sbyte?>(ref slot) = unchecked((sbyte)bits);
    }
}
#endif
