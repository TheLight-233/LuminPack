#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the boundary between in-place record reads and public collection notifications.</summary>
public sealed class ObservableRecordRefillTest
{
    /// <summary>Preserves reusable objects, clears nulls and invalidates enumerators across length changes.</summary>
    [Fact]
    public void UnobservedRecordsKeepTheirStorage()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            var first = new ObservableRecord { Text = new string('a', 11), Items = [1] };
            var text = first.Text;
            var items = first.Items;
            var target = new ObservableCollection<ObservableRecord> { first, new() };
            var original = target;
            bool supported = LuminPackCollectionAccess.GetUnobservedObservableList(target) is not null;
            var source = new ObservableCollection<ObservableRecord>
            {
                new() { Id = 3, Text = new string('a', 11), Items = [8, 13, 21] }, null!, new() { Id = 7 }
            };
            using var iterator = target.GetEnumerator();
            Assert.True(iterator.MoveNext());
            var wire = LuminPackSerializer.Serialize<ObservableCollection<ObservableRecord>, TOptions>(source);
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ObservableCollection<ObservableRecord>, TOptions>(wire, ref target));
            Assert.Same(original, target);
            Assert.Equal(3, target.Count);
            Assert.Null(target[1]);
            Assert.Equal(7, target[2].Id);
            Assert.Equal(3, target[0].Id);
            Assert.Equal(source[0].Items, target[0].Items);
            Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
            if (supported)
            {
                Assert.Same(first, target[0]);
                Assert.Same(items, first.Items);
                Assert.Same(text, first.Text);
            }
            source.RemoveAt(2);
            source.RemoveAt(1);
            wire = LuminPackSerializer.Serialize<ObservableCollection<ObservableRecord>, TOptions>(source);
            LuminPackSerializer.Deserialize<ObservableCollection<ObservableRecord>, TOptions>(wire, ref target);
            Assert.Single(target);
            source.Clear();
            wire = LuminPackSerializer.Serialize<ObservableCollection<ObservableRecord>, TOptions>(source);
            LuminPackSerializer.Deserialize<ObservableCollection<ObservableRecord>, TOptions>(wire, ref target);
            Assert.Empty(target);
        }
    }

    /// <summary>Compiling two payload element types must not replace their unobserved slot reads with a clear.</summary>
    [Fact]
    public void MultipleClosedOwnersRetainTheirConcreteSlots()
    {
        var slot = new ObservableCaption { Text = new string('x', 8) };
        var text = slot.Text;
        var target = new ObservableCollection<ObservableCaption> { slot };
        bool supported = LuminPackCollectionAccess.GetUnobservedObservableList(target) is not null;
        var bytes = LuminPackSerializer.Serialize(new ObservableCollection<ObservableCaption>
        {
            new() { Id = 14, Text = new string('x', 8) }
        });
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Equal(14, target[0].Id);
        if (supported)
        {
            Assert.Same(slot, target[0]);
            Assert.Same(text, slot.Text);
        }
    }

    /// <summary>Rejects a truncated nested list without keeping unread slots from the previous collection.</summary>
    [Fact]
    public void FailedRecordClearsUnfinishedSlots()
    {
        var target = new ObservableCollection<ObservableRecord> { new(), new(), new() };
        bool supported = LuminPackCollectionAccess.GetUnobservedObservableList(target) is not null;
        byte[] wire = LuminPackSerializer.Serialize(new ObservableCollection<ObservableRecord>
        {
            new() { Id = 12 }, new() { Items = [123] }, new()
        });
        int count = LuminPackSerializer.Serialize(new ObservableCollection<ObservableRecord> { new() { Id = 12 }, new() { Items = [123] } }).Length;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, count - 1), ref target));
        Assert.Equal(12, target[0].Id);
        if (supported)
        {
            Assert.Null(target[1]);
            Assert.Null(target[2]);
        }
    }

    /// <summary>An observer must still see a reset followed by an add for each incoming record.</summary>
    [Fact]
    public void ObservedOrDerivedCollectionsKeepPublicOperations()
    {
        var wire = LuminPackSerializer.Serialize(new ObservableCollection<ObservableRecord> { new() { Id = 4 }, null! });
        var previous = new ObservableRecord { Id = 9 };
        var target = new ObservableCollection<ObservableRecord> { previous };
        List<NotifyCollectionChangedAction> events = [];
        target.CollectionChanged += (_, change) => events.Add(change.Action);
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Equal([NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add], events);
        Assert.NotSame(previous, target[0]);
        Assert.Equal(9, previous.Id);
        var derived = new Derived();
        target = derived;
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Same(derived, target);
        Assert.Equal(2, derived.Insertions);
        Assert.Null(target[1]);
    }

    private sealed class Derived : ObservableCollection<ObservableRecord>
    {
        internal int Insertions;

        /// <inheritdoc/>
        protected override void InsertItem(int index, ObservableRecord item)
        {
            Insertions++;
            base.InsertItem(index, item);
        }
    }
}

/// <summary>Supplies a second ordinary record shape in the same observable family.</summary>
[LuminPackable]
public sealed class ObservableCaption
{
    public int Id;
    public string Text = "";
}

/// <summary>Supplies a plain binary record that owns variable text and contiguous storage.</summary>
[LuminPackable]
public sealed class ObservableRecord
{
    public int Id;
    public string Text = "";
    public List<int> Items = [];
}
#endif
