using System.Globalization;
using System.Text;
using System.Text.Json;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides json simple decimal test functionality.</summary>
public class JsonSimpleDecimalTest
{
    /// <summary>Preserves the exact decimal coefficient, sign and scale in both document encodings.</summary>
    /// <param name="utf8">Whether the input is encoded as UTF-8.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DecimalReadsPreserveBitsAcrossPrecisionBoundaries(bool utf8)
    {
        const string text = "[-0,-0.00,-819.2700,0.000000000000000001,9999999999999999999," +
            "18446744073709551615,79228162514264337593543950335,1.2300e-4,7e-29]";
        using var expected = JsonDocument.Parse(text);
        byte[] payload = (utf8 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(text);
        decimal[] values = new decimal[expected.RootElement.GetArrayLength()];
        int consumed = utf8
            ? LuminPackSerializer.DeserializeJson<decimal[], LuminPackUtf8LengthOptions>(payload, ref values)
            : LuminPackSerializer.DeserializeJson<decimal[], LuminPackUtf16LengthOptions>(payload, ref values);

        Assert.Equal(payload.Length, consumed);
        Assert.Equal(expected.RootElement.GetArrayLength(), values.Length);
        int index = 0;
        foreach (JsonElement item in expected.RootElement.EnumerateArray())
            Assert.Equal(decimal.GetBits(item.GetDecimal()), decimal.GetBits(values[index++]));
    }

    /// <summary>Verifies decimal fast path and fallback agree bit for bit with system text json.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    /// <param name="strict">The strict used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, false)]
    [InlineData(LuminPackStringEncoding.UTF8, true)]
    [InlineData(LuminPackStringEncoding.UTF16, false)]
    [InlineData(LuminPackStringEncoding.UTF16, true)]
    public void DecimalFastPathAndFallbackAgreeBitForBitWithSystemTextJson(LuminPackStringEncoding encoding, bool strict)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = strict };
        var literals = new List<string>
        {
            "0", "-0", "-0.0", "0.000000000000000000000000", "-0.000000000000000000000000",
            "16777215.0", "16777216.0", "16777217.0", "1.6777215", "1.6777216", "1.6777217",
            "9007199254740991", "9007199254740992", "9007199254740993",
            "900719925474099.1", "900719925474099.2", "900719925474099.3",
            "0.0000000001", "0.00000000001", "0.0000000000000000000001", "0.00000000000000000000001",
            "9999999999999999999", "18446744073709551615", "100000000000000000000",
            "1.17549435E-38", "1.401298464324817E-45", "2.2250738585072014E-308", "5E-324",
            "1.000000059604644775390625", "1.000000059604644775390626", "-1.000000059604644775390626"
        };
        var rng = new Random(20261011);
        for (int i = 0; i < 2000; i++)
        {
            long mantissa = rng.NextInt64(1, 9_000_000_000_000_000);
            int places = rng.Next(0, 23);
            string digits = mantissa.ToString(CultureInfo.InvariantCulture).PadLeft(places + 1, '0');
            string literal = places == 0 ? digits : digits.Insert(digits.Length - places, ".");
            literals.Add(i % 2 == 0 ? literal : "-" + literal);
        }

        foreach (string literal in literals)
        {
            using var doc = JsonDocument.Parse(literal);
            double expectedDouble = doc.RootElement.GetDouble();
            float expectedFloat = doc.RootElement.GetSingle();
            Assert.Equal(BitConverter.DoubleToInt64Bits(expectedDouble),
                BitConverter.DoubleToInt64Bits(TestProfileSerializer.DeserializeJson<double>(literal, option)));
            Assert.Equal(BitConverter.SingleToInt32Bits(expectedFloat),
                BitConverter.SingleToInt32Bits(TestProfileSerializer.DeserializeJson<float>(literal, option)));
        }
    }
}
