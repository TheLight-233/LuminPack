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
    private static bool UseUtf8StringScan => IntPtr.Size == 8 &&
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
            int last = length - 16;
            int start = 0;
            while (true)
            {
                var block = Vector128.LoadUnsafe(ref first, (nuint)start);
                Vector128.WidenLower(block).StoreUnsafe(ref output, (nuint)start);
                Vector128.WidenUpper(block).StoreUnsafe(ref output, (nuint)start + 8);
                if (start == last)
                    break;
                start = Math.Min(start + 16, last);
            }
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
        if (special < 512 && BitConverter.IsLittleEndian && ((Ssse3.IsSupported && Popcnt.IsSupported) || AdvSimd.Arm64.IsSupported) &&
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
    private static unsafe string? TryReadTripleStringArm64(ReadOnlySpan<byte> source, out int size)
    {
        size = 0;
        Span<char> chars = stackalloc char[Utf8LocalChars];
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        int count = 0;
        fixed (byte* input = source)
        {
            do
            {
                // LD3 separates sixteen sequences. Any quote, escape or ASCII byte
                // interrupts a triple, even if it occurs in a continuation lane.
                var (lead, middle, end) = AdvSimd.Arm64.Load3xVector128AndUnzip(input + count * 3);
                var high = (lead << 4) | ((middle >> 2) & Vector128.Create((byte)15));
                var low = (middle << 6) | (end & Vector128.Create((byte)63));
                var tag = high & Vector128.Create((byte)0xf8);
                var invalid = ((lead & Vector128.Create((byte)0xf0)) ^ Vector128.Create((byte)0xe0)) |
                    (((middle ^ Vector128.Create((byte)0x80)) | (end ^ Vector128.Create((byte)0x80))) & Vector128.Create((byte)0xc0)) |
                    Vector128.Equals(tag, Vector128<byte>.Zero) | Vector128.Equals(tag, Vector128.Create((byte)0xd8));
                AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)count);
                AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)count + 8);
                // Normalize to full lanes before narrowing. Only the validated prefix
                // can escape the private buffer, even when another token shares this load.
                var stop = ~Vector128.Equals(invalid, Vector128<byte>.Zero);
                ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar();
                if (flags != 0)
                {
                    count += BitOperations.TrailingZeroCount(flags) >> 2;
                    break;
                }
                count += 16;
            } while (count <= chars.Length - 16 && count * 3 <= source.Length - 48);
        }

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
        int count = (Ssse3.IsSupported || AdvSimd.Arm64.IsSupported) && bytes.Length >= 24 && (bytes[0] & 0xf0) == 0xe0
            ? DecodeUtf8Triples(bytes, chars) : 0;
        int consumed = count * 3;
        // Each complete triple saves two slots. Before attempting full pair stores,
        // prove that even an entirely ASCII suffix fits in the remaining space.
        if (bytes.Length - consumed > chars.Length - count)
        {
            LuminPackJsonPolicy.ValidateUtf8(bytes.Slice(consumed));
            return CreateUtf8String(bytes);
        }
        if (AdvSimd.Arm64.IsSupported && bytes.Length - consumed >= 16 && bytes[consumed] < 0xe0)
            DecodeUtf8Pairs(bytes, chars, ref consumed, ref count);
        if (consumed != bytes.Length)
        {
            if (StringSerializer.DecodeUtf8(bytes.Slice(consumed), chars.Slice(count), out _, out int tail, replaceInvalidSequences: false) != OperationStatus.Done)
                LuminPackExceptionHelper.ThrowFormatException("Invalid UTF-8 in JSON string");
            count += tail;
        }
        return count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
    }

    /// <summary>Extracts one bit per all-zero or all-one comparison lane.</summary>
    /// <param name="flags">The sixteen comparison results.</param>
    /// <returns>The sixteen-bit mask in source order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Utf8LaneMask(Vector128<byte> flags)
    {
        if (!AdvSimd.Arm64.IsSupported)
            return flags.ExtractMostSignificantBits();
        // Sum the selected powers of two independently in each eight-byte half.
        var bits = flags & Vector128.Create(0x8040201008040201UL).AsByte();
        var pairs = AdvSimd.Arm64.AddPairwise(bits, bits);
        var fours = AdvSimd.Arm64.AddPairwise(pairs, pairs);
        return AdvSimd.Arm64.AddPairwise(fours, fours).AsUInt16().ToScalar();
    }

    /// <summary>Decodes mixed one- and two-byte sequences using the short escape compaction masks.</summary>
    /// <param name="source">A complete token.</param>
    /// <param name="chars">Private space with room for one UTF-16 unit per remaining byte.</param>
    /// <param name="read">The first unread byte.</param>
    /// <param name="written">The number of complete UTF-16 units.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void DecodeUtf8Pairs(ReadOnlySpan<byte> source, Span<char> chars, ref int read, ref int written)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Utf8EscapeTables.Retained);
        while (read <= source.Length - 16 && written <= chars.Length - 16)
        {
            var bytes = Vector128.LoadUnsafe(ref src, (nuint)read);
            var leaders = Vector128.GreaterThanOrEqual(bytes, Vector128.Create((byte)0xc0));
            var trails = Vector128.Equals(bytes & Vector128.Create((byte)0xc0), Vector128.Create((byte)0x80));
            // Only C2..DF may lead a pair. A continuation must follow exactly one lead.
            var invalid = Vector128.GreaterThan(bytes, Vector128.Create((byte)0xdf)) |
                Vector128.Equals(bytes & Vector128.Create((byte)0xfe), Vector128.Create((byte)0xc0));
            var expected = AdvSimd.ExtractVector128(Vector128<byte>.Zero, leaders, 15);
            if ((invalid | (expected ^ trails)) != Vector128<byte>.Zero)
                break;

            var previous = AdvSimd.ExtractVector128(Vector128<byte>.Zero, bytes, 15);
            var low = Vector128.ConditionalSelect(trails, (bytes & Vector128.Create((byte)63)) | (previous << 6), bytes);
            var high = (previous >> 2) & trails & Vector128.Create((byte)7);
            uint mask = Utf8LaneMask(leaders);
            var order = Vector128.Create(Unsafe.Add(ref table, mask & 255), Unsafe.Add(ref table, mask >> 8) | 0x0808080808080808UL);
            low = AdvSimd.Arm64.VectorTableLookup(low, order.AsByte());
            high = AdvSimd.Arm64.VectorTableLookup(high, order.AsByte());
            // The remaining output fits one unit per byte, including padding in both stores.
            // Sum the -1 flags directly. Retry a lead in lane 15 with its continuation.
            int left = AdvSimd.Arm64.AddAcross(leaders.GetLower().AsSByte()).ToScalar();
            int total = AdvSimd.Arm64.AddAcross(leaders.AsSByte()).ToScalar();
            AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)written);
            AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)(written + 8 + left));
            written += 16 + total;
            read += 16 + leaders.AsSByte().GetElement(15);
        }
    }

    /// <summary>Validates and decodes eight consecutive three-byte UTF-8 sequences.</summary>
    /// <param name="source">A complete string token.</param>
    /// <param name="chars">One available UTF-16 code unit per complete three-byte sequence.</param>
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
        while (position <= source.Length - 24 && written <= chars.Length - 8)
        {
            var a = Vector128.LoadUnsafe(ref src, (nuint)position);
            var b = Vector128.LoadUnsafe(ref src, (nuint)position + 8);
            Vector128<byte> lead;
            Vector128<byte> tail;
            Vector128<ushort> payload;
            if (AdvSimd.Arm64.IsSupported)
            {
                // TBL can address both registers at once. The second register starts at byte eight.
                lead = AdvSimd.Arm64.VectorTableLookup((a, b),
                    Vector128.Create((byte)0, X, 3, X, 6, X, 9, X, 20, X, 23, X, 26, X, 29, X));
                tail = AdvSimd.Arm64.VectorTableLookup((a, b),
                    Vector128.Create((byte)1, 2, 4, 5, 7, 8, 10, 11, 21, 22, 24, 25, 27, 28, 30, 31));
                var pair = tail.AsUInt16() & Vector128.Create((ushort)0x3f3f);
                payload = ((pair << 6) & Vector128.Create((ushort)0x0fc0)) | (pair >> 8);
            }
            else
            {
                lead = Ssse3.Shuffle(a, Vector128.Create((byte)0, X, 3, X, 6, X, 9, X, X, X, X, X, X, X, X, X)) |
                    Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 4, X, 7, X, 10, X, 13, X));
                tail = Ssse3.Shuffle(a, Vector128.Create((byte)1, 2, 4, 5, 7, 8, 10, 11, X, X, X, X, X, X, X, X)) |
                    Ssse3.Shuffle(b, Vector128.Create(X, X, X, X, X, X, X, X, 5, 6, 8, 9, 11, 12, 14, 15));
                payload = Ssse3.MultiplyAddAdjacent(tail & Vector128.Create((byte)0x3f),
                    Vector128.Create((ushort)0x0140).AsSByte()).AsUInt16();
            }
            var values = (lead.AsUInt16() << 12) | payload;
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
