using System.Diagnostics.CodeAnalysis;

namespace LuminPack;

public abstract partial class LuminJsonNode
{
    /// <summary>Gets the numeric category of the current node, or Undefined for nonnumbers.</summary>
    /// <remarks>For parsed numbers, Integer means TryGetInt64 or TryGetUInt64 succeeds.
    /// Newly assigned Single and Double values
    /// remain Floating even if their JSON spelling can be read as an integer. Decimal follows the
    /// writer's scale and the combined Int64 and UInt64 range. TryGetDouble can read either kind.</remarks>
    public LuminJsonNumberKind NumberKind => this is LuminJsonValue scalar
        ? scalar.NumericKind : LuminJsonNumberKind.Undefined;

    /// <summary>Tries to read a signed 32-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetInt32"/> accepts the value.</returns>
    public bool TryGetInt32(out int value) => TryGetNumber(out value);

    /// <summary>Tries to read an unsigned 32-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetUInt32"/> accepts the value.</returns>
    public bool TryGetUInt32(out uint value) => TryGetNumber(out value);

    /// <summary>Tries to read a signed 64-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetInt64"/> accepts the value.</returns>
    public bool TryGetInt64(out long value) => TryGetNumber(out value);

    /// <summary>Tries to read an unsigned 64-bit integer.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetUInt64"/> accepts the value.</returns>
    public bool TryGetUInt64(out ulong value) => TryGetNumber(out value);

    /// <summary>Tries to read a finite single-precision number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetSingle"/> accepts the value.</returns>
    public bool TryGetSingle(out float value) => TryGetNumber(out value);

    /// <summary>Tries to read a finite double-precision number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetDouble"/> accepts the value.</returns>
    public bool TryGetDouble(out double value) => TryGetNumber(out value);

    /// <summary>Tries to read a decimal number.</summary>
    /// <param name="value">The result on success, otherwise zero.</param>
    /// <returns>True when the corresponding <see cref="GetDecimal"/> accepts the value.</returns>
    public bool TryGetDecimal(out decimal value) => TryGetNumber(out value);

    /// <summary>Tries to read the current node as a Boolean literal.</summary>
    /// <param name="value">The Boolean result, or false on failure.</param>
    /// <returns>True for both true and false literals.</returns>
    public bool TryGetBoolean(out bool value)
    {
        var kind = ValueKind;
        value = kind == LuminJsonValueKind.True;
        return value || kind == LuminJsonValueKind.False;
    }

    /// <summary>Tries to read a decoded string, excluding JSON null.</summary>
    /// <param name="value">The decoded string, or null on failure.</param>
    /// <returns>True only for a string, including the empty string.</returns>
    public bool TryGetString([NotNullWhen(true)] out string? value)
    {
        value = this is LuminJsonValue scalar && scalar.ValueKind == LuminJsonValueKind.String
            ? scalar.ReadString() : null;
        return value is not null;
    }

    /// <summary>Rejects non-scalar nodes without a throwing downcast.</summary>
    /// <typeparam name="T">The target numeric type.</typeparam>
    /// <param name="value">The numeric result, or zero on failure.</param>
    /// <returns>Whether the current node has an accepted numeric value.</returns>
    private bool TryGetNumber<T>(out T value) where T : struct
    {
        if (this is LuminJsonValue scalar)
            return scalar.TryReadNumber(out value);
        value = default;
        return false;
    }
}
