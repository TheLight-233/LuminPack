#if NET8_0_OR_GREATER
using System;
using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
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
        if (typeof(T) != typeof(int) && typeof(T) != typeof(long) && typeof(T) != typeof(uint) && typeof(T) != typeof(ulong) &&
            typeof(T) != typeof(sbyte) && typeof(T) != typeof(byte) && typeof(T) != typeof(short) && typeof(T) != typeof(ushort))
            return false;
        return TryRentCompactArray<TOptions, T>(out storage, out count);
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
        int step = Unsafe.SizeOf<TCodeUnit>();
        int position = Position;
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
        var rented = ArrayPool<T>.Shared.Rent(capacity);
        int index = 0;
        while (index < rented.Length && position <= limit)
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
                    rented[index++] = default!;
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
                        Unsafe.As<T, bool>(ref rented[index++]) = value;
                    else
                        Unsafe.As<T, bool?>(ref rented[index++]) = value;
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
                    if (IntPtr.Size == 8 && width == 8 && position <= limit - 16 * step &&
                        ((AdvSimd.Arm64.IsSupported && Dp.IsSupported) || (Ssse3.IsSupported && Sse2.IsSupported)) &&
                        TryReadSixteenDigits(ref Unsafe.Add(ref source, (nint)(uint)position), step, out ulong block))
                    {
                        number = block;
                        position += 15 * step;
                    }
                    else if (IntPtr.Size == 8 && step == 1 && position <= limit - 8 &&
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
                // As in yyjson's read_num, exit at the first separator. One window
                // check covers the three common trailing digits and their delimiter.
                // At most 16 digits precede this block, so overflow is impossible.
                if (first != 0 && position <= limit - 4 * step)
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
                ref T slot = ref rented[index++];
                if (optional)
                    StoreOptionalInteger(ref slot, bits);
                else if (Unsafe.SizeOf<T>() == sizeof(int))
                    Unsafe.As<T, uint>(ref slot) = unchecked((uint)bits);
                else if (Unsafe.SizeOf<T>() == sizeof(long))
                    Unsafe.As<T, ulong>(ref slot) = bits;
                else if (Unsafe.SizeOf<T>() == sizeof(short))
                    Unsafe.As<T, ushort>(ref slot) = unchecked((ushort)bits);
                else
                    Unsafe.As<T, byte>(ref slot) = unchecked((byte)bits);
            }
            position += step;
            if (unit == ',')
                continue;
            if (unit != ']')
                break;

            Position = position;
            Depth--;
            CurrentTokenType = JsonTokenType.ArrayEnd;
            storage = rented;
            count = index;
            return true;
        }
    Fallback:
        ArrayPool<T>.Shared.Return(rented);
        storage = null!;
        count = 0;
        return false;
    }

    /// <summary>Checks eight little-endian UTF-8 bytes before combining pairs, groups of four and the result.</summary>
    /// <param name="source">The start of eight available bytes.</param>
    /// <param name="value">The decimal value on success.</param>
    /// <returns>Whether all eight bytes are digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadEightDigits(ref byte source, out uint value)
    {
        ulong digits = unchecked(LuminPackReader.Read<ulong>(ref source) - 0x3030303030303030UL);
        if (((digits | unchecked(digits + 0x0606060606060606UL)) & 0xF0F0F0F0F0F0F0F0UL) != 0)
        {
            value = 0;
            return false;
        }
        ulong pairs = (digits & 0x00FF00FF00FF00FFUL) * 10 + ((digits >> 8) & 0x00FF00FF00FF00FFUL);
        ulong quads = (pairs & 0x0000FFFF0000FFFFUL) * 100 + ((pairs >> 16) & 0x0000FFFF0000FFFFUL);
        value = unchecked((uint)quads) * 10000 + (uint)(quads >> 32);
        return true;
    }

    /// <summary>Checks and reduces sixteen contiguous decimal digits using adjacent multiply-adds.</summary>
    /// <param name="source">The start of sixteen complete code units.</param>
    /// <param name="step">The document code unit width in bytes.</param>
    /// <param name="value">The decimal value on success.</param>
    /// <returns>Whether all lanes are decimal digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadSixteenDigits(ref byte source, int step, out ulong value)
    {
        var bytes = Vector128.LoadUnsafe(ref source);
        if (step == 2)
        {
            var upper = Vector128.LoadUnsafe(ref source, 16);
            bytes = AdvSimd.Arm64.IsSupported
                ? AdvSimd.ExtractNarrowingSaturateUpper(AdvSimd.ExtractNarrowingSaturateLower(bytes.AsUInt16()), upper.AsUInt16())
                : Sse2.PackUnsignedSaturate(bytes.AsInt16(), upper.AsInt16());
        }
        var digits = bytes - Vector128.Create((byte)'0');
        if (Vector128.GreaterThanAny(digits, Vector128.Create((byte)9)))
        {
            value = 0;
            return false;
        }

        if (AdvSimd.Arm64.IsSupported && Dp.IsSupported)
        {
            value = ReduceSixteenDigitsArm64(digits);
            return true;
        }

        // No intermediate can saturate: a pair is <= 99, a quad <= 9999.
        var pairs = Ssse3.MultiplyAddAdjacent(digits, Vector128.Create((short)0x010a).AsSByte());
        var quads = Sse2.MultiplyAddAdjacent(pairs, Vector128.Create(0x00010064).AsInt16());
        var halves = Sse2.MultiplyAddAdjacent(Sse2.PackSignedSaturate(quads, quads), Vector128.Create(0x00012710).AsInt16());
        value = (uint)halves.GetElement(0) * 100000000UL + (uint)halves.GetElement(1);
        return true;
    }

    /// <summary>Reduces one complete little-endian decimal block using four byte dot products.</summary>
    /// <param name="digits">Sixteen validated digits with the ASCII bias removed.</param>
    /// <returns>The unsigned decimal magnitude.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReduceSixteenDigitsArm64(Vector128<byte> digits)
    {
        // Each UDOT lane computes four digits. Split 1000 into 10 * 100 so both
        // factors and each scaled digit fit in a byte. Sixteen digits fit in UInt64.
        var scaled = AdvSimd.Multiply(digits, Vector128.Create((ushort)0x010a).AsByte());
        var groups = Dp.DotProduct(Vector128<uint>.Zero, scaled, Vector128.Create(0x01016464u).AsByte());
        var weighted = groups * Vector128.Create(10000u, 1u, 10000u, 1u);
        var parts = AdvSimd.Arm64.AddPairwise(weighted, weighted);
        return parts.ToScalar() * 100000000UL + parts.GetElement(1);
    }

    /// <summary>Checks four bounded ASCII code units and combines the two decimal pairs.</summary>
    /// <param name="source">The first code unit of the checked four-unit window.</param>
    /// <param name="step">The document code unit width in bytes.</param>
    /// <param name="value">The four decimal digits on success.</param>
    /// <returns>Whether each lane was an ASCII digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReadDigitQuad(ref byte source, int step, out uint value)
    {
        value = 0;
        if (step == 1)
        {
            uint digits = unchecked(LuminPackReader.Read<uint>(ref source) - 0x30303030u);
            if (((digits | unchecked(digits + 0x06060606u)) & 0xF0F0F0F0u) != 0)
                return false;
            uint pairs = (digits & 0x00FF00FFu) * 10 + ((digits >> 8) & 0x00FF00FFu);
            value = (pairs & 0xFF) * 100 + (pairs >> 16);
        }
        else
        {
            ulong digits = unchecked(LuminPackReader.Read<ulong>(ref source) - 0x0030003000300030UL);
            if (((digits | unchecked(digits + 0x0006000600060006UL)) & 0xFFF0FFF0FFF0FFF0UL) != 0)
                return false;
            ulong pairs = (digits & 0x0000FFFF0000FFFFUL) * 10 + ((digits >> 16) & 0x0000FFFF0000FFFFUL);
            value = unchecked((uint)pairs) * 100 + (uint)(pairs >> 32);
        }
        return true;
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
