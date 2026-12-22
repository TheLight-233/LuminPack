using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace LuminPack.Utility;

/// <summary>Converts scalar words between native storage and an explicitly little-endian format.</summary>
internal static class LuminPackEndian
{
    /// <summary>Converts a 16-bit word between native and little-endian order.</summary>
    /// <param name="value">The word to convert.</param>
    /// <returns>The word in the other representation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ushort LittleEndian(ushort value) => BitConverter.IsLittleEndian ? value : Reverse(value);

    /// <summary>Converts a 32-bit word between native and little-endian order.</summary>
    /// <param name="value">The word to convert.</param>
    /// <returns>The word in the other representation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint LittleEndian(uint value) => BitConverter.IsLittleEndian ? value : Reverse(value);

    /// <summary>Converts a 64-bit word between native and little-endian order.</summary>
    /// <param name="value">The word to convert.</param>
    /// <returns>The word in the other representation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong LittleEndian(ulong value) => BitConverter.IsLittleEndian ? value : Reverse(value);

    /// <summary>Reverses the bytes of a 16-bit word.</summary>
    /// <param name="value">The word to reverse.</param>
    /// <returns>The word with its bytes reversed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ushort Reverse(ushort value) => BinaryPrimitives.ReverseEndianness(value);

    /// <summary>Reverses the bytes of a 32-bit word.</summary>
    /// <param name="value">The word to reverse.</param>
    /// <returns>The word with its bytes reversed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Reverse(uint value) => BinaryPrimitives.ReverseEndianness(value);

    /// <summary>Reverses the bytes of a 64-bit word.</summary>
    /// <param name="value">The word to reverse.</param>
    /// <returns>The word with its bytes reversed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong Reverse(ulong value) => BinaryPrimitives.ReverseEndianness(value);
}
