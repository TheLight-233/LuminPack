using System.Buffers;
using System.Buffers.Text;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Core
{
    public ref partial struct LuminPackJsonReader
    {
        /// <summary>Lookup table for the eight short JSON escapes.</summary>
        private static class Utf8EscapeTables
        {
            internal static readonly byte[] Simple = BuildSimple();

            /// <summary>Maps a simple escape to its UTF-8 byte as in yyjson's copy_escape.</summary>
            /// <returns>Zero marks all other bytes, including the Unicode escape introducer.</returns>
            private static byte[] BuildSimple()
            {
                var map = new byte[256];
                map['"'] = (byte)'"';
                map['\\'] = (byte)'\\';
                map['/'] = (byte)'/';
                map['b'] = (byte)'\b';
                map['t'] = (byte)'\t';
                map['n'] = (byte)'\n';
                map['r'] = (byte)'\r';
                map['f'] = (byte)'\f';
                return map;
            }
        }

        /// <summary>Reads a quoted Guid, DateTime, DateTimeOffset, or TimeSpan through its framework parser.</summary>
        /// <typeparam name="T">The requested framework scalar type.</typeparam>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The parsed scalar.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T ReadCommonQuotedScalar<T, TOptions>() where T : struct where TOptions : struct, ILuminPackOptions
        {
            if (typeof(T) != typeof(DateTime) && typeof(T) != typeof(DateTimeOffset) &&
                typeof(T) != typeof(TimeSpan) && typeof(T) != typeof(Guid))
            {
                LuminPackExceptionHelper.ThrowNoSourceGeneratedFormatter(typeof(T));
                return default;
            }

            return CanReadQuotedScalarToken<TOptions>()
                ? default(TOptions).ReadJsonValue<ReadQuotedScalarOperation<T, TOptions>, T>(ref this)
                : ParseQuotedScalar<T>(Read<string, TOptions>());
        }

#if NET8_0_OR_GREATER
        /// <summary>Reads a quoted framework value through its original parser.</summary>
        /// <typeparam name="T">The requested framework scalar type.</typeparam>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The parsed scalar.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T ReadQuotedScalar<T, TOptions>() where T : struct where TOptions : struct, ILuminPackOptions
        {
            return default(TOptions).ReadJsonValue<ReadQuotedScalarOperation<T, TOptions>, T>(ref this);
        }

#endif

        /// <summary>Runs the scalar kernel with the document codec's concrete code unit.</summary>
        /// <typeparam name="T">The requested scalar type.</typeparam>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        private readonly struct ReadQuotedScalarOperation<T, TOptions> : ILuminPackJsonReadOperation<T> where T : struct where TOptions : struct, ILuminPackOptions
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public T Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged =>
                reader.ReadQuotedScalarEncoded<T, TOptions, TCodeUnit>();
        }

        /// <summary>Reads the value in the selected document representation.</summary>
        /// <typeparam name="T">The requested scalar type.</typeparam>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The physical code unit.</typeparam>
        /// <returns>The decoded result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private T ReadQuotedScalarEncoded<T, TOptions, TCodeUnit>() where T : struct where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
        {
#if NET8_0_OR_GREATER
            if (typeof(T) != typeof(DateTime) && typeof(T) != typeof(DateTimeOffset) &&
                typeof(T) != typeof(TimeSpan) && typeof(T) != typeof(Guid) &&
                typeof(T) != typeof(TimeOnly) && typeof(T) != typeof(Int128) && typeof(T) != typeof(UInt128))
            {
                LuminPackExceptionHelper.ThrowNoSourceGeneratedFormatter(typeof(T));
                return default;
            }
#endif

            if (CurrentTokenType == JsonTokenType.String && CanReadQuotedScalarToken<TOptions>())
            {
                const int StackTokenLimit = 128;
                if (Unsafe.SizeOf<TCodeUnit>() == 1)
                {
                    var utf8 = ReadSelectedStringUtf8<TOptions>(true);
                    if (typeof(T) == typeof(Guid) && typeof(TOptions) == typeof(LuminPackUtf8LengthOptions) &&
                        TryParseDashedGuid(utf8, out Guid result))
                    {
                        CompleteValue();
                        return Unsafe.As<Guid, T>(ref result);
                    }
#if NET8_0_OR_GREATER
                    if (typeof(TOptions) == typeof(LuminPackUtf8LengthOptions) &&
                        (typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128)) &&
                        TryParseWideInteger(utf8, out T integer))
                    {
                        CompleteValue();
                        return integer;
                    }
                    if (typeof(TOptions) == typeof(LuminPackUtf8LengthOptions) &&
                        (typeof(T) == typeof(DateTime) || typeof(T) == typeof(DateTimeOffset)) &&
                        TryParseCanonicalTimestamp(utf8, out T timestamp))
                    {
                        CompleteValue();
                        return timestamp;
                    }
#else
                    const int DashedGuidLength = 36;
                    if (typeof(T) == typeof(Guid) && utf8.Length == DashedGuidLength &&
                        Utf8Parser.TryParse(utf8, out Guid guid, out int consumed) && consumed == utf8.Length)
                    {
                        CompleteValue();
                        return Unsafe.As<Guid, T>(ref guid);
                    }
#endif
                    if (utf8.Length <= StackTokenLimit)
                    {
                        Span<char> decoded = stackalloc char[utf8.Length];
                        int length = Utf8PlatformDecoder.Decode(utf8, decoded);
                        CompleteValue();
#if NET8_0_OR_GREATER
                        if (typeof(TOptions) == typeof(LuminPackUtf8LengthOptions) &&
                            (typeof(T) == typeof(TimeOnly) || typeof(T) == typeof(TimeSpan)) &&
                            TryParseCanonicalClock(decoded.Slice(0, length), out T clock))
                            return clock;
#endif
                        return ParseQuotedScalar<T>(decoded.Slice(0, length));
                    }

                    string decodedString = CreateUtf8String(utf8);
                    CompleteValue();
                    return ParseQuotedScalar<T>(decodedString);
                }

                var token = ReadSelectedStringUtf16<TOptions>(true);
#if NET8_0_OR_GREATER
                if (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) &&
                    (typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128)) &&
                    TryParseWideInteger(token, out T wide))
                {
                    CompleteValue();
                    return wide;
                }
#endif
                if (typeof(T) == typeof(Guid) && typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) &&
                    TryParseDashedGuid(token, out Guid identifier))
                {
                    CompleteValue();
                    return Unsafe.As<Guid, T>(ref identifier);
                }
                if (token.Length <= StackTokenLimit)
                {
                    // A culture callback can reenter the serializer or change the original input.
                    Span<char> text = stackalloc char[token.Length];
                    token.CopyTo(text);
                    CompleteValue();
#if NET8_0_OR_GREATER
                    if (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) &&
                        (typeof(T) == typeof(DateTime) || typeof(T) == typeof(DateTimeOffset)) &&
                        TryParseCanonicalTimestamp(text, out T timestamp))
                        return timestamp;
                    if (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) &&
                        (typeof(T) == typeof(TimeOnly) || typeof(T) == typeof(TimeSpan)) &&
                        TryParseCanonicalClock(text, out T clock))
                        return clock;
#endif
                    return ParseQuotedScalar<T>(text);
                }

                string fullText = new string(token);
                CompleteValue();
                return ParseQuotedScalar<T>(fullText);
            }
            return ParseQuotedScalar<T>(Read<string, TOptions>());
        }

#if NET8_0_OR_GREATER
        /// <summary>Parses a complete invariant round-trip timestamp and preserves its kind.</summary>
        /// <typeparam name="T">DateTime or DateTimeOffset.</typeparam>
        /// <param name="text">The complete private token.</param>
        /// <param name="value">The parsed value when the exact format is recognized.</param>
        /// <returns>Whether the token matches the bounded round-trip form.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryParseCanonicalTimestamp<T>(scoped ReadOnlySpan<char> text, out T value) where T : struct
        {
            value = default;
            bool dateTime = typeof(T) == typeof(DateTime);
            int width = text.Length;
            if ((width != 33 && (!dateTime || width is not (27 or 28))) ||
                (width == 28 && text[27] != 'Z' || width == 33 && text[27] is not ('+' or '-')) ||
                !ReferenceEquals(CultureInfo.CurrentCulture, CultureInfo.InvariantCulture))
                return false;

            Span<byte> bytes = stackalloc byte[width];
            if (Ascii.FromUtf16(text, bytes, out _) != OperationStatus.Done)
                return false;
            return TryParseCanonicalTimestampBytes(bytes, dateTime, out value);
        }

        /// <summary>Checks a complete UTF-8 round-trip timestamp before bypassing general parsing.</summary>
        /// <typeparam name="T">The requested timestamp type.</typeparam>
        /// <param name="text">The validated, complete byte token.</param>
        /// <param name="value">The parsed value when the exact format is recognized.</param>
        /// <returns>Whether the complete token matched the invariant timestamp form.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryParseCanonicalTimestamp<T>(scoped ReadOnlySpan<byte> text, out T value) where T : struct
        {
            bool dateTime = typeof(T) == typeof(DateTime);
            int width = text.Length;
            if ((width != 33 && (!dateTime || width is not (27 or 28))) ||
                (width == 28 && text[27] != (byte)'Z' || width == 33 && text[27] is not ((byte)'+' or (byte)'-')) ||
                !ReferenceEquals(CultureInfo.CurrentCulture, CultureInfo.InvariantCulture))
            {
                value = default;
                return false;
            }
            return TryParseCanonicalTimestampBytes(text, dateTime, out value);
        }

        /// <summary>Parses an exact complete round-trip timestamp through the framework byte parser.</summary>
        /// <typeparam name="T">The requested timestamp type.</typeparam>
        /// <param name="bytes">The token with verified UTC or offset width and marker.</param>
        /// <param name="dateTime">Whether the target is DateTime.</param>
        /// <param name="value">The parsed timestamp.</param>
        /// <returns>Whether the parser consumed the whole token.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseCanonicalTimestampBytes<T>(scoped ReadOnlySpan<byte> bytes, bool dateTime, out T value) where T : struct
        {
            value = default;
            int width = bytes.Length;
            if (dateTime)
            {
                if (!Utf8Parser.TryParse(bytes, out DateTime time, out int consumed, 'O') || consumed != width ||
                    time.Kind != (width == 27 ? DateTimeKind.Unspecified : width == 28 ? DateTimeKind.Utc : DateTimeKind.Local))
                    return false;
                // A signed offset can saturate at the local date boundary in Utf8Parser.
                // Preserve DateTime.Parse's exact overflow and conversion behavior there.
                if (width == 33 && (time.Ticks < TimeSpan.TicksPerDay || time.Ticks > DateTime.MaxValue.Ticks - TimeSpan.TicksPerDay))
                    return false;
                value = Unsafe.As<DateTime, T>(ref time);
                return true;
            }

            if (!Utf8Parser.TryParse(bytes, out DateTimeOffset offset, out int offsetConsumed, 'O') || offsetConsumed != width)
                return false;
            value = Unsafe.As<DateTimeOffset, T>(ref offset);
            return true;
        }

        /// <summary>Recognizes the exact round-trip clock and constant duration forms after token completion.</summary>
        /// <typeparam name="T">The requested clock or duration type.</typeparam>
        /// <param name="text">The complete private character snapshot.</param>
        /// <param name="value">The constructed result on success.</param>
        /// <returns>Whether all characters and the full tick range were checked.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseCanonicalClock<T>(scoped ReadOnlySpan<char> text, out T value) where T : struct
        {
            value = default;
            if (!ReferenceEquals(CultureInfo.CurrentCulture, CultureInfo.InvariantCulture))
                return false;

            bool negative = false;
            ulong days = 0;
            // Both types share the unsigned sub-day clock with seven fraction digits.
            if (text.Length != 16 || text[8] != '.')
            {
                if (typeof(T) != typeof(TimeSpan) || (uint)(text.Length - 8) > 18u)
                    return false;
                negative = text[0] == '-';
                if (negative)
                    text = text.Slice(1);
                int width = text.Length >= 16 && text[^8] == '.' ? 16 : 8;
                if (text.Length != width)
                {
                    int digits = text.Length - width - 1;
                    if ((uint)(digits - 1) >= 8u || text[digits] != '.' || text[0] == '0')
                        return false;
                    for (int i = 0; i < digits; i++)
                    {
                        uint digit = (uint)(text[i] - '0');
                        if (digit > 9)
                            return false;
                        days = days * 10 + digit;
                    }
                    if (days > (ulong)long.MaxValue / TimeSpan.TicksPerDay)
                        return false;
                    text = text.Slice(digits + 1);
                }
            }

            if (text[2] != ':' || text[5] != ':' ||
                !TryParseClockPair(text[0], text[1], 23, out uint hours) ||
                !TryParseClockPair(text[3], text[4], 59, out uint minutes) ||
                !TryParseClockPair(text[6], text[7], 59, out uint seconds))
                return false;

            uint fraction = 0;
            for (int index = 9; index < text.Length; index++)
            {
                uint digit = (uint)(text[index] - '0');
                if (digit > 9)
                    return false;
                fraction = fraction * 10 + digit;
            }

            long ticks = ((hours * 60 + minutes) * 60 + seconds) * TimeSpan.TicksPerSecond + fraction;
            if (typeof(T) == typeof(TimeOnly))
            {
                var time = new TimeOnly(ticks);
                value = Unsafe.As<TimeOnly, T>(ref time);
                return true;
            }

            // The negative endpoint is one tick farther from zero than the positive endpoint.
            ulong magnitude = days * TimeSpan.TicksPerDay + (ulong)ticks;
            if (magnitude > (ulong)long.MaxValue + (negative ? 1UL : 0UL))
                return false;
            var duration = new TimeSpan(negative ? unchecked(-(long)magnitude) : (long)magnitude);
            value = Unsafe.As<TimeSpan, T>(ref duration);
            return true;
        }

        /// <summary>Decodes two ASCII clock digits with the supplied field limit.</summary>
        /// <param name="first">The tens character.</param>
        /// <param name="second">The units character.</param>
        /// <param name="maximum">The highest valid value for this field.</param>
        /// <param name="value">The parsed field.</param>
        /// <returns>Whether both characters are digits and the field is in range.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryParseClockPair(char first, char second, uint maximum, out uint value)
        {
            uint high = (uint)(first - '0');
            uint low = (uint)(second - '0');
            value = high * 10 + low;
            return high <= 9 && low <= 9 && value <= maximum;
        }

        /// <summary>Parses the exact invariant round-trip form of a decoded date token.</summary>
        /// <param name="text">The complete decoded token.</param>
        /// <returns>The parsed date.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static DateOnly ParseRoundTripDate(scoped ReadOnlySpan<char> text)
        {
            if (text.Length == 10 && text[4] == '-' && text[7] == '-' &&
                TryParseClockPair(text[0], text[1], 99, out uint century) &&
                TryParseClockPair(text[2], text[3], 99, out uint yearOfCentury) &&
                TryParseClockPair(text[5], text[6], 12, out uint month) &&
                TryParseClockPair(text[8], text[9], 31, out uint day))
            {
                int year = (int)(century * 100 + yearOfCentury);
                if (year != 0 && month != 0 && day != 0 &&
                    (day <= 28 || day <= DateTime.DaysInMonth(year, (int)month)))
                    return new DateOnly(year, (int)month, (int)day);
            }

            return DateOnly.ParseExact(text, "O", CultureInfo.InvariantCulture);
        }

#endif

        /// <summary>Recognizes built-in profiles whose encoding and token rules have no user callbacks.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>Whether token reads use only built-in option getters.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanReadQuotedScalarToken<TOptions>() where TOptions : struct, ILuminPackOptions =>
            LuminPackMarshal.ConstantStringProfile<TOptions>() ||
            typeof(TOptions) == typeof(LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>) ||
            typeof(TOptions) == typeof(LuminPackOptions<LuminPackUtf16LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>) ||
            typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>) ||
            typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackOptions<LuminPackUtf16LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>);

        /// <summary>Parses a complete private character range through the framework's span overloads.</summary>
        /// <typeparam name="T">The validated framework scalar type.</typeparam>
        /// <param name="text">The isolated characters.</param>
        /// <returns>The parsed scalar.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static T ParseQuotedScalar<T>(scoped ReadOnlySpan<char> text) where T : struct
        {
            if (typeof(T) == typeof(DateTime))
            {
                DateTime value = DateTime.Parse(text, null, DateTimeStyles.RoundtripKind);
                return Unsafe.As<DateTime, T>(ref value);
            }
            if (typeof(T) == typeof(DateTimeOffset))
            {
                DateTimeOffset value = DateTimeOffset.Parse(text, null, DateTimeStyles.RoundtripKind);
                return Unsafe.As<DateTimeOffset, T>(ref value);
            }
            if (typeof(T) == typeof(TimeSpan))
            {
                TimeSpan value = TimeSpan.Parse(text);
                return Unsafe.As<TimeSpan, T>(ref value);
            }
#if NET8_0_OR_GREATER
            if (typeof(T) == typeof(TimeOnly))
            {
                TimeOnly value = TimeOnly.Parse(text);
                return Unsafe.As<TimeOnly, T>(ref value);
            }
            if (typeof(T) == typeof(Int128))
            {
                Int128 value = Int128.Parse(text, CultureInfo.InvariantCulture);
                return Unsafe.As<Int128, T>(ref value);
            }
            if (typeof(T) == typeof(UInt128))
            {
                UInt128 value = UInt128.Parse(text, CultureInfo.InvariantCulture);
                return Unsafe.As<UInt128, T>(ref value);
            }
#endif
            Guid guid = Guid.Parse(text);
            return Unsafe.As<Guid, T>(ref guid);
        }

        /// <summary>Preserves the original string overloads, including their behavior on null tokens.</summary>
        /// <typeparam name="T">The validated framework scalar type.</typeparam>
        /// <param name="text">The decoded string from the original reader.</param>
        /// <returns>The parsed scalar.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static T ParseQuotedScalar<T>(string text) where T : struct
        {
            if (typeof(T) == typeof(DateTime))
            {
                DateTime value = DateTime.Parse(text, null, DateTimeStyles.RoundtripKind);
                return Unsafe.As<DateTime, T>(ref value);
            }
            if (typeof(T) == typeof(DateTimeOffset))
            {
                DateTimeOffset value = DateTimeOffset.Parse(text, null, DateTimeStyles.RoundtripKind);
                return Unsafe.As<DateTimeOffset, T>(ref value);
            }
            if (typeof(T) == typeof(TimeSpan))
            {
                TimeSpan value = TimeSpan.Parse(text);
                return Unsafe.As<TimeSpan, T>(ref value);
            }
#if NET8_0_OR_GREATER
            if (typeof(T) == typeof(TimeOnly))
            {
                TimeOnly value = TimeOnly.Parse(text);
                return Unsafe.As<TimeOnly, T>(ref value);
            }
            if (typeof(T) == typeof(Int128))
            {
                Int128 value = Int128.Parse(text, CultureInfo.InvariantCulture);
                return Unsafe.As<Int128, T>(ref value);
            }
            if (typeof(T) == typeof(UInt128))
            {
                UInt128 value = UInt128.Parse(text, CultureInfo.InvariantCulture);
                return Unsafe.As<UInt128, T>(ref value);
            }
#endif
            Guid guid = Guid.Parse(text);
            return Unsafe.As<Guid, T>(ref guid);
        }

        /// <summary>Reads an invariant quoted decimal integer with the library default profile.</summary>
        /// <returns>The parsed arbitrary-precision integer.</returns>
        public System.Numerics.BigInteger ReadBigInteger() => ReadBigInteger<LuminPackDefaultOptions>();

        /// <summary>Parses the complete decoded string before publishing the integer.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The parsed arbitrary-precision integer.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public System.Numerics.BigInteger ReadBigInteger<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            return default(TOptions).ReadJsonValue<ReadBigIntegerOperation<TOptions>, System.Numerics.BigInteger>(ref this);
        }

        /// <summary>Runs the scalar kernel with the document codec's concrete code unit.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        private readonly struct ReadBigIntegerOperation<TOptions> : ILuminPackJsonReadOperation<System.Numerics.BigInteger> where TOptions : struct, ILuminPackOptions
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public System.Numerics.BigInteger Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged =>
                reader.ReadBigIntegerEncoded<TOptions, TCodeUnit>();
        }

        /// <summary>Reads the value in the selected document representation.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The physical code unit.</typeparam>
        /// <returns>The decoded result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private System.Numerics.BigInteger ReadBigIntegerEncoded<TOptions, TCodeUnit>() where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
        {
            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            if (CurrentTokenType == JsonTokenType.Null)
            {
                // Keep the original BCL null-string exception after consuming the token.
                CompleteValue();
                return System.Numerics.BigInteger.Parse((string)null!, System.Globalization.CultureInfo.InvariantCulture);
            }
            if (Unsafe.SizeOf<TCodeUnit>() == 1)
            {
                var utf8 = ReadStringUtf8<TOptions>();
                CompleteValue();
#if NET10_0_OR_GREATER
                // The integer parser can stop at a suffix; a complete signed decimal is required.
                if (utf8.Length <= 20 && Utf8Parser.TryParse(utf8, out long small, out int consumed) && consumed == utf8.Length)
                    return new System.Numerics.BigInteger(small);
#endif
                return ParseBigIntegerUtf8(utf8);
            }
            var text = ReadStringUtf16<TOptions>();
            CompleteValue();
#if NET10_0_OR_GREATER
            if (text.Length <= 20 && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long smallValue))
                return new System.Numerics.BigInteger(smallValue);
            return ParseBigIntegerUtf16(text);
#else
            return ParseBigIntegerText(text);
#endif
        }

#if NET10_0_OR_GREATER
        /// <summary>Parses a bounded UTF-16 integer before using the arbitrary-precision parser.</summary>
        /// <param name="text">The complete unescaped token.</param>
        /// <returns>The parsed value.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static System.Numerics.BigInteger ParseBigIntegerUtf16(ReadOnlySpan<char> text)
        {
            if ((uint)(text.Length - 19) <= 21 &&
                Int128.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out Int128 wide))
                return wide;
            return System.Numerics.BigInteger.Parse(text, provider: CultureInfo.InvariantCulture);
        }
#endif

        /// <summary>Decodes UTF-8 with platform replacement semantics without allocating a token string.</summary>
        /// <param name="utf8">The complete unescaped token content.</param>
        /// <returns>The parsed arbitrary-precision integer.</returns>
#if NETSTANDARD2_1
        [SkipLocalsInit]
#endif
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static System.Numerics.BigInteger ParseBigIntegerUtf8(ReadOnlySpan<byte> utf8)
        {
#if NET10_0_OR_GREATER
            // The Int64 path runs first. Int128 covers up to 39 digits plus a sign before widening is needed.
            if ((uint)(utf8.Length - 19) <= 21 &&
                Int128.TryParse(utf8, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out Int128 wide))
                return wide;
#endif

            char[]? rented = null;
            Span<char> text = utf8.Length <= 256 ? stackalloc char[256] : (rented = ArrayPool<char>.Shared.Rent(utf8.Length));
            try
            {
                int written = Utf8PlatformDecoder.Decode(utf8, text);
#if NET10_0_OR_GREATER
                return System.Numerics.BigInteger.Parse(text.Slice(0, written), provider: System.Globalization.CultureInfo.InvariantCulture);
#else
                return ParseBigIntegerText(text.Slice(0, written));
#endif
            }
            finally
            {
                if (rented is not null)
                    ArrayPool<char>.Shared.Return(rented);
            }
        }

#if !NET10_0_OR_GREATER
        /// <summary>Parses invariant decimal groups without older BCL token-building allocations.</summary>
        /// <param name="text">The complete decoded string.</param>
        /// <returns>The integer, with only its final magnitude allocated on the ordinary decimal path.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static System.Numerics.BigInteger ParseBigIntegerText(ReadOnlySpan<char> text)
        {
            // Retain the BCL's asymptotically faster parser beyond its naive-conversion range.
            if (text.Length > 20_000)
                goto Fallback;
            int start = 0, end = text.Length;
            while (end != 0 && text[end - 1] == '\0')
                end--;
            while (start < end && (text[start] == ' ' || (uint)(text[start] - '\t') <= 4))
                start++;
            while (end > start && (text[end - 1] == ' ' || (uint)(text[end - 1] - '\t') <= 4))
                end--;
            bool negative = start < end && text[start] == '-';
            if (start < end && (negative || text[start] == '+'))
                start++;
            if (start == end)
                goto Fallback;
            for (int i = start; i < end; i++)
                if ((uint)(text[i] - '0') > 9)
                    goto Fallback;
            while (start < end && text[start] == '0')
                start++;
            if (end - start <= 18)
            {
                long small = 0;
                for (int i = start; i < end; i++)
                    small = small * 10 + text[i] - '0';
                return new System.Numerics.BigInteger(negative ? -small : small);
            }
            int capacity = (end - start + 8) / 9;
            uint[]? rented = null;
            Span<uint> words = capacity <= 64 ? stackalloc uint[64] : (rented = ArrayPool<uint>.Shared.Rent(capacity));
            try
            {
                int used = 0;
                while (start < end)
                {
                    int groupEnd = Math.Min(start + 9, end);
                    uint group = 0, scale = 1;
                    while (start < groupEnd)
                    {
                        group = group * 10 + (uint)(text[start++] - '0');
                        scale *= 10;
                    }
                    ulong carry = group;
                    for (int i = 0; i < used; i++)
                    {
                        ulong expanded = (ulong)words[i] * scale + carry;
                        words[i] = (uint)expanded;
                        carry = expanded >> 32;
                    }
                    if (carry != 0)
                        words[used++] = (uint)carry;
                }
                words = words.Slice(0, used);
                if (!BitConverter.IsLittleEndian)
                    for (int i = 0; i < used; i++)
                        words[i] = LuminPackEndian.Reverse(words[i]);
                var magnitude = new System.Numerics.BigInteger(MemoryMarshal.AsBytes(words), isUnsigned: true);
                return negative ? -magnitude : magnitude;
            }
            finally
            {
                if (rented is not null)
                    ArrayPool<uint>.Shared.Return(rented);
            }
        Fallback:
            return System.Numerics.BigInteger.Parse(text, provider: System.Globalization.CultureInfo.InvariantCulture);
        }
#endif

        /// <summary>Reads a time-zone snapshot using the library default profile.</summary>
        /// <returns>The cached or newly parsed zone.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public TimeZoneInfo? ReadTimeZoneInfo() => ReadTimeZoneInfo<LuminPackDefaultOptions>();

        /// <summary>Reads complete snapshot characters before consulting the existing bounded time-zone cache.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The original cached or newly parsed zone.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public TimeZoneInfo? ReadTimeZoneInfo<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            return default(TOptions).ReadJsonValue<ReadTimeZoneInfoOperation<TOptions>, TimeZoneInfo?>(ref this);
        }

        /// <summary>Runs the scalar kernel with the document codec's concrete code unit.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        private readonly struct ReadTimeZoneInfoOperation<TOptions> : ILuminPackJsonReadOperation<TimeZoneInfo?> where TOptions : struct, ILuminPackOptions
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public TimeZoneInfo? Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged =>
                reader.ReadTimeZoneInfoEncoded<TOptions, TCodeUnit>();
        }

        /// <summary>Reads the value in the selected document representation.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The physical code unit.</typeparam>
        /// <returns>The decoded result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private TimeZoneInfo? ReadTimeZoneInfoEncoded<TOptions, TCodeUnit>() where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
        {
            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            if (CurrentTokenType == JsonTokenType.Null)
            {
                CompleteValue();
                // Generated selected-null branches return before this entry. A null discovered here
                // retains the original Read<string> followed by Parse failure and cursor state.
                return LuminPackTimeZoneInfoCache.Parse(null!);
            }
            if (Unsafe.SizeOf<TCodeUnit>() == 1)
                return ParseTimeZoneUtf8(ReadStringUtf8<TOptions>());
            var text = ReadStringUtf16<TOptions>();
            CompleteValue();
            return LuminPackTimeZoneInfoCache.ParseSnapshot(text);
        }

        /// <summary>Uses bounded character scratch for short snapshots and compares longer candidates in place.</summary>
        /// <param name="utf8">The complete unescaped token.</param>
        /// <returns>The original cached or newly parsed zone.</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private TimeZoneInfo ParseTimeZoneUtf8(ReadOnlySpan<byte> utf8)
        {
            const int limit = LuminPackTimeZoneInfoCache.ShortTextLimit;
            // Each UTF-16 code unit accounts for at most three UTF-8 bytes.
            if (utf8.Length <= limit * 3)
            {
                Span<char> buffer = stackalloc char[limit];
                if (Utf8PlatformDecoder.TryDecode(utf8, buffer, out int length))
                {
                    CompleteValue();
                    return LuminPackTimeZoneInfoCache.ParseSnapshot(buffer.Slice(0, length));
                }
            }
#if NET8_0_OR_GREATER
            if (LuminPackTimeZoneInfoCache.MatchExtendedUtf8(utf8) is { } cached)
            {
                CompleteValue();
                return cached;
            }
#endif
            string source = CreateUtf8String(utf8);
            CompleteValue();
            return LuminPackTimeZoneInfoCache.Parse(source);
        }

        /// <summary>Reads a version string with the library default profile.</summary>
        /// <returns>The parsed version, or null.</returns>
        public Version? ReadVersion() => ReadVersion<LuminPackDefaultOptions>();

        /// <summary>Parses the complete token through the available BCL span parser before publishing its result.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The parsed version, or null.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Version? ReadVersion<TOptions>() where TOptions : struct, ILuminPackOptions => ReadVersionValue<TOptions>();

        /// <summary>Keeps span decoding and BCL parsing state outside generated callers.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <returns>The parsed version, or null.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Version? ReadVersionValue<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            return default(TOptions).ReadJsonValue<ReadVersionValueOperation<TOptions>, Version?>(ref this);
        }

        /// <summary>Runs the scalar kernel with the document codec's concrete code unit.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        private readonly struct ReadVersionValueOperation<TOptions> : ILuminPackJsonReadOperation<Version?> where TOptions : struct, ILuminPackOptions
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public Version? Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged =>
                reader.ReadVersionValueEncoded<TOptions, TCodeUnit>();
        }

        /// <summary>Reads the value in the selected document representation.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The physical code unit.</typeparam>
        /// <returns>The decoded result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Version? ReadVersionValueEncoded<TOptions, TCodeUnit>() where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
        {
#if NET10_0_OR_GREATER
            if (CurrentTokenType == JsonTokenType.String)
                goto SelectedString;
#endif
            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            if (CurrentTokenType == JsonTokenType.Null)
            {
                CompleteValue();
                return null;
            }
#if NET10_0_OR_GREATER
            // The original unselected path decoded characters before parsing, including in its exception messages.
            if (Unsafe.SizeOf<TCodeUnit>() == 1)
                return ParseVersionUtf8(ReadStringUtf8<TOptions>());
        SelectedString:
#endif
            if (Unsafe.SizeOf<TCodeUnit>() != 1)
            {
                var text = ReadStringUtf16<TOptions>();
                CompleteValue();
                return Version.Parse(text);
            }
            var utf8 = ReadStringUtf8<TOptions>();
#if NET10_0_OR_GREATER
            CompleteValue();
            return Version.Parse(utf8);
#else
            return ParseVersionUtf8(utf8);
#endif
        }

        /// <summary>Decodes characters before completing the token and calling the original character parser.</summary>
        /// <param name="utf8">The complete unescaped token.</param>
        /// <returns>The newly parsed version.</returns>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Version ParseVersionUtf8(ReadOnlySpan<byte> utf8)
        {
            using var buffer = new Utf8TextBuffer(utf8.Length, stackalloc char[64]);
            var decoded = buffer.Decode(utf8);
            CompleteValue();
            return Version.Parse(decoded);
        }

        /// <summary>Reads a complete builder value with the library default profile.</summary>
        /// <param name="value">The reusable builder target.</param>
        public void ReadStringBuilder(ref StringBuilder? value) => ReadStringBuilder<LuminPackDefaultOptions>(ref value);

        /// <summary>Reuses a builder after complete decoding while preserving fresh construction and failure publication.</summary>
        /// <param name="value">The reusable builder target.</param>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        [SkipLocalsInit]
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void ReadStringBuilder<TOptions>(ref StringBuilder? value) where TOptions : struct, ILuminPackOptions
        {
            if (CurrentTokenType == JsonTokenType.String)
                goto SelectedString;
            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            if (CurrentTokenType == JsonTokenType.Null)
            {
                CompleteValue();
                value = null;
                return;
            }
        SelectedString:
            if (default(TOptions).JsonByteCount(1) != 1)
            {
                var text = ReadStringUtf16<TOptions>();
                CompleteValue();
                PopulateStringBuilder(ref value, text);
                return;
            }
            var utf8 = ReadStringUtf8<TOptions>();
            using var buffer = new Utf8TextBuffer(utf8.Length, stackalloc char[384]);
            var decoded = buffer.Decode(utf8);
            CompleteValue();
            PopulateStringBuilder(ref value, decoded);
        }

        /// <summary>Preserves the fresh string constructor's capacity and the existing clear-before-append reuse contract.</summary>
        /// <param name="value">The target published after fresh construction or cleared before reuse.</param>
        /// <param name="text">The completely decoded token content.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void PopulateStringBuilder(ref StringBuilder? value, ReadOnlySpan<char> text)
        {
            if (value is null)
            {
                var created = new StringBuilder(Math.Max(16, text.Length));
                created.Append(text);
                value = created;
            }
            else
            {
                value.Clear();
                value.Append(text);
            }
        }

        /// <summary>Reads a complete JSON value into its selected storage.</summary>
        /// <param name = "value">The destination storage.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ref string value) => Read<LuminPackDefaultOptions>(ref value);
        // Let the JIT weigh the combined fresh and reused string paths. Forcing
        // both into each property duplicates token handling in generated loops.
        /// <summary>Reads a complete compiled-profile JSON value into its selected storage.</summary>
        /// <typeparam name = "TOptions">The stateless JSON profile.</typeparam>
        /// <param name = "value">The destination storage.</param>
#if !NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void Read<TOptions>(ref string value)
            where TOptions : struct, ILuminPackOptions
        {
            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            if (CurrentTokenType == JsonTokenType.Null)
            {
                value = null!;
                CompleteValue();
                return;
            }
            if (CurrentTokenType != JsonTokenType.String)
                LuminPackExceptionHelper.ThrowFormatException("Expected string token");
            if (default(TOptions).JsonByteCount(1) == 1)
            {
#if NET8_0_OR_GREATER
                if (value is null && UseUtf8StringScan && IsBuiltInStrictJson<TOptions>())
                {
                    value = ReadFreshUtf8<TOptions>();
                    CompleteValue();
                    return;
                }
#else
                if (value is null && IsBuiltInStrictJson<TOptions>() && Buffer.Length - Position >= 17 &&
                    LuminPackBurst.TryMixedLiteral(Buffer.Slice(Position + 1), out int consumed) is { } mixed)
                {
                    Advance(consumed + 1);
                    value = mixed;
                    CompleteValue();
                    return;
                }
#endif
                var text = ReadStringUtf8<TOptions>();
                if (value is null || !StringSerializer.MatchesUtf8(text, value))
                    value = CreateUtf8String(text);
            }
            else
            {
                var text = ReadStringUtf16<TOptions>();
                if (value is null || !text.SequenceEqual(value.AsSpan()))
                    value = new string(text);
            }
            CompleteValue();
        }
        /// <summary>Raises the exception for malformed json.</summary>
        /// <param name = "message">The message describing the failure.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ThrowMalformedJson(string message) => LuminPackExceptionHelper.ThrowFormatException(message);
        /// <summary>Performs the skip string token step for the current operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SkipStringToken()
        {
            SkipStringToken<LuminPackDefaultOptions>();
        }

        /// <summary>Reads string utf8 from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<byte> ReadStringUtf8()
        {
            return ReadStringUtf8<LuminPackDefaultOptions>();
        }

        /// <summary>Reads string utf8 from the current input.</summary>
        /// <param name = "unescape">The unescape used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<byte> ReadStringUtf8(bool unescape)
        {
            return ReadStringUtf8<LuminPackDefaultOptions>(unescape);
        }

        /// <summary>Reads string from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private string ReadString()
        {
            return ReadString<LuminPackDefaultOptions>();
        }

        /// <summary>Reads string utf16 from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<char> ReadStringUtf16()
        {
            return ReadStringUtf16<LuminPackDefaultOptions>();
        }

        /// <summary>Reads string utf16 from the current input.</summary>
        /// <param name = "unescape">The unescape used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<char> ReadStringUtf16(bool unescape)
        {
            return ReadStringUtf16<LuminPackDefaultOptions>(unescape);
        }

        /// <summary>Performs the skip string utf8 step for the current operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SkipStringUtf8()
        {
            SkipStringUtf8<LuminPackDefaultOptions>();
        }

        /// <summary>Performs the skip string utf16 step for the current operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SkipStringUtf16()
        {
            SkipStringUtf16<LuminPackDefaultOptions>();
        }

        // The shared scanner already checked literal control characters and the closing quote.
        // Skipping still validates every escape, but never creates a scratch buffer.
        /// <summary>Validates string escapes before the operation continues.</summary>
        /// <param name = "source">The input data to process.</param>
        private static void ValidateStringEscapes(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                int index = source[0] == '\\' ? 0 : source.IndexOf((byte)'\\');
                if (index < 0)
                    return;
                source = source.Slice(index + 1);
                if (source.IsEmpty)
                    LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                byte escape = source[0];
                source = source.Slice(1);
                switch (escape)
                {
                    case (byte)'"':
                    case (byte)'\\':
                    case (byte)'/':
                    case (byte)'b':
                    case (byte)'f':
                    case (byte)'n':
                    case (byte)'r':
                    case (byte)'t':
                        break;
                    case (byte)'u':
                    {
                        int codeUnit = ParseHex4(source, 0);
                        source = source.Slice(4);
                        if ((uint)(codeUnit - 0xD800) <= 0x3FFu)
                        {
                            if (source.Length < 6 || source[0] != '\\' || source[1] != 'u')
                                LuminPackExceptionHelper.ThrowFormatException("A high surrogate must be followed by a low surrogate");
                            int low = ParseHex4(source, 2);
                            if ((uint)(low - 0xDC00) > 0x3FFu)
                                LuminPackExceptionHelper.ThrowFormatException("Invalid low surrogate in JSON string");
                            source = source.Slice(6);
                        }
                        else if ((uint)(codeUnit - 0xDC00) <= 0x3FFu)
                            LuminPackExceptionHelper.ThrowFormatException("Unexpected low surrogate in JSON string");
                        break;
                    }

                    default:
                        LuminPackExceptionHelper.ThrowFormatException("Invalid JSON escape sequence");
                        break;
                }
            }
        }

        /// <summary>Validates string escapes before the operation continues.</summary>
        /// <param name = "source">The input data to process.</param>
        private static void ValidateStringEscapes(ReadOnlySpan<char> source)
        {
            while (!source.IsEmpty)
            {
                int index = source[0] == '\\' ? 0 : source.IndexOf('\\');
                if (index < 0)
                    return;
                source = source.Slice(index + 1);
                if (source.IsEmpty)
                    LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                char escape = source[0];
                source = source.Slice(1);
                switch (escape)
                {
                    case '"':
                    case '\\':
                    case '/':
                    case 'b':
                    case 'f':
                    case 'n':
                    case 'r':
                    case 't':
                        break;
                    case 'u':
                    {
                        int codeUnit = ParseHex4(source, 0);
                        source = source.Slice(4);
                        if ((uint)(codeUnit - 0xD800) <= 0x3FFu)
                        {
                            if (source.Length < 6 || source[0] != '\\' || source[1] != 'u')
                                LuminPackExceptionHelper.ThrowFormatException("A high surrogate must be followed by a low surrogate");
                            int low = ParseHex4(source, 2);
                            if ((uint)(low - 0xDC00) > 0x3FFu)
                                LuminPackExceptionHelper.ThrowFormatException("Invalid low surrogate in JSON string");
                            source = source.Slice(6);
                        }
                        else if ((uint)(codeUnit - 0xDC00) <= 0x3FFu)
                            LuminPackExceptionHelper.ThrowFormatException("Unexpected low surrogate in JSON string");
                        break;
                    }

                    default:
                        LuminPackExceptionHelper.ThrowFormatException("Invalid JSON escape sequence");
                        break;
                }
            }
        }

        // Small subsequent growth can reserve extra space. Larger tokens still request their exact width.
        private const int MaxAmortizedJsonScratchBytes = 4096;

        /// <summary>Computes the spare space for replacement escape buffers below the growth limit.</summary>
        /// <param name="previous">The smaller buffer's capacity, or zero for a first read.</param>
        /// <param name="required">The raw token width in code units.</param>
        /// <param name="limit">The largest code-unit capacity eligible for spare space.</param>
        /// <returns>The capacity of the replacement array.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int GetJsonStringScratchCapacity(int previous, int required, int limit)
        {
            if (required >= limit)
                return required;
            return Math.Max(required, Math.Min(limit, previous + previous / 2));
        }

        private const int DenseLiteralProbe = 16;

#if NET8_0_OR_GREATER
        // After the scanner consumes \u, wait past all four hex digits before searching again.
        private const int EarlyLiteralProbe = 5;

        /// <summary>Delays the next search when the last one covered only a short literal run.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <param name="distance">The number of literal code units found by the search.</param>
        /// <returns>The scalar prefix length for the next run, in code units.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int NextLiteralProbe<TOptions>(int distance) where TOptions : struct, ILuminPackOptions
        {
            // Keep the original JsonByteCount call frequency for profiles with user callbacks.
            if (!CanReadQuotedScalarToken<TOptions>())
                return 32;

            // An early search should cover at least the rest of a dense prefix to pay for itself.
            // Use the last search as a hint for decoding too. Both passes still check every run.
            return distance < DenseLiteralProbe - EarlyLiteralProbe ? DenseLiteralProbe : EarlyLiteralProbe;
        }
#endif

        /// <summary>Ensures reusable scratch space for an entire validated raw UTF-8 string.</summary>
        /// <param name="length">The raw byte count without quotes.</param>
        /// <returns>The current reader's scratch buffer.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte[] EnsureUtf8StringScratch(int length)
        {
            if (Utf8StringScratch is null || Utf8StringScratch.Length < length)
            {
                var state = OptionState;
                if (state.JsonUtf8StringScratch is null || state.JsonUtf8StringScratch.Length < length)
                    state.JsonUtf8StringScratch = new byte[GetJsonStringScratchCapacity(
                        state.JsonUtf8StringScratch?.Length ?? 0, length, MaxAmortizedJsonScratchBytes)];
                Utf8StringScratch = state.JsonUtf8StringScratch;
            }
            return Utf8StringScratch;
        }

        /// <summary>Decodes the checked UTF-8 token into reusable scratch storage.</summary>
        /// <param name="source">The raw token without its quotes.</param>
        /// <param name="probeLength">The scanner's preferred scalar prefix length in bytes.</param>
        /// <returns>The decoded bytes.</returns>
        private ReadOnlySpan<byte> UnescapeUtf8(ReadOnlySpan<byte> source, int probeLength)
        {
            Span<byte> destination = EnsureUtf8StringScratch(source.Length);
            int sourceIndex = 0;
            int destinationIndex = 0;
#if NET8_0_OR_GREATER
            probeLength = Math.Min(probeLength, DenseLiteralProbe);
            int literalProbe = probeLength;
#else
            if (source.Length >= 16)
                sourceIndex = LuminPackBurst.UnescapeJson(source, destination, out destinationIndex);
#endif
            while (sourceIndex < source.Length)
            {
                byte value = source[sourceIndex++];
                if (value != '\\')
                {
                    if (value < 0x20)
                        LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
                    destination[destinationIndex++] = value;
#if NET8_0_OR_GREATER
                    if (sourceIndex == literalProbe && source.Length - sourceIndex >= 16 && source[sourceIndex] != '\\')
                    {
                        var remaining = source.Slice(sourceIndex);
                        int runLength = LuminPackJsonStringScan.IndexOfSpecialInRun(remaining);
                        if (runLength < 0)
                            runLength = remaining.Length;
                        // Public scratch can alias the input, so keep overlap-safe copying.
                        remaining.Slice(0, runLength).CopyTo(destination.Slice(destinationIndex));
                        sourceIndex += runLength;
                        destinationIndex += runLength;
                        literalProbe = unchecked(sourceIndex + probeLength);
                    }
#endif
                    continue;
                }

                if (sourceIndex >= source.Length)
                    LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                byte escape = source[sourceIndex++];
                switch (escape)
                {
                    case (byte)'u':
                    {
                        if (CanDecodeUnicodeRun && source.Length - sourceIndex >= 22 &&
                            source[sourceIndex + 16] == '\\' && source[sourceIndex + 17] == 'u')
                        {
                            var run = DecodeUnicodeRun(source.Slice(sourceIndex - 2), destination.Slice(destinationIndex));
                            if (run.Consumed != 0)
                            {
                                sourceIndex += run.Consumed - 2;
                                destinationIndex += run.Written;
                                break;
                            }
                        }
                        int scalar = ParseHex4(source, sourceIndex);
                        sourceIndex += 4;
                        if ((uint)(scalar - 0xD800) <= 0x3FFu)
                        {
                            if (sourceIndex + 6 > source.Length || source[sourceIndex] != '\\' || source[sourceIndex + 1] != 'u')
                            {
                                LuminPackExceptionHelper.ThrowFormatException("A high surrogate must be followed by a low surrogate");
                            }

                            int low = ParseHex4(source, sourceIndex + 2);
                            if ((uint)(low - 0xDC00) > 0x3FFu)
                                LuminPackExceptionHelper.ThrowFormatException("Invalid low surrogate in JSON string");
                            sourceIndex += 6;
                            scalar = 0x10000 + ((scalar - 0xD800) << 10) + (low - 0xDC00);
                        }
                        else if ((uint)(scalar - 0xDC00) <= 0x3FFu)
                        {
                            LuminPackExceptionHelper.ThrowFormatException("Unexpected low surrogate in JSON string");
                        }

                        WriteUtf8Scalar(destination, ref destinationIndex, scalar);
                        break;
                    }

                    default:
                        byte simple = Utf8EscapeTables.Simple[escape];
                        if (simple == 0)
                            LuminPackExceptionHelper.ThrowFormatException("Invalid JSON escape sequence");
                        destination[destinationIndex++] = simple;
                        break;
                }
#if NET8_0_OR_GREATER
                literalProbe = unchecked(sourceIndex + probeLength);
#endif
            }

            return destination.Slice(0, destinationIndex);
        }

        /// <summary>Decodes the checked UTF-16 token into reusable scratch storage.</summary>
        /// <param name="source">The raw token without its quotes.</param>
        /// <param name="probeLength">The scanner's preferred scalar prefix length in characters.</param>
        /// <returns>The decoded characters.</returns>
        private ReadOnlySpan<char> UnescapeUtf16(ReadOnlySpan<char> source, int probeLength)
        {
            if (Utf16StringScratch is null || Utf16StringScratch.Length < source.Length)
            {
                var state = OptionState;
                if (state.JsonUtf16StringScratch is null || state.JsonUtf16StringScratch.Length < source.Length)
                    state.JsonUtf16StringScratch = new char[GetJsonStringScratchCapacity(
                        state.JsonUtf16StringScratch?.Length ?? 0, source.Length, MaxAmortizedJsonScratchBytes / sizeof(char))];
                Utf16StringScratch = state.JsonUtf16StringScratch;
            }
            Span<char> destination = Utf16StringScratch;
            int sourceIndex = 0;
            int destinationIndex = 0;
#if NET8_0_OR_GREATER
            probeLength = Math.Min(probeLength, DenseLiteralProbe);
            int literalProbe = probeLength;
#endif
            while (sourceIndex < source.Length)
            {
                char value = source[sourceIndex++];
                if (value != '\\')
                {
                    if (value < 0x20)
                        LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
                    destination[destinationIndex++] = value;
#if NET8_0_OR_GREATER
                    if (sourceIndex == literalProbe && source.Length - sourceIndex >= 16 && source[sourceIndex] != '\\')
                    {
                        var remaining = source.Slice(sourceIndex);
                        int runLength = LuminPackJsonStringScan.IndexOfSpecialInRun(remaining);
                        if (runLength < 0)
                            runLength = remaining.Length;
                        // Public scratch can alias the input, so keep overlap-safe copying.
                        remaining.Slice(0, runLength).CopyTo(destination.Slice(destinationIndex));
                        sourceIndex += runLength;
                        destinationIndex += runLength;
                        literalProbe = unchecked(sourceIndex + probeLength);
                    }
#endif
                    continue;
                }

                if (sourceIndex >= source.Length)
                    LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                char escape = source[sourceIndex++];
                switch (escape)
                {
                    case 'u':
                    {
                        if (CanDecodeUnicodeRun && source.Length - sourceIndex >= 22 &&
                            source[sourceIndex + 16] == '\\' && source[sourceIndex + 17] == 'u')
                        {
                            int groups = DecodeUnicodeRun(source.Slice(sourceIndex - 2), destination.Slice(destinationIndex));
                            if (groups != 0)
                            {
                                sourceIndex += groups * 24 - 2;
                                destinationIndex += groups * 4;
                                break;
                            }
                        }
                        int codeUnit = ParseHex4(source, sourceIndex);
                        sourceIndex += 4;
                        if ((uint)(codeUnit - 0xD800) <= 0x3FFu)
                        {
                            if (sourceIndex + 6 > source.Length || source[sourceIndex] != '\\' || source[sourceIndex + 1] != 'u')
                            {
                                LuminPackExceptionHelper.ThrowFormatException("A high surrogate must be followed by a low surrogate");
                            }

                            int low = ParseHex4(source, sourceIndex + 2);
                            if ((uint)(low - 0xDC00) > 0x3FFu)
                                LuminPackExceptionHelper.ThrowFormatException("Invalid low surrogate in JSON string");
                            sourceIndex += 6;
                            destination[destinationIndex++] = (char)codeUnit;
                            destination[destinationIndex++] = (char)low;
                        }
                        else if ((uint)(codeUnit - 0xDC00) <= 0x3FFu)
                        {
                            LuminPackExceptionHelper.ThrowFormatException("Unexpected low surrogate in JSON string");
                        }
                        else
                        {
                            destination[destinationIndex++] = (char)codeUnit;
                        }

                        break;
                    }

                    default:
                        byte simple = escape < 128 ? Utf8EscapeTables.Simple[escape] : (byte)0;
                        if (simple == 0)
                            LuminPackExceptionHelper.ThrowFormatException("Invalid JSON escape sequence");
                        destination[destinationIndex++] = (char)simple;
                        break;
                }
#if NET8_0_OR_GREATER
                literalProbe = unchecked(sourceIndex + probeLength);
#endif
            }

            return Utf16StringScratch.AsSpan(0, destinationIndex);
        }

        /// <summary>Writes utf8 scalar to the current output.</summary>
        /// <param name = "destination">The destination receiving the result.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "scalar">The scalar used by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteUtf8Scalar(Span<byte> destination, ref int index, int scalar)
        {
            if (scalar <= 0x7F)
            {
                destination[index++] = (byte)scalar;
            }
            else if (scalar <= 0x7FF)
            {
                destination[index++] = (byte)(0xC0 | (scalar >> 6));
                destination[index++] = (byte)(0x80 | (scalar & 0x3F));
            }
            else if (scalar <= 0xFFFF)
            {
                destination[index++] = (byte)(0xE0 | (scalar >> 12));
                destination[index++] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
                destination[index++] = (byte)(0x80 | (scalar & 0x3F));
            }
            else
            {
                destination[index++] = (byte)(0xF0 | (scalar >> 18));
                destination[index++] = (byte)(0x80 | ((scalar >> 12) & 0x3F));
                destination[index++] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
                destination[index++] = (byte)(0x80 | (scalar & 0x3F));
            }
        }

        /// <summary>Reads string choice from the current input.</summary>
        /// <param name = "firstUtf8">The first utf8 used by this operation.</param>
        /// <param name = "firstUtf16">The first utf16 used by this operation.</param>
        /// <param name = "secondUtf8">The second utf8 used by this operation.</param>
        /// <param name = "secondUtf16">The second utf16 used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int ReadStringChoice(ReadOnlySpan<byte> firstUtf8, ReadOnlySpan<char> firstUtf16, ReadOnlySpan<byte> secondUtf8, ReadOnlySpan<char> secondUtf16)
        {
            return ReadStringChoice<LuminPackDefaultOptions>(firstUtf8, firstUtf16, secondUtf8, secondUtf16);
        }

        /// <summary>Performs the parse unsigned digits step for the current operation.</summary>
        /// <param name = "start">The start used by this operation.</param>
        /// <param name = "end">The end used by this operation.</param>
        /// <param name = "error">The error used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong ParseUnsignedDigits(int start, int end, string error)
        {
            return ParseUnsignedDigits<LuminPackDefaultOptions>(start, end, error);
        }

#if NET8_0_OR_GREATER
        /// <summary>Bounds the legacy parser to complete mantissas with an unambiguous nonzero tail.</summary>
        /// <param name="span">The nonempty ASCII number token already validated by numeric scanning.</param>
        /// <returns>Whether the parser can avoid its untrimmed, all-zero fractional-tail rounding path.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanParseShortFloatingPointUtf8(ReadOnlySpan<byte> span)
        {
            if ((uint)(span.Length - 1) >= 19u)
                return false;
            int exponent = span.IndexOfAny((byte)'e', (byte)'E');
            return span[exponent < 0 ? span.Length - 1 : exponent - 1] != (byte)'0';
        }
#endif

        /// <summary>Performs the fallback parse float utf8 step for the current operation.</summary>
        /// <param name = "span">The buffer used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float FallbackParseFloatUtf8(ReadOnlySpan<byte> span)
        {
            float v;
            bool parsed;
            if (span.Length >= LongNumberThreshold)
                parsed = TryParseLongNumber(span, out v);
#if NET8_0_OR_GREATER
            else if (CanParseShortFloatingPointUtf8(span))
                parsed = Utf8Parser.TryParse(span, out v, out int consumed) && consumed == span.Length;
            else
                parsed = float.TryParse(span, System.Globalization.NumberStyles.Float, System.Globalization.NumberFormatInfo.InvariantInfo, out v);
#else
            else
            {
                char[]? rented = null;
                Span<char> chars = span.Length <= 256 ? stackalloc char[span.Length] : (rented = ArrayPool<char>.Shared.Rent(span.Length));
                try
                {
                    // Numeric scanning has already validated the complete ASCII token.
                    for (int i = 0; i < span.Length; i++)
                        chars[i] = (char)span[i];
                    return FallbackParseFloatUtf16(chars.Slice(0, span.Length));
                }
                finally
                {
                    if (rented != null)
                        ArrayPool<char>.Shared.Return(rented);
                }
            }
#endif
            if (!parsed)
                LuminPackExceptionHelper.ThrowFormatException("Invalid JSON floating-point number");
            if (float.IsInfinity(v))
                LuminPackExceptionHelper.ThrowFormatException("JSON number overflows the target type");
            return v;
        }

        /// <summary>Performs the fallback parse float utf16 step for the current operation.</summary>
        /// <param name = "chars">The chars used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float FallbackParseFloatUtf16(ReadOnlySpan<char> chars)
        {
            float v;
            bool parsed = chars.Length >= LongNumberThreshold
                ? TryParseLongNumber(chars, out v)
                : float.TryParse(chars, System.Globalization.NumberStyles.Float, System.Globalization.NumberFormatInfo.InvariantInfo, out v);
            if (!parsed)
                LuminPackExceptionHelper.ThrowFormatException("Invalid JSON floating-point number");
            if (float.IsInfinity(v))
                LuminPackExceptionHelper.ThrowFormatException("JSON number overflows the target type");
            return v;
        }

        /// <summary>Performs the fallback parse double utf8 step for the current operation.</summary>
        /// <param name = "span">The buffer used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double FallbackParseDoubleUtf8(ReadOnlySpan<byte> span)
        {
            double v;
            bool parsed;
            if (span.Length >= LongNumberThreshold)
                parsed = TryParseLongNumber(span, out v);
#if NET8_0_OR_GREATER
            else if (CanParseShortFloatingPointUtf8(span))
                parsed = Utf8Parser.TryParse(span, out v, out int consumed) && consumed == span.Length;
            else
                parsed = double.TryParse(span, System.Globalization.NumberStyles.Float, System.Globalization.NumberFormatInfo.InvariantInfo, out v);
#else
            else
            {
                char[]? rented = null;
                Span<char> chars = span.Length <= 256 ? stackalloc char[span.Length] : (rented = ArrayPool<char>.Shared.Rent(span.Length));
                try
                {
                    for (int i = 0; i < span.Length; i++)
                        chars[i] = (char)span[i];
                    return FallbackParseDoubleUtf16(chars.Slice(0, span.Length));
                }
                finally
                {
                    if (rented != null)
                        ArrayPool<char>.Shared.Return(rented);
                }
            }
#endif
            if (!parsed)
                LuminPackExceptionHelper.ThrowFormatException("Invalid JSON floating-point number");
            if (double.IsInfinity(v))
                LuminPackExceptionHelper.ThrowFormatException("JSON number overflows the target type");
            return v;
        }

        /// <summary>Performs the fallback parse double utf16 step for the current operation.</summary>
        /// <param name = "chars">The chars used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double FallbackParseDoubleUtf16(ReadOnlySpan<char> chars)
        {
            double v;
            bool parsed = chars.Length >= LongNumberThreshold
                ? TryParseLongNumber(chars, out v)
                : double.TryParse(chars, System.Globalization.NumberStyles.Float, System.Globalization.NumberFormatInfo.InvariantInfo, out v);
            if (!parsed)
                LuminPackExceptionHelper.ThrowFormatException("Invalid JSON floating-point number");
            if (double.IsInfinity(v))
                LuminPackExceptionHelper.ThrowFormatException("JSON number overflows the target type");
            return v;
        }

        /// <summary>Performs the skip string token step for the current operation.</summary>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        /// <param name="counting">Allow a character escape during lookahead before the typed read.</param>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void SkipStringToken<TOptions>(bool counting = false)
            where TOptions : struct, ILuminPackOptions
        {
            // The scalar token switch already selected a string or a property name.
            // Keep the original encoding checks for profiles that can execute customer code.
            bool utf8 = default(TOptions).JsonByteCount(1) == 1;
            if (counting && CurrentTokenType == JsonTokenType.String &&
                (!utf8 || (Remaining >= 8 && Buffer[Position + 1] == '\\')) &&
                TryReadEscapedCodeUnit<TOptions>(utf8, out _))
                return;
            if (utf8)
            {
                if (LuminPackMarshal.ConstantStringProfile<TOptions>())
                    _ = ReadSelectedStringUtf8<TOptions>(false);
                else
                    SkipStringUtf8<TOptions>();
            }
            else if (LuminPackMarshal.ConstantStringProfile<TOptions>())
                _ = ReadSelectedStringUtf16<TOptions>(false);
            else
                SkipStringUtf16<TOptions>();
        }

        /// <summary>Reads string utf8 from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<byte> ReadStringUtf8<TOptions>()
            where TOptions : struct, ILuminPackOptions => ReadStringUtf8<TOptions>(true);
        /// <summary>Reads string utf8 from the current input.</summary>
        /// <param name = "unescape">The unescape used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<byte> ReadStringUtf8<TOptions>(bool unescape)
            where TOptions : struct, ILuminPackOptions
        {
            if (CurrentTokenType != JsonTokenType.String && CurrentTokenType != JsonTokenType.PropertyName)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Expected string");
            if (!(default(TOptions).JsonByteCount(1) == 1))
                LuminPackExceptionHelper.ThrowInvalidOperationException("The reader is configured for UTF-16 JSON");
            return ReadSelectedStringUtf8<TOptions>(unescape);
        }

        /// <summary>Checks and consumes UTF-8 content after selecting a string token and its encoding.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <param name="unescape">Whether to decode escapes after validating them.</param>
        /// <returns>The string content.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<byte> ReadSelectedStringUtf8<TOptions>(bool unescape)
            where TOptions : struct, ILuminPackOptions
        {
            Advance(1);
            int start = Position;
            int scan = Position;
#if NET8_0_OR_GREATER
            var remaining = Buffer.Slice(Position);
            bool ascii = false;
            int special = UseUtf8StringScan && (!unescape || IsBuiltInStrictJson<TOptions>())
                ? FindUtf8StringSpecial(remaining, out ascii)
                : LuminPackJsonStringScan.IndexOfSpecial(remaining);
            if (special >= 0 && remaining[special] == '"')
            {
                if (!IsBuiltInStrictJson<TOptions>() || !ascii)
                    default(TOptions).ValidateJsonUtf8(remaining.Slice(0, special));
                AdvanceFromPosition(start, special + 1);
                return remaining.Slice(0, special);
            }

            if (special < 0)
                LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
            if (remaining[special] < 0x20)
                LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
            scan += special;
#endif
            return ReadStringUtf8Escaped<TOptions>(start, scan, unescape);
        }

        /// <summary>Scans a string token containing escapes or other special bytes, outside the inlined fast path.</summary>
        /// <param name = "start">The first content position.</param>
        /// <param name = "scan">The first position not yet scanned.</param>
        /// <param name = "unescape">Whether escapes are decoded rather than only validated.</param>
        /// <returns>The string content.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private ReadOnlySpan<byte> ReadStringUtf8Escaped<TOptions>(int start, int scan, bool unescape)
            where TOptions : struct, ILuminPackOptions
        {
            bool hasEscape = false;
#if NET8_0_OR_GREATER
            int probeLength = NextLiteralProbe<TOptions>(scan - start);
            // The first special unit is a backslash. Keep a final escape pair in the scalar loop.
            if (Internal.Simd128.CanScanText && CanReadQuotedScalarToken<TOptions>() &&
                scan - start < DenseLiteralProbe && Buffer.Length - scan >= 32 && Buffer[scan + 2] != '"')
            {
                hasEscape = true;
                scan += ScanEscapedBlocks<byte>(Buffer.Slice(scan), 92, 34, 32, out probeLength);
            }
#else
            int probeLength = DenseLiteralProbe;
            if (Buffer.Length - scan >= 32 && Buffer[scan] == '\\' && CanReadQuotedScalarToken<TOptions>())
            {
                hasEscape = true;
                scan += LuminPackBurst.ScanEscapes(Buffer.Slice(scan), 1, ref probeLength);
            }
            bool scanWithSwar = Buffer.Length - scan >= 32;
#endif
            int literalProbe = unchecked(scan + probeLength);
            while (scan < Buffer.Length)
            {
#if !NET8_0_OR_GREATER
                // Do not cross the native boundary for short tokens just
                // because more JSON happens to follow the closing quote.
                if (scan == literalProbe && Buffer.Length - scan >= 128)
                {
                    int length = LuminPackBurst.JsonLiteralLength(Buffer.Slice(scan));
                    if (length > 0)
                    {
                        scan += length;
                        continue;
                    }
                }
                if (scanWithSwar && Buffer.Length - scan >= Unsafe.SizeOf<IntPtr>())
                {
                    nuint word = Unsafe.ReadUnaligned<nuint>(
                        ref Unsafe.Add(ref MemoryMarshal.GetReference(Buffer), (nint)(uint)scan));
                    if (LuminPackJsonStringScan.StopMask<byte>(word) == 0)
                    {
                        scan += Unsafe.SizeOf<IntPtr>();
                        continue;
                    }
                }
#endif
                byte b = Buffer[scan];
                if (b == '"')
                {
                    var raw = Buffer.Slice(start, scan - start);
                    default(TOptions).ValidateJsonUtf8(raw);
                    Position = scan + 1;
                    if (!hasEscape)
                        return raw;
                    if (unescape)
                        return UnescapeUtf8(raw, probeLength);
                    ValidateStringEscapes(raw);
                    return raw;
                }
                else if (b == '\\')
                {
                    hasEscape = true;
                    scan++;
                    if (scan >= Buffer.Length)
                        LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                    scan++;
                    literalProbe = unchecked(scan + probeLength);
                }
                else
                {
                    if (b < 0x20)
                        LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
                    scan++;
#if NET8_0_OR_GREATER
                    if (scan == literalProbe && Buffer.Length - scan >= 32)
                    {
                        int special = FindStringSpecial<TOptions>(scan);
                        if (special < 0)
                            break;
                        probeLength = NextLiteralProbe<TOptions>(special);
                        scan += special;
                    }
#endif
                }
            }

            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
            return default;
        }

        /// <summary>Reads string from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private string ReadString<TOptions>()
            where TOptions : struct, ILuminPackOptions
        {
            return default(TOptions).ReadJsonValue<ReadStringOperation<TOptions>, string>(ref this);
        }

        /// <summary>Runs the scalar kernel with the document codec's concrete code unit.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        private readonly struct ReadStringOperation<TOptions> : ILuminPackJsonReadOperation<string> where TOptions : struct, ILuminPackOptions
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public string Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged =>
                reader.ReadStringEncoded<TOptions, TCodeUnit>();
        }

        /// <summary>Reads the value in the selected document representation.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The physical code unit.</typeparam>
        /// <returns>The decoded result.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private string ReadStringEncoded<TOptions, TCodeUnit>() where TOptions : struct, ILuminPackOptions where TCodeUnit : unmanaged
        {
            if ((Unsafe.SizeOf<TCodeUnit>() == 1))
            {
#if NET8_0_OR_GREATER
                if (UseUtf8StringScan && IsBuiltInStrictJson<TOptions>() && CurrentTokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                    return ReadFreshUtf8<TOptions>();
#endif
                var utf8 = ReadStringUtf8<TOptions>();
                return CreateUtf8String(utf8);
            }
            else
            {
                var utf16 = ReadStringUtf16<TOptions>();
                return new string (utf16);
            }
        }

        /// <summary>Creates decoded UTF-8 text through the shared original string allocation kernel.</summary>
        /// <param name="utf8">The complete, already decoded token content.</param>
        /// <returns>The immutable token string.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static string CreateUtf8String(ReadOnlySpan<byte> utf8)
        {
#if NET8_0_OR_GREATER
            if ((uint)(utf8.Length - 1) <= 2)
            {
                var tinyAscii = StringSerializer.ReadTinyAsciiString(ref MemoryMarshal.GetReference(utf8), utf8.Length);
                if (tinyAscii is not null)
                    return tinyAscii;
                return DecodeShortUtf8(utf8);
            }
            if ((uint)(utf8.Length - 17) <= 15)
            {
                var ascii = global::LuminPack.Internal.ShortAsciiTranscoder.TryDecodeMedium(ref MemoryMarshal.GetReference(utf8), utf8.Length);
                return ascii ?? DecodeShortUtf8(utf8);
            }

#endif
            if ((uint)(utf8.Length - 4) <= 12)
            {
                var ascii = StringSerializer.TryDecodeShortAscii(ref MemoryMarshal.GetReference(utf8), utf8.Length);
                if (ascii is not null)
                    return ascii;
#if NET8_0_OR_GREATER
                return DecodeShortUtf8(utf8);
#endif
            }
            return Encoding.UTF8.GetString(utf8);
        }

#if NET8_0_OR_GREATER
        /// <summary>Materializes a token of at most 32 bytes without a separate character count.</summary>
        /// <param name="utf8">The complete bounded token.</param>
        /// <returns>The decoded token with the platform's UTF-8 replacement behavior.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DecodeShortUtf8(ReadOnlySpan<byte> utf8)
        {
            // The platform decoder produces at most one UTF-16 code unit per input byte,
            // including the single-character replacement for an invalid sequence.
            Span<char> chars = stackalloc char[32];
            int written = Encoding.UTF8.GetChars(utf8, chars);
            return written == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, written));
        }
#endif

        /// <summary>Reads string utf16 from the current input.</summary>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<char> ReadStringUtf16<TOptions>()
            where TOptions : struct, ILuminPackOptions => ReadStringUtf16<TOptions>(true);
        /// <summary>Reads string utf16 from the current input.</summary>
        /// <param name = "unescape">The unescape used by this operation.</param>
        /// <param name = "probeSingleCodeUnit">Whether to check a bounded single-unit token before general scanning.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<char> ReadStringUtf16<TOptions>(bool unescape, bool probeSingleCodeUnit = false)
            where TOptions : struct, ILuminPackOptions
        {
            if (CurrentTokenType != JsonTokenType.String && CurrentTokenType != JsonTokenType.PropertyName)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Expected string");
            if ((default(TOptions).JsonByteCount(1) == 1))
                LuminPackExceptionHelper.ThrowInvalidOperationException("The reader is configured for UTF-8 JSON");
            return ReadSelectedStringUtf16<TOptions>(unescape, probeSingleCodeUnit);
        }

        /// <summary>Checks and consumes UTF-16 content after selecting a string token and its encoding.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <param name="unescape">Whether to decode escapes after validating them.</param>
        /// <param name="probeSingleCodeUnit">Whether the caller reads a character and expects one code unit.</param>
        /// <returns>The string content.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ReadOnlySpan<char> ReadSelectedStringUtf16<TOptions>(bool unescape, bool probeSingleCodeUnit = false)
            where TOptions : struct, ILuminPackOptions
        {
            int position = Position;
            AdvanceFromPosition(position, sizeof(char));
            int start = position + sizeof(char);
            int scan = start;
#if NET8_0_OR_GREATER
            int available = (int)((uint)(Buffer.Length - start) >> 1);
            ref char first = ref Unsafe.As<byte, char>(ref Current);
            var charSpan = LuminPackMarshal.CreateReadOnlySpan(ref first, available);
            if (probeSingleCodeUnit && CanReadQuotedScalarToken<TOptions>() && available >= 2 &&
                first is not ('\\' or '"') and >= ' ' && charSpan[1] == '"')
            {
                AdvanceFromPosition(start, 2 * sizeof(char));
                return LuminPackMarshal.CreateReadOnlySpan(ref first, 1);
            }

            int special = unescape || !LuminPackMarshal.ConstantStringProfile<TOptions>() ? -1 : FindPlainUtf16Quote(charSpan);
            if (special < 0)
                special = LuminPackJsonStringScan.IndexOfSpecial(charSpan);
            if (special >= 0 && charSpan[special] == '"')
            {
                AdvanceFromPosition(start, (special + 1) * sizeof(char));
                return LuminPackMarshal.CreateReadOnlySpan(ref first, special);
            }

            if (special < 0)
                LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
            if (charSpan[special] < 0x20)
                LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
            scan += special * 2;
#endif
            return ReadStringUtf16Escaped<TOptions>(start, scan, unescape);
        }

        /// <summary>Scans a string token containing escapes or other special bytes, outside the inlined fast path.</summary>
        /// <param name = "start">The first content position.</param>
        /// <param name = "scan">The first position not yet scanned.</param>
        /// <param name = "unescape">Whether escapes are decoded rather than only validated.</param>
        /// <returns>The string content.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private ReadOnlySpan<char> ReadStringUtf16Escaped<TOptions>(int start, int scan, bool unescape)
            where TOptions : struct, ILuminPackOptions
        {
            bool hasEscape = false;
#if NET8_0_OR_GREATER
            int probeLength = NextLiteralProbe<TOptions>((scan - start) / sizeof(char));
            // The first special unit is a backslash. Keep a final escape pair in the scalar loop.
            if (Internal.Simd128.CanScanText && CanReadQuotedScalarToken<TOptions>() &&
                scan - start < DenseLiteralProbe * sizeof(char) && Buffer.Length - scan >= 32 * sizeof(char) &&
                MemoryMarshal.Cast<byte, char>(Buffer.Slice(scan))[2] != '"')
            {
                hasEscape = true;
                scan += ScanEscapedBlocks<ushort>(MemoryMarshal.Cast<byte, ushort>(Buffer.Slice(scan)), 92, 34, 32, out probeLength);
            }
#else
            int probeLength = DenseLiteralProbe;
            if (Buffer.Length - scan >= 64 && Buffer[scan] == '\\' && Buffer[scan + 1] == 0 &&
                CanReadQuotedScalarToken<TOptions>())
            {
                hasEscape = true;
                scan += LuminPackBurst.ScanEscapes(Buffer.Slice(scan), 2, ref probeLength);
            }
#endif
            int literalProbe = unchecked(scan + probeLength * sizeof(char));
            while (Buffer.Length - scan >= sizeof(char))
            {
                char c = LuminPackReader.Read<char>(ref Unsafe.Add(ref MemoryMarshal.GetReference(Buffer), (nint)(uint)(scan)));
                if (c == '"')
                {
                    int byteCount = scan - start;
                    var bytes = Buffer.Slice(start, byteCount);
                    var raw = MemoryMarshal.Cast<byte, char>(bytes);
                    Position = scan + 2;
                    if (!hasEscape)
                        return raw;
                    if (unescape)
                        return UnescapeUtf16(raw, probeLength);
                    ValidateStringEscapes(raw);
                    return raw;
                }

                if (c == '\\')
                {
                    hasEscape = true;
                    scan += 2;
                    if (Buffer.Length - scan < sizeof(char))
                        LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON escape sequence");
                    scan += 2;
                    literalProbe = unchecked(scan + probeLength * sizeof(char));
                }
                else
                {
                    if (c < 0x20)
                        LuminPackExceptionHelper.ThrowFormatException("Unescaped control character in JSON string");
                    scan += 2;
#if NET8_0_OR_GREATER
                    if (scan == literalProbe && Buffer.Length - scan >= 64)
                    {
                        int special = FindStringSpecial<TOptions>(scan);
                        if (special < 0)
                            break;
                        probeLength = NextLiteralProbe<TOptions>(special / sizeof(char));
                        scan += special;
                    }
#else
                    if (scan == literalProbe && Buffer.Length - scan >= 128)
                    {
                        int length = LuminPackBurst.JsonLiteralLength(MemoryMarshal.Cast<byte, char>(Buffer.Slice(scan)));
                        if (length > 0)
                            scan += length * sizeof(char);
                    }
#endif
                }
            }

            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON string");
            return default;
        }

#if NET8_0_OR_GREATER
        /// <summary>Finds the first unescaped quote or control within complete blocks of a string.</summary>
        /// <typeparam name="T">A byte or a UTF-16 code unit.</typeparam>
        /// <param name="units">The remaining input starting at a backslash.</param>
        /// <param name="slash">Backslash.</param><param name="quote">Quote.</param><param name="space">First printable unit.</param>
        /// <param name="probeLength">The scalar prefix for parsing the remaining runs.</param>
        /// <returns>The byte count checked, leaving any incomplete escape to the scalar scanner.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ScanEscapedBlocks<T>(ReadOnlySpan<T> units, T slash, T quote, T space, out int probeLength)
            where T : unmanaged
        {
            int index = 0;
            ref T first = ref MemoryMarshal.GetReference(units);
            bool carry = false;
            probeLength = DenseLiteralProbe;
            while (units.Length - index >= Vector128<T>.Count)
            {
                int width;
                ulong slashes, stops;
                if (Vector512.IsHardwareAccelerated && Avx512BW.IsSupported && units.Length - index >= Vector512<T>.Count)
                {
                    var block = Vector512.LoadUnsafe(ref first, (nuint)index);
                    width = Vector512<T>.Count;
                    slashes = Vector512.ExtractMostSignificantBits(Vector512.Equals(block, Vector512.Create(slash)));
                    stops = Vector512.ExtractMostSignificantBits(Vector512.Equals(block, Vector512.Create(quote)) |
                        Vector512.LessThan(block, Vector512.Create(space)));
                }
                else if (Vector256.IsHardwareAccelerated && Avx2.IsSupported && units.Length - index >= Vector256<T>.Count)
                {
                    var block = Vector256.LoadUnsafe(ref first, (nuint)index);
                    width = Vector256<T>.Count;
                    slashes = Vector256.ExtractMostSignificantBits(Vector256.Equals(block, Vector256.Create(slash)));
                    stops = Vector256.ExtractMostSignificantBits(Vector256.Equals(block, Vector256.Create(quote)) |
                        Vector256.LessThan(block, Vector256.Create(space)));
                }
                else
                {
                    var block = Vector128.LoadUnsafe(ref first, (nuint)index);
                    width = Vector128<T>.Count;
                    slashes = Vector128.ExtractMostSignificantBits(Vector128.Equals(block, Vector128.Create(slash)));
                    stops = Vector128.ExtractMostSignificantBits(Vector128.Equals(block, Vector128.Create(quote)) |
                        Vector128.LessThan(block, Vector128.Create(space)));
                }

                // The scalar scan skips the unit after a backslash, even for a malformed escape.
                // Only a possible stop or a trailing backslash needs the full parity calculation.
                if (stops != 0 || (slashes >> (width - 1)) != 0)
                    stops = RemoveEscapedQuotes(stops, slashes, width, ref carry);
                else
                    carry = false;
                if (stops != 0)
                    return (index + BitOperations.TrailingZeroCount(stops)) * Unsafe.SizeOf<T>();
                index += width;
                // A complete block without a backslash favors the ordinary literal search.
                if (slashes == 0)
                {
                    probeLength = EarlyLiteralProbe;
                    break;
                }
            }

            // Replay a pending backslash so the scalar tail checks for its second code unit.
            return (index - (carry ? 1 : 0)) * Unsafe.SizeOf<T>();
        }

        /// <summary>Finds a UTF-8 string sentinel and records an ASCII proof for short tokens.</summary>
        /// <param name="source">The remaining bytes after the opening quote.</param>
        /// <param name="ascii">Whether every byte preceding the sentinel was proven ASCII.</param>
        /// <returns>The offset of the first special byte, or minus one.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FindUtf8StringSpecial(ReadOnlySpan<byte> source, out bool ascii)
        {
            if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
                return FindUtf8Arm64(source, out ascii);
            ascii = false;
            int offset = 0;
            if (source.Length >= Vector128<byte>.Count)
            {
                var window = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(source));
                var quote = Vector128.Equals(window, Vector128.Create((byte)'"'));
                var slash = Vector128.Equals(window, Vector128.Create((byte)'\\'));
                var control = Vector128.Equals(window & Vector128.Create((byte)0xe0), Vector128<byte>.Zero);
                uint special = Vector128.ExtractMostSignificantBits(quote | slash | control);
                if (special != 0)
                {
                    uint high = Vector128.ExtractMostSignificantBits(window);
                    int first = BitOperations.TrailingZeroCount(special);
                    // Bytes after the quote can already belong to a different token.
                    ascii = (high & ((1u << first) - 1)) == 0;
                    return first;
                }

                // The entire first window is literal data.
                offset = Vector128<byte>.Count;
            }

            int next = LuminPackJsonStringScan.IndexOfSpecial(source.Slice(offset));
            return next < 0 ? -1 : offset + next;
        }

        /// <summary>Finds a closing quote in the first vector when no preceding character needs validation.</summary>
        /// <param name="characters">The complete UTF-16 code units inside the current input window.</param>
        /// <returns>The quote index, or minus one to use the full character search.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FindPlainUtf16Quote(ReadOnlySpan<char> characters)
        {
            if (!Internal.Simd128.CanScanText || characters.Length < Vector128<ushort>.Count)
                return -1;

            ref ushort first = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(characters));
            var block = Vector128.LoadUnsafe(ref first);
            var quote = Vector128.Equals(block, Vector128.Create((ushort)'"'));
            uint quotes = Vector128.ExtractMostSignificantBits(quote.AsByte());
            if (quotes == 0)
                return -1;

            var slash = Vector128.Equals(block, Vector128.Create((ushort)'\\'));
            var upper = block & Vector128.Create((ushort)0xffe0);
            var control = Vector128.Equals(upper, Vector128<ushort>.Zero);
            uint invalid = Vector128.ExtractMostSignificantBits((slash | control).AsByte());
            int firstQuote = BitOperations.TrailingZeroCount(quotes);
            // Each UTF-16 lane contributes two bits. Only the lanes before the first quote belong to this token.
            return (invalid & ((1u << firstQuote) - 1)) == 0 ? firstQuote >> 1 : -1;
        }

        /// <summary>Finds the next string delimiter, escape or control within the remaining input window.</summary>
        /// <typeparam name="TOptions">The compiled document encoding.</typeparam>
        /// <param name="scan">The first unscanned byte offset.</param>
        /// <returns>The byte distance to the next special character, or minus one if none remains.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int FindStringSpecial<TOptions>(int scan) where TOptions : struct, ILuminPackOptions
        {
            // Keep the bounded search setup outside the scalar loop used by dense escapes.
            if (default(TOptions).JsonByteCount(1) == 1)
                return LuminPackJsonStringScan.IndexOfSpecialInRun(Buffer.Slice(scan));
            int available = (Buffer.Length - scan) & ~1;
            var remaining = MemoryMarshal.Cast<byte, char>(Buffer.Slice(scan, available));
            int special = LuminPackJsonStringScan.IndexOfSpecialInRun(remaining);
            return special < 0 ? -1 : special * sizeof(char);
        }
#endif

        /// <summary>Performs the skip string utf8 step for the current operation.</summary>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void SkipStringUtf8<TOptions>()
            where TOptions : struct, ILuminPackOptions
        {
            _ = ReadStringUtf8<TOptions>(false);
        }

        /// <summary>Performs the skip string utf16 step for the current operation.</summary>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void SkipStringUtf16<TOptions>()
            where TOptions : struct, ILuminPackOptions
        {
            _ = ReadStringUtf16<TOptions>(false);
        }

        /// <summary>Reads string choice from the current input.</summary>
        /// <param name = "firstUtf8">The first utf8 used by this operation.</param>
        /// <param name = "firstUtf16">The first utf16 used by this operation.</param>
        /// <param name = "secondUtf8">The second utf8 used by this operation.</param>
        /// <param name = "secondUtf16">The second utf16 used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int ReadStringChoice<TOptions>(ReadOnlySpan<byte> firstUtf8, ReadOnlySpan<char> firstUtf16, ReadOnlySpan<byte> secondUtf8, ReadOnlySpan<char> secondUtf16)
            where TOptions : struct, ILuminPackOptions
        {
            if ((default(TOptions).JsonByteCount(1) == 1))
            {
                var value = ReadStringUtf8<TOptions>();
                if (value.SequenceEqual(firstUtf8))
                    return 1;
                if (value.SequenceEqual(secondUtf8))
                    return 2;
            }
            else
            {
                var value = ReadStringUtf16<TOptions>();
                if (value.SequenceEqual(firstUtf16))
                    return 1;
                if (value.SequenceEqual(secondUtf16))
                    return 2;
            }

            return 0;
        }

        /// <summary>Performs the parse unsigned digits step for the current operation.</summary>
        /// <param name = "start">The start used by this operation.</param>
        /// <param name = "end">The end used by this operation.</param>
        /// <param name = "error">The error used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private ulong ParseUnsignedDigits<TOptions>(int start, int end, string error)
            where TOptions : struct, ILuminPackOptions
        {
            int step = default(TOptions).JsonByteCount(1);
            if ((end - start) / step > 20)
                ThrowMalformedJson(error);
            if (end - start == step)
                return NumberDigitAt<TOptions>(start);
            ulong acc = 0;
            for (int i = start; i < end; i += step)
            {
                ulong d = NumberDigitAt<TOptions>(i);
                if (acc > 1_844_674_407_370_955_161UL || (acc == 1_844_674_407_370_955_161UL && d > 5UL))
                    ThrowMalformedJson(error);
                acc = acc * 10 + d;
            }

            return acc;
        }
    }
}
