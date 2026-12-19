#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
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
            if (length >= 4 && Unsafe.Add(ref content, length) == '"')
            {
                value = WidenAscii(ref content, length);
                consumed = offset + length + 1;
            }
            else
            {
                Advance(offset - 1);
                value = ReadFreshUtf8<TOptions>();
                input = ref Current;
                remaining = Remaining;
                consumed = 0;
            }
            if (append == null)
                items[count] = value;
            else
                append.Add(value);
            count++;
            if ((append == null && count == items.Length) || remaining - consumed < 18 ||
                Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, consumed)) != 0x222c)
                break;
            offset = consumed + 2;
        } while (true);
        if (consumed != 0)
            Advance(consumed);
        CompleteValue();
        return count;
    }
}
#endif
