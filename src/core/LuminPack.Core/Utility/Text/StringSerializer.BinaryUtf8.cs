using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text.Unicode;
#endif

namespace LuminPack.Utility;

public static partial class StringSerializer
{
    /// <summary>Encodes the payload of a built-in UTF-8 string record without publishing its header.</summary>
    /// <param name="value">The complete source.</param>
    /// <param name="destination">The available output window.</param>
    /// <param name="written">The number of bytes written.</param>
    /// <returns>The status of the strict final block.</returns>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    internal static OperationStatus EncodeUtf8Record(ReadOnlySpan<char> value, Span<byte> destination, out int written)
    {
#if NET8_0_OR_GREATER
        if (UseUtf8Runs && ShouldEncodeRun(value) && value.Length <= destination.Length / 3 &&
            !MemoryMarshal.AsBytes(value).Overlaps(destination))
        {
            if (AdvSimd.Arm64.IsSupported && value[0] < 128)
            {
                int ascii = CopyAsciiArm64(value, ref MemoryMarshal.GetReference(destination));
                if (ascii == value.Length)
                {
                    written = ascii;
                    return OperationStatus.Done;
                }
                if (ascii != 0 || value.Length < 48 || !HasDensePrefix(value))
                {
                    var status = Utf8.FromUtf16(value.Slice(ascii), destination.Slice(ascii), out _, out int tail, replaceInvalidSequences: false);
                    written = ascii + tail;
                    return status;
                }
            }
            else if (AdvSimd.Arm64.IsSupported && value.Length >= 16 && ((value[0] < 0x800 && !HasDensePrefix(value)) ||
                (char.IsHighSurrogate(value[0]) && value[2] < 128 && value[3] < 128)))
                return Utf8.FromUtf16(value, destination, out _, out written, replaceInvalidSequences: false);
            return WriteUtf8Run(value, destination, out written);
        }
#endif
        return Serialize<LuminPackUtf8LengthOptions>(value, destination, out _, out written, replaceInvalidSequences: false);
    }

    /// <summary>Encodes a complete record whose format replaces unpaired surrogates.</summary>
    /// <param name="value">All UTF-16 units in this record.</param>
    /// <param name="destination">The remaining bounded window.</param>
    /// <param name="written">The encoded width on success.</param>
    /// <returns>The status of the final block.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static OperationStatus EncodeReplacingUtf8Record(ReadOnlySpan<char> value, Span<byte> destination, out int written)
    {
        bool direct = value.Length < 8;
#if NET8_0_OR_GREATER
        // Mixed ARM64 groups can split supplementary characters. Prefer the streaming
        // encoder for ASCII runs interleaved with surrogate pairs, keeping dense runs intact.
        if (AdvSimd.Arm64.IsSupported && value.Length >= 48 && value[0] < 128)
        {
            ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
            var a = Vector128.LoadUnsafe(ref input);
            var b = Vector128.LoadUnsafe(ref input, 8);
            var mask = Vector128.Create((ushort)0xf800);
            var tag = Vector128.Create((ushort)0xd800);
            var surrogates = Vector128.Equals(a & mask, tag) | Vector128.Equals(b & mask, tag);
            direct = surrogates != Vector128<ushort>.Zero && Vector128.LessThanAny(b, Vector128.Create((ushort)128));
        }
#endif
        if (!direct)
        {
            OperationStatus status = EncodeUtf8Record(value, destination, out written);
            if (status is OperationStatus.Done or OperationStatus.DestinationTooSmall)
                return status;
        }
        // Retry malformed UTF-16 without constructing an exception or an encoder fallback buffer.
        return SerializeAsUtf8(value, destination, out _, out written);
    }

    /// <summary>Compares a checked binary UTF-8 payload with an existing string.</summary>
    /// <param name="payload">The complete record payload.</param>
    /// <param name="text">The immutable string to retain when equal.</param>
    /// <returns>Whether the payload is a canonical encoding of the text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool MatchesUtf8Record(ReadOnlySpan<byte> payload, string text)
    {
#if NET8_0_OR_GREATER
        if (UseUtf8Runs && text.Length >= 8 && payload.Length - text.Length > (text.Length >> 3) &&
            IsWideUtf8Record(payload[0], payload.Length, text.Length))
            return MatchesWideRecord(payload, text);
        if (AdvSimd.Arm64.IsSupported && payload.Length <= 128 && payload.Length != text.Length)
            return MatchesNarrowRecord(payload, text);
#endif
        return MatchesUtf8(payload, text);
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks the candidate in one bounded encoding pass for a short, non-ASCII payload.</summary>
    /// <param name="bytes">At most 128 checked bytes.</param>
    /// <param name="text">The retained UTF-16 text.</param>
    /// <returns>Whether the candidate has exactly this canonical UTF-8 encoding.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool MatchesNarrowRecord(ReadOnlySpan<byte> bytes, string text)
    {
        Span<byte> encoded = stackalloc byte[128];
        var status = Utf8.FromUtf16(text, encoded, out _, out int written, replaceInvalidSequences: false);
        return status == OperationStatus.Done && bytes.Length == written && encoded.Slice(0, written).SequenceEqual(bytes);
    }

    /// <summary>Checks a dense UTF-8 record against an existing string.</summary>
    /// <param name="payload">The exact nonempty payload.</param>
    /// <param name="text">At least eight previous UTF-16 units.</param>
    /// <returns>Whether every byte matches the canonical representation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool MatchesWideRecord(ReadOnlySpan<byte> payload, string text)
    {
        int matched = Utf8Runs.MatchPrefix(payload, text);
        if (matched < 0 || matched == text.Length)
            return matched == text.Length;
        if (matched > 0)
            return CompareUtf8Run(payload.Slice(2 * matched), text.AsSpan(matched));
        return CompareUtf8Run(payload, text.AsSpan());
    }

    /// <summary>Whether the native byte layout and shuffle instructions support bounded UTF-8 runs.</summary>
    private static bool UseUtf8Runs => BitConverter.IsLittleEndian && Simd128.CanShuffleText;

    /// <summary>Uses the recorded expansion and lead as hints for dense text.</summary>
    /// <param name="lead">The first byte of a nonempty payload.</param>
    /// <param name="length">The payload width in bytes.</param>
    /// <param name="characters">At least eight expected UTF-16 units.</param>
    /// <returns>Whether to try a validated vector run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWideUtf8Record(byte lead, int length, int characters)
    {
        if (characters < 16)
            return AdvSimd.Arm64.IsSupported && lead >= 0xe0 && length == 3 * characters;
        // Mixed-width tables pay off on longer inputs. For an ASCII lead,
        // avoid them when the byte count grows by at most one eighth.
        if (AdvSimd.Arm64.IsSupported)
        {
            if (characters >= 48)
                return length >= 2L * characters || (lead < 0x80 && length - characters > (characters >> 3));
            if (lead >= 0xe0 && characters >= 32)
                return length >= characters * 2;
        }
        // A short ASCII suffix can follow a long three-byte run. Each such
        // character reduces the maximum width by two bytes.
        return (lead >= 0xf0 || (AdvSimd.Arm64.IsSupported && lead is >= 0xc2 and < 0xe0))
            ? length == 2L * characters
            : lead >= 0xe0 && length >= 3L * characters - 6;
    }

    /// <summary>Checks whether a complete record can benefit from fixed-width or mixed SIMD groups.</summary>
    /// <param name="value">The entire UTF-16 input.</param>
    /// <returns>Whether to attempt the bounded encoder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ShouldEncodeRun(ReadOnlySpan<char> value)
    {
        if (AdvSimd.Arm64.IsSupported)
            return value.Length >= 16 || (value.Length >= 8 && value[0] >= 0x800);
        // Preserve the existing AVX-512 path and the x86 narrow encoders. A
        // sample predicts a run but never replaces validation of any unit.
        if (Avx512BW.IsSupported || value.Length < 32 || value[0] < 0x800)
            return false;
        if (char.IsHighSurrogate(value[0]))
            return char.IsHighSurrogate(value[2]);
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        return IsUniformUtf8Run(Vector128.LoadUnsafe(ref input), latin: false);
    }

    /// <summary>Avoids the mixed encoder for an isolated accent.</summary>
    /// <param name="value">At least sixteen UTF-16 units.</param>
    /// <returns>Whether the first sixteen units contain at least two non-ASCII units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasDensePrefix(ReadOnlySpan<char> value)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        var a = Vector128.GreaterThan(Vector128.LoadUnsafe(ref input), Vector128.Create((ushort)127));
        var b = Vector128.GreaterThan(Vector128.LoadUnsafe(ref input, 8), Vector128.Create((ushort)127));
        return AdvSimd.Arm64.AddAcross((a + b).AsInt16()).ToScalar() <= -2;
    }

    /// <summary>Checks and packs exact groups of up to 32 ASCII units without JSON escape restrictions.</summary>
    /// <param name="value">At least sixteen UTF-16 units.</param>
    /// <param name="output">Disjoint storage for one byte per input unit.</param>
    /// <returns>The number of validated ASCII characters copied.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CopyAsciiArm64(ReadOnlySpan<char> value, ref byte output)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        int offset = 0;
        int last = value.Length - 16;
        do
        {
            int tail = Math.Min(last, offset + 16);
            var a = Vector128.LoadUnsafe(ref input, (nuint)offset);
            var b = Vector128.LoadUnsafe(ref input, (nuint)offset + 8);
            var c = Vector128.LoadUnsafe(ref input, (nuint)tail);
            var d = Vector128.LoadUnsafe(ref input, (nuint)tail + 8);
            if (((a | b | c | d) & Vector128.Create((ushort)0xff80)) != Vector128<ushort>.Zero)
            {
                if (((a | b) & Vector128.Create((ushort)0xff80)) != Vector128<ushort>.Zero)
                    return offset;
                AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte()).StoreUnsafe(ref output, (nuint)offset);
                return offset + 16;
            }
            AdvSimd.Arm64.UnzipEven(a.AsByte(), b.AsByte()).StoreUnsafe(ref output, (nuint)offset);
            AdvSimd.Arm64.UnzipEven(c.AsByte(), d.AsByte()).StoreUnsafe(ref output, (nuint)tail);
            if (tail == last)
                return value.Length;
            offset = Math.Min(last, tail + 16);
        } while (true);
    }

    /// <summary>Writes a uniform prefix followed by a strictly encoded tail.</summary>
    /// <param name="value">The complete text.</param>
    /// <param name="destination">Three disjoint writable bytes per UTF-16 code unit.</param>
    /// <param name="written">The exact encoded width.</param>
    /// <returns>The final status.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static OperationStatus WriteUtf8Run(ReadOnlySpan<char> value, Span<byte> destination, out int written)
    {
        int count = Utf8Runs.EncodePrefix(value, destination, out written);
        if (count == value.Length)
            return OperationStatus.Done;
        var status = Utf8.FromUtf16(value.Slice(count), destination.Slice(written), out _, out int tail, replaceInvalidSequences: false);
        written += tail;
        return status;
    }

    /// <summary>Checks the recorded length after decoding into a private result.</summary>
    /// <param name="bytes">An exact payload span.</param>
    /// <param name="characters">The positive character count, no greater than the payload length.</param>
    /// <returns>The validated string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ReadUtf8Run(ReadOnlySpan<byte> bytes, int characters)
    {
        string value = FastString.Allocate(characters);
        var chars = MemoryMarshal.CreateSpan(ref Unsafe.AsRef(in value.GetPinnableReference()), characters);
        int prefix = Utf8Runs.DecodePrefix(bytes, chars, true, out int consumed);
        if (prefix != characters || consumed != bytes.Length)
        {
            // An all-ASCII suffix can follow a full-width name or identifier.
            int remaining = characters - prefix;
            if (remaining <= 3 && remaining == bytes.Length - consumed)
            {
                while (consumed < bytes.Length && bytes[consumed] < 128)
                    chars[prefix++] = (char)bytes[consumed++];
                if (consumed == bytes.Length)
                    return value;
            }
            var status = Utf8.ToUtf16(bytes.Slice(consumed), chars.Slice(prefix), out _, out int tail, replaceInvalidSequences: false);
            if (status != OperationStatus.Done || tail != characters - prefix)
                LuminPackExceptionHelper.ThrowFailedEncoding(status);
        }
        return value;
    }

    /// <summary>Compares the canonical encoding in bounded chunks without splitting a surrogate pair.</summary>
    /// <param name="bytes">The complete record payload.</param>
    /// <param name="text">The existing characters.</param>
    /// <returns>Whether the complete payload matches.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CompareUtf8Run(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text)
    {
        // Ten sixteen-unit groups fit within the existing 512-byte comparison budget.
        const int units = 160;
        Span<byte> buffer = stackalloc byte[3 * units];
        while (!text.IsEmpty)
        {
            int size = Math.Min(units, text.Length);
            if (size < text.Length && char.IsHighSurrogate(text[size - 1]))
                size--;
            if (WriteUtf8Run(text.Slice(0, size), buffer, out int used) != OperationStatus.Done ||
                bytes.Length < used || !buffer.Slice(0, used).SequenceEqual(bytes.Slice(0, used)))
                return false;
            text = text.Slice(size);
            bytes = bytes.Slice(used);
        }
        return bytes.IsEmpty;
    }
#endif
}
