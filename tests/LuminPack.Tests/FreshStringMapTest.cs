#if LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks fresh binary dictionary ownership and complete ordered-key matching.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FreshStringMapTest
{
    /// <summary>Verifies that changes to prior results, values and individual keys cannot alter the next read.</summary>
    /// <param name="count">An entry count at or near the admission boundaries.</param>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(256)]
    [InlineData(4096)]
    [InlineData(4097)]
    public void FreshMapsKeepIndependentEntriesAndBuckets(int count)
    {
        var source = Enumerable.Range(0, count).ToDictionary(i => $"key-{i:D5}", i => i);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        for (int i = 0; i < 5; i++)
        {
            var result = LuminPackSerializer.Deserialize<Dictionary<string, int>>(bytes);
            Assert.Equal(source.ToArray(), result.ToArray());
            foreach (var pair in source)
                Assert.Equal(pair.Value, result[pair.Key]);
            result.Remove("key-00001");
            result["key-00003"] = -1;
            result["unrelated"] = 42;
            result.Clear();
        }

        foreach (int position in new[] { -1, 0, count / 3, count - 1 })
        {
            var changed = source.Select((p, i) => (Key: i == position ? "key-99999" : p.Key, Value: ~p.Value))
                .ToDictionary(p => p.Key, p => p.Value);
            var current = LuminPackSerializer.Deserialize<Dictionary<string, int>>(LuminPackSerializer.Serialize(changed));
            Assert.Equal(changed.ToArray(), current.ToArray());
            foreach (var pair in changed)
                Assert.Equal(pair.Value, current[pair.Key]);
        }
    }

    /// <summary>Uses the same key order across value widths and raw, compact, empty and non-BMP keys.</summary>
    [Fact]
    public void CompleteKeysAndAllValuesAreDecodedAcrossTypes()
    {
        string[] keys = ["", "a", "ë\0", "abc", "key-7", "日本語", "b🧭z", "📦", new('z', 64)];
        for (int round = 0; round < 7; ++round)
        {
            var source = keys.ToDictionary(k => k, k => (long)round << 48 | (uint)k.Length);
            var copy = LuminPackSerializer.Deserialize<Dictionary<string, long>>(LuminPackSerializer.Serialize(source));
            Assert.Equal(source.ToArray(), copy.ToArray());
            foreach (var pair in source)
                Assert.Equal(pair.Value, copy[pair.Key]);
        }
        var text = keys.ToDictionary(k => k, k => k.Length switch { 0 => null!, 1 => "", _ => k + "å" });
        var result = LuminPackSerializer.Deserialize<Dictionary<string, string>>(LuminPackSerializer.Serialize(text));
        foreach (var pair in text)
            Assert.Equal(pair.Value, result[pair.Key]);

        var bits = keys.ToDictionary(k => k, k => BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000000UL) + k.Length));
        var doubles = LuminPackSerializer.Deserialize<Dictionary<string, double>>(LuminPackSerializer.Serialize(bits));
        foreach (var pair in bits)
            Assert.Equal(BitConverter.DoubleToInt64Bits(pair.Value), BitConverter.DoubleToInt64Bits(doubles[pair.Key]));
    }

    /// <summary>Changes separated keys, consecutive runs and the incoming order across multiple table sizes.</summary>
    /// <param name="count">The number of entries in each map.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(17)]
    [InlineData(256)]
    [InlineData(257)]
    public void ChangedRunsPreserveLookupsAndEnumeration(int count)
    {
        for (int iteration = 0; iteration < 24; ++iteration)
        {
            int start = (iteration % 3) switch { 0 => 0, 1 => count / 2, _ => count - 1 };
            int changes = iteration < 4 ? 0 : iteration % 7 + 1;
            var source = new Dictionary<string, string>(count);
            for (int i = 0; i < count; ++i)
            {
                int index = iteration >= 20 ? count - i - 1 : i;
                string key = (uint)(i - start) < changes ? $"new-{index}-{iteration}" : $"k-{index}\0\u4e2d";
                source.Add(key, i % 11 == 0 ? null! : $"value-{iteration}-{index}");
            }

            byte[] wire = LuminPackSerializer.Serialize(source);
            var result = LuminPackSerializer.Deserialize<Dictionary<string, string>>(wire);
            Assert.Same(EqualityComparer<string>.Default, result.Comparer);
            Assert.Equal(source.ToArray(), result.ToArray());
            result.EnsureCapacity(count * 3);
            foreach (var pair in source)
                Assert.Equal(pair.Value, result[pair.Key]);
            foreach (string key in source.Keys)
                Assert.True(result.Remove(key));
            Assert.Empty(result);
        }
    }

    /// <summary>Exercises framework lookups across the compact, raw and out-of-index key lengths.</summary>
    [Fact]
    public void FreshHashesAgreeWithFrameworkOperationsAfterGrowth()
    {
        var source = new Dictionary<string, int>();
        for (int length = 0; length <= 257; ++length)
        {
            source.Add(new string('\u00e9', length), length);
            source.Add("x\0" + new string('\u4e2d', length) + "\U0001f600", ~length);
        }
        byte[] wire = LuminPackSerializer.Serialize(source);
        var result = LuminPackSerializer.Deserialize<Dictionary<string, int>>(wire);
        Assert.Equal(source.ToArray(), result.ToArray());
        result.EnsureCapacity(2048);
        foreach (var pair in source)
        {
            Assert.False(result.TryAdd(pair.Key, -1));
            Assert.Equal(pair.Value, result[pair.Key]);
        }
        result.TrimExcess();
        foreach (var pair in source)
            Assert.Equal(pair.Value, result[pair.Key]);
    }

    /// <summary>Rejects a duplicate introduced before a later key that still matches the old order.</summary>
    [Fact]
    public void AChangedKeyCannotHideALaterDuplicate()
    {
        var source = Enumerable.Range(0, 17).ToDictionary(i => $"k{i:D2}", i => i);
        byte[] wire = LuminPackSerializer.Serialize(source);
        for (int i = 0; i < 5; ++i)
            _ = LuminPackSerializer.Deserialize<Dictionary<string, int>>(wire);

        "k13"u8.CopyTo(wire.AsSpan(wire.AsSpan().IndexOf("k02"u8)));
        Dictionary<string, int>? result = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref result));
        Assert.Null(result);
        var error = Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref result));
        Assert.IsNotType<ArgumentException>(error);
        Assert.Null(result);
    }

    /// <summary>Requires full payload validation before exposing the result, including after a partial prefix hit.</summary>
    [Fact]
    public void CachedPrefixesCannotHideMalformedPairs()
    {
        var source = Enumerable.Range(0, 12).ToDictionary(i => $"k{i:D2}", i => i);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        for (int i = 0; i < 5; ++i)
            _ = LuminPackSerializer.Deserialize<Dictionary<string, int>>(bytes);

        for (int length = 0; length < bytes.Length; ++length)
        {
            Dictionary<string, int>? result = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref result));
            Assert.Null(result);
        }

        const int width = sizeof(int) + 3 + sizeof(int);
        var duplicate = (byte[])bytes.Clone();
        Array.Copy(duplicate, sizeof(int), duplicate, sizeof(int) + 10 * width, width);
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize<Dictionary<string, int>>(duplicate));
        var nullKey = bytes[..(sizeof(int) + 11 * width)].Concat(new byte[] { 255, 255, 255, 255, 0, 0, 0, 0 }).ToArray();
        Assert.Throws<ArgumentNullException>(() => LuminPackSerializer.Deserialize<Dictionary<string, int>>(nullKey));
        var valid = LuminPackSerializer.Deserialize<Dictionary<string, int>>(bytes);
        Assert.Equal(11, valid["k11"]);
        Span<byte> buffer = bytes;
        var reader = new LuminPackReader(ref buffer);
        reader.Advance(sizeof(int));
        Assert.Null(LuminPackMarshal.ReadFreshStringMap<int, LuminPackUtf8LengthOptions>(ref reader, source.Count));
        Assert.Null(LuminPackMarshal.ReadFreshStringMap<object, LuminPackUtf16LengthOptions>(ref reader, source.Count));
        Assert.Equal(sizeof(int), reader.Position);
    }

    /// <summary>Confirms that concurrent publications keep the exact keys and the independent value payload together.</summary>
    [Fact]
    public void ReadersCanReplaceWeakIndexesConcurrently()
    {
        var maps = Enumerable.Range(0, 5).Select(group =>
            Enumerable.Range(0, 32).ToDictionary(i => $"key-{group}-{i}", i => group * 100 + i)).ToArray();
        var wires = maps.Select(static map => LuminPackSerializer.Serialize(map)).ToArray();
        Parallel.For(0, 100, i =>
        {
            int group = i % maps.Length;
            for (int iteration = 0; iteration < 4; ++iteration)
            {
                var result = LuminPackSerializer.Deserialize<Dictionary<string, int>>(wires[group]);
                Assert.Equal(maps[group].ToArray(), result.ToArray());
                foreach (var pair in maps[group])
                    Assert.Equal(pair.Value, result[pair.Key]);
                result.Clear();
            }
        });
    }
}
#endif
