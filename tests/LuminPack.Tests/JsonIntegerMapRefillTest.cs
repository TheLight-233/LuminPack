#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Code;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks dense integer property replay against public dictionary operations.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonIntegerMapRefillTest
{
    /// <summary>Matching keys preserve entry order and expose the ordinary Clear and insertion version changes.</summary>
    /// <param name="count">The number of properties around lease and growth boundaries.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(256)]
    [InlineData(4097)]
    public void MatchingIntegerKeysKeepPublicVersionChanges(int count)
    {
        var target = Enumerable.Range(0, count).ToDictionary(i => i * -17, i => i);
        // The dictionary copy constructor can copy entries without incrementing the version.
        var control = Enumerable.Range(0, count).ToDictionary(i => i * -17, i => i);
        if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var first) &&
            LuminPackMarshal.TryGetDenseDictionaryView(control, out var second))
            Assert.Equal(second._version, first._version);
        var next = target.ToDictionary(pair => pair.Key, pair => ~pair.Value);
        var before = target.GetEnumerator();
        Assert.True(before.MoveNext());
        var retained = target;
        string json = LuminPackSerializer.SerializeJson(next);
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Same(retained, target);
        control.Clear();
        foreach (var pair in next)
            control[pair.Key] = pair.Value;
        Assert.Throws<InvalidOperationException>(() => before.MoveNext());
        Assert.Equal(control.ToArray(), target.ToArray());
        if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var view) &&
            LuminPackMarshal.TryGetDenseDictionaryView(control, out var ordinary))
            Assert.Equal(ordinary._version, view._version);
    }

    /// <summary>Requires ordered fallback after a late mismatch, a duplicate, an escaped property or a hole.</summary>
    [Fact]
    public void ChangedKeysAndDuplicatePropertiesReplayInOrder()
    {
        var target = new Dictionary<int, int> { [7] = 1, [4] = 2, [9] = 3 };
        var retained = target;
        var staged = new KeyValuePair<int, int>[] { new(7, 4), new(4, 5), new(4, 6) };
        Assert.False(LuminPackMarshal.TryCommitStableIntegerKeys(target, staged, 3));
        Assert.Equal(new[] { 1, 2, 3 }, target.Values.ToArray());
        Assert.False(LuminPackMarshal.TryCommitStableIntegerKeys(target, staged, 4));
        target.Remove(4);
        Assert.False(LuminPackMarshal.TryCommitStableIntegerKeys(target, [new(7, 1), new(9, 2)], 2));
        LuminPackSerializer.DeserializeJson("""{"7":4,"4":5,"\u0034":6}""", ref target);
        Assert.Same(retained, target);
        Assert.Equal(new[] { 7, 4 }, target.Keys.ToArray());
        Assert.Equal(6, target[4]);
        LuminPackSerializer.DeserializeJson("""[{"Key":4,"Value":9},{"Key":7,"Value":2}]""", ref target);
        Assert.Equal(new[] { 4, 7 }, target.Keys.ToArray());
        Assert.Equal(9, target[4]);
    }

    /// <summary>Detects forward collision links after a freed entry is reused.</summary>
    [Fact]
    public void ReusedHolesAndCustomComparersKeepOrdinaryReplay()
    {
        var target = new Dictionary<int, int>(3);
        int width = target.EnsureCapacity(3);
        target.Add(0, 1);
        target.Add(width, 2);
        target.Remove(0);
        target.Add(width * 2, 3);
        Assert.False(LuminPackMarshal.TryCommitStableIntegerKeys(target, target.ToArray(), 2));
        int lookups = 0;
        var comparer = EqualityComparer<int>.Create((x, y) => x == y, key => { lookups++; return key; });
        var custom = new Dictionary<int, int>(comparer) { [1] = 4, [2] = 5 };
        lookups = 0;
        Assert.False(LuminPackMarshal.TryCommitStableIntegerKeys(custom, custom.ToArray(), 2));
        LuminPackSerializer.DeserializeJson("""{"1":6,"2":7}""", ref custom);
        Assert.Equal(4, lookups);
        Assert.Same(comparer, custom.Comparer);
        Assert.Equal(new[] { 6, 7 }, custom.Values.ToArray());
    }

    /// <summary>Completes the read before overwriting a value that supplies the source bytes.</summary>
    [Fact]
    public void AliasedJsonCompletesBeforePublication()
    {
        var target = new Dictionary<int, long> { [5] = 0 };
        ref long slot = ref CollectionsMarshal.GetValueRefOrNullRef(target, 5);
        Span<byte> input = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref slot, 1));
        Assert.Equal(input.Length, Encoding.UTF8.GetBytes("""{"5":23}""", input));
        LuminPackSerializer.DeserializeJson<Dictionary<int, long>, StrictUtf8>(input, ref target);
        Assert.Equal(23, target[5]);
    }

    /// <summary>Mutable backing maps keep string value identity for both interfaces and unchanged contents after failure.</summary>
    [Fact]
    public void IntegerInterfaceRefillsPreserveMatchingStrings()
    {
        string text = new('s', 4);
        var target = new Dictionary<int, string> { [0] = text, [1] = "one" };
        IDictionary<int, string> mutable = target;
        IReadOnlyDictionary<int, string> readOnly = target;
        LuminPackSerializer.DeserializeJson("""{"0":"ssss","1":"two"}""", ref mutable);
        Assert.Same(target, mutable);
        Assert.Same(text, mutable[0]);
        LuminPackSerializer.DeserializeJson("""{"0":"ssss","1":"three"}""", ref readOnly);
        Assert.Same(target, readOnly);
        Assert.Same(text, readOnly[0]);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson("""{"0":"changed","1":""", ref mutable));
        Assert.Same(text, target[0]);
        Assert.Equal("three", target[1]);
    }
}
#endif
