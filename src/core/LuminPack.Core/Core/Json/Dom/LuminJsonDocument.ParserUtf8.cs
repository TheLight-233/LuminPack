using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics.Arm;
#endif
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    private readonly struct Reserved { }
    private readonly struct Streaming { }
    private readonly struct Repeated { }

    /// <summary>Chooses a bounded or growing index before entering the token loop.</summary>
    /// <param name="input">The bounded source window.</param>
    /// <param name="rows">The growable metadata lease.</param>
    /// <param name="maxDepth">The configured nesting limit.</param>
    /// <param name="depth">The validated depth outside this value.</param>
    /// <param name="decoded">Packed string storage acquired only on the first escape.</param>
    /// <returns>The initialized row count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ParseValueUtf8(ReadOnlySpan<byte> input, ref Row[] rows, int maxDepth, int depth,
        ref DecodedBuffer decoded) =>
        input.Length <= 256 && input.Length <= rows.Length
            ? ParseValueUtf8<Reserved>(input, ref rows, maxDepth, depth, ref decoded)
            : IntPtr.Size == 8 && input.Length >= 16384 && UseRecordHistory(input)
                ? ParseValueUtf8<Repeated>(input, ref rows, maxDepth, depth, ref decoded)
                : ParseValueUtf8<Streaming>(input, ref rows, maxDepth, depth, ref decoded);

    /// <summary>Indexes one UTF-8 value with a capacity policy selected outside the loop.</summary>
    /// <typeparam name="TStorage">Reserved when every source byte already has a possible row.</typeparam>
    /// <param name="input">The bounded source window.</param>
    /// <param name="rows">The growable metadata lease.</param>
    /// <param name="maxDepth">The configured nesting limit.</param>
    /// <param name="depth">The validated depth outside this value.</param>
    /// <param name="decoded">Packed string storage acquired only on the first escape.</param>
    /// <returns>The initialized row count.</returns>
#if NET8_0_OR_GREATER
    // Keep the byte loop optimized once. Inlining it into each caller gives
    // the same token loop conflicting profiles and code layouts.
    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
#endif
    private static int ParseValueUtf8<TStorage>(ReadOnlySpan<byte> input, ref Row[] rows, int maxDepth, int depth,
        ref DecodedBuffer decoded) where TStorage : struct
    {
        // A key or value always consumes at least one distinct source byte,
        // even for a malformed chain of opening delimiters. Reserved storage
        // covers that upper bound without any assumptions about valid input.
        // Two candidates per prefix handle interleaved variants without
        // unbounded collision chains. Only completed subtrees enter the table.
        Span<ulong> history = typeof(TStorage) == typeof(Repeated) ? stackalloc ulong[512] : default;
        history.Clear();
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        ref byte source = ref MemoryMarshal.GetReference(input);
        int length = input.Length;
        int position = 0;
        int used = 0;
        int parent = -1;
        // The low bit is the object flag; the upper bits count immediate children.
        int container = 0;
        // The low word tracks current nesting; the high word keeps the depth limit.
        long depthLimit = ((long)(uint)maxDepth << 32) | (uint)depth;
        int head = TokenHead<TStorage>(ref source, length, ref position);
        goto Value;

    ArrayValue:
        if (typeof(TStorage) != typeof(Reserved) && used == rows.Length)
        {
            Grow(ref rows, used, length, position);
            first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        }
        goto Value;

    ObjectKey:
        // As in yyjson 0.13.0 read_root_minify (Copyright (c) 2020 YaoYuan,
        // MIT, docs/yyjson-LICENSE.txt), count object members at the key.
        // Nested values save this count and resume at ObjectValueEnd.
        container += 2;
        // Reserve one key and its value together.
        if (typeof(TStorage) != typeof(Reserved) && used + 2 > rows.Length)
        {
            Grow(ref rows, used, length, position);
            first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        }
        if (head != '"')
            InvalidJson(position, "Expected a quoted property name");
        Unsafe.Add(ref first, used++) = StringRowUtf8(ref source, length, ref position, ref decoded, isKey: true);
        if (position <= length - 2 && Unsafe.Add(ref source, position) == ':')
        {
            head = Unsafe.Add(ref source, ++position);
            if (head <= ' ')
            {
                if (head == ' ')
                    position++;
                head = TokenHead<TStorage>(ref source, length, ref position);
            }
        }
        else
        {
            if (TokenHead<TStorage>(ref source, length, ref position) != ':')
                InvalidJson(position, "Expected ':' after a property name");
            position++;
            head = TokenHead<TStorage>(ref source, length, ref position);
        }

    Value:
        int start = position;
        if (head == '"')
        {
            Unsafe.Add(ref first, used++) = StringRowUtf8(ref source, length, ref position, ref decoded, isKey: false);
        }
        else if ((uint)(head - '0') <= 9 || head == '-')
        {
            // Keep isolated numbers and short arrays in the main loop. Once a run
            // continues, a dedicated scanner can reuse the reserved row window.
            int inlineCount = 0;
            while (true)
            {
                bool negative = head == '-';
                int digitStart = negative ? start + 1 : start;
                if (digitStart >= length)
                    goto NumberFallback;
                ref byte inputDigit = ref Unsafe.Add(ref source, digitStart);
                uint firstDigit = (uint)(inputDigit - '0');
                if (firstDigit > 9)
                    goto NumberFallback;
                ulong sig = firstDigit;
                int digits = 1;
                if (firstDigit != 0)
                {
                    if (digitStart <= length - 4)
                    {
                        if (!AppendDigitUtf8(ref inputDigit, 1, ref sig))
                            goto Separator;
                        digits = 2;
                        if (!AppendDigitUtf8(ref inputDigit, 2, ref sig))
                            goto Separator;
                        digits = 3;
                    }
                    while (digitStart + digits < length)
                    {
                        uint digit = (uint)(Unsafe.Add(ref inputDigit, digits) - '0');
                        if (digit > 9)
                            break;
                        if (digits == 18)
                            goto NumberFallback;
                        sig = sig * 10 + digit;
                        digits++;
                    }
                }
            Separator:
                int p = digitStart + digits;
                int nextUnit = p < length ? Unsafe.Add(ref source, p) : -1;
                if (nextUnit == '.')
                {
                    int fractionStart = p + 1;
                    p = ReadFractionUtf8(ref source, length, fractionStart, digits, ref sig);
                    if (p < 0)
                        goto NumberFallback;
                    int fractionDigits = p - fractionStart;
                    digits += fractionDigits;
                    int exponent = 0;
                    if (p < length && (Unsafe.Add(ref source, p) | 32) == 'e')
                    {
                        p = ReadExponentUtf8(ref source, length, p, digits, out exponent);
                        if (p < 0)
                            goto NumberFallback;
                    }
                    if (LuminPackJsonReader.TryComposeDouble(sig,
                        exponent - fractionDigits, negative, out double real))
                    {
                        position = p;
                        Unsafe.Add(ref first, used++) = Row.Token(start, p - start, RowKind.Floating,
                            unchecked((ulong)BitConverter.DoubleToInt64Bits(real)));
                        goto NumberInlineDone;
                    }
                    goto NumberFallback;
                }
                if ((nextUnit | 32) == 'e')
                    goto NumberFallback;
                position = p;
                Unsafe.Add(ref first, used++) = Row.Token(start, p - start,
                    negative ? RowKind.IntegerNegative : RowKind.IntegerPositive, sig);

            NumberInlineDone:
                if ((container & 1) != 0)
                    goto ObjectValueEnd;
                if (parent < 0 || (typeof(TStorage) != typeof(Reserved) && used == rows.Length) ||
                    position > length - 2 || Unsafe.Add(ref source, position) != ',')
                    break;
                head = Unsafe.Add(ref source, position + 1);
                if ((uint)(head - '0') > 9 && head != '-')
                    break;
                container += 2;
                start = position + 1;
                if (++inlineCount < 2)
                    continue;

            NumberFallback:
                if ((container & 1) == 0 && parent >= 0)
                {
                    ulong run = ParseNumberRunUtf8(rows, ref source, length, start, head, used);
                    position = (int)(run >> 32);
                    int end = (int)(uint)run;
                    // Complete accounts for the final child, including single-token runs.
                    container += (end - used - 1) << 1;
                    used = end;
                }
                else
                    position = ParseNumberRowUtf8(ref Unsafe.Add(ref first, used++), ref source, length, start, head);
                break;
            }
        }
        else if (head is '[' or '{')
        {
            uint slot = 0;
            if (typeof(TStorage) == typeof(Repeated) && IntPtr.Size == 8 && start <= length - 64 &&
                (head == '{' || Unsafe.Add(ref source, start + 1) is (byte)'{' or (byte)'\n'))
            {
                slot = SubtreeSlot(ref Unsafe.Add(ref source, start), start <= length - 128);
                for (int probe = (int)slot; probe < 512; probe += 256)
                {
                    ulong candidate = history[probe];
                    if (candidate == 0)
                        break;
                    if ((uint)(candidate >> 32) == (uint)depthLimit)
                    {
                        int previous = (int)(uint)candidate;
                        Row record = rows[previous];
                        int bytes = record.Length;
                        if (bytes <= length - start && record.Width <= rows.Length - used &&
                            input.Slice(start, bytes).SequenceEqual(input.Slice(record.Start, bytes)))
                        {
                            CopyRecord(rows, previous, used, record.Width, start - record.Start);
                            used += record.Width;
                            position += bytes;
                            goto Complete;
                        }
                    }
                }
            }
            position++;
            depthLimit += 1;
            LuminPackJsonPolicy.CheckDepth((int)(uint)depthLimit, (int)(depthLimit >> 32));
            // Keep the enclosing frame in the reserved container slot:
            // offset stores the start, meta the parent index and the numeric
            // payload keeps the enclosing packed child count and object bit.
            bool objectOpen = head == '{';
            Unsafe.Add(ref first, used) = new Row(start | int.MinValue, (uint)parent, ((ulong)slot << 32) | (uint)container);
            parent = used++;
            container = objectOpen ? 1 : 0;
            head = TokenHead<TStorage>(ref source, length, ref position);
            if (head == (objectOpen ? '}' : ']'))
                goto Close;
            if (objectOpen)
                goto ObjectKey;
            goto ArrayValue;
        }
        else
        {
            int literalLength = LiteralLengthUtf8(ref source, length, start, head);
            Unsafe.Add(ref first, used++) = Row.Token(start, literalLength, RowKind.Literal);
            position += literalLength;
        }

    Complete:
        if ((container & 1) != 0)
            goto ObjectValueEnd;
        if (parent < 0)
            return used;
        // An array counts the completed value here, including the last
        // number in a run. It accepts only a comma or a closing bracket.
        container += 2;
        if (position < length)
        {
            int next = Unsafe.Add(ref source, position);
            if (next == ',')
            {
                position++;
                head = TokenHead<TStorage>(ref source, length, ref position);
                goto ArrayValue;
            }
            if (next == ']')
                goto Close;
        }
        head = TokenHead<TStorage>(ref source, length, ref position);
        if (head == ',')
        {
            position++;
            head = TokenHead<TStorage>(ref source, length, ref position);
            goto ArrayValue;
        }
        if (head == ']')
            goto Close;
        InvalidJson(position, "Expected a comma or matching JSON container end");

    ObjectValueEnd:
        // In compact objects the comma is immediately followed by a quote.
        // Leave the final byte and any whitespace to the bounded head scan.
        if (position <= length - 2)
        {
            int next = Unsafe.Add(ref source, position);
            if (next == ',')
            {
                head = Unsafe.Add(ref source, ++position);
                if (head == '"')
                    goto ObjectKey;
                head = TokenHead<TStorage>(ref source, length, ref position);
                goto ObjectKey;
            }
            if (next == '}')
                goto Close;
        }
        head = TokenHead<TStorage>(ref source, length, ref position);
        if (head == ',')
        {
            position++;
            head = TokenHead<TStorage>(ref source, length, ref position);
            goto ObjectKey;
        }
        if (head != '}')
            InvalidJson(position, "Expected a comma or matching JSON container end");

    Close:
        position++;
        Row open = Unsafe.Add(ref first, parent);
        int openStart = open.Start;
        int openParent = (int)open.Meta;
        int savedContainer = (int)(uint)open.Number;
        bool closingObject = (container & 1) != 0;
        int width = used - parent;
        int size = position - openStart;
        Unsafe.Add(ref first, parent) = Row.ContainerRow(openStart, size, closingObject, width, container >> 1);
        if (typeof(TStorage) == typeof(Repeated) && size >= 64 && size <= 16384 && openParent >= 0)
        {
            uint slot = (uint)(open.Number >> 32);
            if (slot != 0)
            {
                history[(int)slot + 256] = history[(int)slot];
                history[(int)slot] = ((ulong)((uint)depthLimit - 1) << 32) | (uint)parent;
            }
        }
        // Only try the first record of an array. A mismatch in a heterogeneous
        // sequence therefore cannot restart a speculative scan for each sibling.
        if (typeof(TStorage) != typeof(Reserved) && savedContainer == 0 && openParent >= 0 &&
            width >= 4 && size >= 32 && position < length &&
            Unsafe.Add(ref source, position) == ',' &&
            (typeof(TStorage) == typeof(Streaming) ||
                (position < length - 1 && Unsafe.Add(ref source, position + 1) == '{')))
        {
            ulong run = ParseRecordRun(input, rows, parent, openStart, size, width, ref decoded);
            int copies = (int)(uint)run;
            used += copies * width;
            position = (int)(run >> 32);
            savedContainer += copies * 2;
        }
        parent = openParent;
        container = savedContainer;
        depthLimit -= 1;
        goto Complete;
    }

    /// <summary>Leaves whitespace handling outside the reserved token loop for compact input.</summary>
    /// <typeparam name="TStorage">The selected row capacity policy.</typeparam>
    /// <param name="source">First byte of the input.</param>
    /// <param name="length">The bounded input length.</param>
    /// <param name="position">The current cursor, advanced past JSON whitespace.</param>
    /// <returns>The next token byte or minus one at the end.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TokenHead<TStorage>(ref byte source, int length, ref int position) where TStorage : struct
    {
        if (typeof(TStorage) != typeof(Reserved))
            return HeadUtf8(ref source, length, ref position);
        if ((uint)position >= (uint)length)
            return -1;
        int head = Unsafe.Add(ref source, position);
        if (head > ' ')
            return head;
        position = SkipCompactSpace(ref source, length, position);
        return position < length ? Unsafe.Add(ref source, position) : -1;
    }

    /// <summary>Skips whitespace after a checked byte of a short input.</summary>
    /// <param name="source">The bounded input.</param>
    /// <param name="length">The available byte count.</param>
    /// <param name="position">First possible whitespace byte.</param>
    /// <returns>The first non-whitespace position or the end.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SkipCompactSpace(ref byte source, int length, int position) =>
        SkipSpaceUtf8(ref source, length, position);

    /// <summary>Parses one UTF-8 number into its row in a compact standalone method.</summary>
    /// <param name="destination">The reserved row slot.</param>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">The number head.</param>
    /// <param name="head">The first digit or minus sign.</param>
    /// <returns>The first position beyond the number.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ParseNumberRowUtf8(ref Row destination, ref byte source, int length, int start, int head)
    {
        int end = NumberEndSlowUtf8(ref source, length, start, head, out bool floating, out ulong number);
        RowKind kind = floating ? RowKind.Floating :
            head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
        destination = Row.Token(start, end - start, kind, number);
        return end;
    }

    /// <summary>Parses a compact UTF-8 array number run directly into reserved rows.</summary>
    /// <param name="rows">The current metadata lease with space for the first value.</param>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">First code unit of the first number.</param>
    /// <param name="head">First digit or minus sign of the first number.</param>
    /// <param name="used">Next free row index.</param>
    /// <returns>The final position in the high word and the next free row index in the low word.</returns>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.NoInlining)]
#endif
    private static ulong ParseNumberRunUtf8(Row[] rows, ref byte source, int length, int start, int head, int used)
    {
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        int position;
        while (true)
        {
            position = NumberEndUtf8(ref source, length, start, head, out bool floating, out ulong number);
            RowKind kind = floating ? RowKind.Floating :
                head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
            Unsafe.Add(ref first, used++) = Row.Token(start, position - start, kind, number);
            // Return to the main array loop for growth before the next value.
            if (used == rows.Length || position > length - 2 || Unsafe.Add(ref source, position) != ',')
                break;
            head = Unsafe.Add(ref source, position + 1);
            if ((uint)(head - '0') > 9 && head != '-')
                break;
            start = position + 1;
        }
        return ((ulong)(uint)position << 32) | (uint)used;
    }

    /// <summary>Finds the next UTF-8 token head, skipping only JSON whitespace.</summary>
    /// <param name="source">The first byte.</param>
    /// <param name="length">The available byte count.</param>
    /// <param name="position">Receives the first non-whitespace position.</param>
    /// <returns>The next byte value or minus one at the end.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HeadUtf8(ref byte source, int length, ref int position)
    {
        int i = position;
        if ((uint)i >= (uint)length)
            return -1;
        int head = Unsafe.Add(ref source, i);
        if (head > ' ')
            return head;
        position = SkipSpaceUtf8(ref source, length, i);
        return (uint)position < (uint)length ? Unsafe.Add(ref source, position) : -1;
    }

    /// <summary>Skips JSON spacing away from the compact UTF-8 token path.</summary>
    /// <param name="source">The first byte.</param>
    /// <param name="length">The available byte count.</param>
    /// <param name="position">First possible whitespace byte.</param>
    /// <returns>The next token position or the end of the input.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SkipSpaceUtf8(ref byte source, int length, int position)
    {
        int head = Unsafe.Add(ref source, position);
        if (head is not (' ' or '\n' or '\r' or '\t'))
            return position;
        position++;
        if (position >= length)
            return position;
        if (Unsafe.Add(ref source, position) > ' ')
            return position;
        if (IntPtr.Size == 8)
        {
            while (position <= length - 8 &&
                Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, position)) == 0x2020202020202020UL)
                position += 8;
        }
        if (position <= length - 4 &&
            Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, position)) == 0x20202020u)
            position += 4;
        while (position < length && Unsafe.Add(ref source, position) == ' ')
            position++;
        while (position < length)
        {
            int next = Unsafe.Add(ref source, position);
            if (next is not (' ' or '\n' or '\r' or '\t'))
                break;
            position++;
        }
        return position;
    }

    /// <summary>Retains unescaped slices and decodes other UTF-8 strings once into the document buffer.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="position">The opening quote on entry and the next byte on success.</param>
    /// <param name="decoded">The packed decoded text.</param>
    /// <param name="isKey">Whether the token is a property name.</param>
    /// <returns>The new token row.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Row StringRowUtf8(ref byte source, int length, ref int position, ref DecodedBuffer decoded, bool isKey)
    {
        int start = position;
        var tail = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start + 1), length - start - 1);
#if NET8_0_OR_GREATER
        int shortLength = isKey
            ? LuminPackJsonReader.ShortDocumentKey(tail)
            : LuminPackJsonReader.ShortDocumentString(tail);
        if (shortLength > 0)
        {
            position = start + shortLength;
            int bodyLength = shortLength - 2;
            ulong data = (uint)(bodyLength - 4) <= 4
                ? ShortTextWords(ref MemoryMarshal.GetReference(tail), bodyLength)
                : 0;
            return Row.Token(start, shortLength, RowKind.PlainString, data);
        }
        int size = shortLength != 0 ? shortLength : LuminPackJsonReader.DocumentStringSize(tail);
#else
        int size = LuminPackJsonReader.DocumentStringSize(tail);
#endif
        if (size > 0)
        {
            position = start + size;
            int count = size - 2;
            return Row.Token(start, size, RowKind.PlainString,
                (uint)(count - 4) <= 4 ? ShortTextWords(ref MemoryMarshal.GetReference(tail), count) : 0);
        }
        Row row = LuminPackJsonReader.DecodeDocumentString(tail, ~size, start, ref decoded);
        position = start + row.Length;
        return row;
    }

    /// <summary>Reads a short signed decimal exponent following its exponent marker.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="cur">Position of the exponent marker.</param>
    /// <param name="digits">The number of digits already decoded.</param>
    /// <param name="exponent">The signed exponent on success.</param>
    /// <returns>The position after the digits, or minus one to use the full scanner.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadExponentUtf8(ref byte source, int length, int cur, int digits, out int exponent)
    {
        exponent = 0;
        if (++cur >= length)
            return -1;
        int unit = Unsafe.Add(ref source, cur);
        bool negative = unit == '-';
        if (negative || unit == '+')
        {
            if (++cur >= length)
                return -1;
            unit = Unsafe.Add(ref source, cur);
        }
        int value = unit - '0';
        if ((uint)value > 9)
            return -1;
        int first = cur++;
        while (cur < length)
        {
            uint next = (uint)(Unsafe.Add(ref source, cur) - '0');
            if (next > 9)
                break;
            if (cur - first >= 3)
                return -1;
            value = value * 10 + (int)next;
            cur++;
        }
        exponent = negative ? -value : value;
        return digits + exponent > 308 ? -1 : cur;
    }

    /// <summary>Extends a bounded significand with decimal digits after the point.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="cur">First byte after the decimal point.</param>
    /// <param name="digits">Number of validated integer digits.</param>
    /// <param name="sig">The integral magnitude, extended on success.</param>
    /// <returns>The position after the digits, or minus one to use the full scanner.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadFractionUtf8(ref byte source, int length, int cur, int digits, ref ulong sig)
    {
        if (cur >= length || digits > 14)
            return -1;
        int digitStart = cur - digits - 1;
#if NET8_0_OR_GREATER
        // The block starts before the point and spans seventeen input bytes.
        // Skip the vector probe when a fifth fractional digit is already ruled out.
        if (AdvSimd.Arm64.IsSupported && Dp.IsSupported && BitConverter.IsLittleEndian &&
            cur <= length - 16 && (uint)(Unsafe.Add(ref source, cur + 4) - '0') <= 9 &&
            LuminPackJsonReader.TryReadDecimalBlock(ref Unsafe.Add(ref source, digitStart), digits, out ulong block))
        {
            sig = block;
            cur = digitStart + 17;
        }
        else if (BitConverter.IsLittleEndian && cur <= length - 4 &&
            TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, cur), out uint quad))
        {
            sig = sig * 10000 + quad;
            cur += 4;
            if (cur < length && (uint)(Unsafe.Add(ref source, cur) - '0') <= 9)
            {
                if (IntPtr.Size == 8 && digits <= 6 && cur <= length - 8 &&
                    TryReadDigitOctUtf8(ref Unsafe.Add(ref source, cur), out ulong oct))
                {
                    sig = sig * 100000000UL + oct;
                    cur += 8;
                }
                while (cur - digitStart <= 15 && cur <= length - 4 &&
                    TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, cur), out uint more))
                {
                    sig = sig * 10000 + more;
                    cur += 4;
                }
            }
        }
        else
#endif
        {
            uint digit = (uint)(Unsafe.Add(ref source, cur) - '0');
            if (digit > 9)
                return -1;
            sig = sig * 10 + digit;
            cur++;
        }
        while (cur < length)
        {
            uint digit = (uint)(Unsafe.Add(ref source, cur) - '0');
            if (digit > 9)
                break;
            if (cur - digitStart >= 19)
                return -1;
            sig = sig * 10 + digit;
            cur++;
        }
        return cur;
    }

    /// <summary>Checks four bounded UTF-8 digit bytes and combines the two decimal pairs.</summary>
    /// <param name="source">The first byte of the checked four-byte window.</param>
    /// <param name="value">The four decimal digits on success.</param>
    /// <returns>Whether each byte was an ASCII digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadDigitQuadUtf8(ref byte source, out uint value)
    {
        value = 0;
        uint digits = unchecked(Unsafe.ReadUnaligned<uint>(ref source) - 0x30303030u);
        if (((digits | unchecked(digits + 0x06060606u)) & 0xF0F0F0F0u) != 0)
            return false;
        uint pairs = (digits & 0x00FF00FFu) * 10 + ((digits >> 8) & 0x00FF00FFu);
        value = (pairs & 0xFF) * 100 + (pairs >> 16);
        return true;
    }

    /// <summary>Checks eight bounded UTF-8 digit bytes and combines four decimal pairs.</summary>
    /// <param name="source">The first byte of the checked eight-byte window.</param>
    /// <param name="value">The eight decimal digits on success.</param>
    /// <returns>Whether each byte was an ASCII digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadDigitOctUtf8(ref byte source, out ulong value)
    {
        value = 0;
        ulong digits = unchecked(Unsafe.ReadUnaligned<ulong>(ref source) - 0x3030303030303030UL);
        if (((digits | unchecked(digits + 0x0606060606060606UL)) & 0xF0F0F0F0F0F0F0F0UL) != 0)
            return false;
        ulong pairs = (digits & 0x00FF00FF00FF00FFUL) * 10 + ((digits >> 8) & 0x00FF00FF00FF00FFUL);
        ulong high = (pairs & 0xFFFFUL) * 100 + ((pairs >> 16) & 0xFFFFUL);
        ulong low = ((pairs >> 32) & 0xFFFFUL) * 100 + (pairs >> 48);
        value = high * 10000 + low;
        return true;
    }

    /// <summary>Validates decimal grammar and decodes one UTF-8 number into the row payload.</summary>
    /// <remarks>The fast scanner follows the structure of yyjson's number reader; see docs/yyjson-LICENSE.txt.</remarks>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">The number head.</param>
    /// <param name="firstDigitValue">The digit or minus sign at the start of the token.</param>
    /// <param name="floating">Whether the payload holds decoded binary floating-point bits.</param>
    /// <param name="number">The integer magnitude, or double bits for a floating token.</param>
    /// <returns>The first position beyond the number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NumberEndUtf8(ref byte source, int length, int start, int firstDigitValue,
        out bool floating, out ulong number)
    {
        // Port of yyjson 0.13.0 read_num (Copyright (c) 2020 YaoYuan, MIT).
        // Its integral and fractional ladders share a digit budget. A bounded
        // window covers 19 digits, a point and a separator without input padding.
        // Unroll through the common 32-bit widths and loop for the remaining digits.
        bool negative = firstDigitValue == '-';
        int digitStart = negative ? start + 1 : start;
        if (digitStart > length - 21)
            goto Slow;
        ref byte input = ref Unsafe.Add(ref source, digitStart);
        uint first = (uint)(input - '0');
        if (first > 9)
            goto Slow;
        ulong sig = first;
        int point, end;
        if (first == 0)
            goto Separator1;
        if (!AppendDigitUtf8(ref input, 1, ref sig))
            goto Separator1;
        if (!AppendDigitUtf8(ref input, 2, ref sig))
            goto Separator2;
        if (!AppendDigitUtf8(ref input, 3, ref sig))
            goto Separator3;
        if (!AppendDigitUtf8(ref input, 4, ref sig))
            goto Separator4;
        if (!AppendDigitUtf8(ref input, 5, ref sig))
            goto Separator5;
        if (!AppendDigitUtf8(ref input, 6, ref sig))
            goto Separator6;
        if (!AppendDigitUtf8(ref input, 7, ref sig))
            goto Separator7;
#if NET8_0_OR_GREATER
        if (BitConverter.IsLittleEndian && IntPtr.Size == 8 && (uint)(Unsafe.Add(ref input, 8) - '0') <= 9 &&
            TryReadDigitOctUtf8(ref Unsafe.Add(ref input, 8), out ulong more))
        {
            sig = sig * 100000000UL + more;
            end = 16;
            goto IntegerTail;
        }
#endif
        if (!AppendDigitUtf8(ref input, 8, ref sig))
            goto Separator8;
        if (!AppendDigitUtf8(ref input, 9, ref sig))
            goto Separator9;
        if (!AppendDigitUtf8(ref input, 10, ref sig))
            goto Separator10;
        end = 11;
#if NET8_0_OR_GREATER
    IntegerTail:
#endif
        while (end < 19 && AppendDigitUtf8(ref input, end, ref sig))
            end++;
        if (end == 19 && ((uint)(Unsafe.Add(ref input, end) - '0') <= 9 || (negative && sig > 1UL << 63)))
            goto Slow;
        if (Unsafe.Add(ref input, end) != '.')
            goto Integer;
        point = end++;
        goto LongFraction;

        // At the first separator, resume the fractional ladder at exactly the
        // number of digits already accumulated, or finish the integer.
    Separator1:
        if (Unsafe.Add(ref input, 1) != '.')
        {
            end = 1;
            goto Integer;
        }
        point = 1;
        goto Fraction1;
    Separator2:
        if (Unsafe.Add(ref input, 2) != '.')
        {
            end = 2;
            goto Integer;
        }
        point = 2;
        goto Fraction2;
    Separator3:
        if (Unsafe.Add(ref input, 3) != '.')
        {
            end = 3;
            goto Integer;
        }
        point = 3;
        goto Fraction3;
    Separator4:
        if (Unsafe.Add(ref input, 4) != '.')
        {
            end = 4;
            goto Integer;
        }
        point = 4;
        goto Fraction4;
    Separator5:
        if (Unsafe.Add(ref input, 5) != '.')
        {
            end = 5;
            goto Integer;
        }
        point = 5;
        goto Fraction5;
    Separator6:
        if (Unsafe.Add(ref input, 6) != '.')
        {
            end = 6;
            goto Integer;
        }
        point = 6;
        goto Fraction6;
    Separator7:
        if (Unsafe.Add(ref input, 7) != '.')
        {
            end = 7;
            goto Integer;
        }
        point = 7;
        goto Fraction7;
    Separator8:
        if (Unsafe.Add(ref input, 8) != '.')
        {
            end = 8;
            goto Integer;
        }
        point = 8;
        goto Fraction8;
    Separator9:
        if (Unsafe.Add(ref input, 9) != '.')
        {
            end = 9;
            goto Integer;
        }
        point = 9;
        goto Fraction9;
    Separator10:
        if (Unsafe.Add(ref input, 10) != '.')
        {
            end = 10;
            goto Integer;
        }
        point = 10;
        goto Fraction10;
    Integer:
        if ((Unsafe.Add(ref input, end) | 32) == 'e')
        {
            // With no point, the initial adjustment to the exponent is zero.
            point = end - 1;
            goto Exponent;
        }
        number = sig;
        floating = false;
        return digitStart + end;

    Fraction1:
        if (!AppendDigitUtf8(ref input, 2, ref sig))
        {
            end = 2;
            goto Finish;
        }
    Fraction2:
        if (!AppendDigitUtf8(ref input, 3, ref sig))
        {
            end = 3;
            goto Finish;
        }
    Fraction3:
        if (!AppendDigitUtf8(ref input, 4, ref sig))
        {
            end = 4;
            goto Finish;
        }
    Fraction4:
        if (!AppendDigitUtf8(ref input, 5, ref sig))
        {
            end = 5;
            goto Finish;
        }
    Fraction5:
#if NET8_0_OR_GREATER
        // At most five integer digits reached this point. Both vector loads
        // fit in the checked window. A failed probe leaves sig unchanged.
        if (BitConverter.IsLittleEndian && AdvSimd.Arm64.IsSupported && Dp.IsSupported &&
            LuminPackJsonReader.TryReadDecimalBlock(ref input, point, out ulong wide))
        {
            sig = wide;
            end = 17;
            goto LongFraction;
        }
#endif
        if (!AppendDigitUtf8(ref input, 6, ref sig))
        {
            end = 6;
            goto Finish;
        }
    Fraction6:
        if (!AppendDigitUtf8(ref input, 7, ref sig))
        {
            end = 7;
            goto Finish;
        }
    Fraction7:
        if (!AppendDigitUtf8(ref input, 8, ref sig))
        {
            end = 8;
            goto Finish;
        }
    Fraction8:
        if (!AppendDigitUtf8(ref input, 9, ref sig))
        {
            end = 9;
            goto Finish;
        }
    Fraction9:
        if (!AppendDigitUtf8(ref input, 10, ref sig))
        {
            end = 10;
            goto Finish;
        }
    Fraction10:
        if (!AppendDigitUtf8(ref input, 11, ref sig))
        {
            end = 11;
            goto Finish;
        }
        end = 12;
    LongFraction:
        while (end < 20 && AppendDigitUtf8(ref input, end, ref sig))
            end++;
        if (end == 20 && (uint)(Unsafe.Add(ref input, end) - '0') <= 9)
            goto Slow;
    Finish:
        if (end == point + 1)
            goto Slow;
    Exponent:
        int cur = digitStart + end;
        int power = point + 1 - end;
        if ((Unsafe.Add(ref input, end) | 32) == 'e')
        {
            cur = ReadExponentUtf8(ref source, length, cur, end, out int exponent);
            if (cur < 0)
                goto Slow;
            power += exponent;
        }
        if (LuminPackJsonReader.TryComposeDouble(sig, power, negative, out double real))
        {
            floating = true;
            number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
            return cur;
        }
    Slow:
        return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
    }

    /// <summary>Appends one more digit in the caller's bounded significand window.</summary>
    /// <param name="input">The first unsigned digit.</param>
    /// <param name="position">Offset within the validated input window.</param>
    /// <param name="magnitude">The running magnitude of at most eighteen preceding digits.</param>
    /// <returns>False at the first separator, leaving the magnitude unchanged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AppendDigitUtf8(ref byte input, int position, ref ulong magnitude)
    {
        uint digit = (uint)(Unsafe.Add(ref input, position) - '0');
        if (digit > 9)
            return false;
        magnitude = magnitude * 10 + digit;
        return true;
    }

    /// <summary>Validates long, leading-zero, and range-limited UTF-8 decimal tokens that bypass the fast reader.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">The number head.</param>
    /// <param name="firstDigitValue">The digit or minus sign at the start of the token.</param>
    /// <param name="floating">Whether the payload holds decoded binary floating-point bits.</param>
    /// <param name="number">The integer magnitude, or double bits for a floating token.</param>
    /// <returns>The first position beyond the number.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NumberEndSlowUtf8(ref byte source, int length, int start, int firstDigitValue,
        out bool floating, out ulong number)
    {
        int i = start + 1;
        bool negative = firstDigitValue == '-';
        if (negative)
        {
            if (i >= length || (uint)(Unsafe.Add(ref source, i) - '0') > 9)
                InvalidJson(i, "Expected a digit");
            firstDigitValue = Unsafe.Add(ref source, i++);
        }
        ulong mantissa = 0;
        int digits = 1;
        bool overflow = false;
        if (firstDigitValue != '0')
        {
            mantissa = (uint)(firstDigitValue - '0');
            int fastEnd = length - i > 18 ? i + 18 : length;
            while (i < fastEnd)
            {
                uint digit = (uint)(Unsafe.Add(ref source, i) - '0');
                if (digit > 9)
                    break;
                mantissa = mantissa * 10 + digit;
                i++;
            }
            digits += i - (negative ? start + 2 : start + 1);
            if (i == fastEnd && i < length)
            {
                while (i < length)
                {
                    uint digit = (uint)(Unsafe.Add(ref source, i) - '0');
                    if (digit > 9)
                        break;
                    i++;
                    if (!overflow)
                    {
                        if (digits >= 20)
                            overflow = true;
                        else if (digits == 19 &&
                            (mantissa > 1844674407370955161UL ||
                            (mantissa == 1844674407370955161UL && digit > 5)))
                            overflow = true;
                        else
                            mantissa = mantissa * 10 + digit;
                        digits++;
                    }
                }
            }
        }
        // The enclosing loop checks the delimiter, including after a leading zero.
        int integerWidth = i - start;
        if (integerWidth > 308)
        {
            int end = start + LuminPackJsonReader.DocumentNumberSize(
                MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), length - start));
            return DecodeFloatingUtf8(ref source, length, start, end, out floating, out number);
        }
        bool isFloating = false;
        int fractionDigits = 0;
        if (i < length && Unsafe.Add(ref source, i) == '.')
        {
            isFloating = true;
            int fraction = ++i;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && i <= length - 4 && digits <= 15 && !overflow &&
                TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, i), out uint quad))
            {
                mantissa = mantissa * 10000 + quad;
                digits += 4;
                fractionDigits = 4;
                i += 4;
            }
#endif
            while (i < length)
            {
                uint digit = (uint)(Unsafe.Add(ref source, i) - '0');
                if (digit > 9)
                    break;
                if (digits < 19)
                {
                    mantissa = mantissa * 10 + digit;
                    digits++;
                }
                else
                    overflow = true;
                fractionDigits++;
                i++;
            }
            if (i == fraction)
                InvalidJson(i, "Expected digits after the decimal point");
        }
        bool exponentNegative = false;
        int exponent = 0;
        int exponentDigits = 0;
        if (i < length && (Unsafe.Add(ref source, i) | 32) == 'e')
        {
            isFloating = true;
            i++;
            exponentNegative = i < length && Unsafe.Add(ref source, i) == '-';
            if (exponentNegative || (i < length && Unsafe.Add(ref source, i) == '+'))
                i++;
            int firstDigit = i;
            while (i < length)
            {
                uint digit = (uint)(Unsafe.Add(ref source, i) - '0');
                if (digit > 9)
                    break;
                if (exponentDigits < 9)
                    exponent = exponent * 10 + (int)digit;
                exponentDigits++;
                i++;
            }
            if (i == firstDigit)
                InvalidJson(i, "Expected digits in the exponent");
            if (!exponentNegative && (long)integerWidth + exponent > 308)
            {
                int end = start + LuminPackJsonReader.DocumentNumberSize(
                    MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), length - start));
                return DecodeFloatingUtf8(ref source, length, start, end, out floating, out number);
            }
        }
        if (!isFloating)
        {
            if (!overflow && !(negative && mantissa > 1UL << 63))
            {
                floating = false;
                number = mantissa;
                return i;
            }
            return DecodeFloatingUtf8(ref source, length, start, i, out floating, out number);
        }
        if (!overflow && digits <= 19 && exponentDigits <= 3 &&
            LuminPackJsonReader.TryComposeDouble(mantissa, (exponentNegative ? -exponent : exponent) - fractionDigits,
                negative, out double real))
        {
            floating = true;
            number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
            return i;
        }
        return DecodeFloatingUtf8(ref source, length, start, i, out floating, out number);
    }

    /// <summary>Decodes a UTF-8 number through the scalar reader when the short composition path cannot apply.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">The number head.</param>
    /// <param name="end">The complete token end.</param>
    /// <param name="floating">Receives true for the decoded double payload.</param>
    /// <param name="number">Receives the decoded double bits.</param>
    /// <returns>The token end.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DecodeFloatingUtf8(ref byte source, int length, int start, int end,
        out bool floating, out ulong number)
    {
        var token = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), end - start);
        if (!LuminPackJsonReader.TryDocumentNumber(token, out double real))
        {
            _ = LuminPackJsonReader.DocumentNumberSize(
                MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), length - start));
            InvalidJson(end, "JSON number is out of range");
        }
        floating = true;
        number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
        return end;
    }

    /// <summary>Accepts only an exact UTF-8 Boolean or null literal. The caller checks the delimiter.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">The first literal position.</param>
    /// <param name="head">The first byte or end marker.</param>
    /// <returns>The number of consumed bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LiteralLengthUtf8(ref byte source, int length, int start, int head)
    {
        if (BitConverter.IsLittleEndian && start <= length - 4)
        {
            // The first four bytes distinguish "true", "null" and "fals".
            uint word = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, start));
            if (word == 0x65757274 || word == 0x6c6c756e)
                return 4;
            if (word == 0x736c6166 && start <= length - 5 && Unsafe.Add(ref source, start + 4) == 'e')
                return 5;
        }
        else if (!BitConverter.IsLittleEndian)
        {
            var tail = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), length - start);
            if (head == 't' && tail.StartsWith("true"u8))
                return 4;
            if (head == 'f' && tail.StartsWith("false"u8))
                return 5;
            if (head == 'n' && tail.StartsWith("null"u8))
                return 4;
        }
        InvalidJson(start, "Expected a JSON value");
        return 0;
    }
}
