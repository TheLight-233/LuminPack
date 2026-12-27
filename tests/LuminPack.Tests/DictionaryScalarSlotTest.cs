using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks in-place reuse of existing string and scalar values in dictionaries with fixed-width keys against fresh reads.</summary>
public class DictionaryScalarSlotTest
{
    /// <summary>Checks matching keys refill the existing dictionary, keep its order and retain equal string instances.</summary>
    [Fact]
    public void MatchingKeysRefillExistingSlots()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, string?> { [1] = "one", [2] = null, [3] = new string('x', 40) });
        string kept = new string('x', 40);
        var map = new Dictionary<int, string?> { [1] = "old", [2] = "two", [3] = kept };
        var instance = map;
        LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Same(instance, map);
        Assert.Equal(new[] { 1, 2, 3 }, map.Keys);
        Assert.Equal("one", map[1]);
        Assert.Null(map[2]);
        Assert.Same(kept, map[3]);

        byte[] numbers = LuminPackSerializer.Serialize(new Dictionary<int, long> { [5] = -1, [6] = long.MaxValue });
        var existing = new Dictionary<int, long> { [5] = 0, [6] = 0 };
        LuminPackSerializer.Deserialize(numbers, ref existing);
        Assert.Equal(-1, existing[5]);
        Assert.Equal(long.MaxValue, existing[6]);
    }

    /// <summary>Retains occupied slot order for two raw scalars and uses framework equality for NaN keys.</summary>
    [Fact]
    public void ReorderedRawKeysKeepTheDestinationOrder()
    {
        var incoming = new Dictionary<double, long> { [6] = 40, [3] = 41, [double.NaN] = 42 };
        var existing = new Dictionary<double, long> { [6] = 0, [double.NaN] = 0, [3] = 0 };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(incoming), ref existing);
        Assert.Equal(new[] { 6, double.NaN, 3 }, existing.Keys);
        Assert.Equal(new long[] { 40, 42, 41 }, existing.Values);
    }

    /// <summary>A dense raw prefix publishes each valid value and still validates the next Boolean in untrusted mode.</summary>
    [Fact]
    public void UntrustedDenseRawValuesValidateBeforePublication()
    {
        var model = new CheckedSlotHolder { Flags = new() { [17] = true, [24] = true } };
        byte[] input = LuminPackSerializer.Serialize(model);
        input[^1] = 2;
        var target = new CheckedSlotHolder { Flags = new() { [17] = false, [24] = false } };
        var flags = target.Flags;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(input, ref target));
        Assert.Same(flags, target.Flags);
        Assert.True(flags[17]);
        Assert.False(flags[24]);
    }

    /// <summary>Checks reordered, missing, stale and additional keys produce the content of a fresh read.</summary>
    [Fact]
    public void ChangedShapesMatchFreshReads()
    {
        var source = new Dictionary<int, string> { [4] = "d", [1] = "a", [3] = "c" };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        foreach (var start in new[]
        {
            new Dictionary<int, string> { [1] = "x", [3] = "y", [4] = "z" },
            new Dictionary<int, string> { [4] = "x", [1] = "y" },
            new Dictionary<int, string> { [4] = "x", [1] = "y", [3] = "z", [9] = "stale" },
            new Dictionary<int, string> { [7] = "x", [8] = "y", [9] = "z" }
        })
        {
            var map = start;
            LuminPackSerializer.Deserialize(bytes, ref map);
            Assert.Same(start, map);
            Assert.Equal(source.OrderBy(pair => pair.Key), map.OrderBy(pair => pair.Key));
        }
    }

    /// <summary>Checks duplicate incoming keys still throw and a custom comparer keeps the staged path.</summary>
    [Fact]
    public void DuplicatesAndComparersKeepTheirBehavior()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, int> { [1] = 10, [2] = 20 });
        // Count, then key/value pairs: overwrite the second key with the first.
        BitConverter.GetBytes(1).CopyTo(bytes, 4 + 8);
        var map = new Dictionary<int, int> { [1] = 0, [2] = 0 };
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes, ref map));

        byte[] valid = LuminPackSerializer.Serialize(new Dictionary<int, int> { [2] = 20, [1] = 10 });
        var comparer = new ReverseComparer();
        var custom = new Dictionary<int, int>(comparer) { [1] = 0, [2] = 0 };
        LuminPackSerializer.Deserialize(valid, ref custom);
        Assert.Same(comparer, custom.Comparer);
        Assert.Equal(10, custom[1]);
        Assert.Equal(20, custom[2]);
    }

    /// <summary>A short payload updates only complete values, even after an ordered prefix.</summary>
    [Fact]
    public void TruncatedRawSlotsPublishCompleteValuesOnly()
    {
        var source = new Dictionary<int, long> { [1] = -1, [2] = long.MinValue, [3] = long.MaxValue, [4] = 42 };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        const int width = sizeof(int) + sizeof(long);
        for (int length = sizeof(int) + width; length < bytes.Length; length++)
        {
            var original = new Dictionary<int, long> { [1] = 0, [2] = 0, [3] = 0, [4] = 0 };
            var target = original;
            var error = Record.Exception(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref target));
            Assert.Equal("LuminPackException", error?.GetType().Name);
            Assert.Same(original, target);
            int complete = (length - sizeof(int)) / width;
            foreach (var pair in source)
                Assert.Equal(pair.Key <= complete ? pair.Value : 0, target[pair.Key]);
        }
    }

    /// <summary>Checks a late ordered miss, a duplicate in the prefix and an explicit key equivalence rule.</summary>
    [Fact]
    public void RawSlotMissPreservesThePrefixAndComparer()
    {
        var source = new Dictionary<int, int> { [1] = 11, [2] = 22, [4] = 44, [3] = 33 };
        var bytes = LuminPackSerializer.Serialize(source);
        var original = new Dictionary<int, int> { [1] = 0, [2] = 0, [3] = 0, [4] = 0 };
        var target = original;
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(original, target);
        Assert.Equal(new[] { 1, 2, 3, 4 }, target.Keys);
        Assert.Equal(new[] { 11, 22, 33, 44 }, target.Values);

        BitConverter.GetBytes(1).CopyTo(bytes, sizeof(int) + 3 * 2 * sizeof(int));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes, ref target));

        var comparer = EqualityComparer<int>.Create((x, y) => (x & 15) == (y & 15), x => x & 15);
        var custom = new Dictionary<int, int>(comparer) { [1] = 0, [2] = 0 };
        var equivalent = LuminPackSerializer.Serialize(new Dictionary<int, int> { [17] = 11, [18] = 22 });
        LuminPackSerializer.Deserialize(equivalent, ref custom);
        Assert.Same(comparer, custom.Comparer);
        Assert.Equal(new[] { 17, 18 }, custom.Keys);
        Assert.Equal(11, custom[1]);
        Assert.Equal(22, custom[2]);
    }

    /// <summary>Checks a reused member dictionary inside a reused object refills in place.</summary>
    [Fact]
    public void MemberDictionariesRefillInPlace()
    {
        var source = new ScalarSlotHolder { Names = new() { [1] = "a", [2] = "b" }, Counts = new() { [1] = 3, [2] = 4 } };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var target = new ScalarSlotHolder { Names = new() { [1] = "", [2] = "" }, Counts = new() { [1] = 0, [2] = 0 } };
        var names = target.Names;
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(names, target!.Names);
        Assert.Equal(source.Names, target.Names);
        Assert.Equal(source.Counts, target.Counts);
    }

    /// <summary>An equality comparer distinct from the default instance.</summary>
    private sealed class ReverseComparer : IEqualityComparer<int>
    {
        /// <summary>Compares two keys.</summary>
        /// <param name="x">The first key.</param>
        /// <param name="y">The second key.</param>
        /// <returns>Whether the keys are equal.</returns>
        public bool Equals(int x, int y) => x == y;

        /// <summary>Hashes a key.</summary>
        /// <param name="obj">The key.</param>
        /// <returns>The hash code.</returns>
        public int GetHashCode(int obj) => ~obj;
    }
}

/// <summary>Holds dictionaries eligible for scalar slot reuse.</summary>
[LuminPackable]
public partial class ScalarSlotHolder
{
    /// <summary>The names.</summary>
    public Dictionary<int, string>? Names;
    /// <summary>The counts.</summary>
    public Dictionary<int, int>? Counts;
}

/// <summary>Exercises checked Boolean values in a dictionary with raw keys.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true)]
public partial class CheckedSlotHolder
{
    /// <summary>The flags to refill.</summary>
    public Dictionary<long, bool> Flags = new();
}
