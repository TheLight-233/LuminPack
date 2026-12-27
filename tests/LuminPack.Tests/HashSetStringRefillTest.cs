#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks dense, sparse and independent set storage during prefix reuse.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class HashSetStringRefillTest
{
    /// <summary>Rejects oversized strings before and after the threshold for retaining an entire set.</summary>
    /// <param name="kind">The concrete, mutable interface or read-only interface contract.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RetainedSetsHonorTheEnclosingStringLimit(int kind)
    {
        foreach (int count in new[] { 15, 16, 65 })
        {
            var bytes = LuminPackSerializer.Serialize(Create(count, "too-long"));
            foreach (string? seed in new[] { null, "", "too-long" })
            {
                var target = seed == null ? null : Create(count, seed);
                Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
            }

            var valid = LuminPackSerializer.Serialize(Create(count, "ab"));
            var destination = Create(count, "");
            Assert.Equal(valid.Length, LuminPackSerializer.Deserialize(valid, ref destination));
            Assert.Equal(valid, LuminPackSerializer.Serialize(destination));
        }

        BoundedStringSets Create(int count, string suffix)
        {
            var values = Enumerable.Range(0, count).Select(i => i.ToString("D2") + suffix).ToHashSet();
            return new BoundedStringSets
            {
                Set = kind == 0 ? values : null,
                Mutable = kind == 1 ? values : null,
                ReadOnly = kind == 2 ? values : null
            };
        }
    }

    /// <summary>Repeated reads keep matching strings and invalidate old enumerators in both built-in encodings.</summary>
    /// <param name="utf8">Whether to use the UTF-8 length profile.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedReadsMatchEverySlotAndPreserveCapacity(bool utf8)
    {
        var items = Enumerable.Range(0, 257).Select(i => i == 1 ? null! : "key-" + i).ToArray();
        var target = new HashSet<string>(items);
        var alias = target;
        int capacity = target.EnsureCapacity(0);
        using var beforeBinary = target.GetEnumerator();
        if (utf8)
        {
            var bytes = LuminPackSerializer.Serialize<HashSet<string>, LuminPackUtf8LengthOptions>(target);
            LuminPackSerializer.Deserialize<HashSet<string>, LuminPackUtf8LengthOptions>(bytes, ref target);
        }
        else
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(target), ref target);
        Assert.Throws<InvalidOperationException>(() => beforeBinary.MoveNext());
        Assert.Same(alias, target);
        Assert.Equal(capacity, target.EnsureCapacity(0));
        Assert.Equal(items, target);
        int index = 0;
        foreach (string item in target)
            Assert.Same(items[index++], item);

        string json = LuminPackSerializer.SerializeJson(items).Replace("key-0", "\\u006bey-0");
        using var beforeJson = target.GetEnumerator();
        if (utf8)
            LuminPackSerializer.DeserializeJson<HashSet<string>, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(json), ref target);
        else
            LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Throws<InvalidOperationException>(() => beforeJson.MoveNext());
        Assert.Same(alias, target);
        Assert.Equal(items, target);
        Assert.Equal(capacity, target.EnsureCapacity(0));
        var values = target.ToArray();
        for (int i = 0; i < values.Length; i++)
            Assert.Same(items[i], values[i]);
    }

    /// <summary>Exercises a late change followed by duplicate items and a null, with normal lookup after compaction.</summary>
    /// <param name="json">Whether to decode a JSON array.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstDifferenceRebuildsCorrectBuckets(bool json)
    {
        var prior = Enumerable.Range(0, 48).Select(i => "word-" + i).ToArray();
        var set = new HashSet<string>(prior);
        var wire = prior.ToArray();
        wire[29] = wire[4];
        wire[30] = null!;
        wire[31] = null!;
        wire[41] = "changed";
        if (json)
            LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(wire), ref set);
        else
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(wire), ref set);
        var expected = wire.Distinct().ToArray();
        Assert.Equal(expected, set);
        Assert.Same(prior[4], set.ElementAt(4));
        Assert.DoesNotContain("word-41", set);
        Assert.True(set.Add("extra"));
        foreach (var item in expected)
            Assert.True(set.Remove(item));
        Assert.Equal("extra", Assert.Single(set));
    }

    /// <summary>Exercises repeated fresh maps and sets with identical keys and independently mutable tables.</summary>
    /// <param name="count">The number of keys around the weak index bounds.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(256)]
    [InlineData(4096)]
    [InlineData(4097)]
    public void FreshSetsAndMapsOwnIndependentTables(int count)
    {
        string[] names = Enumerable.Range(0, count)
            .Select(i => i == 0 ? "" : (i % 3 == 0 ? "key-\u4E2D-" : "key-\u00E9-") + i).ToArray();
        var pairs = names.Select((key, i) => (key, i)).ToDictionary(p => p.key, p => p.i);
        byte[] setBytes = LuminPackSerializer.Serialize(names);
        byte[] mapBytes = LuminPackSerializer.Serialize(pairs);
        for (int pass = 0; pass < 6; pass++)
        {
            var set = LuminPackSerializer.Deserialize<HashSet<string>>(setBytes);
            Assert.Equal(names, set.ToArray());
            Assert.True(set.Remove(names[1]));
            set.Add("some other element");
            set.EnsureCapacity(count * 2);
            var dictionary = LuminPackSerializer.Deserialize<Dictionary<string, int>>(mapBytes);
            foreach (var pair in pairs)
                Assert.Equal(pair.Value, dictionary[pair.Key]);
            dictionary.Clear();
            Assert.False(set.Contains(names[1]));
            Assert.True(set.Contains(names[^1]));
            set.Clear();

            ISet<string> mutable = null!;
            IReadOnlySet<string> readOnly = null!;
            Assert.Equal(setBytes.Length, LuminPackSerializer.Deserialize(setBytes, ref mutable));
            Assert.Equal(setBytes.Length, LuminPackSerializer.Deserialize(setBytes, ref readOnly));
            mutable.Clear();
            Assert.Equal(names, readOnly.ToArray());
            Assert.True(readOnly.SetEquals(names));
        }
    }

    /// <summary>Checks duplicates across the prefix boundary, nulls, sparse reuse and failure cleanup.</summary>
    [Fact]
    public void ChangedStringSetsRebuildLinksAndRecoverAfterFailedReads()
    {
        string[] prior = Enumerable.Range(0, 257).Select(i => "word-" + i).ToArray();
        var same = LuminPackSerializer.Serialize(prior);
        for (int pass = 0; pass < 4; pass++)
            Assert.Equal(prior, LuminPackSerializer.Deserialize<HashSet<string>>(same).ToArray());
        foreach (int changed in new[] { 0, 1, 63, 253, 256 })
        {
            string[] items = prior.ToArray();
            items[changed] = changed == 0 ? prior[^1] : prior[0];
            if (changed < 252)
            {
                items[changed + 2] = null!;
                items[changed + 3] = null!;
                items[changed + 4] = "replacement";
            }
            byte[] bytes = LuminPackSerializer.Serialize(items);
            string[] expected = items.Distinct().ToArray();
            var retained = new HashSet<string>(prior);
            Test(retained);
            Test(null);
            var oversized = new HashSet<string>(4096);
            oversized.UnionWith(prior);
            oversized.Remove(prior[2]);
            Test(oversized);

            void Test(HashSet<string>? before)
            {
                HashSet<string> target = before!;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
                if (before != null)
                    Assert.Same(before, target);
                if (target != null)
                {
                    Assert.Empty(target);
                    Assert.True(target.Add("new"));
                    Assert.True(target.Remove("new"));
                }

                target = before!;
                before?.UnionWith(prior);
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
                if (before != null)
                    Assert.Same(before, target);
                Assert.Equal(expected, target.ToArray());
                foreach (string item in expected)
                    Assert.True(target.Remove(item));
                Assert.Empty(target);
            }
        }
    }

    /// <summary>Checks later seeds after compaction, duplicate tails and publication at an invalid token.</summary>
    /// <param name="count">The original dense count.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(257)]
    public void ChangedJsonSetsKeepMatchingSuffixesAndPublishOnlyDecodedItems(int count)
    {
        var prior = Enumerable.Range(0, count).Select(i => "original-" + i).ToArray();
        var old = new HashSet<string>(prior);
        var target = old;
        var changed = prior.ToArray();
        changed[1] = prior[0];
        var json = LuminPackSerializer.SerializeJson(changed).Replace("original-2", "orig\\u0069nal-2");
        using var enumerator = old.GetEnumerator();
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        Assert.Same(old, target);
        Assert.Equal(changed.Distinct(), target);
        Assert.True(target.TryGetValue(prior[^1], out var last));
        Assert.Same(prior[^1], last);
        Assert.True(target.Add("extra"));
        Assert.True(target.Remove(prior[^1]));

        target = new HashSet<string>(prior);
        ISet<string> mutable = target;
        IReadOnlySet<string> view = target;
        string invalid = "[\"new\",null,null,\"new\",42]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref mutable));
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref view));
        Assert.Same(target, mutable);
        Assert.Same(target, view);
        Assert.Equal(prior, target);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref target));
        Assert.Equal(new[] { "new", null! }, target);
        Assert.True(target.Remove("new"));
        Assert.True(target.Remove(null!));
        Assert.True(target.Add(prior[1]));
    }

    /// <summary>Fresh JSON reads with the same capacity must check each key and keep their own links.</summary>
    [Fact]
    public void RepeatedJsonSetsValidateEveryKeyAndOwnIndependentTables()
    {
        string[] keys = Enumerable.Range(0, 128).Select(i => "shared-json-key-" + i).ToArray();
        string json = LuminPackSerializer.SerializeJson(keys);
        for (int pass = 0; pass < 5; pass++)
        {
            var target = LuminPackSerializer.DeserializeJson<HashSet<string>>(json);
            Assert.Equal(keys, target);
            Assert.True(target.Remove(keys[0]));
            Assert.True(target.Add("local-change"));
            target.EnsureCapacity(512);
            var first = LuminPackSerializer.DeserializeJson<ISet<string>>(json);
            var second = LuminPackSerializer.DeserializeJson<IReadOnlySet<string>>(json);
            Assert.Equal(keys, first);
            first.Clear();
            Assert.True(second.SetEquals(keys));
            Assert.True(target.Contains("local-change"));
        }

        var prepared = new HashSet<string>(keys.Length);
        var shortJson = LuminPackSerializer.SerializeJson(keys[..65]);
        var failed = shortJson[..^1] + ",42]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(failed, ref prepared));
        Assert.Equal(keys.Take(65), prepared);
        foreach (string key in keys[..65])
            Assert.True(prepared.Remove(key));
        prepared.Clear();
        var edited = keys.Append("longer").ToArray();
        edited[1] = keys[0];
        edited[44] = null!;
        edited[80] = "shared-json-key-X";
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(edited), ref prepared);
        Assert.Equal(edited.Distinct(), prepared);
        foreach (string key in edited.Distinct())
            Assert.True(prepared.Remove(key));
        Assert.Empty(prepared);
    }

    /// <summary>A binary element failure leaves no published entries and JSON preserves exactly the decoded prefix.</summary>
    [Fact]
    public void FailedReadsKeepTheFormatSpecificPublicationBoundary()
    {
        var prior = Enumerable.Range(0, 32).Select(i => "item-" + i).ToArray();
        var set = new HashSet<string>(prior);
        var bytes = LuminPackSerializer.Serialize(set);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref set));
        Assert.Empty(set);
        set.UnionWith(prior);
        const string invalid = "[\"item-0\",\"item-1\",42]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref set));
        Assert.Equal(prior.Take(2), set);
        Assert.True(set.Remove(prior[0]));
        Assert.True(set.Add(prior[^1]));
        Assert.True(set.Remove(prior[1]));
        Assert.Equal(prior[^1], Assert.Single(set));
    }

    /// <summary>Interface JSON results own their storage and only replace the target after a successful read.</summary>
    [Fact]
    public void JsonInterfacesLeavePriorStorageUntouched()
    {
        var prior = Enumerable.Range(0, 80).Select(i => "item-" + i).ToArray();
        var old = new HashSet<string>(prior);
        ISet<string> mutable = old;
        IReadOnlySet<string> readOnly = old;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(prior), ref mutable);
        Assert.NotSame(old, mutable);
        Assert.Same(prior[7], mutable.ElementAt(7));
        var changed = prior.Take(31).Append("extra").ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(changed), ref readOnly);
        Assert.NotSame(old, readOnly);
        Assert.Equal(changed, readOnly);
        Assert.Same(prior[3], readOnly.ElementAt(3));
        var alias = readOnly;
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[\"item-0\",42]", ref readOnly));
        Assert.Same(alias, readOnly);
        mutable.Clear();
        Assert.Equal(prior, old);
        Assert.Equal(changed, readOnly);
    }

    /// <summary>Preserves sparse fallback, custom JSON equality and the binary replacement policy.</summary>
    [Fact]
    public void SparseAndCaseInsensitiveDestinationsKeepTheirOwnPolicy()
    {
        var prior = Enumerable.Range(0, 50).Select(i => "key-" + i).ToArray();
        var sparse = new HashSet<string>(prior);
        sparse.Remove(prior[1]);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(prior[1..]), ref sparse);
        Assert.Equal(prior[1..], sparse);
        var target = new HashSet<string>(prior, StringComparer.OrdinalIgnoreCase);
        var original = target;
        LuminPackSerializer.DeserializeJson("[\"Aa\",\"aa\"]", ref target);
        Assert.Same(original, target);
        Assert.Equal("Aa", Assert.Single(target));
        target.Clear();
        target.UnionWith(prior);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(prior), ref target);
        Assert.NotSame(original, target);
        Assert.True(target.Add("KEY-0"));
        Assert.False(original.Add("KEY-0"));
    }
}

/// <summary>Applies a local limit to all three generated string set contracts.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed class BoundedStringSets
{
    public HashSet<string>? Set;
    public ISet<string>? Mutable;
    public IReadOnlySet<string>? ReadOnly;
}
#endif
