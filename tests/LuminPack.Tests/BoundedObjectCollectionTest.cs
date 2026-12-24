#if NET8_0_OR_GREATER
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest.ObjectWindows;

/// <summary>Verifies bounded class windows against the records produced by individual element calls.</summary>
public sealed class BoundedObjectCollectionTest
{
    /// <summary>Checks reused identity, null clearing and checked reads of inline positional slots.</summary>
    [Fact]
    public void ReadFixedSlotsInPlace()
    {
        WindowItem?[] rows = [new() { Id = 13, Tag = 4, Amount = long.MaxValue }, null, new() { Id = -17, Tag = 7, Amount = -5 }];
        var bytes = Counted(rows);
        var shared = new WindowItem();
        WindowItem?[] array = [shared, new(), shared];
        var original = array;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref array));
        Assert.Same(original, array);
        Assert.Same(shared, array[0]);
        Assert.Null(array[1]);
        Assert.Same(shared, array[2]);
        Assert.Equal((-17, (byte)7, -5L), (shared.Id, shared.Tag, shared.Amount));

        var list = new List<WindowItem?> { null, new(), shared };
        var previous = list;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref list));
        Assert.Same(previous, list);
        Assert.Equal((13, (byte)4, long.MaxValue), (list[0]!.Id, list[0]!.Tag, list[0]!.Amount));
        Assert.Null(list[1]);
        Assert.Same(shared, list[2]);

        for (int length = 0; length < bytes.Length; length++)
        {
            WindowItem?[]? fresh = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref fresh));
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref list));
        }
        bytes[sizeof(int)] = 2;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref array));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref list));
    }

    /// <summary>Exercises offsets, null markers, wrapper storage and a list subclass with a custom enumerator.</summary>
    [Fact]
    public void FlatStorageAndInterfacesKeepTheDeclaredSequence()
    {
        var all = Rows(151);
        var values = all[5..^7];
        var expected = Counted(values);
        var list = values.ToList();
        Assert.Equal(expected, LuminPackSerializer.Serialize(list));
        Assert.Equal(expected, LuminPackSerializer.Serialize(values.ToImmutableArray()));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new ArraySegment<WindowItem?>(all, 5, values.Length)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(all.AsMemory(5, values.Length)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyMemory<WindowItem?>(all, 5, values.Length)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new LinkedList<WindowItem?>(values)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new Collection<WindowItem?>(list)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyCollection<WindowItem?>(values)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyCollectionBuilder<WindowItem?>(list)));
        var observed = new ObservableCollection<WindowItem?>(values);
        Assert.Equal(expected, LuminPackSerializer.Serialize(observed));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyObservableCollection<WindowItem?>(observed)));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IList<WindowItem?>)list));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IReadOnlyList<WindowItem?>)values));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IEnumerable<WindowItem?>)list));
        Assert.Equal(expected, LuminPackSerializer.Serialize((ICollection<WindowItem?>)values));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IReadOnlyCollection<WindowItem?>)list));
        var reverse = new ReverseList();
        reverse.AddRange(values);
        Assert.Equal(Counted(Enumerable.Reverse(values)), LuminPackSerializer.Serialize((IEnumerable<WindowItem?>)reverse));
    }

#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Checks null slots, cursor growth and the final element of a variable-width captured sequence.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(259)]
    public void ReservedRecordsKeepEverySlot(int count)
    {
        var items = new List<WindowRecord?>();
        for (int i = 0; i < count; i++)
        {
            items.Add(i % 7 == 1 ? null : new WindowRecord
            {
                Id = i,
                Name = i == 128 ? new string('\u4E2D', 20_000) : i % 3 == 0 ? null : "entry-" + i,
                Values = i % 5 == 2 ? null : [i, -i, i * 11]
            });
        }
        byte[] expected = BitConverter.GetBytes(count)
            .Concat(items.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray();
        Assert.Equal(expected, LuminPackSerializer.Serialize((IReadOnlyList<WindowRecord?>)items));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IList<WindowRecord?>)items));
        Assert.Equal(expected, LuminPackSerializer.Serialize((ICollection<WindowRecord?>)items));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new Stack<WindowRecord?>(items)));
    }

    /// <summary>Compares partial dense prefixes, holes, growth and the exact byte limit with individual writes.</summary>
    [Fact]
    public void VariableSetRecordsResumeAtTheFirstUnwrittenSlot()
    {
        var values = new HashSet<WindowRecord?> { null };
        for (int i = 0; i < 161; i++)
            values.Add(new WindowRecord
            {
                Id = i,
                Name = i == 72 ? new string('\u4E2D', 32_767) : i % 3 == 0 ? null : "entry-" + i,
                Values = i % 5 == 2 ? null : [i, -i, i * 11]
            });
        Check(values);
        values.RemoveWhere(item => item?.Id % 5 == 1);
        Check(values);

        static void Check(HashSet<WindowRecord?> items)
        {
            byte[] expected = BitConverter.GetBytes(items.Count)
                .Concat(items.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray();
            Assert.Equal(expected, LuminPackSerializer.Serialize(items));
            Assert.Equal(expected, LuminPackSerializer.Serialize((ISet<WindowRecord?>)items));
            Assert.Equal(expected, LuminPackSerializer.Serialize((IReadOnlySet<WindowRecord?>)items));

            var guarded = Enumerable.Repeat((byte)0xBD, expected.Length + 2).ToArray();
            var span = guarded.AsSpan(1, expected.Length);
            var writer = new LuminPackWriter(ref span);
            LuminPackSerializer.Serialize(ref writer, in items);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(span.SequenceEqual(expected));
            Assert.Equal(0xBD, guarded[0]);
            Assert.Equal(0xBD, guarded[^1]);

            Array.Fill(guarded, (byte)0xBD);
            Assert.ThrowsAny<Exception>(() => WriteShort(items, guarded));
            Assert.Equal(0xBD, guarded[0]);
            Assert.Equal(0xBD, guarded[^2]);
            Assert.Equal(0xBD, guarded[^1]);
        }

        static void WriteShort(HashSet<WindowRecord?> items, byte[] guarded)
        {
            var span = guarded.AsSpan(1, guarded.Length - 3);
            var writer = new LuminPackWriter(ref span);
            LuminPackSerializer.Serialize(ref writer, in items);
        }
    }
#endif

    /// <summary>Combines short, empty and growth-forcing memory segments without duplicating the outer count.</summary>
    [Fact]
    public void SegmentsAndLargeRecordsPublishOnlyTheirActualBytes()
    {
        var data = Rows(11_901);
        var first = new Segment(data.AsMemory(0, 31));
        var last = first.Append(default).Append(data.AsMemory(31, 10_000)).Append(data.AsMemory(10_031));
        var sequence = new ReadOnlySequence<WindowItem?>(first, 0, last, last.Memory.Length);
        var expected = Counted(data);
        using var destination = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(in sequence, destination);
        Assert.True(destination.GetSpan().SequenceEqual(expected));
        Assert.Equal(expected, LuminPackSerializer.Serialize(data.ToList()));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new Stack<WindowItem?>(data)));
    }

    /// <summary>Checks discontiguous queues, the stack's bottom-first wire and sequential bag addition order.</summary>
    [Fact]
    public void QueueStackAndBagKeepTheirFraming()
    {
        var values = Rows(257);
        var queue = new Queue<WindowItem?>(values);
        for (int i = 0; i < 121; i++)
            queue.Enqueue(queue.Dequeue());
        var framed = BitConverter.GetBytes(values.Length).Concat(new byte[8]).Concat(Counted(queue)).ToArray();
        Assert.Equal(framed, LuminPackSerializer.Serialize(queue));
        var stack = new Stack<WindowItem?>(values);
        var bag = new ConcurrentBag<WindowItem?>(values);
        byte[] expected = Counted(values);
        Assert.Equal(expected, LuminPackSerializer.Serialize(stack));
        Assert.Equal(expected, LuminPackSerializer.Serialize(bag));
        Assert.Equal(values.Length, stack.Count);
        Assert.Equal(values.Length, bag.Count);
    }

    /// <summary>Repeatedly crosses the retained capacity while preserving each single-pass snapshot.</summary>
    [Fact]
    public void ConcurrentWindowsResumeAfterGrowth()
    {
        var rows = Rows(11_013);
        var queue = new ConcurrentQueue<WindowItem?>(rows);
        var stack = new ConcurrentStack<WindowItem?>(rows);
        using var blocking = new BlockingCollection<WindowItem?>(queue);
        blocking.CompleteAdding();
        var expected = Counted(rows);
        using var destination = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(in queue, destination);
        Assert.True(destination.GetSpan().SequenceEqual(expected));
        Assert.Equal(expected, LuminPackSerializer.Serialize(blocking));
        Assert.Equal(Counted(Enumerable.Reverse(rows)), LuminPackSerializer.Serialize(stack));
        Assert.Equal(rows.Length, queue.Count);
        Assert.Equal(rows.Length, stack.Count);
    }

    /// <summary>Exercises tree capture, hash and sorted ordering, two queue stacks and interface dispatch.</summary>
    [Fact]
    public void ImmutableWindowsRetainTheirTraversal()
    {
        var values = Rows(423);
        var list = values.ToImmutableList();
        var hash = values.ToImmutableHashSet();
        var sorted = values.ToImmutableSortedSet(Comparer<WindowItem?>.Create((a, b) => (b?.Id ?? -1).CompareTo(a?.Id ?? -1)));
        var frozen = values.ToFrozenSet();
        Assert.Equal(Counted(list), LuminPackSerializer.Serialize(list));
        Assert.Equal(Counted(list), LuminPackSerializer.Serialize((IImmutableList<WindowItem?>)list));
        Assert.Equal(Counted(hash), LuminPackSerializer.Serialize(hash));
        Assert.Equal(Counted(hash), LuminPackSerializer.Serialize((IImmutableSet<WindowItem?>)hash));
        Assert.Equal(Counted(sorted), LuminPackSerializer.Serialize(sorted));
        Assert.Equal(Counted(sorted), LuminPackSerializer.Serialize((IImmutableSet<WindowItem?>)sorted));
        Assert.Equal(Counted(frozen), LuminPackSerializer.Serialize(frozen));
        var stack = ImmutableStack.CreateRange(values);
        var queue = ImmutableQueue.CreateRange(values[..91]).Dequeue();
        foreach (var value in values[91..])
            queue = queue.Enqueue(value);
        var expected = Counted(values[1..]);
        Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IImmutableQueue<WindowItem?>)queue));
        Assert.Equal(Counted(stack), LuminPackSerializer.Serialize(stack));
        Assert.Equal(Counted(stack), LuminPackSerializer.Serialize((IImmutableStack<WindowItem?>)stack));
    }

    /// <summary>Verifies holes, duplicate references, sorted views and concrete and interface set order.</summary>
    [Fact]
    public void SetWindowsRespectLiveEntriesAndOrdering()
    {
        var values = Rows(313);
        var set = new HashSet<WindowItem?>(values);
        set.RemoveWhere(item => item?.Id % 5 == 2);
        set.Add(values[21]);
        var expected = Counted(set);
        Assert.Equal(expected, LuminPackSerializer.Serialize(set));
        Assert.Equal(expected, LuminPackSerializer.Serialize((ISet<WindowItem?>)set));
        Assert.Equal(expected, LuminPackSerializer.Serialize((IReadOnlySet<WindowItem?>)set));
        var sorted = new SortedSet<WindowItem?>(set, Comparer<WindowItem?>.Create((a, b) => (b?.Id ?? -1).CompareTo(a?.Id ?? -1)));
        Assert.Equal(Counted(sorted), LuminPackSerializer.Serialize(sorted));
        Assert.Equal(Counted(sorted), LuminPackSerializer.Serialize((ISet<WindowItem?>)sorted));
    }

    /// <summary>When a worst-case reservation does not fit, the exact representation still fits a bounded span.</summary>
    [Fact]
    public void NullableFieldsAndNullSlotsRespectExactDestinationLimits()
    {
        var list = Enumerable.Range(0, 143).Select(i => i % 3 == 0 ? null : new WindowOptional
        {
            Number = i,
            Amount = i % 5 == 0 ? null : (long)i * -217,
            Key = i % 7 == 0 ? Guid.Empty : null
        }).ToList();
        var expected = BitConverter.GetBytes(list.Count).Concat(list.SelectMany(value => LuminPackSerializer.Serialize(value))).ToArray();
        Assert.Equal(expected, LuminPackSerializer.Serialize(list));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new Stack<WindowOptional?>(list)));
        var queue = new ConcurrentQueue<WindowOptional?>(list);
        Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
        Assert.Equal(expected, LuminPackSerializer.Serialize(list.ToImmutableList()));
        foreach (int extra in new[] { 0, 1, 19, 8_192 })
        {
            var bytes = Enumerable.Repeat((byte)0xBD, expected.Length + 18 + extra).ToArray();
            var slice = bytes.AsSpan(9, expected.Length + extra);
            var writer = new LuminPackWriter(ref slice);
            LuminPackSerializer.Serialize(ref writer, in list);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(slice[..expected.Length].SequenceEqual(expected));
            slice.Fill(0xBD);
            writer = new LuminPackWriter(ref slice);
            LuminPackSerializer.Serialize(ref writer, in queue);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(slice[..expected.Length].SequenceEqual(expected));
            Assert.All(bytes.Take(9).Concat(bytes.Skip(expected.Length + 9)), value => Assert.Equal(0xBD, value));
        }
    }

    /// <summary>Returns distinct records with intentionally noncontiguous field addresses and null slots.</summary>
    /// <param name="count">The number of slots.</param>
    /// <returns>A reproducible sequence of field values.</returns>
    private static WindowItem?[] Rows(int count) => Enumerable.Range(0, count)
        .Select(id => id % 13 == 0 ? null : new WindowItem { Id = id, Tag = (byte)id, Amount = -37L * id }).ToArray();

    /// <summary>Encodes the count and independent element records.</summary>
    /// <param name="source">The expected traversal.</param>
    /// <returns>The reference bytes.</returns>
    private static byte[] Counted(IEnumerable<WindowItem?> source)
    {
        var rows = source.ToArray();
        return BitConverter.GetBytes(rows.Length).Concat(rows.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray();
    }

    private sealed class ReverseList : List<WindowItem?>, IEnumerable<WindowItem?>
    {
        /// <inheritdoc/>
        IEnumerator<WindowItem?> IEnumerable<WindowItem?>.GetEnumerator() => Enumerable.Reverse(ToArray()).GetEnumerator();
    }

    private sealed class Segment : ReadOnlySequenceSegment<WindowItem?>
    {
        /// <summary>Creates a segment over the given memory.</summary>
        /// <param name="memory">The segment contents.</param>
        internal Segment(ReadOnlyMemory<WindowItem?> memory) => Memory = memory;

        /// <summary>Appends a segment after this one.</summary>
        /// <param name="memory">The next segment's contents.</param>
        /// <returns>The new tail.</returns>
        internal Segment Append(ReadOnlyMemory<WindowItem?> memory)
        {
            var next = new Segment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }
}

#if LUMINPACK_NEXT_GENERATOR
/// <summary>A positional record with a string and a captured raw list.</summary>
[LuminPackable]
public sealed partial class WindowRecord
{
    public int Id;
    public string? Name;
    public List<int>? Values;
}
#endif

/// <summary>A class with mixed field widths.</summary>
[LuminPackable]
public sealed partial class WindowItem
{
    public int Id;
    public byte Tag;
    public long Amount;
}

/// <summary>A class whose width depends on the nullable presence flags.</summary>
[LuminPackable]
public sealed partial class WindowOptional
{
    public int Number;
    public long? Amount;
    public Guid? Key;
}
#endif
