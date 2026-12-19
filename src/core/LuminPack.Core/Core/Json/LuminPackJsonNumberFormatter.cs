using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET5_0_OR_GREATER
using System.Numerics;
#endif

namespace LuminPack.Core
{
    /// <summary>
    /// JSON UTF-8 numeric fast paths
    /// </summary>
    internal static class LuminPackJsonNumberFormatter
    {
        /// <summary>Provides packed4 lut functionality.</summary>
        private sealed class Packed4Lut
        {
            internal readonly uint[] Packed;
            internal readonly byte[] Lengths;

            /// <summary>Initializes a new instance of <c>Packed4Lut</c>.</summary>
            /// <param name="count">The number of entries involved in the operation.</param>
            internal Packed4Lut(int count)
            {
                Packed = new uint[count];
                Lengths = new byte[count];
                for (int i = 0; i < 10 && i < count; i++)
                {
                    Packed[i] = (uint)('0' + i);
                    Lengths[i] = 1;
                }

                for (int i = 10; i < count; i++)
                {
                    int prefix = i / 10;
                    int length = Lengths[prefix];
                    uint lastDigit = (uint)('0' + (i - prefix * 10));
                    Packed[i] = Packed[prefix] | (lastDigit << (length * 8));
                    Lengths[i] = (byte)(length + 1);
                }
            }
        }

        // Dedicated working sets used by the winning candidates.
        private static readonly Packed4Lut s_lut129 = new(129);
        private static readonly Packed4Lut s_lut256 = new(256);
        private static readonly Packed4Lut s_lut1K = new(1024);
        private static readonly Packed4Lut s_lut10K = new(10_000);
        private static readonly byte[] s_digitPairs = BuildDigitPairs();

        /// <summary>Performs the build digit pairs step for the current operation.</summary>
        /// <returns>The result of the operation.</returns>
        private static byte[] BuildDigitPairs()
        {
            var pairs = new byte[200];
            for (int i = 0; i < 100; i++)
            {
                pairs[i << 1] = (byte)('0' + i / 10);
                pairs[(i << 1) + 1] = (byte)('0' + i % 10);
            }
            return pairs;
        }

        /// <summary>Writes packed4 to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="lut">The lut used by this operation.</param>
        /// <param name="index">The position at which the operation starts.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WritePacked4(Span<byte> dest, Packed4Lut lut, int index)
        {
            Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(dest), lut.Packed[index]);
            return lut.Lengths[index];
        }

        // -----------------------------------------------------------------
        // byte / sbyte
        // -----------------------------------------------------------------

        /// <summary>Writes byte to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteByte(Span<byte> dest, byte value)
            => WritePacked4(dest, s_lut256, value);

        /// <summary>Writes s byte to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteSByte(Span<byte> dest, sbyte value)
        {
            if (value >= 0)
                return WritePacked4(dest, s_lut129, value);

            dest[0] = (byte)'-';
            int magnitude = -value;
            return 1 + WritePacked4(dest[1..], s_lut129, magnitude);
        }

        // -----------------------------------------------------------------
        // short / ushort
        // -----------------------------------------------------------------

        // Final benchmark winner for ushort: 0..9999 LUT, DotNet fallback.
        /// <summary>Writes u short to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteUShort(Span<byte> dest, ushort value)
        {
            if (value < 10_000)
                return WritePacked4(dest, s_lut10K, value);

            Utf8Formatter.TryFormat(value, dest, out int written);
            return written;
        }

        // Final benchmark winner for short: 1K LUT + 32-bit pair formatter fallback.
        /// <summary>Writes short to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteShort(Span<byte> dest, short value)
        {
            bool negative = value < 0;
            uint magnitude = negative ? (uint)(-(int)value) : (uint)value;

            if (magnitude < 1024u)
            {
                int pos = 0;
                if (negative)
                    dest[pos++] = (byte)'-';

                pos += WritePacked4(dest[pos..], s_lut1K, (int)magnitude);
                return pos;
            }

            int offset = 0;
            if (negative)
                dest[offset++] = (byte)'-';

            return offset + WriteUInt32PairLinear(dest[offset..], magnitude);
        }

        /// <summary>Writes u int32 pair linear to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteUInt32PairLinear(Span<byte> dest, uint value)
        {
            if (value < 10u)
            {
                dest[0] = (byte)('0' + value);
                return 1;
            }

            // The complete ten-byte destination also covers the head table's four-byte store.
            // Short spans retain the pair loop and its original checked-write failure prefix.
            if (value >= 10000u && dest.Length >= 10 && BitConverter.IsLittleEndian)
            {
                uint high = value / 10000u, low = value - high * 10000u;
                int head;
                if (high < 10000u)
                {
                    head = WritePacked4(dest, s_lut10K, (int)high);
                }
                else
                {
                    uint top = high / 10000u;
                    head = WritePacked4(dest, s_lut10K, (int)top);
                    Write4Digits(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref MemoryMarshal.GetReference(dest), (nint)(uint)head), 4), high - top * 10000u);
                    head += 4;
                }
                Write4Digits(MemoryMarshal.CreateSpan(ref Unsafe.Add(ref MemoryMarshal.GetReference(dest), (nint)(uint)head), 4), low);
                return head + 4;
            }

            int digits =
                value < 100u ? 2 :
                value < 1_000u ? 3 :
                value < 10_000u ? 4 :
                value < 100_000u ? 5 :
                value < 1_000_000u ? 6 :
                value < 10_000_000u ? 7 :
                value < 100_000_000u ? 8 :
                value < 1_000_000_000u ? 9 : 10;

            int pos = digits;
            while (value >= 100u)
            {
                uint q = value / 100u;
                uint r = value - q * 100u;
                int pair = (int)r << 1;
                dest[--pos] = s_digitPairs[pair + 1];
                dest[--pos] = s_digitPairs[pair];
                value = q;
            }

            if (value < 10u)
            {
                dest[--pos] = (byte)('0' + value);
            }
            else
            {
                int pair = (int)value << 1;
                dest[--pos] = s_digitPairs[pair + 1];
                dest[--pos] = s_digitPairs[pair];
            }

            return digits;
        }

        // -----------------------------------------------------------------
        // int / uint
        // -----------------------------------------------------------------

        // 10K packed LUT for small values (packed store intentionally writes 4 bytes),
        // digit-pair linear formatter for the rest.
        /// <summary>Writes u int32 to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteUInt32(Span<byte> dest, uint value)
        {
            if (value < 10_000u)
                return WritePacked4(dest, s_lut10K, (int)value);

            return WriteUInt32PairLinear(dest, value);
        }

#if NET8_0_OR_GREATER
        /// <summary>Formats an integer into a checked generated property window.</summary>
        /// <param name="dest">The validated eleven-byte destination.</param>
        /// <param name="value">The signed integer to format.</param>
        /// <returns>The number of significant bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteGeneratedInt32(Span<byte> dest, int value)
        {
            if ((uint)value < 10_000u)
                return WritePacked4(dest, s_lut10K, value);
            return WriteGeneralInt32(dest, value);
        }

        /// <summary>Keeps the signed and wide branches out of each unrolled field in the caller.</summary>
        /// <param name="dest">The validated eleven-byte destination.</param>
        /// <param name="value">The signed integer to format.</param>
        /// <returns>The number of significant bytes.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int WriteGeneralInt32(Span<byte> dest, int value) => WriteInt32(dest, value);
#endif

        /// <summary>Writes int32 to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteInt32(Span<byte> dest, int value)
        {
            if (value >= 0)
            {
                uint u = (uint)value;
                if (u < 10_000u)
                    return WritePacked4(dest, s_lut10K, (int)u);

                return WriteUInt32PairLinear(dest, u);
            }

            uint magnitude = 0u - (uint)value; // int.MinValue safe
            dest[0] = (byte)'-';

            if (magnitude < 10_000u)
                return 1 + WritePacked4(dest[1..], s_lut10K, (int)magnitude);

            return 1 + WriteUInt32PairLinear(dest[1..], magnitude);
        }

        // -----------------------------------------------------------------
        // long / ulong
        // -----------------------------------------------------------------

        // Final benchmark winner for long: 10K packed LUT + quad formatter.
        /// <summary>Writes long to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteLong(Span<byte> dest, long value)
        {
            if (value >= 0)
                return WriteULong(dest, (ulong)value);

            ulong magnitude = 0UL - (ulong)value; // long.MinValue safe
            dest[0] = (byte)'-';

            if (magnitude < 10_000UL)
                return 1 + WritePacked4(dest[1..], s_lut10K, (int)magnitude);

            // long.MinValue has 19 magnitude digits. The reserved sign byte
            // still leaves enough room for every group in the wide formatter.
            if (dest.Length >= 20 && BitConverter.IsLittleEndian)
                return 1 + WriteWideUInt64(dest[1..], magnitude);

            return 1 + WriteUInt64Quad(dest[1..], magnitude);
        }

        // Same routing as long: 10K packed LUT for small values (packed store
        // intentionally writes 4 bytes), quad formatter above.
        /// <summary>Writes u long to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteULong(Span<byte> dest, ulong value)
        {
            if (value < 10_000UL)
                return WritePacked4(dest, s_lut10K, (int)value);

            return WriteUInt64Quad(dest, value);
        }

        private static readonly ulong[] s_pow10U64 =
        {
            1UL,
            10UL,
            100UL,
            1_000UL,
            10_000UL,
            100_000UL,
            1_000_000UL,
            10_000_000UL,
            100_000_000UL,
            1_000_000_000UL,
            10_000_000_000UL,
            100_000_000_000UL,
            1_000_000_000_000UL,
            10_000_000_000_000UL,
            100_000_000_000_000UL,
            1_000_000_000_000_000UL,
            10_000_000_000_000_000UL,
            100_000_000_000_000_000UL,
            1_000_000_000_000_000_000UL,
            10_000_000_000_000_000_000UL
        };

        /// <summary>Counts the decimal digits of an unsigned integer.</summary>
        /// <param name="value">The magnitude to format.</param>
        /// <returns>One through twenty digits, including one digit for zero.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CountDigits(ulong value)
        {
#if NET5_0_OR_GREATER
            if (value == 0)
                return 1;

            int log2 = BitOperations.Log2(value);
            int estimate = ((log2 * 1233) >> 12) + 1;
            if (estimate < 20 && value >= s_pow10U64[estimate])
                estimate++;
            return estimate;
#else
            if (value < 10_000_000_000UL)
            {
                if (value < 100_000UL)
                {
                    if (value < 1_000UL)
                    {
                        if (value < 100UL)
                            return value < 10UL ? 1 : 2;
                        return 3;
                    }
                    return value < 10_000UL ? 4 : 5;
                }

                if (value < 10_000_000UL)
                    return value < 1_000_000UL ? 6 : 7;
                return value < 1_000_000_000UL ? (value < 100_000_000UL ? 8 : 9) : 10;
            }

            if (value < 1_000_000_000_000_000UL)
            {
                if (value < 1_000_000_000_000UL)
                    return value < 100_000_000_000UL ? 11 : 12;
                return value < 100_000_000_000_000UL ?
                    (value < 10_000_000_000_000UL ? 13 : 14) : 15;
            }

            if (value < 100_000_000_000_000_000UL)
                return value < 10_000_000_000_000_000UL ? 16 : 17;
            if (value < 10_000_000_000_000_000_000UL)
                return value < 1_000_000_000_000_000_000UL ? 18 : 19;
            return 20;
#endif
        }

        /// <summary>Writes an integer magnitude of at least five digits using a packed head and padded groups.</summary>
        /// <param name="dest">A little-endian window with 20 bytes, or 19 for a signed magnitude.</param>
        /// <param name="value">The unsigned magnitude.</param>
        /// <returns>The number of digits written.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int WriteWideUInt64(Span<byte> dest, ulong value)
        {
            const uint group = 100_000_000;
            if (value < group)
                return WriteLeadingDigits(dest, (uint)value);

            ulong high = value / group;
            int written;
            if (high >= group)
            {
                uint top = (uint)(high / group);
                written = WritePacked4(dest, s_lut10K, (int)top);
                WriteEightDigits(dest[written..], (uint)(high - (ulong)top * group));
                written += 8;
            }
            else
            {
                written = WriteLeadingDigits(dest, (uint)high);
            }

            WriteEightDigits(dest[written..], (uint)(value - high * group));
            return written + 8;
        }

        /// <summary>Writes the leading one to eight digits into a complete little-endian output window.</summary>
        /// <param name="dest">The output with room for a packed head and a quad.</param>
        /// <param name="value">The leading group below one hundred million.</param>
        /// <returns>The number of digits written.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteLeadingDigits(Span<byte> dest, uint value)
        {
            if (value < 10_000u)
                return WritePacked4(dest, s_lut10K, (int)value);

            uint high = value / 10_000u;
            int written = WritePacked4(dest, s_lut10K, (int)high);
            Write4Digits(dest.Slice(written, 4), value - high * 10_000u);
            return written + 4;
        }

        /// <summary>Writes u int64 quad to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteUInt64Quad(Span<byte> dest, ulong value)
        {
            if (value < 10UL)
            {
                dest[0] = (byte)('0' + value);
                return 1;
            }

            if (value >= 10_000UL && dest.Length >= 20 && BitConverter.IsLittleEndian)
                return WriteWideUInt64(dest, value);

            int digits = CountDigits(value);
            int pos = digits;

            while (value >= 10_000UL)
            {
                ulong q = value / 10_000UL;
                uint r = (uint)(value - q * 10_000UL);
                pos -= 4;
                Write4Digits(dest[pos..], r);
                value = q;
            }

            uint head = (uint)value;
            if (head >= 1000u)
            {
                Write4Digits(dest, head);
            }
            else if (head >= 100u)
            {
                uint q = head / 100u;
                uint r = head - q * 100u;
                if (q >= 10u)
                {
                    int qp = (int)q << 1;
                    dest[0] = s_digitPairs[qp];
                    dest[1] = s_digitPairs[qp + 1];
                    int rp = (int)r << 1;
                    dest[2] = s_digitPairs[rp];
                    dest[3] = s_digitPairs[rp + 1];
                }
                else
                {
                    dest[0] = (byte)('0' + q);
                    int rp = (int)r << 1;
                    dest[1] = s_digitPairs[rp];
                    dest[2] = s_digitPairs[rp + 1];
                }
            }
            else if (head >= 10u)
            {
                int hp = (int)head << 1;
                dest[0] = s_digitPairs[hp];
                dest[1] = s_digitPairs[hp + 1];
            }
            else
            {
                dest[0] = (byte)('0' + head);
            }

            return digits;
        }

        /// <summary>Writes a group below one hundred million with leading zeroes.</summary>
        /// <param name="dest">The destination with room for eight digits.</param>
        /// <param name="value">The eight-digit group.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteEightDigits(Span<byte> dest, uint value)
        {
            uint high = value / 10_000u;
            Write4Digits(dest[..4], high);
            Write4Digits(dest.Slice(4, 4), value - high * 10_000u);
        }

        /// <summary>Writes 4 digits to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write4Digits(Span<byte> dest, uint value)
        {
            // Every caller writes an entire four-digit chunk, including leading zeroes.
            if (dest.Length < sizeof(uint))
            {
                uint q = value / 100u;
                uint r = value - q * 100u;
                int hp = (int)q << 1;
                int lp = (int)r << 1;
                dest[0] = s_digitPairs[hp];
                dest[1] = s_digitPairs[hp + 1];
                dest[2] = s_digitPairs[lp];
                dest[3] = s_digitPairs[lp + 1];
                return;
            }
            uint packed = QuadDigits.Values[value];
            if (!BitConverter.IsLittleEndian)
                packed = global::System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(packed);
            Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(dest), packed);
        }

        /// <summary>Gets a complete zero-padded ASCII quad in explicit little-endian numeric order.</summary>
        /// <param name="value">The validated digit group below 10000.</param>
        /// <returns>The four encoded ASCII digits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint GetFourDigits(uint value) => QuadDigits.Values[value];

        /// <summary>Initializes the four-digit working set only when a quad-format operation needs it.</summary>
        private static class QuadDigits
        {
            internal static readonly uint[] Values = Build();

            /// <summary>Builds zero-padded ASCII quads in explicit little-endian byte order.</summary>
            /// <returns>The immutable 40000-byte digit payload.</returns>
            private static uint[] Build()
            {
                var values = new uint[10000];
                for (uint value = 0; value < values.Length; value++)
                {
                    uint high = value / 100, low = value - high * 100;
                    values[value] = (uint)s_digitPairs[high * 2] | ((uint)s_digitPairs[high * 2 + 1] << 8) |
                        ((uint)s_digitPairs[low * 2] << 16) | ((uint)s_digitPairs[low * 2 + 1] << 24);
                }
                return values;
            }
        }

        // -----------------------------------------------------------------
        // decimal
        // -----------------------------------------------------------------

        /// <summary>Writes decimal to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int WriteDecimal(Span<byte> dest, decimal value)
        {
#if NET5_0_OR_GREATER
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);

            uint lo = (uint)bits[0];
            uint mid = (uint)bits[1];
            uint hi = (uint)bits[2];
            uint flags = (uint)bits[3];
            int scale = (int)((flags >> 16) & 0x7Fu);
            bool negative = (flags & 0x8000_0000u) != 0 && (hi | mid | lo) != 0;

            // Scale affects decimal-point placement after the coefficient has been formatted.
            if (hi == 0)
            {
                ulong coefficient = ((ulong)mid << 32) | lo;
                return WriteDecimalUInt64Fixed(dest, coefficient, scale, negative);
            }

            Span<byte> digits = stackalloc byte[29];
            int digitCount = WriteUInt96Digits(digits, hi, mid, lo);
            return WriteDecimalDigits(dest, digits[..digitCount], scale, negative);
#else
            // Unity / older target compatibility: keep allocation-free official path.
            Utf8Formatter.TryFormat(value, dest, out int written);
            return written;
#endif
        }

#if NET5_0_OR_GREATER
        /// <summary>Writes decimal u int64 fixed to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="coefficient">The coefficient used by this operation.</param>
        /// <param name="scale">The scale used by this operation.</param>
        /// <param name="negative">The negative used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteDecimalUInt64Fixed(Span<byte> dest, ulong coefficient, int scale, bool negative)
        {
            Span<byte> digits = stackalloc byte[20];
            int count = WriteUInt64Quad(digits, coefficient);
            return WriteDecimalDigits(dest, digits[..count], scale, negative);
        }

        /// <summary>Writes decimal digits to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="digits">The digits used by this operation.</param>
        /// <param name="scale">The scale used by this operation.</param>
        /// <param name="negative">The negative used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteDecimalDigits(Span<byte> dest, ReadOnlySpan<byte> digits, int scale, bool negative)
        {
            int pos = 0;
            if (negative)
                dest[pos++] = (byte)'-';

            if (scale == 0)
            {
                digits.CopyTo(dest[pos..]);
                return pos + digits.Length;
            }

            if (digits.Length > scale)
            {
                int whole = digits.Length - scale;
                digits[..whole].CopyTo(dest[pos..]);
                pos += whole;
                dest[pos++] = (byte)'.';
                digits[whole..].CopyTo(dest[pos..]);
                return pos + scale;
            }

            dest[pos++] = (byte)'0';
            dest[pos++] = (byte)'.';
            int zeros = scale - digits.Length;
            dest.Slice(pos, zeros).Fill((byte)'0');
            pos += zeros;
            digits.CopyTo(dest[pos..]);
            return pos + digits.Length;
        }

        /// <summary>Writes a decimal coefficient with a nonzero high word as unscaled ASCII digits.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="hi">The hi used by this operation.</param>
        /// <param name="mid">The mid used by this operation.</param>
        /// <param name="lo">The lo used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        private static int WriteUInt96Digits(Span<byte> dest, uint hi, uint mid, uint lo)
        {
            // Two base-billion divisions reduce even the largest 96-bit coefficient to 64 bits.
            Span<uint> chunks = stackalloc uint[2];
            int count = 0;
            do
            {
                chunks[count++] = Div96By1Billion(ref hi, ref mid, ref lo);
            } while (hi != 0);

            // The last division began with at least 2^64, so the quotient has at least eleven digits.
            // WriteDecimal supplied the full 29-byte coefficient window.
            ulong coefficient = ((ulong)mid << 32) | lo;
            int pos = BitConverter.IsLittleEndian
                ? WriteWideUInt64(dest, coefficient)
                : WriteUInt64Quad(dest, coefficient);
            for (int i = count - 1; i >= 0; i--)
            {
                WriteNineDigits(dest[pos..], chunks[i]);
                pos += 9;
            }
            return pos;
        }

        /// <summary>Divides the three-word coefficient by one billion in place and returns the remainder.</summary>
        /// <param name="hi">The hi used by this operation.</param>
        /// <param name="mid">The mid used by this operation.</param>
        /// <param name="lo">The lo used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Div96By1Billion(ref uint hi, ref uint mid, ref uint lo)
        {
            const ulong Divisor = 1_000_000_000UL;

            ulong upper = ((ulong)hi << 32) | mid;
            ulong quotient = upper / Divisor;
            ulong lower = ((upper - quotient * Divisor) << 32) | lo;
            hi = (uint)(quotient >> 32);
            mid = unchecked((uint)quotient);
            lo = (uint)(lower / Divisor);
            return (uint)(lower - lo * Divisor);
        }

        /// <summary>Writes nine digits to the current output.</summary>
        /// <param name="dest">The destination receiving the result.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteNineDigits(Span<byte> dest, uint value)
        {
            uint upper = value / 10_000;
            uint first = upper / 10_000;
            dest[0] = (byte)('0' + first);
            Write4Digits(dest[1..], upper - first * 10_000);
            Write4Digits(dest[5..], value - upper * 10_000);
        }
#endif
    }
}
