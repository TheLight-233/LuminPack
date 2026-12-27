#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Globalization;
using LuminPack;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises checked pair comparisons, ordered keys and immutable interface publication.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableTextMapTest
{
    /// <summary>Verifies both string sides with null values and an exact framework result through an interface.</summary>
    [Fact]
    public void EqualPairsCanShareAnImmutableResult()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            var map = Strings();
            byte[] wire = LuminPackSerializer.Serialize<ImmutableDictionary<string, string?>, TOptions>(map);
            ImmutableDictionary<string, string?> concrete = null!;
            IImmutableDictionary<string, string?> view = null!;
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableDictionary<string, string?>, TOptions>(wire, ref concrete));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<IImmutableDictionary<string, string?>, TOptions>(wire, ref view));
            // Token framing gives null and the empty string a single representation.
            if (typeof(TOptions) == typeof(LuminPackUtf16TokenOptions) || typeof(TOptions) == typeof(LuminPackUtf8TokenOptions))
                map = map.ToImmutableDictionary(pair => pair.Key, pair => (string?)(pair.Value ?? ""));
            Assert.Equal(map.ToArray(), concrete.ToArray());
            Assert.Same(concrete, view);
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableDictionary<string, string?>, TOptions>(wire, ref concrete));
            Assert.Same(view, concrete);

            var sorted = map.ToImmutableSortedDictionary();
            var original = sorted;
            wire = LuminPackSerializer.Serialize<ImmutableSortedDictionary<string, string?>, TOptions>(sorted);
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableSortedDictionary<string, string?>, TOptions>(wire, ref sorted));
            Assert.Same(original, sorted);
        }
    }

    /// <summary>Checks the comparison threshold for both map shapes and rejects custom comparers.</summary>
    /// <param name="count">The number of entries in the candidate map.</param>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(16)]
    public void SmallHashMapsVerifyAllPairs(int count)
    {
        var original = Enumerable.Range(0, count).ToImmutableDictionary(i => "key-" + i, i => "value-" + i);
        var concrete = original;
        IImmutableDictionary<string, string> view = original;
        byte[] wire = LuminPackSerializer.Serialize(original);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref concrete));
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref view));
        Assert.Equal(count >= 8, ReferenceEquals(original, concrete));
        Assert.Equal(count >= 8, ReferenceEquals(original, view));

        var sorted = original.ToImmutableSortedDictionary();
        var prior = sorted;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(prior), ref sorted);
        Assert.Equal(count >= 8, ReferenceEquals(prior, sorted));
        view = original.WithComparers(StringComparer.OrdinalIgnoreCase);
        var custom = view;
        LuminPackSerializer.Deserialize(wire, ref view);
        Assert.NotSame(custom, view);
        Assert.Same(EqualityComparer<string>.Default, Assert.IsType<ImmutableDictionary<string, string>>(view).KeyComparer);

        var changed = original.SetItem(original.Last().Key, "changed");
        wire = LuminPackSerializer.Serialize(changed);
        view = original;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref view));
        Assert.Same(original, view);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref view));
        Assert.NotSame(original, view);
        Assert.Equal(changed.ToArray(), view.ToArray());
        Assert.NotEqual("changed", original.Last().Value);
    }

    /// <summary>Checks small sorted candidates, late changes and lease cleanup even after partial input.</summary>
    /// <param name="count">The number of sorted entries.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    public void SmallSortedMapsVerifyTheSuffixBeforePublication(int count)
    {
        var prior = Enumerable.Range(0, count).ToImmutableSortedDictionary(i => $"key-{i:D2}", i => $"value-{i}");
        var last = prior.Last();
        var changed = prior.SetItem(last.Key, last.Value + "!");
        byte[] wire = LuminPackSerializer.Serialize(changed);
        var target = prior;
        var expected = LuminStaging<KeyValuePair<string, string>>.Rent(count);
        LuminStaging<KeyValuePair<string, string>>.Return(expected, count);
        foreach (int end in new[] { sizeof(int), wire.Length / 2, wire.Length - 1 })
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, end), ref target));
            Assert.Same(prior, target);
            CheckLease();
        }

        string?[] entries = changed.SelectMany(pair => new string?[] { pair.Key, pair.Value }).ToArray();
        foreach (var key in new[] { entries[0], null })
        {
            entries[^2] = key;
            byte[] malformed = LuminPackSerializer.Serialize(entries);
            WireBytes.Write<int>(malformed, count);
            Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(malformed, ref target));
            Assert.Same(prior, target);
            CheckLease();
        }

        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.NotSame(prior, target);
        Assert.Equal(changed.ToArray(), target.ToArray());
        Assert.Equal(last.Value, prior[last.Key]);
        Assert.Same(last.Key, target.Last().Key);
        CheckLease();

        var same = target;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Same(same, target);
        CheckLease();
        var custom = changed.WithComparers(Comparer<string>.Default, StringComparer.OrdinalIgnoreCase);
        target = custom;
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.NotSame(custom, target);
        Assert.Same(EqualityComparer<string>.Default, target.ValueComparer);
        CheckLease();

        void CheckLease()
        {
            var lease = LuminStaging<KeyValuePair<string, string>>.Rent(count);
            try
            {
                Assert.Same(expected, lease);
                for (int i = 0; i < count; i++)
                {
                    Assert.Null(lease[i].Key);
                    Assert.Null(lease[i].Value);
                }
            }
            finally
            {
                LuminStaging<KeyValuePair<string, string>>.Return(lease, count);
            }
        }
    }

    /// <summary>Consumes a changed pair exactly once and preserves all prior published nodes.</summary>
    /// <param name="index">The position of the changed value in enumeration order.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(48)]
    public void ChangedValuesKeepKeysWithoutChangingEarlierResults(int index)
    {
        var previous = Strings();
        var key = previous.ElementAt(index).Key;
        var updated = previous.SetItem(key, "replacement");
        var wire = LuminPackSerializer.Serialize(updated);
        var result = previous;
        IImmutableDictionary<string, string?> view = previous;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref result));
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref view));
        Assert.NotSame(previous, result);
        Assert.Equal(updated.ToArray(), result.ToArray());
        Assert.Equal(updated.ToArray(), view.ToArray());
        Assert.NotEqual("replacement", previous[key]);
        foreach (var pair in previous)
        {
            Assert.True(result.TryGetKey(pair.Key, out var existing));
            Assert.Same(pair.Key, existing);
        }

        var integers = Enumerable.Range(0, 49).ToImmutableSortedDictionary(i => (long)i << 33, i => "item-" + i);
        var oldIntegers = integers;
        var next = integers.SetItem((long)index << 33, "changed");
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(next), ref integers);
        Assert.Equal(next.ToArray(), integers.ToArray());
        Assert.Equal("item-" + index, oldIntegers[(long)index << 33]);
        var same = integers;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(next), ref integers);
        Assert.Same(same, integers);
    }

    /// <summary>Only identical keys in bucket order may borrow hashes from an earlier immutable tree.</summary>
    [Fact]
    public void ChangedKeysAndCustomSeedsKeepDefaultHashOrder()
    {
        var seed = Enumerable.Range(0, 131).ToImmutableDictionary(i => "key-" + i, i => i);
        var pairs = seed.Select(pair => new KeyValuePair<string, int>(pair.Key, ~pair.Value)).ToArray();
        Check(seed);
        Check(seed.WithComparers(StringComparer.OrdinalIgnoreCase));
        (pairs[0], pairs[1]) = (pairs[1], pairs[0]);
        Check(seed);
        Array.Reverse(pairs, 0, 2);
        pairs[^1] = new KeyValuePair<string, int>("another", 7);
        Check(seed);
        pairs[^1] = new KeyValuePair<string, int>(pairs[0].Key, 42);
        Assert.ThrowsAny<ArgumentException>(() => LuminTreeStorage.CreateSeededImmutableDictionary(pairs, pairs.Length, seed));
        Assert.Equal(131, seed.Count);
        Assert.False(seed.ContainsKey("another"));

        void Check(ImmutableDictionary<string, int> candidate)
        {
            var result = LuminTreeStorage.CreateSeededImmutableDictionary(pairs, pairs.Length, candidate);
            Assert.Equal(pairs.ToImmutableDictionary().ToArray(), result.ToArray());
            Assert.Same(EqualityComparer<string>.Default, result.KeyComparer);
            foreach (var pair in pairs)
            {
                Assert.True(result.TryGetKey(pair.Key, out var key));
                Assert.Same(pair.Key, key);
                Assert.Equal(pair.Value, result[key]);
            }
            var edited = result.Remove(pairs[0].Key).Add("more", 5);
            Assert.False(edited.ContainsKey(pairs[0].Key));
            Assert.True(result.ContainsKey(pairs[0].Key));
        }
    }

    /// <summary>Rejects malformed tails, conflicting duplicates and null keys before publishing an immutable result.</summary>
    [Fact]
    public void FailedPairsLeaveBothDestinationsIntact()
    {
        var previous = Strings();
        var target = previous;
        IImmutableDictionary<string, string?> view = previous;
        byte[] wire = LuminPackSerializer.Serialize(previous);
        foreach (int length in new[] { 0, 3, 8, wire.Length / 2, wire.Length - 1 })
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, length), ref target));
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, length), ref view));
            Assert.Same(previous, target);
            Assert.Same(previous, view);
        }
        var entries = previous.SelectMany(pair => new[] { pair.Key, pair.Value }).ToArray();
        entries[^1] = "conflict";
        foreach (string? badKey in new[] { entries[0], null })
        {
            entries[^2] = badKey;
            wire = LuminPackSerializer.Serialize(entries);
            WireBytes.Write<int>(wire, previous.Count);
            Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref target));
            Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref view));
            Assert.Same(previous, target);
            Assert.Same(previous, view);
        }
    }

    /// <summary>Never returns a custom destination or a sorted tree that a new culture orders differently.</summary>
    /// <param name="count">The number of keys in the sorted map.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(22)]
    public void ComparersAndCultureRemainPartOfConstruction(int count)
    {
        var map = Strings();
        var custom = map.WithComparers(StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);
        var old = custom;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(map), ref custom);
        Assert.NotSame(old, custom);
        Assert.Same(EqualityComparer<string>.Default, custom.KeyComparer);
        Assert.Same(EqualityComparer<string?>.Default, custom.ValueComparer);

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var names = Enumerable.Range(0, count - 2).Select(i => "name" + i).Append("\u00e4").Append("z").ToArray();
            var source = names.ToImmutableSortedDictionary(text => text, text => text.Length);
            var wire = LuminPackSerializer.Serialize(source);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var expected = names.ToImmutableSortedDictionary(text => text, text => text.Length);
            var sorted = source;
            LuminPackSerializer.Deserialize(wire, ref sorted);
            Assert.Equal(expected.ToArray(), sorted.ToArray());
            if (!source.SequenceEqual(expected))
                Assert.NotSame(source, sorted);
        }
        catch (CultureNotFoundException)
        {
            // Globalization-invariant builds cannot select another culture.
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Accepts exact immutable hash sets and rebuilds sorted or mismatching implementations.</summary>
    [Fact]
    public void SetInterfacePreservesDefaultHashSemantics()
    {
        var previous = Strings().Keys.ToImmutableHashSet();
        IImmutableSet<string> target = previous;
        var wire = LuminPackSerializer.Serialize(previous);
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Same(previous, target);
        target = previous.ToImmutableSortedSet();
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.IsType<ImmutableHashSet<string>>(target);
        Assert.True(previous.SetEquals(target));
        string[] changed = previous.ToArray();
        changed[^1] = changed[0];
        wire = LuminPackSerializer.Serialize(changed);
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Equal(previous.Count - 1, target.Count);
        Assert.True(target.SetEquals(changed));
    }

    /// <summary>Constructs a default-comparer map with mixed strings and null values.</summary>
    /// <returns>The map used by the text pair tests.</returns>
    private static ImmutableDictionary<string, string?> Strings() =>
        Enumerable.Range(0, 49).ToImmutableDictionary(i => "key-" + i, i => i % 9 == 0 ? null : "\u00ff-\u4e2d-\ud83d\ude03-" + i);
}
#endif
