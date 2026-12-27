#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Frozen;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks frozen construction order and late publication across repeated and changing input.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FrozenOrderReuseTest
{
    /// <summary>Verifies each JSON set against a recognized result and checks the shared position budget.</summary>
    /// <param name="leftCount">The first input length.</param>
    /// <param name="rightCount">The second input length.</param>
    /// <param name="fits">Whether both weak results can share the retained positions.</param>
    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(7, 8, true)]
    [InlineData(2048, 2048, true)]
    [InlineData(2048, 2049, false)]
    [InlineData(2049, 2049, false)]
    public void JsonSetsShareOnlyTheBoundedPositionBudget(int leftCount, int rightCount, bool fits)
    {
        var a = Enumerable.Range(0, leftCount).Select(i => i == 2 ? null : "left-" + i).ToArray();
        var b = Enumerable.Range(0, rightCount).Select(i => i == 3 ? null : "right-" + i).ToArray();
        string first = LuminPackSerializer.SerializeJson(a);
        string second = LuminPackSerializer.SerializeJson(b);
        FrozenSet<string?> target = null!;
        for (int i = 0; i < 3; i++)
        {
            Read(first);
            Read(second);
        }
        var left = Read(first);
        var right = Read(second);
        Assert.Equal(fits, ReferenceEquals(left, Read(first)));
        Assert.Equal(fits, ReferenceEquals(right, Read(second)));
        Assert.True(left.SetEquals(a));
        Assert.True(right.SetEquals(b));
        var prior = target;
        Assert.ThrowsAny<Exception>(() => Read(first[..^1]));
        Assert.Same(prior, target);
        target = a.ToFrozenSet();
        Assert.NotSame(left, Read(first));
        Assert.True(target.SetEquals(a));

        FrozenSet<string?> Read(string data)
        {
            LuminPackSerializer.DeserializeJson(data, ref target);
            return target;
        }
    }

#if !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>A reused builder must leave a missing value to the same property tokenizer as a new builder.</summary>
    [Fact]
    public void PreparedFrozenMapRetainsTheMissingValueDiagnostic()
    {
        string prefix = "{" + string.Join(",", Enumerable.Range(0, 17).Select(i => $"\"key-{i}\":\"value-{i}\""));
        FrozenDictionary<string, string> target = null!;
        byte[] valid = System.Text.Encoding.UTF8.GetBytes(prefix + "}");
        LuminPackSerializer.DeserializeJson<FrozenDictionary<string, string>, TestStrictUtf8Length>(valid, ref target);
        Assert.Equal(17, target.Count);
        var previous = new Dictionary<string, string> { ["previous"] = "safe" }.ToFrozenDictionary();
        target = previous;
        foreach (string space in new[] { " ", "  ", " \t" })
        {
            byte[] truncated = System.Text.Encoding.UTF8.GetBytes(prefix + ",\"missing\":" + space);
            var error = Assert.Throws<FormatException>(() =>
                LuminPackSerializer.DeserializeJson<FrozenDictionary<string, string>, TestStrictUtf8Length>(truncated, ref target));
            Assert.Equal("Unexpected end of JSON input after ':'", error.Message);
            Assert.Same(previous, target);
        }
    }

    /// <summary>Checks later values after the first property and rejects duplicates on both builder paths.</summary>
    [Fact]
    public void StrictJsonMapsAlwaysVerifyTheWholeInput()
    {
        var text = new Dictionary<string, string?> { ["same"] = null, ["line\n"] = "old", ["final"] = "A" };
        var a = System.Text.Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(text));
        text["final"] = "B";
        var b = System.Text.Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(text));
        FrozenDictionary<string, string?> target = null!;
        for (int i = 0; i < 4; i++)
        {
            Read(a);
            Read(b);
        }
        var first = Read(a);
        var second = Read(b);
        Assert.Same(first, Read(a));
        Assert.Same(second, Read(b));
        Assert.Equal("A", first["final"]);
        Assert.Equal("B", second["final"]);
        Assert.Null(first["same"]);
        Assert.ThrowsAny<Exception>(() => Read(a[..^1]));
        Assert.Same(second, target);
        byte[] invalid = "{\"same\":null,\"line\\n\":\"old\",\"final\":\"B\",\"final\":\"X\"}"u8.ToArray();
        Assert.Throws<ArgumentException>(() => Read(invalid));
        Assert.Same(second, target);
        target = null!;
        Assert.Throws<ArgumentException>(() => Read(invalid));
        Assert.Null(target);
        Assert.Equal("B", Read(b)["final"]);

        FrozenDictionary<string, string?> Read(byte[] data)
        {
            LuminPackSerializer.DeserializeJson<FrozenDictionary<string, string?>, TestStrictUtf8Length>(data, ref target);
            return target;
        }
    }
#endif

    /// <summary>Checks exact replay before a literal mismatch, a duplicate set item or a shorter map.</summary>
    [Fact]
    public void JsonChangesReplayCheckedKeysBeforeAddingNewOnes()
    {
        string[] keys = Enumerable.Range(0, 71).Select(i => "entry-" + i).ToArray();
        var map = keys.ToDictionary(k => k, k => k + "-value");
        var original = LuminPackSerializer.SerializeJson(map);
        FrozenSet<string> set = null!;
        FrozenDictionary<string, string> decoded = null!;
        for (int i = 0; i < 3; i++)
            LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(keys), ref set);
        var before = set;
        keys[23] = keys[0];
        keys[45] = "new\tvalue";
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(keys), ref set);
        Assert.Equal(keys.ToFrozenSet().ToArray(), set.ToArray());
        Assert.Equal(71, before.Count);
        for (int i = 0; i < 3; i++)
            LuminPackSerializer.DeserializeJson(original, ref decoded);
        var previous = decoded;
        string duplicate = original[..^1] + ",\"entry-1\":\"duplicate\"}";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref decoded));
        Assert.Same(previous, decoded);
        var external = map.ToFrozenDictionary();
        decoded = external;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref decoded));
        Assert.Same(external, decoded);
        map.Remove("entry-70");
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(map), ref decoded);
        Assert.Equal(map.ToFrozenDictionary().ToArray(), decoded.ToArray());
        Assert.Equal(71, previous.Count);
    }

    /// <summary>Compares a reordered set with an ordinary freeze, including a null and duplicate elements.</summary>
    /// <param name="json">Whether to exercise the JSON array reader.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReorderedStringsKeepStockOrder(bool json)
    {
        string?[] input = Enumerable.Range(0, 177).Select(i => i == 51 ? null : "key-" + (i * 7919)).ToArray();
        FrozenSet<string?> result = null!;
        Read(input);
        Read(input);
        var first = result;
        Read(input);
        Assert.Same(first, result);
        var prior = first.ToArray();
        Read(input[..77]);
        Read(input);
        Read(input);
        Read([.. input, "another"]);
        Read(input);
        Read(input);
        input[^2] = input[21];
        Read(input);
        Assert.Equal(prior, first.ToArray());

        void Read(string?[] keys)
        {
            if (json)
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(keys), ref result);
            else
            {
                var wire = LuminPackSerializer.Serialize(keys);
                Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref result));
            }
            var expected = keys.ToHashSet().ToFrozenSet();
            Assert.Equal(expected.ToArray(), result.ToArray());
        }
    }

    /// <summary>Checks the shared position budget and full comparisons for two recurring binary inputs.</summary>
    /// <param name="count">The number of positions required by each result.</param>
    /// <param name="fits">Whether both position arrays fit the shared budget.</param>
    /// <summary>Switches only between verified binary results with enough shared order storage.</summary>
    [Theory]
    [InlineData(15, 15, false)]
    [InlineData(16, 16, true)]
    [InlineData(17, 31, true)]
    [InlineData(2048, 2048, true)]
    [InlineData(2049, 2049, false)]
    public void RecurringStringSetsRequireARecognizedDestination(int count, int otherCount, bool fits)
    {
        string?[] leftItems = Enumerable.Range(0, count).Select(i => i == 0 ? null : "left-" + i).ToArray();
        string?[] rightItems = Enumerable.Range(0, otherCount).Select(i => i == 0 ? null : "right-" + i).ToArray();
        var first = LuminPackSerializer.Serialize(leftItems);
        var second = LuminPackSerializer.Serialize(rightItems);
        FrozenSet<string?> target = null!;
        for (int i = 0; i < 2; i++)
        {
            Read(first);
            Read(second);
        }
        var left = Read(first);
        var right = Read(second);
        Assert.Equal(fits, ReferenceEquals(left, Read(first)));
        Assert.Equal(fits, ReferenceEquals(right, Read(second)));
        Assert.True(left.SetEquals(leftItems));
        Assert.True(right.SetEquals(rightItems));

        var prior = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(first.AsSpan(0, first.Length - 1), ref target));
        Assert.Same(prior, target);
        var unrelated = leftItems.ToFrozenSet();
        target = unrelated;
        Read(first);
        Assert.NotSame(unrelated, target);
        Assert.NotSame(left, target);
        Assert.True(target.SetEquals(leftItems));
        GC.KeepAlive(right);

        FrozenSet<string?> Read(byte[] bytes)
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            return target;
        }
    }

    /// <summary>Checks changed values, unconsumed bytes and failures with both weak candidates alive.</summary>
    [Fact]
    public void RecurringMapReplacementsCheckTheEntireRecord()
    {
        var input = Enumerable.Range(0, 128).ToDictionary(i => "item-" + i);
        var first = LuminPackSerializer.Serialize(input);
        input["item-61"] = -1;
        var second = LuminPackSerializer.Serialize(input);
        FrozenDictionary<string, int> target = null!;
        for (int i = 0; i < 2; i++)
        {
            Read(first);
            Read(second);
        }
        var left = Read(first);
        var right = Read(second);
        Assert.Same(left, Read(first));
        Assert.Same(right, Read(second));
        byte[] joined = [.. first, .. second];
        Assert.Equal(first.Length, LuminPackSerializer.Deserialize(joined, ref target));
        Assert.Same(left, target);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(second.AsSpan(0, second.Length - 1), ref target));
        Assert.Same(left, target);

        input["item-127"] = -2;
        var changed = Read(LuminPackSerializer.Serialize(input));
        Assert.Equal(-2, changed["item-127"]);
        Assert.Equal(-1, changed["item-61"]);
        Assert.Equal(61, left["item-61"]);
        Assert.Equal(127, right["item-127"]);

        FrozenDictionary<string, int> Read(byte[] bytes)
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            return target;
        }
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(2048, true)]
    [InlineData(2049, false)]
    public void AlternatingFreshMapsCheckEveryValue(int count, bool fits)
    {
        var input = Enumerable.Range(0, count).ToDictionary(i => "key-" + i);
        string key = "key-" + (count / 2);
        byte[] first = LuminPackSerializer.Serialize(input);
        input[key] = -1;
        byte[] second = LuminPackSerializer.Serialize(input);
        for (int i = 0; i < 2; i++)
        {
            Read(first);
            Read(second);
        }

        var left = Read(first);
        var right = Read(second);
        Assert.Equal(fits, ReferenceEquals(left, Read(first)));
        Assert.Equal(fits, ReferenceEquals(right, Read(second)));
        Assert.Equal(count / 2, left[key]);
        Assert.Equal(-1, right[key]);
        var target = left;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(second.AsSpan(0, second.Length - 1), ref target));
        Assert.Same(left, target);
        input[key] = -2;
        var changed = Read(LuminPackSerializer.Serialize(input));
        Assert.Equal(-2, changed[key]);
        Assert.Equal(count / 2, left[key]);
        Assert.Equal(-1, right[key]);

        static FrozenDictionary<string, int> Read(byte[] bytes)
        {
            FrozenDictionary<string, int> result = null!;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref result));
            return result;
        }
    }

    /// <summary>Exercises mismatches near each end and in the middle of an ordered pair prefix.</summary>
    /// <param name="index">The first value that changes.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(57)]
    [InlineData(98)]
    public void ChangedTextPairsPreservePublishedMaps(int index)
    {
        var input = Enumerable.Range(0, 99).ToDictionary(i => "entry-" + i, i => i % 7 == 0 ? null : "value-" + i);
        FrozenDictionary<string, string?> result = null!;
        for (int i = 0; i < 2; i++)
            Read();
        var prior = result;
        Read();
        Assert.Same(prior, result);
        var snapshot = prior.ToArray();
        input["entry-" + index] = "replacement";
        Read();
        Assert.NotSame(prior, result);
        Assert.Equal(snapshot, prior.ToArray());
        var damaged = LuminPackSerializer.Serialize(input);
        prior = result;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(damaged.AsSpan(0, damaged.Length - 1), ref result));
        Assert.Same(prior, result);

        void Read()
        {
            var wire = LuminPackSerializer.Serialize(input);
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref result));
            Assert.Equal(input.ToFrozenDictionary().ToArray(), result.ToArray());
        }
    }

    /// <summary>Accepts a shorter prefix and checks duplicate properties against keys in the matched prefix.</summary>
    [Fact]
    public void JsonPropertyMatchesStillRejectDuplicateKeys()
    {
        var input = Enumerable.Range(0, 70).ToDictionary(i => "k" + i, i => i * 71);
        string json = LuminPackSerializer.SerializeJson(input);
        FrozenDictionary<string, int> result = null!;
        for (int i = 0; i < 2; i++)
            LuminPackSerializer.DeserializeJson(json, ref result);
        var prior = result;
        LuminPackSerializer.DeserializeJson(json, ref result);
        Assert.Same(prior, result);
        string duplicate = json[..^1] + ",\"k27\":300}";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref result));
        Assert.Same(prior, result);
        string shorter = json[..json.LastIndexOf(',')] + "}";
        LuminPackSerializer.DeserializeJson(shorter, ref result);
        input.Remove("k69");
        Assert.Equal(input.ToFrozenDictionary().ToArray(), result.ToArray());
        Assert.Equal(70, prior.Count);
    }

    /// <summary>Checks integer properties and pair arrays with omitted values against distinct external destinations.</summary>
    [Fact]
    public void JsonPairsKeepMissingValuesAndRespectExternalResults()
    {
        var input = Enumerable.Range(0, 90).ToDictionary(i => i, i => "v" + i);
        string json = LuminPackSerializer.SerializeJson(input);
        FrozenDictionary<int, string> result = null!;
        for (int i = 0; i < 2; i++)
            LuminPackSerializer.DeserializeJson(json, ref result);
        var prior = result;
        var external = input.ToFrozenDictionary();
        result = external;
        LuminPackSerializer.DeserializeJson(json, ref result);
        Assert.NotSame(external, result);
        Assert.NotSame(prior, result);
        string changed = json.Replace("\"72\":\"v72\"", "\"72\":null", StringComparison.Ordinal);
        Assert.NotEqual(json, changed);
        LuminPackSerializer.DeserializeJson(changed, ref result);
        Assert.Null(result[72]);
        LuminPackSerializer.DeserializeJson(json, ref result);
        Assert.Equal("v72", result[72]);
        string missing = "[" + string.Join(",", input.Select(pair =>
            pair.Key == 72 ? "[72]" : $"[{pair.Key},\"{pair.Value}\"]")) + "]";
        LuminPackSerializer.DeserializeJson(missing, ref result);
        Assert.Null(result[72]);
        Assert.Equal("v72", prior[72]);
        Assert.Equal(90, result.Count);
    }

    /// <summary>Checks the exact packed scalar payload budget and the supplied destination constraint.</summary>
    /// <param name="count">The number of eight-byte pairs.</param>
    /// <param name="eligible">Whether a live result can avoid another freeze.</param>
    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void BoundedPayloadRequiresTheSameBits(int count, bool eligible)
    {
        var input = Enumerable.Range(0, count).ToDictionary(i => i, i => i == 1 ? 0f : i);
        var bytes = LuminPackSerializer.Serialize(input);
        FrozenDictionary<int, float> result = null!;
        for (int i = 0; i < 2; i++)
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref result));
        var prior = result;
        LuminPackSerializer.Deserialize(bytes, ref result);
        Assert.Equal(eligible, ReferenceEquals(prior, result));
        input[1] = -0f;
        input[2] = BitConverter.Int32BitsToSingle(0x7FC00123);
        bytes = LuminPackSerializer.Serialize(input);
        LuminPackSerializer.Deserialize(bytes, ref result);
        Assert.NotSame(prior, result);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(result[1]));
        Assert.Equal(0x7FC00123, BitConverter.SingleToInt32Bits(result[2]));
        Assert.Equal(0, BitConverter.SingleToInt32Bits(prior[1]));
        prior = result;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref result));
        Assert.Same(prior, result);
    }
}
#endif
