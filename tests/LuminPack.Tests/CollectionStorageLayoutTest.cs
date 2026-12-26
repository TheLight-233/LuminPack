using System.Collections.Concurrent;
using System.Collections.Immutable;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the run-time probed collection storage and the tree-backed collection paths built on it.</summary>
/// <remarks>Concrete cases bind generated overloads; shared generic checks explicitly register their fixture roots.</remarks>
public class CollectionStorageLayoutTest
{
    /// <summary>Compares fresh integer-key tables with framework construction before and after subsequent mutations.</summary>
    [Fact]
    public void ConcurrentDictionaryBucketsPreserveInsertionAndGrowth()
    {
        foreach (int count in new[] { 31, 32, 37, 64, 500, 521 })
        foreach (var keyAt in new Func<int, int>[] { i => i, i => i + 3, i => int.MinValue + i, i => -i, i => i * 521,
                     i => i * Environment.ProcessorCount, i => i / 2, i => i == count - 1 ? 0 : i })
        {
            var pairs = Enumerable.Range(0, count).Select(i => KeyValuePair.Create(keyAt(i), i % 7 == 0 ? null : i.ToString())).ToArray();
            var expected = pairs.Select(pair => pair.Key).Distinct().Count() == count
                ? new System.Collections.Concurrent.ConcurrentDictionary<int, string?>(Environment.ProcessorCount, new ArraySegment<KeyValuePair<int, string?>>(pairs), null)
                : new System.Collections.Concurrent.ConcurrentDictionary<int, string?>(Environment.ProcessorCount, count);
            if (expected.IsEmpty)
                foreach (var pair in pairs) expected.TryAdd(pair.Key, pair.Value);
            var actual = LuminPackCollectionAccess.CreateConcurrentDictionary(pairs, pairs.Length);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            foreach (var map in new[] { expected, actual })
                for (int i = 0; i < count; i++)
                {
                    map.TryRemove(i * 5, out _);
                    map.TryAdd(i * 719, "added");
                }
            Assert.Equal(expected.Count, actual.Count);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            foreach (var pair in expected) Assert.Equal(pair.Value, actual[pair.Key]);
        }
        var dense = Enumerable.Range(0, 500).Select(i => KeyValuePair.Create(i, string.Empty)).ToArray();
        var shared = LuminPackCollectionAccess.CreateConcurrentDictionary(dense, dense.Length);
        Parallel.For(0, dense.Length, i =>
        {
            Assert.True(shared.TryRemove(i, out _));
            Assert.True(shared.TryAdd(i + dense.Length, "new"));
        });
        Assert.Equal(dense.Length, shared.Count);
        Assert.All(dense, pair => Assert.Equal("new", shared[pair.Key + dense.Length]));
    }

    /// <summary>Checks generic bucket construction, including user hash and equality calls during collision and duplicate handling.</summary>
    [Fact]
    public void ConcurrentDictionaryUsesTheFrameworkComparerForAllEntries()
    {
        var ids = Enumerable.Range(0, 160).ToArray();
        CheckMap(ids.Select(i => KeyValuePair.Create("key-" + i, (long)i * i)).ToArray());
        CheckMap(ids.Select(i => KeyValuePair.Create((long)i - 80, new object())).ToArray());
        CheckMap(ids.Select(i => KeyValuePair.Create(new Guid(i, 7, 3, new byte[8]), ((long?)i, (decimal?)null))).ToArray());
        CheckMap(ids.Select(i => KeyValuePair.Create((DayOfWeek)i, new[] { i })).ToArray());
        foreach (bool duplicate in new[] { false, true })
        {
            var trace = new List<int>();
            var pairs = ids.Select(i => KeyValuePair.Create(new ObservedKey(duplicate ? i % 67 : i, trace), i)).ToArray();
            var expected = OriginalMap(pairs);
            var expectedCalls = trace.ToArray();
            trace.Clear();
            var actual = LuminPackCollectionAccess.CreateConcurrentDictionary(pairs, pairs.Length);
            Assert.Equal(expectedCalls, trace);
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }
        var withNull = ids.Select(i => KeyValuePair.Create(i == 75 ? null! : i.ToString(), (object?)null)).ToArray();
        Assert.Equal(Assert.Throws<ArgumentNullException>(() => OriginalMap(withNull)).ParamName,
            Assert.Throws<ArgumentNullException>(() => LuminPackCollectionAccess.CreateConcurrentDictionary(withNull, withNull.Length)).ParamName);
    }

    /// <summary>Checks the constructed map after publication and mutation.</summary>
    /// <typeparam name="TKey">The closed key type.</typeparam>
    /// <typeparam name="TValue">The closed value type.</typeparam>
    /// <param name="pairs">The parsed pairs.</param>
    private static void CheckMap<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs) where TKey : notnull
    {
        var expected = OriginalMap(pairs);
        var actual = LuminPackCollectionAccess.CreateConcurrentDictionary(pairs, pairs.Length);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        foreach (var pair in pairs)
        {
            Assert.True(actual.TryRemove(pair.Key, out var value));
            Assert.Equal(pair.Value, value);
            Assert.True(actual.TryAdd(pair.Key, value));
        }
        Assert.Equal(expected.Count, actual.Count);
    }

    /// <summary>Reproduces the previous construction, including its duplicate exception filter.</summary>
    /// <typeparam name="TKey">The closed key type.</typeparam>
    /// <typeparam name="TValue">The closed value type.</typeparam>
    /// <param name="pairs">The staged key/value entries.</param>
    /// <returns>The framework reference result.</returns>
    private static ConcurrentDictionary<TKey, TValue> OriginalMap<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs) where TKey : notnull
    {
        var seen = new HashSet<TKey>();
        try { return new ConcurrentDictionary<TKey, TValue>(Environment.ProcessorCount, new ArraySegment<KeyValuePair<TKey, TValue>>(pairs), null); }
        catch (ArgumentException) when (pairs.Any(pair => pair.Key is not null && !seen.Add(pair.Key)))
        {
            var map = new ConcurrentDictionary<TKey, TValue>(Environment.ProcessorCount, pairs.Length);
            foreach (var pair in pairs) map.TryAdd(pair.Key, pair.Value);
            return map;
        }
    }

    /// <summary>Records every comparison and places distinct keys in a small number of buckets.</summary>
    private sealed class ObservedKey(int id, List<int> trace) : IEquatable<ObservedKey>
    {
        private readonly int _id = id;

        /// <summary>Records the hash callback.</summary>
        /// <returns>A deliberately colliding hash.</returns>
        public override int GetHashCode() { trace.Add(-1 - _id); return _id % 29; }

        /// <summary>Records key comparison order.</summary>
        /// <param name="other">The lookup key.</param>
        /// <returns>Whether both ids match.</returns>
        public bool Equals(ObservedKey? other) { trace.Add(_id * 1000 + (other?._id ?? 999)); return other?._id == _id; }

        /// <summary>Compares the boxed key.</summary>
        /// <param name="obj">The possible key.</param>
        /// <returns>Whether its id matches.</returns>
        public override bool Equals(object? obj) => obj is ObservedKey other && Equals(other);
    }

    /// <summary>Checks that records crossing the reusable buffer's growth points keep the bytes of the allocating entry.</summary>
    /// <remarks>Each record is several times the initial native capacity, so the capacity and collection-threshold growth
    /// refreshes the cursor fields more than once within one operation.</remarks>
    [Fact]
    public void RecordsCrossingBufferGrowthKeepTheirBytes()
    {
        var map = new Dictionary<int, int>();
        for (int i = 0; i < 40_000; i++) map[i] = i * 3;
        var sparse = new Dictionary<int, int>(map);
        for (int i = 0; i < 40_000; i += 7) sparse.Remove(i);
        var set = new HashSet<int>(Enumerable.Range(0, 40_000));
        var texts = Enumerable.Range(0, 20_000).Select(i => new string((char)('a' + i % 26), i % 37)).ToList();
        var sorted = new SortedSet<int>(Enumerable.Range(0, 40_000));

        using var buffer = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(map, buffer);
        Assert.Equal(LuminPackSerializer.Serialize(map), buffer.ToArrayAndReset());
        LuminPackSerializer.Serialize(sparse, buffer);
        Assert.Equal(LuminPackSerializer.Serialize(sparse), buffer.ToArrayAndReset());
        LuminPackSerializer.Serialize(set, buffer);
        Assert.Equal(LuminPackSerializer.Serialize(set), buffer.ToArrayAndReset());
        LuminPackSerializer.Serialize(texts, buffer);
        byte[] textBytes = buffer.ToArrayAndReset();
        Assert.Equal(LuminPackSerializer.Serialize(texts), textBytes);
        LuminPackSerializer.Serialize(sorted, buffer);
        Assert.Equal(LuminPackSerializer.Serialize(sorted), buffer.ToArrayAndReset());

        List<string>? read = null;
        LuminPackSerializer.Deserialize(textBytes.AsSpan(), ref read);
        Assert.Equal(texts, read);
        Dictionary<int, int>? readMap = null;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(sparse).AsSpan(), ref readMap);
        Assert.Equal(sparse.OrderBy(p => p.Key), readMap!.OrderBy(p => p.Key));
    }

    /// <summary>Checks that every probed family is located on the test runtime and that the hash-table entries are recognized.</summary>
    [Fact]
    public void ProbedLayoutsAreLocated()
    {
        foreach (int offset in new[]
                 {
                     LuminCollectionLayouts.ListLayout.Items, LuminCollectionLayouts.ListLayout.Size, LuminCollectionLayouts.StackLayout.Array, LuminCollectionLayouts.StackLayout.Size,
                     LuminCollectionLayouts.QueueLayout.Array, LuminCollectionLayouts.QueueLayout.Head, LuminCollectionLayouts.QueueLayout.Tail, LuminCollectionLayouts.QueueLayout.Size,
                     LuminCollectionLayouts.HashSetLayout.Buckets, LuminCollectionLayouts.HashSetLayout.Entries, LuminCollectionLayouts.HashSetLayout.Count,
                     LuminCollectionLayouts.HashSetLayout.FreeList, LuminCollectionLayouts.HashSetLayout.Version, LuminCollectionLayouts.HashSetLayout.Comparer,
                     LuminCollectionLayouts.DictionaryLayout.Buckets, LuminCollectionLayouts.DictionaryLayout.Entries, LuminCollectionLayouts.DictionaryLayout.Count,
                     LuminCollectionLayouts.DictionaryLayout.FreeCount, LuminCollectionLayouts.DictionaryLayout.Version, LuminCollectionLayouts.DictionaryLayout.Comparer,
                     LuminCollectionLayouts.BitArrayLayout.Array, LuminCollectionLayouts.BitArrayLayout.Length, LuminCollectionLayouts.CollectionLayout.Items,
                     LuminCollectionLayouts.ObservableLayout.Items, LuminCollectionLayouts.ReadOnlyLayout.List,
                     LuminCollectionLayouts.ReadOnlyObservableLayout.List, LuminCollectionLayouts.BuilderLayout.Items, LuminCollectionLayouts.BuilderLayout.Size
                 })
            Assert.True(offset >= 0);
        Assert.True(LuminPackMarshal.HashSetView<int>.Recognized);
        Assert.True(LuminPackMarshal.HashSetView<string>.Recognized);
        Assert.True(LuminPackMarshal.DictionaryView<int, string>.Recognized);
        Assert.True(LuminPackMarshal.DictionaryView<string, long>.Recognized);
    }

    /// <summary>Checks the probed fields against the collections' public state.</summary>
    [Fact]
    public void ProbedFieldsHoldThePublicState()
    {
        var list = new List<int> { 1, 2, 3 };
        Assert.Equal(3, LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Size));
        var queue = new Queue<int>(new[] { 4, 5 });
        queue.Dequeue();
        Assert.Equal(1, LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Size));
        Assert.Equal(1, LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Head));
        var set = new HashSet<string> { "a", "b" };
        var view = LuminPackMarshal.GetHashSetView(set);
        Assert.Equal(2, view._count);
        Assert.True(view._comparer is null || view._comparer.Equals("a", "a"));
        int version = view._version;
        set.Add("c");
        Assert.NotEqual(version, view._version);
        set.Remove("a");
        Assert.Equal(1, view._freeCount);
        var dictionary = new Dictionary<int, string> { [1] = "x" };
        var dictionaryView = LuminPackMarshal.GetDictionaryView(dictionary);
        Assert.Equal(1, dictionaryView._count);
        Assert.Equal(1, dictionaryView._entries[0].Key);
        Assert.Equal("x", dictionaryView._entries[0].Value);
    }

    /// <summary>Checks round trips of the tree-backed collections with raw and reference elements.</summary>
    [Fact]
    public void TreeCollectionsRoundTrip()
    {
        var ints = Enumerable.Range(-50, 300).ToArray();
        var strings = ints.Select(i => "s" + i).ToArray();
        var pairs = ints.Select(i => new KeyValuePair<int, string>(i, "v" + i)).ToArray();

        foreach (int count in new[] { 0, 1, 2, 300 })
        {
            Check(new SortedSet<int>(ints.Take(count)));
            Check(new SortedSet<string>(strings.Take(count), StringComparer.Ordinal), ordinal: true);
            Check(ImmutableSortedSet.CreateRange(ints.Take(count)));
            Check(ImmutableHashSet.CreateRange(ints.Take(count)));
            Check(ImmutableHashSet.CreateRange(strings.Take(count)));
            Check(new SortedDictionary<int, string>(pairs.Take(count).ToDictionary(p => p.Key, p => p.Value)));
            Check(ImmutableSortedDictionary.CreateRange(pairs.Take(count)));
            Check(ImmutableDictionary.CreateRange(pairs.Take(count)));
        }
    }

    /// <summary>Checks that input the one-pass builds cannot take produces the collections of the original construction.</summary>
    [Fact]
    public void UnorderedDuplicateAndCollidingInputUseTheOriginalConstruction()
    {
        // Sets share the count-prefixed element record of a list, so a list supplies unordered and duplicate elements.
        byte[] unordered = LuminPackSerializer.Serialize(new List<int> { 5, 3, 3, 9, -1 });
        ImmutableHashSet<int>? hashSet = null;
        LuminPackSerializer.Deserialize(unordered.AsSpan(), ref hashSet);
        Assert.True(hashSet!.SetEquals(new[] { 5, 3, 9, -1 }));
        Assert.Equal(4, hashSet.Count);
        ImmutableSortedSet<int>? sortedSet = null;
        LuminPackSerializer.Deserialize(unordered.AsSpan(), ref sortedSet);
        Assert.Equal(new[] { -1, 3, 5, 9 }, sortedSet!);

        // Hash order of strings is not key order, which a sorted dictionary must rebuild.
        var source = ImmutableDictionary.CreateRange(Enumerable.Range(0, 64).Select(i => new KeyValuePair<string, int>("k" + i, i)));
        byte[] hashOrdered = LuminPackSerializer.Serialize(source);
        ImmutableSortedDictionary<string, int>? sorted = null;
        LuminPackSerializer.Deserialize(hashOrdered.AsSpan(), ref sorted);
        Assert.Equal(source.OrderBy(p => p.Key, Comparer<string>.Default), sorted!);

        var colliding = Enumerable.Range(0, 40).Select(i => new CollidingKey { Value = i }).ToArray();
        byte[] collidingBytes = LuminPackSerializer.Serialize(ImmutableHashSet.CreateRange(colliding));
        ImmutableHashSet<CollidingKey>? collidingSet = null;
        LuminPackSerializer.Deserialize(collidingBytes.AsSpan(), ref collidingSet);
        Assert.True(collidingSet!.SetEquals(colliding));
        Assert.Contains(new CollidingKey { Value = 39 }, collidingSet);

        var collidingPairs = ImmutableDictionary.CreateRange(colliding.Select(k => new KeyValuePair<CollidingKey, int>(k, k.Value)));
        byte[] collidingPairBytes = LuminPackSerializer.Serialize(collidingPairs);
        ImmutableDictionary<CollidingKey, int>? collidingDictionary = null;
        LuminPackSerializer.Deserialize(collidingPairBytes.AsSpan(), ref collidingDictionary);
        Assert.Equal(17, collidingDictionary![new CollidingKey { Value = 17 }]);
        Assert.Equal(40, collidingDictionary.Count);
    }

    /// <summary>Checks that duplicate keys still throw and that a reused sorted dictionary keeps its comparer.</summary>
    [Fact]
    public void DuplicateKeysThrowAndReusedComparersAreKept()
    {
        // Sorted and hash dictionaries share the count-prefixed key/value record.
        var duplicate = new ImmutableSortedDictionaryDuplicateSource();
        byte[] bytes = duplicate.Bytes;
        ImmutableSortedDictionary<int, string>? sorted = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref sorted));
        ImmutableDictionary<int, string>? hashed = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref hashed));
        SortedDictionary<int, string>? mutable = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref mutable));

        var payload = LuminPackSerializer.Serialize(new SortedDictionary<int, string> { [1] = "a", [2] = "b", [3] = "c" });
        var descending = new SortedDictionary<int, string>(Comparer<int>.Create((a, b) => b.CompareTo(a))) { [9] = "z" };
        var reused = descending;
        LuminPackSerializer.Deserialize(payload.AsSpan(), ref reused);
        Assert.Same(descending, reused);
        Assert.Equal(new[] { 3, 2, 1 }, reused!.Keys);
        reused.Add(0, "d");
        Assert.Equal(0, reused.Keys.Last());
    }

    /// <summary>Checks linked lists linked in one pass, reused lists and the probed node fields.</summary>
    [Fact]
    public void LinkedListsLinkTheirNodes()
    {
        foreach (int count in new[] { 0, 1, 2, 500 })
        {
            var value = new LinkedList<int>(Enumerable.Range(10, count));
            byte[] bytes = LuminPackSerializer.Serialize(value);
            LinkedList<int>? copy = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
            Assert.Equal(value, copy!);
            Assert.Equal(value.Reverse(), copy!.Reverse());
            if (count == 0) continue;
            Assert.Same(copy, copy.First!.List);
            Assert.Same(copy.First, copy.Last!.Next ?? copy.First);
            copy.AddFirst(-1);
            copy.AddLast(-2);
            copy.Remove(copy.Find(10)!);
            Assert.Equal(count + 1, copy.Count);
            Assert.Equal(-1, copy.First!.Value);
            Assert.Equal(-2, copy.Last!.Value);
        }

        var strings = new LinkedList<string?>(new[] { "a", null, "c" });
        byte[] stringBytes = LuminPackSerializer.Serialize(strings);
        var reused = new LinkedList<string?>(new[] { "old" });
        var target = reused;
        LuminPackSerializer.Deserialize(stringBytes.AsSpan(), ref target);
        Assert.Same(reused, target);
        Assert.Equal(strings, target!);
    }

    /// <summary>Checks that a concurrent dictionary keeps the first pair of a repeated key and interface dictionaries still reject one.</summary>
    [Fact]
    public void RepeatedKeysKeepTheirOriginalRules()
    {
        byte[] bytes = new ImmutableSortedDictionaryDuplicateSource().Bytes;
        System.Collections.Concurrent.ConcurrentDictionary<int, string>? concurrent = null;
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref concurrent);
        Assert.Single(concurrent!);
        Assert.Equal("a", concurrent![7]);
        IDictionary<int, string>? dictionary = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(), ref dictionary));

        var source = new System.Collections.Concurrent.ConcurrentDictionary<int, string>(Enumerable.Range(0, 300).ToDictionary(i => i, i => "v" + i));
        byte[] sourceBytes = LuminPackSerializer.Serialize(source);
        System.Collections.Concurrent.ConcurrentDictionary<int, string>? copy = null;
        LuminPackSerializer.Deserialize(sourceBytes.AsSpan(), ref copy);
        Assert.Equal(source.OrderBy(p => p.Key), copy!.OrderBy(p => p.Key));
        Assert.True(copy.TryAdd(1000, "x"));
        Assert.False(copy.TryAdd(5, "y"));

        IDictionary<int, string> interfaceSource = Enumerable.Range(0, 100).ToDictionary(i => i, i => "w" + i);
        byte[] interfaceBytes = LuminPackSerializer.Serialize(interfaceSource);
        IDictionary<int, string>? interfaceCopy = null;
        LuminPackSerializer.Deserialize(interfaceBytes.AsSpan(), ref interfaceCopy);
        Assert.Equal(interfaceSource, interfaceCopy!);
        interfaceCopy!.Add(-1, "n");
        Assert.Equal("n", interfaceCopy[-1]);
    }

    /// <summary>Checks sorted lists written from and read into their own storage, with unordered and duplicate input.</summary>
    [Fact]
    public void SortedListsUseTheirStorage()
    {
        foreach (int count in new[] { 0, 1, 2, 400 })
        {
            var value = new SortedList<int, string>(Enumerable.Range(-5, count).ToDictionary(i => i * 3, i => "v" + i));
            byte[] bytes = LuminPackSerializer.Serialize(value);
            SortedList<int, string>? copy = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
            Assert.Equal(value, copy!);
            Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
            copy!.Add(int.MaxValue, "max");
            copy.Add(-1000, "min");
            Assert.Equal(-1000, copy.Keys[0]);
            Assert.Equal(count + 2, copy.Count);
        }

        // A hash dictionary's record has the same count-prefixed pairs in another order.
        var unordered = new Dictionary<int, string> { [9] = "c", [1] = "a", [5] = "b" };
        SortedList<int, string>? sorted = null;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(unordered).AsSpan(), ref sorted);
        Assert.Equal(new[] { 1, 5, 9 }, sorted!.Keys);
        SortedList<int, string>? duplicate = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(new ImmutableSortedDictionaryDuplicateSource().Bytes.AsSpan(), ref duplicate));
    }

    /// <summary>Checks paired, single and growing string-key records against scalar writes in storage order.</summary>
    [Fact]
    public void SortedListScalarKeysPreserveWriterWindows()
    {
        Check<LuminPackDefaultOptions>();
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackFixedOptions<LuminPackUtf16LengthOptions>>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            foreach (int count in new[] { 1, 2, 3, 17, 257 })
            {
                var entries = new SortedList<string, long>(count + 3, StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    int length = (i % 15) switch { 10 => 7, 11 => 17, 12 => 65, 13 => 4, _ => 8 + i % 9 };
                    entries.Add(i.ToString("D3").PadRight(length, i % 15 == 9 ? '\u4e2d' : '\u00e9'), long.MinValue + i);
                }
                Span<byte> raw = new byte[sizeof(int) + count * 256];
                var scalar = new global::LuminPack.Core.LuminPackWriter(ref raw);
                scalar.Write(count);
                foreach (var entry in entries)
                {
                    scalar.Write<TOptions>(entry.Key);
                    scalar.Write(entry.Value);
                }
                byte[] expected = raw[..scalar.Position].ToArray();
                Assert.Equal(expected, LuminPackSerializer.Serialize<SortedList<string, long>, TOptions>(entries));
                foreach (int capacity in new[] { expected.Length, expected.Length + 128 })
                {
                    byte[] bytes = Enumerable.Repeat((byte)0xa3, capacity + 2).ToArray();
                    Span<byte> window = bytes.AsSpan(1, capacity);
                    var writer = new global::LuminPack.Core.LuminPackWriter(ref window);
                    LuminPackSerializer.Serialize<SortedList<string, long>, TOptions>(ref writer, entries);
                    Assert.Equal(expected.Length, writer.Position);
                    Assert.True(window[..writer.Position].SequenceEqual(expected));
                    Assert.Equal((byte)0xa3, bytes[0]);
                    Assert.False(bytes.AsSpan(1 + writer.Position).ContainsAnyExcept((byte)0xa3));
                }
            }
        }
    }

    /// <summary>Declines unsupported profiles and incomplete storage before writing either half of a record.</summary>
    [Fact]
    public void SortedListScalarKeyRunRejectsIncompleteStorage()
    {
        byte[] bytes = Enumerable.Repeat((byte)0xa3, 128).ToArray();
        Span<byte> window = bytes;
        var writer = new global::LuminPack.Core.LuminPackWriter(ref window);
        string[] keys = { "abcdefgh", "ijklmnop" };
        int[] values = { 3, 7 };
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf16LengthOptions, int>(keys, values, -1));
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf16LengthOptions, int>(keys, values[..1], 2));
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf16LengthOptions, int>(keys[..1], values, 2));
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf16LengthOptions, Guid>(keys, new Guid[2], 2));
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf8LengthOptions, int>(keys, values, 2));
        Assert.False(writer.TryWriteStringKeyRuns<LuminPackUtf16TokenOptions, int>(keys, values, 2));
        Assert.Equal(0, writer.Position);
        Assert.False(window.ContainsAnyExcept((byte)0xa3));
    }

    /// <summary>Checks the string-key object wire through bounded and per-member sorted-list writes.</summary>
    [Fact]
    public void SortedListObjectWritesKeepWireAcrossWriterWindows()
    {
        var source = new SortedList<string, SortedListWritePayload>(StringComparer.Ordinal)
        {
            ["first"] = new() { Id = 17, Text = "left" },
            [new string('\u00e9', 71)] = new() { Id = -6, Text = "wide key" },
            ["\u4e2d"] = new() { Id = 53, Text = "\u6587" }
        };
        byte[] expected = LuminPackSerializer.Serialize(new Dictionary<string, SortedListWritePayload>(source, StringComparer.Ordinal));
        Assert.Equal(expected, LuminPackSerializer.Serialize(source));

        using var output = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(source, output);
        Assert.Equal(expected, output.GetSpan().ToArray());

        foreach (int capacity in new[] { expected.Length, expected.Length + 128 })
        {
            var bytes = new byte[capacity + 2];
            bytes.AsSpan().Fill(0xa3);
            Span<byte> window = bytes.AsSpan(1, capacity);
            var writer = new global::LuminPack.Core.LuminPackWriter(ref window);
            LuminPackSerializer.Serialize<SortedList<string, SortedListWritePayload>, LuminPackUtf16LengthOptions>(ref writer, source);
            Assert.Equal(expected.Length, writer.Position);
            Assert.Equal(expected, window[..writer.Position].ToArray());
            Assert.Equal((byte)0xa3, bytes[0]);
            Assert.Equal((byte)0xa3, bytes[^1]);
        }
    }

#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Retains equal strings, accepts changed elements and publishes only complete heap entries on failure.</summary>
    [Fact]
    public void PriorityQueueRetainsMatchingStringsAcrossRefills()
    {
        var first = new string('a', 8);
        var second = new string('b', 8);
        var target = new PriorityQueue<string, int>(new[] { (first, 1), (second, 2) });
        var alias = target;
        var incoming = new PriorityQueue<string, int>(new[] { (new string('a', 8), 3), ("changed", 4) });
        byte[] bytes = LuminPackSerializer.Serialize(incoming);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
        Assert.Same(alias, target);
        Assert.Equal(1, target.Count);
        Assert.Same(first, target.Peek());
        target.Enqueue(second, 2);
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(alias, target);
        Assert.Equal("aaaaaaaa", target.Dequeue());
        Assert.Equal("changed", target.Dequeue());
    }
#endif

    /// <summary>Checks priority queues written from their heap array and rebuilt by one heapify, and the read-only wrappers.</summary>
    [Fact]
    public void HeapsAndReadOnlyWrappersRoundTrip()
    {
        var random = new Random(7);
        var queue = new PriorityQueue<string, int>();
        for (int i = 0; i < 300; i++) queue.Enqueue("e" + i, random.Next(1000));
        byte[] bytes = LuminPackSerializer.Serialize(queue);
        PriorityQueue<string, int>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        var expected = new List<int>();
        while (queue.TryDequeue(out _, out int priority)) expected.Add(priority);
        var actual = new List<int>();
        while (copy!.TryDequeue(out _, out int priority)) actual.Add(priority);
        Assert.Equal(expected, actual);

        var reused = new PriorityQueue<string, int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        reused.Enqueue("old", 1);
        var target = reused;
        byte[] small = LuminPackSerializer.Serialize(new PriorityQueue<string, int>(new[] { ("a", 1), ("b", 5), ("c", 3) }));
        LuminPackSerializer.Deserialize(small.AsSpan(), ref target);
        Assert.Same(reused, target);
        Assert.Equal("b", target!.Dequeue());

        var observable = new System.Collections.ObjectModel.ReadOnlyObservableCollection<int>(new System.Collections.ObjectModel.ObservableCollection<int>(Enumerable.Range(0, 200)));
        byte[] observableBytes = LuminPackSerializer.Serialize(observable);
        System.Collections.ObjectModel.ReadOnlyObservableCollection<int>? observableCopy = null;
        LuminPackSerializer.Deserialize(observableBytes.AsSpan(), ref observableCopy);
        Assert.Equal(observable, observableCopy!);
        Assert.Equal(observableBytes, LuminPackSerializer.Serialize(observableCopy));

        var readOnly = new System.Collections.ObjectModel.ReadOnlyDictionary<int, string>(Enumerable.Range(0, 100).ToDictionary(i => i, i => "r" + i));
        byte[] readOnlyBytes = LuminPackSerializer.Serialize(readOnly);
        System.Collections.ObjectModel.ReadOnlyDictionary<int, string>? readOnlyCopy = null;
        LuminPackSerializer.Deserialize(readOnlyBytes.AsSpan(), ref readOnlyCopy);
        Assert.Equal(readOnly, readOnlyCopy!);
        Assert.Equal("r42", readOnlyCopy![42]);
    }

    /// <summary>Round-trips a sorted set and checks order, membership and later mutation.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="ordinal">The position of the item.</param>
    private static void Check<T>(SortedSet<T> value, bool ordinal = false)
    {
        TestProfileSerializer.RegisterTestProfile<SortedSet<T>, LuminPackDefaultOptions>();
        byte[] bytes = LuminPackSerializer.Serialize(value);
        Assert.Equal(EnumerationRecord(value), bytes.Length);
        SortedSet<T>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        if (!ordinal) Assert.Equal(value, copy!);
        else Assert.True(copy!.SetEquals(value));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(new SortedSet<T>(copy!, value.Comparer)));
    }

    /// <summary>Round-trips an immutable sorted set and checks that the built tree answers indexing and mutation.</summary>
    /// <param name="value">The value.</param>
    private static void Check(ImmutableSortedSet<int> value)
    {
        byte[] bytes = LuminPackSerializer.Serialize(value);
        ImmutableSortedSet<int>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.Equal(value, copy!);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        if (value.Count > 1)
        {
            Assert.Equal(value[value.Count / 2], copy![value.Count / 2]);
            Assert.Equal(value.Count + 1, copy.Add(int.MaxValue).Count);
            Assert.Equal(value.Count - 1, copy.Remove(value[0]).Count);
        }
    }

    /// <summary>Round-trips an immutable hash set and checks membership and mutation.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="value">The value.</param>
    private static void Check<T>(ImmutableHashSet<T> value) where T : notnull
    {
        TestProfileSerializer.RegisterTestProfile<ImmutableHashSet<T>, LuminPackDefaultOptions>();
        byte[] bytes = LuminPackSerializer.Serialize(value);
        ImmutableHashSet<T>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.True(copy!.SetEquals(value));
        Assert.Equal(value.Count, copy.Count);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        foreach (var item in value.Take(3))
        {
            Assert.Contains(item, copy);
            Assert.DoesNotContain(item, copy.Remove(item));
        }
    }

    /// <summary>Round-trips a sorted dictionary and checks lookup and mutation.</summary>
    /// <param name="value">The value.</param>
    private static void Check(SortedDictionary<int, string> value)
    {
        byte[] bytes = LuminPackSerializer.Serialize(value);
        SortedDictionary<int, string>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.Equal(value, copy!);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        if (value.Count > 0)
        {
            int key = value.Keys.ElementAt(value.Count / 2);
            Assert.Equal(value[key], copy![key]);
            Assert.True(copy.Remove(key));
            copy.Add(key, "again");
            copy.Add(int.MinValue, "min");
            Assert.Equal(int.MinValue, copy.Keys.First());
            Assert.Equal(value.Count + 1, copy.Count);
        }
    }

    /// <summary>Round-trips an immutable sorted dictionary and checks lookup and mutation.</summary>
    /// <param name="value">The value.</param>
    private static void Check(ImmutableSortedDictionary<int, string> value)
    {
        byte[] bytes = LuminPackSerializer.Serialize(value);
        ImmutableSortedDictionary<int, string>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.Equal(value, copy!);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        if (value.Count > 0)
        {
            var first = value.First();
            Assert.Equal(first.Value, copy![first.Key]);
            Assert.Equal(value.Count - 1, copy.Remove(first.Key).Count);
            Assert.Equal(value.Count + 1, copy.Add(int.MaxValue, "max").Count);
        }
    }

    /// <summary>Round-trips an immutable dictionary and checks lookup and mutation.</summary>
    /// <param name="value">The value.</param>
    private static void Check(ImmutableDictionary<int, string> value)
    {
        byte[] bytes = LuminPackSerializer.Serialize(value);
        ImmutableDictionary<int, string>? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy));
        Assert.Equal(value.Count, copy!.Count);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
        foreach (var pair in value.Take(3))
        {
            Assert.Equal(pair.Value, copy[pair.Key]);
            Assert.False(copy.Remove(pair.Key).ContainsKey(pair.Key));
        }
    }

    /// <summary>Gets the width of a count-prefixed record of four-byte or string elements.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    private static int EnumerationRecord<T>(SortedSet<T> value)
    {
        if (typeof(T) == typeof(int)) return 4 + value.Count * 4;
        TestProfileSerializer.RegisterTestProfile<List<T>, LuminPackDefaultOptions>();
        return LuminPackSerializer.Serialize(value.ToList()).Length;
    }

    /// <summary>Writes a dictionary record whose key repeats.</summary>
    private sealed class ImmutableSortedDictionaryDuplicateSource
    {
        internal readonly byte[] Bytes;

        /// <summary>Joins two single-pair records into one record with a repeated key.</summary>
        internal ImmutableSortedDictionaryDuplicateSource()
        {
            // Two single-pair records joined into one count-prefixed record of two pairs with the same key and different values;
            // the immutable builders accept a repeated key only with an equal value.
            byte[] one = LuminPackSerializer.Serialize(new SortedDictionary<int, string> { [7] = "a" });
            byte[] two = LuminPackSerializer.Serialize(new SortedDictionary<int, string> { [7] = "b" });
            Bytes = new byte[one.Length + two.Length - 4];
            BitConverter.TryWriteBytes(Bytes.AsSpan(0, 4), 2);
            one.AsSpan(4).CopyTo(Bytes.AsSpan(4));
            two.AsSpan(4).CopyTo(Bytes.AsSpan(one.Length));
        }
    }
}

/// <summary>A key whose hash codes collide in pairs.</summary>
[LuminPackable]
public partial struct CollidingKey : IEquatable<CollidingKey>
{
    /// <summary>Stores the value.</summary>
    public int Value;

    /// <inheritdoc />
    public readonly bool Equals(CollidingKey other) => Value == other.Value;
    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is CollidingKey other && Equals(other);
    /// <inheritdoc />
    public override readonly int GetHashCode() => Value / 2;
}

/// <summary>An ordinary positional object for sorted-list entry writes.</summary>
[LuminPackable]
public sealed partial class SortedListWritePayload
{
    /// <summary>The fixed entry field.</summary>
    public int Id;

    /// <summary>The entry's text.</summary>
    public string Text = "";
}
