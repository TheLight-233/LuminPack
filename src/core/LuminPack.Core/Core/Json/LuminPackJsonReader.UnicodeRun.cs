using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Whether little-endian escape windows can be decoded in groups.</summary>
    private static bool CanDecodeUnicodeRun => BitConverter.IsLittleEndian;

    /// <summary>Validates the escape marker and decodes four hexadecimal digits.</summary>
    /// <param name="source">First of six units.</param><param name="step">Bytes per unit.</param>
    /// <param name="code">Decoded UTF-16 code unit.</param><returns>Whether the escape was valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadEscapeWord(ref byte source, int step, out uint code)
    {
        code = 0;
        bool tagged = step == 1
            ? Unsafe.ReadUnaligned<ushort>(ref source) == 0x755C
            : Unsafe.ReadUnaligned<uint>(ref source) == 0x0075005Cu;
        return tagged && TryReadHexQuad(ref Unsafe.Add(ref source, 2 * step), step, out code);
    }

    /// <summary>Accepts four ordinary escapes or two complete surrogate pairs.</summary>
    /// <param name="source">First of 24 units.</param><param name="step">Bytes per unit.</param>
    /// <param name="a">First code unit.</param><param name="b">Second code unit.</param>
    /// <param name="c">Third code unit.</param><param name="d">Fourth code unit.</param>
    /// <returns>Whether all four units can be emitted together.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadEscapeWords(ref byte source, int step, out uint a, out uint b, out uint c, out uint d)
    {
        b = c = d = 0;
        if (!TryReadEscapeWord(ref source, step, out a) ||
            !TryReadEscapeWord(ref Unsafe.Add(ref source, 6 * step), step, out b) ||
            !TryReadEscapeWord(ref Unsafe.Add(ref source, 12 * step), step, out c) ||
            !TryReadEscapeWord(ref Unsafe.Add(ref source, 18 * step), step, out d))
            return false;
        if ((a & 0xF800) != 0xD800 && (b & 0xF800) != 0xD800 && (c & 0xF800) != 0xD800 && (d & 0xF800) != 0xD800)
            return true;
        return (a & 0xFC00) == 0xD800 && (b & 0xFC00) == 0xDC00 && (c & 0xFC00) == 0xD800 && (d & 0xFC00) == 0xDC00;
    }

    /// <summary>Writes complete validated groups when the shuffle kernel is unavailable.</summary>
    /// <param name="source">Bounded UTF-8 text.</param><param name="destination">Remaining scratch bytes.</param>
    /// <returns>Consumed and written bytes.</returns>
    private static (int Consumed, int Written) DecodeEscapeWords(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        int read = 0;
        int written = 0;
        while (read <= source.Length - 24 && written <= destination.Length - 12)
        {
            ref byte input = ref Unsafe.Add(ref MemoryMarshal.GetReference(source), read);
            if (!TryReadEscapeWords(ref input, 1, out uint a, out uint b, out uint c, out uint d))
                break;
            if ((a | b | c | d) < 128)
            {
                Unsafe.WriteUnaligned(ref destination[written], a | (b << 8) | (c << 16) | (d << 24));
                written += 4;
            }
            else if ((a & 0xFC00) == 0xD800)
            {
                WriteUtf8Scalar(destination, ref written, (int)(0x10000 + ((a & 1023) << 10) + (b & 1023)));
                WriteUtf8Scalar(destination, ref written, (int)(0x10000 + ((c & 1023) << 10) + (d & 1023)));
            }
            else
            {
                WriteUtf8Scalar(destination, ref written, (int)a);
                WriteUtf8Scalar(destination, ref written, (int)b);
                WriteUtf8Scalar(destination, ref written, (int)c);
                WriteUtf8Scalar(destination, ref written, (int)d);
            }
            read += 24;
        }
        return (read, written);
    }

    /// <summary>Writes validated UTF-16 escape groups in two bounded stores.</summary>
    /// <param name="source">Bounded UTF-16 text.</param><param name="destination">Remaining scratch characters.</param>
    /// <returns>Number of complete groups written.</returns>
    private static int DecodeEscapeWords(ReadOnlySpan<char> source, Span<char> destination)
    {
        int groups = 0;
        for (int read = 0; read <= source.Length - 24 && groups < destination.Length / 4; read += 24)
        {
            ref byte input = ref Unsafe.As<char, byte>(ref Unsafe.Add(ref MemoryMarshal.GetReference(source), read));
            if (!TryReadEscapeWords(ref input, 2, out uint a, out uint b, out uint c, out uint d))
                break;
            ref byte output = ref Unsafe.As<char, byte>(ref destination[groups * 4]);
            Unsafe.WriteUnaligned(ref output, a | (b << 16));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 4), c | (d << 16));
            groups++;
        }
        return groups;
    }

#if NET8_0_OR_GREATER
    // Four escapes supply exactly one 16-byte shuffle lane of digits. Wider
    // registers have independent shuffle lanes and would straddle 6-byte tags.
    /// <summary>Checks four escape tags and gathers the reversed hex digits for four UTF-16 code units.</summary>
    /// <param name="left">The first sixteen of the 24 input bytes.</param>
    /// <param name="right">The last sixteen of the 24 input bytes.</param>
    /// <param name="codes">One code unit in each 32-bit lane on success.</param>
    /// <returns>False for a non-escape, a non-hex digit or a surrogate outside two complete pairs.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadFourEscapes(Vector128<byte> left, Vector128<byte> right, out Vector128<uint> codes)
    {
        // The two windows overlap by eight. Only use the first twelve bytes
        // of the first window and the final twelve bytes of the second.
        var tags = Vector128.Create(0xFFFF00000000FFFFUL, 0UL);
        var expected = Vector128.Create(0x755C00000000755CUL, 0UL);
        var first = left.AsUInt64() & tags;
        var last = right.AsUInt64() & Vector128.Create(0xFFFF00000000UL, 0xFFFF0000UL);
        if (first != expected || last != Vector128.Create(0x755C00000000UL, 0x755C0000UL))
        {
            codes = default;
            return false;
        }

        var digits = ShuffleEscapes(left, Vector128.Create(0x08090A0B02030405UL, ulong.MaxValue).AsByte()) |
            ShuffleEscapes(right, Vector128.Create(ulong.MaxValue, 0x0C0D0E0F06070809UL).AsByte());
        var decimalDigits = digits - Vector128.Create((byte)'0');
        var alpha = (digits | Vector128.Create((byte)32)) - Vector128.Create((byte)'a');
        var number = Vector128.LessThan(decimalDigits, Vector128.Create((byte)10));
        var letter = Vector128.LessThan(alpha, Vector128.Create((byte)6));
        if ((number | letter) != Vector128.Create(byte.MaxValue))
        {
            codes = default;
            return false;
        }

        var nibbles = Vector128.ConditionalSelect(number, decimalDigits, alpha + Vector128.Create((byte)10)).AsUInt32();
        var pairs = (nibbles | (nibbles >> 4)) & Vector128.Create(0x00FF00FFu);
        codes = (pairs | (pairs >> 8)) & Vector128.Create(0xFFFFu);
        // Only commit surrogates as two complete high/low pairs. A pair
        // straddling a block boundary belongs to the scalar decoder.
        return !Vector128.EqualsAny(codes & Vector128.Create(0xF800u), Vector128.Create(0xD800u)) ||
            (codes & Vector128.Create(0xFC00u)) == Vector128.Create(0xD800u, 0xDC00u, 0xD800u, 0xDC00u);
    }
#endif

    /// <summary>Decodes a prefix of complete escape groups.</summary>
    /// <param name="source">Input starting at an escape, with at least 24 bytes.</param>
    /// <param name="destination">A writable window. Each block needs at most twelve bytes.</param>
    /// <returns>The exact input and output lengths for complete groups.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (int Consumed, int Written) DecodeUnicodeRun(ReadOnlySpan<byte> source, Span<byte> destination)
    {
#if NET8_0_OR_GREATER
        if (!Internal.Simd128.CanShuffle)
            return DecodeEscapeWords(source, destination);
        ref byte input = ref MemoryMarshal.GetReference(source);
        ref byte output = ref MemoryMarshal.GetReference(destination);
        int written = 0;
        int read = 0;
        while (read <= source.Length - 24 && written <= destination.Length - 12)
        {
            if (!TryReadFourEscapes(Vector128.LoadUnsafe(ref input, (nuint)read),
                Vector128.LoadUnsafe(ref input, (nuint)(read + 8)), out var codes))
                break;
            ref byte dst = ref Unsafe.Add(ref output, written);
            if (Vector128.LessThanAll(codes, Vector128.Create(128u)))
            {
                var ascii = ShuffleEscapes(codes.AsByte(), Vector128.Create(0x0C080400u).AsByte());
                Unsafe.WriteUnaligned(ref dst, ascii.AsUInt32().GetElement(0));
                written += 4;
            }
            else if ((codes.GetElement(0) & 0xFC00u) == 0xD800u)
            {
                var payload = codes.AsUInt64() & Vector128.Create(0x000003FF000003FFUL);
                var combined = ((payload << 10) | (payload >> 32)) + Vector128.Create(0x10000UL);
                var scalars = Vector128.Narrow(combined, combined);
                var utf8 = (scalars >> 18) | ((scalars >> 4) & Vector128.Create(0x3F00u)) |
                    ((scalars << 10) & Vector128.Create(0x3F0000u)) |
                    ((scalars << 24) & Vector128.Create(0x3F000000u)) | Vector128.Create(0x808080F0u);
                utf8.AsByte().GetLower().StoreUnsafe(ref dst);
                written += 8;
            }
            else if (Vector128.GreaterThanOrEqualAll(codes, Vector128.Create(0x800u)))
            {
                var triplets = (codes >> 12) | ((codes & Vector128.Create(0xFC0u)) << 2) |
                    ((codes & Vector128.Create(63u)) << 16) | Vector128.Create(0x8080E0u);
                var packed = ShuffleEscapes(triplets.AsByte(), Vector128.Create(0x0908060504020100UL, 0x0E0D0C0AUL).AsByte());
                packed.GetLower().StoreUnsafe(ref dst);
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, 8), packed.AsUInt32().GetElement(2));
                written += 12;
            }
            else if (Vector128.LessThanAll(codes - Vector128.Create(128u), Vector128.Create(0x780u)))
            {
                var pairs = (codes >> 6) | ((codes & Vector128.Create(63u)) << 8) | Vector128.Create(0x80C0u);
                Vector128.Narrow(pairs, pairs).GetLower().AsByte().StoreUnsafe(ref dst);
                written += 8;
            }
            else
            {
                // Mixed widths still reuse the validated code units.
                for (int lane = 0; lane < 4; lane++)
                    WriteUtf8Scalar(destination, ref written, (int)codes.GetElement(lane));
            }
            read += 24;
        }
        return (read, written);
#else
        var run = LuminPackBurst.DecodeUnicode(source, destination);
        return run.Consumed != 0 ? run : DecodeEscapeWords(source, destination);
#endif
    }

    /// <summary>Decodes complete UTF-16 escape groups without accepting truncated high bytes.</summary>
    /// <param name="source">Raw characters starting at the first backslash.</param>
    /// <param name="destination">Scratch at least as long as the remaining raw text.</param>
    /// <returns>The number of complete four-character groups decoded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DecodeUnicodeRun(ReadOnlySpan<char> source, Span<char> destination)
    {
#if NET8_0_OR_GREATER
        if (!Internal.Simd128.CanShuffle)
            return DecodeEscapeWords(source, destination);
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source));
        ref ushort output = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(destination));
        int groups = 0;
        for (int read = 0; read <= source.Length - 24 && groups < destination.Length / 4; read += 24)
        {
            var a = Vector128.LoadUnsafe(ref input, (nuint)read);
            var b = Vector128.LoadUnsafe(ref input, (nuint)(read + 8));
            var c = Vector128.LoadUnsafe(ref input, (nuint)(read + 16));
            if (Vector128.GreaterThanAny(a | b | c, Vector128.Create((ushort)127)) ||
                !TryReadFourEscapes(Vector128.Narrow(a, b), Vector128.Narrow(b, c), out var codes))
                break;
            Vector128.Narrow(codes, codes).GetLower().StoreUnsafe(ref output, (nuint)(groups * 4));
            groups++;
        }
        return groups;
#else
        int groups = LuminPackBurst.DecodeUnicode(source, destination).Consumed / 24;
        return groups != 0 ? groups : DecodeEscapeWords(source, destination);
#endif
    }
}
