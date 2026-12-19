using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using Row = LuminPack.LuminJsonDocument.Row;

namespace LuminPack;

/// <summary>Classifies JSON numbers without converting the original spelling to floating point.</summary>
public enum LuminJsonNumberKind : byte
{
    /// <summary>The value is missing or is not a number.</summary>
    Undefined = 0,
    /// <summary>Integer syntax in the combined range of Int64 and UInt64, including negative zero.</summary>
    Integer = 1,
    /// <summary>A fraction, exponent, larger integer or explicitly constructed binary floating-point node.</summary>
    Floating = 2
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Gets the numeric category, or Undefined for a missing or nonnumeric value.</summary>
    /// <remarks>Integer means that TryGetInt64 or TryGetUInt64 succeeds. TryGetDouble accepts
    /// either category and may round. The original spelling, including any exponent, is significant.</remarks>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public LuminJsonNumberKind NumberKind
    {
        get
        {
            var doc = _document;
            if (doc is null)
                return LuminJsonNumberKind.Undefined;
            ref readonly Row row = ref doc.At(Index);
            if (!row.IsNumber)
                return LuminJsonNumberKind.Undefined;
            return row.IsFloating ? LuminJsonNumberKind.Floating : LuminJsonNumberKind.Integer;
        }
    }

    /// <summary>Checks the syntax and range of a validated number in at most twenty code units.</summary>
    /// <typeparam name="TUnit">Byte or char.</typeparam>
    /// <param name="token">One complete, nonempty scalar token.</param>
    /// <returns>The numeric category or Undefined for a nonnumeric token.</returns>
    internal static LuminJsonNumberKind Classify<TUnit>(ReadOnlySpan<TUnit> token) where TUnit : unmanaged
    {
        ref TUnit first = ref MemoryMarshal.GetReference(token);
        int head = LuminJsonDocument.Unit(ref first, 0);
        bool negative = head == '-';
        if ((uint)(head - '0') > 9 && !negative)
            return LuminJsonNumberKind.Undefined;
        if (token.Length > 20)
            return LuminJsonNumberKind.Floating;
        int start = negative ? 1 : 0;
        // Shorter tokens need only a syntax check. At the maximum width the
        // validated decimal digits compare in the same order as their magnitudes.
        if (token.Length == 20)
        {
            ReadOnlySpan<byte> limit = negative ? "9223372036854775808"u8 : "18446744073709551615"u8;
            ref byte bound = ref MemoryMarshal.GetReference(limit);
            for (int i = start; i < token.Length; i++)
            {
                int delta = LuminJsonDocument.Unit(ref first, i) - Unsafe.Add(ref bound, i - start);
                if (delta > 0)
                    return LuminJsonNumberKind.Floating;
                if (delta < 0)
                    break;
            }
        }
        for (int i = start; i < token.Length; i++)
            if ((uint)(LuminJsonDocument.Unit(ref first, i) - '0') > 9)
                return LuminJsonNumberKind.Floating;
        return LuminJsonNumberKind.Integer;
    }

    /// <summary>Tries to read a signed 32-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetInt32"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetInt32(out int value) => TryGetNumber(out value);

    /// <summary>Tries to read an unsigned 32-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetUInt32"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetUInt32(out uint value) => TryGetNumber(out value);

    /// <summary>Tries to read a signed 64-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetInt64"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetInt64(out long value) => TryGetNumber(out value);

    /// <summary>Tries to read an unsigned 64-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetUInt64"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetUInt64(out ulong value) => TryGetNumber(out value);

    /// <summary>Tries to read a finite single-precision number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetSingle"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetSingle(out float value) => TryGetNumber(out value);

    /// <summary>Tries to read a finite double-precision number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetDouble"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetDouble(out double value) => TryGetNumber(out value);

    /// <summary>Tries to read a decimal number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetDecimal"/> accepts the value.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetDecimal(out decimal value) => TryGetNumber(out value);

    /// <summary>Tries to read a Boolean literal.</summary>
    /// <param name="value">The Boolean result, or false on failure.</param>
    /// <returns>True for both true and false literals.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetBoolean(out bool value)
    {
        var kind = ValueKind;
        value = kind == LuminJsonValueKind.True;
        return value || kind == LuminJsonValueKind.False;
    }

    /// <summary>Tries to read a decoded JSON string, excluding JSON null.</summary>
    /// <param name="value">The decoded string, or null on failure.</param>
    /// <returns>True only for a string, including the empty string.</returns>
    /// <exception cref="ObjectDisposedException">The owning document was disposed.</exception>
    public bool TryGetString([NotNullWhen(true)] out string? value)
    {
        value = ValueKind == LuminJsonValueKind.String ? Document.Decode(Index) : null;
        return value is not null;
    }

    /// <summary>Projects the decoded node value into the requested numeric type.</summary>
    /// <typeparam name="T">The numeric result type.</typeparam>
    /// <param name="value">The result, or zero on failure.</param>
    /// <returns>Whether the stored value is accepted by the target type.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetNumber<T>(out T value) where T : struct
    {
        value = default;
        var doc = _document;
        if (doc is null)
            return false;
        ref readonly Row row = ref doc.At(Index);
        if (!row.IsNumber)
            return false;
        if (row.IsFloating)
        {
            if (typeof(T) == typeof(double))
            {
                Unsafe.As<T, double>(ref value) = BitConverter.Int64BitsToDouble(unchecked((long)row.Number));
                return true;
            }
            if (typeof(T) == typeof(float) || typeof(T) == typeof(decimal))
                return TryReadNumber(doc, Index, out value);
            return false;
        }
        bool negative = row.IsNegative;
        ulong magnitude = row.Number;
        if (typeof(T) == typeof(int) || typeof(T) == typeof(uint) ||
            typeof(T) == typeof(long) || typeof(T) == typeof(ulong))
            return LuminPackJsonReader.TryDocumentInteger(negative, magnitude, out value);
        if (typeof(T) == typeof(double))
        {
            double number = magnitude;
            Unsafe.As<T, double>(ref value) = negative ? -number : number;
            return true;
        }
        if (typeof(T) == typeof(float))
        {
            float number = magnitude;
            Unsafe.As<T, float>(ref value) = negative ? -number : number;
            return true;
        }
        if (typeof(T) == typeof(decimal))
        {
            decimal number = magnitude;
            Unsafe.As<T, decimal>(ref value) = negative ? -number : number;
            return true;
        }
        return false;
    }

    /// <summary>Reads a number from its validated source window when a binary type requires extra precision.</summary>
    /// <typeparam name="T">The numeric result type.</typeparam>
    /// <param name="doc">The document that owns the token.</param>
    /// <param name="index">The validated row of the token.</param>
    /// <param name="value">The result or zero on failure.</param>
    /// <returns>Whether the token is representable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReadNumber<T>(LuminJsonDocument doc, int index, out T value) where T : struct
    {
        var row = doc.At(index);
        if (row.IsNumber)
            return doc.Utf8
                ? LuminPackJsonReader.TryDocumentNumber(doc.Bytes.Slice(row.Start, row.Length), out value)
                : LuminPackJsonReader.TryDocumentNumber(doc.Text.Slice(row.Start, row.Length), out value);
        value = default;
        return false;
    }
}
