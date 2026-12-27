using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies that a trusted reader cannot signal clean end of input inside an array or object.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonContainerEndTest
{
#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks compact records and ordinary fallback against unaligned input and the enclosing array state.</summary>
    /// <param name="depth">The number of open arrays before counting.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(62)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(193)]
    public void ObjectRunsResumeAfterTheLastCompleteElement(int depth)
    {
        Check<TestStrictUtf8Token>(Encoding.UTF8);
        Check<TestStrictUtf16Length>(Encoding.Unicode);
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackFixedOptions<LuminPackUtf16TokenOptions>>(Encoding.Unicode);

        void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            const string record = "{\"Name\":\"x,}\\\"\",\"Number\":-2.75e+6,\"Ok\":true,\"Value\":null,\"Ids\":[7,8,9]}";
            const string plain = "{\"Id\":5,\"Name\":\"\u4e2d},{\u017d\",\"Values\":[1,-2,3]}";
            string deepRecord = string.Concat(Enumerable.Repeat("{\"c\":", 64)) + "[1,2]" + new string('}', 64);
            foreach (string item in new[] { "{}", "null", record, plain, "{\"a\":false}", "{\"x\":[]}", "{\"x\":[0,1, -1 ]}",
                "{\"x\":{\"y\":{\"z\":[2,3]},\"a\":null},\"t\":{}}", deepRecord,
                "{\"x\":[[1,2],null]}", "{\"x\":{\"y\":0}}", "[true, 0]", "  45", " \"\\u0065\"" })
            {
                string document = new string('[', depth) + plain + "," + item + "," + record + ",{}" + new string(']', depth);
                byte[] bytes = [0xFF, .. encoding.GetBytes(document), 0xFF];
                ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
                var reader = new LuminPackJsonReader(ref input, null);
                for (int i = 0; i < depth; i++)
                    Assert.True(reader.Read<TOptions>());
                int position = reader.Position;
                byte grammar = reader.GrammarState;
                ulong kinds = reader.ObjectContainerBits;
                byte[]? deep = reader.DeepContainerKinds?.ToArray();
                Assert.Equal(4, reader.CountArrayElements<TOptions>());
                Assert.Equal(4, reader.CountArrayElements<TOptions>());
                Assert.Equal(position, reader.Position);
                Assert.Equal(depth, reader.Depth);
                Assert.Equal(grammar, reader.GrammarState);
                Assert.Equal(kinds, reader.ObjectContainerBits);
                Assert.Equal(deep, reader.DeepContainerKinds);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
                reader.Skip<TOptions>();
                while (reader.Read<TOptions>()) { }
                Assert.Equal(0, reader.Depth);
                Assert.Equal(input.Length, reader.Position);
            }
        }
    }

    /// <summary>Strict lookahead must reject a bad suffix before any original element is reused.</summary>
    [Fact]
    public void MalformedRecordSuffixLeavesTheOriginalArrayUntouched()
    {
        const string first = "[{\"Id\":8,\"Text\":\"new\",\"Values\":[1,2,3]},";
        foreach (string tail in new[] { "{", "{\"Id\":}", "{\"Id\":01}", "{\"Id\":1.}", "{\"Id\":1e-}", "{\"Id\":null,}",
            "{\"Text\":\"x\\q\"}", "{\"Text\":\"a\nb\"}", "{\"Text\":\"unterminated}", "{\"x\":truee}", "{\"x\":nul}",
            "{\"x\":{\"a\":0,}}", "{\"x\":{\"y\":{\"z\":7}}", "{\"a\":{}{\"k\":true}}", "{\"a\":{\"b\":0}{}}",
            "{\"x\":[3,]}", "{\"x\":[-]}", "{\"x\":[1 2]}", "{\"x\":[2,3}", "{\"x\":false]", "null,", "{},", "{},null," })
        {
            string document = first + tail + "]";
            Check<TestStrictUtf8Length>(Encoding.UTF8.GetBytes(document));
            Check<TestStrictUtf16Token>(Encoding.Unicode.GetBytes(document));
        }

        static void Check<TOptions>(byte[] document) where TOptions : struct, ILuminPackOptions
        {
            var item = new JsonOrderedStagedModel { Id = 17, Text = "original", Values = new List<int> { 33 } };
            var firstList = item.Values;
            var values = new[] { item, new JsonOrderedStagedModel() };
            var initial = values;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonOrderedStagedModel[], TOptions>(document, ref values));
            Assert.Same(initial, values);
            Assert.Same(item, values[0]);
            Assert.Equal(17, item.Id);
            Assert.Equal("original", item.Text);
            Assert.Same(firstList, item.Values);
            Assert.Equal(33, Assert.Single(item.Values));
        }
    }
#endif

    /// <summary>Checks the first token, a complete item, a trailing separator and an invalid token.</summary>
    /// <param name="text">The malformed array.</param>
    [Theory]
    [InlineData("[")]
    [InlineData("[11,22,33,44,55,66,77,88,99,")]
    [InlineData("[11,22,33,44,55,66,77,88,99,1")]
    [InlineData("[1,2,3, \t\r\n ")]
    [InlineData("[1,2,@")]
    [InlineData("[1,2}")]
    [InlineData("[11,22,33,44,55,66,77,88,99,1}")]
    public void IncompleteArrayCannotPublishAResult(string text)
    {
        var original = ImmutableArray.Create(100, 200);
        var immutable = original;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(text, ref immutable));
        Assert.Equal(original, immutable);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<int[]>(text));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<int>>(text));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<Queue<int>>(text));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ConcurrentBag<int>>(text));
        var bytes = Encoding.UTF8.GetBytes(text);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ImmutableArray<int>, LuminPackUtf8LengthOptions>(bytes, ref immutable));
        Assert.Equal(original, immutable);

        var originalSet = ImmutableSortedSet.Create(100, 200);
        var set = originalSet;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ImmutableSortedSet<int>, LuminPackUtf8LengthOptions>(bytes, ref set));
        Assert.Same(originalSet, set);
    }

    /// <summary>Ends immediately before or in the final UTF-16 closing bracket.</summary>
    [Fact]
    public void TerminalHalfCharacterLeavesTheExistingImmutableArray()
    {
        var original = ImmutableArray.Create(100, 200);
        var immutable = original;
        byte[] input = Encoding.Unicode.GetBytes("[1,2,3,4,5,6,7,8,9,10,11,12,13]");
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ImmutableArray<int>, LuminPackUtf16LengthOptions>(input.AsSpan(0, input.Length - 1), ref immutable));
        Assert.Equal(original, immutable);
        Assert.Equal(input.Length, LuminPackSerializer.DeserializeJson<ImmutableArray<int>, LuminPackUtf16LengthOptions>(input, ref immutable));
        Assert.Equal(Enumerable.Range(1, 13), immutable);
    }

    /// <summary>Checks matching delimiters across inline bitsets and private deep lookahead storage.</summary>
    /// <param name="depth">Number of enclosing arrays.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(192)]
    [InlineData(257)]
    [InlineData(513)]
    public unsafe void TrustedLookaheadKeepsTheOriginalStack(int depth)
    {
        string prefix = new string('[', depth);
        string suffix = new string(']', depth);
        foreach (bool malformed in new[] { false, true })
        {
            string text = prefix + "{\"first\":[{},[17]]" + (malformed ? "]" : "}") + suffix;
            var data = Encoding.UTF8.GetBytes(text);
            fixed (byte* pin = data)
            {
                ReadOnlySpan<byte> input = data;
                var reader = new LuminPackJsonReader(ref input, null);
                for (int i = 0; i < depth; i++)
                    Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
                int position = reader.Position;
                ulong inline = reader.ObjectContainerBits;
                var deep = reader.DeepContainerKinds?.ToArray();
                int count = -1;
                bool failed = false;
                try { count = reader.CountArrayElements<LuminPackUtf8LengthOptions>(); }
                catch (FormatException) { failed = true; }
                Assert.Equal(malformed, failed);
                Assert.Equal(inline, reader.ObjectContainerBits);
                Assert.Equal(deep, reader.DeepContainerKinds);
                Assert.Equal(depth, reader.Depth);
                Assert.Equal(position, reader.Position);
                if (malformed)
                    continue;
                Assert.Equal(1, count);
                if (depth >= 192)
                {
                    for (int i = 0; i < 8; i++)
                        reader.CountArrayElements<LuminPackUtf8LengthOptions>();
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    int repeated = reader.CountArrayElements<LuminPackUtf8LengthOptions>();
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    Assert.Equal(1, repeated);
                    Assert.Equal(0, allocated);
                }
                reader.Skip<LuminPackUtf8LengthOptions>();
                while (reader.Read<LuminPackUtf8LengthOptions>()) { }
                Assert.Equal(0, reader.Depth);
                Assert.Equal(input.Length, reader.Position);
            }
        }
    }
}
