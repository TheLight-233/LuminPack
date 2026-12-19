using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides json fused string scanner test functionality.</summary>
public class JsonFusedStringScannerTest
{
    /// <summary>Only ASCII before the first quote can prove a complete UTF-8 token valid.</summary>
    [Fact]
    public void StrictUtf8StringValidationStopsAtTheFirstSentinel()
    {
        for (int length = 0; length <= 65; length++)
        {
            string prefix = new string('x', length);
            byte[] bytes = Encoding.UTF8.GetBytes("\"" + prefix + "\"\"ignored\"                 ");
            bytes[length + 2] = 0xff;
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.True(reader.Read<TestStrictUtf8Length>());
            Assert.Equal(prefix, reader.Read<string, TestStrictUtf8Length>());
            Assert.Equal(length + 2, reader.Position);

            bytes[length + 1] = 0xc0;
            bytes[length + 2] = (byte)'"';
            CheckInvalidString(bytes, skip: false);
            CheckInvalidString(bytes, skip: true);
            string valid = prefix + "\u00e9\u4e2d\ud83d\ude00";
            byte[] utf8 = Encoding.UTF8.GetBytes("\"" + valid + "\"");
            Assert.Equal(valid, LuminPackSerializer.DeserializeJson<string, TestStrictUtf8Length>(utf8));
        }

        static void CheckInvalidString(byte[] data, bool skip)
        {
            ReadOnlySpan<byte> input = data;
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.True(reader.Read<TestStrictUtf8Length>());
            FormatException? failure = null;
            try
            {
                if (skip) reader.Skip<TestStrictUtf8Length>();
                else reader.ReadStringUtf8<TestStrictUtf8Length>();
            }
            catch (FormatException error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(1, reader.Position);
        }
    }

    /// <summary>Exercises every backslash layout, including an escape split after the last lane.</summary>
    [Fact]
    public void StrictFreshStringDecodesEveryEscapeMask()
    {
        using var state = new LuminPackReaderOptionalState();
        byte[] input = new byte[64];
        byte[] scratch = new byte[64];
        byte[] expected = new byte[64];
        "\"\\nabcdefghijklmn"u8.CopyTo(input);
        "\nabcdefghijklmn"u8.CopyTo(expected);
        ReadOnlySpan<byte> tags = "\"/bfnrt"u8;
        ReadOnlySpan<byte> values = "\"/\b\f\n\r\t"u8;
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            bool escaped = false;
            int written = 15;
            for (int lane = 0; lane < 16; lane++)
            {
                int index = lane % tags.Length;
                byte next = (mask & (1 << lane)) != 0 ? (byte)'\\' : escaped ? tags[index] : (byte)'f';
                input[17 + lane] = next;
                if (!escaped && next == '\\')
                {
                    escaped = true;
                    continue;
                }
                expected[written++] = escaped && next != '\\' ? values[index] : next;
                escaped = false;
            }
            "t\"\\? ignored after the quote"u8.CopyTo(input.AsSpan(33));
            expected[written++] = escaped ? (byte)'\t' : (byte)'t';
            scratch[written] = 0xff;
            ReadOnlySpan<byte> window = input;
            var reader = new LuminPackJsonReader(ref window, state);
            reader.Utf8StringScratch = scratch;
            string value = null!;
            reader.Read<TestStrictUtf8Length>(ref value);
            Assert.Equal(35, reader.Position);
            Assert.Equal(Encoding.UTF8.GetString(expected, 0, written), value);
            Assert.True(expected.AsSpan(0, written).SequenceEqual(scratch.AsSpan(0, written)));
            Assert.Equal(0xff, scratch[written]);
        }
    }

    /// <summary>Checks adjacent Unicode escapes across the vector and scratch windows, including split surrogate pairs.</summary>
    [Fact]
    public void StrictFreshUnicodeRunsPublishOnlyDecodedBytes()
    {
        using var state = new LuminPackReaderOptionalState();
        foreach (int width in new[] { 2, 14, 15, 16, 499, 500, 501, 506, 507, 511, 512, 513, 131067 })
        {
            string prefix = new('x', width - 2);
            string body = "\\n" + prefix + "\\uD83d\\uDE03\\u0080\\u07ff\\u0800\\u96Ea\\uFFFF\\u0041\\t\u00e9";
            string expected = "\n" + prefix + "\U0001f603\u0080\u07ff\u0800\u96ea\uffffA\t\u00e9";
            byte[] decoded = Encoding.UTF8.GetBytes(expected);
            byte[] scratch = new byte[Encoding.UTF8.GetByteCount(body)];
            scratch[decoded.Length] = 0xff;
            ReadOnlySpan<byte> input = Encoding.UTF8.GetBytes("\"" + body + "\",0");
            var reader = new LuminPackJsonReader(ref input, state);
            reader.Utf8StringScratch = scratch;
            string value = null!;
            reader.Read<TestStrictUtf8Length>(ref value);
            Assert.Equal(expected, value);
            Assert.Equal(input.Length - 2, reader.Position);
            Assert.True(decoded.AsSpan().SequenceEqual(scratch.AsSpan(0, decoded.Length)));
            Assert.Equal(0xff, scratch[decoded.Length]);
        }
    }

    /// <summary>Compares the fresh decoder with the byte reader at the vector, local and pooled window boundaries.</summary>
    [Fact]
    public void StrictFreshEscapesPreserveValidationAndCursor()
    {
        using var state = new LuminPackReaderOptionalState();
        foreach (int width in new[] { 2, 14, 15, 16, 27, 31, 507, 510, 511, 512, 513 })
        {
            byte[] input = Encoding.UTF8.GetBytes("\"\\n" + new string('x', width - 2) + "\\?0041\" trailing padding");
            for (int tag = 0; tag <= byte.MaxValue; tag++)
            {
                input[width + 2] = (byte)tag;
                Compare(input);
            }
        }
        foreach (int width in new[] { 15, 31, 506, 508, 511, 512, 1024, 131071, 131072 })
        {
            string prefix = "\"\\n" + new string('x', width - 2);
            foreach (string tail in new[] { "\\u0000", "\\u007F", "\\u0080", "\\u00fc", "\\u004G", "\\ud800", "\\ud83d\\ude00",
                "\\u96ea\\uDC00", "\\u0800\\ud800\\u1234", "\\u00ff\\udbff\\udfGf", "\\u0800\\u96ea\\udbff\\udfff", "\\\\", "\\\"" })
            {
                byte[] input = Encoding.UTF8.GetBytes(prefix + tail + "\u4e2d\ud83d\ude00\"");
                Compare(input);
                if (width <= 512)
                {
                    for (int cut = width; cut < input.Length; cut++)
                        Compare(input.AsSpan(0, cut));
                }
                input[^2] = 0xc0;
                Compare(input);
            }
        }

        void Compare(ReadOnlySpan<byte> input)
        {
            Assert.Equal(Read(input, fresh: false), Read(input, fresh: true));
        }

        (string? Text, int Position) Read(ReadOnlySpan<byte> input, bool fresh)
        {
            var reader = new LuminPackJsonReader(ref input, state);
            Assert.True(reader.Read<TestStrictUtf8Length>());
            try
            {
                string value = null!;
                if (fresh)
                    reader.Read<TestStrictUtf8Length>(ref value);
                else
                    value = Encoding.UTF8.GetString(reader.ReadStringUtf8<TestStrictUtf8Length>());
                return (value, reader.Position);
            }
            catch (FormatException)
            {
                return (null, reader.Position);
            }
        }
    }

    /// <summary>Exercises every one- and two-byte width pattern and every two-byte scalar.</summary>
    [Fact]
    public void StrictStringsDecodeMixedUtf8PairGroups()
    {
        Span<char> input = stackalloc char[24];
        Span<byte> bytes = stackalloc byte[80];
        bytes.Fill(0xff);
        bytes[1] = (byte)'"';
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            for (int i = 0; i < input.Length; i++)
                input[i] = (mask & (1 << (i & 15))) == 0 ? (char)('a' + i) : (char)(0x80 + (mask + i) % 0x780);
            int count = Encoding.UTF8.GetBytes(input, bytes.Slice(2));
            bytes[count + 2] = (byte)'"';
            ReadOnlySpan<byte> window = bytes.Slice(1, count + 2);
            var reader = new LuminPackJsonReader(ref window, null!);
            string text = null!;
            reader.Read<TestStrictUtf8Length>(ref text);
            Assert.True(input.SequenceEqual(text.AsSpan()));
            Assert.Equal(window.Length, reader.Position);
        }
    }

    /// <summary>Rejects invalid pair tags and incomplete sequences before publishing the decoded prefix.</summary>
    [Fact]
    public void StrictUtf8PairGroupsRequireExactContinuationBytes()
    {
        byte[][] invalid = [[0x80], [0xbf], [0xc0, 0x80], [0xc1, 0xbf], [0xc2], [0xdf],
            [0xc2, 0x7f], [0xdf, 0xc2, 0x80], [0xc2, 0xbf, 0xbf], [0xff, 0x80]];
        foreach (int start in new[] { 0, 24, 480, 510, 513 })
        for (int lane = 0; lane < 16; lane++)
        {
            string prefix = new string('\u4e2d', start) + new string('a', lane);
            foreach (byte[] bad in invalid)
            {
                byte[] data = [(byte)'"', .. Encoding.UTF8.GetBytes(prefix), .. bad, .. "abcd0123456789abc\""u8];
                ReadOnlySpan<byte> window = data;
                var reader = new LuminPackJsonReader(ref window, null!);
                string value = null!;
                FormatException? failure = null;
                try { reader.Read<TestStrictUtf8Length>(ref value); }
                catch (FormatException error) { failure = error; }
                Assert.NotNull(failure);
                Assert.Null(value);
                Assert.Equal(1, reader.Position);
            }
        }
    }

    /// <summary>Exercises every legal three-byte scalar and both sides of the bounded decode threshold.</summary>
    [Fact]
    public void StrictStringsDecodeEveryThreeByteScalarAndMixedTails()
    {
        for (int start = 0x800; start < 0x10000; start += 128)
        {
            if (start is >= 0xd800 and < 0xe000)
                continue;
            Check(new string(Enumerable.Range(start, 128).Select(code => (char)code).ToArray()));
        }
        foreach (int count in new[] { 0, 1, 7, 8, 9, 15, 16, 17, 31, 32, 64, 128, 169, 170, 171, 256, 479, 496, 500, 504, 509, 510, 511, 512, 513, 1024 })
        foreach (string tail in new[] { "", "x", "xy", "\u00a0", "\u0800", "\ud83d\ude00", "end\u4e2d", new string('x', 16), new string('y', 512) })
            Check(new string('\u96ea', count) + tail);

        static void Check(string expected)
        {
            byte[] data = [0xFF, .. Encoding.UTF8.GetBytes("\"" + expected + "\""), 0xFF];
            ReadOnlySpan<byte> input = data.AsSpan(1, data.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.True(reader.Read<TestStrictUtf8Length>());
            string value = null!;
            reader.Read<TestStrictUtf8Length>(ref value);
            Assert.Equal(expected, value);
            Assert.Equal(input.Length, reader.Position);
            Assert.Equal(expected, LuminPackSerializer.DeserializeJson<string, TestStrictUtf8Length>(input));
        }
    }

    /// <summary>Stops the interleaved triple scan at the first invalid lane, including across tokens.</summary>
    [Fact]
    public void TripleRunsDoNotPublishSpeculativeLanes()
    {
        using var state = new LuminPackReaderOptionalState();
        foreach (int start in new[] { 0, 16, 480, 496, 512 })
        for (int lane = 0; lane < 16; lane++)
        {
            string prefix = new('\u4e22', start + lane);
            foreach (string suffix in new[] { "", "a", "abc", "\u007f", "\u00a2", "\ud83d\ude00", "\\n", "\\u0041" })
            {
                string token = "\"" + prefix + suffix + "\"";
                byte[] data = Encoding.UTF8.GetBytes(" " + token + ",\"" + new string('\u4e5c', 32) + "\"");
                int end = Encoding.UTF8.GetByteCount(token);
                data[end + 1] = 0xff;
                ReadOnlySpan<byte> input = data.AsSpan(1);
                var reader = new LuminPackJsonReader(ref input, state);
                string value = null!;
                reader.Read<TestStrictUtf8Length>(ref value);
                Assert.Equal(JsonSerializer.Deserialize<string>(token), value);
                Assert.Equal(end, reader.Position);
            }
            foreach (byte invalid in new byte[] { 0, 31, (byte)'"', (byte)'\\', 0xc0, 0xff })
            for (int split = 1; split <= 2; split++)
            {
                byte[] bytes = Encoding.UTF8.GetBytes("\"" + prefix + "\u4e22" + new string('\u96ea', 17) + "\"");
                int index = 1 + prefix.Length * 3 + split;
                bytes[index] = invalid;
                ReadOnlySpan<byte> input = bytes;
                var reader = new LuminPackJsonReader(ref input, state);
                string value = null!;
                FormatException? error = null;
                try { reader.Read<TestStrictUtf8Length>(ref value); }
                catch (FormatException exception) { error = exception; }
                Assert.NotNull(error);
                Assert.Null(value);
                Assert.Equal(1, reader.Position);
            }
        }
    }

    /// <summary>Checks all four-byte scalars, mixed sequence widths, input alignment and private buffer edges.</summary>
    [Fact]
    public void FreshUtf8DecodesEverySupplementaryScalar()
    {
        var text = new StringBuilder();
        for (int first = 0x10000; first < 0x110000; first += 128)
        {
            text.Clear();
            for (int scalar = first; scalar < first + 128; scalar++)
                text.Append(char.ConvertFromUtf32(scalar));
            Check(text.ToString(), first >> 7 & 15);
        }
        const string mixed = "\U00010000\u0080a\u07ff\u0800\ud7ff\ue000\uffff\U0010ffff";
        foreach (int width in new[] { 1, 3, 47, 49, 50, 51, 52, 53, 64, 128 })
        for (int lane = 0; lane < 16; lane++)
            Check(new string('p', lane) + string.Concat(Enumerable.Repeat(mixed, width)), lane);

        static void Check(string expected, int padding)
        {
            byte[] data = Encoding.UTF8.GetBytes(" \"" + expected + "\"" + new string('x', padding));
            data.AsSpan(data.Length - padding).Fill(0xff);
            ReadOnlySpan<byte> input = data.AsSpan(1);
            var reader = new LuminPackJsonReader(ref input, null!);
            string value = null!;
            reader.Read<TestStrictUtf8Length>(ref value);
            Assert.Equal(expected, value);
            Assert.Equal(input.Length - padding, reader.Position);
        }
    }

    /// <summary>Checks each continuation boundary and the high nibble restrictions at the edges of blocks.</summary>
    [Fact]
    public void MixedUtf8RejectsBrokenSequencesAcrossLanes()
    {
        byte[][] broken =
        [
            [0x80], [0xc0, 0x80], [0xc1, 0xbf], [0xe0, 0x9f, 0xbf], [0xed, 0xa0, 0x80],
            [0xf0, 0x8f, 0xbf, 0xbf], [0xf4, 0x90, 0x80, 0x80], [0xf5, 0x80, 0x80, 0x80],
            [0xf0, 0x90, 0x7f, 0x80], [0xf0, 0x90, 0x80, 0xc0], [0xf0], [0xf0, 0x90], [0xf0, 0x90, 0x80]
        ];
        for (int lane = 0; lane < 32; lane++)
        foreach (byte[] invalid in broken)
        foreach (bool atQuote in new[] { true, false })
        {
            byte[] prefix = Encoding.UTF8.GetBytes("\"\U0001f389" + new string('a', lane));
            byte[] tail = atQuote ? "\""u8.ToArray() : "\u4e2d\u00e9\U0001f600abcde\"           "u8.ToArray();
            ReadOnlySpan<byte> input = [.. prefix, .. invalid, .. tail];
            var reader = new LuminPackJsonReader(ref input, null!);
            string value = null!;
            FormatException? failure = null;
            try { reader.Read<TestStrictUtf8Length>(ref value); }
            catch (FormatException error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Null(value);
            Assert.Equal(1, reader.Position);
        }
    }

    /// <summary>Corrupts leading and continuation bytes in every lane, including the final partial group.</summary>
    [Fact]
    public void MalformedUtf8NeverPublishesAStringOrConsumesItsPayload()
    {
        byte[][] invalid =
        [
            [0x80, 0x80, 0x80], [0xC0, 0x80, 0x80], [0xE0, 0x9F, 0xBF], [0xED, 0xA0, 0x80],
            [0xED, 0xBF, 0xBF], [0xF0, 0x80, 0x80], [0xEF, 0x7F, 0x80], [0xE1, 0x80, 0xC0]
        ];
        foreach (var bad in invalid)
        for (int lane = 0; lane < 19; lane++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes("\"" + new string('\u4e00', 19) + "\"");
            bad.CopyTo(bytes, 1 + lane * 3);
            Check(bytes);
        }
        foreach (var suffix in new byte[][] { [0xE0], [0xE0, 0xA0], [0xF0, 0x90, 0x80] })
            Check([(byte)'"', .. Encoding.UTF8.GetBytes(new string('\u8000', 16)), .. suffix, (byte)'"']);

        static void Check(byte[] bytes)
        {
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.True(reader.Read<TestStrictUtf8Length>());
            string value = null!;
            FormatException? failure = null;
            try { reader.Read<TestStrictUtf8Length>(ref value); }
            catch (FormatException error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Null(value);
            Assert.Equal(1, reader.Position);
        }
    }

    /// <summary>Preserves individual UTF-16 units without truncating longer strings to a character.</summary>
    [Fact]
    public void CharacterReadsRequireOneCodeUnitOrTheEmptyAlias()
    {
        CheckCharacterTokens<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckCharacterTokens<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        CheckCharacterTokens<TestStrictUtf8Length>(Encoding.UTF8);
        CheckCharacterTokens<TestStrictUtf16Length>(Encoding.Unicode);
    }

    /// <summary>Array lookahead accepts a possible char until the element formatter knows its type.</summary>
    [Fact]
    public void CharacterArrayLookaheadPreservesEscapedSurrogatesOnlyForCharacters()
    {
        char[] expected = ['a', '\uD800', '\uDC00', '\0'];
        string json = LuminPackSerializer.SerializeJson<char[], LuminPackUtf8LengthOptions>(expected);
        var bytes = Encoding.UTF8.GetBytes(json);
        char[] target = new char[expected.Length];
        var previous = target;
        Assert.Equal(bytes.Length, LuminPackSerializer.DeserializeJson<char[], LuminPackUtf8LengthOptions>(bytes, ref target));
        Assert.Same(previous, target);
        Assert.Equal(expected, target);
        var nested = LuminPackSerializer.DeserializeJson<char[][], TestStrictUtf16Length>("[" + json + "]");
        Assert.Equal(expected, Assert.Single(nested));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(json));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string, TestStrictUtf16Length>("\"\\ud800\""));
    }

    /// <summary>Exercises escaped code units and invalid character widths in unaligned input.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="encoding">The document encoding.</param>
    private static void CheckCharacterTokens<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        foreach (char expected in new[] { '\0', '\n', 'A', '\u96EA', '\uD800', '\uDBFF', '\uDC00', '\uDFFF', '\uFFFF' })
        {
            using var owner = new LuminPack.Utility.LuminBufferWriter(true);
            var writer = new LuminPackJsonWriter(owner);
            writer.Write<TOptions>(expected);
            byte[] guarded = new byte[writer.Position + 1];
            writer.GetSpan().CopyTo(guarded.AsSpan(1));
            ReadOnlySpan<byte> input = guarded.AsSpan(1);
            var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
            Assert.Equal(expected, reader.Read<char, TOptions>());
            Assert.Equal(input.Length, reader.Position);
        }

        foreach (string token in new[] { "\"AB\"", "\"ABC\"", "\"\U0001F600\"", "\"\\uD83D\\uDE00\"", "\"\\uD800X\"", "\"\\uD8X0\"", "\"\\uD800" })
        {
            ReadOnlySpan<byte> input = encoding.GetBytes(token);
            var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
            char target = '!';
            Exception? failure = null;
            try { reader.Read<TOptions>(ref target); }
            catch (FormatException error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal('!', target);
        }
    }

    /// <summary>Reads literal and escaped UTF-16 characters from the same unaligned array input.</summary>
    [Fact]
    public void Utf16CharacterArrayKeepsLiteralAndEscapedValues()
    {
        const string json = "[\"Q\",\"\u96EA\",\"\\u0030\",\"\\n\",\"\\\"\",\"\\\\\",\"\"]";
        byte[] bytes = Encoding.Unicode.GetBytes(json);
        byte[] guarded = new byte[bytes.Length + 2];
        bytes.CopyTo(guarded.AsSpan(1));
        char[] expected = ['Q', '\u96EA', '0', '\n', '"', '\\', '\0'];
        char[]? value = new char[expected.Length];
        char[] original = value;

        int consumed = LuminPackSerializer.DeserializeJson<char[]?, LuminPackUtf16LengthOptions>(
            guarded.AsSpan(1, bytes.Length), ref value);

        Assert.Equal(bytes.Length, consumed);
        Assert.Same(original, value);
        Assert.Equal(expected, value);
    }

    /// <summary>Checks reading and skipping escaped runs in unaligned, truncated and control-bearing windows.</summary>
    /// <param name="utf8">Whether the input uses UTF-8 rather than UTF-16.</param>
    /// <param name="strict">Whether strict JSON validation is selected.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void EscapedLiteralRunsRespectInputWindows(bool utf8, bool strict)
    {
        if (utf8)
        {
            if (strict) CheckEscapedLiteralWindows<TestStrictUtf8Length>();
            else CheckEscapedLiteralWindows<TestUtf8Length>();
        }
        else
        {
            if (strict) CheckEscapedLiteralWindows<TestStrictUtf16Length>();
            else CheckEscapedLiteralWindows<TestUtf16Length>();
        }
    }

    /// <summary>Exercises changes in escape density and the two stages of string validation.</summary>
    [Fact]
    public void MixedEscapeDensityPreservesTokenBoundaries()
    {
        CheckMixedEscapes<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckMixedEscapes<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        CheckMixedEscapes<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat,
            LuminPackDefaultDepth, LuminPackStrictJson>>(Encoding.UTF8);
        CheckMixedEscapes<LuminPackOptions<LuminPackUtf16LengthOptions, LuminPackGeneralFormat,
            LuminPackDefaultDepth, LuminPackStrictJson>>(Encoding.Unicode);
    }

    /// <summary>Checks literal runs, adjacent escapes, error positions and validation-only scratch ownership.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="encoding">The document encoding.</param>
    private static void CheckMixedEscapes<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        using var state = new LuminPackReaderOptionalState();
        foreach (int length in new[] { 4, 5, 6, 10, 11, 12, 15, 16, 17, 31, 32, 33 })
        {
            string prefix = "\"" + new string('a', 40) + "\\n" + new string('b', length) +
                "\\\"\\\\\\uD83D\\uDE00\\t" + new string('\u96EA', 48) + "\\r" + new string('c', length);
            foreach (var (end, valid, closed) in new[]
            {
                ("\\n\\t\"", true, true),
                ("\\q\"", false, true),
                ("\\uD800\"", false, true),
                ("\u001F\"", false, false),
                ("\\n\\", false, false)
            })
            {
                string json = prefix + end;
                byte[] bytes = encoding.GetBytes(json);
                byte[] guarded = new byte[bytes.Length + 4];
                bytes.CopyTo(guarded, 1);
                foreach (bool skip in new[] { false, true })
                {
                    state.Reset();
                    ReadOnlySpan<byte> input = guarded.AsSpan(1, bytes.Length);
                    var reader = new LuminPackJsonReader(ref input, state);
                    Assert.True(reader.Read<TOptions>());
                    FormatException? failure = null;
                    string? actual = null;
                    try
                    {
                        if (skip) reader.Skip<TOptions>();
                        else actual = reader.Read<string, TOptions>();
                    }
                    catch (FormatException error) { failure = error; }
                    Assert.Equal(valid, failure is null);
                    if (valid && !skip) Assert.Equal(JsonSerializer.Deserialize<string>(json), actual);
                    Assert.Equal(closed ? bytes.Length : default(TOptions).JsonByteCount(1), reader.Position);
                    if (skip)
                    {
                        Assert.Null(reader.Utf8StringScratch);
                        Assert.Null(reader.Utf16StringScratch);
                    }
                }
            }
        }
    }

    /// <summary>Checks odd and even backslash runs at every position across successive input blocks.</summary>
    [Fact]
    public void DenseEscapesKeepQuoteParityAndControlErrorPositions()
    {
        CheckDenseEscapes<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckDenseEscapes<LuminPackUtf16LengthOptions>(Encoding.Unicode);
    }

    /// <summary>Exercises block carries, unaligned tokens, scalar tails and guards outside the input.</summary>
    /// <typeparam name="TOptions">The built-in document profile.</typeparam>
    /// <param name="encoding">The input encoding.</param>
    private static void CheckDenseEscapes<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        int width = default(TOptions).JsonByteCount(1);
        using var state = new LuminPackReaderOptionalState();
        for (int count = 1; count <= 130; count++)
        {
            bool odd = (count & 1) != 0;
            // The three-unit lead puts odd runs exactly at block boundaries.
            string prefix = "\"\\nx" + new string('\\', count);
            string token = prefix + (odd ? "\"\\n\"" : "\"");
            string expected = JsonSerializer.Deserialize<string>(token)!;
            foreach (bool skip in new[] { false, true })
            {
                // Leave the following input visible so a short token can end inside a block.
                byte[] bytes = encoding.GetBytes(token + new string(' ', 80) + "\"next\"");
                byte[] guarded = new byte[bytes.Length + 3];
                bytes.CopyTo(guarded, 3);
                ReadOnlySpan<byte> input = guarded.AsSpan(3);
                var reader = new LuminPackJsonReader(ref input, state);
                Assert.True(reader.Read<TOptions>());
                if (skip) reader.Skip<TOptions>();
                else Assert.Equal(expected, reader.Read<string, TOptions>());
                Assert.Equal(token.Length * width, reader.Position);

                // Cut at a pending escape and just before the end of the closing quote.
                if (odd)
                    Assert.Throws<FormatException>(() => ReadEscapedWindow<TOptions>(guarded, prefix.Length * width, skip, expected));
                Assert.Throws<FormatException>(() => ReadEscapedWindow<TOptions>(guarded, token.Length * width - 1, skip, expected));

                // A raw control fails during scanning. An escaped control fails during escape validation.
                ReadOnlySpan<byte> invalid = encoding.GetBytes(prefix + "\u001F" + new string('x', 80) + "\"");
                var malformed = new LuminPackJsonReader(ref invalid, state);
                Assert.True(malformed.Read<TOptions>());
                FormatException? failure = null;
                try
                {
                    if (skip) malformed.Skip<TOptions>();
                    else _ = malformed.Read<string, TOptions>();
                }
                catch (FormatException error) { failure = error; }
                Assert.NotNull(failure);
                Assert.Equal(odd ? invalid.Length : width, malformed.Position);
            }
        }
    }

    /// <summary>Exercises literal-run search boundaries through decoded and validation-only string operations.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckEscapedLiteralWindows<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        Encoding encoding = default(TOptions).StringEncoding == LuminPackStringEncoding.UTF8 ? Encoding.UTF8 : Encoding.Unicode;
        foreach (int length in new[] { 15, 16, 17, 31, 32, 33, 63, 64, 65, 255, 256, 257 })
        {
            string run = new('x', length);
            string json = "\"\\n" + run + "\\\"" + run + "\\\\" + run + "\"";
            string expected = JsonSerializer.Deserialize<string>(json)!;
            byte[] bytes = encoding.GetBytes(json);
            foreach (bool skip in new[] { false, true })
            {
                // A valid closing quote outside a shortened window must remain invisible to the search.
                byte[] guarded = new byte[bytes.Length + 8];
                bytes.CopyTo(guarded, 3);
                Assert.Equal(expected, ReadEscapedWindow<TOptions>(guarded, bytes.Length, skip, expected));
                foreach (int cut in new[] { 3, bytes.Length / 2, bytes.Length - 2, bytes.Length - 1 })
                    Assert.Throws<FormatException>(() => ReadEscapedWindow<TOptions>(guarded, cut, skip, expected));

                foreach (char control in Enumerable.Range(0, 32).Select(value => (char)value))
                {
                    byte[] malformed = encoding.GetBytes("\"\\n" + run + control + run + "\"");
                    byte[] malformedGuarded = new byte[malformed.Length + 8];
                    malformed.CopyTo(malformedGuarded, 3);
                    Assert.Throws<FormatException>(() => ReadEscapedWindow<TOptions>(malformedGuarded, malformed.Length, skip, expected));
                }
                foreach (string escape in new[] { "\\q", "\\u00G0", "\\uD800", "\\uDC00" })
                {
                    byte[] malformed = encoding.GetBytes("\"\\n" + run + escape + run + "\"");
                    byte[] malformedGuarded = new byte[malformed.Length + 8];
                    malformed.CopyTo(malformedGuarded, 3);
                    Assert.Throws<FormatException>(() => ReadEscapedWindow<TOptions>(malformedGuarded, malformed.Length, skip, expected));
                }
            }
        }
    }

    /// <summary>Reads or skips a string from the exact input window without exposing its surrounding bytes.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="guarded">The storage containing the input and its guards.</param>
    /// <param name="length">The visible input length.</param>
    /// <param name="skip">Whether to validate without decoding the string.</param>
    /// <param name="expected">The result used by a validation-only operation.</param>
    /// <returns>The decoded string, or the expected string after successful validation.</returns>
    private static string ReadEscapedWindow<TOptions>(byte[] guarded, int length, bool skip, string expected)
        where TOptions : struct, ILuminPackOptions
    {
        ReadOnlySpan<byte> input = guarded.AsSpan(3, length);
        var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
        Assert.True(reader.Read<TOptions>());
        string result;
        if (skip)
        {
            reader.Skip<TOptions>();
            result = expected;
        }
        else result = reader.Read<string, TOptions>();
        Assert.Equal(length, reader.Position);
        reader.EnsureEndOfDocument<TOptions>();
        return result;
    }

    /// <summary>Reads reused, null and explicitly selected strings among other JSON values.</summary>
    [Fact]
    public void StringReferenceReadsAdvanceAndConsumeTokens()
    {
        byte[] data = Encoding.Unicode.GetBytes("[\"same\",null,\"next\",5]");
        ReadOnlySpan<byte> input = data;
        var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
        reader.TryConsumeArrayStart();
        string value = new string(new[] { 's', 'a', 'm', 'e' });
        string original = value;
        reader.Read(ref value);
        Assert.Same(original, value);
        reader.Read(ref value);
        Assert.Null(value);
        Assert.True(reader.Read());
        reader.Read(ref value);
        Assert.Equal("next", value);
        int number = 0;
        reader.Read(ref number);
        Assert.Equal(5, number);
        reader.ConsumeArrayEnd();
        reader.EnsureEndOfDocument();
    }

    /// <summary>Checks escape-buffer growth, reuse across readers and the capacity ceiling for spare storage.</summary>
    /// <param name="utf8">Whether the document uses UTF-8 instead of UTF-16.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapedStringScratchAmortizesBoundedGrowth(bool utf8)
    {
        if (utf8)
            CheckEscapedStringScratchGrowth<TestStrictUtf8Length>();
        else
            CheckEscapedStringScratchGrowth<TestStrictUtf16Length>();
    }

    /// <summary>Checks scratch allocation boundaries and equal-string publication with the selected profile.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckEscapedStringScratchGrowth<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        int codeUnitWidth = default(TOptions).JsonByteCount(1);
        int limit = 4096 / codeUnitWidth;
        using var state = new LuminPackReaderOptionalState();
        Assert.Equal(64, ReadEscapedStringWithScratch<TOptions>(state, 64).Length);

        Array grown = ReadEscapedStringWithScratch<TOptions>(state, 65);
        Assert.Equal(96, grown.Length);
        state.Reset();
        Assert.Same(grown, ReadEscapedStringWithScratch<TOptions>(state, 66));

        Assert.Equal(limit - 2, ReadEscapedStringWithScratch<TOptions>(state, limit - 2).Length);
        Array capped = ReadEscapedStringWithScratch<TOptions>(state, limit - 1);
        Assert.Equal(limit, capped.Length);
        Assert.Same(capped, ReadEscapedStringWithScratch<TOptions>(state, limit));

        Assert.Equal(limit + 1, ReadEscapedStringWithScratch<TOptions>(state, limit + 1).Length);
        Array large = ReadEscapedStringWithScratch<TOptions>(state, limit + 2);
        Assert.Equal(limit + 2, large.Length);
        Assert.Same(large, ReadEscapedStringWithScratch<TOptions>(state, 12));
    }

    /// <summary>Decodes an escaped value into an equal string and reports the state's scratch array.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="state">The context shared across readers.</param>
    /// <param name="width">The raw token width in code units, excluding both quotes.</param>
    /// <returns>The scratch array that the reader used.</returns>
    private static Array ReadEscapedStringWithScratch<TOptions>(LuminPackReaderOptionalState state, int width)
        where TOptions : struct, ILuminPackOptions
    {
        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        Encoding encoding = utf8 ? Encoding.UTF8 : Encoding.Unicode;
        string literal = new('x', width - 2);
        ReadOnlySpan<byte> input = encoding.GetBytes("\"" + literal + "\\n\"");
        var reader = new LuminPackJsonReader(ref input, state);
        string previous = literal + "\n";
        string value = previous;
        reader.Read<TOptions>(ref value);
        reader.EnsureEndOfDocument<TOptions>();
        Assert.Same(previous, value);
        return utf8 ? reader.Utf8StringScratch! : reader.Utf16StringScratch!;
    }

    /// <summary>Preserves overlapping forward decoding when callers supply input as the public scratch buffer.</summary>
    [Fact]
    public void LiteralRunCopiesPreserveAliasedScratchStorage()
    {
        string prefix = new(Enumerable.Range(0, 128).Select(index => (char)('a' + index % 23)).ToArray());
        string suffix = new(Enumerable.Range(0, 128).Select(index => (char)(0x4E00 + index % 31)).ToArray());
        string tail = new(Enumerable.Range(0, 128).Select(index => (char)('A' + index % 26)).ToArray());
        string value = prefix + "\n" + suffix + "\t" + tail;
        string json = "\"" + prefix + "\\n" + suffix + "\\t" + tail + "\"";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        Span<byte> byteWindow = bytes;
        var byteReader = new LuminPackJsonReader(ref byteWindow, new LuminPackReaderOptionalState());
        byteReader.Utf8StringScratch = bytes;
        Assert.True(byteReader.Read<LuminPackUtf8LengthOptions>());
        Assert.Equal(value, Encoding.UTF8.GetString(byteReader.ReadStringUtf8<LuminPackUtf8LengthOptions>()));
        byteReader.EnsureEndOfDocument<LuminPackUtf8LengthOptions>();

        char[] chars = json.ToCharArray();
        Span<byte> charWindow = MemoryMarshal.AsBytes(chars.AsSpan());
        var charReader = new LuminPackJsonReader(ref charWindow, new LuminPackReaderOptionalState());
        charReader.Utf16StringScratch = chars;
        Assert.True(charReader.Read<LuminPackDefaultOptions>());
        Assert.Equal(value, new string(charReader.ReadStringUtf16<LuminPackDefaultOptions>()));
        charReader.EnsureEndOfDocument<LuminPackDefaultOptions>();
    }

    /// <summary>Checks complete literal runs around every escape across short and vector-sized boundaries.</summary>
    /// <param name="encoding">The JSON string encoding.</param>
    /// <param name="strict">Whether the original strict grammar is selected.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, false)]
    [InlineData(LuminPackStringEncoding.UTF8, true)]
    [InlineData(LuminPackStringEncoding.UTF16, false)]
    [InlineData(LuminPackStringEncoding.UTF16, true)]
    public void LiteralRunsAroundEscapesPreserveDecodedCodeUnits(LuminPackStringEncoding encoding, bool strict)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = strict };
        foreach (int length in new[] { 0, 1, 7, 15, 16, 17, 31, 32, 33, 63, 64, 65, 256, 4096 })
        {
            string prefix = new('x', length);
            string suffix = new('\u4E2D', length);
            foreach (string escape in new[] { "\\\"", "\\\\", "\\/", "\\b", "\\f", "\\n", "\\r", "\\t", "\\u0000", "\\u4E2D", "\\uD83D\\uDE00" })
            {
                string json = "\"" + prefix + escape + suffix + "\\n" + prefix + "\"";
                using var expected = JsonDocument.Parse(json);
                byte[] bytes = (encoding == LuminPackStringEncoding.UTF8 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(json);
                byte[] guarded = Enumerable.Repeat((byte)0xA5, bytes.Length + 16).ToArray();
                bytes.CopyTo(guarded, 3);
                Assert.Equal(expected.RootElement.GetString(), TestProfileSerializer.DeserializeJson<string>(guarded.AsSpan(3, bytes.Length), option));
                Assert.Equal(bytes, guarded.AsSpan(3, bytes.Length).ToArray());
                Assert.All(guarded.AsSpan(0, 3).ToArray(), value => Assert.Equal((byte)0xA5, value));
                Assert.All(guarded.AsSpan(3 + bytes.Length).ToArray(), value => Assert.Equal((byte)0xA5, value));
            }
        }
    }

    /// <summary>Checks UTF-16 literal segments and escape stores in exact and shortened unaligned destinations.</summary>
    [Fact]
    public void Utf16EscapedRunsRespectExactAndShortDestinationWindows()
    {
        foreach (int length in new[] { 0, 1, 7, 15, 16, 17, 31, 32, 33, 64, 256, 4096 })
        {
            string prefix = new('x', length);
            string suffix = new('\u4E2D', length);
            string value = prefix + "\n\"\\\0" + suffix + "\t";
            byte[] expected = Encoding.Unicode.GetBytes("\"" + prefix + "\\n\\\"\\\\\\u0000" + suffix + "\\t\"");
            foreach (int capacity in new[] { 0, 1, 2, 3, 15, 16, 31, 32, length * 2 + 3, expected.Length - 1, expected.Length }.Where(size => size <= expected.Length).Distinct())
            {
                byte[] guarded = Enumerable.Repeat((byte)0xA5, capacity + 20).ToArray();
                Span<byte> window = guarded.AsSpan(3, capacity);
                var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState());
                bool failed = false;
                try { writer.Write<LuminPackDefaultOptions>(value); }
                catch (Exception) { failed = true; }
                Assert.Equal(capacity < expected.Length, failed);
                Assert.InRange(writer.Position, 0, capacity);
                Assert.Equal(expected.AsSpan(0, writer.Position).ToArray(), window.Slice(0, writer.Position).ToArray());
                Assert.All(guarded.AsSpan(0, 3).ToArray(), item => Assert.Equal((byte)0xA5, item));
                Assert.All(guarded.AsSpan(3 + capacity).ToArray(), item => Assert.Equal((byte)0xA5, item));
            }
        }
    }

    /// <summary>Verifies escapes controls and truncations agree across scan boundaries.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    /// <param name="strict">The strict used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, false)]
    [InlineData(LuminPackStringEncoding.UTF8, true)]
    [InlineData(LuminPackStringEncoding.UTF16, false)]
    [InlineData(LuminPackStringEncoding.UTF16, true)]
    public void EscapesControlsAndTruncationsAgreeAcrossScanBoundaries(LuminPackStringEncoding encoding, bool strict)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, ValidateJsonSyntax = strict };
        foreach (int length in new[] { 0, 1, 7, 15, 16, 17, 24, 31, 32, 63, 128 })
        {
            string prefix = new('x', length);
            foreach (string suffix in new[] { "tail", "\\\"tail", "\\ntail", "\\\\tail", "\\u4E2Dtail", "\\uD83D\\uDE00tail" })
            {
                string json = "\"" + prefix + suffix + "\"";
                using var document = JsonDocument.Parse(json);
                Assert.Equal(document.RootElement.GetString(), TestProfileSerializer.DeserializeJson<string>(json, option));
                byte[] bytes = encoding == LuminPackStringEncoding.UTF8 ? Encoding.UTF8.GetBytes(json) : Encoding.Unicode.GetBytes(json);
                for (int cut = 1; cut < bytes.Length; cut++)
                {
                    int truncatedLength = cut;
                    Assert.ThrowsAny<Exception>(() => TestProfileSerializer.DeserializeJson<string>(bytes.AsSpan(0, truncatedLength), option));
                }
            }

            for (char control = '\0'; control < 0x20; control++)
            {
                string beforeEscape = "\"" + prefix + control + "\\n\"";
                string afterEscape = "\"" + prefix + "\\n" + control + "\"";
                Assert.ThrowsAny<Exception>(() => TestProfileSerializer.DeserializeJson<string>(beforeEscape, option));
                Assert.ThrowsAny<Exception>(() => TestProfileSerializer.DeserializeJson<string>(afterEscape, option));
            }
        }
    }
}
