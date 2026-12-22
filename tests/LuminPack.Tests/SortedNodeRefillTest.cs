#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Globalization;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises ordered publication over a detached tree and its public aliases.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class SortedNodeRefillTest
{
    /// <summary>Reuses arbitrary tree shapes with changed values and keeps public range views live.</summary>
    [Fact]
    public void SameSizeTreeKeepsRangesAndInvalidatesOldIterators()
    {
        var set = new SortedSet<int>();
        var map = new SortedDictionary<int, long>();
        foreach (int key in Enumerable.Range(0, 513).Select(i => i * 83 % 513))
        {
            set.Add(key);
            map.Add(key, -key);
        }
        var oldSet = set;
        var oldMap = map;
        var view = set.GetViewBetween(50, 120);
        Assert.Equal(71, view.Count);
        var keys = map.Keys;
        var values = map.Values;
        using var setItems = set.GetEnumerator();
        using var mapItems = map.GetEnumerator();
        Assert.True(setItems.MoveNext());
        Assert.True(mapItems.MoveNext());
        var expected = new SortedSet<int>(Enumerable.Range(1, 513).Select(i => i * 2));
        var pairs = new SortedDictionary<int, long>(expected.ToDictionary(i => i, i => (long)i << 35));
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(expected), ref set);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(pairs), ref map);
        Assert.Same(oldSet, set);
        Assert.Same(oldMap, map);
        Assert.Throws<InvalidOperationException>(() => setItems.MoveNext());
        Assert.Throws<InvalidOperationException>(() => mapItems.MoveNext());
        Assert.Equal(36, view.Count);
        Assert.Equal(expected.GetViewBetween(50, 120).ToArray(), view.ToArray());
        Assert.Equal(expected.ToArray(), set.ToArray());
        Assert.Equal(pairs.Keys, keys);
        Assert.Equal(pairs.Values, values);
        foreach (int key in expected)
        {
            Assert.Equal(pairs[key], map[key]);
            Assert.True(map.Remove(key));
            Assert.True(set.Remove(key));
        }
        Assert.Empty(view);
        Assert.Empty(keys);
        Assert.Empty(values);
    }

    /// <summary>Checks both a full match and a change in a pair's value after its key has matched.</summary>
    [Fact]
    public void CheckedStringsSeedOnlyTheMatchingPrefix()
    {
        var words = Enumerable.Range(0, 64).Select(i => "word-" + i.ToString("D3", CultureInfo.InvariantCulture)).ToArray();
        var set = new SortedSet<string>(words);
        var map = new SortedDictionary<string, string>(words.ToDictionary(item => item, item => "value-" + item));
        var firstValue = map[words[0]];
        var changed = new SortedDictionary<string, string>(map) { [words[45]] = "replacement" };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(set), ref set);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref map);
        Assert.Equal(words, set);
        Assert.Equal(changed.ToArray(), map.ToArray());
        if (Unsafe.SizeOf<IntPtr>() == 8 && LuminTreeStorage.CanRebuildSortedSet(set))
        {
            Assert.Same(words[32], set.ElementAt(32));
            Assert.Same(words[37], map.Keys.ElementAt(37));
            Assert.Same(firstValue, map[words[0]]);
        }
        Assert.Equal("replacement", map[words[45]]);
        var wire = LuminPackSerializer.Serialize(map);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref map));
        Assert.Empty(map);
    }

    /// <summary>Rejects stale storage after intervening changes even when the owner is empty again.</summary>
    [Fact]
    public void DetachedStorageBelongsToOneVersionOfOneOwner()
    {
        var set = new SortedSet<int>(Enumerable.Range(0, 32));
        var other = new SortedSet<int>();
        var replacement = Enumerable.Range(100, 32).ToArray();
        var prior = LuminTreeStorage.ClearSortedSet(set, 32);
        Assert.Empty(set);
        var copy = new int[32];
        if (prior.TryCopyTo(copy, 32))
        {
            Assert.Equal(Enumerable.Range(0, 32), copy);
            Assert.False(prior.TryCopyTo(new string[32], 32));
            Assert.False(prior.TryCopyTo(new int[31], 32));
            Assert.True(LuminTreeStorage.TryRefillSortedSet(other, replacement, 32, prior));
            Assert.True(prior.TryCopyTo(copy, 32));
            Assert.Equal(Enumerable.Range(0, 32), copy);
            set.Add(333);
            set.Remove(333);
            Assert.False(prior.TryCopyTo(copy, 32));
            Assert.True(LuminTreeStorage.TryRefillSortedSet(set, replacement, 32, prior));
            other.Clear();
            Assert.Equal(replacement, set);
        }
    }

    /// <summary>Preserves duplicate exceptions and the public insertion prefix for a noncanonical dictionary.</summary>
    [Fact]
    public void DuplicateOrDescendingInputUsesPublicInsertion()
    {
        var data = Enumerable.Range(0, 64).ToArray();
        var set = new SortedSet<int>(data);
        var prior = LuminTreeStorage.ClearSortedSet(set, data.Length);
        Array.Reverse(data);
        Assert.False(LuminTreeStorage.TryRefillSortedSet(set, data, data.Length, prior));
        Assert.Empty(set);
        var map = new SortedDictionary<int, int>(data.ToDictionary(i => i));
        var retained = LuminTreeStorage.ClearSortedDictionary(map, data.Length);
        var pairs = data.Select(k => new KeyValuePair<int, int>(k, -k)).ToArray();
        pairs[37] = pairs[5];
        try
        {
            LuminTreeStorage.RefillSortedDictionary(map, pairs, pairs.Length, retained);
            Assert.Fail("A duplicate key must fail.");
        }
        catch (ArgumentException)
        {
            Assert.Equal(37, map.Count);
            Assert.Equal(pairs.Take(37).OrderBy(p => p.Key), map);
        }
    }

    /// <summary>Rechecks current culture even when all previously stored keys match the input.</summary>
    [Fact]
    public void RefillReevaluatesStringOrderingUnderTheReadingCulture()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var words = new[] { "z", "ä", "ö", "a", "å", "ü", "b", "w", "s", "t" };
            var set = new SortedSet<string>(words);
            var map = new SortedDictionary<string, int>(words.ToDictionary(s => s, s => s.Length));
            var setWire = LuminPackSerializer.Serialize(set);
            var mapWire = LuminPackSerializer.Serialize(map);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            LuminPackSerializer.Deserialize(setWire, ref set);
            LuminPackSerializer.Deserialize(mapWire, ref map);
            var expected = new SortedSet<string>(words);
            Assert.Equal(expected.ToArray(), set.ToArray());
            Assert.Equal(expected.ToArray(), map.Keys.ToArray());
        }
        catch (CultureNotFoundException)
        {
            // Invariant globalization cannot select a second comparer.
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }
}
#endif
