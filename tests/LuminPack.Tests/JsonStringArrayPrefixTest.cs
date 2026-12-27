#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the lookahead and publication boundaries for JSON arrays with existing string storage.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringArrayPrefixTest
{
    /// <summary>Checks a consumed prefix against the ordinary reader, including a first escape and an empty array.</summary>
    [Fact]
    public void CountCommitsOnlyTheSameLengthPrefix()
    {
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Token>(Encoding.Unicode);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<TestUtf16Length>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            string[] values = ["first", null!, "", "\u00E9\u4E2D\ud83d\ude00", "last"];
            foreach (var json in new[]
            {
                "[\"first\",null,\"\",\"\u00E9\u4E2D\ud83d\ude00\",\"last\"]",
                "[\"first\",null,\"\",\"changed\",\"last\"]", "[\"first\",null,\"\", \"\\u00E9\",\"last\"]",
                "[\"first\",null,\"\",null,null]", "[\"first\",null]", "[]", "[\"first\",null,\"\",\"x\",\"y\",\"z\"]"
            })
            {
                ReadOnlySpan<byte> bytes = encoding.GetBytes(json);
                var reader = new LuminPackJsonReader(ref bytes, null!);
                reader.TryConsumeArrayStart<TOptions>();
                int start = reader.Position;
                var expected = reader;
                int length = expected.CountArrayElements<TOptions>();
                int prefix = length == values.Length ? expected.ReadMatchingStringRun<TOptions>(values) : 0;
                Assert.Equal(length, reader.CountAndMatchStringArray<TOptions>(values, out int matched));
                Assert.Equal(prefix, matched);
                Assert.Equal(expected.Position, reader.Position);
                Assert.Equal(expected.CurrentTokenType, reader.CurrentTokenType);
                Assert.Equal(expected.GrammarState, reader.GrammarState);
                if (length != values.Length)
                    Assert.Equal(start, reader.Position);
                for (int i = matched; i < length; i++)
                {
                    Assert.True(reader.Read<TOptions>());
                    string value = null!;
                    reader.Read<TOptions>(ref value);
                }
                reader.ConsumeArrayEnd<TOptions>();
                Assert.Equal(bytes.Length, reader.Position);
                Assert.Equal(0, reader.Depth);
            }
        }
    }

    /// <summary>Preserves the original reader and private deep storage on a malformed suffix.</summary>
    [Fact]
    public void NestedLookaheadKeepsTheOwnersGrammar()
    {
        foreach (int depth in new[] { 1, 64, 192, 257 })
        foreach (bool invalid in new[] { false, true })
        {
            string prefix = new string('[', depth) + "\"first\",null,";
            string json = prefix + new string('[', 90) + "\"more\"" + new string(']', invalid ? 89 : 90) +
                (invalid ? "}" : new string(']', depth));
            ReadOnlySpan<byte> data = Encoding.UTF8.GetBytes(json);
            var reader = new LuminPackJsonReader(ref data, null!);
            for (int i = 0; i < depth; i++)
                Assert.True(reader.Read<TestStrictUtf8Length>());
            var before = reader;
            byte[]? snapshot = reader.DeepContainerKinds?.ToArray();
            int matched = 0, length = 0;
            bool failed = false;
            try
            {
                length = reader.CountAndMatchStringArray<TestStrictUtf8Length>(["first", null!, "other"], out matched);
            }
            catch (FormatException)
            {
                failed = true;
            }
            Assert.Equal(invalid, failed);
            Assert.Equal(depth, reader.Depth);
            Assert.Same(before.DeepContainerKinds, reader.DeepContainerKinds);
            Assert.Equal(snapshot, reader.DeepContainerKinds);
            if (invalid)
            {
                Assert.Equal(before.Position, reader.Position);
                Assert.Equal(before.GrammarState, reader.GrammarState);
                Assert.Equal(before.CurrentTokenType, reader.CurrentTokenType);
            }
            else
            {
                Assert.Equal(3, length);
                Assert.Equal(matched == 0 ? depth : prefix.Length - 1, reader.Position);
            }
        }
    }

    /// <summary>Checks mutable and immutable destinations through shrink, growth and two edits.</summary>
    [Fact]
    public void ArrayOwnersKeepEqualReferencesWithoutMutatingImmutableStorage()
    {
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Length>(Encoding.Unicode);
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf16TokenOptions>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            var source = Enumerable.Range(0, 35).Select(i => i % 9 == 3 ? null : "v-" + i).ToArray();
            var prior = source.ToImmutableArray();
            var original = ImmutableCollectionsMarshal.AsArray(prior);
            var changed = source.ToArray();
            changed[8] = "new";
            changed[15] = "quote-\"";
            foreach (var items in new[] { source, changed, source[..^1], [.. source, "tail"], Array.Empty<string?>() })
            {
                byte[] input = encoding.GetBytes(LuminPackSerializer.SerializeJson(items));
                var immutable = prior;
                LuminPackSerializer.DeserializeJson<ImmutableArray<string?>, TOptions>(input, ref immutable);
                Assert.Equal(items, immutable.ToArray());
                Assert.Equal(source, prior.ToArray());
                Assert.Equal(ReferenceEquals(source, items), ReferenceEquals(original, ImmutableCollectionsMarshal.AsArray(immutable)));
                for (int i = 0; i < Math.Min(items.Length, source.Length); i++)
                    if (source[i] == items[i])
                        Assert.Same(source[i], immutable[i]);
                var array = source.ToArray();
                IList<string?> view = array;
                LuminPackSerializer.DeserializeJson<IList<string?>, TOptions>(input, ref view);
                Assert.Equal(items, view);
                Assert.Equal(source.Length == items.Length, ReferenceEquals(array, view));
            }
            foreach (string bad in new[] { ",\"bad\\u00Q0\"]", ",nullx]", ",\"missing\"", ",\"next\",[1,2}" })
            {
                byte[] input = encoding.GetBytes("[\"v-0\",\"v-1\",\"v-2\",null,\"changed\"" + bad);
                var immutable = prior;
                var mutable = source.ToArray();
                var backing = mutable;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<ImmutableArray<string?>, TOptions>(input, ref immutable));
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<string?[], TOptions>(input, ref mutable));
                Assert.Same(original, ImmutableCollectionsMarshal.AsArray(immutable));
                Assert.Same(backing, mutable);
                Assert.Equal(source, mutable);
            }
        }
    }
}
#endif
