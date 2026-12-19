#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Checks the entry state of a generated integer run with the default JSON profile.</summary>
    /// <param name="first">Whether the first field starts immediately after the opening brace.</param>
    /// <param name="remaining">The validated width from the reader cursor to the window end.</param>
    /// <returns>Whether the generated reader may attempt the run.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryBeginGeneratedInt32Run(bool first, out int remaining) =>
        TryBeginGeneratedInt32Run<LuminPackDefaultOptions>(first, out remaining);

    /// <summary>Checks the entry state and bounds for a generated integer run.</summary>
    /// <typeparam name="TOptions">The closed document profile.</typeparam>
    /// <param name="first">Whether the first field starts immediately after the opening brace.</param>
    /// <param name="remaining">The validated width from the reader cursor to the window end.</param>
    /// <returns>Whether the generated reader may attempt the run.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryBeginGeneratedInt32Run<TOptions>(bool first, out int remaining) where TOptions : struct, ILuminPackOptions
    {
        remaining = 0;
        if (!LuminPackJsonWriter.HasConstantGeneratedPropertyEncoding<TOptions>())
            return false;
        if (default(TOptions).TracksJsonGrammar() &&
            (!IsCurrentContainerObject() || (first ? !IsNameState(GrammarState) : GrammarState != JsonStateAfterValue)))
            return false;

        long width = (long)Remaining;
        if ((ulong)width > (uint)Buffer.Length)
            return false;
        remaining = (int)width;
        return true;
    }

    /// <summary>Matches a complete generated property head followed by a bounded decimal Int32.</summary>
    /// <param name="cursor">The first byte of the caller's validated remaining range.</param>
    /// <param name="remaining">The number of bytes the caller validated before starting the run.</param>
    /// <param name="utf8Head">The complete UTF-8 head, including the expected separator when present.</param>
    /// <param name="utf16Head">The complete UTF-16 head, including the expected separator when present.</param>
    /// <param name="utf8">Whether the document uses UTF-8.</param>
    /// <param name="value">The parsed integer when a complete field matches.</param>
    /// <returns>The number of bytes to consume, or zero to resume at this field with the ordinary reader.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadGeneratedInt32(scoped ref byte cursor, int remaining, ReadOnlySpan<byte> utf8Head,
        ReadOnlySpan<char> utf16Head, bool utf8, out int value)
    {
        value = 0;
        ReadOnlySpan<byte> head = utf8 ? utf8Head : MemoryMarshal.AsBytes(utf16Head);
        int step = utf8 ? 1 : sizeof(char);
        if (remaining < step || head.Length > remaining - step ||
            !MemoryMarshal.CreateReadOnlySpan(ref cursor, head.Length).SequenceEqual(head))
            return 0;

        // yyjson's read_num unrolls the part that cannot overflow. Here
        // nine digits always fit. Prove room for a sign, ten digits and
        // a delimiter before taking any of the indexed loads below.
        int offset = head.Length;
        if (utf8 && remaining - offset >= 12)
        {
            ref byte start = ref Unsafe.Add(ref cursor, (nint)(uint)offset);
            return ReadInt32Digits(ref start, offset, out value);
        }
        return ReadGeneratedInt32Tail(ref cursor, remaining, offset, utf8, out value);
    }

    /// <summary>Reads an optional sign and a delimited Int32 from a checked twelve-byte window.</summary>
    /// <param name="start">The first number byte, after any property head.</param>
    /// <param name="offset">The number of already matched property bytes, or zero for a scalar.</param>
    /// <param name="value">The decoded integer on success.</param>
    /// <returns>The total matched byte count, or zero without consuming input.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadInt32Digits(ref byte start, int offset, out int value)
    {
        value = 0;
        bool negative = start == '-';
        if (negative)
        {
            offset++;
            start = ref Unsafe.Add(ref start, 1);
        }
        int number = start - '0';
        if ((uint)number > 9)
            return 0;
        int count;
        int next = Unsafe.Add(ref start, 1);
        if ((uint)(next - '0') > 9)
            count = 1;
        else if (number == 0)
            return 0;
        else if (!AppendAndTestNext(ref start, 2, ref number, ref next))
            count = 2;
        else if (!AppendAndTestNext(ref start, 3, ref number, ref next))
            count = 3;
        else if (!AppendAndTestNext(ref start, 4, ref number, ref next))
            count = 4;
        else if (!AppendAndTestNext(ref start, 5, ref number, ref next))
            count = 5;
        else if (!AppendAndTestNext(ref start, 6, ref number, ref next))
            count = 6;
        else if (!AppendAndTestNext(ref start, 7, ref number, ref next))
            count = 7;
        else if (!AppendAndTestNext(ref start, 8, ref number, ref next))
            count = 8;
        else if (!AppendAndTestNext(ref start, 9, ref number, ref next))
            count = 9;
        else
        {
            if (number > 214748364 || (number == 214748364 && next > (negative ? '8' : '7')))
                return 0;
            number = unchecked(number * 10 + (next - '0'));
            next = Unsafe.Add(ref start, 10);
            count = 10;
        }

        if (next is not (',' or '}' or ']' or ' ' or '\r' or '\n' or '\t'))
            return 0;
        value = negative ? unchecked(-number) : number;
        return offset + count;
    }

    /// <summary>Stops at eight digits so a second eight-byte group can be reduced at once.</summary>
    /// <param name="start">The validated nonzero digit at the start of a checked nine-byte window.</param>
    /// <param name="number">The first digit on entry and the accumulated value on return.</param>
    /// <param name="next">The byte following the accumulated digits.</param>
    /// <returns>The number of accumulated digits, between one and eight.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadFirstEightDigits(ref byte start, ref int number, out int next)
    {
        next = Unsafe.Add(ref start, 1);
        if ((uint)(next - '0') > 9)
            return 1;
        if (!AppendAndTestNext(ref start, 2, ref number, ref next))
            return 2;
        if (!AppendAndTestNext(ref start, 3, ref number, ref next))
            return 3;
        if (!AppendAndTestNext(ref start, 4, ref number, ref next))
            return 4;
        if (!AppendAndTestNext(ref start, 5, ref number, ref next))
            return 5;
        if (!AppendAndTestNext(ref start, 6, ref number, ref next))
            return 6;
        if (!AppendAndTestNext(ref start, 7, ref number, ref next))
            return 7;
        number = number * 10 + (next - '0');
        next = Unsafe.Add(ref start, 8);
        return 8;
    }

    /// <summary>Appends the pending decimal digit and checks the next byte in the validated window.</summary>
    /// <param name="start">The first validated digit.</param>
    /// <param name="index">The byte offset of the next digit candidate.</param>
    /// <param name="number">A decimal accumulator with at most eight digits on entry.</param>
    /// <param name="next">The pending digit on entry and the following byte on return.</param>
    /// <returns>Whether the following byte is another decimal digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AppendAndTestNext(ref byte start, int index, ref int number, ref int next)
    {
        number = number * 10 + (next - '0');
        next = Unsafe.Add(ref start, index);
        return (uint)(next - '0') <= 9;
    }

    /// <summary>Reads a matched integer field in UTF-16 or a short UTF-8 window.</summary>
    /// <param name="cursor">The start of the verified property.</param>
    /// <param name="remaining">Bytes in the reader window.</param>
    /// <param name="offset">Offset of the first number byte.</param>
    /// <param name="utf8">Whether the code unit is a byte.</param>
    /// <param name="value">The decoded value on success.</param>
    /// <returns>Number of bytes consumed, or zero to decline.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadGeneratedInt32Tail(ref byte cursor, int remaining, int offset, bool utf8, out int value)
    {
        int step = utf8 ? 1 : sizeof(char);
        value = 0;
        int code = GeneratedInt32CodeUnit(ref cursor, offset, utf8);
        bool negative = code == '-';
        if (negative)
        {
            offset += step;
            if (offset > remaining - step)
                return 0;
            code = GeneratedInt32CodeUnit(ref cursor, offset, utf8);
        }

        uint first = (uint)(code - '0');
        if (first > 9)
            return 0;
        ulong magnitude = first;
        int digits = 1;
        offset += step;
        while (offset <= remaining - step)
        {
            code = GeneratedInt32CodeUnit(ref cursor, offset, utf8);
            uint digit = (uint)(code - '0');
            if (digit > 9)
            {
                if (code is not (' ' or '\t' or '\r' or '\n' or ',' or ']' or '}'))
                    return 0;
                break;
            }
            if (first == 0 || digits == 10)
                return 0;
            magnitude = magnitude * 10 + digit;
            offset += step;
            digits++;
        }
        if (magnitude > (negative ? 2147483648UL : 2147483647UL))
            return 0;

        value = negative ? unchecked(-(int)magnitude) : (int)magnitude;
        return offset;
    }

    /// <summary>Loads one code unit from a range the generated scanner already checked.</summary>
    /// <param name="cursor">The first byte of the remaining range.</param>
    /// <param name="offset">The validated byte offset.</param>
    /// <param name="utf8">Whether to load one byte or one UTF-16 code unit.</param>
    /// <returns>The numeric code unit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GeneratedInt32CodeUnit(ref byte cursor, int offset, bool utf8)
    {
        ref byte source = ref Unsafe.Add(ref cursor, (nint)(uint)offset);
        return utf8 ? source : Unsafe.ReadUnaligned<ushort>(ref source);
    }

    /// <summary>Publishes a generated integer run using the default JSON profile.</summary>
    /// <param name="count">The bytes consumed by fully matched fields.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CompleteGeneratedInt32Run(int count) => CompleteGeneratedInt32Run<LuminPackDefaultOptions>(count);

    /// <summary>Advances to the first unconsumed byte and restores the token state of an ordinary integer read.</summary>
    /// <typeparam name="TOptions">The closed document profile.</typeparam>
    /// <param name="count">The bytes consumed by fully matched fields.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CompleteGeneratedInt32Run<TOptions>(int count) where TOptions : struct, ILuminPackOptions
    {
        if (count == 0)
            return;
        Advance(count);
        if (default(TOptions).TracksJsonGrammar())
            GrammarState = JsonStateAfterValue;
        CompleteValue();
    }
}
#endif
