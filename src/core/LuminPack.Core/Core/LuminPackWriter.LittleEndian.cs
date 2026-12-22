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
        => Write(ref MemoryMarshal.GetReference(destination.Slice(0, sizeof(int))), LuminPackEndian.LittleEndian(unchecked((uint)value)));

    /// <summary>Writes an unsigned 64-bit word to a checked little-endian span.</summary>
    /// <param name="destination">The span starting at the word.</param>
    /// <param name="value">The word to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteUInt64LittleEndian(Span<byte> destination, ulong value)
        => Write(ref MemoryMarshal.GetReference(destination.Slice(0, sizeof(ulong))), LuminPackEndian.LittleEndian(value));
}
