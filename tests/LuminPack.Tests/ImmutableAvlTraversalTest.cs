using System.Collections.Immutable;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact order and the destination prefix at every short AVL subtree shape.</summary>
public sealed class ImmutableAvlTraversalTest
{
    private delegate void Copy<T>(Span<T> destination);

    /// <summary>Checks two-key trees after edits in either direction, including signed zero.</summary>
    [Fact]
    public void SortedPairsCheckBothRootPositionsAndEveryBit()
    {
        double[] keys = [-0.0, 7.0];
        foreach (var set in new[]
        {
            ImmutableSortedSet.Create(keys[0]).Add(keys[1]),
            ImmutableSortedSet.Create(keys[1]).Add(keys[0]),
            LuminTreeStorage.CreateImmutableSortedSet(keys, 2)
        })
        {
            Assert.True(LuminTreeStorage.MatchesRaw<double>(set, keys));
            Assert.False(LuminTreeStorage.MatchesRaw<double>(set, [0.0, 7.0]));
            Assert.False(LuminTreeStorage.MatchesRaw<double>(set, [-0.0, 8.0]));
            Assert.False(LuminTreeStorage.MatchesRaw<double>(set, [7.0, -0.0]));
            Assert.Equal(new[] { -1.0, 7.0 }, set.Remove(0.0).Add(-1.0));
            Assert.True(LuminTreeStorage.MatchesRaw<double>(set, keys));
        }
        Assert.Equal(new[] { 1, 3 }, LuminTreeStorage.CreateImmutableSortedSet(new[] { 3, 1, 0 }, 2));
        Assert.Equal(new[] { 3 }, LuminTreeStorage.CreateImmutableSortedSet(new[] { 3, 3, 1 }, 2));
    }

    /// <summary>Checks narrow and wide element layouts, including hash-bucket collision lists.</summary>
    [Fact]
    public void ClosedNodeOffsetsKeepTheirOwnTraversal()
    {
        var bytes = Enumerable.Range(1, 71).Select(i => (byte)(i * 3)).ToImmutableList();
        var values = bytes.Select(i => ((long)i << 40) | i).ToImmutableSortedSet();
        var map = bytes.ToImmutableDictionary(i => (int)i, i => (int)~i, new SharedBucketComparer());
        Check(bytes.ToArray(), byte.MaxValue, output => LuminTreeStorage.CopyTo(bytes, output));
        Check(values.ToArray(), -1L, output => LuminTreeStorage.CopyTo(values, output));
        Check(map.ToArray(), new KeyValuePair<int, int>(-1, 0), output => LuminTreeStorage.CopyTo(map, output));
    }

    /// <summary>Forces several collision trees below the main hash tree.</summary>
    private sealed class SharedBucketComparer : IEqualityComparer<int>
    {
        /// <inheritdoc/>
        public bool Equals(int x, int y) => x == y;

        /// <inheritdoc/>
        public int GetHashCode(int obj) => obj % 7;
    }

    /// <summary>Builds asymmetric trees by insertion and removal, including one-child branches and empty roots.</summary>
    /// <param name="count">The number of retained entries.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(32)]
    [InlineData(127)]
    [InlineData(1000)]
    public void CheckedCopiesRespectOrderAndPartialDestinations(int count)
    {
        var random = new Random(9721 + count);
        int[] keys = Enumerable.Range(0, count).ToArray();
        random.Shuffle(keys);
        var reverse = Comparer<int>.Create(static (a, b) => b.CompareTo(a));
        var list = ImmutableList<int>.Empty.Add(-1);
        var set = ImmutableSortedSet.Create(reverse, -1);
        var map = ImmutableSortedDictionary.Create<int, long>(reverse).Add(-1, 0);
        foreach (int key in keys)
        {
            list = list.Insert(random.Next(list.Count + 1), key);
            set = set.Add(key);
            map = map.Add(key, ((long)key << 40) | (uint)~key);
        }
        list = list.Remove(-1);
        set = set.Remove(-1);
        map = map.Remove(-1);
        Check(list.ToArray(), -1, output => LuminTreeStorage.CopyTo(list, output));
        Check(set.ToArray(), -1, output => LuminTreeStorage.CopyTo(set, output));
        Check(map.ToArray(), new KeyValuePair<int, long>(-1, 0), output => LuminTreeStorage.CopyTo(map, output));
        var hashed = map.ToImmutableDictionary();
        Check(hashed.ToArray(), new KeyValuePair<int, long>(-1, 0), output => LuminTreeStorage.CopyTo(hashed, output));
    }

#if NET10_0_OR_GREATER
    /// <summary>Exercises both median choices and singletons without retaining borrowed scalar storage.</summary>
    [Fact]
    public void ShortScalarTreesSurvivePersistentEdits()
    {
        for (int count = 1; count <= 17; count++)
        {
            int[] expected = Enumerable.Range(0, count).Select(i => 11 * i - 91).ToArray();
            int[] items = [.. expected, int.MinValue];
            var list = LuminTreeStorage.CreateImmutableList<int>(items.AsSpan(0, count));
            var set = LuminTreeStorage.CreateImmutableSortedSet(items, count);
            Array.Fill(items, -1);
            var listBuilder = list.ToBuilder();
            var setBuilder = set.ToBuilder();
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(expected[i], list.ItemRef(i));
                Assert.Equal(expected[i], set[i]);
                listBuilder[i] = -1000 - i;
                Assert.True(setBuilder.Remove(expected[i]));
            }
            Assert.Empty(setBuilder);
            Assert.Equal(-1000, listBuilder[0]);
            Assert.Equal(expected, list);
            Assert.Equal(expected, set);
            Assert.Same(Comparer<int>.Default, set.KeyComparer);
            Assert.Equal(count, set.Remove(expected[0]).Add(int.MinValue).Count);
        }
    }

    /// <summary>Checks every short split, partial array ownership, nulls and edits by a builder.</summary>
    [Fact]
    public void StagedListConstructionOwnsOnlyItsLivePrefix()
    {
        for (int count = 0; count <= 260; count++)
        {
            object?[] items = Enumerable.Range(0, count + 2).Select(i => i % 11 == 7 ? null : new object()).ToArray();
            var expected = items[..count];
            var list = LuminTreeStorage.CreateImmutableList(items, count);
            Array.Clear(items);
            Assert.Equal(count, list.Count);
            var builder = list.ToBuilder();
            for (int index = 0; index < count; index++)
            {
                Assert.Same(expected[index], list.ItemRef(index));
                builder[index] = new object();
            }
            var changed = builder.ToImmutable();
            for (int index = 0; index < count; index++)
            {
                Assert.Same(expected[index], list[index]);
                Assert.NotSame(changed[index], list[index]);
            }
        }
        Assert.ThrowsAny<Exception>(() => LuminTreeStorage.CreateImmutableList(new int[8], -1));
        Assert.ThrowsAny<Exception>(() => LuminTreeStorage.CreateImmutableList(new int[8], 9));
    }
#endif

    /// <summary>Checks short signed prefixes and the duplicate or disordered fallback with private storage.</summary>
    [Fact]
    public void ShortIntegerHashTreesKeepTraversalAndPersistentUpdates()
    {
        int[][] inputs =
        [
            [int.MinValue], [int.MaxValue], [0, 0], [-7, 4], [4, -7],
            [int.MinValue, -1, 0, 1, int.MaxValue], [-3, -1, -3, 1, 2, 0, 7]
        ];
        foreach (int[] values in inputs)
        {
            int[] storage = [.. values, 63];
            var expected = ImmutableHashSet.CreateRange(values);
            var actual = LuminTreeStorage.CreateFrameworkImmutableHashSet(storage, values.Length);
            Array.Fill(storage, 63);
            Assert.Same(EqualityComparer<int>.Default, actual.KeyComparer);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            Assert.Equal(expected.Add(91).Remove(values[0]).ToArray(), actual.Add(91).Remove(values[0]).ToArray());
            Assert.Contains(values[0], actual);
            Assert.DoesNotContain(91, actual);
        }
    }

    /// <summary>Exercises signed order, shuffled input, AVL height boundaries and persistent hash nodes after edits.</summary>
    [Fact]
    public void DistinctHashTreesRemainBalancedAndIndependent()
    {
        var random = new Random(31594);
        foreach (int count in Enumerable.Range(1, 135).Concat(new[] { 255, 256, 257, 1023, 1024, 1025 }))
        {
            int[] items = Enumerable.Range(0, count).Select(i => i * 7311 - 78210).ToArray();
            if ((count & 1) == 0)
                items[0] = int.MinValue;
            if (count % 3 == 1)
                random.Shuffle(items);
            var pairs = items.Select(i => new KeyValuePair<int, long>(i, (long)i * i)).ToArray();
            var expected = items.ToImmutableHashSet();
            var original = LuminTreeStorage.CreateFrameworkImmutableHashSet(items, count);
            var map = LuminTreeStorage.CreateImmutableDictionary(pairs, count);
            var setBuilder = original.ToBuilder();
            var mapBuilder = map.ToBuilder();
            for (int i = 0; i < count; i += 2)
            {
                Assert.True(setBuilder.Remove(items[i]));
                Assert.True(mapBuilder.Remove(items[i]));
            }
            for (int i = 0; i < count; i++)
            {
                Assert.True(original.Contains(items[i]));
                Assert.Equal(pairs[i].Value, map[items[i]]);
                Assert.Equal((i & 1) != 0, setBuilder.Contains(items[i]));
                Assert.Equal((i & 1) != 0, mapBuilder.ContainsKey(items[i]));
            }
            Assert.Equal(expected.ToArray(), original.ToArray());
            Assert.Equal(expected.ToArray(), map.Keys.ToArray());
        }
    }

    /// <summary>Ensures that the leaf shortcuts preserve the stored references and nulls.</summary>
    [Fact]
    public void ManagedPairsKeepValueIdentity()
    {
        var map = Enumerable.Range(0, 131).ToImmutableSortedDictionary(key => key,
            key => key % 7 == 0 ? null : new object());
        var output = new KeyValuePair<int, object?>[map.Count];
        LuminTreeStorage.CopyTo(map, output.AsSpan());
        for (int index = 0; index < output.Length; index++)
        {
            Assert.Equal(index, output[index].Key);
            Assert.Same(map[index], output[index].Value);
        }
    }

    /// <summary>Compares every key by its representation, including signed zero and NaN payloads.</summary>
    [Fact]
    public void CandidateComparisonChecksEveryPosition()
    {
        var set = Enumerable.Range(-63, 127).Select(value => (double)value).ToImmutableSortedSet().Add(double.NaN);
        double[] expected = set.ToArray();
        Assert.True(LuminTreeStorage.MatchesRaw<double>(set, expected));
        Assert.False(LuminTreeStorage.MatchesRaw<double>(set, expected.AsSpan(1)));
        for (int index = 0; index < expected.Length; index++)
        {
            double original = expected[index];
            long bits = BitConverter.DoubleToInt64Bits(original);
            expected[index] = BitConverter.Int64BitsToDouble(bits ^ (original == 0 ? long.MinValue : 1));
            Assert.False(LuminTreeStorage.MatchesRaw<double>(set, expected));
            expected[index] = original;
        }
        Assert.True(LuminTreeStorage.MatchesRaw<double>(set, expected));
    }

    /// <summary>Verifies both canaries and the exact checked prefix after a short copy.</summary>
    /// <typeparam name="T">The stored element or pair type.</typeparam>
    /// <param name="expected">The public enumeration of the same instance.</param>
    /// <param name="marker">A value outside the fixture.</param>
    /// <param name="copy">The closed tree copy.</param>
    private static void Check<T>(T[] expected, T marker, Copy<T> copy)
    {
        T[] output = new T[expected.Length + 2];
        for (int length = 0; length <= expected.Length; length++)
        {
            if (expected.Length > 128 && length % 31 != 0 && length < expected.Length - 1)
                continue;
            Array.Fill(output, marker);
            if (length == expected.Length)
                copy(output.AsSpan(1, length));
            else
                Assert.Throws<IndexOutOfRangeException>(() => copy(output.AsSpan(1, length)));
            Assert.Equal(marker, output[0]);
            Assert.Equal(expected[..length], output.AsSpan(1, length).ToArray());
            Assert.All(output.Skip(length + 1), item => Assert.Equal(marker, item));
        }
    }
}
