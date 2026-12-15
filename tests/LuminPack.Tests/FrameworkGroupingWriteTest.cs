#if LUMINPACK_NEXT_GENERATOR
using System.Collections;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact framework groups, public enumeration fallbacks and lookup order.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FrameworkGroupingWriteTest
{
    /// <summary>Excludes spare slots and writes only the occupied prefix after growth.</summary>
    /// <param name="count">The number of elements that share a key.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(33)]
    [InlineData(257)]
    [InlineData(1025)]
    public void WritesOnlyOccupiedSlots(int count)
    {
        var numbers = Enumerable.Range(0, count).Select(x => x % 2 == 0 ? -x : int.MaxValue - x).ToArray();
        var source = numbers.ToLookup(_ => 7).Single();
        IGrouping<int, int> copy = new LuminPackGrouping<int, int>(7, numbers);
        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.True(LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(source, out var items));
            Assert.True(items.SequenceEqual(numbers));
        }
        Assert.False(LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(copy, out _));
        Assert.Equal(LuminPackSerializer.Serialize(copy), LuminPackSerializer.Serialize(source));
        Assert.Equal(LuminPackSerializer.SerializeJson(copy), LuminPackSerializer.SerializeJson(source));
        Assert.Equal(LuminPackSerializer.SerializeJson<IGrouping<int, int>, LuminPackUtf8LengthOptions>(copy),
            LuminPackSerializer.SerializeJson<IGrouping<int, int>, LuminPackUtf8LengthOptions>(source));

        var strings = numbers.Select(x => x % 7 == 0 ? null : "a\n\u6C34\"" + x).ToArray();
        var text = strings.GroupBy(_ => 7).Single();
        IGrouping<int, string?> owned = new LuminPackGrouping<int, string?>(7, strings);
        Assert.Equal(LuminPackSerializer.Serialize(owned), LuminPackSerializer.Serialize(text));
        Assert.Equal(LuminPackSerializer.SerializeJson(owned), LuminPackSerializer.SerializeJson(text));
        Assert.Equal(LuminPackSerializer.Serialize<IGrouping<int, string?>, LuminPackUtf8LengthOptions>(owned),
            LuminPackSerializer.Serialize<IGrouping<int, string?>, LuminPackUtf8LengthOptions>(text));
    }

    /// <summary>Checks order across lookup growth and collisions without exposing the ring beyond the count.</summary>
    /// <param name="count">The element count, including repeats.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(129)]
    [InlineData(2051)]
    public void LookupGroupsRetainFirstKeyOrder(int count)
    {
        var source = Enumerable.Range(0, count).ToLookup(x => (x * 31) % 131, x => (long)x * int.MinValue, new OneBucket());
        var groups = source.ToArray();
        if (RuntimeFeature.IsDynamicCodeSupported && count > 0)
        {
            Assert.True(LuminPackCollectionAccess.TryGetFrameworkLookupEntries(source, out var entries));
            var second = entries;
            foreach (var group in groups)
                Assert.Same(group, entries.Next());
            Assert.Null(entries.Next());
            Assert.Null(entries.Next());
            Assert.Same(groups[0], second.Next());
        }
        var bytes = LuminPackSerializer.Serialize(source);
        var json = LuminPackSerializer.SerializeJson(source);
        var binaryCopy = LuminPackSerializer.Deserialize<ILookup<int, long>>(bytes);
        var textCopy = LuminPackSerializer.DeserializeJson<ILookup<int, long>>(json);
        foreach (var copy in new[] { binaryCopy, textCopy })
        {
            Assert.Equal(groups.Select(g => g.Key), copy.Select(g => g.Key));
            foreach (var group in groups)
                Assert.Equal(group.ToArray(), copy[group.Key]);
            Assert.Equal(bytes, LuminPackSerializer.Serialize(copy));
            Assert.Equal(json, LuminPackSerializer.SerializeJson(copy));
        }
    }

    /// <summary>Rejects a widened contract even after a successful exact-type access.</summary>
    [Fact]
    public void CovarianceDoesNotPoisonLaterExactCalls()
    {
        var exact = new[] { "x", "y", "z" }.ToLookup(_ => "one");
        var group = exact.Single();
        IGrouping<object, string> wideKey = group;
        IGrouping<string, object> wideElement = group;
        var objects = new object[] { "a", "b" }.ToLookup(_ => "one").Single();
        bool supported = LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(objects, out _);
        Assert.False(LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(wideKey, out _));
        Assert.False(LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(wideElement, out _));
        Assert.Equal(supported, LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(objects, out _));
        Assert.Equal(RuntimeFeature.IsDynamicCodeSupported, LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(group, out _));
    }

    /// <summary>Preserves a custom collection's order and avoids its unrelated copy operation.</summary>
    [Fact]
    public void CustomGroupsKeepPublicEnumeration()
    {
        var sequence = new ReverseGroup<int> { 5, 6, 7 };
        IGrouping<int, int> group = sequence;
        IGrouping<int, int> expected = new LuminPackGrouping<int, int>(7, new[] { 7, 6, 5 });
        Assert.False(LuminPackCollectionAccess.TryGetFrameworkGroupingSpan(group, out _));
        Assert.Equal(LuminPackSerializer.Serialize(expected), LuminPackSerializer.Serialize(group));
        Assert.Equal(LuminPackSerializer.SerializeJson(expected), LuminPackSerializer.SerializeJson(group));
        Assert.Equal(2, sequence.Enumerations);
    }

    /// <summary>Forces bucket collisions without changing key equality.</summary>
    private sealed class OneBucket : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int obj) => 0;
    }

    /// <summary>Deliberately enumerates in a different order than the backing collection.</summary>
    /// <typeparam name="T">The grouping element type.</typeparam>
    private sealed class ReverseGroup<T> : List<T>, IGrouping<int, T>, ICollection<T>
    {
        public int Key => 7;
        internal int Enumerations;

        IEnumerator<T> IEnumerable<T>.GetEnumerator()
        {
            Enumerations++;
            for (int i = Count - 1; i >= 0; i--)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();
        void ICollection<T>.CopyTo(T[] array, int arrayIndex) => throw new InvalidOperationException();
    }
}
#endif
