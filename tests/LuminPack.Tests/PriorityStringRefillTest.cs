#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Code;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact string reuse without changing enqueue order, publication boundaries or ownership.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class PriorityStringRefillTest
{
    /// <summary>Checks the priority gaps at equal-width runs and the first raw or different-width record.</summary>
    [Fact]
    public void CompactPairsLeaveEachPriorityInItsOwnGap()
    {
        foreach (int length in new[] { 8, 9, 12, 16 })
        {
            var queue = new PriorityQueue<string, long>();
            for (int i = 0; i < 35; i++)
            {
                string value = new string((char)('a' + i % 20), length);
                if (i == 11) value = value[..^1] + '\u754c';
                if (i == 22) value += "!";
                queue.Enqueue(value, (1L << 47) + 3 * i);
            }
            var expected = new List<byte>(BitConverter.GetBytes(queue.Count));
            foreach (var pair in queue.UnorderedItems)
            {
                expected.AddRange(LuminPackSerializer.Serialize(pair.Element));
                expected.AddRange(BitConverter.GetBytes(pair.Priority));
            }
            Assert.Equal(expected.ToArray(), LuminPackSerializer.Serialize(queue));
        }
    }

    /// <summary>Checks paired text records and the transition from heap order to ordinary insertion.</summary>
    [Fact]
    public void CheckedPairsPreserveEveryPriorityAndNonHeapSuffix()
    {
        var pairs = Enumerable.Range(0, 41).Select(i =>
            (Text: i switch { 12 => null!, 20 => string.Empty, 28 => "\u0100-wide", _ => new string((char)(0xb0 + i), 8 + i % 9) },
             Priority: i == 17 ? -1 : i % 23)).ToArray();
        var expected = new PriorityQueue<string, int>();
        var wire = new List<byte>(BitConverter.GetBytes(pairs.Length));
        foreach (var pair in pairs)
        {
            wire.AddRange(LuminPackSerializer.Serialize(pair.Text));
            wire.AddRange(BitConverter.GetBytes(pair.Priority));
            expected.Enqueue(pair.Text, pair.Priority);
        }
        byte[] data = wire.ToArray();
        PriorityQueue<string, int>? fresh = null;
        Assert.Equal(data.Length, LuminPackSerializer.Deserialize(data, ref fresh));
        Assert.Equal(expected.UnorderedItems.ToArray(), fresh!.UnorderedItems.ToArray());
        var reused = Create(pairs.Length);
        var alias = reused;
        using var prior = reused.UnorderedItems.GetEnumerator();
        Assert.Equal(data.Length, LuminPackSerializer.Deserialize(data, ref reused));
        Assert.Same(alias, reused);
        Assert.Throws<InvalidOperationException>(() => prior.MoveNext());
        Assert.Equal(expected.UnorderedItems.ToArray(), reused!.UnorderedItems.ToArray());

        var ordered = new List<byte>(BitConverter.GetBytes(pairs.Length));
        foreach (var pair in expected.UnorderedItems)
        {
            ordered.AddRange(LuminPackSerializer.Serialize(pair.Element));
            ordered.AddRange(BitConverter.GetBytes(pair.Priority));
        }
        Assert.Equal(ordered.ToArray(), LuminPackSerializer.Serialize(reused));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(data.AsSpan(0, data.Length - 1), ref reused));
        Assert.Equal(pairs.Length - 1, reused!.Count);
        CheckTail(reused, pairs.Length);
    }

    /// <summary>Leaves every fully checked fresh pair visible at each truncated record boundary.</summary>
    [Fact]
    public void EmptyHeapChecksEveryPriorityBeforePublishing()
    {
        var entries = Enumerable.Range(0, 17).Select(i =>
            (Element: i % 3 == 0 ? new string('\u6F22', 18) : "reading-" + i, Priority: i)).ToArray();
        var bytes = new List<byte> { 0xBD };
        var ends = new List<int>();
        foreach (var pair in entries)
        {
            bytes.AddRange(LuminPackSerializer.Serialize(pair.Element));
            bytes.AddRange(BitConverter.GetBytes(pair.Priority));
            ends.Add(bytes.Count - 1);
        }
        var storage = bytes.ToArray();
        var probe = new PriorityQueue<string, int>(entries.Length);
        Span<byte> complete = storage.AsSpan(1);
        var reader = new global::LuminPack.Core.LuminPackReader(ref complete);
        if (!LuminPackCollectionAccess.TryReadPriorityStrings(ref reader, probe, entries.Length))
            return;
        Assert.Equal(entries, probe.UnorderedItems.ToArray());
        for (int length = 0; length < complete.Length; length++)
        {
            var target = new PriorityQueue<string, int>(entries.Length);
            Assert.ThrowsAny<Exception>(() => ReadPrefix(target, length));
            Assert.Equal(entries.Take(ends.Count(end => end <= length)), target.UnorderedItems);
        }

        void ReadPrefix(PriorityQueue<string, int> target, int length)
        {
            Span<byte> partial = storage.AsSpan(1, length);
            var state = new global::LuminPack.Core.LuminPackReader(ref partial);
            LuminPackCollectionAccess.TryReadPriorityStrings(ref state, target, entries.Length);
        }
    }

    /// <summary>Ensures the checked owner retains its string quota on both fresh and equal-sized heap reads.</summary>
    [Fact]
    public void HeapMemberAlwaysHonorsTheEnclosingStringQuota()
    {
        var input = new BoundedStringHeap { Values = Create(16) };
        byte[] data = LuminPackSerializer.Serialize(input);
        foreach (var original in new PriorityQueue<string, int>?[] { null, Create(16) })
        {
            var target = new BoundedStringHeap { Values = original! };
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(data, ref target));
        }
    }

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

/// <summary>Applies a member-specific string quota to a numeric-priority heap.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public partial class BoundedStringHeap
{
    /// <summary>Stores incoming string elements.</summary>
    public PriorityQueue<string, int> Values = null!;
}
#endif
