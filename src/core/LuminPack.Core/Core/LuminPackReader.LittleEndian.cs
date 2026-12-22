using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackReader
{
    /// <summary>Reads a signed 16-bit word from a checked little-endian span.</summary>
    /// <param name="source">The span starting at the word.</param>
    /// <returns>The decoded word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static short ReadInt16LittleEndian(ReadOnlySpan<byte> source) => unchecked((short)ReadUInt16LittleEndian(source));

    /// <summary>Reads an unsigned 16-bit word from a checked little-endian span.</summary>
    /// <param name="source">The span starting at the word.</param>
    /// <returns>The decoded word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ushort ReadUInt16LittleEndian(ReadOnlySpan<byte> source)
        => LuminPackEndian.LittleEndian(Read<ushort>(ref MemoryMarshal.GetReference(source.Slice(0, sizeof(ushort)))));

    /// <summary>Reads a signed 32-bit word from a checked little-endian span.</summary>
    /// <param name="source">The span starting at the word.</param>
    /// <returns>The decoded word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ReadInt32LittleEndian(ReadOnlySpan<byte> source) => unchecked((int)ReadUInt32LittleEndian(source));

    /// <summary>Reads an unsigned 32-bit word from a checked little-endian span.</summary>
    /// <param name="source">The span starting at the word.</param>
    /// <returns>The decoded word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> source)
        => LuminPackEndian.LittleEndian(Read<uint>(ref MemoryMarshal.GetReference(source.Slice(0, sizeof(uint)))));

    /// <summary>Reads an unsigned 64-bit word from a checked little-endian span.</summary>
    /// <param name="source">The span starting at the word.</param>
    /// <returns>The decoded word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong ReadUInt64LittleEndian(ReadOnlySpan<byte> source)
        => LuminPackEndian.LittleEndian(Read<ulong>(ref MemoryMarshal.GetReference(source.Slice(0, sizeof(ulong)))));
}
