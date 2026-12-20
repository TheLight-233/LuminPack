using System.Globalization;
using System.Text;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the DOM string and decimal kernels across token boundaries and encodings.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDomParserKernelTest
{
    /// <summary>Parses one small document in the requested encoding.</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="utf8">Whether to encode the input as UTF-8.</param>
    /// <returns>The parsed document.</returns>
    private static LuminJsonDocument Parse(string json, bool utf8) =>
        utf8 ? LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(json)) : LuminJsonDocument.Parse(json);

    /// <summary>Queries a property with the document's native query encoding.</summary>
    /// <param name="root">The object element.</param>
    /// <param name="name">The decoded property name.</param>
    /// <param name="utf8">Whether the document uses UTF-8.</param>
    /// <param name="value">The selected value when present.</param>
    /// <returns>Whether the property exists.</returns>
    private static bool TryGetProperty(LuminJsonElement root, string name, bool utf8, out LuminJsonElement value) =>
        utf8 ? root.TryGetProperty(Encoding.UTF8.GetBytes(name), out value) : root.TryGetProperty(name, out value);

    /// <summary>Checks matching and mismatching decoded comparisons for one string element.</summary>
    /// <param name="value">The string element.</param>
    /// <param name="expected">The decoded text that must match.</param>
    private static void AssertValueEquals(LuminJsonElement value, string expected)
    {
        Assert.True(value.ValueEquals(expected));
        Assert.True(value.ValueEquals(Encoding.UTF8.GetBytes(expected)));
        Assert.False(value.ValueEquals(expected + "x"));
        Assert.False(value.ValueEquals(Encoding.UTF8.GetBytes(expected + "x")));
    }

    /// <summary>Compares escaped literal runs and single escapes across every comparison boundary.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapedLiteralSegmentsMatchAndRejectEveryByte(bool utf8)
    {
        const string json = """{"abcdefgh\u0069":1,"val":"abcdefgh\u0069","quoted":"\u0041\uD83D\uDE42\n\"\\\b","escaped\u0020name":"\t"}""";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        Assert.True(TryGetProperty(root, "abcdefghi", utf8, out var escapedKey));
        Assert.Equal(1, escapedKey.GetInt32());
        Assert.False(TryGetProperty(root, "accdefghi", utf8, out _));
        Assert.False(TryGetProperty(root, "abcdefgh", utf8, out _));
        Assert.False(TryGetProperty(root, "abcdefghij", utf8, out _));
        Assert.True(TryGetProperty(root, "escaped name", utf8, out var spaced));
        Assert.Equal("\t", spaced.GetString());
        Assert.False(TryGetProperty(root, "escaped  name", utf8, out _));

        Assert.True(TryGetProperty(root, "val", utf8, out var value));
        Assert.True(value.ValueEquals("abcdefghi"));
        Assert.True(value.ValueEquals("abcdefghi"u8));
        Assert.False(value.ValueEquals("accdefghi"));
        Assert.False(value.ValueEquals("accdefghi"u8));
        Assert.False(value.ValueEquals("abcdefgh"));
        Assert.False(value.ValueEquals("abcdefghij"));

        Assert.True(TryGetProperty(root, "quoted", utf8, out var quoted));
        const string decoded = "A\U0001F642\n\"\\\b";
        Assert.True(quoted.ValueEquals(decoded));
        Assert.True(quoted.ValueEquals(Encoding.UTF8.GetBytes(decoded)));
        Assert.False(quoted.ValueEquals("B\U0001F642\n\"\\\b"));
        Assert.False(quoted.ValueEquals("A\U0001F643\n\"\\\b"));
        Assert.False(quoted.ValueEquals("A\U0001F642\n\"\\"));
        Assert.False(quoted.ValueEquals("\U0001F642\n\"\\\b"));
    }

    /// <summary>Checks every literal and escaped position around the vector and word boundaries.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapedNamesAndValuesAcrossLengthBoundaries(bool utf8)
    {
        for (int length = 0; length <= 48; length++)
        {
            string prefix = new string('a', length);
            string rawName = prefix + "\\u0062cdef";
            string decoded = prefix + "bcdef";
            string json = "{\"" + rawName + "\":1,\"s\":\"" + rawName + "\"}";
            using var doc = Parse(json, utf8);
            var root = doc.RootElement;
            Assert.True(TryGetProperty(root, decoded, utf8, out var property));
            Assert.Equal(1, property.GetInt32());
            Assert.True(TryGetProperty(root, "s", utf8, out var value));
            Assert.True(value.ValueEquals(decoded));
            Assert.Equal("\"" + rawName + "\"", value.GetRawText());
            AssertValueEquals(value, decoded);

            // Mutate each position for short tokens and the boundary positions for longer ones.
            int last = decoded.Length - 1;
            for (int position = 0; position <= last; position++)
            {
                if (length > 12 && position is not (0 or 1 or 7 or 8 or 9 or 15 or 16 or 23 or 24))
                    if (position != last && position != last / 2)
                        continue;
                char replacement = decoded[position] == 'z' ? 'y' : 'z';
                string wrong = decoded.Substring(0, position) + replacement + decoded.Substring(position + 1);
                Assert.False(TryGetProperty(root, wrong, utf8, out _));
                Assert.False(value.ValueEquals(wrong));
                Assert.False(value.ValueEquals(Encoding.UTF8.GetBytes(wrong)));
            }
        }
    }

    /// <summary>Checks simple, Unicode and supplementary escapes in both encodings.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapedSimpleAndUnicodeScalars(bool utf8)
    {
        const string json = """["\u0041\u00e9\u4e2d\ud83d\ude00\n\r\t\b\f\"\\\/","\u65e5\u672c\u8a9e\ud83d\ude00","\u007f",""]""";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        string first = "A\u00e9\u4e2d\U0001F600\n\r\t\b\f\"\\/";
        Assert.Equal(first, root[0].GetString());
        AssertValueEquals(root[0], first);
        Assert.False(root[0].ValueEquals(first.Substring(0, first.Length - 1)));
        Assert.Equal("\u65e5\u672c\u8a9e\U0001F600", root[1].GetString());
        AssertValueEquals(root[1], "\u65e5\u672c\u8a9e\U0001F600");
        Assert.False(root[1].ValueEquals("\u65e5\u672c\u8a9e\U0001F601"));
        Assert.Equal("\u007f", root[2].GetString());
        AssertValueEquals(root[2], "\u007f");
        Assert.Equal("\"\"", root[3].GetRawText());
        Assert.True(root[3].ValueEquals(""));
        Assert.True(root[3].ValueEquals(Encoding.UTF8.GetBytes("")));
    }

    /// <summary>Checks shifted string scanning at quotes, escapes and non-ASCII bytes.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StringTokensAcrossScanBoundaries(bool utf8)
    {
        var bodies = new List<(string Raw, string Decoded)>();
        for (int length = 0; length <= 72; length++)
        {
            string literal = new string('a', length);
            bodies.Add((literal, literal));
        }
        for (int position = 0; position <= 30; position++)
        {
            string prefix = new string('a', position);
            string suffix = new string('b', 24);
            bodies.Add((prefix + "\\n" + suffix, prefix + "\n" + suffix));
            bodies.Add((prefix + "\\\\" + suffix, prefix + "\\" + suffix));
            bodies.Add((prefix + "\\u4e2d" + suffix, prefix + "\u4e2d" + suffix));
            bodies.Add((prefix + "\u4e2d" + suffix, prefix + "\u4e2d" + suffix));
        }
        string json = "[" + string.Join(',', bodies.Select(pair => "\"" + pair.Raw + "\"")) + "]";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        for (int i = 0; i < bodies.Count; i++)
        {
            var (raw, expected) = bodies[i];
            Assert.Equal(expected, root[i].GetString());
            Assert.Equal("\"" + raw + "\"", root[i].GetRawText());
            Assert.True(root[i].ValueEquals(expected));
            Assert.True(root[i].ValueEquals(Encoding.UTF8.GetBytes(expected)));
        }
    }

    /// <summary>Moves every kind of key terminator across the unrolled prefix and subsequent blocks.</summary>
    [Fact]
    public void Utf8KeyScanStopsAtTheFirstSpecialByte()
    {
        const string suffix = "\",\"tail\":\"enough bytes for a full block\"}";
        for (int position = 0; position <= 48; position++)
        {
            string prefix = new string('x', position);
            foreach (var (raw, decoded) in new[]
            {
                ("", ""), ("\\u0022", "\""), ("\\n", "\n"), ("\u0080", "\u0080"),
                ("\u4e2d", "\u4e2d"), ("\ud83d\ude42", "\ud83d\ude42")
            })
            {
                string json = "{\"" + prefix + raw + "\":\"ok" + suffix;
                byte[] data = Encoding.UTF8.GetBytes("!" + json + "!");
                using var doc = LuminJsonDocument.ParseBorrowed(data.AsMemory(1, data.Length - 2));
                Assert.Equal(json, doc.RootElement.GetRawText());
                Assert.True(doc.RootElement.GetProperty(Encoding.UTF8.GetBytes(prefix + decoded)).ValueEquals("ok"u8));
            }
            foreach (string invalid in new[] { "\u001f", "\\q", "\\uDEAD" })
            {
                byte[] data = Encoding.UTF8.GetBytes("{\"" + prefix + invalid + "\":\"ok" + suffix);
                Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(data));
            }
        }
    }

    /// <summary>Checks five consecutive three-byte sequences, restricted leads and bounded tails.</summary>
    [Fact]
    public void Utf8TriplesRejectInvalidLanesAndTruncatedSequences()
    {
        const string run = "\u4e2d\u65e5\u8a9e\u4e2d\u4e00";
        string body = run + run + "\u0800\ud7ff\ue000\uffff\\n" + run;
        string expected = body.Replace("\\n", "\n");
        byte[] data = Encoding.UTF8.GetBytes("{\"" + body + "\":\"" + body + "\"}");
        byte[] name = Encoding.UTF8.GetBytes(expected);
        using (var doc = LuminJsonDocument.ParseBorrowed(data))
            Assert.True(doc.RootElement.GetProperty(name).ValueEquals(name));

        foreach (int start in new[] { 2, 5 + Encoding.UTF8.GetByteCount(body) })
        {
            for (int lane = 0; lane < 10; lane++)
            {
                int offset = start + lane * 3;
                foreach (var (lead, second, third) in new[]
                {
                    (0xe0, 0x9f, 0xbf), (0xed, 0xa0, 0x80), (0xe4, 0x7f, 0x80), (0xe4, 0x80, 0xc0)
                })
                {
                    byte[] invalid = (byte[])data.Clone();
                    invalid[offset] = (byte)lead;
                    invalid[offset + 1] = (byte)second;
                    invalid[offset + 2] = (byte)third;
                    Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(invalid));
                }
            }
        }

        byte[] quoted = Encoding.UTF8.GetBytes("\"" + run + run + "\"");
        for (int i = 1; i < quoted.Length; i++)
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(quoted.AsMemory(0, i)));
    }

    /// <summary>Checks complete escaped prefixes, suffixes and isolated scalars after detaching the object.</summary>
    [Fact]
    public void UnicodeEscapesMatchTheEntireBody()
    {
        foreach (var (raw, decoded) in new[]
        {
            ("\\u0000", "\0"), ("\\u0041", "A"), ("\\u00e9", "\u00e9"),
            ("\\u4E2d", "\u4e2d"), ("\\ud800\\udc00", "\ud800\udc00"), ("\\uDBFF\\uDFFF", "\udbff\udfff"),
            ("\\u0000\\u0000", "\0\0"), ("\\u1234\\u00e9", "\u1234\u00e9"), ("\\u0041\\u0042\\u0043", "ABC"),
            ("\\u0041\\ud83d\\ude42\\n\\t\\b\\f", "A\U0001f642\n\t\b\f"),
            ("\\uDBFF\\uDFFF\\u0000\\r", "\U0010ffff\0\r"),
            ("\\ud800\\udc00\\udbff\\udfff", "\U00010000\U0010ffff"),
            ("\\u0041x\\u0042", "AxB"), ("\\u0041\\t\\u0042", "A\tB")
        })
        {
            foreach (string prefix in new[] { "", "begin", "\u4e2d", new string('a', 40) })
            {
                foreach (string suffix in new[] { "", "end", "\u4e2d\u00e9" })
                {
                    string spelling = prefix + raw + suffix;
                    string name = prefix + decoded + suffix;
                    string json = "{\"" + spelling + "\":\"" + spelling + "\",\"other\":true}";
                    using var document = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(json));
                    var root = document.RootElement.Clone();
                    document.Dispose();
                    byte[] query = Encoding.UTF8.GetBytes(name);
                    var value = root.GetProperty(query);
                    Assert.True(value.ValueEquals(query));
                    Assert.True(value.ValueEquals(name));
                    Assert.Equal(name, value.GetString());
                    Assert.Equal(json, root.GetRawText());
                    for (int size = 0; size < query.Length; size++)
                        Assert.False(value.ValueEquals(query.AsSpan(0, size)));
                    foreach (string mismatch in new[] { prefix + "x" + suffix, name + "!", "!" + name, spelling })
                    {
                        byte[] alternative = Encoding.UTF8.GetBytes(mismatch);
                        Assert.False(value.ValueEquals(alternative));
                        Assert.False(root.TryGetProperty(alternative, out _));
                    }
                    for (int i = 0; i < query.Length; i++)
                    {
                        query[i] ^= 1;
                        Assert.False(value.ValueEquals(query));
                        Assert.False(root.TryGetProperty(query, out _));
                        query[i] ^= 1;
                    }
                }
            }
        }
    }

    /// <summary>Checks both sides of the packed offset limit and validates everything after an escape pair.</summary>
    [Fact]
    public void AdjacentUnicodeEscapesRespectOffsetAndSuffixBounds()
    {
        foreach (int length in new[] { (1 << 21) - 1, 1 << 21 })
        {
            string prefix = new string('p', length);
            using var doc = Parse("\"" + prefix + "\\u0000\\u0042\\t\"", true);
            byte[] query = Encoding.UTF8.GetBytes(prefix + "\0B\t");
            Assert.True(doc.RootElement.ValueEquals(query));
            query[^1] = (byte)'!';
            Assert.False(doc.RootElement.ValueEquals(query));
        }
        foreach (string suffix in new[] { "\\q", "\\u00g0", "\\uD800", "\\uDC00", "\u0001" })
            Assert.Throws<FormatException>(() => Parse("\"\\u0041\\u0042" + suffix + "\"", true));
    }

    /// <summary>Checks simple escape groups, interrupted runs and the invalidation of a single-escape hint.</summary>
    [Fact]
    public void ConsecutiveEscapesValidateEverySelector()
    {
        const string raw = "\\n\\t\\r\\b\\f\\\"\\\\\\/";
        const string decoded = "\n\t\r\b\f\"\\/";
        for (int i = 0; i <= decoded.Length; i++)
        {
            string spelling = "\\u0041" + raw.Insert(2 * i, "\\uD83D\\uDE42") + "\\u0000";
            string expected = "A" + decoded.Insert(i, "\ud83d\ude42") + "\0";
            byte[] json = Encoding.UTF8.GetBytes("[\"" + spelling + "\",\"" + raw + "\"]");
            using var doc = LuminJsonDocument.ParseBorrowed(json);
            var value = doc.RootElement[0];
            Assert.True(value.ValueEquals(Encoding.UTF8.GetBytes(expected)));
            Assert.False(value.ValueEquals(Encoding.UTF8.GetBytes(expected.Substring(0, expected.Length - 1))));
            Assert.True(doc.RootElement[1].ValueEquals(Encoding.UTF8.GetBytes(decoded)));
            if (i == decoded.Length)
                break;
            string invalid = raw.Remove(i * 2 + 1, 1).Insert(i * 2 + 1, "q");
            byte[] malformed = Encoding.UTF8.GetBytes("\"" + invalid + "\"");
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(malformed));
        }
    }

    /// <summary>Checks restored parent counts and the required delimiter after each value kind.</summary>
    [Fact]
    public void Utf8ContainerTransitionsKeepCountsAndRejectMissingValues()
    {
        const string json = "{\"a\":[0,1,2,{\"x\":false} , null],\"b\":{\"y\":[]}, \n \"a\":true, \"c\":{}}";
        using var doc = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(json));
        var root = doc.RootElement;
        Assert.Equal(4, root.GetPropertyCount());
        Assert.True(root["a"].GetBoolean());
        Assert.Equal(0, root["b"]["y"].GetArrayLength());
        var properties = root.EnumerateObject();
        Assert.True(properties.MoveNext());
        Assert.Equal(5, properties.Current.Value.GetArrayLength());
        Assert.False(properties.Current.Value[3]["x"].GetBoolean());
        foreach (string invalid in new[]
        {
            "[1,2,3,]", "[false}", "[{}, \n ]", "[true null]", "{\"a\":}", "{\"a\":false]",
            "{\"a\":1,\"b\":}", "{\"a\":{},}", "{\"a\":[1},\"b\":2}", "{\"a\":[] \"b\":2}",
            "fals", "falsX", "tru", "nuLl", "nullx"
        })
        {
            byte[] bytes = Encoding.UTF8.GetBytes(invalid + "e]}");
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(bytes.AsMemory(0, invalid.Length)));
        }
    }

    /// <summary>Checks that all accepted decimal shapes keep exact binary64 and binary32 rounding bits.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DecimalBitsMatchFramework(bool utf8)
    {
        var literals = new List<string>
        {
            "0", "-0", "0.0", "-0.0", "1.25", "-1.25", "65.61", "1.000000000000001",
            "65.613616999999977", "-65.613616999999977", "43.420273000000009",
            "-65.619720000000029", "-114.06330810000001", "9.0000000000000001",
            "0.1234567890123456789012345678", "123456789.1534e-2", "1.2345678901234567e-20",
            "7.2057594037927933e16", "9007199254740993", "2.2250738585072014e-308",
            "5e-324", "1.7976931348623157e308", "12345678901234567.0"
        };
        for (int digits = 1; digits <= 16; digits++)
        {
            literals.Add("1." + new string('3', digits));
            literals.Add("-65." + new string('9', digits));
            literals.Add(new string('7', digits) + ".5");
        }
        string json = "[" + string.Join(',', literals) + "]";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        var format = NumberFormatInfo.InvariantInfo;
        for (int i = 0; i < literals.Count; i++)
        {
            double expected = double.Parse(literals[i], NumberStyles.Float, format);
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(root[i].GetDouble()));
        }
    }

    /// <summary>Exercises the unrolled digit positions and the transition to a bounded decimal block.</summary>
    [Fact]
    public void CompactNumberWindowsPreserveDigitsAndRounding()
    {
        const string digits = "98765432101234567890";
        var values = new List<string> { "0", "1", "-0.0000000000000000", "0.0000000000000001e-289" };
        for (int width = 1; width <= digits.Length; width++)
        {
            string whole = digits.Substring(0, width);
            values.Add(whole);
            values.Add("-" + whole);
            values.Add(whole + "E-007");
            foreach (int total in new[] { 15, 16, 17, 18, 19, 20, 21 })
            {
                if (total <= width)
                    continue;
                string fraction = digits.Substring(0, total - width);
                values.Add(whole + "." + fraction);
                values.Add("-" + whole + "." + fraction + "e+2");
            }
        }
        string json = "[" + string.Join(',', values) + "]";
        byte[] input = Encoding.ASCII.GetBytes("prefix" + json + "999999999999999999999");
        using var document = LuminJsonDocument.ParseBorrowed(input.AsMemory(6, json.Length));
        var root = document.RootElement;
        Assert.Equal(values.Count, root.GetArrayLength());
        int index = 0;
        foreach (var item in root.EnumerateArray())
        {
            string token = values[index++];
            Assert.Equal(token, item.GetRawText());
            double expected = double.Parse(token, NumberStyles.Float, NumberFormatInfo.InvariantInfo);
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(item.GetDouble()));
        }
        Assert.Equal(values.Count, index);
    }

    /// <summary>Rejects invalid digits inside runs and incomplete suffixes next to readable storage.</summary>
    [Fact]
    public void CompactNumberWindowsDoNotConsumePadding()
    {
        const string prefix = "[1,2,123.45678901234567,";
        const string suffix = ",12345678901234567890,0]";
        foreach (string invalid in new[] { "-", "01", "-01.5", "0.", "1.e4", "1E", "2e-", "-3E+", "1.2.3",
                     "1.234567890123456e+", "1234567890123456789.", "1.7976931348623159e308" })
        {
            byte[] input = Encoding.ASCII.GetBytes(prefix + invalid + suffix);
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(input));
        }
        const string number = "-123.4567890123456789e-23";
        for (int i = 1; i < number.Length; i++)
        {
            byte[] input = Encoding.ASCII.GetBytes(prefix + number + suffix);
            input[prefix.Length + i] = 0xff;
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(input));
        }
        foreach (string incomplete in new[] { "-", "0.", "1e", "1e+", "0.1234567890123456E-" })
        {
            byte[] input = Encoding.ASCII.GetBytes(incomplete + "12345678901234567890");
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(input.AsMemory(0, incomplete.Length)));
        }
    }

    /// <summary>Checks exact binary32 rounding for the same composition paths.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleBitsMatchFramework(bool utf8)
    {
        string[] literals =
        {
            "0", "-0", "0.1", "-0.1", "65.613616999999977", "3.4028235e38", "1.17549435e-38",
            "1.401298e-45", "1.000000000000001", "9.0000000000000001", "16777217", "16777216.5"
        };
        string json = "[" + string.Join(',', literals) + "]";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        var format = NumberFormatInfo.InvariantInfo;
        for (int i = 0; i < literals.Length; i++)
        {
            float expected = float.Parse(literals[i], NumberStyles.Float, format);
            Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(root[i].GetSingle()));
        }
    }
}
