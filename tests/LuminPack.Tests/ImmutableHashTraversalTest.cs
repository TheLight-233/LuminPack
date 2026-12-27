using System.Collections.Immutable;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Protects checked hash-tree copying across leaf shapes, collisions and element storage.</summary>
public sealed class ImmutableHashTraversalTest
{
    /// <summary>Checks signed traversal, verified prefixes and the indexed fallback for duplicates or unsorted keys.</summary>
    [Fact]
    public void OrderedIntegerSetsPreserveAllDefaultHashSemantics()
    {
        foreach (int count in new[] { 1, 2, 7, 8, 9, 15, 16, 17, 31, 32, 33, 127, 128, 255, 256, 257, 4097 })
        {
            var items = Enumerable.Range(-count / 2, count + 1).Select(i => 13 * i).ToArray();
            items[count - 1] = int.MaxValue;
            items[count] = 99;
            if (count > 1)
                items[0] = int.MinValue;
            Check(items, count);
            if (count < 2)
                continue;
            (items[0], items[1]) = (items[1], items[0]);
            Check(items, count);
            items[0] = items[1];
            Check(items, count);
        }

        static void Check(int[] items, int count)
        {
            var expected = ImmutableHashSet.CreateRange(items.Take(count));
            var actual = LuminTreeStorage.CreateFrameworkImmutableHashSet(items, count);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            var builder = actual.ToBuilder();
            builder.ExceptWith(items.Where((_, index) => index % 3 == 0));
            builder.Add(17);
            Assert.Equal(expected.Except(items.Where((_, index) => index % 3 == 0)).Add(17).ToArray(), builder.ToImmutable().ToArray());
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }
    }

    /// <summary>Preserves the collection's enumeration order with either distinct or colliding hash codes.</summary>
    /// <param name="count">The number of distinct items.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(31)]
    [InlineData(64)]
    [InlineData(1000)]
    public void SetOrderMatchesEnumeration(int count)
    {
        int[] values = Enumerable.Range(0, count).Select(index => index * 7919 - 50000).ToArray();
        foreach (var comparer in new IEqualityComparer<int>[] { EqualityComparer<int>.Default, new CollisionComparer() })
        {
            var set = ImmutableHashSet.CreateRange(comparer, Enumerable.Reverse(values));
            var output = new int[count + 2];
            output[0] = output[^1] = int.MinValue;
            LuminTreeStorage.CopyTo(set, output.AsSpan(1, count));
            Assert.Equal(set.ToArray(), output.AsSpan(1, count).ToArray());
            Assert.Equal(int.MinValue, output[0]);
            Assert.Equal(int.MinValue, output[^1]);
        }
    }

    /// <summary>Preserves distinct objects with equal fields, repeated references and a null collision bucket.</summary>
    [Fact]
    public void IdentityConstructionKeepsFirstOccurrences()
    {
        var first = new Payload(1);
        var second = new Payload(1);
        Payload?[] items = [first, null, first, second, null, new Payload(3)];
        foreach (int count in new[] { 2, 3, 5 })
        {
            if (!LuminTreeStorage.TryCreateIdentityImmutableHashSet(items, count, out var actual))
            {
                Assert.Null(actual);
                continue;
            }

            var expected = ImmutableHashSet.CreateRange(items.Take(count));
            Assert.Same(EqualityComparer<Payload?>.Default, actual.KeyComparer);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            Assert.Equal(expected.Count, actual.Count);
            Assert.True(actual.Remove(first).SetEquals(expected.Remove(first)));
            Assert.True(actual.Add(items[^1]).SetEquals(expected.Add(items[^1])));
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }

        Assert.False(LuminTreeStorage.TryCreateIdentityImmutableHashSet(items, 1, out _));
        Assert.False(LuminTreeStorage.TryCreateIdentityImmutableHashSet(new[] { "a", "a" }, 2, out _));
        Assert.False(LuminTreeStorage.TryCreateIdentityImmutableHashSet(new[] { new CollisionComparer(), new CollisionComparer() }, 2, out _));
    }

    /// <summary>Orders all four signed hash bytes and retains insertion order within repeated hash buckets.</summary>
    /// <param name="count">The live prefix around a sorting or lease boundary.</param>
    [Theory]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(256)]
    [InlineData(4096)]
    [InlineData(4097)]
    public void UnorderedHashesKeepCollisionOrder(int count)
    {
        var items = new long[count + 1];
        var builder = ImmutableHashSet.CreateBuilder<long>();
        var random = new Random(1913 + count);
        int[] special = [int.MaxValue, int.MinValue, -1, 0, 1, 0x12345678, -0x23456789];
        for (int i = 0; i < count; i++)
        {
            int hash = i % 3 == 0 ? special[(i / 3) % special.Length] : random.Next(int.MinValue, int.MaxValue);
            // Int64.GetHashCode combines the two halves with XOR. Vary the identity in a fixed bucket.
            items[i] = i % 11 == 10 ? items[i - 1] : ((long)i << 32) | unchecked((uint)(i ^ hash));
            builder.Add(items[i]);
        }
        items[count] = long.MaxValue;
        var before = (long[])items.Clone();
        var expected = builder.ToImmutable();
        var actual = LuminTreeStorage.CreateFrameworkImmutableHashSet(items, count);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        Assert.Equal(before, items);
        Assert.Equal(expected.Remove(items[0]).ToArray(), actual.Remove(items[0]).ToArray());
        Assert.Equal(expected.Add(long.MaxValue).ToArray(), actual.Add(long.MaxValue).ToArray());
    }

    /// <summary>Preserves reference-bearing buckets and null values without allocating replacement elements.</summary>
    [Fact]
    public void ManagedBucketsKeepTheirOriginalReferences()
    {
        var keys = Enumerable.Range(-48, 97).ToArray();
        var map = keys.ToImmutableDictionary(key => key, key => key % 7 == 0 ? null : new Payload(key), new CollisionComparer());
        var output = new KeyValuePair<int, Payload?>[map.Count + 2];
        LuminTreeStorage.CopyTo(map, output.AsSpan(1, map.Count));
        var expected = map.ToArray();
        for (int index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].Key, output[index + 1].Key);
            Assert.Same(expected[index].Value, output[index + 1].Value);
        }
        Assert.Equal(default, output[0]);
        Assert.Equal(default, output[^1]);
    }

    /// <summary>Preserves each reference and the checked prefix across collisions, including a null item.</summary>
    [Fact]
    public void ReferenceCollisionsKeepEveryCheckedPrefix()
    {
        var items = Enumerable.Range(0, 89).Select(i => new Payload(i * 17 % 89)).Append(null).ToArray();
        var set = ImmutableHashSet.CreateRange(new ReferenceCollisionComparer(), items);
        var expected = set.ToArray();
        var sentinel = new Payload(-1);
        for (int length = 0; length <= expected.Length; length++)
        {
            var output = Enumerable.Repeat<Payload?>(sentinel, expected.Length + 2).ToArray();
            if (length < expected.Length)
                Assert.Throws<IndexOutOfRangeException>(() => LuminTreeStorage.CopyTo(set, output.AsSpan(1, length)));
            else
                LuminTreeStorage.CopyTo(set, output.AsSpan(1, length));
            Assert.Same(sentinel, output[0]);
            for (int i = 0; i < length; i++)
                Assert.Same(expected[i], output[i + 1]);
            Assert.All(output.Skip(length + 1), item => Assert.Same(sentinel, item));
        }
    }

    /// <summary>Groups distinct references into a few collision lists.</summary>
    private sealed class ReferenceCollisionComparer : IEqualityComparer<Payload?>
    {
        /// <inheritdoc/>
        public bool Equals(Payload? left, Payload? right) => ReferenceEquals(left, right);

        /// <inheritdoc/>
        public int GetHashCode(Payload? value) => (value?.Value ?? 0) % 13;
    }

    /// <summary>Retains checked destination stores and their already copied prefix when storage is too short.</summary>
    [Fact]
    public void ShortDestinationsKeepTheirBoundsAndWrittenPrefix()
    {
        var values = Enumerable.Range(0, 127).Select(index => index * 31).ToArray();
        foreach (var comparer in new IEqualityComparer<int>[] { EqualityComparer<int>.Default, new CollisionComparer() })
        {
            var set = ImmutableHashSet.CreateRange(comparer, values);
            int[] expected = set.ToArray();
            foreach (int length in new[] { 0, 1, 15, 63, 126 })
            {
                var output = Enumerable.Repeat(int.MinValue, 129).ToArray();
                Assert.Throws<IndexOutOfRangeException>(() => LuminTreeStorage.CopyTo(set, output.AsSpan(1, length)));
                Assert.Equal(expected[..length], output.AsSpan(1, length).ToArray());
                Assert.Equal(int.MinValue, output[0]);
                Assert.All(output.Skip(length + 1), item => Assert.Equal(int.MinValue, item));
                Assert.Equal(expected, set.ToArray());
            }
        }
    }

    /// <summary>Copies complete wide values without narrowing their destination storage.</summary>
    [Fact]
    public void WideValuesKeepEveryField()
    {
        var set = Enumerable.Range(0, 97).Select(index => new Wide(index, ~index, (long)index << 36, long.MinValue + index)).ToImmutableHashSet();
        var output = new Wide[set.Count];
        LuminTreeStorage.CopyTo(set, output);
        Assert.Equal(set.ToArray(), output);
    }

    /// <summary>Exercises a fixed hash bucket and its collision tree.</summary>
    private sealed class CollisionComparer : IEqualityComparer<int>
    {
        /// <summary>Compares the original integer identities.</summary>
        /// <param name="left">The first identity.</param>
        /// <param name="right">The second identity.</param>
        /// <returns>Whether the identities match.</returns>
        public bool Equals(int left, int right) => left == right;

        /// <summary>Maps several identities to each bucket while retaining a hash tree.</summary>
        /// <param name="value">The original identity.</param>
        /// <returns>A deliberately colliding hash code.</returns>
        public int GetHashCode(int value) => value % 7;
    }

    /// <summary>Provides reference storage whose identity must survive copying.</summary>
    private sealed class Payload
    {
        internal readonly int Value;

        /// <summary>Initializes the reference payload.</summary>
        /// <param name="value">The retained value.</param>
        internal Payload(int value) => Value = value;
    }

    /// <summary>Provides storage wider than individual fixed 32-bit accesses.</summary>
    private readonly record struct Wide(long First, long Second, long Third, long Fourth);
}
