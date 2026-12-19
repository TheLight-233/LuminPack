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
    /// <summary>Reads consecutive short ASCII strings into uninitialized array staging slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">Unused slots in the current lease.</param>
    /// <returns>The completed prefix length, or zero with the selected token unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadFreshStringRun<TOptions>(scoped Span<string> items) where TOptions : struct, ILuminPackOptions =>
        ReadFreshStringRunCore<TOptions>(items, null);

    /// <summary>Appends consecutive short ASCII strings after all reusable list slots.</summary>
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
            // One vector proves the complete literal up to the first sentinel. The next
            // separator stays unconsumed until the following string also succeeds.
            ref byte content = ref Unsafe.Add(ref input, offset);
            var stop = Utf8AsciiStops(Vector128.LoadUnsafe(ref content));
            int length = AdvSimd.Arm64.IsSupported
                ? BitOperations.TrailingZeroCount(AdvSimd.ShiftRightLogicalNarrowingLower(stop.AsUInt16(), 4).AsUInt64().ToScalar()) >> 2
                : BitOperations.TrailingZeroCount(stop.ExtractMostSignificantBits());
            if ((uint)(length - 4) > 11 || Unsafe.Add(ref content, length) != '"')
                break;
            string value = WidenAscii(ref content, length);
            if (append == null)
                items[count] = value;
            else
                append.Add(value);
            count++;
            consumed = offset + length + 1;
            if ((append == null && count == items.Length) || remaining - consumed < 18 ||
                Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, consumed)) != 0x222c)
                break;
            offset = consumed + 2;
        } while (true);
        if (count != 0)
        {
            Advance(consumed);
            CompleteValue();
        }
        return count;
    }
}
#endif
