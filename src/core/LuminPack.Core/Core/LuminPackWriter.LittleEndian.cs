using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Writes a signed 32-bit word to a checked little-endian span.</summary>
    /// <param name="destination">The span starting at the word.</param>
    /// <param name="value">The word to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteInt32LittleEndian(Span<byte> destination, int value)
        => WriteUInt32LittleEndian(destination, unchecked((uint)value));

    /// <summary>Writes an unsigned 16-bit word to a checked little-endian span.</summary>
    /// <param name="destination">The span starting at the word.</param>
    /// <param name="value">The word to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteUInt16LittleEndian(Span<byte> destination, ushort value)
        => Write(ref MemoryMarshal.GetReference(destination.Slice(0, sizeof(ushort))), LuminPackEndian.LittleEndian(value));

    /// <summary>Writes an unsigned 32-bit word to a checked little-endian span.</summary>
    /// <param name="destination">The span starting at the word.</param>
    /// <param name="value">The word to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteUInt32LittleEndian(Span<byte> destination, uint value)
        => Write(ref MemoryMarshal.GetReference(destination.Slice(0, sizeof(uint))), LuminPackEndian.LittleEndian(value));

    /// <summary>Writes an unsigned 64-bit word to a checked little-endian span.</summary>
    /// <param name="destination">The span starting at the word.</param>
    /// <param name="value">The word to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteUInt64LittleEndian(Span<byte> destination, ulong value)
        => Write(ref MemoryMarshal.GetReference(destination.Slice(0, sizeof(ulong))), LuminPackEndian.LittleEndian(value));
}
