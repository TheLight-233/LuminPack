#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks string reuse without changing wrapper ownership, failure state or public notifications.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class WrapperStringRefillTest
{
    /// <summary>Checks direct records, pooled continuations and ordinary fallbacks against an external writer.</summary>
    [Fact]
    public void AllocatingStringSequencesPreserveTheWholeRecord()
    {
        Assert.Equal(LuminPackSerializer.Serialize((string?[]?)null),
            LuminPackSerializer.Serialize(default(ImmutableArray<string?>)));
        foreach (int count in new[] { 0, 1, 8, 32, 64, 65 })
        {
            var items = Enumerable.Range(0, count).Select(i => (i % 5) switch
            {
                0 => "a",
                1 => "",
                2 => null,
                3 => "é\u0100",
                _ => new string('x', 60),
            }).ToArray();
            Check(items);
            if (count == 0)
                continue;
            items[count / 2] = new string('\u0100', 70_000);
            Check(items);
        }
        Check([new string('a', 1022), new string('b', 509), new string('\u0100', 253), "end"]);
        Check([new string('\u0100', 1022), null, "", "after"]);

        static void Check(string?[] items)
        {
            using var buffer = new LuminBufferWriter(true);
            LuminPackSerializer.Serialize(items, buffer);
            byte[] expected = buffer.GetSpan().ToArray();
            var list = items.ToList();
            var wrapper = new Collection<string?>(list);
            var observable = new ObservableCollection<string?>(items);
            Assert.Equal(expected, LuminPackSerializer.Serialize(items));
            var immutable = ImmutableArray.CreateRange(items);
            Assert.Equal(expected, LuminPackSerializer.Serialize(immutable));
            Assert.Equal(LuminPackSerializer.Serialize<string?[], LuminPackUtf8LengthOptions>(items),
                LuminPackSerializer.Serialize<ImmutableArray<string?>, LuminPackUtf8LengthOptions>(immutable));
            Assert.Equal(LuminPackSerializer.Serialize<string?[], LuminPackUtf16VarIntOptions>(items),
                LuminPackSerializer.Serialize<ImmutableArray<string?>, LuminPackUtf16VarIntOptions>(immutable));
            Assert.Equal(expected, LuminPackSerializer.Serialize(list));
            Assert.Equal(expected, LuminPackSerializer.Serialize(wrapper));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new Collection<string?>(items)));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyCollection<string?>(list)));
            Assert.Equal(expected, LuminPackSerializer.Serialize(observable));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyObservableCollection<string?>(observable)));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyCollectionBuilder<string?>(items)));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IEnumerable<string?>>(wrapper));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IList<string?>>(items));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IReadOnlyList<string?>>(list));
            if (items.Length <= 64)
                Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringSequenceRecord(items));
            else
                Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(items));
        }
    }

    /// <summary>Leaves custom storage and other string profiles to the selected formatter.</summary>
    [Fact]
    public void DirectSequenceRequiresKnownStorageAndMatchingProfile()
    {
        var items = new string?[] { "é", null, "\u0100", "tail" };
        var list = new DerivedList();
        list.AddRange(items);
        var wrapper = new Collection<string?>(list);
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(null));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(list));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(wrapper));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(items.Select<string?, string?>(_ => throw new InvalidOperationException())));
        Assert.Equal(LuminPackSerializer.Serialize(items), LuminPackSerializer.Serialize(wrapper));

        var known = new Collection<string?>(items);
        byte[] utf8 = LuminPackSerializer.Serialize<string?[], LuminPackUtf8LengthOptions>(items);
        Assert.NotEqual(LuminPackSerializer.Serialize(known), utf8);
        Assert.Equal(utf8, LuminPackSerializer.Serialize<Collection<string?>, LuminPackUtf8LengthOptions>(known));
        Assert.Equal(LuminPackSerializer.Serialize<string?[], LuminPackUtf16TokenOptions>(items),
            LuminPackSerializer.Serialize<List<string?>, LuminPackUtf16TokenOptions>(items.ToList()));
    }

    /// <summary>Checks short tree snapshots, oversized records and the writer fallback in actual set order.</summary>
    [Fact]
    public void SortedStringRecordsKeepOrderAndFallbacks()
    {
        var descending = Comparer<string?>.Create((left, right) => StringComparer.Ordinal.Compare(right, left));
        foreach (int count in new[] { 0, 1, 7, 8, 9, 16, 63, 64, 65 })
        {
            var set = new SortedSet<string?>(descending);
            for (int i = 0; i < count; i++)
                set.Add(i switch
                {
                    0 => null,
                    1 => "",
                    2 => "é",
                    3 => "\u754C",
                    _ => "key-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                });
            Check(set, count <= 64);
            if (count > 0)
            {
                set.Remove(null);
                set.Add(new string('\u754C', 70_000));
                Check(set, count <= 64);
            }
        }

        var derived = new DerivedStringSet { "a", "b", "c" };
        Check(derived, false);
        Check(derived.GetViewBetween("b", "c"), false);
        SortedSet<string?>? missing = null;
        Assert.Equal(LuminPackSerializer.Serialize((string?[]?)null), LuminPackSerializer.Serialize(missing));

        static void Check(SortedSet<string?> source, bool direct)
        {
            var ordered = source.ToArray();
            using var buffer = new LuminBufferWriter(true);
            LuminPackSerializer.Serialize(ordered, buffer);
            byte[] expected = buffer.GetSpan().ToArray();
            Assert.Equal(expected, LuminPackSerializer.Serialize(source));
            if (direct)
                Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringSequenceRecord(source));
            else
                Assert.Null(LuminPackCollectionAccess.TryAllocateStringSequenceRecord(source));
            Assert.Equal(LuminPackSerializer.Serialize<string?[], LuminPackUtf8LengthOptions>(ordered),
                LuminPackSerializer.Serialize<SortedSet<string?>, LuminPackUtf8LengthOptions>(source));
            Assert.Equal(LuminPackSerializer.Serialize<string?[], LuminPackUtf16TokenOptions>(ordered),
                LuminPackSerializer.Serialize<SortedSet<string?>, LuminPackUtf16TokenOptions>(source));
        }
    }

    /// <summary>Exercises the ordinary writer on a subclass with the same visible elements.</summary>
    private sealed class DerivedStringSet : SortedSet<string?> { }

    /// <summary>A derived list must retain its own enumeration contract.</summary>
    private sealed class DerivedList : List<string?> { }

    /// <summary>Overwrites earlier slots, removes the suffix and invalidates existing enumerators.</summary>
    [Fact]
    public void JsonRefillHandlesLengthChangesAndFailedItems()
    {
        string first = new string('x', 4);
        var storage = new List<string> { first, "old", "tail" };
        var value = new Collection<string>(storage);
        var builder = new ReadOnlyCollectionBuilder<string>(storage);
        var original = value;
        var oldBuilder = builder;
        using var listItems = storage.GetEnumerator();
        using var builderItems = builder.GetEnumerator();
        Assert.True(listItems.MoveNext());
        Assert.True(builderItems.MoveNext());

        const string shorter = "[\"\\u0078xxx\",null]";
        LuminPackSerializer.DeserializeJson(shorter, ref value);
        LuminPackSerializer.DeserializeJson(shorter, ref builder);
        Assert.Same(original, value);
        Assert.Same(oldBuilder, builder);
        Assert.Equal(new string?[] { "xxxx", null }, storage);
        Assert.Equal(storage, builder.ToList());
        Assert.Same(first, builder[0]);
        if (LuminPackCollectionAccess.GetSequenceStorage(value) is List<string>)
            Assert.Same(first, storage[0]);
        Assert.Throws<InvalidOperationException>(() => listItems.MoveNext());
        Assert.Throws<InvalidOperationException>(() => builderItems.MoveNext());

        const string longer = "[\"xxxx\",null,\"new\",\"\"]";
        LuminPackSerializer.DeserializeJson(longer, ref value);
        LuminPackSerializer.DeserializeJson(longer, ref builder);
        Assert.Equal(new string?[] { "xxxx", null, "new", "" }, storage);
        Assert.Equal(storage, builder.ToList());

        const string invalid = "[\"ok\",42]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref value));
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref builder));
        Assert.Equal("ok", Assert.Single(storage));
        Assert.Equal("ok", Assert.Single(builder));
        LuminPackSerializer.DeserializeJson("[]", ref value);
        LuminPackSerializer.DeserializeJson("[]", ref builder);
        Assert.Empty(storage);
        Assert.Empty(builder);
    }

    /// <summary>Retains checked strings only in an unobserved list and clears unread slots after truncation.</summary>
    [Fact]
    public void BinaryObservableRefillInvalidatesEnumeratorsAndClearsTail()
    {
        string first = new string('x', 4);
        var value = new ObservableCollection<string> { first, null!, "old" };
        var original = value;
        bool canSeed = LuminPackCollectionAccess.GetUnobservedObservableList(value) is not null;
        using var items = value.GetEnumerator();
        Assert.True(items.MoveNext());
        byte[] wire = LuminPackSerializer.Serialize(new ObservableCollection<string> { "xxxx", null!, "new" });
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire.AsSpan(), ref value));
        Assert.Same(original, value);
        if (canSeed)
            Assert.Same(first, value[0]);
        Assert.Equal(new string?[] { "xxxx", null, "new" }, value);
        Assert.Throws<InvalidOperationException>(() => items.MoveNext());

        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref value));
        if (canSeed)
            Assert.Equal(new string?[] { "xxxx", null, null }, value);
    }

    /// <summary>Checks null slots, a partial final record and resizing through a previously empty backing list.</summary>
    [Fact]
    public void BinaryInitialAndResizedStoragePublishEachCompletedString()
    {
        var incoming = new ObservableCollection<string> { "first", null!, "", new string('x', 17), "last" };
        byte[] wire = LuminPackSerializer.Serialize(incoming);
        ObservableCollection<string> value = null!;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref value));
        Assert.Equal(new string?[] { "first", null, "", new string('x', 17), null }, value);
        var previous = value;
        value.Clear();
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire.AsSpan(), ref value));
        Assert.Same(previous, value);
        Assert.Equal(incoming, value);
    }

    /// <summary>Checks that a bulk reader cannot bypass the enclosing string quota.</summary>
    [Fact]
    public void BinaryObservableStringsKeepTheEnclosingLengthLimit()
    {
        byte[] wire = LuminPackSerializer.Serialize(new ObservableQuotaEnvelope { Values = new() { "ok", "too long" } });
        var target = new ObservableQuotaEnvelope();
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Equal(new string?[] { "ok", null }, target.Values);
    }

    /// <summary>Checks the version, string identity and partial state of the mutable builder backing store.</summary>
    /// <param name="width">The number of characters in each nonempty string.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(19)]
    [InlineData(42)]
    public void BinaryBuilderSlotsPreserveCompletedRecords(int width)
    {
        var original = new string('x', width);
        var builder = new ReadOnlyCollectionBuilder<string> { original, "old", "old", "tail" };
        var prior = builder;
        var incoming = new ReadOnlyCollectionBuilder<string> { new('x', width), new('y', width), new('z', width) };
        byte[] wire = LuminPackSerializer.Serialize(incoming);
        using var cursor = builder.GetEnumerator();
        Assert.True(cursor.MoveNext());
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref builder));
        Assert.Throws<InvalidOperationException>(() => cursor.MoveNext());
        Assert.Same(prior, builder);
        Assert.Equal(3, builder.Count);
        Assert.Same(original, builder[0]);
        Assert.Equal(incoming[1], builder[1]);
        Assert.Equal("old", builder[2]);
        incoming.Add(null!);
        incoming.Add("");
        incoming.Add(new string('\u96EA', width));
        wire = LuminPackSerializer.Serialize(incoming);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref builder));
        Assert.Same(prior, builder);
        Assert.Same(original, builder[0]);
        Assert.Equal(incoming.ToArray(), builder.ToArray());
    }

    /// <summary>Checks the enclosing text limit on the builder's binary span reader.</summary>
    [Fact]
    public void BinaryBuilderStringsKeepTheEnclosingLengthLimit()
    {
        var wire = LuminPackSerializer.Serialize(new BuilderQuotaEnvelope { Values = new() { "okay", "too long" } });
        var target = new BuilderQuotaEnvelope();
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Equal(new string?[] { "okay", null }, target.Values);
    }

    /// <summary>Checks publication of each complete string and retention of equal array slots.</summary>
    /// <param name="width">The length of the short or medium compact strings.</param>
    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(16)]
    [InlineData(19)]
    [InlineData(33)]
    public void BinaryArrayWrapperKeepsCheckedSlots(int width)
    {
        string kept = new('a', width);
        string[] items = [new('a', width), new('b', width), new('c', width), new('d', width), null!, "", new('\u96EA', width)];
        string[] storage = [kept, "old", "old", "old", "old", "old", "last"];
        var prior = new ReadOnlyCollection<string>(storage);
        var value = prior;
        byte[] wire = LuminPackSerializer.Serialize(new ReadOnlyCollection<string>(items));
        bool reuse = LuminPackCollectionAccess.GetArrayBackedWrapperItems(prior, storage.Length) is not null;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref value));
        Assert.Same(prior, value);
        Assert.Same(kept, storage[0]);
        if (reuse)
            Assert.Equal(items[..^1], storage[..^1]);
        else
            Assert.Equal("old", storage[1]);
        Assert.Equal("last", storage[^1]);

        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire.AsSpan(), ref value));
        Assert.Equal(items, value.ToArray());
        Assert.Equal(reuse, ReferenceEquals(prior, value));
        if (reuse)
            Assert.Same(kept, value[0]);
    }

    /// <summary>Checks a seeded or changed first value and the independent tail of the replacement list.</summary>
    /// <param name="match">Whether the first string is equal to the prior one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BinaryReadOnlyObservablePublishesOnlyACompleteList(bool match)
    {
        string first = new('p', 9);
        string second = new('q', 11);
        var source = new ObservableCollection<string> { first, second, "old", "old tail" };
        var original = new ReadOnlyObservableCollection<string>(source);
        var result = original;
        string[] items = [match ? new('p', 9) : "changed", new('q', 11), null!, new('\u96EA', 7)];
        var wire = LuminPackSerializer.Serialize(new ReadOnlyObservableCollection<string>(new(items)));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref result));
        Assert.Same(original, result);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref result));
        Assert.NotSame(original, result);
        if (match && LuminPackCollectionAccess.GetSequenceStorage(original) is List<string>)
        {
            Assert.Same(first, result[0]);
            Assert.Same(second, result[1]);
        }
        Assert.Equal(new[] { first, second, "old", "old tail" }, original.ToArray());
        source.Clear();
        Assert.Equal(items, result.ToArray());
    }

    /// <summary>Applies an outer quota to both array slots and the private observable tail.</summary>
    /// <param name="observable">Whether the oversized value is in the second wrapper.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BinaryReadOnlyWrappersKeepTheEnclosingQuota(bool observable)
    {
        var input = new ReadOnlyStringQuotaEnvelope
        {
            Array = new(new[] { "ok", observable ? "fine" : "oversized" }),
            Observable = new(new ObservableCollection<string> { "ok", observable ? "oversized" : "fine" })
        };
        var target = new ReadOnlyStringQuotaEnvelope();
        var prior = target.Observable;
        var wire = LuminPackSerializer.Serialize(input);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Same(prior, target.Observable);
        Assert.Equal("old", target.Observable[1]);
    }

    /// <summary>Reuses only string objects and never mutates the list of an earlier read-only wrapper.</summary>
    [Fact]
    public void BinaryReadOnlyObservableOwnsANewList()
    {
        string first = new string('p', 6);
        var source = new ObservableCollection<string> { first, "tail" };
        var value = new ReadOnlyObservableCollection<string>(source);
        var original = value;
        byte[] wire = LuminPackSerializer.Serialize(new ReadOnlyObservableCollection<string>(new() { "pppppp", "new" }));
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire.AsSpan(), ref value));
        Assert.NotSame(original, value);
        if (LuminPackCollectionAccess.GetSequenceStorage(original) is List<string>)
            Assert.Same(first, value[0]);
        Assert.Equal("tail", original[1]);
        source.Clear();
        Assert.Equal(new[] { "pppppp", "new" }, value);
    }

    /// <summary>Clears a prior unobserved collection even on failure before or after the first decoded item.</summary>
    [Fact]
    public void ObservableJsonPublishesOnlyTheCompletedPrefix()
    {
        string first = new string('q', 6);
        var value = new ObservableCollection<string> { first, "old" };
        var original = value;
        bool canSeed = LuminPackCollectionAccess.GetUnobservedObservableList(value) is not null;
        const string invalid = "[\"qqqqqq\",null,{}]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref value));
        Assert.Same(original, value);
        Assert.Equal(new string?[] { "qqqqqq", null }, value);
        if (canSeed)
            Assert.Same(first, value[0]);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[42]", ref value));
        Assert.Empty(value);
        value.Add("old");
        LuminPackSerializer.DeserializeJson("[]", ref value);
        Assert.Empty(value);
    }

    /// <summary>Preserves public notifications for direct, wrapped and base-typed observed storage.</summary>
    [Fact]
    public void ObservedBackingsReceiveResetAndAddsInOrder()
    {
        var observed = new ObservableCollection<string> { "first" };
        var events = new List<NotifyCollectionChangedAction>();
        observed.CollectionChanged += (_, args) => events.Add(args.Action);
        var expected = new[] { NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add };
        const string json = "[\"first\",\"second\"]";
        LuminPackSerializer.DeserializeJson(json, ref observed);
        Assert.Equal(expected, events);
        events.Clear();
        Collection<string> wrapper = new Collection<string>(observed);
        LuminPackSerializer.DeserializeJson(json, ref wrapper);
        Assert.Equal(expected, events);
        events.Clear();
        wrapper = observed;
        LuminPackSerializer.DeserializeJson(json, ref wrapper);
        Assert.Equal(expected, events);
        events.Clear();
        var wire = LuminPackSerializer.Serialize(new ObservableCollection<string> { "first", "second" });
        LuminPackSerializer.Deserialize(wire.AsSpan(), ref observed);
        Assert.Equal(expected, events);
    }
}

/// <summary>Checks nested wrapper reads under a bounded input policy.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed partial class ReadOnlyStringQuotaEnvelope
{
    public ReadOnlyCollection<string> Array = new(new[] { "ok", "old" });
    public ReadOnlyObservableCollection<string> Observable = new(new ObservableCollection<string> { "ok", "old" });
}

/// <summary>Exercises checked strings in the generated read-only collection builder owner.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed partial class BuilderQuotaEnvelope
{
    public ReadOnlyCollectionBuilder<string> Values = new();
}

/// <summary>Exercises checked strings in the generated observable collection owner.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed partial class ObservableQuotaEnvelope
{
    public ObservableCollection<string> Values = new();
}
#endif
