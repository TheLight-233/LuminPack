using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Commits one fully validated document value to a built-in reader.</summary>
    /// <typeparam name="TOptions">The active document profile.</typeparam>
    /// <param name="remaining">The byte count beyond the selected token head.</param>
    /// <param name="container">Whether the selected opening token requires a matching pop.</param>
    internal void FinishDocumentValue<TOptions>(int remaining, bool container) where TOptions : struct, ILuminPackOptions
    {
        Advance(remaining);
        if (container)
            PopContainer<TOptions>(CurrentTokenType == JsonTokenType.ObjectStart);
        CompleteValue();
    }

#if NET8_0_OR_GREATER
    /// <summary>Recognizes a short ASCII string or its first escape in a bounded prefix.</summary>
    /// <param name="tail">The code units following the opening quote.</param>
    /// <returns>The signed row length (negative for escapes), or zero if a full scan is required.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ShortDocumentString(ReadOnlySpan<byte> tail)
    {
        if (tail.Length < 9)
            return 0;
        ref byte first = ref MemoryMarshal.GetReference(tail);
        // A single bound covers the unrolled ASCII prefix. Stop at the first
        // quote, escape, control or non-ASCII byte, including at the first lane.
        byte unit = first;
        if (unit == '"')
            return 2;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 0);
        unit = Unsafe.Add(ref first, 1);
        if (unit == '"')
            return 3;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 1);
        unit = Unsafe.Add(ref first, 2);
        if (unit == '"')
            return 4;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 2);
        unit = Unsafe.Add(ref first, 3);
        if (unit == '"')
            return 5;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 3);
        unit = Unsafe.Add(ref first, 4);
        if (unit == '"')
            return 6;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 4);
        unit = Unsafe.Add(ref first, 5);
        if (unit == '"')
            return 7;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 5);
        unit = Unsafe.Add(ref first, 6);
        if (unit == '"')
            return 8;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 6);
        unit = Unsafe.Add(ref first, 7);
        if (unit == '"')
            return 9;
        if ((uint)(unit - 32) >= 96 || unit == '\\')
            return SpecialDocumentString(tail, 7);
        unit = Unsafe.Add(ref first, 8);
        if (unit == '"')
            return 10;
        if (!UseUtf8StringScan || tail.Length < 24)
            return 0;
        ref byte rest = ref Unsafe.Add(ref first, 8);
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
        {
            var block = Vector128.LoadUnsafe(ref rest);
            var quotes = Vector128.Equals(block, Vector128.Create((byte)'"'));
            var other = Vector128.LessThan(block.AsSByte(), Vector128.Create((sbyte)32)).AsByte() |
                        Vector128.Equals(block, Vector128.Create((byte)'\\'));
            ulong ends = AdvSimd.ShiftRightLogicalNarrowingLower(quotes.AsUInt16(), 4).AsUInt64().ToScalar();
            ulong stops = AdvSimd.ShiftRightLogicalNarrowingLower(other.AsUInt16(), 4).AsUInt64().ToScalar();
            // The first quote must precede every control, escape and non-ASCII byte.
            if (ends != 0 && (unchecked(ends - 1) & stops) == 0)
                return (BitOperations.TrailingZeroCount(ends) >> 2) + 10;
            int index = BitOperations.TrailingZeroCount(stops) >> 2;
            return index < 16 ? SpecialDocumentString(tail, 8 + index) : ContinueDocumentString(tail, 24);
        }
        int stop = FirstAsciiStop(ref rest);
        if (stop >= 16)
            return ContinueDocumentString(tail, 24);
        return Unsafe.Add(ref first, 8 + stop) == '"' ? 10 + stop : SpecialDocumentString(tail, 8 + stop);
    }

    /// <summary>Completes a plain ASCII UTF-8 string after a verified prefix without calls.</summary>
    /// <param name="tail">The bytes after the opening quote.</param>
    /// <param name="offset">The verified plain ASCII prefix length.</param>
    /// <returns>The complete token length including both quotes, or zero to fall back for escapes, controls, high bytes or truncation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ContinueDocumentString(ReadOnlySpan<byte> tail, int offset)
    {
        int next = ScanDocumentStringUtf8(tail, offset, out bool high);
        if (high || (uint)next >= (uint)tail.Length)
            return 0;
        ref byte first = ref MemoryMarshal.GetReference(tail);
        return Unsafe.Add(ref first, next) == '"' ? next + 2 : 0;
    }

    /// <summary>Continues a short ASCII prefix at its first escape, control or UTF-8 byte.</summary>
    /// <param name="tail">The bounded window following the opening quote.</param>
    /// <param name="offset">Index of the first special byte.</param>
    /// <returns>The signed token size, or zero to use the complete validator.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SpecialDocumentString(ReadOnlySpan<byte> tail, int offset)
    {
        ref byte first = ref MemoryMarshal.GetReference(tail);
        // Consume consecutive well-formed scalars without scanning the same
        // prefix again for UTF-8 validity. The general path owns short tails.
        if (BitConverter.IsLittleEndian)
        {
            while (offset <= tail.Length - 4)
            {
                uint bytes = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref first, offset));
                byte lead = (byte)bytes;
                if (lead < 0x80)
                    break;
                byte second = (byte)(bytes >> 8);
                if ((bytes & 0xc0c0f0u) == 0x8080e0u &&
                    (lead != 0xe0 || second >= 0xa0) && (lead != 0xed || second < 0xa0))
                    offset += 3;
                else if ((bytes & 0xc0e0u) == 0x80c0u && lead >= 0xc2)
                    offset += 2;
                else if ((bytes & 0xc0c0c0f8u) == 0x808080f0u && lead <= 0xf4 &&
                    (lead != 0xf0 || second >= 0x90) && (lead != 0xf4 || second < 0x90))
                    offset += 4;
                else
                    return 0;
            }
        }
        if (offset == tail.Length)
            return 0;
        byte stop = Unsafe.Add(ref first, offset);
        if (stop == '"')
            return offset + 2;
        if (stop == '\\')
            return EscapedDocumentStringSizeUtf8(tail, offset, true);
        int length = DocumentStringSize(tail.Slice(offset));
        return length < 0 ? length - offset : length + offset;
    }
#endif

    /// <summary>Finds the next UTF-8 control, quote or escape byte and tracks non-ASCII presence.</summary>
    /// <param name="tail">The source after the opening quote.</param>
    /// <param name="offset">First unscanned byte.</param>
    /// <param name="high">Whether any scanned byte had its high bit set.</param>
    /// <returns>The stop offset, or minus one for a truncated string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ScanDocumentStringUtf8(ReadOnlySpan<byte> tail, int offset, out bool high)
    {
        ref byte first = ref MemoryMarshal.GetReference(tail);
        int length = tail.Length;
        int i = offset;
        high = false;
#if NET8_0_OR_GREATER
        if (IntPtr.Size == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
        {
            var control = Vector128.Create((byte)32);
            var quote = Vector128.Create((byte)'"');
            var slash = Vector128.Create((byte)'\\');
            var limit = Vector128.Create((byte)127);
            var highBytes = Vector128<byte>.Zero;
            while (i <= length - 16)
            {
                var block = Vector128.LoadUnsafe(ref Unsafe.Add(ref first, i));
                highBytes |= block;
                var stop = Vector128.LessThan(block, control) |
                    Vector128.Equals(block, quote) |
                    Vector128.Equals(block, slash);
                int index = AdvSimd.Arm64.IsSupported
                    ? BitOperations.TrailingZeroCount(AdvSimd.ShiftRightLogicalNarrowingLower(
                        stop.AsUInt16(), 4).AsUInt64().ToScalar()) >> 2
                    : BitOperations.TrailingZeroCount(stop.ExtractMostSignificantBits());
                if (index < 16)
                {
                    high = Vector128.GreaterThanAny(highBytes, limit);
                    return i + index;
                }
                i += 16;
            }
            high = Vector128.GreaterThanAny(highBytes, limit);
            while (i <= length - 8)
            {
                ulong word = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref first, i));
                if ((word & 0x8080808080808080UL) != 0)
                    high = true;
                ulong stop = DocumentStringStopMask(word);
                if (stop != 0)
                    return i + (BitOperations.TrailingZeroCount(stop) >> 3);
                i += 8;
            }
        }
#endif
        while (i < length)
        {
            int unit = Unsafe.Add(ref first, i);
            if (unit == '"' || unit == '\\' || unit < 32)
                return i;
            if (unit >= 128)
                high = true;
            i++;
        }
        return -1;
    }

#if NET8_0_OR_GREATER
    /// <summary>Marks control, quote and backslash bytes in one little-endian word.</summary>
    /// <param name="word">Eight consecutive source bytes.</param>
    /// <returns>Bit seven of each byte that stops a literal string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong DocumentStringStopMask(ulong word)
    {
        const ulong High = 0x8080808080808080UL;
        const ulong Ones = 0x0101010101010101UL;
        ulong quote = word ^ 0x2222222222222222UL;
        ulong slash = word ^ 0x5c5c5c5c5c5c5c5cUL;
        ulong control = (word - 0x2020202020202020UL) & ~word;
        return (((quote - Ones) & ~quote) | ((slash - Ones) & ~slash) | control) & High;
    }
#endif

    /// <summary>Scans a UTF-8 name or value using the reader's bounded literal and escape kernels.</summary>
    /// <param name="tail">The source after the opening quote.</param>
    /// <returns>The length including both quotes, negated for an escaped token.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int DocumentStringSize(ReadOnlySpan<byte> tail)
    {
        int stop = ScanDocumentStringUtf8(tail, 0, out bool high);
        if ((uint)stop >= (uint)tail.Length)
            ThrowMalformedJson("Unterminated JSON string");
        ref byte first = ref MemoryMarshal.GetReference(tail);
        if (Unsafe.Add(ref first, stop) == '"')
        {
            if (high)
                LuminPackJsonPolicy.ValidateUtf8(tail.Slice(0, stop));
            return stop + 2;
        }
        if (Unsafe.Add(ref first, stop) != '\\')
            ThrowMalformedJson("Unescaped control character in JSON string");
        return EscapedDocumentStringSizeUtf8(tail, stop, !high);
    }

    /// <summary>Validates UTF-8 escape pairs while locating the closing quote without allocating decoded storage.</summary>
    /// <param name="tail">The source after the opening quote.</param>
    /// <param name="stop">The first backslash offset within the tail.</param>
    /// <param name="validPrefix">Whether the literal prefix before the first escape is already validated ASCII.</param>
    /// <returns>The negated length including the quotes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int EscapedDocumentStringSizeUtf8(ReadOnlySpan<byte> tail, int stop, bool validPrefix)
    {
        ref byte source = ref MemoryMarshal.GetReference(tail);
        int length = tail.Length;
        int scan = stop;
        bool validate = !validPrefix;
        while (true)
        {
            if (scan >= length)
            {
                ThrowMalformedJson("Unterminated JSON string");
                return 0;
            }
            int unit = Unsafe.Add(ref source, scan);
            if (unit == '"')
            {
                if (validate)
                    LuminPackJsonPolicy.ValidateUtf8(tail.Slice(0, scan));
                return -(scan + 2);
            }
            if (unit < 32)
                ThrowMalformedJson("Unescaped control character in JSON string");
            if (unit == '\\')
            {
                scan++;
                if (scan == length)
                    ThrowMalformedJson("Unterminated JSON escape sequence");
                int escape = Unsafe.Add(ref source, scan++);
                if (escape == 'u')
                {
                    int code = ParseHex4(tail, scan);
                    scan += 4;
                    if ((uint)(code - 0xd800) <= 0x7ff)
                    {
                        if (code >= 0xdc00 || length - scan < 6 || Unsafe.Add(ref source, scan) != '\\' ||
                            Unsafe.Add(ref source, scan + 1) != 'u' ||
                            (uint)(ParseHex4(tail, scan + 2) - 0xdc00) > 0x3ff)
                            ThrowMalformedJson("Invalid JSON surrogate pair");
                        scan += 6;
                    }
                }
#if NET8_0_OR_GREATER
                else if (Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(Utf8EscapeTables.Simple), escape) == 0)
                    ThrowMalformedJson("Invalid JSON escape sequence");
#else
                else if (escape is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                    ThrowMalformedJson("Invalid JSON escape sequence");
#endif
                continue;
            }
            int next = ScanDocumentStringUtf8(tail, scan, out bool high);
            validate |= high;
            if ((uint)next >= (uint)length)
            {
                ThrowMalformedJson("Unterminated JSON string");
                return 0;
            }
            scan = next;
        }
    }

    /// <summary>Scans UTF-16 text and rejects malformed literal and escaped surrogate pairs.</summary>
    /// <param name="tail">The source after the opening quote.</param>
    /// <returns>The length including both quotes, negated for an escaped token.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DocumentStringSize(ReadOnlySpan<char> tail)
    {
        ref char first = ref MemoryMarshal.GetReference(tail);
#if NET8_0_OR_GREATER
        // The first two windows cover common names. Only a quote preceded
        // exclusively by validated literal units can terminate this fast path.
        int scanned = 0;
        if (IntPtr.Size == 8 && Vector128.IsHardwareAccelerated)
        {
            while (scanned <= tail.Length - Vector128<ushort>.Count && scanned < 16)
            {
                var block = Vector128.LoadUnsafe(ref Unsafe.As<char, ushort>(ref first), (nuint)scanned);
                var quotes = Vector128.Equals(block, Vector128.Create((ushort)'"'));
                var escapes = Vector128.Equals(block, Vector128.Create((ushort)'\\'));
                var controls = Vector128.LessThan(block, Vector128.Create((ushort)32));
                var surrogates = Vector128.Equals(block & Vector128.Create((ushort)0xf800), Vector128.Create((ushort)0xd800));
                var special = (quotes | escapes) | (controls | surrogates);
                int position = AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian
                    ? BitOperations.TrailingZeroCount(AdvSimd.ShiftRightLogicalNarrowingLower(special, 8).AsUInt64().ToScalar()) >> 3
                    : BitOperations.TrailingZeroCount(Vector128.ExtractMostSignificantBits(special.AsByte())) >> 1;
                if (position < Vector128<ushort>.Count)
                {
                    scanned += position;
                    char unit = Unsafe.Add(ref first, scanned);
                    if (unit == '"')
                        return scanned + 2;
                    if (unit == '\\')
                        return EscapedDocumentStringSize(tail, scanned);
                    break;
                }
                scanned += Vector128<ushort>.Count;
            }
        }
        var remaining = tail.Slice(scanned);
        int next = remaining.IndexOfAny(NumberCharLookup.Utf16.StringSpecial);
        if (next < 0)
            ThrowMalformedJson("Unterminated JSON string");
        int stop = scanned + next;
#else
        const int scanned = 0;
        int stop = 0;
        while (stop < tail.Length && Unsafe.Add(ref first, stop) >= 32 && Unsafe.Add(ref first, stop) is not ('"' or '\\'))
            stop++;
        if (stop == tail.Length)
            ThrowMalformedJson("Unterminated JSON string");
#endif
        if (Unsafe.Add(ref first, stop) == '"')
        {
            ValidateDocumentText(tail.Slice(scanned, stop - scanned));
            return stop + 2;
        }
        if (Unsafe.Add(ref first, stop) != '\\')
            ThrowMalformedJson("Unescaped control character in JSON string");
        return EscapedDocumentStringSize(tail, stop);
    }

    /// <summary>Validates escape pairs while locating the closing quote without allocating decoded storage.</summary>
    /// <typeparam name="T">The input code unit.</typeparam>
    /// <param name="tail">The source after the opening quote.</param>
    /// <param name="stop">The first backslash in the token.</param>
    /// <param name="validPrefix">Whether UTF-8 has already been checked up to the first escape.</param>
    /// <returns>The negated length including the quotes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EscapedDocumentStringSize<T>(ReadOnlySpan<T> tail, int stop, bool validPrefix = false) where T : unmanaged
    {
        ref T source = ref MemoryMarshal.GetReference(tail);
        int scan = stop;
        int high = validPrefix ? 0 : 128;
        while (scan < tail.Length)
        {
            int unit = LuminJsonDocument.Unit(ref source, scan++);
            if (typeof(T) == typeof(byte))
                high |= unit;
            if (unit == '\\')
            {
                if (scan == tail.Length)
                    ThrowMalformedJson("Unterminated JSON escape sequence");
                int escape = LuminJsonDocument.Unit(ref source, scan++);
                if (escape == 'u')
                {
                    int code = DocumentHex(tail, scan);
                    scan += 4;
                    if ((uint)(code - 0xd800) <= 0x7ff)
                    {
                        if (code >= 0xdc00 || tail.Length - scan < 6 || LuminJsonDocument.Unit(ref source, scan) != '\\' ||
                            LuminJsonDocument.Unit(ref source, scan + 1) != 'u' || (uint)(DocumentHex(tail, scan + 2) - 0xdc00) > 0x3ff)
                            ThrowMalformedJson("Invalid JSON surrogate pair");
                        scan += 6;
                    }
                }
#if NET8_0_OR_GREATER
                else if (typeof(T) == typeof(byte))
                {
                    if (Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(Utf8EscapeTables.Simple), escape) == 0)
                        ThrowMalformedJson("Invalid JSON escape sequence");
                }
#endif
                else if (escape is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                    ThrowMalformedJson("Invalid JSON escape sequence");
                stop = scan;
            }
            else if (unit == '"')
            {
                var raw = tail.Slice(0, scan - 1);
                if (typeof(T) == typeof(byte))
                {
                    if (high >= 128)
                        LuminPackJsonPolicy.ValidateUtf8(MemoryMarshal.AsBytes(raw));
                }
                else
                    ValidateDocumentText(MemoryMarshal.Cast<T, char>(raw));
                return -(scan + 1);
            }
            else if (unit < 32)
                ThrowMalformedJson("Unescaped control character in JSON string");
#if NET8_0_OR_GREATER
            else if (scan - stop == 8 && tail.Length - scan >= 32)
            {
                var remaining = tail.Slice(scan);
                int next = typeof(T) == typeof(byte)
                    ? MemoryMarshal.AsBytes(remaining).IndexOfAny(NumberCharLookup.Utf8.StringSpecial)
                    : MemoryMarshal.Cast<T, char>(remaining).IndexOfAny(NumberCharLookup.Utf16.StringSpecial);
                if (next < 0)
                    break;
                high = 128;
                scan += next;
            }
#endif
        }
        ThrowMalformedJson("Unterminated JSON string");
        return 0;
    }

    /// <summary>Validates and reads four Unicode escape digits using the typed reader's bounded decoder.</summary>
    /// <typeparam name="T">The input code unit.</typeparam>
    /// <param name="tail">The complete string window.</param>
    /// <param name="start">First expected hexadecimal digit.</param>
    /// <returns>The decoded UTF-16 code unit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int DocumentHex<T>(ReadOnlySpan<T> tail, int start) where T : unmanaged =>
        typeof(T) == typeof(byte) ? ParseHex4(MemoryMarshal.AsBytes(tail), start)
            : ParseHex4(MemoryMarshal.Cast<T, char>(tail), start);

    /// <summary>Requires every literal surrogate to belong to a complete scalar.</summary>
    /// <param name="text">An unquoted name or string body.</param>
    internal static void ValidateDocumentText(ReadOnlySpan<char> text)
    {
#if NET8_0_OR_GREATER
        int i = text.IndexOfAnyInRange('\ud800', '\udfff');
        if (i < 0)
            return;
#else
        int i = 0;
#endif
        ref char first = ref MemoryMarshal.GetReference(text);
        for (; i < text.Length; i++)
        {
            if (!char.IsSurrogate(Unsafe.Add(ref first, i)))
                continue;
            if (i == text.Length - 1 || !char.IsSurrogatePair(Unsafe.Add(ref first, i), Unsafe.Add(ref first, i + 1)))
                ThrowMalformedJson("Invalid UTF-16 in JSON string");
            i++;
        }
    }

    /// <summary>Validates a nontrivial number and checks the finite range only when overflow is possible.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="tail">Source starting at the number head.</param>
    /// <returns>The complete number length in source units.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int DocumentNumberSize<T>(ReadOnlySpan<T> tail) where T : unmanaged
    {
        var input = MemoryMarshal.AsBytes(tail);
        var reader = new LuminPackJsonReader(ref input, null!);
        var shape = typeof(T) == typeof(byte)
            ? reader.ScanJsonNumber<LuminPackUtf8LengthOptions>(0)
            : reader.ScanJsonNumber<LuminPackUtf16LengthOptions>(0);
        if ((long)(shape.IntEnd - shape.IntStart) / Unsafe.SizeOf<T>() + shape.Exponent > 308)
        {
            reader.CurrentTokenType = JsonTokenType.Number;
            _ = typeof(T) == typeof(byte)
                ? reader.ReadDouble<LuminPackUtf8LengthOptions>()
                : reader.ReadDouble<LuminPackUtf16LengthOptions>();
        }
        return shape.End / Unsafe.SizeOf<T>();
    }

    /// <summary>Compares a validated escaped body without acquiring scratch for the full token.</summary>
    /// <typeparam name="T">Byte or char.</typeparam>
    /// <param name="source">A checked name or string body without its quotes.</param>
    /// <param name="query">Decoded text in the same encoding.</param>
    /// <returns>Whether the two strings are ordinally equal.</returns>
    internal static bool DocumentTextEquals<T>(ReadOnlySpan<T> source, ReadOnlySpan<T> query) where T : unmanaged =>
        typeof(T) == typeof(byte)
            ? DocumentTextEqualsUtf8(MemoryMarshal.AsBytes(source), MemoryMarshal.AsBytes(query))
            : DocumentTextEqualsUtf16(MemoryMarshal.Cast<T, char>(source), MemoryMarshal.Cast<T, char>(query));

    /// <summary>Compares a validated escaped UTF-8 body against decoded UTF-8 bytes.</summary>
    /// <param name="source">A checked name or string body without its quotes.</param>
    /// <param name="query">Decoded text in UTF-8.</param>
    /// <returns>Whether both sequences decode to the same bytes.</returns>
    private static bool DocumentTextEqualsUtf8(ReadOnlySpan<byte> source, ReadOnlySpan<byte> query)
    {
        ref byte input = ref MemoryMarshal.GetReference(source);
        ref byte expected = ref MemoryMarshal.GetReference(query);
        int i = 0, j = 0;
        int sLength = source.Length, qLength = query.Length;
        while (i < sLength)
        {
            if (Unsafe.Add(ref input, i) != '\\')
            {
                int available = Math.Min(sLength - i, qLength - j);
                if (available <= 0)
                    return false;
                int literal = MatchDocumentLiteralUtf8(ref Unsafe.Add(ref input, i), ref Unsafe.Add(ref expected, j), available);
                if (literal < 0)
                    return false;
                i += literal;
                j += literal;
                if (i >= sLength)
                    return j == qLength;
                if (Unsafe.Add(ref input, i) != '\\')
                    return false;
            }
            i++;
            if (i >= sLength)
                return false;
            int escape = Unsafe.Add(ref input, i++);
            if (escape == 'u')
            {
                int code = ParseHex4(source, i);
                i += 4;
                if (code < 0x80)
                {
                    if (j >= qLength || Unsafe.Add(ref expected, j) != code)
                        return false;
                    j++;
                    continue;
                }
                if ((uint)(code - 0xd800) < 0x400)
                {
                    if (sLength - i < 6)
                        return false;
                    int low = ParseHex4(source, i + 2);
                    code = 0x10000 + ((code - 0xd800) << 10) + (low - 0xdc00);
                    i += 6;
                }
                if (!MatchDocumentScalar(query, ref j, code))
                    return false;
            }
            else
            {
#if NET8_0_OR_GREATER
                byte unit = Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(Utf8EscapeTables.Simple), escape);
#else
                byte unit = (byte)(escape switch
                {
                    'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t',
                    _ => escape
                });
#endif
                if (j >= qLength || Unsafe.Add(ref expected, j) != unit)
                    return false;
                j++;
            }
        }
        return j == qLength;
    }

    /// <summary>Compares a validated escaped UTF-16 body against decoded UTF-16 text.</summary>
    /// <param name="source">A checked name or string body without its quotes.</param>
    /// <param name="query">Decoded text in UTF-16.</param>
    /// <returns>Whether both sequences decode to the same code units.</returns>
    private static bool DocumentTextEqualsUtf16(ReadOnlySpan<char> source, ReadOnlySpan<char> query)
    {
        ref char input = ref MemoryMarshal.GetReference(source);
        ref char expected = ref MemoryMarshal.GetReference(query);
        int i = 0, j = 0;
        int sLength = source.Length, qLength = query.Length;
        while (i < sLength)
        {
            int available = Math.Min(sLength - i, qLength - j);
            if (available <= 0)
                return false;
            int literal = MatchDocumentLiteralUtf16(ref Unsafe.Add(ref input, i), ref Unsafe.Add(ref expected, j), available);
            if (literal < 0)
                return false;
            i += literal;
            j += literal;
            if (i >= sLength)
                return j == qLength;
            if (Unsafe.Add(ref input, i) != '\\')
                return false;
            i++;
            if (i >= sLength)
                return false;
            int escape = Unsafe.Add(ref input, i++);
            int unit;
            if (escape == 'u')
            {
                unit = ParseHex4(source, i);
                i += 4;
            }
            else
            {
                unit = escape switch
                {
                    'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t',
                    _ => escape
                };
            }
            if (j >= qLength || Unsafe.Add(ref expected, j) != unit)
                return false;
            j++;
        }
        return j == qLength;
    }

    /// <summary>Compares a literal UTF-8 run up to the first escape or mismatch.</summary>
    /// <param name="source">First remaining validated source byte.</param>
    /// <param name="query">First remaining decoded query byte.</param>
    /// <param name="length">The shorter remaining length in bytes.</param>
    /// <returns>The matching prefix length, or minus one for a mismatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int MatchDocumentLiteralUtf8(ref byte source, ref byte query, int length)
    {
        int i = 0;
#if NET8_0_OR_GREATER
        if (IntPtr.Size == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
        {
            var slash = Vector128.Create((byte)'\\');
            while (i <= length - 16)
            {
                var input = Vector128.LoadUnsafe(ref source, (nuint)i);
                var expected = Vector128.LoadUnsafe(ref query, (nuint)i);
                var stops = ~Vector128.Equals(input, expected) | Vector128.Equals(input, slash);
                ulong mask = AdvSimd.Arm64.IsSupported
                    ? AdvSimd.ShiftRightLogicalNarrowingLower(stops.AsUInt16(), 4).AsUInt64().ToScalar()
                    : stops.ExtractMostSignificantBits();
                if (mask != 0)
                {
                    int index = AdvSimd.Arm64.IsSupported
                        ? BitOperations.TrailingZeroCount(mask) >> 2
                        : BitOperations.TrailingZeroCount(mask);
                    return Unsafe.Add(ref source, i + index) == '\\' ? i + index : -1;
                }
                i += 16;
            }
        }
        if (IntPtr.Size == 8 && BitConverter.IsLittleEndian)
        {
            const ulong High = 0x8080808080808080UL;
            const ulong Ones = 0x0101010101010101UL;
            const ulong Low7 = 0x7f7f7f7f7f7f7f7fUL;
            while (i <= length - 8)
            {
                ulong input = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, i));
                ulong expected = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref query, i));
                ulong diff = input ^ expected;
                ulong slashes = input ^ 0x5c5c5c5c5c5c5c5cUL;
                ulong stop = ((((diff & Low7) + Low7) | diff) | ((slashes - Ones) & ~slashes)) & High;
                if (stop != 0)
                {
                    int index = BitOperations.TrailingZeroCount(stop) >> 3;
                    return Unsafe.Add(ref source, i + index) == '\\' ? i + index : -1;
                }
                i += 8;
            }
            if (i < length && length >= 8)
            {
                // The prefix before i matched; an overlapping final word checks the tail.
                int start = length - 8;
                ulong input = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, start));
                ulong expected = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref query, start));
                ulong diff = input ^ expected;
                ulong slashes = input ^ 0x5c5c5c5c5c5c5c5cUL;
                ulong stop = ((((diff & Low7) + Low7) | diff) | ((slashes - Ones) & ~slashes)) & High;
                if (stop == 0)
                    return length;
                int index = start + (BitOperations.TrailingZeroCount(stop) >> 3);
                return Unsafe.Add(ref source, index) == '\\' ? index : -1;
            }
            if (i <= length - 4)
            {
                const uint High4 = 0x80808080u;
                const uint Ones4 = 0x01010101u;
                const uint Low74 = 0x7f7f7f7fu;
                uint input = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, i));
                uint expected = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref query, i));
                uint diff = input ^ expected;
                uint slashes = input ^ 0x5c5c5c5cu;
                uint stop = ((((diff & Low74) + Low74) | diff) | ((slashes - Ones4) & ~slashes)) & High4;
                if (stop != 0)
                {
                    int index = i + (BitOperations.TrailingZeroCount(stop) >> 3);
                    return Unsafe.Add(ref source, index) == '\\' ? index : -1;
                }
                i += 4;
            }
        }
#endif
        while (i < length)
        {
            byte unit = Unsafe.Add(ref source, i);
            if (unit == '\\')
                return i;
            if (unit != Unsafe.Add(ref query, i))
                return -1;
            i++;
        }
        return length;
    }

    /// <summary>Compares a literal UTF-16 run up to the first escape or mismatch.</summary>
    /// <param name="source">First remaining validated source code unit.</param>
    /// <param name="query">First remaining decoded query code unit.</param>
    /// <param name="length">The shorter remaining length in code units.</param>
    /// <returns>The matching prefix length, or minus one for a mismatch.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int MatchDocumentLiteralUtf16(ref char source, ref char query, int length)
    {
        int i = 0;
#if NET8_0_OR_GREATER
        if (IntPtr.Size == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
        {
            ref ushort input = ref Unsafe.As<char, ushort>(ref source);
            ref ushort expected = ref Unsafe.As<char, ushort>(ref query);
            var slash = Vector128.Create((ushort)'\\');
            while (i <= length - 8)
            {
                var left = Vector128.LoadUnsafe(ref input, (nuint)i);
                var right = Vector128.LoadUnsafe(ref expected, (nuint)i);
                var stops = ~Vector128.Equals(left, right) | Vector128.Equals(left, slash);
                ulong mask = AdvSimd.Arm64.IsSupported
                    ? AdvSimd.ShiftRightLogicalNarrowingLower(stops, 8).AsUInt64().ToScalar()
                    : Vector128.ExtractMostSignificantBits(stops.AsByte());
                if (mask != 0)
                {
                    int index = AdvSimd.Arm64.IsSupported
                        ? BitOperations.TrailingZeroCount(mask) >> 3
                        : BitOperations.TrailingZeroCount(mask) >> 1;
                    return Unsafe.Add(ref source, i + index) == '\\' ? i + index : -1;
                }
                i += 8;
            }
            if (BitConverter.IsLittleEndian)
            {
                const ulong High = 0x8000800080008000UL;
                const ulong Ones = 0x0001000100010001UL;
                const ulong Low7 = 0x7fff7fff7fff7fffUL;
                while (i <= length - 4)
                {
                    ulong left = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref source, i)));
                    ulong right = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref query, i)));
                    ulong diff = left ^ right;
                    ulong slashes = left ^ 0x005c005c005c005cUL;
                    ulong stop = ((((diff & Low7) + Low7) | diff) | ((slashes - Ones) & ~slashes)) & High;
                    if (stop != 0)
                    {
                        int index = BitOperations.TrailingZeroCount(stop) >> 4;
                        return Unsafe.Add(ref source, i + index) == '\\' ? i + index : -1;
                    }
                    i += 4;
                }
                if (i < length && length >= 4)
                {
                    int start = length - 4;
                    ulong left = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref source, start)));
                    ulong right = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref query, start)));
                    ulong diff = left ^ right;
                    ulong slashes = left ^ 0x005c005c005c005cUL;
                    ulong stop = ((((diff & Low7) + Low7) | diff) | ((slashes - Ones) & ~slashes)) & High;
                    if (stop == 0)
                        return length;
                    int index = start + (BitOperations.TrailingZeroCount(stop) >> 4);
                    return Unsafe.Add(ref source, index) == '\\' ? index : -1;
                }
            }
        }
#endif
        while (i < length)
        {
            char unit = Unsafe.Add(ref source, i);
            if (unit == '\\')
                return i;
            if (unit != Unsafe.Add(ref query, i))
                return -1;
            i++;
        }
        return length;
    }

    /// <summary>Compares the UTF-8 encoding of one non-ASCII escaped scalar.</summary>
    /// <param name="query">The decoded query.</param>
    /// <param name="offset">Next byte to compare.</param>
    /// <param name="scalar">The validated Unicode scalar.</param>
    /// <returns>Whether the next bytes match the entire scalar.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchDocumentScalar(ReadOnlySpan<byte> query, ref int offset, int scalar)
    {
        int remaining = query.Length - offset;
        ref byte first = ref Unsafe.Add(ref MemoryMarshal.GetReference(query), offset);
        if (scalar >= 0x10000 && BitConverter.IsLittleEndian)
        {
            if (remaining < 4)
                return false;
            uint packed = 0x808080f0u | (uint)scalar >> 18 | (((uint)scalar >> 12 & 63) << 8)
                | (((uint)scalar >> 6 & 63) << 16) | (((uint)scalar & 63) << 24);
            if (Unsafe.ReadUnaligned<uint>(ref first) != packed)
                return false;
            offset += 4;
            return true;
        }
        int count = scalar < 0x800 ? 2 : scalar < 0x10000 ? 3 : 4;
        if (remaining < count)
            return false;
        int lead = count == 2 ? 0xc0 : count == 3 ? 0xe0 : 0xf0;
        if (first != (lead | scalar >> ((count - 1) * 6)))
            return false;
        for (int i = count - 1; i > 0; i--)
        {
            if (Unsafe.Add(ref first, i) != (0x80 | (scalar & 63)))
                return false;
            scalar >>= 6;
        }
        offset += count;
        return true;
    }

    /// <summary>Decodes an already validated UTF-8 body into a caller-owned lease.</summary>
    /// <param name="source">The token without quotes.</param>
    /// <param name="scratch">A byte array at least as long as the body.</param>
    /// <returns>The initialized prefix length.</returns>
    internal static int DecodeDocumentText(ReadOnlySpan<byte> source, byte[] scratch)
    {
        var reader = new LuminPackJsonReader { Utf8StringScratch = scratch };
        return reader.UnescapeUtf8(source, DenseLiteralProbe).Length;
    }

    /// <summary>Decodes an already validated UTF-16 body into a caller-owned lease.</summary>
    /// <param name="source">The token without quotes.</param>
    /// <param name="scratch">A character array at least as long as the body.</param>
    /// <returns>The initialized prefix length.</returns>
    internal static int DecodeDocumentText(ReadOnlySpan<char> source, char[] scratch)
    {
        var reader = new LuminPackJsonReader { Utf16StringScratch = scratch };
        return reader.UnescapeUtf16(source, DenseLiteralProbe).Length;
    }
}
