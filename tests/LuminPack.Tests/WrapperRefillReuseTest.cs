#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks binary reuse of collection wrappers that reads string and object elements over the previous items.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class WrapperRefillReuseTest
{
    /// <summary>Keeps the wrappers and string references and allocates nothing for repeated identical input.</summary>
    [Fact]
    public void RepeatedStringReuseKeepsIdentityWithoutAllocation()
    {
        var items = Enumerable.Range(0, 300).Select(index => "item-" + index).ToList();

        var collection = new Collection<string>(new List<string>());
        AssertStableReuse(LuminPackSerializer.Serialize(new Collection<string>(items)), ref collection, items);

        var readOnly = new ReadOnlyCollection<string>(Array.Empty<string>());
        AssertStableReuse(LuminPackSerializer.Serialize(new ReadOnlyCollection<string>(items)), ref readOnly, items);

        var builder = new ReadOnlyCollectionBuilder<string>();
        AssertStableReuse(LuminPackSerializer.Serialize(new ReadOnlyCollectionBuilder<string>(items)), ref builder, items);
    }

    /// <summary>Keeps exact empty wrappers of strings and objects and replaces other backing shapes.</summary>
    [Fact]
    public void EmptyArrayBackedReadOnlyWrappersKeepIdentity()
    {
        var text = new ReadOnlyCollection<string>(Array.Empty<string>());
        byte[] textWire = LuminPackSerializer.Serialize(text);
        var originalText = text;
        Assert.Equal(textWire.Length, LuminPackSerializer.Deserialize(textWire.AsSpan(), ref text));
        Assert.Same(originalText, text);
        Assert.Empty(text);

        var objects = new ReadOnlyCollection<WrapperRefillItem>(Array.Empty<WrapperRefillItem>());
        byte[] objectWire = LuminPackSerializer.Serialize(objects);
        var originalObjects = objects;
        Assert.Equal(objectWire.Length, LuminPackSerializer.Deserialize(objectWire.AsSpan(), ref objects));
        Assert.Same(originalObjects, objects);
        Assert.Empty(objects);

        text = new ReadOnlyCollection<string>(new List<string>());
        originalText = text;
        Assert.Equal(textWire.Length, LuminPackSerializer.Deserialize(textWire.AsSpan(), ref text));
        Assert.NotSame(originalText, text);
        Assert.Empty(text);
    }

    /// <summary>Replaces framework read-only backings with a writable list instead of clearing or adding to them.</summary>
    [Fact]
    public void FixedCollectionBackingsAreReplaced()
    {
        var array = new[] { 7, 8 };
        var target = new Collection<int>(array);
        var original = target;
        byte[] wire = LuminPackSerializer.Serialize(new Collection<int> { 1, 2 });
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire.AsSpan(), ref target));
        Assert.NotSame(original, target);
        Assert.Equal(new[] { 7, 8 }, array);
        Assert.Equal(new[] { 1, 2 }, target);
        target.Add(3);
        Assert.Equal(3, target.Count);

        var fixedText = new ReadOnlyCollection<string>(new List<string> { "old" });
        var text = new Collection<string>(fixedText);
        var originalText = text;
        byte[] empty = LuminPackSerializer.Serialize(new Collection<string>());
        Assert.Equal(empty.Length, LuminPackSerializer.Deserialize(empty.AsSpan(), ref text));
        Assert.NotSame(originalText, text);
        Assert.Empty(text);
        Assert.Equal("old", Assert.Single(fixedText));
    }

    /// <summary>Grows and shrinks reused wrappers, reusing object elements and invalidating builder enumerators.</summary>
    [Fact]
    public void ObjectElementsAreReusedAcrossLengthChanges()
    {
        foreach (int existing in new[] { 0, 2, 8 })
        {
            foreach (int incoming in new[] { 0, 1, 3, 8, 20 })
            {
                var source = Enumerable.Range(0, incoming).Select(index => new WrapperRefillItem { Id = index }).ToList();
                var old = Enumerable.Range(0, existing).Select(index => new WrapperRefillItem { Id = -index - 1 }).ToList();

                var collection = new Collection<WrapperRefillItem>(old.ToList());
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new Collection<WrapperRefillItem>(source)), ref collection);
                AssertReused(source, old, collection);
                collection.Add(new WrapperRefillItem { Id = 99 });
                Assert.Equal(incoming + 1, collection.Count);

                var readOnly = new ReadOnlyCollection<WrapperRefillItem>(old.ToArray());
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new ReadOnlyCollection<WrapperRefillItem>(source)), ref readOnly);
                Assert.Equal(source.Select(item => item.Id), readOnly.Select(item => item.Id));
                if (existing == incoming)
                    Assert.Equal(old, readOnly);

                var builder = new ReadOnlyCollectionBuilder<WrapperRefillItem>(old);
                var enumerator = builder.GetEnumerator();
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new ReadOnlyCollectionBuilder<WrapperRefillItem>(source)), ref builder);
                AssertReused(source, old, builder);
                if (existing != 0 || incoming != 0)
                    Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
                builder.Add(new WrapperRefillItem { Id = 99 });
                Assert.Equal(incoming + 1, builder.Count);
                Assert.Equal(99, builder.ToReadOnlyCollection()[incoming].Id);
            }
        }
    }

    /// <summary>Commits completed slots in place but publishes a replacement only after the entire record.</summary>
    [Fact]
    public void ReadOnlyObjectArraysKeepTheirPublicationBoundary()
    {
        var first = new ReusableMatrixEntry { Id = 17, Items = [1, 3] };
        var last = new ReusableMatrixEntry { Id = 29, Items = [2, 4] };
        var source = new ReadOnlyCollection<ReusableMatrixEntry>(new[] { first, null!, last });
        byte[] bytes = LuminPackSerializer.Serialize(source);
        byte[] frame = new byte[bytes.Length + 3];
        bytes.CopyTo(frame, 3);

        var old = new ReusableMatrixEntry { Id = -1, Items = [9] };
        var backing = new[] { old, new ReusableMatrixEntry(), new ReusableMatrixEntry() };
        var existing = new ReadOnlyCollection<ReusableMatrixEntry>(backing);
        var target = existing;
        var list = old.Items;
        int throughNull = sizeof(int) + LuminPackSerializer.Serialize(first).Length + 1;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(frame.AsSpan(3, throughNull), ref target));
        Assert.Same(existing, target);
        Assert.Same(old, backing[0]);
        Assert.Same(list, old.Items);
        Assert.Equal(first.Id, old.Id);
        Assert.Equal(first.Items, list);
        Assert.Null(backing[1]);

        foreach (var other in new IList<ReusableMatrixEntry>[]
        {
            new ReusableMatrixEntry[] { new() },
            new List<ReusableMatrixEntry> { new(), new(), new() },
            new CovariantMatrixEntry[] { new(), new(), new() }
        })
        {
            var original = new ReadOnlyCollection<ReusableMatrixEntry>(other);
            var prior = original[0];
            target = original;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(frame.AsSpan(3, bytes.Length - 1), ref target));
            Assert.Same(original, target);
            Assert.Same(prior, target[0]);
            Assert.Equal(0, prior.Id);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(frame.AsSpan(3), ref target));
            Assert.NotSame(original, target);
            Assert.Equal(first.Id, target[0].Id);
            Assert.Null(target[1]);
            Assert.Equal(last.Items, target[2].Items);
        }
    }

    /// <summary>A derived collection keeps its overridden clear and still receives the record.</summary>
    [Fact]
    public void DerivedCollectionStillClears()
    {
        var source = new Collection<string>(new List<string> { "a", "b" });
        Collection<string> target = new CountingCollection { "x", "y", "z" };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
        Assert.Equal(source, target);
        Assert.Equal(1, ((CountingCollection)target).Clears);
    }

    /// <summary>Reads into the exact dictionary behind a reused read-only dictionary, keeping the values by key.</summary>
    [Fact]
    public void ReadOnlyDictionaryReusesItsBackingDictionary()
    {
        var source = new ReadOnlyDictionary<string, WrapperRefillItem>(Enumerable.Range(0, 40)
            .ToDictionary(index => "key-" + index, index => new WrapperRefillItem { Id = index }));
        byte[] wire = LuminPackSerializer.Serialize(source);
        var backing = Enumerable.Range(0, 20).ToDictionary(index => "key-" + index, index => new WrapperRefillItem { Id = -index });
        var item = backing["key-3"];
        var target = new ReadOnlyDictionary<string, WrapperRefillItem>(backing);
        var alias = target;
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Same(alias, target);
        Assert.Same(item, target["key-3"]);
        Assert.Equal(source.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value.Id)),
            target.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value.Id)));

        var sorted = new SortedDictionary<string, WrapperRefillItem> { ["old"] = new WrapperRefillItem() };
        var other = new ReadOnlyDictionary<string, WrapperRefillItem>(sorted);
        var otherAlias = other;
        LuminPackSerializer.Deserialize(wire, ref other);
        Assert.NotSame(otherAlias, other);
        Assert.Equal(40, other.Count);
        Assert.Equal("old", Assert.Single(sorted).Key);
    }

    private static void AssertStableReuse<T>(byte[] wire, ref T target, List<string> expected) where T : class, IEnumerable<string>
    {
        var alias = target;
        LuminPackSerializer.Deserialize(wire, ref target);
        alias = target;
        string first = target.First();
        LuminPackSerializer.Deserialize(wire, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        LuminPackSerializer.Deserialize(wire, ref target);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(alias, target);
        Assert.Same(first, target.First());
        Assert.Equal(expected, target);
        Assert.Equal(0, allocated);
    }

    private static void AssertReused(List<WrapperRefillItem> source, List<WrapperRefillItem> old, IList<WrapperRefillItem> actual)
    {
        Assert.Equal(source.Select(item => item.Id), actual.Select(item => item.Id));
        for (int index = 0; index < Math.Min(old.Count, source.Count); index++)
            Assert.Same(old[index], actual[index]);
    }

    private sealed class CountingCollection : Collection<string>
    {
        public int Clears;

        protected override void ClearItems()
        {
            Clears++;
            base.ClearItems();
        }
    }
}

/// <summary>An ordinary element reused in place.</summary>
[LuminPackable]
public partial class WrapperRefillItem
{
    /// <summary>The identifier.</summary>
    public int Id;
}
#endif
