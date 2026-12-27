#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks suffix staging, duplicate replay and atomic publication for JSON string keys.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringMapRefillTest
{
    /// <summary>Checks independent object values and a reentrant read while a frozen builder owns the verified keys.</summary>
    [Fact]
    public void FreshFrozenObjectsDoNotReuseValuesOrPublishBeforeTheLastCallback()
    {
        var input = Enumerable.Range(0, 36).ToDictionary(i => "slot-" + i, i => new JsonMapRecord { Number = i });
        string json = LuminPackSerializer.SerializeJson(input);
        FrozenDictionary<string, JsonMapRecord> target = null!;
        for (int i = 0; i < 6; i++)
            LuminPackSerializer.DeserializeJson(json, ref target);
        var before = target;
        before["slot-22"].Number = -1;
        int calls = 0;
        bool nested = false;
        JsonMapRecord.OnCreate = () =>
        {
            if (nested)
                return;
            Assert.Same(before, target);
            if (++calls == 11)
            {
                nested = true;
                try
                {
                    var other = LuminPackSerializer.DeserializeJson<FrozenDictionary<string, JsonMapRecord>>(json);
                    Assert.Equal(22, other["slot-22"].Number);
                    Assert.NotSame(before, other);
                }
                finally { nested = false; }
            }
        };
        try
        {
            LuminPackSerializer.DeserializeJson(json, ref target);
            Assert.Equal(input.Count, calls);
            Assert.NotSame(before, target);
            Assert.Equal(-1, before["slot-22"].Number);
            foreach (var pair in input)
            {
                Assert.NotSame(before[pair.Key], target[pair.Key]);
                Assert.Equal(pair.Value.Number, target[pair.Key].Number);
            }
        }
        finally { JsonMapRecord.OnCreate = null; }
    }

    /// <summary>Rejects duplicates after reading their values and clears the private prefix on all exceptional exits.</summary>
    [Fact]
    public void FailedFrozenPayloadsLeaveTheOriginalResultAndTheNextLeaseIntact()
    {
        var input = Enumerable.Range(0, 73).ToDictionary(i => "field-" + i, i => new JsonMapRecord { Number = i });
        string json = LuminPackSerializer.SerializeJson(input);
        FrozenDictionary<string, JsonMapRecord> target = null!;
        for (int i = 0; i < 5; i++)
            LuminPackSerializer.DeserializeJson(json, ref target);
        var before = target;
        int calls = 0;
        JsonMapRecord.OnCreate = () => calls++;
        try
        {
            string duplicate = json[..^1] + ",\"field-4\":{\"Number\":300}}";
            Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref target));
            Assert.Equal(input.Count + 1, calls);
            Assert.Same(before, target);
            calls = 0;
            JsonMapRecord.OnCreate = () =>
            {
                if (++calls == 13)
                    throw new InvalidOperationException("Stop before inserting this object.");
            };
            Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(json, ref target));
            Assert.Equal(13, calls);
            Assert.Same(before, target);
        }
        finally { JsonMapRecord.OnCreate = null; }

        var changed = json.Replace("\"field-8\"", "\"replaced\"");
        var invalid = Encoding.UTF8.GetBytes(changed[..^1]);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<FrozenDictionary<string, JsonMapRecord>, TestStrictUtf8Length>(invalid, ref target));
        Assert.Same(before, target);
        LuminPackSerializer.DeserializeJson<FrozenDictionary<string, JsonMapRecord>, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(changed), ref target);
        Assert.Equal(input.Count, target.Count);
        Assert.Equal(8, target["replaced"].Number);
        Assert.False(target.ContainsKey("field-8"));
        Assert.Equal(18, target["field-18"].Number);
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Equal(8, target["field-8"].Number);
    }

    /// <summary>A fresh object map publishes each previous pair before invoking the next callback.</summary>
    /// <param name="replace">Whether a callback replaces the map or mutates its published storage.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FreshObjectMapRespectsEachLiveCallbackDestination(bool replace)
    {
        var source = Enumerable.Range(0, 18).ToDictionary(i => "key-" + i, i => new JsonMapRecord { Number = i });
        string json = LuminPackSerializer.SerializeJson(source).Replace("key-5", "key-\\u0035");
        for (int pass = 0; pass < 4; ++pass)
            Assert.Equal(18, LuminPackSerializer.DeserializeJson<Dictionary<string, JsonMapRecord>>(json).Count);

        Dictionary<string, JsonMapRecord> target = null!;
        int calls = 0;
        JsonMapRecord.OnCreate = () =>
        {
            Assert.NotNull(target);
            Assert.False(target.ContainsKey("key-" + calls));
            if (calls != 0)
                Assert.Equal(calls - 1, target["key-" + (calls - 1)].Number);
            if (calls == 3)
            {
                if (replace)
                    target = new Dictionary<string, JsonMapRecord>(StringComparer.OrdinalIgnoreCase);
                else
                {
                    target.Clear();
                    target.EnsureCapacity(100);
                }
            }
            ++calls;
        };
        try
        {
            LuminPackSerializer.DeserializeJson(json, ref target);
            Assert.Equal(18, calls);
            Assert.Equal(15, target.Count);
            Assert.False(target.ContainsKey("key-2"));
            Assert.Equal(5, target[replace ? "KEY-5" : "key-5"].Number);
        }
        finally { JsonMapRecord.OnCreate = null; }
    }

    /// <summary>Only completed pairs survive a thrown callback, including a prior duplicate overwrite.</summary>
    [Fact]
    public void FreshObjectMapKeepsTheCompletedPrefixOnFailure()
    {
        var source = Enumerable.Range(0, 16).ToDictionary(i => "item-" + i, i => new JsonMapRecord { Number = i });
        string json = LuminPackSerializer.SerializeJson(source).Replace("item-3", "item-1");
        Dictionary<string, JsonMapRecord> target = null!;
        var failure = new InvalidOperationException("Stop at the ninth value.");
        int calls = 0;
        JsonMapRecord.OnCreate = () =>
        {
            if (++calls == 9)
                throw failure;
        };
        try
        {
            var error = Record.Exception(() => LuminPackSerializer.DeserializeJson<Dictionary<string, JsonMapRecord>, TestStrictUtf8Length>(
                Encoding.UTF8.GetBytes(json), ref target));
            Assert.Same(failure, error);
            Assert.Equal(7, target.Count);
            Assert.Equal(3, target["item-1"].Number);
            Assert.False(target.ContainsKey("item-8"));
            Assert.Equal(7, target["item-7"].Number);
        }
        finally { JsonMapRecord.OnCreate = null; }
    }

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

    /// <summary>Repeated key orders may share immutable keys and never mutable slots or old values.</summary>
    /// <param name="count">The number of keys near capacity and index limits.</param>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(129)]
    [InlineData(4096)]
    public void FreshJsonMapsVerifyNamesAndKeepIndependentTables(int count)
    {
        var source = Enumerable.Range(0, count).ToDictionary(i => "property-" + i, i => "value-" + i);
        string json = LuminPackSerializer.SerializeJson(source);
        for (int pass = 0; pass < 4; pass++)
        {
            var first = LuminPackSerializer.DeserializeJson<Dictionary<string, string>>(json);
            var second = LuminPackSerializer.DeserializeJson<IReadOnlyDictionary<string, string>>(json);
            Assert.Equal(source.ToArray(), first.ToArray());
            first.Remove("property-0");
            first.EnsureCapacity(count * 2);
            first.Clear();
            Assert.Equal(source.ToArray(), second.ToArray());
            foreach (var entry in source)
                Assert.Equal(entry.Value, second[entry.Key]);
        }

        string changed = json.Replace("\"property-1\"", "\"changed\"").Replace("\"value-0\"", "null")
            .Replace("\"property-2\"", "\"prop\\u0065rty-2\"").Replace("\"value-3\"", "\"new\\tvalue\"");
        var copy = LuminPackSerializer.DeserializeJson<ReadOnlyDictionary<string, string>, TestStrictUtf8Length>(
            Encoding.UTF8.GetBytes(changed));
        Assert.Equal(count, copy.Count);
        Assert.Null(copy["property-0"]);
        Assert.False(copy.ContainsKey("property-1"));
        Assert.Equal("value-1", copy["changed"]);
        Assert.Equal("value-2", copy["property-2"]);
        Assert.Equal("new\tvalue", copy["property-3"]);
        Assert.Equal("value-3", source["property-3"]);
    }

    /// <summary>A new concrete map replaces duplicates and exposes only complete properties when decoding fails.</summary>
    [Fact]
    public void FreshJsonMapPublishesOnlyCompleteValues()
    {
        var source = Enumerable.Range(0, 128).ToDictionary(i => "property-" + i, i => i);
        string json = LuminPackSerializer.SerializeJson(source);
        for (int i = 0; i < 5; i++)
            Assert.Equal(source.ToArray(), LuminPackSerializer.DeserializeJson<Dictionary<string, int>>(json).ToArray());
        string broken = json.Replace("\"property-67\":67", "\"property-67\":false");
        Dictionary<string, int> target = null!;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(broken, ref target));
        Assert.Equal(source.Take(67), target);
        for (int i = 0; i < 67; i++)
            Assert.True(target.Remove("property-" + i));
        Assert.Empty(target);

        string duplicate = json[..^1] + ",\"prop\\u0065rty-0\":99}";
        var updated = LuminPackSerializer.DeserializeJson<Dictionary<string, int>>(duplicate);
        Assert.Equal(128, updated.Count);
        Assert.Equal(99, updated["property-0"]);
        Assert.Equal(source.Keys.ToArray(), updated.Keys);
        IDictionary<string, int> mutable = null!;
        IReadOnlyDictionary<string, int> readOnly = null!;
        ReadOnlyDictionary<string, int> wrapper = null!;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref mutable));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref readOnly));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref wrapper));
        Assert.Null(mutable);
        Assert.Null(readOnly);
        Assert.Null(wrapper);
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

/// <summary>Observes the map at the ordinary JSON construction boundary.</summary>
[LuminPackable]
public sealed class JsonMapRecord
{
    public int Number;
    public static Action? OnCreate;

    /// <summary>Allows a test to mutate the live dictionary while an item is being constructed.</summary>
    public JsonMapRecord() => OnCreate?.Invoke();
}
#endif
