#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact string reuse without changing enqueue order, publication boundaries or ownership.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class PriorityStringRefillTest
{
    /// <summary>Preserves duplicate priorities and invalidates outstanding enumerators even on a full match.</summary>
    [Fact]
    public void MatchingHeapReusesCheckedStringsAndInvalidatesIterators()
    {
        var queue = Create(64);
        var alias = queue;
        var expected = queue.UnorderedItems.ToArray();
        var json = LuminPackSerializer.SerializeJson(queue);
        var binary = LuminPackSerializer.Serialize(queue);
        using var old = queue.UnorderedItems.GetEnumerator();
        Assert.True(old.MoveNext());
        LuminPackSerializer.Deserialize(binary, ref queue);
        Assert.Throws<InvalidOperationException>(() => old.MoveNext());
        Assert.Equal(expected, queue.UnorderedItems);
        using var other = queue.UnorderedItems.GetEnumerator();
        Assert.True(other.MoveNext());
        LuminPackSerializer.DeserializeJson(json, ref queue);
        Assert.Throws<InvalidOperationException>(() => other.MoveNext());
        Assert.Same(alias, queue);
        Assert.Equal(expected, queue.UnorderedItems);
        if (Unsafe.SizeOf<IntPtr>() == 8 && LuminPackCollectionAccess.TryGetPriorityQueueTraversal(queue, out var nodes, out _))
            Assert.Same(expected[18].Element, nodes[18].Element);
    }

    /// <summary>Changed heap order promotes only through the already completed prefix.</summary>
    [Fact]
    public void DecreasesTiesMissingItemsAndGrowthFollowEnqueue()
    {
        var queue = Create(16);
        var incoming = Enumerable.Range(0, 73).Select(i => (Text: "v" + i, Priority: (37 * i) % 11 - 5)).ToArray();
        var expected = new PriorityQueue<string, int>();
        foreach (var pair in incoming)
            expected.Enqueue(pair.Text, pair.Priority);
        string json = "[" + string.Join(",", incoming.Select(pair => $"[\"{pair.Text}\",{pair.Priority},false]")) + "]";
        LuminPackSerializer.DeserializeJson(json, ref queue);
        Assert.Equal(expected.UnorderedItems.ToArray(), queue.UnorderedItems.ToArray());
        LuminPackSerializer.DeserializeJson("[[\"v0\",5],[],[\"v1\"],[null,3]]", ref queue);
        expected.Clear();
        expected.Enqueue("v0", 5);
        expected.Enqueue(null!, 0);
        expected.Enqueue("v1", 0);
        expected.Enqueue(null!, 3);
        Assert.Equal(expected.UnorderedItems.ToArray(), queue.UnorderedItems.ToArray());
    }

    /// <summary>Each completed pair remains visible after an error while unread references are released.</summary>
    [Fact]
    public void ShortAndInvalidInputsReleaseUnusedSlots()
    {
        var queue = Create(96);
        var bytes = LuminPackSerializer.Serialize(queue);
        var ordered = queue.UnorderedItems.ToArray();
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref queue));
        Assert.Equal(ordered.Take(95), queue.UnorderedItems);
        CheckTail(queue, 96);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[[\"a\",2],[\"b\",1],[42,4]]", ref queue));
        Assert.Equal(new[] { ("b", 1), ("a", 2) }, queue.UnorderedItems.ToArray());
        CheckTail(queue, 96);
        queue = Create(96);
        LuminPackSerializer.DeserializeJson("[]", ref queue);
        Assert.Empty(queue.UnorderedItems);
        CheckTail(queue, 96);
    }

    /// <summary>Other numeric priorities and reverse comparison follow the corresponding framework ordering.</summary>
    [Fact]
    public void NumericPrioritiesAndCustomComparersRemainObservable()
    {
        var queue = new PriorityQueue<string, long>();
        for (int i = 0; i < 30; i++)
            queue.Enqueue("v" + i, long.MaxValue - i);
        var data = LuminPackSerializer.Serialize(queue);
        var expected = queue.UnorderedItems.ToArray();
        LuminPackSerializer.Deserialize(data, ref queue);
        Assert.Equal(expected, queue.UnorderedItems);
        var comparer = Comparer<long>.Create((x, y) => y.CompareTo(x));
        var other = new PriorityQueue<string, long>(expected, comparer);
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(queue), ref other);
        Assert.Same(comparer, other.Comparer);
        Assert.Equal("v0", other.Dequeue());
        LuminPackSerializer.Deserialize(data, ref other);
        Assert.Equal("v0", other.Dequeue());
    }

    /// <summary>JSON read-only dictionaries keep a separate backing even when all strings are identical.</summary>
    [Fact]
    public void ReadOnlyResultsRemainIndependentAndPublishOnlyOnSuccess()
    {
        var backing = Enumerable.Range(0, 80).ToDictionary(i => "key-" + i, i => "text-" + i);
        var target = new ReadOnlyDictionary<string, string>(backing);
        var old = target;
        var key = backing.Keys.First();
        var content = backing[key];
        var json = LuminPackSerializer.SerializeJson(target);
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.NotSame(old, target);
        if (LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(old) is not null)
        {
            Assert.Same(key, target.Keys.First());
            Assert.Same(content, target[key]);
        }
        backing.Clear();
        Assert.Equal(80, target.Count);
        var prior = target;
        const string duplicate = "{\"a\":\"one\",\"a\":\"two\"}";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref target));
        Assert.Same(prior, target);
        Assert.Equal("text-7", prior["key-7"]);
        var items = new ReadOnlyDictionary<int, string>(Enumerable.Range(0, 64).ToDictionary(i => i, i => "text-" + i));
        var previous = items;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(items), ref items);
        Assert.NotSame(previous, items);
        Assert.Equal(previous.ToArray(), items.ToArray());
        LuminPackSerializer.DeserializeJson("[[8,\"changed\"],[4,\"text-4\"]]", ref items);
        Assert.Equal("changed", items[8]);
        Assert.Equal("text-8", previous[8]);
    }

    /// <summary>Builds an ordinary heap with repeated integer priorities.</summary>
    /// <param name="count">The number of old slots.</param>
    /// <returns>The original queue.</returns>
    private static PriorityQueue<string, int> Create(int count)
    {
        var queue = new PriorityQueue<string, int>(count);
        for (int i = 0; i < count; i++)
            queue.Enqueue("entry-" + i, i >> 1);
        return queue;
    }

    /// <summary>Checks the old active range after the read unwinds.</summary>
    /// <param name="queue">The current destination.</param>
    /// <param name="previous">The old active count.</param>
    private static void CheckTail(PriorityQueue<string, int> queue, int previous)
    {
        if (LuminPackCollectionAccess.TryGetPriorityQueueNodes(queue, out var nodes, out int count))
            for (int i = count; i < previous; i++)
                Assert.Null(nodes![i].Element);
    }
}
#endif
