using Strict8 = global::LuminPack.Option.LuminPackOptions<global::LuminPack.Option.LuminPackUtf8LengthStrings, global::LuminPack.Option.LuminPackGeneralFormat, global::LuminPack.Option.LuminPackDefaultDepth, global::LuminPack.Option.LuminPackStrictJson>;
using Strict16 = global::LuminPack.Option.LuminPackOptions<global::LuminPack.Option.LuminPackUtf16LengthStrings, global::LuminPack.Option.LuminPackGeneralFormat, global::LuminPack.Option.LuminPackDefaultDepth, global::LuminPack.Option.LuminPackStrictJson>;
using System.Buffers;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
namespace LuminPackUnitTest;

/// <summary>Checks private deep lookahead rentals preserve the original reader state.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDeepLookaheadTest
{
    /// <summary>Checks warmed deep scans and exceptional cleanup at different original/temporary capacities.</summary>
    /// <param name="utf16">Whether the complete input contains UTF-16 code units.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeepLookaheadKeepsStateAndReturnsItsPrivateStorage(bool utf16)
    {
        foreach (var pair in new[] { (1, 80), (70, 0), (70, 250), (260, 32) })
        foreach (bool malformed in new[] { false, true })
        {
            string text = new string('[', pair.Item1) + "[" + new string('[', pair.Item2) + "1" +
                new string(']', pair.Item2) + (pair.Item2 == 0 ? ",2" : "") +
                (malformed ? "" : "]" + new string(']', pair.Item1));
            byte[] bytes = (utf16 ? Encoding.Unicode : Encoding.UTF8).GetBytes(text);
            using (bytes.AsMemory().Pin())
            {
                ReadOnlySpan<byte> input = bytes;
                var reader = new LuminPackJsonReader(ref input, null!);
                for (int i = 0; i <= pair.Item1; i++)
                    if (utf16) reader.Read<Strict16>(); else reader.Read<Strict8>();
                int position = reader.Position, depth = reader.Depth;
                byte grammar = reader.GrammarState;
                var token = reader.CurrentTokenType;
                ulong kinds = reader.ObjectContainerBits;
                byte[]? original = reader.DeepContainerKinds;
                byte[]? snapshot = original?.ToArray();
                long best = long.MaxValue;
                for (int iteration = 0; iteration < 24; iteration++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    bool failed = false;
                    int count = -1;
                    try { count = utf16 ? reader.CountArrayElements<Strict16>() : reader.CountArrayElements<Strict8>(); }
                    catch (Exception) { failed = true; }
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    Assert.Equal(malformed, failed);
                    if (!malformed) Assert.Equal(pair.Item2 == 0 ? 2 : 1, count);
                    Assert.Equal(position, reader.Position); Assert.Equal(depth, reader.Depth);
                    Assert.Equal(grammar, reader.GrammarState); Assert.Equal(token, reader.CurrentTokenType);
                    Assert.Equal(kinds, reader.ObjectContainerBits);
                    Assert.Same(original, reader.DeepContainerKinds);
                    if (snapshot is not null) Assert.Equal(snapshot, reader.DeepContainerKinds);
                    if (iteration >= 4) best = Math.Min(best, allocated);
                }
                if (!malformed) Assert.Equal(0, best);
            }
        }
    }
    /// <summary>Checks number-token grammar and cursor preservation when counting the current array.</summary>
    [Fact]
    public void NumberLookaheadValidatesCompleteTokens()
    {
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<Strict8>(Encoding.UTF8);
        Check<Strict16>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            CheckCount<TOptions>(encoding, "[0,-0,9999999999999999999999999999,1.25,1e+4,[12],{\"number\":-42}]", 7);
            CheckCount<TOptions>(encoding, "[]true", 0);
            CheckCount<TOptions>(encoding, "[1 , -5,\t17 ,\r\n0]true", 4);
            CheckCount<TOptions>(encoding, "[1, 2,\"x\", [3], null, 4]true", 6);
            CheckCount<TOptions>(encoding, "[1, 2,3e+]", null);
            CheckCount<TOptions>(encoding, "[1, 2, [3],", null);
            // The trusted grammar treats adjacent numbers after a leading zero as separate tokens.
            int? leadingZeroCount = default(TOptions).TracksJsonGrammar() ? null : 4;
            CheckCount<TOptions>(encoding, "[1,01,2]", leadingZeroCount);
            CheckCount<TOptions>(encoding, "[1,-01,2]", leadingZeroCount);
            foreach (string number in new[] { "-", "1x", "0.", "1e+", "12\uFF11" })
                CheckCount<TOptions>(encoding, "[1," + number + ",2]", null);
            CheckCount<TOptions>(encoding, "[1,234", null);
        }

        static void CheckCount<TOptions>(Encoding encoding, string text, int? expected) where TOptions : struct, ILuminPackOptions
        {
            ReadOnlySpan<byte> bytes = encoding.GetBytes(text);
            var reader = new LuminPackJsonReader(ref bytes, null!);
            Assert.True(reader.Read<TOptions>());
            int originalPosition = reader.Position;
            int? count = null;
            try { count = reader.CountArrayElements<TOptions>(); }
            catch (FormatException) { }
            Assert.Equal(expected, count);
            Assert.Equal(originalPosition, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }

    /// <summary>Checks compact property scanning and the point where the ordinary tokenizer takes over.</summary>
    [Fact]
    public void StrictPropertyLookaheadKeepsGrammarAcrossScalarAndNestedValues()
    {
        const string prefix = "[{\"a\":true,\"b\":false,\"c\":null,\"d\":\"\\u0041\",\"e\":-120,\"f\":1.25e+4,";
        foreach (string rest in new[] { "\"x\":0}", " \"x\" : [true, null, {}] }", "\"x\":{\"nested\":\"\\n\"}}", "\"x\": \"ok\" }" })
        {
            string value = prefix + rest + ",false,null,42,\"x\"]";
            Check<Strict8>(Encoding.UTF8.GetBytes(value), 5);
            Check<Strict16>(Encoding.Unicode.GetBytes(value), 5);
        }
        foreach (string rest in new[] { "}", "false:0}", "1:0}", "\"x\"1}", "\"x\":}", "\"x\":01}", "\"x\":truefalse}",
            "\"x\":false0}", "\"x\":nullx}", "\"x\":tru}", "\"x\":faLse}", "\"x\":nulp}", "\"x\":0 \"y\":1}",
            "\"x\":0,}", "\"x\":0]", "\"x\":0},", "\"x\":0},,true", "\"x\":\"a\u0001\"}", "\"x\":\"\\z\"}" })
        {
            Check<Strict8>(Encoding.UTF8.GetBytes(prefix + rest + "]"), null);
            Check<Strict16>(Encoding.Unicode.GetBytes(prefix + rest + "]"), null);
        }
        byte[] bytes = Encoding.Unicode.GetBytes(prefix + "\"x\":false}]");
        for (int length = 2; length < bytes.Length; length++)
            Check<Strict16>(bytes[..length], null);
        foreach (string token in new[] { "true", "false", "null" })
        {
            for (int i = 0; i < token.Length; i++)
            {
                string bad = token[..i] + (char)(token[i] + 256) + token[(i + 1)..];
                Check<Strict16>(Encoding.Unicode.GetBytes(prefix + "\"x\":" + bad + "}]"), null);
            }
        }

        static void Check<TOptions>(byte[] input, int? expected) where TOptions : struct, ILuminPackOptions
        {
            ReadOnlySpan<byte> data = input;
            var reader = new LuminPackJsonReader(ref data, null!);
            Assert.True(reader.Read<TOptions>());
            int start = reader.Position;
            byte grammar = reader.GrammarState;
            int? count = null;
            try { count = reader.CountArrayElements<TOptions>(); }
            catch (FormatException) { }
            Assert.Equal(expected, count);
            Assert.Equal(start, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }

    /// <summary>Checks UTF-16 lookahead with quotes and invalid characters at the vector boundary.</summary>
    [Fact]
    public void Utf16StringLookaheadValidatesThePrefixBeforeAQuote()
    {
        for (int length = 0; length <= 8; length++)
        {
            string prefix = new string('a', length);
            Check("[\"" + prefix + "\",\"following\"]", 2);
            Check("[\"" + prefix + "\\\"b\",\"following\"]", 2);
            Check("[\"" + prefix + "\\q\",\"following\"]", null);
            Check("[\"" + prefix + "\u001f\",\"following\"]", null);
        }
        Check("[\"a\"]", 1);
        Check("[\"unterminated", null);

        static void Check(string text, int? expected)
        {
            ReadOnlySpan<byte> input = Encoding.Unicode.GetBytes(text);
            var reader = new LuminPackJsonReader(ref input, null!);
            Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
            int position = reader.Position;
            int? count = null;
            try { count = reader.CountArrayElements<LuminPackUtf16LengthOptions>(); }
            catch (FormatException) { }
            Assert.Equal(expected, count);
            Assert.Equal(position, reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }

    /// <summary>Checks ordinary deep grammar state stays inline through the supported depth window.</summary>
    /// <param name="depth">The nesting depth to exercise.</param>
    /// <param name="utf16">Whether the complete input contains UTF-16 code units.</param>
    [Theory]
    [InlineData(65, false)]
    [InlineData(128, false)]
    [InlineData(192, false)]
    [InlineData(193, false)]
    [InlineData(65, true)]
    [InlineData(128, true)]
    [InlineData(192, true)]
    [InlineData(193, true)]
    public void OrdinaryDeepStateAvoidsAllocationThroughInlineDepth(int depth, bool utf16)
    {
        string text = new string('[', depth) + "1" + new string(']', depth);
        byte[] bytes = (utf16 ? Encoding.Unicode : Encoding.UTF8).GetBytes(text);
        using (bytes.AsMemory().Pin())
        {
            ReadOnlySpan<byte> input = bytes;
            long best = long.MaxValue;
            for (int iteration = 0; iteration < 24; iteration++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var reader = new LuminPackJsonReader(ref input, null!);
                for (int index = 0; index <= depth; index++)
                    if (utf16) reader.Read<Strict16>(); else reader.Read<Strict8>();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (iteration >= 4) best = Math.Min(best, allocated);
            }
            if (depth <= 192) Assert.Equal(0, best);
        }
    }

}
