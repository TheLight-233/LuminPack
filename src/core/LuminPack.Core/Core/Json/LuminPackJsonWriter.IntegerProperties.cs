#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Combines the optional comma, quoted integer name and colon in an owned window.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="TKey">The fixed-width integer property key.</typeparam>
    /// <param name="key">The captured key before the value formatter runs.</param>
    /// <returns>Whether the value formatter can start immediately after the colon.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteIntegerPropertyName<TOptions, TKey>(TKey key)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        int head = TryStartIntegerProperty<TOptions, TKey>(key, 0);
        if (head == 0)
            return false;
        Advance(head);
        IsFirstElement = true;
        return true;
    }

    /// <summary>Writes a captured integer key and integer value in one checked output window.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="TKey">The fixed-width integer property key.</typeparam>
    /// <typeparam name="TValue">The fixed-width integer property value.</typeparam>
    /// <param name="key">The captured key.</param>
    /// <param name="value">The captured value.</param>
    /// <returns>Whether the complete pair was written. A miss leaves the output unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteIntegerKeyProperty<TOptions, TKey, TValue>(TKey key, TValue value)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged where TValue : unmanaged
    {
        if (!LuminPackMarshal.IsFixedInteger<TValue>())
            return false;
        int head = TryStartIntegerProperty<TOptions, TKey>(key, PropertyIntegerWidth<TValue>(), IsNegativeInteger(value));
        if (head == 0)
            return false;
        int bytes = WritePropertyDigits(ref Unsafe.Add(ref Current, head), value, default(TOptions).JsonByteCount(1) == 1);
        Advance(head + bytes);
        IsFirstElement = false;
        return true;
    }

    /// <summary>Writes a captured integer key and a short string or null.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="TKey">The fixed-width integer property key.</typeparam>
    /// <param name="key">The captured key.</param>
    /// <param name="value">The value captured with the key.</param>
    /// <returns>Whether the complete pair was written. A miss leaves the output unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteIntegerKeyProperty<TOptions, TKey>(TKey key, string? value)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        if (!Vector128.IsHardwareAccelerated || value is { Length: > 32 })
            return false;
        int head = TryStartIntegerProperty<TOptions, TKey>(key, value is null ? 4 : value.Length + 2);
        return head != 0 && CompleteTextProperty<TOptions>(head, value);
    }

    /// <summary>Proves the output bound and sign convention before writing a property head without advancing.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="TKey">The candidate key type.</typeparam>
    /// <param name="key">The captured key.</param>
    /// <param name="tail">Maximum following scalar width before string escape expansion, in code units.</param>
    /// <param name="negative">Whether the following integer also requires a minus sign.</param>
    /// <returns>The head width in bytes or zero for the original scalar writer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int TryStartIntegerProperty<TOptions, TKey>(TKey key, int tail, bool negative = false)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        if (!LuminPackMarshal.IsFixedInteger<TKey>() || Owner is null || Unsafe.SizeOf<IntPtr>() != 8 ||
            !BitConverter.IsLittleEndian || !(HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()))
            return 0;

        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        int skip = IsFirstElement ? 0 : 1;
        nuint room = (nuint)Unsafe.ByteOffset(ref Current, ref _end);
        if (room > (uint)Buffer.Length || room < (uint)((skip + 3 + PropertyIntegerWidth<TKey>() + tail) * (utf8 ? 1 : 2)) ||
            (!utf8 && (negative || IsNegativeInteger(key)) && !UsesStandardMinusSign()))
            return 0;

        ref byte first = ref Current;
        if (utf8)
        {
            if (skip != 0)
                first = Comma;
            Unsafe.Add(ref first, skip) = Quote;
            int bytes = skip + 1;
            bytes += WritePropertyDigits(ref Unsafe.Add(ref first, bytes), key, utf8: true);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, bytes), (ushort)0x3A22);
            return bytes + 2;
        }
        else
        {
            if (skip != 0)
                Unsafe.WriteUnaligned(ref first, (ushort)Comma);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, skip * sizeof(char)), (ushort)Quote);
            int bytes = (skip + 1) * sizeof(char);
            bytes += WritePropertyDigits(ref Unsafe.Add(ref first, bytes), key, utf8: false);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref first, bytes), 0x003A0022u);
            return bytes + 2 * sizeof(char);
        }
    }

    /// <summary>Restricts direct negative formatting to an ordinary culture with a single ASCII minus sign.</summary>
    /// <returns>Whether both operands can use an explicit minus sign without invoking a user provider.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool UsesStandardMinusSign()
    {
        var culture = CultureInfo.CurrentCulture;
        if (culture.GetType() != typeof(CultureInfo))
            return false;
        string sign = culture.NumberFormat.NegativeSign;
        return sign.Length == 1 && sign[0] == '-';
    }

    /// <summary>Includes the maximum width of the widened scalar operation.</summary>
    /// <typeparam name="T">A verified integer type.</typeparam>
    /// <returns>The required number of code units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int PropertyIntegerWidth<T>() where T : unmanaged => Unsafe.SizeOf<T>() == 8 ? 20 : 11;

    /// <summary>Checks the sign in the exact signed representation.</summary>
    /// <typeparam name="T">A verified integer type.</typeparam>
    /// <param name="value">The captured operand.</param>
    /// <returns>Whether the scalar needs a minus sign.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNegativeInteger<T>(T value) where T : unmanaged =>
        typeof(T) == typeof(int) && Unsafe.As<T, int>(ref value) < 0 ||
        typeof(T) == typeof(long) && Unsafe.As<T, long>(ref value) < 0 ||
        typeof(T) == typeof(short) && Unsafe.As<T, short>(ref value) < 0 ||
        typeof(T) == typeof(sbyte) && Unsafe.As<T, sbyte>(ref value) < 0;

    /// <summary>Writes a verified integer, keeping the magnitude of signed minima in unsigned storage.</summary>
    /// <typeparam name="T">A verified fixed integer type.</typeparam>
    /// <param name="first">The beginning of a checked scalar window.</param>
    /// <param name="value">The captured operand.</param>
    /// <param name="utf8">Whether the destination contains UTF-8 bytes.</param>
    /// <returns>The exact number of bytes produced.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WritePropertyDigits<T>(ref byte first, T value, bool utf8) where T : unmanaged
    {
        int length;
        if (typeof(T) == typeof(ulong))
        {
            ulong number = Unsafe.As<T, ulong>(ref value);
            if (utf8)
                return LuminPackJsonNumberFormatter.WriteULong(MemoryMarshal.CreateSpan(ref first, 20), number);
            number.TryFormat(MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref first), 20), out length);
            return length * sizeof(char);
        }
        if (typeof(T) == typeof(uint))
        {
            uint number = Unsafe.As<T, uint>(ref value);
            if (utf8)
                return LuminPackJsonNumberFormatter.WriteUInt32(MemoryMarshal.CreateSpan(ref first, 10), number);
            number.TryFormat(MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref first), 10), out length);
            return length * sizeof(char);
        }
        if (typeof(T) == typeof(long))
        {
            long number = Unsafe.As<T, long>(ref value);
            if (utf8 || number >= 0)
                return WriteBoundedInteger(ref first, number, 20, utf8);
            Unsafe.WriteUnaligned(ref first, (ushort)'-');
            ulong magnitude = unchecked(0UL - (ulong)number);
            magnitude.TryFormat(MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref Unsafe.Add(ref first, sizeof(char))), 19), out length);
            return (length + 1) * sizeof(char);
        }
        int integer = typeof(T) == typeof(int) ? Unsafe.As<T, int>(ref value) :
            typeof(T) == typeof(short) ? Unsafe.As<T, short>(ref value) :
            typeof(T) == typeof(ushort) ? Unsafe.As<T, ushort>(ref value) :
            typeof(T) == typeof(byte) ? Unsafe.As<T, byte>(ref value) : Unsafe.As<T, sbyte>(ref value);
        if (utf8 || integer >= 0)
            return WriteBoundedInteger(ref first, integer, 11, utf8);
        Unsafe.WriteUnaligned(ref first, (ushort)'-');
        uint positive = unchecked(0u - (uint)integer);
        positive.TryFormat(MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref Unsafe.Add(ref first, sizeof(char))), 10), out length);
        return (length + 1) * sizeof(char);
    }
}
#endif
