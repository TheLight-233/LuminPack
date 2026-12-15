#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Buffers;
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks binary concurrent dictionary reuse that reads pairs over the existing keys and values.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentDictionaryRefillReuseTest
{
    /// <summary>Ordered scalar and bulk refills must preserve the incoming floating-point representation.</summary>
    /// <param name="count">The number of pairs in the record.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(16)]
    public void OrderedRefillPreservesSignedZeroAndNaNPayloads(int count)
    {
        var source = new ConcurrentDictionary<int, double>(1, 31);
        var target = new ConcurrentDictionary<int, double>(1, 31);
        for (int key = 0; key < count; key++)
        {
            source[key] = key == 0 ? -0d : BitConverter.Int64BitsToDouble(0x7ff8000000000000L + key);
            target[key] = key == 0 ? 0d : double.NaN;
        }
        var original = target;
        byte[] wire = LuminPackSerializer.Serialize(source);
        LuminPackSerializer.Deserialize(wire, ref target);

        Assert.Same(original, target);
        foreach (var pair in source)
            Assert.Equal(BitConverter.DoubleToInt64Bits(pair.Value), BitConverter.DoubleToInt64Bits(target![pair.Key]));
    }

    /// <summary>A struct containing references can also have equal but differently represented fields.</summary>
    [Fact]
    public void OrderedRefillPublishesManagedStructs()
    {
        var source = new ConcurrentDictionary<int, KeyValuePair<string, double>> { [0] = new("key", -0d) };
        var target = new ConcurrentDictionary<int, KeyValuePair<string, double>> { [0] = new("key", 0d) };

        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);

        Assert.Equal("key", target![0].Key);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(target[0].Value));
    }

    /// <summary>A later occurrence must not deserialize over the first occurrence's retained object.</summary>
    /// <param name="matchingCount">Whether the first pair matches the ordered prefix.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateObjectKeysKeepTheFirstValue(bool matchingCount)
    {
        var source = new ConcurrentDictionary<int, ConcurrentRefillItem>(1, 31)
        {
            [0] = new() { Id = 10 },
            [1] = new() { Id = 20 }
        };
        byte[] wire = LuminPackSerializer.Serialize(source);
        int pairWidth = (wire.Length - sizeof(int)) / 2;
        wire.AsSpan(sizeof(int), sizeof(int)).CopyTo(wire.AsSpan(sizeof(int) + pairWidth));
        var first = source.First();
        var retained = new ConcurrentRefillItem { Id = -1 };
        var target = new ConcurrentDictionary<int, ConcurrentRefillItem>(1, 31) { [first.Key] = retained };
        if (matchingCount)
            target[2] = new() { Id = -2 };

        LuminPackSerializer.Deserialize(wire, ref target);

        Assert.Same(retained, Assert.Single(target!).Value);
        Assert.Equal(first.Value.Id, retained.Id);
    }

    /// <summary>Large staged refills protect both the initial prefix and objects reused later in the record.</summary>
    [Fact]
    public void LateDuplicatesCannotOverwriteStagedObjects()
    {
        var source = new ConcurrentDictionary<int, ConcurrentRefillItem>(1, 37);
        var target = new ConcurrentDictionary<int, ConcurrentRefillItem>(1, 37);
        for (int i = 0; i < 32; i++)
        {
            source[i] = new() { Id = i + 100 };
            target[i] = new() { Id = -1 };
        }
        target[32] = new() { Id = -2 };
        var ordered = source.ToArray();
        var retained = target.ToDictionary(pair => pair.Key, pair => pair.Value);
        byte[] wire = LuminPackSerializer.Serialize(source);
        int width = (wire.Length - sizeof(int)) / source.Count;
        foreach (int index in new[] { 0, 15 })
            wire.AsSpan(sizeof(int) + index * width, sizeof(int)).CopyTo(wire.AsSpan(sizeof(int) + (index + 16) * width));

        LuminPackSerializer.Deserialize(wire, ref target);

        Assert.Equal(30, target!.Count);
        foreach (var pair in ordered.Take(16))
        {
            Assert.Same(retained[pair.Key], target[pair.Key]);
            Assert.Equal(pair.Value.Id, target[pair.Key].Id);
        }
    }

    /// <summary>The destination comparer can collapse distinct incoming keys onto one retained object.</summary>
    [Fact]
    public void EquivalentObjectKeysKeepTheFirstValue()
    {
        var source = new ConcurrentDictionary<string, ConcurrentRefillItem>
        {
            ["name"] = new() { Id = 10 },
            ["NAME"] = new() { Id = 20 }
        };
        var retained = new ConcurrentRefillItem { Id = -1 };
        var target = new ConcurrentDictionary<string, ConcurrentRefillItem>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = retained
        };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);

        Assert.Same(retained, Assert.Single(target!).Value);
        Assert.Equal(source.First().Value.Id, retained.Id);
    }

    /// <summary>Keeps the dictionary, its keys and its value objects in enumeration order, allocating only the enumerator.</summary>
    [Fact]
    public void RepeatedInputKeepsKeysAndValues()
    {
        // Small consecutive integer keys occupy their own buckets, so both dictionaries enumerate in key order.
        var source = new ConcurrentDictionary<int, ConcurrentRefillItem>(
            Enumerable.Range(0, 200).Select(index => KeyValuePair.Create(index, new ConcurrentRefillItem { Id = index })));
        byte[] wire = LuminPackSerializer.Serialize(source);
        ConcurrentDictionary<int, ConcurrentRefillItem>? target = null;
        LuminPackSerializer.Deserialize(wire, ref target);
        var alias = target;
        var item = target![7];
        LuminPackSerializer.Deserialize(wire, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        LuminPackSerializer.Deserialize(wire, ref target);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(alias, target);
        Assert.Same(item, target![7]);
        Assert.Equal(source.Select(pair => (pair.Key, pair.Value.Id)).OrderBy(pair => pair.Key),
            target.Select(pair => (pair.Key, pair.Value.Id)).OrderBy(pair => pair.Key));
        Assert.True(allocated < 256, "allocated " + allocated);

        var single = new ConcurrentDictionary<string, ConcurrentRefillItem>();
        single["only"] = new ConcurrentRefillItem { Id = 1 };
        var singleTarget = new ConcurrentDictionary<string, ConcurrentRefillItem>();
        string key = new string('o', 1) + "nly";
        singleTarget[key] = new ConcurrentRefillItem { Id = 2 };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(single), ref singleTarget);
        Assert.Same(key, singleTarget!.Keys.Single());
        Assert.Equal(1, singleTarget[key].Id);

        var strings = new ConcurrentDictionary<int, string>(Enumerable.Range(0, 100).Select(index => KeyValuePair.Create(index, "v" + index)));
        byte[] stringWire = LuminPackSerializer.Serialize(strings);
        var stringTarget = new ConcurrentDictionary<int, string>(strings);
        string value = stringTarget[42];
        LuminPackSerializer.Deserialize(stringWire, ref stringTarget);
        Assert.Same(value, stringTarget[42]);
        Assert.Equal(strings.OrderBy(pair => pair.Key), stringTarget.OrderBy(pair => pair.Key));
    }

    /// <summary>Adds, updates and removes keys for changed key sets and enumeration orders, reusing values by key.</summary>
    [Fact]
    public void ChangedKeysAndOrdersMatchTheRecord()
    {
        foreach ((int existingFirst, int existingCount, int incomingFirst, int incomingCount) in new[]
                 { (0, 5, 2, 6), (0, 6, 0, 3), (0, 3, 0, 6), (0, 4, 10, 4), (0, 40, 0, 40), (0, 40, 1, 40) })
        {
            // A large source capacity enumerates in another bucket order than the default-sized target.
            var source = new ConcurrentDictionary<string, ConcurrentRefillItem>(1, 1009);
            for (int index = incomingFirst; index < incomingFirst + incomingCount; index++)
                source["key-" + index] = new ConcurrentRefillItem { Id = index };
            var target = new ConcurrentDictionary<string, ConcurrentRefillItem>();
            for (int index = existingFirst; index < existingFirst + existingCount; index++)
                target["key-" + index] = new ConcurrentRefillItem { Id = -index };
            var old = target.ToDictionary(pair => pair.Key, pair => pair.Value);

            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
            AssertContents(source, target!);
            foreach (var pair in target!)
            {
                if (old.TryGetValue(pair.Key, out var previous))
                    Assert.Same(previous, pair.Value);
            }
            Assert.True(target.TryAdd("late", new ConcurrentRefillItem()));
        }
    }

    /// <summary>Returns the staging lease after a user failure and preserves updates to existing values.</summary>
    [Fact]
    public void FailedObjectRefillReturnsStagingAndCanBeRetried()
    {
        byte[] wire = LuminPackSerializer.Serialize(CallbackMap(0, 1, 2, 3));
        var target = CallbackMap(0, 2, 3, 9);
        var original = target;
        var first = target[0];
        first.Id = -1;
        var staged = target[2];
        staged.Id = -2;
        var failure = new InvalidOperationException("The last value rejected the read.");
        var pool = ArrayPool<KeyValuePair<int, ConcurrentRefillCallbackItem>>.Shared;
        var expected = pool.Rent(4);
        pool.Return(expected, clearArray: true);
        bool expectedReturned = true;
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                ConcurrentRefillCallbackItem.AfterRead = item => { if (item.Id == 3) throw failure; };
                Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Deserialize(wire, ref target)));
                var returned = pool.Rent(4);
                expectedReturned = ReferenceEquals(expected, returned);
                try
                {
                    Assert.Same(expected, returned);
                    Assert.All(returned, pair => Assert.Null(pair.Value));
                }
                finally
                {
                    pool.Return(returned, clearArray: true);
                }
                Assert.Same(original, target);
                Assert.Same(first, target![0]);
                Assert.Equal(0, first.Id);
                Assert.Same(staged, target[2]);
                Assert.Equal(2, staged.Id);
                Assert.False(target.ContainsKey(1));
                Assert.True(target.ContainsKey(9));
            }

            ConcurrentRefillCallbackItem.AfterRead = null;
            LuminPackSerializer.Deserialize(wire, ref target);
            Assert.Same(original, target);
            Assert.Same(first, target![0]);
            Assert.Same(staged, target[2]);
            Assert.Equal(new[] { 0, 1, 2, 3 }, target.Keys.OrderBy(key => key));
            var returnedOnSuccess = pool.Rent(4);
            var simultaneous = pool.Rent(4);
            try
            {
                Assert.Same(expected, returnedOnSuccess);
                Assert.NotSame(returnedOnSuccess, simultaneous);
            }
            finally
            {
                if (!ReferenceEquals(returnedOnSuccess, simultaneous))
                    pool.Return(simultaneous, clearArray: true);
                pool.Return(returnedOnSuccess, clearArray: true);
            }
        }
        finally
        {
            ConcurrentRefillCallbackItem.AfterRead = null;
            if (!expectedReturned)
                pool.Return(expected, clearArray: true);
        }
    }

    /// <summary>Parallel reads can reenter the same generated formatter with independent staging.</summary>
    [Fact]
    public void ReentrantObjectRefillsKeepIndependentStaging()
    {
        byte[] outerWire = LuminPackSerializer.Serialize(CallbackMap(0, 1, 2, 3));
        byte[] innerWire = LuminPackSerializer.Serialize(CallbackMap(10, 11));
        using var overlap = new Barrier(2);
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, Refill, Refill);

        void Refill()
        {
            var outer = CallbackMap(0, 2, 3, 9);
            var inner = CallbackMap(10, 12, 13);
            var retained = inner[10];
            var failure = new InvalidOperationException("The nested value rejected the read.");
            bool rejectNested = true;
            ConcurrentRefillCallbackItem.AfterRead = item =>
            {
                if (item.Id == 11 && rejectNested)
                    throw failure;
                if (item.Id == 1)
                {
                    Assert.True(overlap.SignalAndWait(TimeSpan.FromSeconds(10)));
                    Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Deserialize(innerWire, ref inner)));
                    Assert.True(inner.ContainsKey(12));
                    Assert.False(inner.ContainsKey(11));
                    rejectNested = false;
                    LuminPackSerializer.Deserialize(innerWire, ref inner);
                }
            };
            try
            {
                LuminPackSerializer.Deserialize(outerWire, ref outer);
                Assert.Equal(new[] { 0, 1, 2, 3 }, outer!.Keys.OrderBy(key => key));
                Assert.Equal(new[] { 10, 11 }, inner!.Keys.OrderBy(key => key));
                Assert.Same(retained, inner[10]);
            }
            finally
            {
                ConcurrentRefillCallbackItem.AfterRead = null;
            }
        }
    }

    private static ConcurrentDictionary<int, ConcurrentRefillCallbackItem> CallbackMap(params int[] keys)
    {
        var map = new ConcurrentDictionary<int, ConcurrentRefillCallbackItem>(1, 31);
        foreach (int key in keys)
            map[key] = new ConcurrentRefillCallbackItem { Id = key };
        return map;
    }

    /// <summary>A truncated record throws and leaves a usable dictionary; an empty record clears it.</summary>
    [Fact]
    public void TruncatedAndEmptyRecords()
    {
        var source = new ConcurrentDictionary<int, string>(Enumerable.Range(0, 10).Select(index => KeyValuePair.Create(index, "v" + index)));
        byte[] wire = LuminPackSerializer.Serialize(source);
        var target = new ConcurrentDictionary<int, string>(Enumerable.Range(5, 10).Select(index => KeyValuePair.Create(index, "old")));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Equal(source.OrderBy(pair => pair.Key), target!.OrderBy(pair => pair.Key));

        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new ConcurrentDictionary<int, string>()), ref target);
        Assert.Empty(target!);
    }

    /// <summary>A repeated key keeps its first value, as a fresh read does.</summary>
    [Fact]
    public void RepeatedKeysMatchTheFreshRead()
    {
        var source = new ConcurrentDictionary<string, int>(new[] { KeyValuePair.Create("AA", 1), KeyValuePair.Create("BB", 2) });
        byte[] bytes = LuminPackSerializer.Serialize(source);
        byte[] key = LuminPackSerializer.Serialize("AA");
        int first = sizeof(int), second = first + key.Length + sizeof(int);
        Assert.Contains(bytes.AsSpan(second, key.Length).ToArray(), new[] { key, LuminPackSerializer.Serialize("BB") });
        bytes.AsSpan(first, key.Length).CopyTo(bytes.AsSpan(second));

        ConcurrentDictionary<string, int>? fresh = null;
        LuminPackSerializer.Deserialize(bytes, ref fresh);
        foreach (var existing in new[] { new[] { "AA", "BB" }, new[] { "CC" } })
        {
            var target = new ConcurrentDictionary<string, int>(existing.Select(name => KeyValuePair.Create(name, -1)));
            LuminPackSerializer.Deserialize(bytes, ref target);
            Assert.Equal(fresh!.OrderBy(pair => pair.Key), target!.OrderBy(pair => pair.Key));
        }
    }

    private static void AssertContents(ConcurrentDictionary<string, ConcurrentRefillItem> expected, ConcurrentDictionary<string, ConcurrentRefillItem> actual) =>
        Assert.Equal(expected.Select(pair => (pair.Key, pair.Value.Id)).OrderBy(pair => pair.Key, StringComparer.Ordinal),
            actual.Select(pair => (pair.Key, pair.Value.Id)).OrderBy(pair => pair.Key, StringComparer.Ordinal));
}

/// <summary>An ordinary value reused in place.</summary>
[LuminPackable]
public partial class ConcurrentRefillItem
{
    /// <summary>The identifier.</summary>
    public int Id;
}

/// <summary>A refill value that can run a caller-supplied callback after its fields are read.</summary>
[LuminPackable]
public sealed class ConcurrentRefillCallbackItem
{
    [ThreadStatic]
    internal static Action<ConcurrentRefillCallbackItem>? AfterRead;

    /// <summary>The identifier.</summary>
    public int Id;

    /// <summary>Invokes the registered callback for this read.</summary>
    [LuminPackOnDeserialized]
    public void OnRead() => AfterRead?.Invoke(this);
}
#endif
