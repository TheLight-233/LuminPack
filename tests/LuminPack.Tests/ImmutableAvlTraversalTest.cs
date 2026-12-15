using System.Collections.Immutable;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact order and the destination prefix at every short AVL subtree shape.</summary>
public sealed class ImmutableAvlTraversalTest
{
    private delegate void Copy<T>(Span<T> destination);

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
