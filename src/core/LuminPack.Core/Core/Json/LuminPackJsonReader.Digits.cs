using System;
using System.Runtime.CompilerServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads sixteen decimal digits from complete little-endian byte or UTF-16 windows.</summary>
    /// <param name="source">First digit.</param><param name="step">Bytes per code unit.</param>
    /// <param name="value">Unsigned magnitude.</param><returns>Whether every unit is an ASCII digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadSixteenDigits(ref byte source, int step, out ulong value)
    {
#if NETSTANDARD2_1
        if (LuminPackBurst.TryJsonDigits(ref source, step, -1, out value))
            return true;
#endif
#if NET8_0_OR_GREATER
        if ((AdvSimd.Arm64.IsSupported && Dp.IsSupported) || (Ssse3.IsSupported && Sse2.IsSupported))
        {
            var bytes = Vector128.LoadUnsafe(ref source);
            if (step == 2)
            {
                var upper = Vector128.LoadUnsafe(ref source, 16);
                bytes = AdvSimd.Arm64.IsSupported
                    ? AdvSimd.ExtractNarrowingSaturateUpper(AdvSimd.ExtractNarrowingSaturateLower(bytes.AsUInt16()), upper.AsUInt16())
                    : Sse2.PackUnsignedSaturate(bytes.AsInt16(), upper.AsInt16());
            }
            return TryReduceSixteen(bytes - Vector128.Create((byte)'0'), out value);
        }
#endif
        value = 0;
        if (step == 1 && Unsafe.SizeOf<IntPtr>() == 8)
        {
            if (!TryReadEightDigits(ref source, out uint upper) ||
                !TryReadEightDigits(ref Unsafe.Add(ref source, 8), out uint lower))
                return false;
            value = upper * 100000000UL + lower;
            return true;
        }
        if (!TryReadDigitQuad(ref source, step, out uint a) ||
            !TryReadDigitQuad(ref Unsafe.Add(ref source, 4 * step), step, out uint b) ||
            !TryReadDigitQuad(ref Unsafe.Add(ref source, 8 * step), step, out uint c) ||
            !TryReadDigitQuad(ref Unsafe.Add(ref source, 12 * step), step, out uint d))
            return false;
        value = (a * 10000UL + b) * 100000000UL + c * 10000UL + d;
        return true;
    }

    /// <summary>Removes a known decimal point from a bounded seventeen-byte window.</summary>
    /// <param name="input">First byte of the window.</param>
    /// <param name="point">Point position inside the first sixteen bytes.</param>
    /// <param name="value">Sixteen decimal digits.</param><returns>Whether every remaining byte is a digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReadDecimalBlock(ref byte input, int point, out ulong value)
    {
#if NETSTANDARD2_1
        if (LuminPackBurst.TryJsonDigits(ref input, 1, point, out value))
            return true;
#endif
#if NET8_0_OR_GREATER
        if ((AdvSimd.Arm64.IsSupported && Dp.IsSupported) || (Ssse3.IsSupported && Sse2.IsSupported))
        {
            var lanes = Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
            var digits = Vector128.ConditionalSelect(Vector128.LessThan(lanes, Vector128.Create((byte)point)),
                Vector128.LoadUnsafe(ref input), Vector128.LoadUnsafe(ref input, 1));
            return TryReduceSixteen(digits - Vector128.Create((byte)'0'), out value);
        }
#endif
        // Only the word containing the point needs to merge the two overlapping windows.
        ulong mask = (1UL << ((point & 7) * 8)) - 1;
        ulong first = LuminPackReader.Read<ulong>(ref input);
        ulong second = LuminPackReader.Read<ulong>(ref Unsafe.Add(ref input, 9));
        if (point < 8)
            first = (first & mask) | (LuminPackReader.Read<ulong>(ref Unsafe.Add(ref input, 1)) & ~mask);
        else
            second = (LuminPackReader.Read<ulong>(ref Unsafe.Add(ref input, 8)) & mask) | (second & ~mask);

        value = 0;
        if (!TryReduceEight(first, out uint high) || !TryReduceEight(second, out uint low))
            return false;
        value = high * 100000000UL + low;
        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Validates and reduces a vector after subtracting the ASCII bias.</summary>
    /// <param name="digits">Sixteen unbiased lanes.</param><param name="value">Decimal magnitude.</param>
    /// <returns>Whether every byte represents a digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReduceSixteen(Vector128<byte> digits, out ulong value)
    {
        if (Vector128.GreaterThanAny(digits, Vector128.Create((byte)9)))
        {
            value = 0;
            return false;
        }

        if (AdvSimd.Arm64.IsSupported && Dp.IsSupported)
        {
            value = ReduceSixteenDigitsArm64(digits);
            return true;
        }

        // No intermediate can saturate: a pair is <= 99, a quad <= 9999.
        var pairs = Ssse3.MultiplyAddAdjacent(digits, Vector128.Create((short)0x010a).AsSByte());
        var quads = Sse2.MultiplyAddAdjacent(pairs, Vector128.Create(0x00010064).AsInt16());
        var halves = Sse2.MultiplyAddAdjacent(Sse2.PackSignedSaturate(quads, quads), Vector128.Create(0x00012710).AsInt16());
        value = (uint)halves.GetElement(0) * 100000000UL + (uint)halves.GetElement(1);
        return true;
    }

    /// <summary>Reduces one complete little-endian decimal block using four byte dot products.</summary>
    /// <param name="digits">Sixteen validated digits with the ASCII bias removed.</param>
    /// <returns>The unsigned decimal magnitude.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReduceSixteenDigitsArm64(Vector128<byte> digits)
    {
        // Each UDOT lane computes four digits. Split 1000 into 10 * 100 so both
        // factors and each scaled digit fit in a byte. Sixteen digits fit in UInt64.
        var scaled = AdvSimd.Multiply(digits, Vector128.Create((ushort)0x010a).AsByte());
        var groups = Dp.DotProduct(Vector128<uint>.Zero, scaled, Vector128.Create(0x01016464u).AsByte());
        var weighted = groups * Vector128.Create(10000u, 1u, 10000u, 1u);
        var parts = AdvSimd.Arm64.AddPairwise(weighted, weighted);
        return parts.ToScalar() * 100000000UL + parts.GetElement(1);
    }
#endif

    /// <summary>Checks eight little-endian UTF-8 bytes before combining pairs, groups of four and the result.</summary>
    /// <param name="source">The start of eight available bytes.</param>
    /// <param name="value">The decimal value on success.</param>
    /// <returns>Whether all eight bytes are digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadEightDigits(ref byte source, out uint value)
        => TryReduceEight(LuminPackReader.Read<ulong>(ref source), out value);

    /// <summary>Verifies eight ASCII lanes before weighting the adjacent pairs.</summary>
    /// <param name="word">Eight packed bytes in little-endian order.</param>
    /// <param name="value">The eight-digit value.</param><returns>Whether every byte is a digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReduceEight(ulong word, out uint value)
    {
        ulong digits = unchecked(word - 0x3030303030303030UL);
        if (((digits | unchecked(digits + 0x0606060606060606UL)) & 0xF0F0F0F0F0F0F0F0UL) != 0)
        {
            value = 0;
            return false;
        }
        ulong pairs = (digits & 0x00FF00FF00FF00FFUL) * 10 + ((digits >> 8) & 0x00FF00FF00FF00FFUL);
        ulong quads = (pairs & 0x0000FFFF0000FFFFUL) * 100 + ((pairs >> 16) & 0x0000FFFF0000FFFFUL);
        value = unchecked((uint)quads) * 10000 + (uint)(quads >> 32);
        return true;
    }

    /// <summary>Checks four bounded ASCII code units and combines the two decimal pairs.</summary>
    /// <param name="source">The first code unit of the checked four-unit window.</param>
    /// <param name="step">The document code unit width in bytes.</param>
    /// <param name="value">The four decimal digits on success.</param>
    /// <returns>Whether each lane was an ASCII digit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryReadDigitQuad(ref byte source, int step, out uint value)
    {
        value = 0;
        if (step == 1)
        {
            uint digits = unchecked(LuminPackReader.Read<uint>(ref source) - 0x30303030u);
            if (((digits | unchecked(digits + 0x06060606u)) & 0xF0F0F0F0u) != 0)
                return false;
            uint pairs = (digits & 0x00FF00FFu) * 10 + ((digits >> 8) & 0x00FF00FFu);
            value = (pairs & 0xFF) * 100 + (pairs >> 16);
        }
        else
        {
            ulong digits = unchecked(LuminPackReader.Read<ulong>(ref source) - 0x0030003000300030UL);
            if (((digits | unchecked(digits + 0x0006000600060006UL)) & 0xFFF0FFF0FFF0FFF0UL) != 0)
                return false;
            ulong pairs = (digits & 0x0000FFFF0000FFFFUL) * 10 + ((digits >> 16) & 0x0000FFFF0000FFFFUL);
            value = unchecked((uint)pairs) * 100 + (uint)(pairs >> 32);
        }
        return true;
    }
}
