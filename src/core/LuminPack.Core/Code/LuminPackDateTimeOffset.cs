using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;

namespace LuminPack.Code;

/// <summary>Transfers UTC ticks and signed offset minutes independently of the runtime's private field layout.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminPackDateTimeOffset
{
    private const int Width = sizeof(long) + sizeof(short);
    private const long MaxTicks = 3155378975999999999L; // DateTime.MaxValue.Ticks

    /// <summary>Reserves and writes one timestamp.</summary>
    /// <param name="writer">The advancing binary writer.</param>
    /// <param name="value">The timestamp to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(ref LuminPackWriter writer, in DateTimeOffset value)
    {
        writer.EnsureAdditionalCapacity(Width);
        WriteReserved(ref writer.CurrentReference, value);
        writer.Advance(Width);
    }

    /// <summary>Checks a complete timestamp before publishing its value.</summary>
    /// <param name="reader">The advancing binary reader.</param>
    /// <param name="value">The destination timestamp.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
#if NET9_0_OR_GREATER
        if (TimestampStorage.Verified)
        {
            var fields = Unsafe.BitCast<DateTimeOffset, TimestampStorage>(value);
            LuminPackWriter.Write(ref destination, fields.Utc);
            LuminPackWriter.Write(ref Unsafe.Add(ref destination, sizeof(long)), (short)fields.Minutes);
            return;
        }
#endif
        LuminPackWriter.Write(ref destination, value.UtcDateTime.Ticks);
        LuminPackWriter.Write(ref Unsafe.Add(ref destination, sizeof(long)), (short)(value.Offset.Ticks / TimeSpan.TicksPerMinute));
    }

    /// <summary>Decodes a validated ten-byte window and checks both clocks and the offset.</summary>
    /// <param name="source">The first byte of the window.</param>
    /// <returns>The reconstructed timestamp with its original offset.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DateTimeOffset ReadReserved(ref byte source)
    {
#if NET9_0_OR_GREATER
        if (TimestampStorage.Verified)
        {
            long utc = LuminPackReader.Read<long>(ref source);
            int minutes = LuminPackReader.Read<short>(ref Unsafe.Add(ref source, sizeof(long)));
            // Every legal offset produces a legal local clock inside this interval.
            const long margin = 840 * TimeSpan.TicksPerMinute;
            if (unchecked((ulong)(utc - margin)) <= MaxTicks - 2 * margin && (uint)(minutes + 840) <= 1680)
                return Unsafe.BitCast<TimestampStorage, DateTimeOffset>(new TimestampStorage(minutes, utc));
            return CreateChecked(utc, minutes);
        }
#endif
        return CreateChecked(LuminPackReader.Read<long>(ref source),
            LuminPackReader.Read<short>(ref Unsafe.Add(ref source, sizeof(long))));
    }

    /// <summary>Checks both clocks at the calendar edges or on an unrecognized runtime layout.</summary>
    /// <param name="utc">Wire ticks before applying the offset.</param>
    /// <param name="minutes">Wire offset in minutes.</param>
    /// <returns>The corresponding timestamp created through the public constructor.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DateTimeOffset CreateChecked(long utc, int minutes)
    {
        long offset = minutes * TimeSpan.TicksPerMinute;
        if ((uint)(minutes + 840) > 1680 || (ulong)utc > MaxTicks || (ulong)(utc + offset) > MaxTicks)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid DateTimeOffset ticks or UTC offset.");
        return new DateTimeOffset(utc + offset, new TimeSpan(offset));
    }

#if NET9_0_OR_GREATER
    /// <summary>Builds an already validated timestamp only on a matching runtime representation.</summary>
    private readonly struct TimestampStorage
    {
        /// <summary>Indicates whether the runtime uses this complete field representation.</summary>
        internal static readonly bool Verified = Unsafe.SizeOf<IntPtr>() == 8 &&
            Unsafe.SizeOf<DateTimeOffset>() == Unsafe.SizeOf<TimestampStorage>() &&
            Matches(345) && Matches(-840) && Matches(0);

        /// <summary>Gets the signed offset in minutes.</summary>
        internal readonly int Minutes;

        /// <summary>Gets the UTC tick count.</summary>
        internal readonly long Utc;

        /// <summary>Stores minutes and UTC ticks independently of the packed wire representation.</summary>
        /// <param name="minutes">Validated signed minutes.</param>
        /// <param name="utc">Validated UTC ticks.</param>
        internal TimestampStorage(int minutes, long utc)
        {
            Minutes = minutes;
            Utc = utc;
        }

        /// <summary>Checks field placement, sign extension and both clocks against a framework value.</summary>
        /// <param name="minutes">An offset to probe.</param>
        /// <returns>Whether the conversion preserves the timestamp in both directions.</returns>
        private static bool Matches(int minutes)
        {
            var value = new DateTimeOffset(638452398765432109L, TimeSpan.FromMinutes(minutes));
            var fields = Unsafe.BitCast<DateTimeOffset, TimestampStorage>(value);
            return fields.Minutes == minutes && fields.Utc == value.UtcTicks &&
                Unsafe.BitCast<TimestampStorage, DateTimeOffset>(new TimestampStorage(minutes, value.UtcTicks)).EqualsExact(value);
        }
    }
#endif
}
