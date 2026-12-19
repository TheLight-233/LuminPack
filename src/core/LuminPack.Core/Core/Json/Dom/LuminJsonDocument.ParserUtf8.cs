using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Indexes exactly one UTF-8 JSON value using a pointer cursor and byte-specialized kernels.</summary>
    /// <param name="input">The bounded source window.</param>
    /// <param name="rows">The growable metadata lease.</param>
    /// <param name="maxDepth">The configured nesting limit.</param>
    /// <param name="depth">The validated depth outside this value.</param>
    /// <returns>The initialized row count.</returns>
#if NET8_0_OR_GREATER
    // Keep the byte loop optimized once. Inlining it into each caller gives
    // the same token loop conflicting profiles and code layouts.
    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
#endif
    private static int ParseValueUtf8(ReadOnlySpan<byte> input, ref Row[] rows, int maxDepth, int depth)
    {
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
        int head = HeadUtf8(ref source, length, ref position);
        goto Value;

    ArrayValue:
        if (used + 3 > rows.Length)
        {
            Grow(ref rows, used, length, position);
            first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        }
        goto Value;

    ObjectKey:
        // Reserve a possible property row and both rows of a container together.
        if (used + 3 > rows.Length)
        {
            Grow(ref rows, used, length, position);
            first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        }
        if (head != '"')
            InvalidJson(position, "Expected a quoted property name");
        Unsafe.Add(ref first, used++) = StringRowUtf8(ref source, length, ref position);
        if (position <= length - 2 && Unsafe.Add(ref source, position) == ':')
        {
            head = Unsafe.Add(ref source, ++position);
            if (head <= ' ')
            {
                if (head == ' ')
                    position++;
                head = HeadUtf8(ref source, length, ref position);
            }
        }
        else
        {
            if (HeadUtf8(ref source, length, ref position) != ':')
                InvalidJson(position, "Expected ':' after a property name");
            position++;
            head = HeadUtf8(ref source, length, ref position);
        }

    Value:
        int start = position;
        if (head == '"')
        {
            Unsafe.Add(ref first, used++) = StringRowUtf8(ref source, length, ref position);
        }
        else if ((uint)(head - '0') <= 9 || head == '-')
        {
            int inlineCount = 0;
            while (true)
            {
            {
                int p = start;
                bool negative = head == '-';
                ulong sig;
                int digits;
                int nextUnit = -1;
                if ((uint)(head - '1') <= 8)
                {
                    sig = (uint)(head - '0');
                    digits = 1;
                    p = start + 1;
                    while (p < length)
                    {
                        int unit = Unsafe.Add(ref source, p);
                        uint d = (uint)(unit - '0');
                        if (d > 9)
                        {
                            nextUnit = unit;
                            break;
                        }
                        if (digits >= 18)
                            goto NumberFallback;
                        sig = sig * 10 + d;
                        digits++;
                        p++;
                    }
                }
                else
                {
                    int firstDigit = head;
                    if (negative)
                    {
                        p++;
                        if (p >= length)
                            goto NumberFallback;
                        firstDigit = Unsafe.Add(ref source, p);
                    }
                    if ((uint)(firstDigit - '0') > 9)
                        goto NumberFallback;
                    if (firstDigit == '0')
                    {
                        sig = 0;
                        digits = 1;
                        p++;
                        nextUnit = p < length ? Unsafe.Add(ref source, p) : -1;
                    }
                    else
                    {
                        sig = (uint)(firstDigit - '0');
                        digits = 1;
                        p++;
                        while (p < length)
                        {
                            int unit = Unsafe.Add(ref source, p);
                            uint d = (uint)(unit - '0');
                            if (d > 9)
                            {
                                nextUnit = unit;
                                break;
                            }
                            if (digits >= 18)
                                goto NumberFallback;
                            sig = sig * 10 + d;
                            digits++;
                            p++;
                        }
                    }
                }
                if (nextUnit == '.')
                {
                            p++;
                            if (p >= length)
                                goto NumberFallback;
                            int fractionUnit = Unsafe.Add(ref source, p);
                            if ((uint)(fractionUnit - '0') > 9 || digits > 14)
                                goto NumberFallback;
                            int fractionDigits = 0;
                            bool fractionQuad = false;
#if NET8_0_OR_GREATER
                            if (BitConverter.IsLittleEndian && p <= length - 4 &&
                                TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, p), out uint fraction))
                            {
                                sig = sig * 10000 + fraction;
                                digits += 4;
                                fractionDigits = 4;
                                p += 4;
                                fractionQuad = true;
                                if (p < length && (uint)(Unsafe.Add(ref source, p) - '0') <= 9)
                                {
                                    if (IntPtr.Size == 8)
                                    {
                                        while (digits <= 10 && p <= length - 8 &&
                                            TryReadDigitOctUtf8(ref Unsafe.Add(ref source, p), out ulong oct))
                                        {
                                            sig = sig * 100000000UL + oct;
                                            digits += 8;
                                            fractionDigits += 8;
                                            p += 8;
                                        }
                                    }
                                    while (digits <= 14 && p <= length - 4 &&
                                        (uint)(Unsafe.Add(ref source, p) - '0') <= 9 &&
                                        TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, p), out uint more))
                                    {
                                        sig = sig * 10000 + more;
                                        digits += 4;
                                        fractionDigits += 4;
                                        p += 4;
                                    }
                                }
                            }
#endif
                            if (!fractionQuad)
                            {
                                sig = sig * 10 + (uint)(fractionUnit - '0');
                                digits++;
                                fractionDigits = 1;
                                p++;
                            }
                            while (p < length)
                            {
                                uint d = (uint)(Unsafe.Add(ref source, p) - '0');
                                if (d > 9)
                                    break;
                                if (digits >= 18)
                                    goto NumberFallback;
                                sig = sig * 10 + d;
                                digits++;
                                fractionDigits++;
                                p++;
                            }
                            bool exponentNegative = false;
                            int exponent = 0;
                            if (p < length && (Unsafe.Add(ref source, p) | 32) == 'e')
                            {
                                p++;
                                if (p < length && Unsafe.Add(ref source, p) == '-')
                                {
                                    exponentNegative = true;
                                    p++;
                                }
                                else if (p < length && Unsafe.Add(ref source, p) == '+')
                                    p++;
                                int exponentStart = p;
                                int exponentDigits = 0;
                                while (p < length)
                                {
                                    uint d = (uint)(Unsafe.Add(ref source, p) - '0');
                                    if (d > 9)
                                        break;
                                    if (exponentDigits >= 3)
                                        goto NumberFallback;
                                    exponent = exponent * 10 + (int)d;
                                    exponentDigits++;
                                    p++;
                                }
                                if (p == exponentStart)
                                    goto NumberFallback;
                                if (!exponentNegative && (long)digits + exponent > 308)
                                    goto NumberFallback;
                            }
                            if (LuminPackJsonReader.TryComposeDouble(sig,
                                (exponentNegative ? -exponent : exponent) - fractionDigits, negative, out double real))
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
                goto NumberInlineDone;
            }
        NumberFallback:
            if ((container & 1) == 0 && parent >= 0)
            {
                int baseChildren = container >> 1;
                ulong run = ParseNumberRunUtf8(ref rows, ref source, length, start, head, used, baseChildren);
                position = (int)(run >> 32);
                int children = (int)(uint)run;
                used += children - baseChildren + 1;
                container = children << 1;
                first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
            }
            else
            {
                position = ParseNumberRowUtf8(ref Unsafe.Add(ref first, used++), ref source, length, start, head);
            }
            break;
        NumberInlineDone:
            if ((container & 1) != 0 || parent < 0 || used + 3 > rows.Length ||
                position > length - 2 || Unsafe.Add(ref source, position) != ',')
                break;
            head = Unsafe.Add(ref source, position + 1);
            if ((uint)(head - '0') > 9 && head != '-')
                break;
            container += 2;
            start = position + 1;
            if (++inlineCount >= 2)
            {
                int baseChildren = container >> 1;
                ulong run = ParseNumberRunUtf8(ref rows, ref source, length, start, head, used, baseChildren);
                position = (int)(run >> 32);
                int children = (int)(uint)run;
                used += children - baseChildren + 1;
                container = children << 1;
                first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
                break;
            }
            }
        }
        else if (head is '[' or '{')
        {
            position++;
            depthLimit += 1;
            LuminPackJsonPolicy.CheckDepth((int)(uint)depthLimit, (int)(depthLimit >> 32));
            // Keep the enclosing frame in the reserved container slot:
            // offset stores the start, meta the parent index and the numeric
            // payload keeps the enclosing packed child count and object bit.
            bool objectOpen = head == '{';
            Unsafe.Add(ref first, used) = new Row(~start, (uint)parent, (uint)container);
            parent = used;
            used += 2;
            container = objectOpen ? 1 : 0;
            head = HeadUtf8(ref source, length, ref position);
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
        if (parent < 0)
            return used;
        container += 2;
        if (position < length)
        {
            int next = Unsafe.Add(ref source, position);
            if (next == ',')
            {
                position++;
                head = HeadUtf8(ref source, length, ref position);
                if ((container & 1) != 0)
                    goto ObjectKey;
                goto ArrayValue;
            }
            if (next == ((container & 1) != 0 ? '}' : ']'))
                goto Close;
            if (next > ' ')
                InvalidJson(position, "Expected a comma or matching JSON container end");
        }
        head = HeadUtf8(ref source, length, ref position);
        if (head == ',')
        {
            position++;
            head = HeadUtf8(ref source, length, ref position);
            if ((container & 1) != 0)
                goto ObjectKey;
            goto ArrayValue;
        }
        if (head != ((container & 1) != 0 ? '}' : ']'))
            InvalidJson(position, "Expected a comma or matching JSON container end");

    Close:
        position++;
        Row open = Unsafe.Add(ref first, parent);
        int openStart = open.Start;
        int openParent = (int)open.Meta;
        int savedContainer = (int)(uint)open.Number;
        bool closingObject = (container & 1) != 0;
        Unsafe.Add(ref first, parent) = Row.ContainerRow(openStart, position - openStart, closingObject);
        Unsafe.Add(ref first, parent + 1) = Row.Link(used, container >> 1);
        parent = openParent;
        container = savedContainer;
        depthLimit -= 1;
        goto Complete;
    }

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
        int end = NumberEndUtf8(ref source, length, start, head, out bool floating, out ulong number);
        RowKind kind = floating ? RowKind.Floating :
            head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
        destination = Row.Token(start, end - start, kind, number);
        return end;
    }

    /// <summary>Parses a compact UTF-8 array number run directly into rows.</summary>
    /// <param name="rows">The growable metadata lease.</param>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="start">First code unit of the first number.</param>
    /// <param name="head">First digit or minus sign of the first number.</param>
    /// <param name="used">Next free row index.</param>
    /// <param name="children">Child count already committed before this run.</param>
    /// <returns>The final position in the high word and the child count in the low word.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ParseNumberRunUtf8(ref Row[] rows, ref byte source, int length,
        int start, int head, int used, int children)
    {
        Row[] localRows = rows;
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(localRows);
        int localUsed = used;
        int localPosition;
        int localChildren = children;
        while (true)
        {
            localPosition = NumberEndUtf8(ref source, length, start, head, out bool floating, out ulong number);
            if (localUsed + 3 > localRows.Length)
            {
                Grow(ref localRows, localUsed, length, localPosition);
                first = ref LuminPackMarshal.GetNotNullArrayReference(localRows);
            }
            RowKind kind = floating ? RowKind.Floating :
                head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
            Unsafe.Add(ref first, localUsed++) = Row.Token(start, localPosition - start, kind, number);
            // Continue a compact run only if another row and the next head are both available.
            if (localUsed + 3 > localRows.Length || localPosition > length - 2 ||
                Unsafe.Add(ref source, localPosition) != ',')
                break;
            head = Unsafe.Add(ref source, localPosition + 1);
            if ((uint)(head - '0') > 9 && head != '-')
                break;
            localChildren++;
            start = localPosition + 1;
        }
        rows = localRows;
        return ((ulong)(uint)localPosition << 32) | (uint)localChildren;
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

    /// <summary>Records the complete quoted UTF-8 token, retaining the escape flag without decoding it.</summary>
    /// <param name="source">The start of the bounded source window.</param>
    /// <param name="length">The bounded source length.</param>
    /// <param name="position">The opening quote on entry and the next byte on success.</param>
    /// <returns>The new token row.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Row StringRowUtf8(ref byte source, int length, ref int position)
    {
        int start = position;
        var tail = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start + 1), length - start - 1);
#if NET8_0_OR_GREATER
        int shortLength = LuminPackJsonReader.ShortDocumentString(tail);
        if (shortLength != 0)
        {
            int tokenLength = shortLength < 0 ? -shortLength : shortLength;
            position = start + tokenLength;
            return Row.Token(start, tokenLength,
                shortLength < 0 ? RowKind.EscapedString : RowKind.PlainString);
        }
#endif
        int size = LuminPackJsonReader.DocumentStringSize(tail);
        int fullLength = size < 0 ? -size : size;
        position = start + fullLength;
        return Row.Token(start, fullLength, size < 0 ? RowKind.EscapedString : RowKind.PlainString);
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
        bool negative = firstDigitValue == '-';
        int digitStart = negative ? start + 1 : start;
        int first;
        if ((uint)digitStart >= (uint)length)
        {
            if (negative)
                InvalidJson(digitStart, "Expected a digit");
            return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
        }
        first = Unsafe.Add(ref source, digitStart);
        if ((uint)(first - '0') > 9)
        {
            if (negative)
                InvalidJson(digitStart, "Expected a digit");
            return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
        }
        ulong sig;
        int digits;
        int cur;
        int next;
        if (first == '0')
        {
            sig = 0;
            digits = 1;
            cur = digitStart + 1;
            next = cur < length ? Unsafe.Add(ref source, cur) : -1;
        }
        else
        {
            sig = (uint)(first - '0');
            digits = 1;
            cur = digitStart + 1;
            bool wide = false;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && digitStart <= length - 4 &&
                TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, digitStart), out uint initial))
            {
                sig = initial;
                digits = 4;
                cur = digitStart + 4;
                wide = true;
            }
#endif
            while (true)
            {
                if (cur >= length)
                {
                    next = -1;
                    break;
                }
                int unit = Unsafe.Add(ref source, cur);
                uint d = (uint)(unit - '0');
                if (d > 9)
                {
                    next = unit;
                    break;
                }
                if (digits >= 18)
                    return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
#if NET8_0_OR_GREATER
                if (wide)
                {
                    if (IntPtr.Size == 8 && digits <= 10 && cur <= length - 8 &&
                        TryReadDigitOctUtf8(ref Unsafe.Add(ref source, cur), out ulong moreOct))
                    {
                        sig = sig * 100000000UL + moreOct;
                        digits += 8;
                        cur += 8;
                        continue;
                    }
                    if (digits <= 14 && cur <= length - 4 &&
                        TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, cur), out uint moreQuad))
                    {
                        sig = sig * 10000 + moreQuad;
                        digits += 4;
                        cur += 4;
                        continue;
                    }
                }
#endif
                sig = sig * 10 + d;
                digits++;
                cur++;
            }
        }
        bool isFloating = false;
        int fractionDigits = 0;
        if (next == '.')
        {
            isFloating = true;
            cur++;
            if (cur >= length || (uint)(Unsafe.Add(ref source, cur) - '0') > 9)
                InvalidJson(cur, "Expected digits after the decimal point");
            if (digits > 14)
                return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
            bool fractionQuad = false;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && cur <= length - 4 &&
                TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, cur), out uint fraction))
            {
                sig = sig * 10000 + fraction;
                digits += 4;
                fractionDigits = 4;
                cur += 4;
                fractionQuad = true;
                if (cur < length && (uint)(Unsafe.Add(ref source, cur) - '0') <= 9)
                {
                    if (IntPtr.Size == 8)
                    {
                        while (digits <= 10 && cur <= length - 8 &&
                            TryReadDigitOctUtf8(ref Unsafe.Add(ref source, cur), out ulong more))
                        {
                            sig = sig * 100000000UL + more;
                            digits += 8;
                            fractionDigits += 8;
                            cur += 8;
                        }
                    }
                    while (digits <= 14 && cur <= length - 4 &&
                        (uint)(Unsafe.Add(ref source, cur) - '0') <= 9 &&
                        TryReadDigitQuadUtf8(ref Unsafe.Add(ref source, cur), out uint more))
                    {
                        sig = sig * 10000 + more;
                        digits += 4;
                        fractionDigits += 4;
                        cur += 4;
                    }
                }
            }
#endif
            if (!fractionQuad)
            {
                uint d = (uint)(Unsafe.Add(ref source, cur) - '0');
                sig = sig * 10 + d;
                digits++;
                fractionDigits++;
                cur++;
            }
            while (true)
            {
                if (cur >= length)
                {
                    next = -1;
                    break;
                }
                int unit = Unsafe.Add(ref source, cur);
                uint d = (uint)(unit - '0');
                if (d > 9)
                {
                    next = unit;
                    break;
                }
                if (digits >= 18)
                    return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
                sig = sig * 10 + d;
                digits++;
                fractionDigits++;
                cur++;
            }
        }
        bool exponentNegative = false;
        int exponent = 0;
        if (next is 'e' or 'E')
        {
            isFloating = true;
            cur++;
            if (cur < length && Unsafe.Add(ref source, cur) == '-')
            {
                exponentNegative = true;
                cur++;
            }
            else if (cur < length && Unsafe.Add(ref source, cur) == '+')
                cur++;
            int firstExponentDigit = cur;
            int exponentDigits = 0;
            while (cur < length)
            {
                uint d = (uint)(Unsafe.Add(ref source, cur) - '0');
                if (d > 9)
                    break;
                if (exponentDigits >= 3)
                    return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
                exponent = exponent * 10 + (int)d;
                exponentDigits++;
                cur++;
            }
            if (cur == firstExponentDigit)
                InvalidJson(cur, "Expected digits in the exponent");
            if (!exponentNegative && (long)digits + exponent > 308)
                return NumberEndSlowUtf8(ref source, length, start, firstDigitValue, out floating, out number);
        }
        if (!isFloating)
        {
            floating = false;
            number = sig;
            return cur;
        }
        if (LuminPackJsonReader.TryComposeDouble(sig,
            (exponentNegative ? -exponent : exponent) - fractionDigits, negative, out double real))
        {
            floating = true;
            number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
            return cur;
        }
        return DecodeFloatingUtf8(ref source, length, start, cur, out floating, out number);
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
        var tail = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref source, start), length - start);
        if (head == 't' && tail.StartsWith("true"u8))
            return 4;
        if (head == 'f' && tail.StartsWith("false"u8))
            return 5;
        if (head == 'n' && tail.StartsWith("null"u8))
            return 4;
        InvalidJson(start, "Expected a JSON value");
        return 0;
    }
}
