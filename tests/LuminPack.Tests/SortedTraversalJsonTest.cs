#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using LuminPack;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that bounded tree traversal retains comparer order, item capture and public fallback behavior.</summary>
public sealed class SortedTraversalJsonTest
{
    /// <summary>Builds unbalanced insertion histories around the traversal boundaries.</summary>
    /// <param name="count">The final number of keys.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(65)]
    [InlineData(4095)]
    [InlineData(4096)]
    [InlineData(4097)]
    public void ComparerOrderAndContentsMatchEnumeration(int count)
    {
        var reverse = Comparer<string>.Create((a, b) => string.CompareOrdinal(b, a));
        var map = new SortedDictionary<string, int>(reverse);
        var set = new SortedSet<string>(reverse);
        for (int i = 0; i < count; i++)
        {
            string key = i.ToString("D5") + (i % 2 == 0 ? "\n" : "\u4e2d\\");
            map.Add(key, i - count);
            set.Add(key);
        }
        if (count != 0)
        {
            string last = set.Max!;
            int prior = map[last];
            set.Remove(last);
            map.Remove(last);
            set.Add(null!);
            map.Add(last, prior);
        }

        var expected = map.ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.Equal(LuminPackSerializer.SerializeJson(expected), LuminPackSerializer.SerializeJson(map));
        Assert.Equal(LuminPackSerializer.SerializeJson(set.ToArray()), LuminPackSerializer.SerializeJson(set));
        if (LuminTreeStorage.TryGetSortedTraversal(set, out var items))
        {
            Assert.InRange(count, 0, 4096);
            foreach (var item in set)
            {
                Assert.True(items.TryTake(out string next));
                Assert.Same(item, next);
            }
            Assert.False(items.TryTake(out _));
        }
        if (LuminTreeStorage.TryGetSortedTraversal(map, out var pairs))
        {
            Assert.InRange(count, 0, 4096);
            foreach (var pair in map)
            {
                Assert.True(pairs.TryTake(out var next));
                Assert.Same(pair.Key, next.Key);
                Assert.Equal(pair.Value, next.Value);
            }
            Assert.False(pairs.TryTake(out _));
        }
    }

    /// <summary>Rejects a range view and derived collections even when they share the framework layouts.</summary>
    [Fact]
    public void ViewsAndSubclassesKeepTheirEnumerators()
    {
        var set = new SortedSet<string>(StringComparer.Ordinal) { "a", "b", "c", "d" };
        var view = set.GetViewBetween("b", "c");
        Assert.False(LuminTreeStorage.TryGetSortedTraversal(view, out _));
        Assert.False(LuminTreeStorage.TryGetSortedTraversal(new DerivedSet(), out _));
        Assert.False(LuminTreeStorage.TryGetSortedTraversal(new DerivedMap(), out _));
        Assert.False(default(LuminTreeStorage.SortedTraversal<string>).TryTake(out _));
        Assert.Equal("[\"b\",\"c\"]", LuminPackSerializer.SerializeJson(view));
    }

    private sealed class DerivedSet : SortedSet<string>;
    private sealed class DerivedMap : SortedDictionary<string, int>;
}
#endif
