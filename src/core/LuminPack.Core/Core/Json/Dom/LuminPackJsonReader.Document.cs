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

    /// <summary>Scans a UTF-8 name or value using the reader's bounded literal and escape kernels.</summary>
    /// <param name="tail">The source after the opening quote.</param>
    /// <returns>The length including both quotes, negated for an escaped token.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int DocumentStringSize(ReadOnlySpan<byte> tail)
    {
        ref byte first = ref MemoryMarshal.GetReference(tail);
#if NET8_0_OR_GREATER
        bool ascii = false;
        int stop = UseUtf8StringScan ? FindUtf8StringSpecial(tail, out ascii) : tail.IndexOfAny(NumberCharLookup.Utf8.StringSpecial);
#else
        bool ascii = true;
        int stop = 0;
        while (stop < tail.Length && Unsafe.Add(ref first, stop) >= 32 && Unsafe.Add(ref first, stop) is not ((byte)'"' or (byte)'\\'))
        {
            ascii &= Unsafe.Add(ref first, stop) < 128;
            stop++;
        }
#endif
        if ((uint)stop >= (uint)tail.Length)
            ThrowMalformedJson("Unterminated JSON string");
        if (Unsafe.Add(ref first, stop) == '"')
        {
            if (!ascii)
                LuminPackJsonPolicy.ValidateUtf8(tail.Slice(0, stop));
            return stop + 2;
        }
        if (Unsafe.Add(ref first, stop) != '\\')
            ThrowMalformedJson("Unescaped control character in JSON string");
        return EscapedDocumentStringSize(tail, stop);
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
    /// <returns>The negated length including the quotes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EscapedDocumentStringSize<T>(ReadOnlySpan<T> tail, int stop) where T : unmanaged
    {
        ref T source = ref MemoryMarshal.GetReference(tail);
        int scan = stop;
        while (scan < tail.Length)
        {
            int unit = LuminJsonDocument.Unit(ref source, scan++);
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
                else if (escape is not ('"' or '\\' or '/' or 'b' or 'f' or 'n' or 'r' or 't'))
                    ThrowMalformedJson("Invalid JSON escape sequence");
                stop = scan;
            }
            else if (unit == '"')
            {
                var raw = tail.Slice(0, scan - 1);
                if (typeof(T) == typeof(byte))
                    LuminPackJsonPolicy.ValidateUtf8(MemoryMarshal.AsBytes(raw));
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
