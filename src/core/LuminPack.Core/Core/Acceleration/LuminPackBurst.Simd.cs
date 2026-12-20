#if NETSTANDARD2_1
using System;
using System.Threading;

namespace LuminPack.Core;

public static unsafe partial class LuminPackBurst
{
    /// <summary>Runs the stripe loop with Core's initial accumulators and fixed XXH3 secret.</summary>
    /// <param name="input">Complete input.</param><param name="length">Validated byte length.</param>
    /// <param name="secret">Standard 192-byte secret.</param><param name="lanes">Eight initialized lanes.</param>
    /// <returns>Whether all stripes were processed.</returns>
    internal static bool TryAccumulateXxHash3(ref byte input, uint length, ref byte secret, Span<ulong> lanes)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.XxHash3Accumulate == null || length <= 240 || lanes.Length != 8)
            return false;
        fixed (byte* source = &input)
        fixed (byte* key = &secret)
        fixed (ulong* accumulators = lanes)
            return registration.Table.XxHash3Accumulate(source, length, key, accumulators) == 1;
    }

    /// <summary>Whether a backend can attempt complete escape groups.</summary>
    internal static bool HasJsonUnicode
    {
        get
        {
            var registration = Volatile.Read(ref _registration);
            return registration is not null && registration.Table.JsonUnicode != null;
        }
    }

    /// <summary>Decodes a complete prefix into independent scratch storage.</summary>
    /// <typeparam name="T">Byte or UTF-16 code unit.</typeparam>
    /// <param name="input">Bounded input starting at a backslash.</param>
    /// <param name="output">Remaining scratch space.</param>
    /// <returns>Consumed and produced code units, both zero on decline.</returns>
    internal static (int Consumed, int Written) DecodeUnicode<T>(ReadOnlySpan<T> input, Span<T> output) where T : unmanaged
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonUnicode == null || input.Length < 24 ||
            output.Length < (sizeof(T) == 1 ? 12 : 4) || input.Overlaps(output))
            return default;
        int written = 0;
        int consumed;
        fixed (T* source = input)
        fixed (T* destination = output)
            consumed = registration.Table.JsonUnicode((byte*)source, input.Length, (byte*)destination,
                output.Length, sizeof(T), &written);
        if ((uint)consumed > (uint)input.Length || consumed % 24 != 0 || (uint)written > (uint)output.Length ||
            written < consumed / 6 || written > consumed / (sizeof(T) == 1 ? 2 : 6))
            return default;
        return (consumed, written);
    }

    /// <summary>Reads exactly one dashed token without publishing partially parsed fields.</summary>
    /// <param name="token">Unescaped token bytes.</param><param name="step">Bytes per code unit.</param>
    /// <param name="value">Parsed fields on success.</param><returns>Whether parsing succeeded.</returns>
    internal static bool TryJsonGuid(ReadOnlySpan<byte> token, int step, out Guid value)
    {
        value = default;
        if (token.Length != 36 * step || !BitConverter.IsLittleEndian)
            return false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.JsonGuid == null)
            return false;
        Guid parsed = default;
        fixed (byte* input = token)
            if (registration.Table.JsonGuid(input, 36, step, (byte*)&parsed) != 1)
                return false;
        value = parsed;
        return true;
    }

    /// <summary>Checks a bounded Boolean vector or a complete integer magnitude.</summary>
    /// <param name="input">Validated read-only range.</param><param name="zero">Require zero instead of canonical Boolean storage.</param>
    /// <param name="valid">Whether the predicate holds.</param><returns>Whether a backend checked the range.</returns>
    internal static bool TryCheckBytes(ReadOnlySpan<byte> input, bool zero, out bool valid)
    {
        valid = false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null)
            return false;
        var check = zero ? registration.Table.IsZeroMagnitude : registration.Table.ValidateBooleans;
        if (check == null)
            return false;
        fixed (byte* source = input)
        {
            int result = check(source, input.Length);
            valid = result == 1;
            return (uint)result <= 1;
        }
    }

    /// <summary>Inverts complete words after propagating the signed magnitude carry.</summary>
    /// <param name="input">Remaining magnitude.</param><param name="output">Independent construction buffer.</param>
    /// <returns>Whether the full range was written.</returns>
    internal static bool TryComplementMagnitude(ReadOnlySpan<byte> input, Span<byte> output)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.ComplementMagnitude == null ||
            (input.Length & 3) != 0 || input.Length != output.Length || input.Overlaps(output))
            return false;
        fixed (byte* source = input)
        fixed (byte* destination = output)
            return registration.Table.ComplementMagnitude(source, destination, input.Length) == 1;
    }
}

public ref partial struct LuminPackJsonReader
{
    /// <summary>Whether an optional escape decoder is available.</summary>
    private static bool CanDecodeUnicodeRun => LuminPackBurst.HasJsonUnicode;

    /// <summary>Decodes a bounded prefix of complete UTF-8 escape groups.</summary>
    /// <param name="source">Input starting at a backslash.</param><param name="destination">Remaining scratch.</param>
    /// <returns>Consumed and produced bytes.</returns>
    private static (int Consumed, int Written) DecodeUnicodeRun(ReadOnlySpan<byte> source, Span<byte> destination) =>
        LuminPackBurst.DecodeUnicode(source, destination);

    /// <summary>Decodes a bounded prefix of complete UTF-16 escape groups.</summary>
    /// <param name="source">Input starting at a backslash.</param><param name="destination">Remaining scratch.</param>
    /// <returns>The number of groups of four.</returns>
    private static int DecodeUnicodeRun(ReadOnlySpan<char> source, Span<char> destination) =>
        LuminPackBurst.DecodeUnicode(source, destination).Consumed / 24;
}
#endif
