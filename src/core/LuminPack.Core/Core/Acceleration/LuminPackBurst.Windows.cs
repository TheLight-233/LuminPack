#if NETSTANDARD2_1
using System;
using System.Threading;
using LuminPack.Code;

namespace LuminPack.Core;

public static unsafe partial class LuminPackBurst
{
    /// <summary>Pins a reused disjoint block within the native copy policy.</summary>
    /// <param name="destination">Complete output.</param><param name="source">Complete input.</param>
    /// <param name="count">Byte length.</param><param name="collection">Whether this is a collection payload.</param>
    /// <returns>Whether the whole block was transferred.</returns>
    internal static bool TryCopyPayload(ref byte destination, ref byte source, uint count, bool collection)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.CopyPayload == null || count > LuminKernelPolicy.MediumCopyLimit)
            return false;
        fixed (byte* output = &destination)
        fixed (byte* input = &source)
            return registration.Table.CopyPayload(output, input, count, collection ? 1 : 0) == 1;
    }

    /// <summary>Pins a record and its reserved payload for the duration of one call.</summary>
    /// <param name="value">Source characters.</param><param name="destination">Space for both encodings.</param>
    /// <returns>The header, or zero to use the managed writer.</returns>
    internal static int TryWriteRecord(string value, ref byte destination)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Utf16Record == null)
            return 0;
        fixed (char* input = value)
        fixed (byte* output = &destination)
        {
            int header = registration.Table.Utf16Record((ushort*)input, value.Length, output);
            return header > 0 && header >> 1 == value.Length ? header : 0;
        }
    }

    /// <summary>Matches one bounded document window.</summary>
    /// <param name="source">Input.</param><param name="expected">Pattern.</param><param name="mask">Selection bytes.</param>
    /// <param name="length">Common byte length.</param><returns>One for equal, zero for unequal or negative on decline.</returns>
    internal static int TryMaskedEqual(ref byte source, ref byte expected, ref byte mask, int length)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.MaskedEqual == null)
            return -1;
        fixed (byte* input = &source)
        fixed (byte* pattern = &expected)
        fixed (byte* select = &mask)
            return registration.Table.MaskedEqual(input, pattern, select, length);
    }

    /// <summary>Pins two disjoint row ranges while duplicating a record.</summary>
    /// <param name="source">Source rows.</param><param name="target">Output rows.</param>
    /// <param name="count">Complete rows.</param><param name="delta">Change in byte offset.</param>
    /// <returns>The completed row prefix.</returns>
    internal static int TryCopyRows(ref int source, ref int target, int count, int delta)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.CopyRows == null)
            return 0;
        fixed (int* input = &source)
        fixed (int* output = &target)
        {
            int done = registration.Table.CopyRows(input, output, count, delta);
            return (uint)done <= (uint)count ? done : 0;
        }
    }

    /// <summary>Checks the validated raw record before allocating a new string.</summary>
    /// <param name="input">Payload bytes.</param><param name="candidate">Candidate of the same length.</param>
    /// <returns>One for equal, zero for unequal or negative on decline.</returns>
    internal static int TryUtf16Equal(ReadOnlySpan<byte> input, string candidate)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Utf16Equal == null)
            return -1;
        fixed (byte* source = input)
        fixed (char* text = candidate)
            return registration.Table.Utf16Equal(source, (ushort*)text, candidate.Length);
    }

    /// <summary>Scans complete escape blocks while retaining validation and cursor ownership.</summary>
    /// <param name="source">Remaining bytes.</param><param name="step">Bytes per code unit.</param>
    /// <param name="probe">Scalar scan distance.</param><returns>Number of completed bytes.</returns>
    internal static int ScanEscapes(ReadOnlySpan<byte> source, int step, ref int probe)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonEscaped == null)
            return 0;
        int distance = probe;
        fixed (byte* input = source)
        {
            int read = registration.Table.JsonEscaped(input, source.Length, step, &distance);
            if (read <= 0 || read > source.Length || read % step != 0 || distance <= 0 || distance > probe)
                return 0;
            probe = distance;
            return read;
        }
    }

    /// <summary>Tries a private UTF-8 JSON window without publishing speculative writes.</summary>
    /// <param name="value">UTF-16 input.</param><param name="output">Remaining private buffer.</param>
    /// <returns>Bytes to commit or zero to retry in Core.</returns>
    internal static int TryWriteJsonUtf8(ReadOnlySpan<char> value, Span<byte> output)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonWriteUtf8 == null || value.Length > int.MaxValue / 3 ||
            output.Length < value.Length || System.Runtime.InteropServices.MemoryMarshal.AsBytes(value).Overlaps(output))
            return 0;
        fixed (char* input = value)
        fixed (byte* destination = output)
        {
            int written = registration.Table.JsonWriteUtf8((ushort*)input, value.Length, destination, output.Length);
            ValidateCompleted(written, output.Length);
            return written;
        }
    }

    /// <summary>Tries a disjoint private escape buffer, preserving the managed validation path on decline.</summary>
    /// <param name="input">Unquoted escape body.</param><param name="output">Private scratch.</param>
    /// <param name="written">Decoded byte count.</param><returns>Bytes consumed.</returns>
    internal static int UnescapeJson(ReadOnlySpan<byte> input, Span<byte> output, out int written)
    {
        written = 0;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonUnescape == null || output.Length < input.Length || input.Overlaps(output))
            return 0;
        fixed (byte* source = input)
        fixed (byte* destination = output)
        {
            int count = 0;
            int consumed = registration.Table.JsonUnescape(source, input.Length, destination, &count);
            if (consumed <= 0 || consumed > input.Length || (uint)count > (uint)consumed)
                return 0;
            written = count;
            return consumed;
        }
    }

    /// <summary>Checks a UTF-16 token after the byte comparison succeeded.</summary>
    /// <param name="text">Verified payload candidate.</param><returns>One, zero or negative on decline.</returns>
    internal static int CheckToken(string text)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Utf16Token == null)
            return -1;
        fixed (char* input = text)
            return registration.Table.Utf16Token((ushort*)input, text.Length);
    }

    /// <summary>Attempts one or two complete records in an already reserved window.</summary>
    /// <param name="first">First value.</param><param name="second">Second candidate.</param>
    /// <param name="destination">Writable record start.</param><param name="room">Available bytes.</param>
    /// <param name="pair">Whether both records were written.</param><returns>Complete byte count.</returns>
    internal static int TryWriteRun(string first, string? second, ref byte destination, uint room, out bool pair)
    {
        pair = false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Utf16Run == null)
            return 0;
        fixed (byte* output = &destination)
        fixed (char* input = first)
        {
            int written;
            if (first.Length <= 16 && second != null && (uint)(second.Length - 8) <= 8 && room >= 8 + first.Length + second.Length)
            {
                fixed (char* next = second)
                    written = registration.Table.Utf16Run((ushort*)input, first.Length, (ushort*)next, second.Length, output, room);
                if (written == 8 + first.Length + second.Length)
                {
                    pair = true;
                    return written;
                }
            }
            written = registration.Table.Utf16Run((ushort*)input, first.Length, null, 0, output, room);
            return written == 4 + first.Length || written == 4 + 2 * first.Length ? written : 0;
        }
    }

    /// <summary>Checks a short DOM token against the pinned remaining input.</summary>
    /// <param name="tail">Bytes after the opening quote.</param><param name="key">Whether this is a property name.</param>
    /// <returns>Quoted width, complemented escape offset or zero for the regular scanner.</returns>
    internal static int ShortDocumentToken(ReadOnlySpan<byte> tail, bool key)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonShortString == null || tail.IsEmpty)
            return 0;
        fixed (byte* input = tail)
        {
            int result = registration.Table.JsonShortString(input, tail.Length, key ? 1 : 0);
            if (result >= 2 && result - 2 < tail.Length && tail[result - 2] == '"')
                return result;
            return (uint)~result < (uint)tail.Length && tail[~result] == '\\' ? result : 0;
        }
    }

    /// <summary>Decodes a fresh strict UTF-8 literal before allocating the string.</summary>
    /// <param name="tail">Bytes following the opening quote.</param><param name="consumed">Bytes through the quote.</param>
    /// <returns>Decoded string or null to retry with the ordinary reader.</returns>
    internal static string? TryMixedLiteral(ReadOnlySpan<byte> tail, out int consumed)
    {
        consumed = 0;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonMixedUtf8 == null || tail.Length < 16)
            return null;
        const int capacity = 512;
        char* chars = stackalloc char[capacity];
        int count = 0;
        fixed (byte* input = tail)
            consumed = registration.Table.JsonMixedUtf8(input, tail.Length, (ushort*)chars, capacity, &count);
        if (consumed <= 0 || consumed > tail.Length || tail[consumed - 1] != '"' || (uint)count > capacity)
            return null;
        return new string(chars, 0, count);
    }
}
#endif
