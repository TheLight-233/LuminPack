using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks staged string-key publication independently of a particular generated value reader.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class StableStringDictionaryTest
{
    /// <summary>Requires ordinary version changes and reference identity even when no value needs a store.</summary>
    /// <param name="count">The number of dense entries, including the collision-check boundary.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(256)]
    public void StableRefillInvalidatesEnumeratorsLikePublicRebuild(int count)
    {
        foreach (var comparer in new[] { EqualityComparer<string>.Default, (IEqualityComparer<string>)StringComparer.Ordinal })
        {
            var target = new Dictionary<string, string>(count, comparer);
            var control = new Dictionary<string, string>(count, comparer);
            for (int index = 0; index < count; index++)
            {
                string key = "key-" + index;
                string value = "value-" + index;
                target.Add(key, value);
                control.Add(key, value);
            }

            var retained = target.ToArray();
            var previous = target.GetEnumerator();
            Assert.True(previous.MoveNext());
            byte[] bytes = LuminPackSerializer.Serialize(target);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            control.Clear();
            foreach (var pair in retained)
                control.Add(pair.Key, pair.Value);
            Assert.Throws<InvalidOperationException>(() => previous.MoveNext());
            if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var view) &&
                LuminPackMarshal.TryGetDenseDictionaryView(control, out var ordinary))
                Assert.Equal(ordinary._version, view._version);

            int position = 0;
            foreach (var pair in target)
            {
                Assert.Same(retained[position].Key, pair.Key);
                Assert.Same(retained[position++].Value, pair.Value);
            }
            Assert.Equal(count, position);
        }
    }

    /// <summary>Publishes complete struct values and changed object references with ordinary managed assignments.</summary>
    [Fact]
    public void CompleteValuesArePublishedOnlyAfterEverySlotMatches()
    {
        string key = new string('k', 4);
        var before = new object();
        var after = new object();
        var target = new Dictionary<string, (object Item, long Number)> { ["first"] = (before, 1), [key] = (before, 2) };
        if (!LuminPackMarshal.TryGetDenseDictionaryView(target, out var view))
            return;

        int version = view._version;
        var items = new KeyValuePair<string, (object Item, long Number)>[]
        {
            new("first", (after, long.MinValue)), new(new string('k', 4), (after, long.MaxValue))
        };
        Assert.False(LuminPackMarshal.TryCommitStableStringKeys(target, items, items.Length));
        Assert.Same(before, target["first"].Item);
        Assert.Equal(1L, target["first"].Number);
        Assert.Equal(version, view._version);
        items[1] = new(key, (after, long.MaxValue));
        Assert.True(LuminPackMarshal.TryCommitStableStringKeys(target, items, items.Length));
        Assert.Same(after, target["first"].Item);
        Assert.Equal(long.MinValue, target["first"].Number);
        Assert.Same(after, target[key].Item);
        Assert.Equal(long.MaxValue, target[key].Number);

        var references = new Dictionary<string, object?> { [key] = before, ["last"] = before };
        KeyValuePair<string, object?>[] changed = [new(key, after), new("last", null)];
        Assert.True(LuminPackMarshal.TryCommitStableStringKeys(references, changed, changed.Length));
        Assert.Same(after, references[key]);
        Assert.Null(references["last"]);
    }

    /// <summary>Declines a comparer with observable semantics, a derived container, holes and nonmatching keys.</summary>
    [Fact]
    public void IneligibleDestinationsKeepTheirOriginalEntries()
    {
        var ordinary = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var insensitive = new Dictionary<string, int>(ordinary, StringComparer.OrdinalIgnoreCase);
        var derived = new DerivedDictionary { ["a"] = 1, ["b"] = 2 };
        var sparse = new Dictionary<string, int> { ["a"] = 1, ["extra"] = 3, ["b"] = 2 };
        sparse.Remove("extra");
        KeyValuePair<string, int>[] pairs = [new("a", 17), new("b", 21)];
        foreach (var target in new[] { insensitive, derived, sparse })
        {
            Assert.False(LuminPackMarshal.TryCommitStableStringKeys(target, pairs, pairs.Length));
            Assert.Equal(ordinary.ToArray(), target.ToArray());
        }
        Assert.False(LuminPackMarshal.TryCommitStableStringKeys(ordinary, pairs, 3));
        Assert.False(LuminPackMarshal.TryCommitStableStringKeys(ordinary, pairs, 0));
        Array.Reverse(pairs);
        Assert.False(LuminPackMarshal.TryCommitStableStringKeys(ordinary, pairs, pairs.Length));
        pairs[1] = pairs[0];
        Assert.False(LuminPackMarshal.TryCommitStableStringKeys(ordinary, pairs, pairs.Length));
        Assert.Equal(1, ordinary["a"]);
        Assert.Equal(2, ordinary["b"]);
    }

    /// <summary>Exercises the exact collision limit after a capacity change with interleaved buckets.</summary>
    /// <param name="bucketCount">The number of distinct final buckets.</param>
    /// <param name="chainLength">The number of keys in each bucket.</param>
    /// <param name="expected">Whether every chain is within the public insertion limit.</param>
    [Theory]
    [InlineData(2, 101, true)]
    [InlineData(2, 102, false)]
    [InlineData(102, 2, true)]
    public void CapacityOnlyCollisionsKeepThePublicInsertionPolicy(int bucketCount, int chainLength, bool expected)
    {
        var target = new Dictionary<string, int>(bucketCount * chainLength);
        var probe = new Dictionary<string, int>(3);
        if (!LuminPackMarshal.TryGetDenseDictionaryView(probe, out var view))
            return;

        int capacity = new Dictionary<string, int>(517).EnsureCapacity(0);
        var buckets = Enumerable.Range(0, bucketCount).Select(_ => new List<string>()).ToArray();
        int full = 0;
        for (int index = 0; full < bucketCount && index < 500000; index++)
        {
            string key = "probe-" + index;
            probe.Add(key, index);
            int bucket = (int)(view._entries[0].HashCode % (uint)capacity);
            if (bucket < bucketCount && buckets[bucket].Count < chainLength)
            {
                buckets[bucket].Add(key);
                if (buckets[bucket].Count == chainLength)
                    full++;
            }
            probe.Clear();
        }
        Assert.Equal(bucketCount, full);
        // Two long chains have interleaved links. Many independent adjacent pairs exceed
        // the cheap bound but must still pass the exact per-chain fallback.
        if (chainLength == 2)
        {
            foreach (var bucket in buckets)
                foreach (string key in bucket)
                    target.Add(key, target.Count);
        }
        else
        {
            for (int index = 0; index < chainLength; index++)
                foreach (var bucket in buckets)
                    target.Add(bucket[index], target.Count);
        }
        Assert.Equal(capacity, target.EnsureCapacity(capacity));
        var items = target.ToArray();
        var previous = target.GetEnumerator();
        Assert.Equal(expected, LuminPackMarshal.TryCommitStableStringKeys(target, items, items.Length));
        if (expected)
            Assert.Throws<InvalidOperationException>(() => previous.MoveNext());
        else
            Assert.True(previous.MoveNext());
        Assert.Equal(items, target.ToArray());
        if (Unsafe.SizeOf<IntPtr>() == 8)
            CheckOrdered(target, LuminPackSerializer.Serialize(target), expected);
    }

    /// <summary>Checks all short Latin-1 windows and ensures a failed probe never commits a prefix.</summary>
    [Fact]
    public void OrderedValuesRequireEveryKeyAndCompleteInput()
    {
        var source = Enumerable.Range(1, 24).ToDictionary(n => new string((char)(0xe0 + n), n), n => n * 3);
        var target = source.ToDictionary(pair => new string(pair.Key.AsSpan()), _ => -1);
        if (Unsafe.SizeOf<IntPtr>() != 8 || !LuminPackMarshal.TryGetDenseDictionaryView(target, out var view))
            return;

        var keys = target.Keys.ToArray();
        var before = target.ToArray();
        int version = view._version;
        byte[] bytes = LuminPackSerializer.Serialize(source);
        int position = sizeof(int);
        foreach (var key in keys)
        {
            position += sizeof(int);
            for (int j = 0; j < key.Length; j++)
            {
                bytes[position + j] ^= 1;
                CheckOrdered(target, bytes, false);
                bytes[position + j] ^= 1;
            }
            position += key.Length + sizeof(int);
        }
        Assert.Equal(bytes.Length, position);
        for (int end = sizeof(int); end < bytes.Length; end++)
            CheckOrdered(target, bytes.AsSpan(0, end), false);

        Assert.Equal(version, view._version);
        Assert.Equal(before, target.ToArray());
        var enumerator = target.GetEnumerator();
        CheckOrdered(target, bytes, true);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        Assert.Equal(source.ToArray(), target.ToArray());
        int index = 0;
        foreach (string stored in target.Keys)
            Assert.Same(keys[index++], stored);
        enumerator = target.GetEnumerator();
        CheckOrdered(target, bytes, true);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
    }

    /// <summary>Requires exact scalar bit changes and declines noncompact or mismatched keys.</summary>
    [Fact]
    public void OrderedValuesPreserveFloatingPointPayloads()
    {
        var target = new Dictionary<string, double> { ["same"] = 42, ["zero"] = 0.0, ["nan"] = double.NaN };
        if (Unsafe.SizeOf<IntPtr>() != 8 || !LuminPackMarshal.TryGetDenseDictionaryView(target, out _))
            return;
        var source = new Dictionary<string, double>(target)
        {
            ["zero"] = -0.0, ["nan"] = BitConverter.Int64BitsToDouble(0x7ff8000000001234L)
        };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        CheckOrdered(target, bytes, true);
        foreach (var pair in source)
            Assert.Equal(BitConverter.DoubleToInt64Bits(pair.Value), BitConverter.DoubleToInt64Bits(target[pair.Key]));

        CheckOrdered(new Dictionary<string, double>(target, StringComparer.OrdinalIgnoreCase), bytes, false);
        CheckOrdered(target.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value), bytes, false);
        var wide = new Dictionary<string, double> { ["\u6000"] = 1.5 };
        CheckOrdered(wide, LuminPackSerializer.Serialize(wide), false);
        Assert.Equal(1.5, wide.Values.Single());
    }

    /// <summary>Verifies that the probe consumes the whole record or none of the pairs.</summary>
    /// <typeparam name="T">The native value type.</typeparam>
    /// <param name="target">The dictionary to refill.</param>
    /// <param name="wire">A full record or a truncated prefix with a complete header.</param>
    /// <param name="expected">Whether every pair should match.</param>
    private static void CheckOrdered<T>(Dictionary<string, T> target, ReadOnlySpan<byte> wire, bool expected)
        where T : unmanaged
    {
        var pairs = wire.Slice(sizeof(int));
        var reader = new LuminPackReader(ref pairs);
        Assert.Equal(expected, LuminPackMarshal.TryReadOrderedDictionaryValues<T, LuminPackUtf16LengthOptions>(
            ref reader, target, target.Count));
        Assert.Equal(expected ? pairs.Length : 0, reader.Position);
    }

    /// <summary>Observes storage replacement and a new live value installed by the preceding element callback.</summary>
    /// <param name="reorder">Whether the callback changes enumeration order as well as capacity.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallbackRefetchesTheMatchingLiveValue(bool reorder)
    {
        var first = new ReferenceReuseCallback { Number = 11 };
        var old = new ReferenceReuseCallback { Number = 22 };
        var installed = new ReferenceReuseCallback { Number = 33 };
        var target = new Dictionary<string, ReferenceReuseCallback> { ["a"] = first, ["b"] = old };
        var source = new Dictionary<string, ReferenceReuseCallback> { ["a"] = new() { Number = 77 }, ["b"] = new() { Number = 88 } };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        ReferenceReuseCallback.OnRead = value =>
        {
            if (value.Number != 77)
                return;
            target.EnsureCapacity(400);
            if (reorder)
            {
                target.Clear();
                target.Add("b", installed);
                target.Add("a", first);
            }
            else
                target["b"] = installed;
        };
        try
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Equal(new[] { "a", "b" }, target.Keys);
            Assert.Same(first, target["a"]);
            Assert.Same(installed, target["b"]);
            Assert.Equal(88, installed.Number);
            Assert.Equal(22, old.Number);
        }
        finally
        {
            ReferenceReuseCallback.OnRead = null;
        }
    }

    /// <summary>Checks public Add failure and prefix publication for duplicate wire keys.</summary>
    [Fact]
    public void DuplicateKeysReplayTheStagedPrefix()
    {
        var source = new Dictionary<string, int> { ["left"] = 11, ["right"] = 33 };
        var target = new Dictionary<string, int> { ["left"] = 17, ["right"] = 27 };
        var record = LuminPackSerializer.Serialize(source);
        var first = LuminPackSerializer.Serialize(new Dictionary<string, int> { ["left"] = 11 });
        var prefix = LuminPackSerializer.Serialize(new Dictionary<string, int>());
        var duplicate = new byte[first.Length * 2 - prefix.Length];
        record.AsSpan(0, first.Length).CopyTo(duplicate);
        first.AsSpan(prefix.Length).CopyTo(duplicate.AsSpan(first.Length));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(duplicate, ref target));
        Assert.Equal(new KeyValuePair<string, int>("left", 11), Assert.Single(target));
    }

    private sealed class DerivedDictionary : Dictionary<string, int> { }
}
