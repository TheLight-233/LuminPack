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

    /// <summary>Checks grouped and trailing links including full-hash collisions and the chain limit.</summary>
    /// <param name="count">The number of staged pairs with a common Int64 hash.</param>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(101)]
    [InlineData(102)]
    public void StagedIntegerPairsKeepDistinctKeysWithEqualHashes(int count)
    {
        var target = new Dictionary<long, string>(count) { [-1] = "old" };
        var control = new Dictionary<long, string>(count) { [-1] = "old" };
        var pairs = Enumerable.Range(0, count).Select(i =>
            new KeyValuePair<long, string>((long)i << 32 | (uint)i, "value " + i)).ToArray();
        Assert.All(pairs, pair => Assert.Equal(0, pair.Key.GetHashCode()));
        Assert.False(LuminPackMarshal.TryPopulateJsonIntegerKeys(target, pairs, count));
        Assert.Equal("old", target[-1]);
        target.Clear();
        control.Clear();
        bool populated = LuminPackMarshal.TryPopulateJsonIntegerKeys(target, pairs, count);
        if (LuminPackMarshal.CanScanSparseDictionary() && LuminPackMarshal.CanPopulateDictionaryEntries<long, string>())
            Assert.Equal(count is >= 8 and <= 101, populated);
        if (!populated)
        {
            Assert.Empty(target);
            if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var empty))
            {
                Assert.All(empty._buckets, head => Assert.Equal(0, head));
                for (int i = 0; i < count; i++)
                    Assert.Null(empty._entries[i].Value);
            }
        }
        foreach (var pair in pairs)
        {
            if (!populated)
                target.Add(pair.Key, pair.Value);
            control.Add(pair.Key, pair.Value);
        }
        Assert.Equal(pairs, target.ToArray());
        foreach (var pair in pairs)
            Assert.Same(pair.Value, target[pair.Key]);
        if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var view) &&
            LuminPackMarshal.TryGetDenseDictionaryView(control, out var ordinary))
            Assert.Equal(ordinary._version, view._version);
    }

    /// <summary>Checks that rejected duplicate batches restore empty buckets before replaying the original indexer.</summary>
    [Fact]
    public void DuplicateIntegerPairsCanReplayAfterAnyGroup()
    {
        var target = new Dictionary<int, long>(13);
        var pairs = Enumerable.Range(0, 13).Select(i => new KeyValuePair<int, long>(i, i + (1L << 40))).ToArray();
        Assert.False(LuminPackMarshal.TryPopulateJsonIntegerKeys(target, pairs, pairs.Length + 1));
        Assert.False(LuminPackMarshal.TryPopulateJsonIntegerKeys(new Dictionary<int, long>(3), pairs, pairs.Length));
        var comparer = EqualityComparer<int>.Create((x, y) => x == y, _ => throw new InvalidOperationException());
        Assert.False(LuminPackMarshal.TryPopulateJsonIntegerKeys(new Dictionary<int, long>(13, comparer), pairs, pairs.Length));
        for (int index = 1; index < pairs.Length; index++)
        {
            var duplicate = pairs.ToArray();
            duplicate[index] = new(0, long.MaxValue);
            Assert.False(LuminPackMarshal.TryPopulateJsonIntegerKeys(target, duplicate, duplicate.Length));
            Assert.Empty(target);
            if (LuminPackMarshal.TryGetDenseDictionaryView(target, out var view))
                Assert.All(view._buckets, head => Assert.Equal(0, head));
            var control = new Dictionary<int, long>();
            foreach (var pair in duplicate)
                control[pair.Key] = pair.Value;
            string json = "{" + string.Join(",", duplicate.Select(pair => "\"" + pair.Key + "\":" + pair.Value)) + "}";
            var original = target;
            LuminPackSerializer.DeserializeJson(json, ref target);
            Assert.Same(original, target);
            Assert.Equal(control.ToArray(), target.ToArray());
            Assert.Equal(long.MaxValue, target[0]);
            target.Clear();
        }
    }

    /// <summary>Exercises different integer widths, table growth, a changed suffix and a non-default comparer.</summary>
    [Fact]
    public void ChangedIntegerKeysKeepTheOriginalDictionaryAndComparerCalls()
    {
        var target = Enumerable.Range(0, 32).ToDictionary(i => i, i => (long)i);
        var retained = target;
        foreach (int length in new[] { 33, 8, 32, 127, 256 })
        {
            var expected = Enumerable.Range(0, length).ToDictionary(
                i => i < length / 2 ? i : -i, i => (long)i << 48);
            var input = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(expected));
            LuminPackSerializer.DeserializeJson<Dictionary<int, long>, StrictUtf8>(input, ref target);
            Assert.Same(retained, target);
            Assert.Equal(expected.ToArray(), target.ToArray());
            foreach (var pair in expected)
                Assert.Equal(pair.Value, target[pair.Key]);
        }

        int calls = 0;
        var comparer = EqualityComparer<int>.Create((x, y) => x == y, key => { calls++; return key; });
        var custom = new Dictionary<int, long>(32, comparer) { [0] = -1 };
        string json = LuminPackSerializer.SerializeJson(Enumerable.Range(0, 32).ToDictionary(i => i, i => (long)i));
        calls = 0;
        LuminPackSerializer.DeserializeJson(json, ref custom);
        Assert.Same(comparer, custom.Comparer);
        Assert.Equal(64, calls);
    }

    /// <summary>An invalid next value must expose exactly the completed prefix even to exception filters.</summary>
    [Fact]
    public void FreshIntegerPrefixIsVisibleBeforeUnwinding()
    {
        if (!LuminPackMarshal.CanPopulateDictionaryEntries<int, int>() || !LuminPackMarshal.CanScanSparseDictionary())
            return;
        ReadOnlySpan<byte> input = """{"1":10,"2":20,"3":30,"4":40,"5":50,"6":2147483648}"""u8;
        var reader = new LuminPack.Core.LuminPackJsonReader(ref input, null!);
        reader.TryConsumeObjectStart<StrictUtf8>();
        var map = new Dictionary<int, int>(8);
        var witness = map.GetEnumerator();
        bool observed = false;
        try
        {
            LuminPackMarshal.ReadJsonIntegerPrefix<StrictUtf8, int, int>(ref reader, map, false);
        }
        catch (FormatException) when (map.Count == 5 && map.TryGetValue(5, out int value) && value == 50)
        {
            observed = true;
        }
        Assert.True(observed);
        Assert.Equal(new[] { 10, 20, 30, 40, 50 }, map.Values.ToArray());
        Assert.Throws<InvalidOperationException>(() => witness.MoveNext());
        Assert.True(map.TryAdd(6, 60));
    }

    /// <summary>Checks public replay after an escape, after a duplicate and after filling the presized storage.</summary>
    [Fact]
    public void FreshIntegerPrefixRestoresTheOwnerDuplicatePolicy()
    {
        const string repeated = """{"1":10,"2":20,"3":30,"4":40,"5":50,"2":7,"6":60,"7":70,"8":80}""";
        var map = LuminPackSerializer.DeserializeJson<Dictionary<int, int>>(repeated);
        Assert.Equal(Enumerable.Range(1, 8), map.Keys);
        Assert.Equal(7, map[2]);
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson<IDictionary<int, int>>(repeated));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson<IReadOnlyDictionary<int, int>>(repeated));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson<System.Collections.ObjectModel.ReadOnlyDictionary<int, int>>(repeated));
        const string escaped = """{"1":"a","2":null,"3":"three","4":"d","5":"e","6":"f","7":"g","\u0038":"h","9":"i"}""";
        var text = LuminPackSerializer.DeserializeJson<IReadOnlyDictionary<int, string>>(escaped);
        Assert.Null(text[2]);
        Assert.Equal("h", text[8]);
        Assert.Equal("i", text[9]);
        const string suffix = """{"1":"a","2":"b","3":"c","4":"d","5":"}","6":"e","7":"f","8":"g","9":"h","10":"i"}""";
        var filled = LuminPackSerializer.DeserializeJson<Dictionary<int, string>>(suffix);
        Assert.Equal(10, filled.Count);
        Assert.Equal("}", filled[5]);
        Assert.Equal("i", filled[10]);
    }

    /// <summary>An explicit prefix probe cannot overwrite the input through either dictionary backing array.</summary>
    [Fact]
    public void FreshIntegerPrefixRejectsOverlappingStorage()
    {
        var target = new Dictionary<int, int>(16);
        if (!LuminPackMarshal.TryGetDenseDictionaryView(target, out var view))
            return;
        Check(MemoryMarshal.AsBytes(view._entries.AsSpan()), target);
        Check(MemoryMarshal.AsBytes(view._buckets.AsSpan()), target);
        target.Add(9, 900);
        Assert.Equal(900, target[9]);

        static void Check(Span<byte> storage, Dictionary<int, int> destination)
        {
            ReadOnlySpan<byte> json = """{"1":1,"2":2,"3":3,"4":4}"""u8;
            json.CopyTo(storage.Slice(1));
            ReadOnlySpan<byte> input = storage.Slice(1, json.Length);
            var reader = new LuminPack.Core.LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<StrictUtf8>();
            var before = (reader.Position, reader.CurrentTokenType, reader.GrammarState);
            LuminPackMarshal.ReadJsonIntegerPrefix<StrictUtf8, int, int>(ref reader, destination, false);
            Assert.Equal(before, (reader.Position, reader.CurrentTokenType, reader.GrammarState));
            Assert.True(input.SequenceEqual(json));
            Assert.Empty(destination);
            storage.Clear();
        }
    }

    /// <summary>Checks short integer map sizing without allowing lookahead to advance or validate the reader.</summary>
    [Fact]
    public void ShortIntegerMapsCanReserveFourOrMorePairs()
    {
        ReadOnlySpan<byte> input = """{"1":1,"2":2,"3":3,"4":4}"""u8;
        var reader = new LuminPack.Core.LuminPackJsonReader(ref input, null!);
        reader.TryConsumeObjectStart<StrictUtf8>();
        int before = reader.Position;
        Assert.Equal(0, reader.GetObjectCapacityHint<StrictUtf8>(64));
        Assert.Equal(0, reader.GetObjectCapacityHint<StrictUtf8>(0));
        Assert.Equal(4, reader.GetObjectCapacityHint<StrictUtf8>(23));
        Assert.Equal(before, reader.Position);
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
