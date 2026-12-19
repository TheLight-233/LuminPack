using System.Globalization;
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides number syntax probe functionality.</summary>
[LuminPackable]
public sealed partial class NumberSyntaxProbe
{
    /// <summary>Gets or sets the age.</summary>
    public int Age { get; set; }
    /// <summary>Gets or sets the values.</summary>
    public int[] Values { get; set; } = System.Array.Empty<int>();
}

// RFC 8259 number grammar, token boundaries and IEEE-754 correct rounding for the JSON reader.
// Both encodings run the same contract: numbers written by LuminPack round-trip bit for bit and
// malformed numbers are rejected instead of being truncated.
/// <summary>Provides json number syntax test functionality.</summary>
public class JsonNumberSyntaxTest
{
    /// <summary>Checks that fractional blocks stop at the precision limit and leave rounding to the normal parser.</summary>
    [Fact]
    public void FractionGroupsPreserveBitsAndRejectPartialExponents()
    {
        foreach (var profile in new[] { s_strictUtf8, s_strictUtf16 })
        foreach (string integral in new[] { "-0", "1", "1234567", "123456789012345", "1234567890123456789" })
        for (int length = 1; length <= 25; length++)
        {
            string value = integral + "." + "0012345678999999999975123"[..length];
            foreach (string suffix in new[] { "", "e-18", "E+3" })
            {
                string text = value + suffix;
                double number = double.Parse(text, CultureInfo.InvariantCulture);
                float single = float.Parse(text, CultureInfo.InvariantCulture);
                Assert.Equal(BitConverter.DoubleToInt64Bits(number), BitConverter.DoubleToInt64Bits(ReadDouble(text, profile)));
                Assert.Equal(BitConverter.SingleToInt32Bits(single), BitConverter.SingleToInt32Bits(ReadSingle(text, profile)));
            }
            Assert.Throws<FormatException>(() => ReadDouble(value + "e-", profile));
            Assert.Throws<FormatException>(() => ReadSingle(value + "\u0131", profile));
        }
    }

    private static readonly TestSerializationProfile s_strictUtf8 =
        TestSerializationProfile.Utf8 with { ValidateJsonSyntax = true };
    private static readonly TestSerializationProfile s_strictUtf16 =
        TestSerializationProfile.Utf16 with { ValidateJsonSyntax = true };

    /// <summary>Reads a double through a closed JSON entry for the selected validation profile.</summary>
    /// <param name="literal">The JSON number token.</param>
    /// <param name="profile">The selected encoding and validation policy.</param>
    /// <returns>The decoded double.</returns>
    private static double ReadDouble(string literal, TestSerializationProfile profile) =>
        (profile.StringEncoding, profile.ValidateJsonSyntax) switch
        {
            (LuminPackStringEncoding.UTF16, true) => LuminPackSerializer.DeserializeJson<double, TestStrictUtf16Length>(literal),
            (LuminPackStringEncoding.UTF16, false) => LuminPackSerializer.DeserializeJson<double, TestUtf16Length>(literal),
            (_, true) => LuminPackSerializer.DeserializeJson<double, TestStrictUtf8Length>(literal),
            _ => LuminPackSerializer.DeserializeJson<double, TestUtf8Length>(literal),
        };

    /// <summary>Reads a single through a closed JSON entry for the selected validation profile.</summary>
    /// <param name="literal">The JSON number token.</param>
    /// <param name="profile">The selected encoding and validation policy.</param>
    /// <returns>The decoded single.</returns>
    private static float ReadSingle(string literal, TestSerializationProfile profile) =>
        (profile.StringEncoding, profile.ValidateJsonSyntax) switch
        {
            (LuminPackStringEncoding.UTF16, true) => LuminPackSerializer.DeserializeJson<float, TestStrictUtf16Length>(literal),
            (LuminPackStringEncoding.UTF16, false) => LuminPackSerializer.DeserializeJson<float, TestUtf16Length>(literal),
            (_, true) => LuminPackSerializer.DeserializeJson<float, TestStrictUtf8Length>(literal),
            _ => LuminPackSerializer.DeserializeJson<float, TestUtf8Length>(literal),
        };

    /// <summary>Verifies eight-digit blocks never accept invalid ASCII, Unicode or token boundaries.</summary>
    [Fact]
    public void IntegerBlocksRetainGrammarAndRangeChecks()
    {
        foreach (var profile in new[] { TestSerializationProfile.Utf8, TestSerializationProfile.Utf16, s_strictUtf8, s_strictUtf16 })
        {
            foreach (int width in new[] { 8, 9, 16, 19 })
            {
                string valid = new string('1', width);
                Assert.Equal(long.Parse(valid, CultureInfo.InvariantCulture), TestProfileSerializer.DeserializeJson<long>(valid, profile));
                for (int position = 0; position < width; position++)
                foreach (char invalid in new[] { '/', ':', 'x', '\u0080', '\u0131', '\uFF11' })
                {
                    char[] chars = valid.ToCharArray(); chars[position] = invalid;
                    string malformed = new string(chars);
                    // Trusted tokenization already permits a leading colon before a value;
                    // this is separate from the integer token's own grammar.
                    if (position == 0 && invalid == ':' && !profile.ValidateJsonSyntax)
                    {
                        Assert.Equal(long.Parse(valid.Substring(1), CultureInfo.InvariantCulture), TestProfileSerializer.DeserializeJson<long>(malformed, profile));
                        continue;
                    }
                    Assert.True(Record.Exception(() => TestProfileSerializer.DeserializeJson<long>(malformed, profile)) != null, "Accepted invalid integer: " + malformed + " under " + profile);
                }
            }
            foreach (string malformed in new[] { "11111111x", "1111111111111111x", "9223372036854775808", "-9223372036854775809", "99999999999999999999", "01111111", "-01111111" })
                Assert.True(Record.Exception(() => TestProfileSerializer.DeserializeJson<long>(malformed, profile)) != null, "Accepted invalid integer: " + malformed + " under " + profile);
            Assert.Equal(long.MinValue, TestProfileSerializer.DeserializeJson<long>("-9223372036854775808", profile));
            Assert.Equal(long.MaxValue, TestProfileSerializer.DeserializeJson<long>("9223372036854775807", profile));
        }
    }

    /// <summary>Exercises scalar integer exits with and without enough bytes for the checked groups.</summary>
    [Fact]
    public void ScalarIntegerWidthsKeepTheirDelimiters()
    {
        const string digits = "1234567890123456789";
        string[] limits = { "0", "2147483647", "2147483648", "4294967295", "9223372036854775807", "9223372036854775808", "18446744073709551615" };
        var suffixes = ",]} \r\n\t".Select(c => c + "01234567890123456789").Prepend(",").Prepend("").ToArray();
        foreach (string token in Enumerable.Range(1, digits.Length).Select(n => digits[..n]).Concat(limits))
        foreach (string sign in new[] { "", "-" })
        foreach (string suffix in suffixes)
        {
            string text = sign + token;
            byte[] data = Encoding.UTF8.GetBytes("!" + text + suffix);
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int narrow))
                CheckScalar(data, text.Length, narrow);
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long wide))
                CheckScalar(data, text.Length, wide);
            if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint unsigned))
                CheckScalar(data, text.Length, unsigned);
            if (ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong full))
                CheckScalar(data, text.Length, full);
        }

        static void CheckScalar<T>(byte[] bytes, int end, T expected)
        {
            ReadOnlySpan<byte> input = bytes.AsSpan(1);
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.Equal(expected, reader.Read<T, TestStrictUtf8Length>());
            Assert.Equal(end, reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
        }
    }

    /// <summary>Rejects invalid digits, overflow, leading zeros and non-integer suffixes in wide windows.</summary>
    [Fact]
    public void ScalarIntegerBlocksCannotHideMalformedTokens()
    {
        foreach (string token in new[] { "01", "-01", "0000000000000000", "2147483648", "-2147483649", "123456789e1", "123456789.5", "123456789!" })
            Reject<int>(token);
        foreach (string token in new[] { "0123456789012345", "1234567890123456e1", "1234567890123456.0", "9223372036854775808",
                     "-9223372036854775809", "10000000000000000000", "1234567890123456789X" })
            Reject<long>(token);
        Reject<ulong>("18446744073709551616");

        for (int index = 1; index < 19; index++)
        foreach (byte bad in new byte[] { 0, (byte)'/', (byte)':', (byte)'e', (byte)'x', 0x80, 0xff })
        {
            byte[] bytes = "1234567890123456789,00000000000000000000"u8.ToArray();
            bytes[index] = bad;
            Assert.Throws<FormatException>(() => ReadInvalid<long>(bytes));
        }

        static void Reject<T>(string token)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(token + ",12345678901234567890");
            Assert.Throws<FormatException>(() => ReadInvalid<T>(bytes));
        }

        static void ReadInvalid<T>(ReadOnlySpan<byte> bytes)
        {
            var reader = new LuminPackJsonReader(ref bytes, null!);
            reader.Read<T, TestStrictUtf8Length>();
        }
    }

    /// <summary>Gets the integer literals.</summary>
    public static TheoryData<string> IntegerLiterals => new()
    {
        "0", "-0", "1", "-1", "9", "10", "99", "123456789",
        "2147483647", "-2147483648", "4294967295", "65535", "32767", "-32768", "255", "-128",
        "9223372036854775807", "-9223372036854775808", "18446744073709551615"
    };

    /// <summary>Gets the unsigned literals.</summary>
    public static TheoryData<string> UnsignedLiterals => new()
    {
        "0", "1", "9", "10", "99", "123456789",
        "2147483647", "4294967295", "65535", "255",
        "9223372036854775807", "18446744073709551615"
    };

    /// <summary>Gets the signed literals.</summary>
    public static TheoryData<string> SignedLiterals => new()
    {
        "0", "-0", "1", "-1", "9", "10", "99", "123456789",
        "2147483647", "-2147483648", "65535", "32767", "-32768", "255", "-128",
        "9223372036854775807", "-9223372036854775808"
    };

    /// <summary>Verifies invalid integer tokens are rejected.</summary>
    /// <param name="literal">The literal used by this operation.</param>
    [Theory]
    [InlineData("1.5"), InlineData("1e2"), InlineData("1E2"), InlineData("01"), InlineData("-01"),
    InlineData("00"), InlineData("1."), InlineData("1e"), InlineData("1e+"), InlineData("+1"),
    InlineData("--1"), InlineData("-.1"), InlineData("1x"), InlineData("NaN"), InlineData("Infinity"),
    InlineData(".5"), InlineData("1e--2"), InlineData("1.2.3"), InlineData("2147483648"),
    InlineData("-2147483649")]
    public void InvalidIntegerTokensAreRejected(string literal)
    {
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<int>(literal, s_strictUtf8));
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<int>(literal, s_strictUtf16));
    }

    /// <summary>Verifies malformed structures are rejected.</summary>
    /// <param name="json">The json used by this operation.</param>
    [Theory]
    [InlineData("[1 2]")]
    [InlineData("[1,]")]
    [InlineData("[,]")]
    [InlineData("]")]
    [InlineData("}")]
    [InlineData("{\"Age\" 1}")]
    [InlineData("{\"Age\":1,}")]
    [InlineData("{\"Age\":1 \"Values\":[]}")]
    [InlineData("{\"Age\":1]")]
    [InlineData("{\"Values\":[1}}")]
    [InlineData("{\"Age\":1}extra")]
    [InlineData("1 2")]
    [InlineData("[1")]
    [InlineData("{\"Age\":1")]
    public void MalformedStructuresAreRejected(string json)
    {
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<NumberSyntaxProbe>(json, s_strictUtf8));
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<NumberSyntaxProbe>(json, s_strictUtf16));
    }

    /// <summary>Verifies malformed literals are rejected.</summary>
    /// <param name="json">The json used by this operation.</param>
    [Theory]
    [InlineData("truex")]
    [InlineData("nullx")]
    [InlineData("false0")]
    [InlineData("tru")]
    [InlineData("nul")]
    public void MalformedLiteralsAreRejected(string json)
    {
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<bool>(json, s_strictUtf8));
        Assert.ThrowsAny<System.Exception>(() => TestProfileSerializer.DeserializeJson<bool>(json, s_strictUtf16));
    }

    /// <summary>Verifies valid numbers still parse.</summary>
    /// <param name="json">The json used by this operation.</param>
    /// <param name="expected">The expected used by this operation.</param>
    [Theory]
    [InlineData("[1,2,3]", new[] { 1, 2, 3 })]
    public void ValidNumbersStillParse(string json, int[] expected)
    {
        Assert.Equal(expected, TestProfileSerializer.DeserializeJson<int[]>(json, s_strictUtf8));
        Assert.Equal(expected, TestProfileSerializer.DeserializeJson<int[]>(json, s_strictUtf16));
    }

    /// <summary>Verifies valid double tokens parse.</summary>
    /// <param name="literal">The literal used by this operation.</param>
    /// <param name="expected">The expected used by this operation.</param>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("-0", 0)]
    [InlineData("0.0", 0.0)]
    [InlineData("1e2", 100.0)]
    [InlineData("1E+2", 100.0)]
    [InlineData("1e-2", 0.01)]
    [InlineData("0.001", 0.001)]
    [InlineData("3.141592653589793", 3.141592653589793)]
    [InlineData("-2.5", -2.5)]
    public void ValidDoubleTokensParse(string literal, double expected)
    {
        Assert.Equal(expected, ReadDouble(literal, s_strictUtf8));
        Assert.Equal(expected, ReadDouble(literal, s_strictUtf16));
    }

    /// <summary>Verifies valid integer tokens parse.</summary>
    /// <param name="literal">The literal used by this operation.</param>
    /// <param name="expected">The expected used by this operation.</param>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("-1", -1)]
    [InlineData("1", 1)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("-2147483648", int.MinValue)]
    public void ValidIntegerTokensParse(string literal, int expected)
    {
        Assert.Equal(expected, TestProfileSerializer.DeserializeJson<int>(literal, s_strictUtf8));
        Assert.Equal(expected, TestProfileSerializer.DeserializeJson<int>(literal, s_strictUtf16));
    }

    /// <summary>Verifies negative zero keeps its sign bit.</summary>
    [Fact]
    public void NegativeZeroKeepsItsSignBit()
    {
        foreach (var option in new[] { s_strictUtf8, s_strictUtf16 })
        {
            Assert.Equal(0x8000_0000_0000_0000UL, System.BitConverter.DoubleToUInt64Bits(ReadDouble("-0.0", option)));
            Assert.Equal(0x8000_0000_0000_0000UL, System.BitConverter.DoubleToUInt64Bits(ReadDouble("-0", option)));
            Assert.Equal(0x8000_0000u, System.BitConverter.SingleToUInt32Bits(ReadSingle("-0.0", option)));
            Assert.Equal(0UL, System.BitConverter.DoubleToUInt64Bits(ReadDouble("0.0", option)));
        }
    }

    /// <summary>Verifies double conversion matches the reference parser bit for bit.</summary>
    [Fact]
    public void DoubleConversionMatchesTheReferenceParserBitForBit()
    {
        foreach (string literal in DoubleLiterals())
        {
            double expected = double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);

            if (double.IsInfinity(expected))
            {
                // Overflow keeps LuminPack's documented policy: reject instead of producing Infinity.
                Assert.ThrowsAny<System.Exception>(() => ReadDouble(literal, s_strictUtf8));
                Assert.ThrowsAny<System.Exception>(() => ReadDouble(literal, s_strictUtf16));
                continue;
            }

            double utf8 = ReadDouble(literal, s_strictUtf8);
            double utf16 = ReadDouble(literal, s_strictUtf16);

            Assert.Equal(System.BitConverter.DoubleToUInt64Bits(expected), System.BitConverter.DoubleToUInt64Bits(utf8));
            Assert.Equal(System.BitConverter.DoubleToUInt64Bits(expected), System.BitConverter.DoubleToUInt64Bits(utf16));
        }
    }

    /// <summary>Verifies single conversion matches the reference parser bit for bit.</summary>
    [Fact]
    public void SingleConversionMatchesTheReferenceParserBitForBit()
    {
        foreach (string literal in SingleLiterals())
        {
            float expected = float.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);

            if (float.IsInfinity(expected))
            {
                Assert.ThrowsAny<System.Exception>(() => ReadSingle(literal, s_strictUtf8));
                Assert.ThrowsAny<System.Exception>(() => ReadSingle(literal, s_strictUtf16));
                continue;
            }

            float utf8 = ReadSingle(literal, s_strictUtf8);
            float utf16 = ReadSingle(literal, s_strictUtf16);

            Assert.Equal(System.BitConverter.SingleToUInt32Bits(expected), System.BitConverter.SingleToUInt32Bits(utf8));
            Assert.Equal(System.BitConverter.SingleToUInt32Bits(expected), System.BitConverter.SingleToUInt32Bits(utf16));
        }
    }

    /// <summary>Preserves single rounding near wide integer midpoints in both floating-point formats.</summary>
    [Fact]
    public void WideIntegerFloatingPointTokensRoundOnce()
    {
        var magnitudes = new System.Collections.Generic.HashSet<ulong> { 9588885727223502249UL };
        foreach (int precision in new[] { 24, 53 })
        for (int exponent = precision; exponent < 64; exponent++)
        {
            ulong step = 1UL << (exponent - precision + 1);
            foreach (ulong parity in new ulong[] { 0, 1 })
            {
                ulong midpoint = (1UL << exponent) + parity * step + (step >> 1);
                magnitudes.Add(midpoint - 1);
                magnitudes.Add(midpoint);
                magnitudes.Add(midpoint + 1);
            }
        }

        string[] suffixes = { "", "e0", "000e-3", new string('0', 300) + "e-300" };
        foreach (ulong magnitude in magnitudes)
        foreach (string sign in new[] { "", "-" })
        foreach (string suffix in suffixes)
        {
            string literal = sign + magnitude.ToString(CultureInfo.InvariantCulture) + suffix;
            double expectedDouble = double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
            float expectedSingle = float.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
            foreach (var profile in new[] { TestSerializationProfile.Utf8, TestSerializationProfile.Utf16, s_strictUtf8, s_strictUtf16 })
            {
                double actualDouble = ReadDouble(literal, profile);
                float actualSingle = ReadSingle(literal, profile);
                Assert.True(System.BitConverter.DoubleToUInt64Bits(expectedDouble) == System.BitConverter.DoubleToUInt64Bits(actualDouble),
                    $"Double rounding differs for {literal} under {profile}.");
                Assert.True(System.BitConverter.SingleToUInt32Bits(expectedSingle) == System.BitConverter.SingleToUInt32Bits(actualSingle),
                    $"Single rounding differs for {literal} under {profile}.");
            }
        }
    }

    /// <summary>Verifies both built-in codecs on near ties, carries and long discarded decimal tails.</summary>
    [Fact]
    public void ScaledDecimalPrefixesRoundOnlyWhenUnambiguous()
    {
        foreach (string literal in new[]
        {
            "1.0000000596046447753906249", "1.000000059604644775390625", "1.0000000596046447753906251",
            "1.00000000000000011102230246251565404236316680908203124",
            "1.00000000000000011102230246251565404236316680908203125",
            "1.00000000000000011102230246251565404236316680908203126",
            "3.9999999999999999999999999999999999", "0.0000000000000000000000000000001234",
            "12345678901234567890123456789e-22", "9007199254740995.00000000000000000001",
            "0.0000000000000000000001e22", "0.0e999999", "1e-999999", "1e-293", "6.53125e-294"
        })
        {
            VerifyScaledDecimal(literal);
            VerifyScaledDecimal("-" + literal);
        }

        var random = new System.Random(191223);
        for (int i = 0; i < 4096; i++)
        {
            string digits = random.NextInt64(1, long.MaxValue).ToString(CultureInfo.InvariantCulture);
            if ((i & 1) != 0)
                digits += "." + random.NextInt64().ToString(CultureInfo.InvariantCulture);
            int power = (i & 2) == 0 ? random.Next(-65, 20) : random.Next(-332, 289);
            VerifyScaledDecimal(digits + "e" + power.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Checks each finite result including the sign of a rounded zero.</summary>
    /// <param name="literal">The complete decimal token.</param>
    private static void VerifyScaledDecimal(string literal)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(literal);
        double expected = double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
        ulong bits = System.BitConverter.DoubleToUInt64Bits(expected);
        Assert.Equal(bits, System.BitConverter.DoubleToUInt64Bits(LuminPackSerializer.DeserializeJson<double, LuminPackUtf8LengthOptions>(bytes)));
        Assert.Equal(bits, System.BitConverter.DoubleToUInt64Bits(LuminPackSerializer.DeserializeJson<double, LuminPackUtf16LengthOptions>(literal)));

        float single = float.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!float.IsFinite(single))
            return;

        uint singleBits = System.BitConverter.SingleToUInt32Bits(single);
        Assert.Equal(singleBits, System.BitConverter.SingleToUInt32Bits(LuminPackSerializer.DeserializeJson<float, LuminPackUtf8LengthOptions>(bytes)));
        Assert.Equal(singleBits, System.BitConverter.SingleToUInt32Bits(LuminPackSerializer.DeserializeJson<float, LuminPackUtf16LengthOptions>(literal)));
    }

    /// <summary>Checks exact exponent cancellation, midpoint ties, retained scale and bounded long decimal tails.</summary>
    [Fact]
    public void LongExponentsDoNotSaturateBeforeCancellation()
    {
        const int places = 2048;
        string zeros = new string('0', places);
        string one = "1" + zeros + "e-2048";
        string fraction = "-0." + zeros + "125e+2048";
        string tie = "100048828125" + zeros + "e-2059";
        string above = "100048828125" + zeros + "1e-2060";
        var half = System.Numerics.BigInteger.Pow(5, 1075);
        foreach (var profile in new[] { s_strictUtf8, s_strictUtf16 })
        {
            Assert.Equal(1d, ReadDouble(one, profile));
            Assert.Equal(-0.125f, ReadSingle(fraction, profile));
            foreach (int delta in new[] { -1, 0, 1 })
            {
                string literal = (half * 10 + delta).ToString(CultureInfo.InvariantCulture) + "e-1076";
                ulong expected = delta > 0 ? 1UL : 0UL;
                Assert.Equal(expected, BitConverter.DoubleToUInt64Bits(ReadDouble(literal, profile)));
                Assert.Equal(expected | 1UL << 63, BitConverter.DoubleToUInt64Bits(ReadDouble("-" + literal, profile)));
            }
            Assert.ThrowsAny<Exception>(() => ReadDouble(one + "x", profile));
            Assert.ThrowsAny<Exception>(() => ReadDouble("1" + zeros + "e+4096", profile));
        }
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(one);
        int[] expectedScale = decimal.GetBits(1.0000000000000000000000000000m);
        Assert.Equal(expectedScale, decimal.GetBits(LuminPackSerializer.DeserializeJson<decimal, LuminPackUtf8LengthOptions>(bytes)));
        Assert.Equal(expectedScale, decimal.GetBits(LuminPackSerializer.DeserializeJson<decimal, LuminPackUtf16LengthOptions>(one)));
        Assert.Equal((Half)1, LuminPackSerializer.DeserializeJson<Half, LuminPackUtf16LengthOptions>(tie));
        Assert.Equal((Half)1, LuminPackSerializer.DeserializeJson<Half, LuminPackUtf8LengthOptions>(System.Text.Encoding.UTF8.GetBytes(tie)));
        var roundedUp = BitConverter.UInt16BitsToHalf(0x3c01);
        Assert.Equal(roundedUp, LuminPackSerializer.DeserializeJson<Half, LuminPackUtf16LengthOptions>(above));
        Assert.Equal(roundedUp, LuminPackSerializer.DeserializeJson<Half, LuminPackUtf8LengthOptions>(System.Text.Encoding.UTF8.GetBytes(above)));
    }

    /// <summary>Verifies random double literals match the reference parser.</summary>
    [Fact]
    public void RandomDoubleLiteralsMatchTheReferenceParser()
    {
        var rng = new System.Random(20261010);

        for (int i = 0; i < 20_000; i++)
        {
            string literal = RandomLiteral(rng, 17);
            double expected = double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
            double actual = ReadDouble(literal, s_strictUtf8);

            Assert.Equal(System.BitConverter.DoubleToUInt64Bits(expected), System.BitConverter.DoubleToUInt64Bits(actual));
        }
    }

    /// <summary>Verifies random single literals match the reference parser.</summary>
    [Fact]
    public void RandomSingleLiteralsMatchTheReferenceParser()
    {
        var rng = new System.Random(20261011);

        for (int i = 0; i < 20_000; i++)
        {
            string literal = RandomLiteral(rng, 9);
            float expected = float.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);

            if (float.IsInfinity(expected))
            {
                Assert.ThrowsAny<System.Exception>(() => ReadSingle(literal, s_strictUtf8));
                continue;
            }

            float actual = ReadSingle(literal, s_strictUtf8);

            Assert.Equal(System.BitConverter.SingleToUInt32Bits(expected), System.BitConverter.SingleToUInt32Bits(actual));
        }
    }

    /// <summary>Verifies integer boundaries round trip.</summary>
    [Fact]
    public void IntegerBoundariesRoundTrip()
    {
        foreach (string literal in UnsignedLiterals)
        {
            Assert.Equal(literal, LuminPackSerializer.SerializeJson(TestProfileSerializer.DeserializeJson<ulong>(literal, s_strictUtf8)));
            Assert.Equal(literal, LuminPackSerializer.SerializeJson(TestProfileSerializer.DeserializeJson<ulong>(literal, s_strictUtf16)));
        }

        foreach (string literal in SignedLiterals)
        {
            Assert.Equal(
                long.Parse(literal, CultureInfo.InvariantCulture),
                TestProfileSerializer.DeserializeJson<long>(literal, s_strictUtf8));
            Assert.Equal(
                long.Parse(literal, CultureInfo.InvariantCulture),
                TestProfileSerializer.DeserializeJson<long>(literal, s_strictUtf16));
        }
    }

    /// <summary>Verifies random literal.</summary>
    /// <param name="rng">The rng used by this operation.</param>
    /// <param name="maxDigits">The max digits used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    private static string RandomLiteral(System.Random rng, int maxDigits)
    {
        int digits = 1 + rng.Next(maxDigits);
        var chars = new char[digits];
        chars[0] = (char)('1' + rng.Next(9));
        for (int i = 1; i < digits; i++)
            chars[i] = (char)('0' + rng.Next(10));

        string mantissa = new string(chars);
        int exponent = rng.Next(60) - 30;
        return mantissa + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Verifies double literals.</summary>
    /// <returns>The result of the operation.</returns>
    private static string[] DoubleLiterals() => new[]
    {
        "0", "-0", "1", "-1",
        "0.1", "-0.1", "0.3", "0.30000000000000004", "0.7", "1.83749023360500067",
        "2.2250738585072014e-308", "2.225073858507201e-308", "5e-324", "4.9e-324",
        "1.7976931348623157e308", "1.7976931348623158e308", "1.7976931348623159e308",
        "9007199254740991", "9007199254740992", "9007199254740993", "9007199254740994",
        "4503599627370496", "4503599627370497", "1e15", "1e16", "1e17", "1e22", "1e23",
        "123456789.123456789", "1234567890123456789", "-1234567890123456789",
        "1e-300", "1e300", "-1e300", "2.5e-10", "7.8e+15",
        "0.000001", "0.0000001", "1e-7", "1e-8", "1e-15", "1e-16",
        "3.141592653589793238462643383279", "2.718281828459045235360287471352",
        "0.333333333333333314829616256247", "1.0000000000000002", "0.9999999999999999",
        "1e-320", "1e-310", "1.23e-45", "4.9406564584124654e-324"
    };

    /// <summary>Verifies single literals.</summary>
    /// <returns>The result of the operation.</returns>
    private static string[] SingleLiterals() => new[]
    {
        "0", "-0", "1", "-1",
        "0.1", "-0.1", "0.3", "0.7", "16777215", "16777216", "16777217", "16777218",
        "8388608", "8388609", "3.4028235e38", "3.4028236e38", "1.17549435e-38", "1.1754943e-38",
        "1e-45", "1.4e-45", "7e-46", "1e-44", "3.1415927", "3.14159265", "2.7182818",
        "123456.78", "1234567.8", "12345678", "123456789", "0.016666668", "1e10", "1e11",
        "33554432", "16777219", "1.9999999", "2.0000001",
        "16777215e-10", "16777216e-10", "16777217e-10",
        "16777215e10", "16777216e10", "16777217e10",
        "-16777216e-10", "-16777216e10"
    };
}
