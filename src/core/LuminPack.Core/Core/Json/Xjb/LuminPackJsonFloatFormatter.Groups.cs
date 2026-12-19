#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Core;

internal static partial class LuminPackJsonFloatFormatter
{
    private const ulong EightZeroes = 0x3030303030303030UL;

    // yyjson's write_f64_raw / write_u64_len_16_to_17_trim and their binary32
    // counterparts keep the untrimmed coefficient. Xjb supplies those digits here.
    // Fold zero removal into the ASCII groups and keep every store in the result.

    /// <summary>Packs exactly eight digits from two padded groups in little-endian byte order.</summary>
    /// <param name="value">The group below 100,000,000.</param>
    /// <returns>Eight ASCII bytes, including any leading zeroes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong EightDigits(uint value)
    {
        uint high = value / 10_000u;
        uint low = value - high * 10_000u;
        return LuminPackJsonNumberFormatter.GetFourDigits(high) |
            (ulong)LuminPackJsonNumberFormatter.GetFourDigits(low) << 32;
    }

    /// <summary>Inserts a point and returns the first eight bytes of the resulting nine.</summary>
    /// <param name="group">The eight input bytes.</param>
    /// <param name="index">The point position from zero to seven.</param>
    /// <returns>The packed prefix.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong InsertPoint(ulong group, int index)
    {
        int shift = index * 8;
        ulong mask = ulong.MaxValue << shift;
        return (group & ~mask) | ((group & mask) << 8) | ((ulong)'.' << shift);
    }

    /// <summary>Writes a scientific suffix in the remaining part of a checked grouped output window.</summary>
    /// <param name="dest">Five available bytes following the significand in the 24- or 16-byte window.</param>
    /// <param name="exponent">A finite leading decimal exponent between -324 and 308.</param>
    /// <returns>Four bytes for a two-digit exponent, or five for a three-digit exponent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteGroupedExponent(ref byte dest, int exponent)
    {
        int sign = exponent >> 31;
        uint magnitude = (uint)((exponent ^ sign) - sign);
        int extra = magnitude >= 100 ? 1 : 0;
        // Place a zero-padded quad against the true end. The exponent
        // marker and sign replace one or two of its leading zeroes.
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref dest, extra), LuminPackJsonNumberFormatter.GetFourDigits(magnitude));
        // Little-endian "E+" or "E-" for a sign mask of zero or -1.
        Unsafe.WriteUnaligned(ref dest, (ushort)(0x2b45 - (sign << 9)));
        return 4 + extra;
    }

    /// <summary>Emits an exactly integral magnitude in the historical plain-number range.</summary>
    /// <param name="dest">The unsigned output window.</param>
    /// <param name="value">The exact nonnegative integer.</param>
    /// <returns>The digit count.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteIntegralDigits(Span<byte> dest, ulong value)
    {
        // The packed four-byte head fits the logical result from 1000 onwards.
        if (value < 10)
        {
            dest[0] = (byte)('0' + value);
            return 1;
        }
        return value >= 1000 && value <= uint.MaxValue
            ? LuminPackJsonNumberFormatter.WriteUInt32(dest, (uint)value)
            : WriteDigitsUtf8(dest, value);
    }

    /// <summary>Writes a finite double into a complete little-endian output window.</summary>
    /// <param name="dest">At least 24 writable bytes.</param>
    /// <param name="value">The finite value.</param>
    /// <returns>The exact output length.</returns>
    private static int WriteGroupedDouble(Span<byte> dest, double value)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(value);
        ulong absBits = bits & 0x7FFF_FFFF_FFFF_FFFFUL;
        ulong exponent = absBits >> 52;
        bool legacyRange = exponent - DoubleLegacyLowExponent <= 64;
        if (legacyRange)
        {
            double magnitude = Math.Abs(value);
            if (magnitude == Math.Floor(magnitude))
            {
                int sign = (int)(bits >> 63);
                dest[0] = (byte)'-';
                return sign + WriteIntegralDigits(dest.Slice(sign), (ulong)magnitude);
            }
            if (TryWriteShortDecimalUtf8(dest, magnitude, absBits, exponent, (long)bits < 0,
                DoubleLegacyLowExponent, 15, false, out int written))
                return written;
        }

        XjbFloat64.ConvertUntrimmed(absBits, out ulong digits, out int exponent10);
        if (digits - 1_000_000_000_000_000UL < 99_000_000_000_000_000UL)
        {
            uint head = (uint)(digits / 100_000_000UL);
            uint tail = (uint)(digits - (ulong)head * 100_000_000UL);
            if (tail != 0)
                return WriteDoubleGroups(dest, bits, digits, head, tail, exponent10, legacyRange);

            digits = head;
            exponent10 += 8;
        }

        // Zero, small subnormals and coefficients with a complete group of zeroes.
        if (digits != 0)
            XjbUIntMath.NormalizeDecimal(ref digits, ref exponent10);
        return EmitUtf8(dest, digits, exponent10, (long)bits < 0, legacyRange, false);
    }

    /// <summary>Places the decimal point in two groups of eight digits and an optional leading digit.</summary>
    /// <param name="dest">The complete output window.</param>
    /// <param name="bits">The original value bits, including the sign.</param>
    /// <param name="digits">The untrimmed 16- or 17-digit coefficient.</param>
    /// <param name="head">The leading eight or nine digits.</param>
    /// <param name="tail">The nonzero last group, including leading zeroes.</param>
    /// <param name="exponent10">The untrimmed decimal exponent.</param>
    /// <param name="legacyRange">Whether to allow the extended fixed-notation range.</param>
    /// <returns>The exact output length.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteDoubleGroups(Span<byte> dest, ulong bits, ulong digits, uint head, uint tail,
        int exponent10, bool legacyRange)
    {
        // As in yyjson, split the high nine digits into a five-digit
        // group and a padded quad. The first group has one optional digit.
        uint leading = head / 10_000u;
        uint top = leading / 10_000u;
        int extra = digits >= 10_000_000_000_000_000UL ? 1 : 0;
        ulong low = EightDigits(tail);
        // The final group is nonzero, so trimming removes at most seven bytes.
        int trim = BitOperations.LeadingZeroCount(low ^ EightZeroes) >> 3;
        int point = 16 + extra + exponent10;
        bool scientific = UseScientificNotation(legacyRange, exponent10 + trim, point, false);
        int dot = scientific ? 1 : point;
        ulong high = LuminPackJsonNumberFormatter.GetFourDigits(leading - top * 10_000u) |
            (ulong)LuminPackJsonNumberFormatter.GetFourDigits(head - leading * 10_000u) << 32;
        dest[0] = (byte)'-';
        int start = (int)(bits >> 63);
        if (dot <= 0)
        {
            // At least nine significant digits follow the prefix.
            int prefix = 2 - dot;
            if (prefix > 8)
                dest.Slice(start, prefix).Fill((byte)'0');
            else
                Unsafe.WriteUnaligned(ref dest[start], EightZeroes);
            dest[start + 1] = (byte)'.';
            start += prefix;
            dest[start] = (byte)('0' + top);
            start += extra;
            Unsafe.WriteUnaligned(ref dest[start + 8 - trim], low << (trim * 8));
            Unsafe.WriteUnaligned(ref dest[start], high);
            return start + 16 - trim;
        }

        dest[start] = (byte)('0' + top);
        start += extra;
        ref byte output = ref Unsafe.Add(ref MemoryMarshal.GetReference(dest), start);
        int position = dot - extra;
        if (position < 8)
        {
            // Pin the last store to the true end. The overlapping head restores
            // the eighth high digit shifted by the point, then replaces its prefix.
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 9 - trim), low << (trim * 8));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 1), high);
            Unsafe.WriteUnaligned(ref output, InsertPoint(high, position));
            int end = start + 17 - trim;
            return scientific ? end + WriteGroupedExponent(ref dest[end], point - 1) : end;
        }

        if (position < 16 - trim)
        {
            // The low group grows to nine bytes before trimming. Its last digit
            // comes from the original group because the point precedes that digit.
            ulong prefix = InsertPoint(low, position - 8);
            int left = trim * 8;
            ulong last = ((low << left) & 0xff00000000000000UL) | ((prefix << left) >> 8);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 9 - trim), last);
            Unsafe.Add(ref output, 8) = (byte)prefix;
            Unsafe.WriteUnaligned(ref output, high);
            return start + 17 - trim;
        }

        // The fixed integral form has at most 17 digits. Restore any required
        // zeroes from the untrimmed coefficient, plus at most one extra zero.
        int tailDigits = position - 8;
        if (tailDigits > 8)
        {
            Unsafe.Add(ref output, 16) = (byte)'0';
            tailDigits = 8;
        }
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, tailDigits), low << (8 * (8 - tailDigits)));
        Unsafe.WriteUnaligned(ref output, high);
        return start + position;
    }

    /// <summary>Writes a finite single into a complete little-endian output window.</summary>
    /// <param name="dest">At least 16 writable bytes.</param>
    /// <param name="value">The finite value.</param>
    /// <returns>The exact output length.</returns>
    private static int WriteGroupedFloat(Span<byte> dest, float value)
    {
        uint bits = BitConverter.SingleToUInt32Bits(value);
        uint absBits = bits & 0x7FFF_FFFFu;
        uint exponent = absBits >> 23;
        float magnitude = Math.Abs(value);
        if (magnitude < 16_777_216f && magnitude == MathF.Floor(magnitude))
        {
            int sign = (int)(bits >> 31);
            dest[0] = (byte)'-';
            return sign + WriteIntegralDigits(dest.Slice(sign), (uint)magnitude);
        }

        XjbFloat32.ConvertUntrimmed(absBits, out ulong digits, out int exponent10);
        bool legacyRange = exponent - FloatLegacyLowExponent <= 64u;
        if (digits - 1_000_000UL < 999_000_000UL)
        {
            uint coefficient = (uint)digits;
            uint lead = coefficient / 100_000_000u;
            int count = 7 + (coefficient >= 10_000_000u ? 1 : 0) + (coefficient >= 100_000_000u ? 1 : 0);
            ulong group = EightDigits(coefficient - lead * 100_000_000u);
            int trim = BitOperations.LeadingZeroCount(group ^ EightZeroes) >> 3;
            int length = count - trim;
            int point = count + exponent10;
            bool scientific = UseScientificNotation(legacyRange, exponent10 + trim, point, true);
            int dot = scientific ? 1 : point;
            if (dot < length && dot < 8)
            {
                // Keep the first eight bytes for insertion and the original group
                // for any suffix that moves beyond the end of that register.
                ulong head = count == 9 ? (group << 8) | ((uint)'0' + lead) : group >> (8 * (8 - count));
                dest[0] = (byte)'-';
                int start = (int)(bits >> 31);
                if (dot <= 0)
                {
                    dest[start] = (byte)'0';
                    dest[start + 1] = (byte)'.';
                    if (dot < 0)
                        dest.Slice(start + 2, -dot).Fill((byte)'0');
                    start += 2 - dot;
                }
                else
                {
                    head = InsertPoint(head, dot);
                    length++;
                }
                WriteFloatDigits(ref dest[start], head, group, length, trim);
                int end = start + length;
                return scientific ? end + WriteGroupedExponent(ref dest[end], point - 1) : end;
            }
        }

        if (digits != 0)
            XjbUIntMath.NormalizeDecimal(ref digits, ref exponent10);
        return EmitUtf8(dest, digits, exponent10, (int)bits < 0, legacyRange, true);
    }

    /// <summary>Writes one through ten bytes with overlapping stores bounded by the exact length.</summary>
    /// <param name="output">The first output byte.</param>
    /// <param name="head">The first eight bytes with any decimal point already inserted.</param>
    /// <param name="group">The original last eight digits before trimming and point insertion.</param>
    /// <param name="length">The number of result bytes.</param>
    /// <param name="trim">The number of discarded low digits.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteFloatDigits(ref byte output, ulong head, ulong group, int length, int trim)
    {
        if (length >= 8)
        {
            // At least seven digits remain, so at most two were trimmed.
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, length - 4), (uint)(group >> (8 * (4 - trim))));
            Unsafe.WriteUnaligned(ref output, head);
        }
        else if (length >= 4)
        {
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, length - 4), (uint)(head >> (8 * (length - 4))));
            Unsafe.WriteUnaligned(ref output, (uint)head);
        }
        else if (length >= 2)
        {
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, length - 2), (ushort)(head >> (8 * (length - 2))));
            Unsafe.WriteUnaligned(ref output, (ushort)head);
        }
        else
            output = (byte)head;
    }
}
#endif
