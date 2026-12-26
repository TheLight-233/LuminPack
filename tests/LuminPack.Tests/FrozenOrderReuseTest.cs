#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Frozen;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks frozen construction order and late publication across repeated and changing input.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FrozenOrderReuseTest
{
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
