using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Core;

/// <summary>Locates JSON string delimiters without interpreting the encoding or advancing a reader.</summary>
internal static class LuminPackJsonStringScan
{
    /// <summary>Scans a UTF-8 run with the runtime search table when SIMD is available.</summary>
    /// <param name="input">The bounded input bytes.</param>
    /// <returns>The first special byte, or minus one for a literal run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int IndexOfSpecialInRun(ReadOnlySpan<byte> input) =>
#if NET8_0_OR_GREATER
        Vector128.IsHardwareAccelerated ? input.IndexOfAny(NumberCharLookup.Utf8.StringSpecial) :
#endif
        IndexOfSpecial(input);

    /// <summary>Scans a UTF-16 run with the runtime search table when SIMD is available.</summary>
    /// <param name="input">The bounded input characters.</param>
    /// <returns>The first special character, or minus one for a literal run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int IndexOfSpecialInRun(ReadOnlySpan<char> input) =>
#if NET8_0_OR_GREATER
        Vector128.IsHardwareAccelerated ? input.IndexOfAny(NumberCharLookup.Utf16.StringSpecial) :
#endif
        IndexOfSpecial(input);

    /// <summary>Finds the first JSON string sentinel in a UTF-8 window.</summary>
    /// <param name="input">The read-only input window.</param>
    /// <returns>The first special unit, or minus one if all units are literal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int IndexOfSpecial(ReadOnlySpan<byte> input)
    {
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && input.Length < 16)
            return input.IndexOfAny(LuminPackJsonWriter.StringEscapeBytes);
        int length = LiteralLength<byte>(input, 34, 92, 32);
#else
        int length = LuminPackBurst.JsonLiteralLength(input);
        if (length < 0)
            length = LiteralLength<byte>(input, 34, 92, 32);
#endif
        return length == input.Length ? -1 : length;
    }

    /// <summary>Finds the first JSON string sentinel in a UTF-16 window.</summary>
    /// <param name="input">The read-only input window.</param>
    /// <returns>The first special unit, or minus one if all units are literal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int IndexOfSpecial(ReadOnlySpan<char> input)
    {
#if NET8_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
            return Utf16Stop(ref MemoryMarshal.GetReference(input), input.Length);
        if (Vector128.IsHardwareAccelerated && input.Length < 8)
            return input.IndexOfAny(LuminPackJsonWriter.StringEscapeCharacters);
        // A reader window often contains many tokens. Test the nearby units
        // first and use the runtime's long search for a clean prefix.
        int prefix = Vector128.IsHardwareAccelerated ? Math.Min(32, input.Length) : input.Length;
        int length = LiteralLength<ushort>(MemoryMarshal.Cast<char, ushort>(input.Slice(0, prefix)), 34, 92, 32);
        if (length == prefix && input.Length > prefix)
        {
            int next = input.Slice(prefix).IndexOfAny(LuminPackJsonWriter.StringEscapeCharacters);
            return next < 0 ? -1 : prefix + next;
        }
#else
        int length = LuminPackBurst.JsonLiteralLength(input);
        if (length < 0)
            length = LiteralLength<ushort>(MemoryMarshal.Cast<char, ushort>(input), 34, 92, 32);
#endif
        return length == input.Length ? -1 : length;
    }

    /// <summary>Detects quotes, backslashes and controls in one native word of JSON string content.</summary>
    /// <typeparam name="T">Byte or unsigned UTF-16 code unit.</typeparam>
    /// <param name="word">A complete native word of input.</param>
    /// <returns>Zero for literal content. The lowest marked lane is the first stop in little-endian order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static nuint StopMask<T>(nuint word) where T : unmanaged
    {
        unchecked
        {
            nuint ones = Unsafe.SizeOf<T>() == 1 ? (nuint)0x0101010101010101UL : (nuint)0x0001000100010001UL;
            nuint high = ones << (Unsafe.SizeOf<T>() == 1 ? 7 : 15);
            // All three sentinels have a clear high bit. A borrow can mark
            // later lanes as well, so only the first match is authoritative.
            nuint quote = (word ^ (ones * 34)) - ones;
            nuint slash = (word ^ (ones * 92)) - ones;
            nuint control = word - ones * 32;
            return (quote | slash | control) & ~word & high;
        }
    }

    /// <summary>Finds the first quote, backslash or control unit in a bounded window.</summary>
    /// <typeparam name="T">Byte or unsigned UTF-16 code unit.</typeparam>
    /// <param name="input">All units available to the scanner.</param>
    /// <param name="quote">A quote in the lane type.</param>
    /// <param name="slash">A backslash in the lane type.</param>
    /// <param name="space">The first non-control value in the lane type.</param>
    /// <returns>The first matching index, or the window length for a literal run.</returns>
    internal static int LiteralLength<T>(ReadOnlySpan<T> input, T quote, T slash, T space) where T : unmanaged
    {
        ref T first = ref MemoryMarshal.GetReference(input);
        int i = 0;
#if NET8_0_OR_GREATER
        if (Avx512BW.IsSupported && Vector512.IsHardwareAccelerated)
        {
            while (i <= input.Length - Vector512<T>.Count)
            {
                var v = Vector512.LoadUnsafe(ref first, (nuint)i);
                var mask = Vector512.Equals(v, Vector512.Create(quote)) | Vector512.Equals(v, Vector512.Create(slash)) |
                    Vector512.LessThan(v, Vector512.Create(space));
                ulong bits = Vector512.ExtractMostSignificantBits(mask);
                if (bits != 0)
                    return i + BitOperations.TrailingZeroCount(bits);
                i += Vector512<T>.Count;
            }
        }
        if (Avx2.IsSupported && Vector256.IsHardwareAccelerated)
        {
            while (i <= input.Length - Vector256<T>.Count)
            {
                var v = Vector256.LoadUnsafe(ref first, (nuint)i);
                var mask = Vector256.Equals(v, Vector256.Create(quote)) | Vector256.Equals(v, Vector256.Create(slash)) |
                    Vector256.LessThan(v, Vector256.Create(space));
                uint bits = Vector256.ExtractMostSignificantBits(mask);
                if (bits != 0)
                    return i + BitOperations.TrailingZeroCount(bits);
                i += Vector256<T>.Count;
            }
        }
        if (AdvSimd.Arm64.IsSupported && Unsafe.SizeOf<T>() == 2 && input.Length >= 64)
        {
            // The projected Burst scanner receives the whole window.
            // Unsigned saturation keeps non-ASCII units above all three ASCII
            // sentinels, even when their low byte happens to be a quote.
            ref ushort chars = ref Unsafe.As<T, ushort>(ref first);
            while (i <= input.Length - 16)
            {
                var lo = Vector128.LoadUnsafe(ref chars, (nuint)i);
                var hi = Vector128.LoadUnsafe(ref chars, (nuint)(i + 8));
                var v = Vector128.Create(AdvSimd.ExtractNarrowingSaturateLower(lo), AdvSimd.ExtractNarrowingSaturateLower(hi));
                var mask = Vector128.Equals(v, Vector128.Create((byte)'"')) | Vector128.Equals(v, Vector128.Create((byte)'\\')) |
                    Vector128.LessThan(v, Vector128.Create((byte)32));
                if (!Vector128.EqualsAll(mask, Vector128<byte>.Zero))
                    return i + BitOperations.TrailingZeroCount(Vector128.ExtractMostSignificantBits(mask));
                i += 16;
            }
        }
        if (Vector128.IsHardwareAccelerated)
        {
            while (i <= input.Length - Vector128<T>.Count)
            {
                var v = Vector128.LoadUnsafe(ref first, (nuint)i);
                var mask = Vector128.Equals(v, Vector128.Create(quote)) | Vector128.Equals(v, Vector128.Create(slash)) |
                    Vector128.LessThan(v, Vector128.Create(space));
                // Avoid reducing a clean NEON comparison mask to individual lane bits.
                if (!Vector128.EqualsAll(mask, Vector128<T>.Zero))
                    return i + BitOperations.TrailingZeroCount(Vector128.ExtractMostSignificantBits(mask));
                i += Vector128<T>.Count;
            }
        }
        else
#endif
        {
            int width = Unsafe.SizeOf<nuint>() / Unsafe.SizeOf<T>();
            while (i <= input.Length - width)
            {
                nuint word = Unsafe.ReadUnaligned<nuint>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref first, i)));
                nuint mask = StopMask<T>(word);
                if (mask != 0)
                {
#if NET8_0_OR_GREATER
                    if (BitConverter.IsLittleEndian)
                        return i + (BitOperations.TrailingZeroCount(mask) >> (Unsafe.SizeOf<T>() == 1 ? 3 : 4));
#endif
                    break;
                }
                i += width;
            }
        }
        for (; i < input.Length; i++)
        {
            ref T lane = ref Unsafe.Add(ref first, i);
            int value = Unsafe.SizeOf<T>() == 1 ? Unsafe.As<T, byte>(ref lane) : Unsafe.As<T, ushort>(ref lane);
            if (value < 32 || value == '"' || value == '\\')
                break;
        }
        return i;
    }

#if NET8_0_OR_GREATER
    /// <summary>Labels the exact lanes that require JSON escaping.</summary>
    /// <param name="block">Eight in-range code units.</param>
    /// <returns>All bits set in each exceptional lane.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> Utf16SpecialLanes(Vector128<ushort> block) =>
        Vector128.LessThan(block, Vector128.Create((ushort)32)) |
        Vector128.Equals(block, Vector128.Create((ushort)LuminPackJsonWriter.Quote)) |
        Vector128.Equals(block, Vector128.Create((ushort)LuminPackJsonWriter.Backslash));

    /// <summary>Locates a UTF-16 delimiter, escape or control in a bounded accelerated window.</summary>
    /// <param name="start">The first code unit in the window.</param>
    /// <param name="length">The number of complete code units available.</param>
    /// <returns>The first special offset, or minus one when all code units are literal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Utf16Stop(ref char start, int length)
    {
        int index = 0;
        ref ushort from = ref Unsafe.As<char, ushort>(ref start);
        for (; index <= length - 8; index += 8)
        {
            var data = Vector128.LoadUnsafe(ref from, (nuint)(uint)index);
            var mask = Utf16SpecialLanes(data);
            if (AdvSimd.Arm64.IsSupported)
            {
                // Each comparison produces all zeroes or all ones. Keep one byte per lane.
                ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(mask, 8).AsUInt64().ToScalar();
                if (flags != 0)
                    return index + (BitOperations.TrailingZeroCount(flags) >> 3);
            }
            else if (mask != Vector128<ushort>.Zero)
                return index + BitOperations.TrailingZeroCount(mask.ExtractMostSignificantBits());
        }
        for (; index < length; index++)
        {
            char c = Unsafe.Add(ref start, index);
            if (c < ' ' || c is '"' or '\\')
                return index;
        }
        return -1;
    }
#endif
}
