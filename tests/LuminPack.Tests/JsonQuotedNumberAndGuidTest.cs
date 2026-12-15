#if NET8_0_OR_GREATER
using System.Globalization;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks bounded reads of canonical GUIDs and quoted 128-bit integers.</summary>
public sealed class JsonQuotedNumberAndGuidTest
{
    /// <summary>Checks decimal group boundaries, both signs, fallback forms and exact overflow types.</summary>
    [Fact]
    public void WideIntegerFormsMatchTheInvariantParser()
    {
        foreach (string text in new[] { "", "0", "-0", " -0 ", "+17", "-1", "00", "3.1", "1e8", "\u0131", "7\u0130",
                     "170141183460469231731687303715884105727", "170141183460469231731687303715884105728",
                     "-170141183460469231731687303715884105728", "-170141183460469231731687303715884105729",
                     "340282366920938463463374607431768211455", "340282366920938463463374607431768211456",
                     new string('0', 156) + "123" })
            CheckIntegers(text);
        for (int digits = 1; digits <= 40; digits++)
        {
            string value = "1" + new string('9', digits - 1);
            CheckIntegers(value);
            CheckIntegers("-" + value);
            var invalid = value.ToCharArray();
            invalid[digits / 2] = '\u0131';
            CheckIntegers(new string(invalid));
        }
        Assert.Equal((Int128)21, LuminPackSerializer.DeserializeJson<Int128>("\"\\u0032\\u0031\""));
    }

    /// <summary>Checks each nibble, hyphen and non-ASCII lookalike as well as alternative BCL forms.</summary>
    [Fact]
    public void DashedGuidsMatchTheBclAtEveryPosition()
    {
        const string sample = "01234567-89ab-cdef-0081-d3ba249ac0fe";
        var id = Guid.Parse(sample);
        foreach (string format in new[] { "D", "N", "B", "P", "X" })
            CheckGuid(id.ToString(format));
        CheckGuid(sample.ToUpperInvariant());
        CheckGuid(" " + sample + " ");
        for (int index = 0; index < sample.Length; index++)
        {
            foreach (char replacement in new[] { 'a', 'F', '4', 'G', ':', '/', (char)(sample[index] + 256), '\uff31' })
            {
                var chars = sample.ToCharArray();
                chars[index] = replacement;
                CheckGuid(new string(chars));
            }
            CheckGuid(sample.Substring(0, index));
        }
        Assert.Equal(id, LuminPackSerializer.DeserializeJson<Guid>("\"" + sample.Replace("-", "\\u002d") + "\""));
    }

    /// <summary>Checks values, failures and destination preservation through both built-in profiles.</summary>
    /// <param name="text">The string contents, without escapes.</param>
    private static void CheckGuid(string text)
    {
        var expected = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var chars = expected;
        var bytes = expected;
        string input = "\"" + text + "\"";
        var error = Xunit.Record.Exception(() => { expected = Guid.Parse(text); });
        var readChars = Xunit.Record.Exception(() => { LuminPackSerializer.DeserializeJson(input, ref chars); });
        var readBytes = Xunit.Record.Exception(() =>
        {
            LuminPackSerializer.DeserializeJson<Guid, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(input), ref bytes);
        });
        Assert.Equal(error?.GetType(), readChars?.GetType());
        Assert.Equal(error?.GetType(), readBytes?.GetType());
        Assert.Equal(expected, chars);
        Assert.Equal(expected, bytes);
    }

    /// <summary>Checks the signed and unsigned interpretations of one token.</summary>
    /// <param name="text">The string contents, without escapes.</param>
    private static void CheckIntegers(string text)
    {
        string input = "\"" + text + "\"";
        var utf8 = Encoding.UTF8.GetBytes(input);
        Int128 signed = -37;
        var chars = signed;
        var bytes = signed;
        var error = Xunit.Record.Exception(() => { signed = Int128.Parse(text, CultureInfo.InvariantCulture); });
        var readChars = Xunit.Record.Exception(() => { LuminPackSerializer.DeserializeJson(input, ref chars); });
        var readBytes = Xunit.Record.Exception(() =>
        {
            LuminPackSerializer.DeserializeJson<Int128, LuminPackUtf8LengthOptions>(utf8, ref bytes);
        });
        Assert.Equal(error?.GetType(), readChars?.GetType());
        Assert.Equal(error?.GetType(), readBytes?.GetType());
        Assert.Equal(signed, chars);
        Assert.Equal(signed, bytes);

        UInt128 unsigned = 93;
        var wide = unsigned;
        var narrow = unsigned;
        error = Xunit.Record.Exception(() => { unsigned = UInt128.Parse(text, CultureInfo.InvariantCulture); });
        readChars = Xunit.Record.Exception(() => { LuminPackSerializer.DeserializeJson(input, ref wide); });
        readBytes = Xunit.Record.Exception(() =>
        {
            LuminPackSerializer.DeserializeJson<UInt128, LuminPackUtf8LengthOptions>(utf8, ref narrow);
        });
        Assert.Equal(error?.GetType(), readChars?.GetType());
        Assert.Equal(error?.GetType(), readBytes?.GetType());
        Assert.Equal(unsigned, wide);
        Assert.Equal(unsigned, narrow);
    }
}
#endif
