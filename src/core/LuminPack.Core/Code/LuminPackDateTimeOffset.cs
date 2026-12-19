using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;

namespace LuminPack.Code;

/// <summary>Transfers UTC ticks and signed offset minutes independently of the runtime's private field layout.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminPackDateTimeOffset
{
    private const int Width = sizeof(long) + sizeof(short);

    /// <summary>Reserves and writes one timestamp.</summary>
    /// <param name="writer">The advancing binary writer.</param>
    /// <param name="value">The timestamp to write.</param>
    public static void Write(ref LuminPackWriter writer, in DateTimeOffset value)
    {
        writer.EnsureAdditionalCapacity(Width);
        WriteReserved(ref writer.CurrentReference, value);
        writer.Advance(Width);
    }

    /// <summary>Checks a complete timestamp before publishing its value.</summary>
    /// <param name="reader">The advancing binary reader.</param>
    /// <param name="value">The destination timestamp.</param>
    public static void Read(ref LuminPackReader reader, ref DateTimeOffset value)
    {
        reader.EnsureReadable(Width);
        value = ReadReserved(ref reader.CurrentReference);
        reader.Advance(Width);
    }

    /// <summary>Writes a timestamp into a reserved ten-byte window.</summary>
    /// <param name="destination">The first byte of the window.</param>
    /// <param name="value">The timestamp captured before either store.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteReserved(ref byte destination, DateTimeOffset value)
    {
        LuminPackWriter.Write(ref destination, value.UtcDateTime.Ticks);
        LuminPackWriter.Write(ref Unsafe.Add(ref destination, sizeof(long)), (short)(value.Offset.Ticks / TimeSpan.TicksPerMinute));
    }

    /// <summary>Decodes a validated ten-byte window and checks both clocks and the offset.</summary>
    /// <param name="source">The first byte of the window.</param>
    /// <returns>The reconstructed timestamp with its original offset.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DateTimeOffset ReadReserved(ref byte source)
    {
        long utc = LuminPackReader.Read<long>(ref source);
        short minutes = LuminPackReader.Read<short>(ref Unsafe.Add(ref source, sizeof(long)));
        long offset = minutes * TimeSpan.TicksPerMinute;
        if (minutes is < -840 or > 840 || (ulong)utc > (ulong)DateTime.MaxValue.Ticks ||
            (ulong)(utc + offset) > (ulong)DateTime.MaxValue.Ticks)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid DateTimeOffset ticks or UTC offset.");
        return new DateTimeOffset(utc + offset, new TimeSpan(offset));
    }
}
