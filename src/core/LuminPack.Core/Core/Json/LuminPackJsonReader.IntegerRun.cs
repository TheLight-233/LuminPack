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
        if ((typeof(T) != typeof(int) && typeof(T) != typeof(long) && typeof(T) != typeof(uint) && typeof(T) != typeof(ulong) &&
            typeof(T) != typeof(sbyte) && typeof(T) != typeof(byte) && typeof(T) != typeof(short) && typeof(T) != typeof(ushort)) ||
            !CanStageCollection<TOptions>(includeTokens: true) ||
            CurrentTokenType != JsonTokenType.ArrayStart || !HasArrayCapacityInput<TOptions>(24))
            return false;
        // One digit and one delimiter are the smallest record. Cap larger leases using a structural hint.
        int available = (Buffer.Length - Position) / (2 * default(TOptions).JsonByteCount(1));
        if (available > 4096)
        {
            var tail = Buffer.Slice(Position);
            int hint = default(TOptions).JsonByteCount(1) == 1
                ? IntegerArrayCapacity(tail, (byte)']', (byte)',')
                : IntegerArrayCapacity(MemoryMarshal.Cast<byte, char>(tail), ']', ',');
            if (hint is <= 0 or > 65536)
                return false;
            available = Math.Min(hint, available);
        }
        return default(TOptions).JsonByteCount(1) == 1
            ? TryRentIntegerArrayCore<byte, T>(available, out storage, out count)
            : TryRentIntegerArrayCore<char, T>(available, out storage, out count);
    }

    /// <summary>Estimates a large plain integer count without trusting delimiters for syntax or input bounds.</summary>
    /// <typeparam name="TCodeUnit">The document's code unit type.</typeparam>
    /// <param name="tail">Input following the opening bracket.</param>
    /// <param name="close">The closing bracket.</param>
    /// <param name="comma">The element separator.</param>
    /// <returns>The speculative count or zero beyond the lookahead limit.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int IntegerArrayCapacity<TCodeUnit>(ReadOnlySpan<TCodeUnit> tail, TCodeUnit close, TCodeUnit comma)
        where TCodeUnit : IEquatable<TCodeUnit>
    {
        // Bound the lookahead independently of a potentially much larger enclosing document.
        int length = tail.Slice(0, Math.Min(262144, tail.Length)).IndexOf(close);
        return length <= 0 ? 0 : tail.Slice(0, length).Count(comma) + 1;
    }

    /// <summary>Validates the staged elements before publishing any position, depth or array changes.</summary>
    /// <typeparam name="TCodeUnit">The current document's byte or character code unit.</typeparam>
    /// <typeparam name="T">The exact integer element type.</typeparam>
    /// <param name="capacity">The bounded rental size. Every store still checks the actual array length.</param>
    /// <param name="storage">The caller-owned lease on success.</param>
    /// <param name="count">The number of staged elements.</param>
    /// <returns>Whether the entire array fits the bounded run.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryRentIntegerArrayCore<TCodeUnit, T>(int capacity, out T[] storage, out int count)
        where TCodeUnit : unmanaged
    {
        int step = Unsafe.SizeOf<TCodeUnit>();
        int position = Position;
        int limit = Buffer.Length - step;
        bool signed = typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(short) || typeof(T) == typeof(sbyte);
        ulong maximum = (signed ? (ulong)long.MaxValue : ulong.MaxValue) >> (8 * (8 - Unsafe.SizeOf<T>()));
        ref byte source = ref MemoryMarshal.GetReference(Buffer);
        var rented = ArrayPool<T>.Shared.Rent(capacity);
        int index = 0;
        while (index < rented.Length && position <= limit)
        {
            int unit = LoadPlainNumberCodeUnit(ref source, position, step);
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
                    (typeof(T) != typeof(ulong) || position - start > 19 * step ||
                     number > ulong.MaxValue / 10 || (number == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10)))
                    goto Fallback;
                number = number * 10 + digit;
            }
            if (number > maximum + (negative ? 1UL : 0UL))
                break;
            ulong bits = negative ? unchecked(0UL - number) : number;
            ref T slot = ref rented[index++];
            if (Unsafe.SizeOf<T>() == sizeof(int))
                Unsafe.As<T, uint>(ref slot) = unchecked((uint)bits);
            else if (Unsafe.SizeOf<T>() == sizeof(long))
                Unsafe.As<T, ulong>(ref slot) = bits;
            else if (Unsafe.SizeOf<T>() == sizeof(short))
                Unsafe.As<T, ushort>(ref slot) = unchecked((ushort)bits);
            else
                Unsafe.As<T, byte>(ref slot) = unchecked((byte)bits);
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
}
#endif
