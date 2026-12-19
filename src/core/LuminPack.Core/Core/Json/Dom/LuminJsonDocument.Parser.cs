using System.Buffers;
#if NET8_0_OR_GREATER
using System.Numerics;
#endif
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Builds an index and releases its working storage on every unsuccessful exit.</summary>
    /// <typeparam name="T">Byte for UTF-8, char for UTF-16.</typeparam>
    /// <param name="input">The complete document.</param>
    /// <param name="maxDepth">Maximum nesting, with nonpositive values unbounded.</param>
    /// <param name="pooled">Whether the result may retain its working array.</param>
    /// <param name="parentDepth">The number of enclosing containers for a selected reader value, or minus one for a document.</param>
    /// <returns>The completed index.</returns>
    private static Row[] Index<T>(ReadOnlySpan<T> input, int maxDepth, bool pooled, int parentDepth = -1) where T : unmanaged
    {
        ReadOnlySpan<T> full = input;
        if ((uint)input.Length > Row.MaxLength)
        {
            if (parentDepth < 0)
                LuminPackExceptionHelper.ThrowFormatException("JSON document exceeds the supported input length.");
            // A selected value may be followed by a remaining buffer window
            // beyond the row length limit. Only its own subtree must fit;
            // parsing stops at the selected value and the boundary below
            // still checks the first unit after it in the full window.
            input = input.Slice(0, Row.MaxLength);
        }
        // A scalar only needs one row even when the source is a multi-megabyte
        // string or a selected value followed by a large sibling.
        int cap = parentDepth < 0 ? 65536 : 256;
        int initial = input.Length <= 16384
            ? Math.Min(cap, Math.Max(4, 1 + input.Length / 4))
            : EstimateRowCapacity(input, cap);
        if (input.Length > 64 && Unit(ref MemoryMarshal.GetReference(input), 0) is > ' ' and not ('{' or '['))
            initial = 3;
        Row[] rows = ArrayPool<Row>.Shared.Rent(initial);
        bool keep = false;
        try
        {
            int startDepth = Math.Max(0, parentDepth);
            int count = typeof(T) == typeof(byte)
                ? ParseValueUtf8(MemoryMarshal.AsBytes(input), ref rows, maxDepth, startDepth)
                : ParseValue(input, ref rows, maxDepth, startDepth);
            Row root = LuminPackMarshal.GetNotNullArrayReference(rows);
            int end = root.Start + root.Length;
            ref T source = ref MemoryMarshal.GetReference(full);
            if (parentDepth < 0)
            {
                if (end < full.Length && Head(ref source, full.Length, ref end) != -1)
                    InvalidJson(end, "Unexpected data after the top-level JSON value");
            }
            else if (root.Start != 0 || (end < full.Length &&
                Unit(ref source, end) is not (',' or '}' or ']' or ' ' or '\t' or '\n' or '\r')))
                InvalidJson(end, "Invalid selected JSON value boundary");
            if (!pooled)
            {
                var owned = LuminPackMarshal.AllocateUninitializedArray<Row>(count);
                rows.AsSpan(0, count).CopyTo(owned);
                return owned;
            }
            keep = true;
            return rows;
        }
        finally
        {
            if (!keep)
                ArrayPool<Row>.Shared.Return(rows);
        }
    }

    /// <summary>Estimates an initial row lease capacity from structural density.</summary>
    /// <typeparam name="T">Byte for UTF-8, char for UTF-16.</typeparam>
    /// <param name="input">The bounded source window longer than the short-document threshold.</param>
    /// <param name="cap">The maximum lease size for this kind of capture.</param>
    /// <returns>A capacity covering the expected row count without leasing an oversized bucket.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EstimateRowCapacity<T>(ReadOnlySpan<T> input, int cap) where T : unmanaged
    {
        int length = input.Length;
        // Structural separators and openings approximate the row count in a few
        // short windows across the input. The old byte-per-row ceiling stays in
        // force so strings containing separators cannot inflate the first lease.
        const int WindowLength = 64;
        const int WindowCount = 4;
        ref T source = ref MemoryMarshal.GetReference(input);
        long proxies = 0;
        int span = length - WindowLength;
        for (int window = 0; window < WindowCount; window++)
        {
            int start = (int)((long)span * (2 * window + 1) / (2 * WindowCount));
            int end = start + WindowLength;
            for (int i = start; i < end; i++)
            {
                int unit = Unit(ref source, i);
                if (unit is ',' or ':')
                    proxies++;
                else if (unit is '{' or '[')
                    proxies += 2;
            }
        }
        long estimate = proxies * length / (WindowLength * WindowCount) + 1;
        int maximum = Math.Min(cap, 4 + length / 4);
        return (int)Math.Min(maximum, estimate < 4 ? 4 : estimate);
    }

    /// <summary>Indexes exactly one JSON value. Unfinished container rows form the parser stack.</summary>
    /// <typeparam name="T">The physical code unit.</typeparam>
    /// <param name="input">The bounded source window.</param>
    /// <param name="rows">The growable metadata lease.</param>
    /// <param name="maxDepth">The configured nesting limit.</param>
    /// <param name="depth">The validated depth outside this value.</param>
    /// <returns>The initialized row count.</returns>
#if NET8_0_OR_GREATER
    // Keep the state machine optimized once. Inlining it into each caller
    // gives the same token loop conflicting profiles and code layouts.
    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
#endif
    private static int ParseValue<T>(ReadOnlySpan<T> input, ref Row[] rows, int maxDepth, int depth) where T : unmanaged
    {
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        ref T source = ref MemoryMarshal.GetReference(input);
        int position = 0;
        int used = 0;
        int parent = -1;
        int capacity = rows.Length - 3;
        int children = 0;
        bool inObject = false;
        int head = Head(ref source, input.Length, ref position);

        while (true)
        {
            // Reserve a possible property row and both rows of a container together.
            if (used > capacity)
            {
                Grow(ref rows, used, input.Length, position);
                capacity = rows.Length - 3;
                first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
            }
            if (inObject)
            {
                if (head != '"')
                    InvalidJson(position, "Expected a quoted property name");
                Unsafe.Add(ref first, used++) = StringRow(input, ref position);
                if (position <= input.Length - 2 && Unit(ref source, position) == ':')
                {
                    head = Unit(ref source, ++position);
                    if (head <= ' ')
                    {
                        if (head == ' ')
                            position++;
                        head = Head(ref source, input.Length, ref position);
                    }
                }
                else
                {
                    if (Head(ref source, input.Length, ref position) != ':')
                        InvalidJson(position, "Expected ':' after a property name");
                    position++;
                    head = Head(ref source, input.Length, ref position);
                }
            }

            int start = position;
            if (head == '"')
                Unsafe.Add(ref first, used++) = StringRow(input, ref position);
            else if ((uint)(head - '0') <= 9 || head == '-')
            {
                int inlineCount = 0;
                while (true)
                {
                    position = NumberEnd(input, start, head, out bool floating, out ulong number);
                    RowKind kind = floating ? RowKind.Floating :
                        head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
                    Unsafe.Add(ref first, used++) = Row.Token(start, position - start, kind, number);
                    // Continue a compact run only if another row and the next head are both available.
                    if (inObject || parent < 0 || used > capacity || position > input.Length - 2 ||
                        Unit(ref source, position) != ',')
                        break;
                    head = Unit(ref source, position + 1);
                    if ((uint)(head - '0') > 9 && head != '-')
                        break;
                    children++;
                    start = position + 1;
                    if (++inlineCount >= 2)
                    {
                        var run = new NumberRunState
                        {
                            Rows = rows,
                            Capacity = capacity,
                            Used = used,
                            Position = position,
                            Children = children
                        };
                        ParseNumberRun(input, ref run, start, head);
                        rows = run.Rows;
                        capacity = run.Capacity;
                        used = run.Used;
                        position = run.Position;
                        children = run.Children;
                        first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
                        break;
                    }
                }
            }
            else if (head is '[' or '{')
            {
                position++;
                LuminPackJsonPolicy.CheckDepth(++depth, maxDepth);
                // Save the enclosing frame in the slots that will hold the extent
                // and count. A resize can move these rows without fixing pointers.
                Unsafe.Add(ref first, used) = new Row(~start, (uint)parent);
                Unsafe.Add(ref first, used + 1) = new Row(children, inObject ? 1u : 0u);
                parent = used;
                used += 2;
                children = 0;
                inObject = head == '{';
                head = Head(ref source, input.Length, ref position);
                if (head != (inObject ? '}' : ']'))
                    continue;
                goto Close;
            }
            else
            {
                int length = LiteralLength(input, start, head);
                Unsafe.Add(ref first, used++) = Row.Token(start, length, RowKind.Literal);
                position += length;
            }

        Complete:
            if (parent < 0)
                return used;
            children++;
            head = Head(ref source, input.Length, ref position);
            if (head == ',')
            {
                position++;
                head = Head(ref source, input.Length, ref position);
                continue;
            }
            if (head != (inObject ? '}' : ']'))
                InvalidJson(position, "Expected a comma or matching JSON container end");

        Close:
            // Only an opening pair reserved above can install a parent. Neither
            // the input nor any public API supplies metadata offsets.
            position++;
            Row open = Unsafe.Add(ref first, parent);
            Row frame = Unsafe.Add(ref first, parent + 1);
            Unsafe.Add(ref first, parent) = Row.ContainerRow(open.Start, position - open.Start, inObject);
            Unsafe.Add(ref first, parent + 1) = Row.Link(used, children);
            parent = (int)open.Meta;
            children = frame.Offset;
            inObject = frame.Meta != 0;
            depth--;
            goto Complete;
        }
    }

    private struct NumberRunState
    {
        internal Row[] Rows;
        internal int Capacity;
        internal int Used;
        internal int Position;
        internal int Children;
    }

    /// <summary>Parses one number or a compact comma-separated number run directly into rows.</summary>
    /// <typeparam name="T">The physical code unit.</typeparam>
    /// <param name="input">The full source.</param>
    /// <param name="state">Row lease and row/position/child counters updated in place.</param>
    /// <param name="start">First code unit of the first number.</param>
    /// <param name="head">First digit or minus sign of the first number.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ParseNumberRun<T>(ReadOnlySpan<T> input, ref NumberRunState state,
        int start, int head) where T : unmanaged
    {
        Row[] rows = state.Rows;
        ref Row first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
        ref T source = ref MemoryMarshal.GetReference(input);
        int localUsed = state.Used;
        int localPosition = state.Position;
        int localCapacity = state.Capacity;
        int localChildren = state.Children;
        while (true)
        {
            localPosition = NumberEnd(input, start, head, out bool floating, out ulong number);
            if (localUsed > localCapacity)
            {
                Grow(ref rows, localUsed, input.Length, localPosition);
                localCapacity = rows.Length - 3;
                first = ref LuminPackMarshal.GetNotNullArrayReference(rows);
            }
            RowKind kind = floating ? RowKind.Floating :
                head == '-' ? RowKind.IntegerNegative : RowKind.IntegerPositive;
            Unsafe.Add(ref first, localUsed++) = Row.Token(start, localPosition - start, kind, number);
            // Continue a compact run only if another row and the next head are both available.
            if (localUsed > localCapacity || localPosition > input.Length - 2 ||
                Unit(ref source, localPosition) != ',')
                break;
            head = Unit(ref source, localPosition + 1);
            if ((uint)(head - '0') > 9 && head != '-')
                break;
            localChildren++;
            start = localPosition + 1;
        }
        state.Rows = rows;
        state.Used = localUsed;
        state.Position = localPosition;
        state.Capacity = localCapacity;
        state.Children = localChildren;
    }

    /// <summary>Reads one code unit inside a caller-validated range without narrowing UTF-16 to ASCII.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="source">The start of the input.</param>
    /// <param name="index">A position proven less than the input length.</param>
    /// <returns>The unsigned code unit value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Unit<T>(ref T source, int index) where T : unmanaged
    {
        ref T unit = ref Unsafe.Add(ref source, index);
        return typeof(T) == typeof(byte) ? Unsafe.As<T, byte>(ref unit) : Unsafe.As<T, char>(ref unit);
    }

    /// <summary>Finds the next token head, skipping only JSON whitespace.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="source">The first code unit.</param>
    /// <param name="length">The available unit count.</param>
    /// <param name="position">Receives the first non-whitespace position.</param>
    /// <returns>The next code unit or minus one at the end.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Head<T>(ref T source, int length, ref int position) where T : unmanaged
    {
        int i = position;
        if ((uint)i >= (uint)length)
            return -1;
        int head = Unit(ref source, i);
        if (head > ' ')
            return head;
        position = SkipSpace(ref source, length, i);
        return (uint)position < (uint)length ? Unit(ref source, position) : -1;
    }

    /// <summary>Skips JSON spacing away from the compact token path.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="source">The first code unit.</param>
    /// <param name="length">The available unit count.</param>
    /// <param name="position">First possible whitespace character.</param>
    /// <returns>The next token position or the end of the input.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SkipSpace<T>(ref T source, int length, int position) where T : unmanaged
    {
        int head = Unit(ref source, position);
        if (head is '\n' or ' ')
            position++;
        if (typeof(T) == typeof(byte) && IntPtr.Size == 8)
        {
            while (position <= length - 8 &&
                Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, position))) == 0x2020202020202020UL)
                position += 8;
        }
        while (position < length && Unit(ref source, position) is ' ' or '\n' or '\r' or '\t')
            position++;
        return position;
    }

    /// <summary>Records the complete quoted token, retaining the escape flag without decoding it.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="input">The full source.</param>
    /// <param name="position">The opening quote on entry and the next unit on success.</param>
    /// <returns>The new token row.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Row StringRow<T>(ReadOnlySpan<T> input, ref int position) where T : unmanaged
    {
        int start = position;
        var tail = input.Slice(start + 1);
#if NET8_0_OR_GREATER
        if (typeof(T) == typeof(byte))
        {
            int shortLength = LuminPackJsonReader.ShortDocumentString(MemoryMarshal.AsBytes(tail));
            if (shortLength != 0)
            {
                position = start + Math.Abs(shortLength);
                return Row.Token(start, Math.Abs(shortLength),
                    shortLength < 0 ? RowKind.EscapedString : RowKind.PlainString);
            }
        }
#endif
        int size = typeof(T) == typeof(byte)
            ? LuminPackJsonReader.DocumentStringSize(MemoryMarshal.AsBytes(tail))
            : LuminPackJsonReader.DocumentStringSize(MemoryMarshal.Cast<T, char>(tail));
        int length = Math.Abs(size);
        position = start + length;
        return Row.Token(start, length, size < 0 ? RowKind.EscapedString : RowKind.PlainString);
    }

    /// <summary>Validates decimal grammar and decodes the token into the row payload.</summary>
    /// <remarks>The fast scanner follows the structure of yyjson's number reader; see docs/yyjson-LICENSE.txt.</remarks>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="input">The full source.</param>
    /// <param name="start">The number head.</param>
    /// <param name="firstDigitValue">The digit or minus sign at the start of the token.</param>
    /// <param name="floating">Whether the payload holds decoded binary floating-point bits.</param>
    /// <param name="number">The integer magnitude, or double bits for a floating token.</param>
    /// <returns>The first position beyond the number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NumberEnd<T>(ReadOnlySpan<T> input, int start, int firstDigitValue,
        out bool floating, out ulong number) where T : unmanaged
    {
        ref T source = ref MemoryMarshal.GetReference(input);
        bool negative = firstDigitValue == '-';
        int digitStart = negative ? start + 1 : start;
        int first = Unit(ref source, digitStart);
        if ((uint)(first - '0') > 9)
        {
            if (negative)
                InvalidJson(digitStart, "Expected a digit");
            return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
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
            next = cur < input.Length ? Unit(ref source, cur) : -1;
        }
        else
        {
            sig = (uint)(first - '0');
            digits = 1;
            cur = digitStart + 1;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && digitStart <= input.Length - 4 &&
                LuminPackJsonReader.TryReadDigitQuad(
                    ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, digitStart)),
                    typeof(T) == typeof(byte) ? 1 : 2, out uint initial))
            {
                sig = initial;
                digits = 4;
                cur = digitStart + 4;
            }
#endif
            while (true)
            {
                if (cur >= input.Length)
                {
                    next = -1;
                    break;
                }
                int unit = Unit(ref source, cur);
                uint d = (uint)(unit - '0');
                if (d > 9)
                {
                    next = unit;
                    break;
                }
                if (digits >= 18)
                    return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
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
            if (cur >= input.Length || (uint)(Unit(ref source, cur) - '0') > 9)
                InvalidJson(cur, "Expected digits after the decimal point");
            if (digits > 14)
                return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
            bool fractionQuad = false;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && cur <= input.Length - 4 &&
                LuminPackJsonReader.TryReadDigitQuad(
                    ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, cur)),
                    typeof(T) == typeof(byte) ? 1 : 2, out uint fraction))
            {
                sig = sig * 10000 + fraction;
                digits += 4;
                fractionDigits = 4;
                cur += 4;
                fractionQuad = true;
                while (digits <= 14 && cur <= input.Length - 4 &&
                    (uint)(Unit(ref source, cur) - '0') <= 9 &&
                    LuminPackJsonReader.TryReadDigitQuad(
                        ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, cur)),
                        typeof(T) == typeof(byte) ? 1 : 2, out uint more))
                {
                    sig = sig * 10000 + more;
                    digits += 4;
                    fractionDigits += 4;
                    cur += 4;
                }
            }
#endif
            if (!fractionQuad)
            {
                uint d = (uint)(Unit(ref source, cur) - '0');
                sig = sig * 10 + d;
                digits++;
                fractionDigits++;
                cur++;
            }
            while (true)
            {
                if (cur >= input.Length)
                {
                    next = -1;
                    break;
                }
                int unit = Unit(ref source, cur);
                uint d = (uint)(unit - '0');
                if (d > 9)
                {
                    next = unit;
                    break;
                }
                if (digits >= 18)
                    return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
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
            if (cur < input.Length && Unit(ref source, cur) == '-')
            {
                exponentNegative = true;
                cur++;
            }
            else if (cur < input.Length && Unit(ref source, cur) == '+')
                cur++;
            int firstExponentDigit = cur;
            int exponentDigits = 0;
            while (cur < input.Length)
            {
                uint d = (uint)(Unit(ref source, cur) - '0');
                if (d > 9)
                    break;
                if (exponentDigits >= 3)
                    return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
                exponent = exponent * 10 + (int)d;
                exponentDigits++;
                cur++;
            }
            if (cur == firstExponentDigit)
                InvalidJson(cur, "Expected digits in the exponent");
            if (!exponentNegative && (long)digits + exponent > 308)
                return NumberEndSlow(input, start, firstDigitValue, out floating, out number);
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
        return DecodeFloating(input, start, cur, out floating, out number);
    }

    /// <summary>Validates long, leading-zero, and range-limited decimal tokens that bypass the fast reader.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="input">The full source.</param>
    /// <param name="start">The number head.</param>
    /// <param name="firstDigitValue">The digit or minus sign at the start of the token.</param>
    /// <param name="floating">Whether the payload holds decoded binary floating-point bits.</param>
    /// <param name="number">The integer magnitude, or double bits for a floating token.</param>
    /// <returns>The first position beyond the number.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NumberEndSlow<T>(ReadOnlySpan<T> input, int start, int firstDigitValue,
        out bool floating, out ulong number) where T : unmanaged
    {
        ref T source = ref MemoryMarshal.GetReference(input);
        int i = start + 1;
        bool negative = firstDigitValue == '-';
        if (negative)
        {
            if (i == input.Length || (uint)(Unit(ref source, i) - '0') > 9)
                InvalidJson(i, "Expected a digit");
            firstDigitValue = Unit(ref source, i++);
        }
        ulong mantissa = 0;
        int digits = 1;
        bool overflow = false;
        if (firstDigitValue != '0')
        {
            mantissa = (uint)(firstDigitValue - '0');
            int fastEnd = input.Length - i > 18 ? i + 18 : input.Length;
            while (i < fastEnd)
            {
                uint digit = (uint)(Unit(ref source, i) - '0');
                if (digit > 9)
                    break;
                mantissa = mantissa * 10 + digit;
                i++;
            }
            digits += i - (negative ? start + 2 : start + 1);
            if (i == fastEnd && i < input.Length)
            {
                while (i < input.Length)
                {
                    uint digit = (uint)(Unit(ref source, i) - '0');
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
            int end = start + LuminPackJsonReader.DocumentNumberSize(input.Slice(start));
            return DecodeFloating(input, start, end, out floating, out number);
        }
        bool isFloating = false;
        int fractionDigits = 0;
        if (i < input.Length && Unit(ref source, i) == '.')
        {
            isFloating = true;
            int fraction = ++i;
#if NET8_0_OR_GREATER
            if (BitConverter.IsLittleEndian && i <= input.Length - 4 && digits <= 15 && !overflow &&
                LuminPackJsonReader.TryReadDigitQuad(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref source, i)),
                    typeof(T) == typeof(byte) ? 1 : 2, out uint quad))
            {
                mantissa = mantissa * 10000 + quad;
                digits += 4;
                fractionDigits = 4;
                i += 4;
            }
#endif
            while (i < input.Length)
            {
                uint digit = (uint)(Unit(ref source, i) - '0');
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
        if (i < input.Length && (Unit(ref source, i) | 32) == 'e')
        {
            isFloating = true;
            i++;
            exponentNegative = i < input.Length && Unit(ref source, i) == '-';
            if (exponentNegative || (i < input.Length && Unit(ref source, i) == '+'))
                i++;
            int firstDigit = i;
            while (i < input.Length)
            {
                uint digit = (uint)(Unit(ref source, i) - '0');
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
                int end = start + LuminPackJsonReader.DocumentNumberSize(input.Slice(start));
                return DecodeFloating(input, start, end, out floating, out number);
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
            return DecodeFloating(input, start, i, out floating, out number);
        }
        if (!overflow && digits <= 19 && exponentDigits <= 3 &&
            LuminPackJsonReader.TryComposeDouble(mantissa, (exponentNegative ? -exponent : exponent) - fractionDigits,
                negative, out double real))
        {
            floating = true;
            number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
            return i;
        }
        return DecodeFloating(input, start, i, out floating, out number);
    }

    /// <summary>Decodes a number through the scalar reader when the short composition path cannot apply.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="input">The full source.</param>
    /// <param name="start">The number head.</param>
    /// <param name="end">The complete token end.</param>
    /// <param name="floating">Receives true for the decoded double payload.</param>
    /// <param name="number">Receives the decoded double bits.</param>
    /// <returns>The token end.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DecodeFloating<T>(ReadOnlySpan<T> input, int start, int end,
        out bool floating, out ulong number) where T : unmanaged
    {
        if (!LuminPackJsonReader.TryDocumentNumber(input.Slice(start, end - start), out double real))
        {
            _ = LuminPackJsonReader.DocumentNumberSize(input.Slice(start));
            InvalidJson(end, "JSON number is out of range");
        }
        floating = true;
        number = unchecked((ulong)BitConverter.DoubleToInt64Bits(real));
        return end;
    }

    /// <summary>Accepts only an exact Boolean or null literal. The caller checks the delimiter.</summary>
    /// <typeparam name="T">The document code unit.</typeparam>
    /// <param name="input">The complete source.</param>
    /// <param name="start">The first literal position.</param>
    /// <param name="head">The first unit or end marker.</param>
    /// <returns>The number of consumed units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LiteralLength<T>(ReadOnlySpan<T> input, int start, int head) where T : unmanaged
    {
        var tail = input.Slice(start);
        if (typeof(T) == typeof(byte))
        {
            var bytes = MemoryMarshal.AsBytes(tail);
            if (head == 't' && bytes.StartsWith("true"u8))
                return 4;
            if (head == 'f' && bytes.StartsWith("false"u8))
                return 5;
            if (head == 'n' && bytes.StartsWith("null"u8))
                return 4;
        }
        else
        {
            var chars = MemoryMarshal.Cast<T, char>(tail);
            if (head == 't' && chars.StartsWith("true".AsSpan()))
                return 4;
            if (head == 'f' && chars.StartsWith("false".AsSpan()))
                return 5;
            if (head == 'n' && chars.StartsWith("null".AsSpan()))
                return 4;
        }
        InvalidJson(start, "Expected a JSON value");
        return 0;
    }

    /// <summary>Replaces a full index lease, preserving only initialized rows.</summary>
    /// <param name="rows">The current lease.</param>
    /// <param name="used">The initialized prefix.</param>
    /// <param name="length">Available code units.</param>
    /// <param name="position">Current parsing position.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Grow(ref Row[] rows, int used, int length, int position)
    {
        int size = checked(Math.Max(used + 3, used + used / 2));
        // Once the initial cap is reached, use observed row density to avoid
        // another large copy. Bound the estimate even for a dense prefix.
        if (rows.Length == 65536 && position > 0)
            size = Math.Max(size, (int)Math.Min(262144, (long)length * used / position));
        var replacement = ArrayPool<Row>.Shared.Rent(size);
        rows.AsSpan(0, used).CopyTo(replacement);
        ArrayPool<Row>.Shared.Return(rows);
        rows = replacement;
    }

    /// <summary>Reports an invalid grammar transition at the original code unit offset.</summary>
    /// <param name="position">The offending unit.</param>
    /// <param name="message">The expected grammar.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InvalidJson(int position, string message) =>
        LuminPackExceptionHelper.ThrowFormatException($"{message} at offset {position}.");
}
