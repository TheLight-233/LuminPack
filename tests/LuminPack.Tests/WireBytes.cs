using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;

/// <summary>Provides bounded scalar access for tests and independent encodings for wire fixtures.</summary>
internal static class WireBytes
{
    /// <summary>Reads a complete native wire scalar after checking the requested width.</summary>
    /// <typeparam name="T">The wire scalar type.</typeparam>
    /// <param name="source">The bytes beginning at the scalar.</param>
    /// <returns>The decoded scalar.</returns>
    internal static T Read<T>(ReadOnlySpan<byte> source) where T : unmanaged =>
        LuminPackReader.Read<T>(ref MemoryMarshal.GetReference(source[..Unsafe.SizeOf<T>()]));

    /// <summary>Writes a complete native wire scalar after checking the available room.</summary>
    /// <typeparam name="T">The wire scalar type.</typeparam>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void Write<T>(Span<byte> destination, T value) where T : unmanaged =>
        LuminPackWriter.Write(ref MemoryMarshal.GetReference(destination[..Unsafe.SizeOf<T>()]), in value);

    /// <summary>Encodes a signed 16-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteInt16LittleEndian(Span<byte> destination, short value) =>
        WriteLittleEndian(destination[..sizeof(short)], unchecked((ushort)value));

    /// <summary>Encodes a signed 32-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteInt32LittleEndian(Span<byte> destination, int value) =>
        WriteLittleEndian(destination[..sizeof(int)], unchecked((uint)value));

    /// <summary>Encodes a signed 64-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteInt64LittleEndian(Span<byte> destination, long value) =>
        WriteLittleEndian(destination[..sizeof(long)], unchecked((ulong)value));

    /// <summary>Encodes an unsigned 16-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteUInt16LittleEndian(Span<byte> destination, ushort value) =>
        WriteLittleEndian(destination[..sizeof(ushort)], value);

    /// <summary>Encodes an unsigned 32-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteUInt32LittleEndian(Span<byte> destination, uint value) =>
        WriteLittleEndian(destination[..sizeof(uint)], value);

    /// <summary>Encodes an unsigned 64-bit fixture value independently of the serializer.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    internal static void WriteUInt64LittleEndian(Span<byte> destination, ulong value) =>
        WriteLittleEndian(destination[..sizeof(ulong)], value);

    /// <summary>Fills the fixture window from least to most significant byte.</summary>
    /// <param name="destination">The bytes beginning at the scalar.</param>
    /// <param name="value">The value to encode.</param>
    private static void WriteLittleEndian(Span<byte> destination, ulong value)
    {
        for (int i = 0; i < destination.Length; i++)
            destination[i] = unchecked((byte)(value >> (8 * i)));
    }
}
