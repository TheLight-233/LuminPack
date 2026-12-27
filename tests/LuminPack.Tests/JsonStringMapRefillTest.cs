#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks suffix staging, duplicate replay and atomic publication for JSON string keys.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringMapRefillTest
{
    /// <summary>In-place replacement must preserve equal string references and the original dictionary.</summary>
    /// <param name="ordinal">Whether to supply the ordinal framework comparer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedKeysRetainValueSeedsAndRepairBuckets(bool ordinal)
    {
        var map = new Dictionary<string, string>(ordinal ? StringComparer.Ordinal : null);
        for (int i = 0; i < 128; i++)
            map.Add("key-" + i, "value-" + i);
        var prior = map.ToArray();
        var alias = map;
        var changed = prior.ToArray();
        (changed[9], changed[98]) = (changed[98], changed[9]);
        changed[33] = new("different", null!);
        changed[81] = new(prior[81].Key, "changed");
        string json = LuminPackSerializer.SerializeJson(changed.ToDictionary(p => p.Key, p => p.Value))
            .Replace("key-7", "k\\u0065y-7");
        using var before = map.GetEnumerator();
        IReadOnlyDictionary<string, string> target = map;
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Same(alias, target);
        Assert.Throws<InvalidOperationException>(() => before.MoveNext());
        Assert.Equal(changed, map.ToArray());
        Assert.Same(prior[9].Value, map[prior[9].Key]);
        Assert.Same(prior[98].Value, map[prior[98].Key]);
        Assert.Same(prior[70].Key, map.Keys.ElementAt(70));
        Assert.Same(prior[70].Value, map[prior[70].Key]);
        Assert.True(map.Remove("different"));
        Assert.True(map.TryAdd("reused-hole", "one"));
        var snapshot = map.ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(map), ref map);
        Assert.Equal(snapshot, map.ToArray());
        foreach (var pair in snapshot)
            Assert.True(map.Remove(pair.Key));
        Assert.Empty(map);
    }

    /// <summary>Repeated keys, growth and shorter prefixes retain indexer semantics for interface refills.</summary>
    [Fact]
    public void DuplicatesAndGrowthContinueAtTheFirstUnlinkedPair()
    {
        var original = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
        IDictionary<string, int> map = original;
        string tail = string.Join(",", Enumerable.Range(0, 513).Select(i => $"\"k{i}\":{i}"));
        string json = "{\"a\":1,\"b\":2,\"a\":4,\"d\":5,\"b\":6," + tail + ",\"k0\":-1}";
        LuminPackSerializer.DeserializeJson<IDictionary<string, int>, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(json), ref map);
        Assert.Same(original, map);
        Assert.Equal(516, map.Count);
        Assert.Equal(new[] { "a", "b", "d", "k0" }, map.Keys.Take(4));
        Assert.Equal(4, map["a"]);
        Assert.Equal(6, map["b"]);
        Assert.Equal(-1, map["k0"]);
        for (int i = 1; i < 513; i++)
            Assert.Equal(i, map["k" + i]);

        using var prior = original.GetEnumerator();
        LuminPackSerializer.DeserializeJson("{\"a\":4,\"b\":6}", ref map);
        Assert.Throws<InvalidOperationException>(() => prior.MoveNext());
        Assert.Equal(new[] { "a", "b" }, map.Keys);
        Assert.True(map.Remove("a"));
        Assert.True(map.TryAdd("d", -1));
        Assert.Equal(6, map["b"]);
    }

    /// <summary>Truncation after a changed prefix and after growth must leave all original slots intact.</summary>
    [Fact]
    public void FailedSuffixPreservesSlotsAndEnumerator()
    {
        var map = Enumerable.Range(0, 16).ToDictionary(i => "key-" + i, i => i);
        var before = map.ToArray();
        var prior = map.GetEnumerator();
        string tail = string.Join(",", Enumerable.Range(0, 75).Select(i => $"\"item-{i}\":{i}"));
        string json = "{\"key-0\":0,\"key-1\":100,\"new\":-1," + tail + ",\"last\": ";
        var error = Assert.Throws<FormatException>(() =>
            LuminPackSerializer.DeserializeJson<Dictionary<string, int>, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(json), ref map));
        Assert.Equal("Unexpected end of JSON input after ':'", error.Message);
        Assert.Equal(before, map.ToArray());
        Assert.True(prior.MoveNext());
        Assert.Same(before[0].Key, prior.Current.Key);
        LuminPackSerializer.DeserializeJson(json + "2}", ref map);
        Assert.Equal(79, map.Count);
        Assert.Equal(100, map["key-1"]);
        Assert.Equal(2, map["last"]);
    }

    /// <summary>Floating-point values must retain the complete sign bit on otherwise equal reads.</summary>
    [Fact]
    public void StableKeysPreserveNegativeZero()
    {
        var singles = new Dictionary<string, float> { ["s"] = 0f };
        var doubles = new Dictionary<string, double> { ["d"] = 0d };
        LuminPackSerializer.DeserializeJson("{\"s\":-0.0}", ref singles);
        LuminPackSerializer.DeserializeJson<Dictionary<string, double>, LuminPackUtf8LengthOptions>("{\"d\":-0.0}"u8, ref doubles);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(singles["s"]));
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(doubles["d"]));
    }
}
#endif
