#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads consecutive strings into uninitialized array staging slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">Unused slots in the current lease.</param>
    /// <returns>The completed prefix length, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadFreshStringRun<TOptions>(scoped Span<string> items) where TOptions : struct, ILuminPackOptions =>
        ReadFreshStringRunCore<TOptions>(items, null);

    /// <summary>Appends consecutive strings after all reusable list slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The active list destination.</param>
    /// <returns>The number appended, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadFreshStringRun<TOptions>(List<string> items) where TOptions : struct, ILuminPackOptions =>
        ReadFreshStringRunCore<TOptions>(default, items);

    /// <summary>Combines string scanning with the adjacent comma and opening quote check.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The available staging span when reading an array.</param>
    /// <param name="append">The list to extend instead of filling a span.</param>
    /// <returns>How many complete strings were consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ReadFreshStringRunCore<TOptions>(scoped Span<string> items, List<string>? append)
        where TOptions : struct, ILuminPackOptions
    {
        if (CanUseUtf16Runs<TOptions>())
            return ReadUtf16Run<TOptions>(items, append, -1);
        if (!IsBuiltInStrictJson<TOptions>() && CanUseUtf8Runs<TOptions>())
            return ReadUtf8Run<TOptions>(items, append, -1);
        if (!UseUtf8StringScan || !BitConverter.IsLittleEndian || !IsBuiltInStrictJson<TOptions>() ||
            default(TOptions).JsonByteCount(1) != 1 || CurrentTokenType != JsonTokenType.String ||
            GrammarState != JsonStateAfterValue || Depth <= 0 || IsCurrentContainerObject() || (append == null && items.IsEmpty))
            return 0;
        long remaining = Remaining;
        if (remaining < 17 || remaining > Buffer.Length || Current != '"')
            return 0;

        ref byte input = ref Current;
        int offset = 1;
        int consumed = 0;
        int count = 0;
        do
        {
            // Stay in the literal scan across vector boundaries. A high byte or
            // escape selects the full strict decoder at the verified opening quote.
            ref byte content = ref Unsafe.Add(ref input, offset);
            int length = 0;
            while (true)
            {
                var stop = Utf8AsciiStops(Vector128.LoadUnsafe(ref content, (nuint)length));
                if (AdvSimd.Arm64.IsSupported)
                {
                    ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar();
                    if (flags != 0)
                    {
                        length += BitOperations.TrailingZeroCount(flags) >> 2;
                        break;
                    }
                }
                else
                {
                    uint flags = stop.ExtractMostSignificantBits();
                    if (flags != 0)
                    {
                        length += BitOperations.TrailingZeroCount(flags);
                        break;
                    }
                }
                length += 16;
                if (remaining - offset - length < 16)
                {
                    length = 0;
                    break;
                }
            }
            string value;
            if (Unsafe.Add(ref content, length) == '"')
            {
                value = WidenAscii(ref content, length);
                consumed = offset + length + 1;
            }
            else
            {
                Advance(offset - 1);
                int start = Position + 1;
                value = ReadFreshUtf8<TOptions>();
                length = Position - start - 1;
                input = ref Current;
                remaining = Remaining;
                consumed = 0;
                if ((uint)(length - 32) <= 1024 - 32 && remaining >= 18 &&
                    (append != null || count < items.Length - 1) &&
                    Unsafe.ReadUnaligned<ushort>(ref input) == 0x222c &&
                    Vector128.LoadUnsafe(ref content) == Vector128.LoadUnsafe(ref input, 2))
                {
                    if (append == null)
                        items[count] = value;
                    else
                        append.Add(value);
                    count = ReadSharedStringPrefix(items, append, count + 1, value, length);
                    break;
                }
            }
            if (append == null)
                items[count] = value;
            else
                append.Add(value);
            count++;
            if ((append == null && count == items.Length) || remaining - consumed < 18)
                break;
            ushort next = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, consumed));
            if (next != 0x222C)
            {
                if (next != 0x6E2C)
                    break;
                ConsumeUtf8Nulls(ref input, (int)remaining, ref consumed, items, append, -1, ref count);
                if ((append == null && count == items.Length) || remaining - consumed < 18 ||
                    Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, consumed)) != 0x222C)
                    break;
            }
            // Probe two more boundaries occasionally. The repeated width only
            // predicts where to check, including after an escaped or UTF-8 value.
            if ((count & 7) == 1 && (uint)(length - 1) <= 31 && remaining - consumed >= 2 * length + 8 &&
                (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref input, consumed + length + 1)) >> 8) == 0x222c22 &&
                (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref input, consumed + length * 2 + 4)) >> 8) == 0x222c22)
            {
                count = ReadShortAsciiRun(ref input, (int)remaining, ref consumed, length, items, append, count);
                break;
            }
            offset = consumed + 2;
        } while (true);
        if (consumed != 0)
            Advance(consumed);
        CompleteValue();
        return count;
    }

    /// <summary>Validates equal-width ASCII strings together before allocating their storage.</summary>
    /// <param name="input">The beginning of the checked window.</param>
    /// <param name="remaining">The size of the window.</param>
    /// <param name="consumed">On entry and exit, the offset of the next unread comma.</param>
    /// <param name="length">The predicted body width, from one through 32 bytes.</param>
    /// <param name="items">The private staging array slots.</param>
    /// <param name="append">The list to append to, if any.</param>
    /// <param name="count">The number of slots already filled.</param>
    /// <returns>The updated number of filled slots.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int ReadShortAsciiRun(ref byte input, int remaining, ref int consumed, int length,
        scoped Span<string> items, List<string>? append, int count)
    {
        int offset = consumed + 2;
        int stride = length + 3;
        // The caller already checked the first comma and opening quote.
        // Every step must fit both the vector and the three delimiter bytes.
        int limit = remaining - Math.Max(16, stride);
        int capacity = append == null ? items.Length - count : int.MaxValue;
        var mask = Vector128.LessThan(Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15),
            Vector128.Create((byte)length));
        int end = offset;
        while (end <= limit && capacity > 0)
        {
            ref byte next = ref Unsafe.Add(ref input, end);
            var stops = Utf8AsciiStops(Vector128.LoadUnsafe(ref next)) & mask;
            if (length > 16)
                stops |= Utf8AsciiStops(Vector128.LoadUnsafe(ref next, (nuint)(length - 16)));
            // Load from the last body byte and discard it. Require a closing
            // quote, comma and opening quote at the predicted positions.
            if ((Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref next, length - 1)) >> 8) != 0x222c22 ||
                stops != Vector128<byte>.Zero)
                break;
            end += stride;
            capacity--;
        }
        while (offset < end)
        {
            string value = WidenAscii(ref Unsafe.Add(ref input, offset), length);
            if (append == null)
                items[count] = value;
            else
                append.Add(value);
            count++;
            offset += stride;
        }
        consumed = offset - 2;
        return count;
    }

    /// <summary>Copies a verified decoded prefix and widens each new literal ASCII suffix.</summary>
    /// <param name="items">Private staging slots, or an empty span for a list.</param>
    /// <param name="append">The list to append to, when applicable.</param>
    /// <param name="count">The first unused slot.</param>
    /// <param name="seed">The immediately preceding strict string.</param>
    /// <param name="length">Its verified token body size in bytes.</param>
    /// <returns>The new count after checking matching tokens.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadSharedStringPrefix(scoped Span<string> items, List<string>? append, int count, string seed, int length)
    {
        var previous = Buffer.Slice(Position - length - 1, length);
        var remaining = Buffer.Slice(Position);
        int shared = previous.CommonPrefixLength(remaining.Slice(2));
        // Keep a few trailing ASCII letters and digits with the changing suffix.
        // Adjacent identifiers often first differ near the end of a longer run.
        int endLimit = Math.Max(32, Math.Max(shared - 4, length - 15));
        while (shared > endLimit && char.IsAsciiLetterOrDigit((char)previous[shared - 1]) && previous[shared - 2] != '\\')
            shared--;
        // A short literal suffix has exactly one UTF-16 unit per byte. Prove
        // that the seed and every subsequent suffix start on a scalar boundary.
        if (shared < 32 || length - shared > 15 ||
            !System.Text.Ascii.IsValid(previous.Slice(shared)) || previous.Slice(shared).Contains((byte)'\\'))
            return count;
        var prefix = previous.Slice(0, shared);
        int chars = seed.Length - (length - shared);
        if (chars < 1)
            return count;
        var scratch = Utf8StringScratch;
        if (scratch != null && Buffer.Overlaps(scratch))
            return count;
        if (prefix.Contains((byte)'\\'))
        {
            // A shared simple escape has an ASCII result. Reject a partial
            // escape and leave Unicode escapes and growing scratch to Read.
            if (scratch == null || !System.Text.Ascii.IsValid(prefix) || prefix.IndexOf("\\u"u8) >= 0)
                return count;
            int end = shared;
            while (end > 0 && prefix[end - 1] == '\\')
                end--;
            if (((shared - end) & 1) != 0)
                return count;
        }
        else
            scratch = null;
        // The seed was decoded by the strict reader. A full byte comparison
        // proves the same prefix for this slot, including any simple escapes.
        int consumed = 0;
        while (remaining.Length - consumed >= shared + 18)
        {
            ref byte separator = ref Unsafe.Add(ref MemoryMarshal.GetReference(remaining), consumed);
            if (Unsafe.ReadUnaligned<ushort>(ref separator) != 0x222c ||
                !JsonLiteralBytes.EqualPrefix(ref MemoryMarshal.GetReference(prefix), ref Unsafe.Add(ref separator, 2), shared))
                break;
            ref byte suffix = ref Unsafe.Add(ref separator, shared + 2);
            int tail = FirstAsciiStop(ref suffix);
            if (tail >= 16 || Unsafe.Add(ref suffix, tail) != '"')
                break;
            // Preserve the scalar scratch growth and its decoded contents.
            if (scratch != null && scratch.Length - shared < tail)
                break;
            string text = FastString.Allocate(chars + tail);
            ref char dst = ref Unsafe.AsRef(in text.GetPinnableReference());
            ref char src = ref Unsafe.AsRef(in seed.GetPinnableReference());
            JsonLiteralBytes.Copy(ref Unsafe.As<char, byte>(ref src), ref Unsafe.As<char, byte>(ref dst), chars * 2);
            if (scratch == null)
            {
                for (int i = 0; i < tail; i++)
                    Unsafe.Add(ref dst, chars + i) = (char)Unsafe.Add(ref suffix, i);
            }
            else
            {
                for (int i = 0; i < tail; i++)
                {
                    byte next = Unsafe.Add(ref suffix, i);
                    scratch[chars + i] = next;
                    Unsafe.Add(ref dst, chars + i) = (char)next;
                }
            }
            if (append == null)
                items[count] = text;
            else
                append.Add(text);
            count++;
            consumed += shared + tail + 3;
            if (append == null && count == items.Length)
                break;
        }
        if (consumed != 0)
            Advance(consumed);
        return count;
    }

    /// <summary>Reads adjacent strings into initialized slots, retaining each equal string reference.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The remaining initialized slots of the current array.</param>
    /// <returns>The completed prefix length, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadExistingStringRun<TOptions>(scoped Span<string> items) where TOptions : struct, ILuminPackOptions =>
        CanUseUtf16Runs<TOptions>() ? ReadUtf16Run<TOptions>(items, null, 0) :
        CanUseUtf8Runs<TOptions>() ? ReadUtf8Run<TOptions>(items, null, 0) : 0;

    /// <summary>Replaces a list prefix with the same indexer updates as individual reads.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The list with reusable strings.</param>
    /// <param name="index">The first existing slot to replace.</param>
    /// <returns>The number replaced, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadExistingStringRun<TOptions>(List<string> items, int index) where TOptions : struct, ILuminPackOptions
    {
        if (CurrentTokenType != JsonTokenType.String || items is null || (uint)index >= (uint)items.Count)
            return 0;
        if (CanUseUtf16Runs<TOptions>())
            return ReadUtf16Run<TOptions>(CollectionsMarshal.AsSpan(items).Slice(index), items, index);
        return CanUseUtf8Runs<TOptions>() ? ReadUtf8Run<TOptions>(CollectionsMarshal.AsSpan(items).Slice(index), items, index) : 0;
    }

    /// <summary>Consumes one compact array literal before the destination performs its normal insertion.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="literal">The verified content, excluding the quotes, valid until the next reader operation.</param>
    /// <returns>False without consuming a separator or token when the scalar reader is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadNextStringLiteral<TOptions>(out ReadOnlySpan<char> literal) where TOptions : struct, ILuminPackOptions
    {
        literal = default;
        if (!CanSelectArrayLiteral<TOptions>())
            return false;
        bool first = CurrentTokenType == JsonTokenType.ArrayStart;
        int offset = first ? 1 : 2;
        long remaining = Remaining;
        if (remaining < (offset + 1) * sizeof(char) || remaining > Buffer.Length ||
            (first ? Unsafe.ReadUnaligned<ushort>(ref Current) != '"' : Unsafe.ReadUnaligned<uint>(ref Current) != 0x0022002Cu))
            return false;

        ref char start = ref Unsafe.Add(ref Unsafe.As<byte, char>(ref Current), offset);
        int length = LuminPackJsonStringScan.Utf16Stop(ref start, (int)(remaining >> 1) - offset);
        if (length < 0 || Unsafe.Add(ref start, length) != '"')
            return false;
        literal = MemoryMarshal.CreateReadOnlySpan(ref start, length);
        Advance((offset + length + 1) * sizeof(char));
        if (IsBuiltInStrictJson<TOptions>())
            GrammarState = JsonStateAfterValue;
        CompleteValue();
        return true;
    }

    /// <summary>Checks the array context before probing an opening quote or a comma and quote.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="includeUtf8">Whether the caller also implements a checked UTF-8 probe.</param>
    /// <returns>Whether a complete adjacent literal may be selected without a grammar transition.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CanSelectArrayLiteral<TOptions>(bool includeUtf8 = false) where TOptions : struct, ILuminPackOptions
    {
        if (!CanUseUtf16Runs<TOptions>() && !(includeUtf8 && CanUseUtf8Runs<TOptions>()))
            return false;
        if (CurrentTokenType is not (JsonTokenType.ArrayStart or JsonTokenType.None) || Depth <= 0 || IsCurrentContainerObject())
            return false;
        return !IsBuiltInStrictJson<TOptions>() ||
            GrammarState == (CurrentTokenType == JsonTokenType.ArrayStart ? JsonStateValueOrEnd : JsonStateAfterValue);
    }

    /// <summary>Restricts native string runs to known codecs with no observable profile calls.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <returns>Whether the reader can validate a UTF-16 run directly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanUseUtf16Runs<TOptions>() where TOptions : struct, ILuminPackOptions =>
        Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian &&
        (CanStageCollection<TOptions>(includeTokens: true) || IsBuiltInStrictJson<TOptions>()) &&
        default(TOptions).JsonByteCount(1) == sizeof(char);

    /// <summary>Consumes adjacent quoted literals and leaves the first unmatched separator for the grammar reader.</summary>
    /// <typeparam name="TOptions">The admitted UTF-16 profile.</typeparam>
    /// <param name="items">The bounded destination slots, or an empty span for a growing list.</param>
    /// <param name="list">The list to update through its indexer or Add, or null for array slots.</param>
    /// <param name="index">The first reusable index, or minus one when no previous string may be observed.</param>
    /// <returns>The completed prefix length, or zero without consuming input.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private int ReadUtf16Run<TOptions>(scoped Span<string> items, List<string>? list, int index)
        where TOptions : struct, ILuminPackOptions
    {
        const uint CommaAndQuote = 0x0022002Cu;
        const uint CommaAndN = 0x006E002Cu;
        const ulong NullLiteral = 0x006C006C0075006EUL;
        if (CurrentTokenType != JsonTokenType.String || (IsBuiltInStrictJson<TOptions>() && GrammarState != JsonStateAfterValue) ||
            Depth <= 0 || IsCurrentContainerObject() || (list == null && items.IsEmpty))
            return 0;
        long remaining = Remaining;
        if (remaining < 2 * sizeof(char) || remaining > Buffer.Length || Unsafe.ReadUnaligned<ushort>(ref Current) != '"')
            return 0;
        // Exclude an incomplete code unit. The grammar reader still sees the original byte count.
        int available = (int)(remaining >> 1);
        ref char first = ref Unsafe.As<byte, char>(ref Current);
        int limit = list != null && index < 0 ? int.MaxValue : items.Length;
        int offset = 1, consumed = 0, count = 0;
        while (true)
        {
            ref char text = ref Unsafe.Add(ref first, offset);
            int length = LuminPackJsonStringScan.Utf16Stop(ref text, available - offset);
            if (length < 0)
                break;
            char stop = Unsafe.Add(ref text, length);
            ReadOnlySpan<char> literal;
            if (stop == '"')
            {
                literal = MemoryMarshal.CreateReadOnlySpan(ref text, length);
                consumed = offset + length + 1;
            }
            else if (count == 0 && stop == '\\')
            {
                // Resume the ordinary decoder at the known escape only for the selected token.
                // A later escape leaves the already completed prefix visible to the caller first.
                Advance(sizeof(char));
                int start = Position;
                literal = ReadStringUtf16Escaped<TOptions>(start, start + length * sizeof(char), true);
            }
            else
                break;
            string? previous = index < 0 ? null : items[count];
            string value = previous != null && literal.SequenceEqual(previous.AsSpan()) ? previous : new string(literal);
            StoreRunSlot(items, list, index, count++, value);
            if (consumed == 0)
                break;
            // A literal may be followed by another opening quote or by a complete null token.
            // Leave whitespace, an incomplete separator or an uncertain delimiter to the grammar reader.
            uint adjacent = 0;
            while (count < limit && available - consumed >= 3)
            {
                ref char separator = ref Unsafe.Add(ref first, consumed);
                adjacent = Unsafe.ReadUnaligned<uint>(ref Unsafe.As<char, byte>(ref separator));
                if (adjacent != CommaAndN || available - consumed < 6 ||
                    Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref separator, 1))) != NullLiteral ||
                    Unsafe.Add(ref separator, 5) is not (',' or ']'))
                    break;
                GrammarState = JsonStateAfterValue;
                StoreRunSlot(items, list, index, count++, null!);
                consumed += 5;
            }
            if (adjacent != CommaAndQuote)
                break;
            offset = consumed + 2;
        }
        if (consumed != 0)
            Advance(consumed * sizeof(char));
        if (count != 0)
            CompleteValue();
        return count;
    }

    /// <summary>Restricts UTF-8 runs to the built-in codecs with bounded literal scans.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <returns>Whether the reader may select an adjacent UTF-8 literal directly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanUseUtf8Runs<TOptions>() where TOptions : struct, ILuminPackOptions =>
        UseUtf8StringScan && BitConverter.IsLittleEndian &&
        (CanStageCollection<TOptions>(includeTokens: true) || IsBuiltInStrictJson<TOptions>()) &&
        default(TOptions).JsonByteCount(1) == 1;

    /// <summary>Reads initialized UTF-8 slots or a fresh trusted prefix in array order.</summary>
    /// <typeparam name="TOptions">The admitted UTF-8 profile.</typeparam>
    /// <param name="items">The bounded slots, empty when appending to a list.</param>
    /// <param name="list">The list to update or append to, or null for array slots.</param>
    /// <param name="index">The first reusable index, or minus one for fresh storage.</param>
    /// <returns>The completed prefix length. An unresolved token remains available for its reader.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private int ReadUtf8Run<TOptions>(scoped Span<string> items, List<string>? list, int index)
        where TOptions : struct, ILuminPackOptions
    {
        if (CurrentTokenType != JsonTokenType.String || (IsBuiltInStrictJson<TOptions>() && GrammarState != JsonStateAfterValue) ||
            Depth <= 0 || IsCurrentContainerObject() || (list is null && items.IsEmpty))
            return 0;
        long remaining = Remaining;
        if (remaining < 2 || remaining > Buffer.Length || Current != '"')
            return 0;

        int available = (int)remaining;
        ref byte first = ref Current;
        int limit = list is not null && index < 0 ? int.MaxValue : items.Length;
        int offset = 1, consumed = 0, count = 0;
        while (true)
        {
            ref byte text = ref Unsafe.Add(ref first, offset);
            var input = MemoryMarshal.CreateReadOnlySpan(ref text, available - offset);
            int length = FindUtf8StringSpecial(input, out bool ascii);
            if (length < 0)
                break;
            string? previous = index < 0 ? null : items[count];
            string value;
            if (input[length] == '"')
            {
                var literal = input.Slice(0, length);
                // Matching validates canonical UTF-8. Other non-ASCII strict input uses the policy's
                // validator before publication, leaving an invalid token for the ordinary exception path.
                if (previous is not null && StringSerializer.MatchesUtf8(literal, previous))
                    value = previous;
                else if (ascii)
                    value = WidenAscii(ref text, length);
                else
                {
                    if (IsBuiltInStrictJson<TOptions>() && !StringSerializer.IsValidUtf8(literal))
                        break;
                    value = length <= 32 ? DecodeShortUtf8(literal) : CreateUtf8String(literal);
                }
                consumed = offset + length + 1;
            }
            else if (input[length] == '\\' && (count == 0 || list is not null))
            {
                // A span may be a queue lease whose owner publishes only the returned count.
                // Return its completed prefix before attempting a potentially failing escape.
                Advance(offset);
                int start = Position;
                var literal = ReadStringUtf8Escaped<TOptions>(start, start + length, true);
                value = previous is not null && StringSerializer.MatchesUtf8(literal, previous) ? previous : CreateUtf8String(literal);
                first = ref Current;
                available = (int)Remaining;
                consumed = 0;
            }
            else
                break;

            StoreRunSlot(items, list, index, count++, value);
            if (count == limit || available - consumed < 3 || (list is null && consumed == 0))
                break;
            ushort next = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref first, consumed));
            if (next != 0x222C)
            {
                if (next != 0x6E2C)
                    break;
                ConsumeUtf8Nulls(ref first, available, ref consumed, items, list, index, ref count);
                if (count == limit || available - consumed < 3 ||
                    Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref first, consumed)) != 0x222C)
                    break;
            }
            offset = consumed + 2;
        }
        if (consumed != 0)
            Advance(consumed);
        if (count != 0)
            CompleteValue();
        return count;
    }

    /// <summary>Consumes adjacent null tokens only after checking a complete following delimiter.</summary>
    /// <param name="first">The start of the current input window.</param>
    /// <param name="available">The number of readable bytes.</param>
    /// <param name="consumed">The checked prefix length in bytes.</param>
    /// <param name="items">The bounded slots, empty when appending to a list.</param>
    /// <param name="list">The destination list or null for array slots.</param>
    /// <param name="index">The first reusable index, or minus one for fresh storage.</param>
    /// <param name="count">The number of completed slot updates.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ConsumeUtf8Nulls(ref byte first, int available, ref int consumed, scoped Span<string> items,
        List<string>? list, int index, ref int count)
    {
        int limit = list is not null && index < 0 ? int.MaxValue : items.Length;
        while (count < limit && available - consumed >= 6)
        {
            ref byte separator = ref Unsafe.Add(ref first, consumed);
            if (separator != ',' || Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref separator, 1)) != 0x6C6C756Eu ||
                Unsafe.Add(ref separator, 5) is not ((byte)',' or (byte)']'))
                break;
            GrammarState = JsonStateAfterValue;
            StoreRunSlot(items, list, index, count++, null!);
            consumed += 5;
        }
    }

    /// <summary>Applies one checked slot update without changing list version or growth semantics.</summary>
    /// <param name="items">The array destination when no list was supplied.</param>
    /// <param name="list">The list to refill or append to, if present.</param>
    /// <param name="index">The initial list index, or minus one for fresh storage.</param>
    /// <param name="count">The number of completed entries in this run.</param>
    /// <param name="value">The next decoded value, including JSON null.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreRunSlot(scoped Span<string> items, List<string>? list, int index, int count, string value)
    {
        if (list == null)
            items[count] = value;
        else if (index < 0)
            list.Add(value);
        else
            list[index + count] = value;
    }
}
#endif
