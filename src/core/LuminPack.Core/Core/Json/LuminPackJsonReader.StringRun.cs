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

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads consecutive UTF-8 strings into uninitialized array staging slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">Unused slots in the current lease.</param>
    /// <returns>The completed prefix length, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadFreshStringRun<TOptions>(scoped Span<string> items) where TOptions : struct, ILuminPackOptions =>
        ReadFreshStringRunCore<TOptions>(items, null);

    /// <summary>Appends consecutive UTF-8 strings after all reusable list slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The active list destination.</param>
    /// <returns>The number appended, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadFreshStringRun<TOptions>(List<string> items) where TOptions : struct, ILuminPackOptions =>
        ReadFreshStringRunCore<TOptions>(default, items);

    /// <summary>Combines strict string scanning with the adjacent comma and opening quote check.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The available staging span when reading an array.</param>
    /// <param name="append">The list to extend instead of filling a span.</param>
    /// <returns>How many complete strings were consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ReadFreshStringRunCore<TOptions>(scoped Span<string> items, List<string>? append)
        where TOptions : struct, ILuminPackOptions
    {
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
            if ((append == null && count == items.Length) || remaining - consumed < 18 ||
                Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, consumed)) != 0x222c)
                break;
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
                !EqualPrefix(ref MemoryMarshal.GetReference(prefix), ref Unsafe.Add(ref separator, 2), shared))
                break;
            ref byte suffix = ref Unsafe.Add(ref separator, shared + 2);
            var stop = Utf8AsciiStops(Vector128.LoadUnsafe(ref suffix));
            int tail = AdvSimd.Arm64.IsSupported
                ? BitOperations.TrailingZeroCount(AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar()) >> 2
                : BitOperations.TrailingZeroCount(stop.ExtractMostSignificantBits());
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

    /// <summary>Checks an entire common byte prefix, with both windows known to fit at least 32 bytes.</summary>
    /// <param name="a">First checked window.</param>
    /// <param name="b">Second checked window.</param>
    /// <param name="size">Shared byte length in both windows.</param>
    /// <returns>True for byte-identical input.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool EqualPrefix(ref byte a, ref byte b, int size)
    {
        var difference = Vector128<byte>.Zero;
        nuint index = 0;
        while (index < (nuint)size - 32)
        {
            difference |= (Vector128.LoadUnsafe(ref a, index) ^ Vector128.LoadUnsafe(ref b, index)) |
                (Vector128.LoadUnsafe(ref a, index + 16) ^ Vector128.LoadUnsafe(ref b, index + 16));
            index += 32;
        }
        index = (nuint)(uint)size - 32;
        difference |= (Vector128.LoadUnsafe(ref a, index) ^ Vector128.LoadUnsafe(ref b, index)) |
            (Vector128.LoadUnsafe(ref a, index + 16) ^ Vector128.LoadUnsafe(ref b, index + 16));
        return difference == Vector128<byte>.Zero;
    }
}
#endif
