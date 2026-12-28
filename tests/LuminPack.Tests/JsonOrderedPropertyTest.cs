using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Attribute;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides json ordered property test functionality.</summary>
public class JsonOrderedPropertyTest
{
    /// <summary>Exercises a staged class with a former name, duplicate field, nested list and escaped name.</summary>
    /// <param name="utf8">Whether to read strict UTF-8 instead of UTF-16.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdjacentStagedFieldsPreserveReuseAndFallback(bool utf8)
    {
        const string input = "{\"oldId\":9,\"Text\":\"before\",\"Values\":[1,2],\"Id\":5," +
            "\"T\\u0065xt\":\"after\",\"Values\":[7,8,9],\"Unknown\":null}";
        var target = new JsonOrderedStagedModel();
        var list = target.Values;
        if (utf8)
            LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(input), ref target);
        else
            LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel, TestStrictUtf16Length>(Encoding.Unicode.GetBytes(input), ref target);
        Assert.Equal(5, target.Id);
        Assert.Equal("after", target.Text);
        Assert.Same(list, target.Values);
        Assert.Equal(new[] { 7, 8, 9 }, list);

        const string ordered = "{\"Id\":3,\"Text\":null,\"Values\":[5]}";
        var fresh = LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel>(ordered);
        Assert.Equal(3, fresh.Id);
        Assert.Null(fresh.Text);
        Assert.Equal(new[] { 5 }, fresh.Values);
    }

    /// <summary>Verifies generic name collisions and empty contracts in both encodings and grammar modes.</summary>
    [Fact]
    public void GenericNamesAndEmptyContractsKeepTheirOrderedPaths()
    {
        var source = new JsonOrderedGenericModel<int, string> { First = 731, Second = "value" };
        string expected = LuminPackSerializer.SerializeJson(source);
        foreach (var encoding in new[] { LuminPackStringEncoding.UTF8, LuminPackStringEncoding.UTF16 })
        foreach (bool strict in new[] { false, true })
        {
            var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = strict };
            string json = TestProfileSerializer.SerializeJson(source, option);
            Assert.Equal(expected, json);
            var value = TestProfileSerializer.DeserializeJson<JsonOrderedGenericModel<int, string>>(json, option);
            Assert.Equal(source.First, value.First);
            Assert.Equal(source.Second, value.Second);
            Assert.Equal("{}", TestProfileSerializer.SerializeJson(new JsonOrderedEmptyModel(), option));
            Assert.NotNull(TestProfileSerializer.DeserializeJson<JsonOrderedEmptyModel>("{}", option));
        }
    }

    /// <summary>Verifies ordered and fallback paths can alternate.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    /// <param name="strict">The strict used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, false)]
    [InlineData(LuminPackStringEncoding.UTF8, true)]
    [InlineData(LuminPackStringEncoding.UTF16, false)]
    [InlineData(LuminPackStringEncoding.UTF16, true)]
    public void OrderedAndFallbackPathsCanAlternate(LuminPackStringEncoding encoding, bool strict)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = strict };
        // Ordered prefix, unknown nested value, escaped name, reordered field,
        // whitespace, duplicate and then an ordered suffix in the same object.
        const string json = "{\"F00\":10,\"F01\":11,\"unknown\":{\"x\":[{\"F02\":99}]}," +
            "\"F0\\u0032\":12,\"F07\":17, \"F03\" : 13,\"F03\":23,\"F04\":14,\"F05\":15}";
        var result = TestProfileSerializer.DeserializeJson<JsonLargeDispatchModel>(json, option);
        Assert.Equal(10, result.F00);
        Assert.Equal(11, result.F01);
        Assert.Equal(12, result.F02);
        Assert.Equal(23, result.F03);
        Assert.Equal(14, result.F04);
        Assert.Equal(15, result.F05);
        Assert.Equal(0, result.F06);
        Assert.Equal(17, result.F07);

        var unicode = TestProfileSerializer.DeserializeJson<JsonSmallDispatchModel>(
            "{\u0022AA\u0022:1,\u0022AB\u0022:2,\u0022\u540D\u79F0\u0022:\u0022\u4E2D\u6587\uD83D\uDE00\\n\u0022}", option);
        Assert.Equal("\u4E2D\u6587\uD83D\uDE00\n", unicode.\u540d\u79f0);
    }

    /// <summary>Verifies strict ordered path rejects malformed separators and truncations.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8)]
    [InlineData(LuminPackStringEncoding.UTF16)]
    public void StrictOrderedPathRejectsMalformedSeparatorsAndTruncations(LuminPackStringEncoding encoding)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = true };
        string[] invalid =
        {
            "{\"F00\":0\"F01\":1}", "{,\"F00\":0}", "{\"F00\":0,,\"F01\":1}",
            "{\"F00\":0,}", "{\"F00\":0,\"F01\":}", "{\"F00\":0,\"F01\":]}",
            "{\"F00\":0,\"F01\"1}", "{\"F00\":0,\"F01\"::1}",
            "{\"F00\":0,\"F01\":1]", "{\"F00\":0}{}"
        };
        foreach (string json in invalid)
            Assert.ThrowsAny<Exception>(() => TestProfileSerializer.DeserializeJson<JsonLargeDispatchModel>(json, option));

        const string complete = "{\"F00\":0,\"F01\":1,\"F02\":2}";
        var bytes = encoding == LuminPackStringEncoding.UTF8
            ? Encoding.UTF8.GetBytes(complete) : Encoding.Unicode.GetBytes(complete);
        for (int length = 1; length < bytes.Length; length++)
        {
            int cut = length;
            Assert.ThrowsAny<Exception>(() =>
                TestProfileSerializer.DeserializeJson<JsonLargeDispatchModel>(bytes.AsSpan(0, cut), option));
        }
    }

    /// <summary>Verifies random property orders preserve values.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8)]
    [InlineData(LuminPackStringEncoding.UTF16)]
    public void RandomPropertyOrdersPreserveValues(LuminPackStringEncoding encoding)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = true };
        var random = new Random(20261011);
        for (int i = 0; i < 100; i++)
        {
            string json = "{" + string.Join(",", Enumerable.Range(0, 12)
                .OrderBy(_ => random.Next()).Select(n => $"\"F{n:D2}\":{n + 10}")) + "}";
            var value = TestProfileSerializer.DeserializeJson<JsonLargeDispatchModel>(json, option);
            Assert.Equal("{\"F00\":10,\"F01\":11,\"F02\":12,\"F03\":13,\"F04\":14,\"F05\":15," +
                "\"F06\":16,\"F07\":17,\"F08\":18,\"F09\":19,\"F10\":20,\"F11\":21}",
                TestProfileSerializer.SerializeJson(value, option));
        }
    }

    /// <summary>Validates property names and both closing characters within an unaligned input slice.</summary>
    [Fact]
    public void OrderedNamesRequireCompleteMatchingPunctuation()
    {
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Length>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            foreach (int length in new[] { 0, 1, 2, 3, 4, 7, 8, 9, 15, 16, 17, 32 })
            foreach (string separator in new[] { "", "," })
            foreach (string suffix in new[] { "\":", "x:", "\";" })
            {
                string name = length == 0 ? "" : new string('p', length - 1) + '\u4e2d';
                string prefix = separator + "\"" + name + suffix;
                byte[] backing = new byte[1 + encoding.GetByteCount(prefix + "1}")];
                encoding.GetBytes(prefix + "1}", backing.AsSpan(1));
                int width = encoding.GetByteCount(prefix);
                for (int cut = 0; cut <= width; cut++)
                {
                    bool complete = cut == width;
                    ReadOnlySpan<byte> input = backing.AsSpan(1, complete ? width + encoding.GetByteCount("1}") : cut);
                    var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
                    reader.Depth = 1;
                    reader.ObjectContainerBits = 1;
                    var state = separator.Length == 0 ? LuminPackJsonReader.JsonStateNameOrEnd : LuminPackJsonReader.JsonStateAfterValue;
                    reader.GrammarState = state;
                    bool matched = reader.TryReadPropertyName<TOptions>(Encoding.UTF8.GetBytes(name), name.AsSpan());
                    Assert.Equal(complete && suffix == "\":", matched);
                    if (matched)
                        Assert.Equal(1, reader.Read<int, TOptions>());
                    else
                    {
                        Assert.Equal(0, reader.Position);
                        Assert.Equal(state, reader.GrammarState);
                    }
                }
            }
        }
    }

#if NET8_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks that an immediate terminator finishes only the selected object, including unaligned input.</summary>
    [Fact]
    public void FinalFieldClosesOnlyTheCurrentObject()
    {
        Verify<TestStrictUtf8Length>(Encoding.UTF8);
        Verify<TestStrictUtf16Length>(Encoding.Unicode);
        Verify<LuminPackFixedOptions<TestStrictUtf8Token>>(Encoding.UTF8);
        Verify<TestStrictUtf16Token>(Encoding.Unicode);
        Verify<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Verify<LuminPackUtf16LengthOptions>(Encoding.Unicode);

        static void Verify<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            byte[] bytes = [0xFF, .. encoding.GetBytes("[{\"A\":7},19]"), 0xFF];
            ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            Assert.False(reader.TryReadObjectEnd<TOptions>());
            Assert.True(reader.TryReadPropertyName<TOptions>("A"u8, "A"));
            Assert.Equal(7, reader.Read<int, TOptions>());
            Assert.True(reader.TryReadObjectEnd<TOptions>());
            Assert.Equal(1, reader.Depth);
            Assert.Equal(encoding.GetByteCount("[{\"A\":7}"), reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ObjectEnd, reader.CurrentTokenType);
            if (default(TOptions).TracksJsonGrammar())
                Assert.Equal(LuminPackJsonReader.JsonStateAfterValue, reader.GrammarState);
            Assert.False(reader.TryReadObjectEnd<TOptions>());
            Assert.True(reader.Read<TOptions>());
            Assert.Equal(19, reader.Read<int, TOptions>());
            reader.ConsumeArrayEnd<TOptions>();
            Assert.Equal(0, reader.Depth);
        }
    }

    /// <summary>The probe cannot consume a truncated brace, a separator, or the wrong container or grammar state.</summary>
    [Fact]
    public void ClosingBraceMissPreservesTheEntireReaderState()
    {
        Verify<TestStrictUtf8Length>(Encoding.UTF8);
        Verify<TestStrictUtf16Length>(Encoding.Unicode);

        static void Verify<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            foreach (string text in new[] { "}", "]", ",", " ", "\u017d", "\u007f" })
            foreach (int depth in new[] { 0, 1, 64 })
            foreach (ulong kinds in new[] { 0UL, ulong.MaxValue })
            foreach (byte grammar in new[] { LuminPackJsonReader.JsonStateAfterValue, LuminPackJsonReader.JsonStateNameOrEnd,
                LuminPackJsonReader.JsonStateColon, LuminPackJsonReader.JsonStateValue })
            {
                byte[] data = [0xFF, .. encoding.GetBytes(text), 0xFF];
                for (int length = 0; length <= data.Length - 2; length++)
                {
                    ReadOnlySpan<byte> input = data.AsSpan(1, length);
                    var reader = new LuminPackJsonReader(ref input, null);
                    reader.Depth = depth;
                    reader.GrammarState = grammar;
                    reader.ObjectContainerBits = kinds;
                    reader.CurrentTokenType = LuminPackJsonReader.JsonTokenType.Number;
                    bool closes = text == "}" && length == data.Length - 2 && depth > 0 && kinds != 0 &&
                        grammar == LuminPackJsonReader.JsonStateAfterValue;
                    Assert.Equal(closes, reader.TryReadObjectEnd<TOptions>());
                    Assert.Equal(closes ? length : 0, reader.Position);
                    Assert.Equal(closes ? depth - 1 : depth, reader.Depth);
                    Assert.Equal(grammar, reader.GrammarState);
                    Assert.Equal(kinds, reader.ObjectContainerBits);
                    Assert.Equal(closes ? LuminPackJsonReader.JsonTokenType.ObjectEnd : LuminPackJsonReader.JsonTokenType.Number,
                        reader.CurrentTokenType);
                }
            }
        }
    }

    /// <summary>Staged object readers still look up properties after the final declared field and reject invalid endings.</summary>
    [Fact]
    public void ObjectArrayFieldsRetainDuplicateAndMalformedSuffixBehavior()
    {
        const string first = "{\"Values\":[7],\"Unknown\":{\"Name\":\"}\"},\"Id\":5,\"Values\":[8,9]}";
        const string second = "{\"Id\":1,\"Text\":\"}\",\"Values\":[2]}";
        string document = "[" + first + "," + second + "]";
        var values = LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel[], TestStrictUtf8Length>(Encoding.UTF8.GetBytes(document));
        Assert.Equal(2, values.Length);
        Assert.Equal(5, values[0].Id);
        Assert.Equal(new[] { 8, 9 }, values[0].Values);
        Assert.Equal("}", values[1].Text);
        Assert.Equal(new[] { 2 }, values[1].Values);
        string row = "[[" + first + "," + second + "]]";
        var matrix = LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel[,], TestStrictUtf16Length>(Encoding.Unicode.GetBytes(row));
        Assert.Equal(5, matrix[0, 0].Id);
        Assert.Equal(new[] { 2 }, matrix[0, 1].Values);
        foreach (string suffix in new[] { "", "]", ",}", ", \"Id\"", "\u017d", "}x" })
        {
            string broken = second[..^1] + suffix;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(broken)));
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel, TestStrictUtf16Length>(Encoding.Unicode.GetBytes(broken)));
        }
    }

    /// <summary>Adjacent literals require a comma, the full head, a value and an object expecting another property.</summary>
    [Fact]
    public void FollowingPropertyMissLeavesTheSeparatorUntouched()
    {
        Verify<TestStrictUtf8Length>(Encoding.UTF8);
        Verify<TestStrictUtf16Length>(Encoding.Unicode);

        static void Verify<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            const string head = ",\"Name\":";
            foreach (string source in new[] { head + "7", ",\"Name2\":7", ", \"Name\":7", ",\"N\\u0061me\":7", "\"Name\":7", ",\"Name\" :7" })
            foreach (byte state in new[] { LuminPackJsonReader.JsonStateAfterValue, LuminPackJsonReader.JsonStateNameOrEnd })
            foreach (int depth in new[] { 0, 1, 64 })
            foreach (ulong bits in new[] { 0UL, ulong.MaxValue })
            {
                byte[] bytes = encoding.GetBytes(" " + source + "}");
                int offset = encoding.GetByteCount(" ");
                for (int length = 0; length <= encoding.GetByteCount(source); length++)
                {
                    ReadOnlySpan<byte> window = bytes.AsSpan(0, offset + length);
                    var reader = new LuminPackJsonReader(ref window, null);
                    reader.Position = offset;
                    reader.Depth = depth;
                    reader.ObjectContainerBits = bits;
                    reader.GrammarState = state;
                    bool match = reader.TryReadFollowingProperty<TOptions>(",\"Name\":"u8, head);
                    Assert.Equal(source == head + "7" && length == encoding.GetByteCount(source) && depth > 0 &&
                        bits != 0 && state == LuminPackJsonReader.JsonStateAfterValue, match);
                    Assert.Equal(depth, reader.Depth);
                    Assert.Equal(state, reader.GrammarState);
                    Assert.Equal(offset + (match ? encoding.GetByteCount(head) : 0), reader.Position);
                    Assert.Equal(match ? LuminPackJsonReader.JsonTokenType.Number : LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
                }
            }
        }
    }

    /// <summary>Only valid indentation before a complete UTF-8 name can advance the ordered reader.</summary>
    [Fact]
    public void IndentedOrderedPropertiesRespectGrammarAndInputBounds()
    {
        foreach (int spaces in new[] { 0, 1, 7, 8, 9, 15, 16, 17, 64, 127 })
        foreach (string separator in new[] { "", "," })
        foreach (string newline in new[] { "\n", "\r\n", "\t", "\v", "\u001f", "\0" })
        {
            string prefix = separator + newline + new string(' ', spaces) + "\"Name\":";
            byte[] bytes = [0xFF, .. Encoding.UTF8.GetBytes(prefix + " 17}"), 0xFF];
            int width = prefix.Length;
            for (int cut = 0; cut <= width; cut++)
            {
                ReadOnlySpan<byte> input = bytes.AsSpan(1, cut == width ? width + 4 : cut);
                var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
                reader.Depth = 1;
                reader.ObjectContainerBits = 1;
                byte state = separator.Length == 0 ? LuminPackJsonReader.JsonStateNameOrEnd : LuminPackJsonReader.JsonStateAfterValue;
                reader.GrammarState = state;
                bool matched = reader.TryReadPropertyName<TestStrictUtf8Length>("Name"u8, "Name");
                Assert.Equal(cut == width && newline is "\n" or "\r\n" or "\t", matched);
                if (!matched)
                {
                    Assert.Equal(0, reader.Position);
                    Assert.Equal(state, reader.GrammarState);
                    continue;
                }
                Assert.Equal(width + 1, reader.Position);
                Assert.Equal(17, reader.Read<int, TestStrictUtf8Length>());
                Assert.True(reader.Read<TestStrictUtf8Length>());
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ObjectEnd, reader.CurrentTokenType);
            }
        }
    }
#endif

    /// <summary>Compares short complete and truncated property windows with the original token reader.</summary>
    [Fact]
    public void AdjacentPropertyValuesMatchCanonicalTokenSelection()
    {
        CheckPropertyWindows<TestUtf8Length>();
        CheckPropertyWindows<TestUtf16Length>();
        CheckPropertyWindows<TestStrictUtf8Length>();
        CheckPropertyWindows<TestStrictUtf16Length>();
        CheckPropertyWindows<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>(readNextToken: true);
        CheckPropertyWindows<LuminPackOptions<LuminPackUtf16LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>(readNextToken: true);
    }

    /// <summary>Checks both comma states, all short windows, unaligned input and scalar completion.</summary>
    /// <typeparam name="TOptions">The statically selected encoding and grammar profile.</typeparam>
    /// <param name="readNextToken">Whether to check the grammar transition after a completed scalar.</param>
    private static void CheckPropertyWindows<TOptions>(bool readNextToken = false) where TOptions : struct, ILuminPackOptions
    {
        var encoding = default(TOptions).StringEncoding == LuminPackStringEncoding.UTF8 ? Encoding.UTF8 : Encoding.Unicode;
        foreach (bool comma in new[] { false, true })
        foreach (string gap in new[] { "", "\n " })
        foreach (string tail in new[] { "0", "-1", "1.25", "-", "\"x\"", "\"a\\n\\u4E2D\"", "null", "true", "[]", "\"bad", "0,\"Name\":1", "\"x\"\"Name\":1", "\"x\",\"Name\":true" })
        {
            string prefix = (comma ? "," : "") + "\"Name\":";
            byte[] data = encoding.GetBytes(prefix + gap + tail + "}");
            int prefixLength = encoding.GetByteCount(prefix);
            for (int length = 0; length <= data.Length; length++)
            foreach (int offset in new[] { 0, 1 })
            for (int kind = 0; kind <= 2; kind++)
            {
                string expected = ObservePropertyWindow<TOptions>(data, length, prefixLength, comma, kind, offset, readNextToken, canonical: true);
                string actual = ObservePropertyWindow<TOptions>(data, length, prefixLength, comma, kind, offset, readNextToken, canonical: false);
                Assert.Equal(expected, actual);
#if NET8_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
                if (comma && readNextToken)
                    Assert.Equal(expected, ObservePropertyWindow<TOptions>(data, length, prefixLength, comma, kind, offset, readNextToken, canonical: false, adjacent: true));
#endif
            }
        }
    }

    /// <summary>Captures the full public token operation over a shortened, pinned, guarded window.</summary>
    /// <typeparam name="TOptions">The statically selected encoding and grammar profile.</typeparam>
    /// <param name="data">The complete backing payload retained behind each short window.</param>
    /// <param name="length">The exposed input length.</param>
    /// <param name="prefixLength">The complete known property-prefix width.</param>
    /// <param name="comma">Whether the initial state follows a preceding property value.</param>
    /// <param name="kind">Zero for token selection, one for string completion, two for integer completion.</param>
    /// <param name="offset">The unaligned byte offset after the leading guard.</param>
    /// <param name="readNextToken">Whether to inspect the token following a completed scalar.</param>
    /// <param name="canonical">Whether to replay the original checked token operation after the known prefix.</param>
    /// <param name="adjacent">Whether to try the complete generated literal before the ordinary ordered lookup.</param>
    /// <returns>The matched flag, public reader state, value, scratch widths and exception observation.</returns>
    private static string ObservePropertyWindow<TOptions>(byte[] data, int length, int prefixLength, bool comma, int kind, int offset, bool readNextToken, bool canonical, bool adjacent = false)
        where TOptions : struct, ILuminPackOptions
    {
        byte[] backing = Enumerable.Repeat((byte)0xCC, data.Length + 34).ToArray();
        data.CopyTo(backing, 16 + offset);
        using (backing.AsMemory().Pin())
        {
            ReadOnlySpan<byte> window = backing.AsSpan(16 + offset, length);
            var reader = new LuminPackJsonReader(ref window, new LuminPackReaderOptionalState());
            reader.Depth = 1;
            reader.ObjectContainerBits = 1;
            reader.GrammarState = comma ? LuminPackJsonReader.JsonStateAfterValue : LuminPackJsonReader.JsonStateNameOrEnd;
            bool matched = false;
            string value = "not consumed", failure = "none";
            try
            {
                if (canonical)
                {
                    if (length >= prefixLength)
                    {
                        reader.Position = prefixLength;
                        if (default(TOptions).ValidateJsonSyntax) reader.GrammarState = LuminPackJsonReader.JsonStateValue;
                        if (!reader.Read<TOptions>()) throw new FormatException("Expected a JSON property value");
                        matched = true;
                    }
                }
                else
                {
#if NET8_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
                    if (adjacent)
                        matched = reader.TryReadFollowingProperty<TOptions>(",\"Name\":"u8, ",\"Name\":");
#endif
                    if (!matched)
                        matched = reader.TryReadPropertyName<TOptions>("Name"u8, "Name".AsSpan());
                }
                if (matched && kind == 1)
                {
                    string? text = reader.Read<string, TOptions>();
                    value = text is null ? "null" : Convert.ToHexString(MemoryMarshal.AsBytes(text.AsSpan()));
                }
                else if (matched && kind == 2) value = reader.Read<long, TOptions>().ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (matched && kind != 0 && readNextToken)
                    value += reader.Read<TOptions>() ? "|next token" : "|end of input";
            }
            catch (Exception exception) { failure = exception.GetType().FullName + ":" + exception.Message; }
            Assert.Equal((byte)0xCC, backing.AsSpan().GetPinnableReference());
            Assert.True(backing.AsSpan(0, 16 + offset).IndexOfAnyExcept((byte)0xCC) < 0);
            Assert.True(backing.AsSpan(16 + offset, data.Length).SequenceEqual(data));
            Assert.True(backing.AsSpan(16 + offset + data.Length).IndexOfAnyExcept((byte)0xCC) < 0);
            return $"{matched}|{reader.Position}|{reader.CurrentTokenType}|{reader.Depth}|{reader.GrammarState}|{reader.ObjectContainerBits}|{reader.Utf8StringScratch?.Length}|{reader.Utf16StringScratch?.Length}|{value}|{failure}";
        }
    }
}

/// <summary>Stages member values before publishing an initialized object.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public sealed partial class JsonOrderedStagedModel
{
    [LuminPackOldName("oldId")] public int Id;
    public string? Text = "default";
    public List<int> Values = new();
}
