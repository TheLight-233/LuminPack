#if NET9_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks scalar key matching, first-occurrence semantics and failure publication.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentDictionaryScalarRefillTest
{
    /// <summary>Equal keys are matched by ordinal content across table sizes and insertion orders.</summary>
    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(257)]
    public void StringKeysMatchAcrossOrders(int count)
    {
        var source = new ConcurrentDictionary<string, string>(1, count);
        var target = new ConcurrentDictionary<string, string>(3, count * 5, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            source[Key(i)] = "value-" + i;
            target[Key(count - 1 - i)] = "value-" + (count - 1 - i);
        }
        var alias = target;
        var keys = target.Keys.ToDictionary(key => key, StringComparer.Ordinal);
        var old = target.ToDictionary(pair => pair.Key, pair => pair.Value);
        LuminPackSerializer.Deserialize<ConcurrentDictionary<string, string>, LuminPackUtf16LengthOptions>(
            LuminPackSerializer.Serialize<ConcurrentDictionary<string, string>, LuminPackUtf16LengthOptions>(source), ref target);
        Assert.Same(alias, target);
        Assert.Same(StringComparer.Ordinal, alias.Comparer);
        Assert.Equal(source.OrderBy(pair => pair.Key), alias.OrderBy(pair => pair.Key));
        if (count > 64)
        {
            foreach (var pair in alias)
            {
                Assert.Same(keys[pair.Key], pair.Key);
                Assert.Same(old[pair.Key], pair.Value);
            }
        }
    }

    /// <summary>Scalar equality includes sign bits and NaN payloads after a late difference.</summary>
    [Fact]
    public void ChangedScalarBitsSurvivePublication()
    {
        var source = new ConcurrentDictionary<string, double>();
        var target = new ConcurrentDictionary<string, double>();
        for (int i = 0; i < 129; i++)
        {
            source[Key(i)] = i == 0 ? -0d : BitConverter.Int64BitsToDouble(0x7ff8000000000000L + i);
            target[Key(i)] = i == 0 ? 0d : double.NaN;
        }
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
        foreach (var pair in source)
            Assert.Equal(BitConverter.DoubleToInt64Bits(pair.Value), BitConverter.DoubleToInt64Bits(target![pair.Key]));
    }

    /// <summary>A failed scalar read restores only complete pairs and a duplicate never overwrites the first pair.</summary>
    [Fact]
    public void BinaryFailureReplaysCompletePairs()
    {
        const int Count = 100;
        var entries = Enumerable.Range(0, Count).Select(i => KeyValuePair.Create("item-" + i.ToString("D3"), i)).ToArray();
        var target = new ConcurrentDictionary<string, int>(entries);
        var alias = target;
        byte[] wire = LuminPackSerializer.Serialize(entries);
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Same(alias, target);
        Assert.Equal(Count, alias.Count);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        Assert.Same(alias, target);
        Assert.Equal(Count - 1, alias.Count);
        Assert.False(alias.ContainsKey(entries[^1].Key));

        alias[entries[^1].Key] = -1;
        entries[^1] = KeyValuePair.Create(entries[0].Key, -7);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(entries), ref target);
        Assert.Equal(Count - 1, alias.Count);
        Assert.Equal(0, alias[entries[0].Key]);

        alias["old"] = 99;
        entries[^1] = KeyValuePair.Create<string, int>(null!, 1);
        byte[] nullKey = LuminPackSerializer.Serialize(entries);
        Assert.Throws<ArgumentNullException>(() => LuminPackSerializer.Deserialize(nullKey, ref target));
        Assert.Equal(Count - 1, alias.Count);
        Assert.False(alias.ContainsKey("old"));
        alias["old"] = 99;
        var error = Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(nullKey.AsSpan(0, nullKey.Length - 1), ref target));
        Assert.IsNotType<ArgumentNullException>(error);
        Assert.False(alias.ContainsKey("old"));
    }

    /// <summary>JSON property lookup retains later matching strings, grows the lease and preserves the target on failure.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JsonGrowthAndFailure(bool utf8)
    {
        var map = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var original = map;
        for (int i = 0; i < 90; i++)
            map[Key(i)] = "value-" + i;
        var old = map.ToDictionary(pair => pair.Key, pair => pair.Value);
        var input = Enumerable.Range(0, 90).ToDictionary(Key, i => "value-" + i);
        input[Key(0)] = "changed";
        string text = System.Text.Json.JsonSerializer.Serialize(input);
        Assert.Throws<FormatException>(() => Read(text[..^1]));
        Assert.Equal(old.OrderBy(pair => pair.Key), original.OrderBy(pair => pair.Key));
        Read(text);
        Assert.Same(original, map);
        Assert.Equal("changed", original[Key(0)]);
        for (int i = 1; i < 90; i++)
            Assert.Same(old[Key(i)], original[Key(i)]);

        var larger = Enumerable.Range(0, 321).ToDictionary(Key, i => "v" + i);
        string grown = System.Text.Json.JsonSerializer.Serialize(larger);
        Read(grown[..^1] + ",\"\":\"ignored\"}");
        Assert.Equal(larger.OrderBy(pair => pair.Key), original.OrderBy(pair => pair.Key));
        Read("{\"one\":\"first\",\"one\":\"second\"}");
        Assert.Equal(KeyValuePair.Create("one", "first"), Assert.Single(original));

        void Read(string json)
        {
            if (utf8)
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, string>, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(json), ref map);
            else
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, string>, LuminPackUtf16LengthOptions>(json, ref map);
        }
    }

    /// <summary>Exercises both sides of the ASCII scratch boundary and switches to ordinary tokens mid-object.</summary>
    /// <param name="utf8">Whether the literal names are UTF-8.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompactPropertiesReuseOrdinalSeedsAcrossAnEscapedDuplicate(bool utf8)
    {
        var map = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var alias = map;
        var keys = Enumerable.Range(0, 96).Select(i => i switch
        {
            0 => string.Empty,
            1 => new string('x', 128),
            2 => new string('x', 129),
            _ => "k" + i
        }).ToArray();
        var values = Enumerable.Range(0, keys.Length).Select(i => "V" + i).ToArray();
        for (int i = 0; i < keys.Length; i++)
            map.TryAdd(keys[i], values[i]);
        string prefix = "{" + string.Join(",", Enumerable.Range(0, 72)
            .Select(i => "\"" + keys[i] + "\":\"V" + i + "\""));
        string suffix = string.Join(",", Enumerable.Range(72, keys.Length - 72)
            .Select(i => "\"" + keys[i] + "\":\"V" + i + "\""));

        Assert.Throws<FormatException>(() => Read(prefix + ",\"k72\":\"changed\",\"k73\":\"truncated"));
        Assert.Same(alias, map);
        Assert.Equal(keys.Length, alias.Count);
        for (int i = 0; i < keys.Length; i++)
            Assert.Same(values[i], alias[keys[i]]);

        Read(prefix + ",\"\\u006b5\":\"second\",\"k72\":null, " + suffix + "}");
        Assert.Same(alias, map);
        Assert.Equal(keys.Length, alias.Count);
        Assert.Same(StringComparer.Ordinal, alias.Comparer);
        var stored = alias.Keys.ToDictionary(key => key, StringComparer.Ordinal);
        for (int i = 0; i < keys.Length; i++)
        {
            Assert.Same(keys[i], stored[keys[i]]);
            if (i == 72)
                Assert.Null(alias[keys[i]]);
            else
                Assert.Same(values[i], alias[keys[i]]);
        }

        void Read(string text)
        {
            Encoding encoding = utf8 ? Encoding.UTF8 : Encoding.Unicode;
            byte[] data = [0xFF, .. encoding.GetBytes(text), 0xFF];
            if (utf8)
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, string>, LuminPackUtf8TokenOptions>(
                    data.AsSpan(1, data.Length - 2), ref map);
            else
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, string>, LuminPackUtf16LengthOptions>(
                    data.AsSpan(1, data.Length - 2), ref map);
        }
    }

    /// <summary>Checks that compact numeric reads preserve negative zero and abandon all staged changes on error.</summary>
    /// <param name="utf8">Whether the scalar properties are encoded in UTF-8.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompactNumericPrefixPublishesOnlyAfterTheClosingBrace(bool utf8)
    {
        var target = new ConcurrentDictionary<string, double>();
        var alias = target;
        for (int i = 0; i < 80; i++)
            target["id" + i] = i;
        string prefix = "{\"id0\":-0.0," + string.Join(",", Enumerable.Range(1, 79).Select(i => $"\"id{i}\":{i}"));

        Assert.Throws<FormatException>(() => Read(prefix + ",\"id80\":1e-}"));
        Assert.Same(alias, target);
        Assert.Equal(80, alias.Count);
        Assert.Equal(0L, BitConverter.DoubleToInt64Bits(alias["id0"]));

        Read(prefix + ",\"id7\":-12.25}");
        Assert.Same(alias, target);
        Assert.Equal(80, alias.Count);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(alias["id0"]));
        Assert.Equal(7d, alias["id7"]);

        void Read(string text)
        {
            if (utf8)
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, double>, LuminPackUtf8LengthOptions>(
                    Encoding.UTF8.GetBytes(text), ref target);
            else
                LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, double>, LuminPackUtf16TokenOptions>(
                    Encoding.Unicode.GetBytes(text), ref target);
        }
    }

    private static string Key(int index) => index switch
    {
        0 => string.Empty,
        1 => new string('a', 128),
        2 => new string('b', 129),
        3 => new string('\u00e9', 300),
        4 => "line\n\"\\\u6c34\U0001f603",
        _ => "item-" + index
    };
}
#endif
