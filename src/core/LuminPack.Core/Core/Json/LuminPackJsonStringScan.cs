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
    /// <summary>Finds the first JSON string sentinel in a UTF-8 window.</summary>
    /// <param name="input">The read-only input window.</param>
    /// <returns>The first special unit, or minus one if all units are literal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int IndexOfSpecial(ReadOnlySpan<byte> input)
    {
#if NET8_0_OR_GREATER
        if (!Vector128.IsHardwareAccelerated || input.Length < 16)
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
        if (!Vector128.IsHardwareAccelerated || input.Length < 8)
            return input.IndexOfAny(LuminPackJsonWriter.StringEscapeCharacters);
        // A reader window often contains many tokens. Test the nearby units
        // first and use the runtime's long search for a clean prefix.
        int prefix = Math.Min(32, input.Length);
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
#endif
        for (; i < input.Length; i++)
        {
            ref T lane = ref Unsafe.Add(ref first, i);
            int value = Unsafe.SizeOf<T>() == 1 ? Unsafe.As<T, byte>(ref lane) : Unsafe.As<T, ushort>(ref lane);
            if (value < 32 || value == '"' || value == '\\')
                break;
        }
        return i;
    }
}
