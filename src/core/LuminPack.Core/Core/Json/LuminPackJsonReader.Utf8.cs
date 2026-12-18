#if NET8_0_OR_GREATER
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads a plain UTF-8 property and selects its value in a strict JSON object.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The fresh key on success.</param>
    /// <returns>False to resume ordinary tokenization at the original cursor.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadCompactProperty<TOptions>(out string key) where TOptions : struct, ILuminPackOptions
    {
        key = null!;
        if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            !IsBuiltInStrictJson<TOptions>() || default(TOptions).JsonByteCount(1) != 1 || Depth <= 0 || !IsCurrentContainerObject())
            return false;
        // Follow the key-to-colon transition of yyjson's read_root_minify.
        // A miss must leave the separator for the normal grammar reader.
        int index = Position;
        if ((uint)index >= (uint)Buffer.Length)
            return false;
        if (GrammarState == JsonStateAfterValue)
        {
            if (Buffer[index++] != ',')
                return false;
        }
        else if (GrammarState != JsonStateNameOrEnd)
            return false;
        if (index < Buffer.Length && Buffer[index] <= 0x20)
            index = SkipUtf8Indentation(Buffer, index);
        if (index == Buffer.Length || Buffer[index] != '"')
            return false;

        var source = Buffer.Slice(index + 1);
        int size = FindUtf8StringSpecial(source, out bool ascii);
        if (size < 0 || size > source.Length - 3 || source[size] != '"' || source[size + 1] != ':' ||
            (!ascii && !System.Text.Ascii.IsValid(source.Slice(0, size))))
            return false;
        // The sentinel proves ASCII only when the quote is in its first block.
        key = (uint)(size - 4) <= 12
            ? StringSerializer.ReadShortAsciiString(ref MemoryMarshal.GetReference(source), size)!
            : CreateUtf8String(source.Slice(0, size));
        int end = index + size + 3;
        if (Buffer[end] == ' ')
            end++;
        CompleteValue();
        GrammarState = JsonStateValue;
        return SelectPropertyValue<TOptions>(end);
    }

    /// <summary>Reads a fresh strict string while the scanner still knows which bytes are ASCII.</summary>
    /// <typeparam name="TOptions">The checked built-in UTF-8 profile.</typeparam>
    /// <returns>The newly decoded value.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string ReadFreshUtf8<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        Advance(1);
        int start = Position;
        var source = Buffer.Slice(start);
        int special = FindUtf8StringSpecial(source, out bool ascii);
        if (special < 0)
            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
        if (source[special] == '"')
        {
            var bytes = source.Slice(0, special);
            string item;
            // The sentinel scan proves every byte is ASCII before this widening operation.
            if (ascii && (uint)(special - 8) <= 8)
                item = StringSerializer.ReadShortAsciiString(ref MemoryMarshal.GetReference(bytes), special)!;
            else if (!ascii && special <= 512)
                item = DecodeStrictUtf8(bytes);
            else
            {
                if (!ascii)
                    default(TOptions).ValidateJsonUtf8(bytes);
                item = CreateUtf8String(bytes);
            }
            AdvanceFromPosition(start, special + 1);
            return item;
        }
        if (source[special] < 0x20)
            LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
        if (special < 512 && BitConverter.IsLittleEndian && Ssse3.IsSupported && Popcnt.IsSupported &&
            TryReadFreshEscapes<TOptions>(source, special) is { } text)
            return text;
        return CreateUtf8String(ReadStringUtf8Escaped<TOptions>(start, start + special, true));
    }

    /// <summary>Decodes and validates a short bounded token with one UTF-8 pass.</summary>
    /// <param name="bytes">The complete token, at most 512 bytes.</param>
    /// <returns>The validated string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string DecodeStrictUtf8(ReadOnlySpan<byte> bytes)
    {
        Span<char> chars = stackalloc char[512];
        int count = Ssse3.IsSupported && bytes.Length >= 24 && (bytes[0] & 0xf0) == 0xe0
            ? DecodeUtf8Triples(bytes, chars) : 0;
        if (StringSerializer.DecodeUtf8(bytes.Slice(count * 3), chars.Slice(count), out _, out int tail, replaceInvalidSequences: false) != OperationStatus.Done)
            LuminPackExceptionHelper.ThrowFormatException("Invalid UTF-8 in JSON string");
        count += tail;
        return count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
    }

    /// <summary>Validates and decodes eight consecutive three-byte UTF-8 sequences.</summary>
    /// <param name="source">A complete string token.</param>
    /// <param name="chars">One available UTF-16 code unit per input byte.</param>
    /// <returns>The number of UTF-16 code units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int DecodeUtf8Triples(ReadOnlySpan<byte> source, Span<char> chars)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        int position = 0;
        int written = 0;
        const byte X = 0x80; // A shuffle lane that contributes zero.
        // As in yyjson's read_str_opt, stay in one sequence width until the first miss.
        // The two overlapping loads cover exactly 24 bytes. Put one leading byte and a pair of
        // continuations in each word, then combine their 4, 6 and 6 payload bits.
        while (position <= source.Length - 24)
        {
            var a = Vector128.LoadUnsafe(ref src, (nuint)position);
            var b = Vector128.LoadUnsafe(ref src, (nuint)position + 8);
            var lead = Ssse3.Shuffle(a, Vector128.Create((byte)0, X, 3, X, 6, X, 9, X, X, X, X, X, X, X, X, X)) |
                Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 4, X, 7, X, 10, X, 13, X));
            var tail = Ssse3.Shuffle(a, Vector128.Create((byte)1, 2, 4, 5, 7, 8, 10, 11, X, X, X, X, X, X, X, X)) |
                Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 5, 6, 8, 9, 11, 12, 14, 15));
            var values = (lead.AsUInt16() << 12) | Ssse3.MultiplyAddAdjacent(tail & Vector128.Create((byte)0x3f),
                Vector128.Create((ushort)0x0140).AsSByte()).AsUInt16();
            var tag = values & Vector128.Create((ushort)0xf800);
            // Require 1110xxxx 10xxxxxx 10xxxxxx, rejecting overlong values and UTF-16 surrogates.
            var invalid = ((lead.AsUInt16() & Vector128.Create((ushort)0xf0)) ^ Vector128.Create((ushort)0xe0)) |
                ((tail.AsUInt16() & Vector128.Create((ushort)0xc0c0)) ^ Vector128.Create((ushort)0x8080)) |
                Vector128.Equals(tag, Vector128<ushort>.Zero) | Vector128.Equals(tag, Vector128.Create((ushort)0xd800));
            if (invalid != Vector128<ushort>.Zero)
                break;
            values.StoreUnsafe(ref dst, (nuint)written);
            written += 8;
            position += 24;
        }
        return written;
    }
}
#endif
