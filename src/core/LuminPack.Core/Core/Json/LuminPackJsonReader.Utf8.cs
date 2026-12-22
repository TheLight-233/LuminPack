#if NET8_0_OR_GREATER
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    private const int Utf8LocalChars = 512;

    /// <summary>Whether the host can scan a complete UTF-8 block before decoding it.</summary>
    private static bool UseUtf8StringScan => Internal.Simd128.IsWasm || Unsafe.SizeOf<IntPtr>() == 8 &&
        (Sse2.IsSupported || (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian));

    /// <summary>Flags high bytes, controls, escapes and quotes in one bounded literal block.</summary>
    /// <param name="block">Sixteen bytes within the current input window.</param>
    /// <returns>All bits set for each byte that terminates plain ASCII.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Utf8AsciiStops(Vector128<byte> block) =>
        Vector128.LessThan(block.AsSByte(), Vector128.Create((sbyte)32)).AsByte() |
        Vector128.Equals(block, Vector128.Create((byte)'"')) | Vector128.Equals(block, Vector128.Create((byte)'\\'));

    /// <summary>Finds a non-literal byte in one checked ASCII block.</summary>
    /// <param name="source">At least sixteen readable bytes.</param>
    /// <returns>The stop position, or a value of at least sixteen for an all-literal block.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FirstAsciiStop(ref byte source)
    {
        var stop = Utf8AsciiStops(Vector128.LoadUnsafe(ref source));
        return AdvSimd.Arm64.IsSupported
            ? BitOperations.TrailingZeroCount(AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar()) >> 2
            : BitOperations.TrailingZeroCount(stop.ExtractMostSignificantBits());
    }

    /// <summary>Finds the first special byte while proving a literal ASCII prefix in sixteen-byte groups.</summary>
    /// <param name="source">The remaining window starting just after the opening quote.</param>
    /// <param name="ascii">Whether the complete literal prefix is ASCII.</param>
    /// <returns>The index of the first special byte, or minus one for a truncated string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindUtf8Arm64(ReadOnlySpan<byte> source, out bool ascii)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        int index = 0;
        while (index <= source.Length - 16)
        {
            // Signed comparison includes all high bytes. SHRN packs two comparison
            // results into one byte, giving each input lane four adjacent bits.
            var block = Vector128.LoadUnsafe(ref src, (nuint)index);
            var stop = Utf8AsciiStops(block);
            ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar();
            if (flags != 0)
            {
                index += BitOperations.TrailingZeroCount(flags) >> 2;
                ascii = Unsafe.Add(ref src, index) < 128;
                if (ascii)
                    return index;
                int next = source.Slice(index).IndexOfAny(NumberCharLookup.Utf8.StringSpecial);
                return next < 0 ? -1 : index + next;
            }
            index += 16;
        }
        ascii = true;
        for (; index < source.Length; index++)
        {
            byte b = Unsafe.Add(ref src, index);
            if (b == '"' || b == '\\' || b < 32)
                return index;
            ascii &= b < 128;
        }
        return -1;
    }

    /// <summary>Widens a proven ASCII run into the final, unpublished string.</summary>
    /// <param name="first">The beginning of the validated ASCII run.</param>
    /// <param name="length">The number of validated bytes.</param>
    /// <returns>A new string containing the complete run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string WidenAscii(ref byte first, int length)
    {
        if (length <= 1)
            return length == 0 ? string.Empty : char.ToString((char)first);
        string text = FastString.Allocate(length);
        ref ushort output = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in text.GetPinnableReference()));
        // Overlap the last group where necessary. Both loads and stores
        // stay inside the exact string even when its length is not aligned.
        if (length >= 16)
        {
            Utf8Runs.WidenAscii(ref first, ref output, length, validate: false);
        }
        else if (length >= 8)
        {
            var head = Vector64.LoadUnsafe(ref first);
            var tail = Vector64.LoadUnsafe(ref first, (nuint)(length - 8));
            Vector128.WidenLower(head.ToVector128Unsafe()).StoreUnsafe(ref output);
            Vector128.WidenLower(tail.ToVector128Unsafe()).StoreUnsafe(ref output, (nuint)(length - 8));
        }
        else if (length >= 4)
        {
            var pair = Vector64.Create(Unsafe.ReadUnaligned<uint>(ref first),
                Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref first, length - 4)));
            var chars = Vector128.WidenLower(pair.AsByte().ToVector128Unsafe());
            chars.GetLower().StoreUnsafe(ref output);
            chars.GetUpper().StoreUnsafe(ref output, (nuint)(length - 4));
        }
        else
        {
            output = first;
            Unsafe.Add(ref output, 1) = Unsafe.Add(ref first, 1);
            Unsafe.Add(ref output, length - 1) = Unsafe.Add(ref first, length - 1);
        }
        return text;
    }

    /// <summary>Reads a plain UTF-8 property and selects its value in a strict JSON object.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The fresh key on success.</param>
    /// <returns>False to resume ordinary tokenization at the original cursor.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadCompactProperty<TOptions>(out string key) where TOptions : struct, ILuminPackOptions
    {
        key = null!;
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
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
        int size;
        // The final candidate at index 15 must still have its colon
        // and at least one byte for selecting the next value.
        bool hasBlock = source.Length >= 18;
        if (hasBlock && (size = FirstAsciiStop(ref MemoryMarshal.GetReference(source))) < 16)
        {
            ref byte name = ref MemoryMarshal.GetReference(source);
            if (Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref name, size)) != 0x3a22)
                return false;
            key = WidenAscii(ref name, size);
        }
        else if ((size = ReadLongAsciiProperty(source, hasBlock ? 16 : 0, out key)) < 0)
            return false;
        int end = index + size + 3;
        if (Buffer[end] == ' ')
            end++;
        CompleteValue();
        GrammarState = JsonStateValue;
        return SelectPropertyValue<TOptions>(end);
    }

    /// <summary>Checks longer property names and names near the end of the input.</summary>
    /// <param name="source">Bytes following the opening quote.</param>
    /// <param name="checkedBytes">The literal ASCII prefix already checked by the caller.</param>
    /// <param name="key">The widened name if the closing quote, colon and value window match.</param>
    /// <returns>The name length in bytes, or minus one for a miss.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadLongAsciiProperty(ReadOnlySpan<byte> source, int checkedBytes, out string key)
    {
        key = null!;
        ReadOnlySpan<byte> tail = source.Slice(checkedBytes);
        int length = FindUtf8StringSpecial(tail, out bool ascii);
        if (length < 0 || length > tail.Length - 3 || tail[length] != '"' || tail[length + 1] != ':' ||
            (!ascii && !System.Text.Ascii.IsValid(tail.Slice(0, length))))
            return -1;
        int size = checkedBytes + length;
        key = WidenAscii(ref MemoryMarshal.GetReference(source), size);
        return size;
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
#if NET9_0_OR_GREATER
        // Two candidate leads four scalars apart are only a width hint.
        // LD3 validates all bytes, including the skipped units, before publication.
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && source.Length >= 48 &&
            (source[0] & 0xf0) == 0xe0 && (source[12] & 0xf0) == 0xe0 &&
            TryReadTripleStringArm64(source, out int size) is { } literal)
        {
            AdvanceFromPosition(start, size);
            return literal;
        }
#endif
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && source.Length >= 16 &&
            Vector128.GreaterThanAny(Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(source)), Vector128.Create((byte)0xdf)) &&
            TryReadMixedArm64(source, out int taken) is { } mixed)
        {
            AdvanceFromPosition(start, taken);
            return mixed;
        }
        int special = FindUtf8StringSpecial(source, out bool ascii);
        if (special < 0)
            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
        if (source[special] == '"')
        {
            var bytes = source.Slice(0, special);
            string item;
            // The sentinel scan proves every byte is ASCII before this widening operation.
            if (ascii && special >= 4)
                item = WidenAscii(ref MemoryMarshal.GetReference(bytes), special);
            else if (!ascii && (special <= Utf8LocalChars || (special <= 3 * Utf8LocalChars && (bytes[0] & 0xf0) == 0xe0)))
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
        if (special < 512 && BitConverter.IsLittleEndian && ((Ssse3.IsSupported && Popcnt.IsSupported) || AdvSimd.Arm64.IsSupported || Internal.Simd128.IsWasm) &&
            TryReadFreshEscapes<TOptions>(source, special) is { } text)
            return text;
        return CreateUtf8String(ReadStringUtf8Escaped<TOptions>(start, start + special, true));
    }

#if NET9_0_OR_GREATER
    /// <summary>Finds the end of a three-byte run while validating and decoding the same bytes.</summary>
    /// <param name="source">At least 48 bytes following the opening quote.</param>
    /// <param name="size">The consumed byte count including the closing quote on success.</param>
    /// <returns>The decoded literal or null to resume normal scanning at the original position.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? TryReadTripleStringArm64(ReadOnlySpan<byte> source, out int size)
    {
        size = 0;
        Span<char> chars = stackalloc char[Utf8LocalChars];
        int count = Utf8Runs.DecodeTriplesArm64(source, chars);
        int index = count * 3;
        while (index < source.Length)
        {
            byte next = source[index++];
            if (next == '"')
            {
                size = index;
                return count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
            }
            if ((uint)(next - 32) > 95 || next == '\\' || count == chars.Length)
                break;
            chars[count++] = (char)next;
        }
        return null;
    }
#endif

    /// <summary>Decodes and validates a short bounded token with one UTF-8 pass.</summary>
    /// <param name="bytes">At most 512 bytes, or up to 1536 starting with a three-byte lead.</param>
    /// <returns>The validated string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string DecodeStrictUtf8(ReadOnlySpan<byte> bytes)
    {
        Span<char> chars = stackalloc char[Utf8LocalChars];
        int count = Internal.Simd128.CanShuffle && bytes.Length >= 24 && (bytes[0] & 0xf0) == 0xe0
            ? Utf8Runs.DecodeTriples(bytes, chars) : 0;
        int consumed = count * 3;
        // Each complete triple saves two slots. Before attempting full pair stores,
        // prove that even an entirely ASCII suffix fits in the remaining space.
        if (bytes.Length - consumed > chars.Length - count)
        {
            LuminPackJsonPolicy.ValidateUtf8(bytes.Slice(consumed));
            return CreateUtf8String(bytes);
        }
        if (AdvSimd.Arm64.IsSupported && bytes.Length - consumed >= 16 && bytes[consumed] < 0xe0)
            Utf8Runs.DecodeShortWidthsArm64(bytes, chars, ref consumed, ref count);
        if (consumed != bytes.Length)
        {
            if (StringSerializer.DecodeUtf8(bytes.Slice(consumed), chars.Slice(count), out _, out int tail, replaceInvalidSequences: false) != OperationStatus.Done)
                LuminPackExceptionHelper.ThrowFormatException("Invalid UTF-8 in JSON string");
            count += tail;
        }
        return count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
    }
}
#endif
