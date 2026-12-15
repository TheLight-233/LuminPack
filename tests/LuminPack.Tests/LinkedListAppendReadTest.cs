#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks linked-list reads that link nodes while decoding and publish them once.</summary>
public sealed class LinkedListAppendReadTest
{
    /// <summary>Fresh reads build the same circular list as <c>AddLast</c>; reused reads keep the existing nodes in order.</summary>
    [Fact]
    public void StringListsMatchAddLast()
    {
        foreach (int count in new[] { 1, 2, 3, 8, 257 })
        {
            var source = new LinkedList<string?>(Enumerable.Range(0, count).Select(index => index % 7 == 3 ? null : "item-" + index));
            byte[] wire = LuminPackSerializer.Serialize(source);
            LinkedList<string?>? fresh = null;
            LuminPackSerializer.Deserialize(wire, ref fresh);
            Check(source, fresh!);
            var reused = new LinkedList<string?>(new[] { "old", "older" });
            var alias = reused;
            var stale = reused.First!;
            LuminPackSerializer.Deserialize(wire, ref reused);
            Assert.Same(alias, reused);
            Assert.Same(stale, reused.First);
            Assert.Same(reused, stale.List);
            Check(source, reused);
            reused.AddFirst("head");
            reused.RemoveLast();
            Assert.Equal(count, reused.Count);
            Assert.Equal("head", reused.First!.Value);
        }
    }

    /// <summary>Matches the forward sequence and node identities at the two-ended traversal boundaries.</summary>
    [Fact]
    public void RawRingRespectsWidthsAndBothEnds()
    {
        var random = new Random(293);
        foreach (int length in new[] { 0, 1, 15, 16, 17, 63, 64, 127, 128, 129, 255, 256, 257, 511, 512, 513, 4097 })
        {
            int[] items = Enumerable.Range(0, length).Select(_ => random.Next()).ToArray();
            var source = new LinkedList<int>(items);
            byte[] payload = LuminPackSerializer.Serialize(source);
            Assert.Equal(LuminPackSerializer.Serialize(items), payload);
            var target = new LinkedList<int>(new int[length]);
            var identity = target;
            var nodes = new List<LinkedListNode<int>>();
            for (var node = target.First; node != null; node = node.Next)
                nodes.Add(node);
            Assert.Equal(payload.Length, LuminPackSerializer.Deserialize(payload, ref target));
            Assert.Same(identity, target);
            Assert.Equal(items, target);
            Assert.Equal(Enumerable.Reverse(items), target.Reverse());
            for (int i = 0; i < length; i++)
            {
                Assert.Same(target, nodes[i].List);
                Assert.Equal(items[i], nodes[i].Value);
                Assert.Same(i == 0 ? null : nodes[i - 1], nodes[i].Previous);
                Assert.Same(i == length - 1 ? null : nodes[i + 1], nodes[i].Next);
            }

            long[] wide = items.Select(i => (long)i << 32 | (uint)~i).ToArray();
            var chain = new LinkedList<long>(wide);
            var prior = chain.First;
            byte[] bytes = LuminPackSerializer.Serialize(chain);
            Assert.Equal(LuminPackSerializer.Serialize(wide), bytes);
            long[] changed = wide.Select(i => ~i).ToArray();
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref chain);
            Assert.Same(prior, chain.First);
            Assert.Equal(changed, chain);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref chain));
            Assert.Equal(changed, chain);
        }
    }

    /// <summary>Follows relinked nodes in order and declines incomplete windows without publishing a header.</summary>
    [Theory]
    [InlineData(15)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(1000)]
    public void RawWritesRespectRelinkedNodesAndExactWindows(int length)
    {
        var items = Enumerable.Range(0, length).ToArray();
        var wide = items.Select(i => (long)i << 32 | (uint)~i).ToArray();
        var list = new LinkedList<int>(items);
        var chain = new LinkedList<long>(wide);
        Relink(list);
        Relink(chain);
        byte[] expected = LuminPackSerializer.Serialize(list.ToArray());
        byte[] expectedWide = LuminPackSerializer.Serialize(chain.ToArray());
        Assert.Equal(expected, LuminPackSerializer.Serialize(list));
        Assert.Equal(expectedWide, LuminPackSerializer.Serialize(chain));
        CheckWindows(list, expected);
        CheckWindows(chain, expectedWide);

        static void Relink<T>(LinkedList<T> source)
        {
            var moved = source.First!;
            source.Remove(moved);
            source.AddBefore(source.Last!, moved);
        }
    }

    /// <summary>Checks the raw helper's exact output or unchanged fallback on the current closed layout.</summary>
    /// <typeparam name="T">The native element type.</typeparam>
    /// <param name="list">The relinked source.</param>
    /// <param name="expected">The reference array record.</param>
    private static void CheckWindows<T>(LinkedList<T> list, byte[] expected) where T : unmanaged
    {
        var moved = list.Last!.Previous;
        bool verified = LuminPackCollectionAccess.BeginLinkedList(new LinkedList<T>()).Direct;
        foreach (int size in new[] { expected.Length - 1, expected.Length })
        {
            byte[] storage = Enumerable.Repeat((byte)0xB7, expected.Length + 8).ToArray();
            var output = storage.AsSpan(3, size);
            var writer = new LuminPackWriter(ref output);
            bool written = LuminPackCollectionAccess.TryWriteLinkedListRaw(ref writer, list);
            if (size < expected.Length)
                Assert.False(written);
            else if (verified)
                Assert.True(written);
            Assert.Equal(written ? expected.Length : 0, writer.Position);
            if (written)
                Assert.True(output.SequenceEqual(expected));
            Assert.False(storage.AsSpan(0, 3).ContainsAnyExcept((byte)0xB7));
            Assert.False(storage.AsSpan(3 + writer.Position).ContainsAnyExcept((byte)0xB7));
            Assert.Same(moved, list.Last!.Previous);
        }
    }

    /// <summary>Fills an exact empty list from staged items and preserves ring ownership and order.</summary>
    [Fact]
    public void StagedFillLinksAnExactList()
    {
        string?[] items = ["a", null, "c", "unused"];
        var actual = new LinkedList<string?>();
        LuminPackCollectionAccess.FillLinkedList(actual, items, 3);
        Check(new LinkedList<string?>(items.Take(3)), actual);
        actual.RemoveLast();
        actual.AddFirst("head");
        Assert.Equal(new[] { "head", "a", null }, actual);
    }

    /// <summary>A truncated record leaves a fresh-or-cleared list empty and a reused list with its completed prefix.</summary>
    [Fact]
    public void TruncatedReadsKeepAConsistentList()
    {
        var source = new LinkedList<string?>(new[] { "a", "b", "c" });
        byte[] wire = LuminPackSerializer.Serialize(source);
        foreach (var original in new LinkedList<string?>[] { new(), new DerivedStringList() })
        {
            var empty = original;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref empty));
            Assert.Same(original, empty);
            Assert.Empty(empty);
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref empty));
            Assert.Same(original, empty);
            Check(source, empty);
        }

        var target = new LinkedList<string?>(new[] { "old" });
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        Assert.Equal(new[] { "a", "b" }, target);
        target.AddLast("x");
        Assert.Equal(new[] { "a", "b", "x" }, target);
        Assert.Equal(new[] { "x", "b", "a" }, target.Reverse());
    }

    /// <summary>Reuses object elements and nodes in place, growing and shrinking the list.</summary>
    [Fact]
    public void ReusedListsKeepNodesAndElements()
    {
        foreach (int existing in new[] { 1, 3, 6 })
        {
            foreach (int incoming in new[] { 1, 3, 6 })
            {
                var target = new LinkedList<LinkedListReuseItem?>(Enumerable.Range(0, existing).Select(index => new LinkedListReuseItem { Id = -index }));
                var nodes = new List<LinkedListNode<LinkedListReuseItem?>>();
                for (var node = target.First; node is not null; node = node.Next)
                    nodes.Add(node);
                var items = target.ToArray();
                var source = new LinkedList<LinkedListReuseItem?>(Enumerable.Range(0, incoming).Select(index => index == 1 ? null : new LinkedListReuseItem { Id = index }));
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
                Assert.Equal(source.Select(item => item?.Id), target.Select(item => item?.Id));
                int shared = Math.Min(existing, incoming);
                var current = target.First;
                for (int index = 0; index < shared; index++, current = current!.Next)
                {
                    Assert.Same(nodes[index], current);
                    if (index != 1)
                        Assert.Same(items[index], current!.Value);
                }
                for (int index = shared; index < existing; index++)
                    Assert.Null(nodes[index].List);
                Assert.Equal(target.Reverse().Select(item => item?.Id), source.Reverse().Select(item => item?.Id));
            }
        }
    }

    /// <summary>Compares content, links, ownership and both traversal directions.</summary>
    /// <param name="expected">The source list.</param>
    /// <param name="actual">The read list.</param>
    private static void Check(LinkedList<string?> expected, LinkedList<string?> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected, actual);
        Assert.Equal(expected.Reverse(), actual.Reverse());
        for (var node = actual.First; node is not null; node = node.Next)
            Assert.Same(actual, node.List);
        Assert.Null(actual.First!.Previous);
        Assert.Null(actual.Last!.Next);
    }

    /// <summary>A destination whose derived type requires the public staged fill path.</summary>
    private sealed class DerivedStringList : LinkedList<string?> { }
}
/// <summary>An ordinary element reused in place by linked-list reads.</summary>
[LuminPackable]
public partial class LinkedListReuseItem
{
    /// <summary>The identifier.</summary>
    public int Id;
}
#endif
