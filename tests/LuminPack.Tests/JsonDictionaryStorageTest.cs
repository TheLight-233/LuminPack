#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Validates nonconsuming estimates and checked JSON dictionary publication.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDictionaryStorageTest
{
    /// <summary>Object capacity remains a bounded estimate independent of the eventual parse.</summary>
    /// <param name="utf16">Whether the source uses UTF-16.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapacityDoesNotReadOrValidateProperties(bool utf16)
    {
        foreach (int count in new[] { 0, 1, 3, 4, 7, 8, 15, 16, 31, 64, 199, 4096, 4097 })
        {
            string json = "{" + string.Join(",", Enumerable.Range(0, count).Select(i => $"\"key{i}\":{i}")) + "}";
            Assert.Equal(count >= 4 && json.Length - 2 >= 64 ? Math.Min(count, 4096) : 0, Hint(json, utf16));
            Assert.Equal(0, Hint(json.Substring(0, json.Length - 1), utf16));
        }
        foreach (int count in new[] { 3, 4, 5 })
        {
            string json = "{" + string.Join(",", Enumerable.Range(0, count).Select(i => $"\"long-property-name-{i}\":{i}")) + "}";
            Assert.Equal(count < 4 ? 0 : count, Hint(json, utf16));
        }
        Assert.Equal(0, Hint("{\"k\":\"" + new string(':', 4095) + "\"}", utf16));
        Assert.Equal(0, Hint("{\"k\":\"" + new string('x', 131072) + "\"}", utf16));
        foreach (int count in new[] { 511, 512, 2047, 2048, 4096 })
        {
            string properties = string.Join(",", Enumerable.Range(0, count).Select(i => $"\"key-{i}\":{i}"));
            string padded = "{" + properties + new string(' ', 131072) + "}";
            Assert.Equal(count < 512 ? 0 : Math.Min(4096, count * 2), Hint(padded, utf16));
        }
        Assert.Equal(0, Hint("[{\"a\":0}]", utf16));
        var source = Enumerable.Range(0, 256).ToDictionary(i => $"key:{i},", i => i == 48 ? "}" : $"\\\"π:{i},");
        string text = LuminPackSerializer.SerializeJson(source);
        var map = utf16 ? LuminPackSerializer.DeserializeJson<Dictionary<string, string>>(text) :
            LuminPackSerializer.DeserializeJson<Dictionary<string, string>, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(text));
        Assert.Equal(source.ToArray(), map.ToArray());
        var strict = utf16 ? LuminPackSerializer.DeserializeJson<Dictionary<string, string>, TestStrictUtf16Length>(text) :
            LuminPackSerializer.DeserializeJson<Dictionary<string, string>, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(text));
        Assert.Equal(source.ToArray(), strict.ToArray());
        var wrapper = LuminPackSerializer.DeserializeJson<ReadOnlyDictionary<string, string>>(text);
        Assert.Equal(source.ToArray(), wrapper.ToArray());
        var list = LuminPackSerializer.DeserializeJson<SortedList<string, string>>(text);
        Assert.Equal(new SortedList<string, string>(source).ToArray(), list.ToArray());
    }

    /// <summary>Regular and interface views preserve old values by key when entries move or the input has holes.</summary>
    [Fact]
    public void MovedKeysLookupTheirOriginalValues()
    {
        var destination = Enumerable.Range(0, 256).ToDictionary(i => "k" + i, i => "v" + i, StringComparer.Ordinal);
        var prior = destination.Values.ToArray();
        var alias = destination;
        using var iterator = alias.GetEnumerator();
        Assert.True(iterator.MoveNext());
        var json = LuminPackSerializer.SerializeJson(destination);
        LuminPackSerializer.DeserializeJson(json, ref destination);
        Assert.Same(alias, destination);
        Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
        Assert.Same(prior[7], destination["k7"]);
        Assert.True(destination.Remove("k72"));
        var reversed = destination.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);
        IDictionary<string, string> mutable = destination;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(reversed), ref mutable);
        Assert.Same(alias, mutable);
        Assert.Equal(reversed.ToArray(), destination.ToArray());
        Assert.Same(prior[7], destination["k7"]);
        IReadOnlyDictionary<string, string> view = destination;
        LuminPackSerializer.DeserializeJson("[[\"k7\",\"v7\"],[\"k1\",\"new\"],[\"k1\",\"last\"]]", ref view);
        Assert.Same(alias, view);
        Assert.Same(prior[7], view["k7"]);
        Assert.Equal("last", view["k1"]);
        Assert.Equal(2, view.Count);
    }

    /// <summary>Changed scalar values invalidate old iterators only after the entire JSON dictionary has been read.</summary>
    [Fact]
    public void ChangedValuesRespectTheCommitBoundary()
    {
        var destination = Enumerable.Range(0, 129).ToDictionary(i => "k" + i);
        var expected = destination.ToDictionary(pair => pair.Key, pair => -pair.Value);
        var previous = destination.ToArray();
        var json = LuminPackSerializer.SerializeJson(expected);
        using var iterator = destination.GetEnumerator();
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(json.Substring(0, json.Length - 1), ref destination));
        Assert.Equal(previous, destination.ToArray());
        Assert.True(iterator.MoveNext());
        LuminPackSerializer.DeserializeJson(json, ref destination);
        Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
        Assert.Equal(expected.ToArray(), destination.ToArray());
        var custom = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["A"] = 7, ["B"] = 8 };
        LuminPackSerializer.DeserializeJson("{\"a\":1,\"A\":2}", ref custom);
        Assert.Equal(2, Assert.Single(custom).Value);
        Assert.Same(StringComparer.OrdinalIgnoreCase, custom.Comparer);
        LuminPackSerializer.DeserializeJson("{\"a\":3,\"a\":5}", ref destination);
        Assert.Equal(5, Assert.Single(destination).Value);
    }

    /// <summary>Checks both compact encodings at vector boundaries, with whitespace and mixed value types.</summary>
    [Fact]
    public void CompactPropertiesKeepTheSelectedFormatterAndGrammar()
    {
        for (int length = 0; length <= 33; length++)
        {
            string key = new string('a', length) + "\u4E2D";
            string text = "{\r\n  \"" + key + "\": [1,2],\t\"\":null,\n\"tail\":[3],\"t\\u0061il\":[4]}";
            byte[] wide = Encoding.Unicode.GetBytes(text);
            byte[] narrow = Encoding.UTF8.GetBytes(text);
            Check(LuminPackSerializer.DeserializeJson<Dictionary<string, int[]>, LuminPackUtf16LengthOptions>(wide));
            Check(LuminPackSerializer.DeserializeJson<Dictionary<string, int[]>, LuminPackUtf8LengthOptions>(narrow));
            Check(LuminPackSerializer.DeserializeJson<Dictionary<string, int[]>, TestStrictUtf16Length>(wide));
            Check(LuminPackSerializer.DeserializeJson<Dictionary<string, int[]>, TestStrictUtf8Length>(narrow));

            void Check(Dictionary<string, int[]> actual)
            {
                Assert.Equal(new[] { key, "", "tail" }, actual.Keys);
                Assert.Equal(new[] { 1, 2 }, actual[key]);
                Assert.Null(actual[""]);
                Assert.Equal(4, Assert.Single(actual["tail"]));
            }
        }
    }

    /// <summary>A partial property must leave the grammar, token and cursor unmodified for ordinary tokenization.</summary>
    [Fact]
    public void CompactPropertyFailuresLeaveTheInputUntouched()
    {
        foreach (string suffix in new[] { "", "\"", "\":", "\" :1}", "\"!1}", "\\n\":1}", "\u0001\":1}" })
        for (int length = 0; length <= 33; length++)
        {
            string json = "{\n  \"" + new string('a', length) + suffix;
            var narrow = Encoding.UTF8.GetBytes(json);
            var wide = Encoding.Unicode.GetBytes(json);
            Miss<LuminPackUtf8LengthOptions>(narrow);
            Miss<LuminPackUtf16LengthOptions>(wide);
            Miss<TestStrictUtf16Length>(wide);
            Miss<TestStrictUtf16Length>(wide.AsSpan(0, wide.Length - 1));
        }

        static void Miss<TOptions>(ReadOnlySpan<byte> input) where TOptions : struct, ILuminPackOptions
        {
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<TOptions>();
            int position = reader.Position;
            byte grammar = reader.GrammarState;
            var token = reader.CurrentTokenType;
            Assert.False(reader.TryReadCompactProperty<TOptions>(out _));
            Assert.Equal(position, reader.Position);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(token, reader.CurrentTokenType);
        }
    }

    /// <summary>Returns an estimate while checking the caller's reader state.</summary>
    /// <param name="json">The bounded document or prefix.</param>
    /// <param name="utf16">Whether to read UTF-16 input.</param>
    /// <returns>The initial capacity hint.</returns>
    private static unsafe int Hint(string json, bool utf16)
    {
        var bytes = (utf16 ? Encoding.Unicode : Encoding.UTF8).GetBytes(json);
        fixed (byte* pin = bytes)
        {
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackJsonReader(ref input, null!);
            if (utf16)
                reader.Read<LuminPackUtf16LengthOptions>();
            else
                reader.Read<LuminPackUtf8LengthOptions>();
            int position = reader.Position;
            int depth = reader.Depth;
            var token = reader.CurrentTokenType;
            int count = utf16 ? reader.GetObjectCapacityHint<LuminPackUtf16LengthOptions>(0) :
                reader.GetObjectCapacityHint<LuminPackUtf8LengthOptions>(0);
            Assert.Equal(position, reader.Position);
            Assert.Equal(depth, reader.Depth);
            Assert.Equal(token, reader.CurrentTokenType);
            var strict = new LuminPackJsonReader(ref input, null!);
            if (utf16)
                strict.Read<TestStrictUtf16Length>();
            else
                strict.Read<TestStrictUtf8Length>();
            byte state = strict.GrammarState;
            Assert.Equal(count, utf16 ? strict.GetObjectCapacityHint<TestStrictUtf16Length>(0) :
                strict.GetObjectCapacityHint<TestStrictUtf8Length>(0));
            Assert.Equal(0, utf16 ? strict.GetObjectCapacityHint<TestStrictUtf16Length>(int.MaxValue) :
                strict.GetObjectCapacityHint<TestStrictUtf8Length>(int.MaxValue));
            Assert.Equal(state, strict.GrammarState);
            Assert.Equal(position, strict.Position);
            Assert.Equal(depth, strict.Depth);
            Assert.Equal(token, strict.CurrentTokenType);
            return count;
        }
    }
}
#endif
