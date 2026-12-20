#if NETSTANDARD2_1
using System;
using System.Threading;

namespace LuminPack.Core;
public static unsafe partial class LuminPackBurst
{
    /// <summary>Offers an exact, already bounded digit window to the optional numeric kernel.</summary>
    /// <param name="input">First byte.</param><param name="step">Code unit width.</param>
    /// <param name="point">Known point offset or minus one for an integer.</param>
    /// <param name="value">Sixteen-digit magnitude.</param><returns>Whether the backend reduced every digit.</returns>
    internal static bool TryJsonDigits(ref byte input, int step, int point, out ulong value)
    {
        value = 0;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonDigits == null)
            return false;
        ulong result = 0;
        fixed (byte* start = &input)
        {
            if (registration.Table.JsonDigits(start, point < 0 ? 16 * step : 17, point, &result) != 1 ||
                result >= 10000000000000000UL)
                return false;
        }
        value = result;
        return true;
    }

    /// <summary>Runs an optional read-only sizing hint over a pinned complete window; short inputs keep the managed scanner.</summary>
    /// <param name = "source">The complete remaining input.</param><param name = "utf8">Whether bytes encode UTF-8.</param>
    /// <param name = "entries">Whether array members are flat scalar/string pairs.</param><param name = "count">The sizing hint.</param>
    /// <returns>Whether a registered backend returned a bounded sizing result.</returns>
    internal static bool TryJsonArrayHint(ReadOnlySpan<byte> source, bool utf8, bool entries, out int count)
    {
        count = -1;
        if (source.Length < 128)
            return false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null)
            return false;
        uint flags = entries ? 1U : 0U;
        int units = utf8 ? source.Length : source.Length / 2;
        if (utf8)
        {
            if (registration.Table.JsonArrayHintUtf8 == null)
                return false;
            fixed (byte* input = source)
                count = registration.Table.JsonArrayHintUtf8(input, units, flags);
        }
        else
        {
            if ((source.Length & 1) != 0 || registration.Table.JsonArrayHintUtf16 == null)
                return false;
            fixed (byte* input = source)
                count = registration.Table.JsonArrayHintUtf16((char*)input, units, flags);
        }

        return count >= -1 && count <= units;
    }

    /// <summary>Scans a pinned UTF-8 window for a quote, backslash or control unit.</summary>
    /// <param name="source">Read-only input, without the opening quote.</param>
    /// <returns>The literal prefix length, or minus one to keep the managed path.</returns>
    internal static int JsonLiteralLength(ReadOnlySpan<byte> source)
    {
        if (source.Length < 128)
            return -1;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonLiteralUtf8 == null)
            return -1;
        int count;
        fixed (byte* input = source)
            count = registration.Table.JsonLiteralUtf8(input, source.Length);
        if ((uint)count >= (uint)source.Length)
            return count == source.Length ? count : -1;
        byte stop = source[count];
        return stop < 32 || stop == '"' || stop == '\\' ? count : -1;
    }

    /// <summary>Scans a pinned UTF-16 window for a quote, backslash or control unit.</summary>
    /// <param name="source">Read-only input, without the opening quote.</param>
    /// <returns>The literal prefix length, or minus one to keep the managed path.</returns>
    internal static int JsonLiteralLength(ReadOnlySpan<char> source)
    {
        if (source.Length < 64)
            return -1;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonLiteralUtf16 == null)
            return -1;
        int count;
        fixed (char* input = source)
            count = registration.Table.JsonLiteralUtf16(input, source.Length);
        if ((uint)count >= (uint)source.Length)
            return count == source.Length ? count : -1;
        char stop = source[count];
        return stop < 32 || stop == '"' || stop == '\\' ? count : -1;
    }

    /// <summary>Scans a complete DOM literal window and checks the native stop and high-byte flag.</summary>
    /// <param name="source">Remaining bytes after a validated prefix.</param>
    /// <param name="high">Whether the scanned prefix may contain non-ASCII bytes.</param>
    /// <returns>The first stop, minus one for no stop, or minus two for managed scanning.</returns>
    internal static int ScanDocumentUtf8(ReadOnlySpan<byte> source, out bool high)
    {
        high = false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonDocumentUtf8 == null)
            return -2;
        int flag = -1, stop;
        fixed (byte* input = source)
            stop = registration.Table.JsonDocumentUtf8(input, source.Length, &flag);
        if ((uint)flag > 1 || (stop != -1 && (uint)stop >= (uint)source.Length))
            return -2;
        if (stop >= 0 && source[stop] >= 32 && source[stop] is not (34 or 92))
            return -2;
        high = flag != 0;
        return stop;
    }

    /// <summary>Compares two complete literal windows without changing the DOM cursor.</summary>
    /// <param name="source">First validated source unit.</param><param name="query">First query unit.</param>
    /// <param name="length">Common readable length.</param>
    /// <returns>The prefix length, minus one for mismatch, or minus two for managed comparison.</returns>
    internal static int MatchDocumentUtf16(ref char source, ref char query, int length)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonMatchUtf16 == null)
            return -2;
        fixed (char* input = &source)
        fixed (char* expected = &query)
        {
            int count = registration.Table.JsonMatchUtf16(input, expected, length);
            if (count == -1 || count == length)
                return count;
            return (uint)count < (uint)length && input[count] == '\\' ? count : -2;
        }
    }
}
#endif
