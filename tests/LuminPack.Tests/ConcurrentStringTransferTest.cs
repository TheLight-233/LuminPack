#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks ownership, ordering and publication of retained strings in concurrent collections.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentStringTransferTest
{
    /// <summary>Reads identical wire records over an observed target without changing the saved snapshot.</summary>
    /// <param name="json">Whether to use the JSON reader.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnchangedStringsSurviveObservedAndGrowingSegments(bool json)
    {
        foreach (int size in new[] { 0, 1, 15, 16, 31, 32, 33, 65, 257, 4096, 4097 })
        {
            string[] text = Enumerable.Range(0, size).Select(i => i % 7 == 1 ? null! : $"value-{i}").ToArray();
            var queue = new ConcurrentQueue<string>();
            var bag = new ConcurrentBag<string>();
            foreach (var item in text)
            {
                queue.Enqueue(item);
                bag.Add(item);
            }
            var oldQueue = queue;
            var oldBag = bag;
            using var snapshot = queue.GetEnumerator();
            if (json)
            {
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(queue), ref queue);
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(bag), ref bag);
            }
            else
            {
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(queue), ref queue);
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(bag), ref bag);
            }
            Assert.Same(oldQueue, queue);
            Assert.Same(oldBag, bag);
            Assert.Equal(text, queue.ToArray());
            Assert.Equal(Enumerable.Reverse(text), bag.ToArray());
            if (size is >= 16 and <= 4096)
            {
                Assert.Same(text[0], queue.First());
                Assert.Same(text[0], bag.Last());
                Assert.Same(text[^1], queue.Last());
                Assert.Same(text[^1], bag.First());
            }
            foreach (var item in text)
            {
                Assert.True(snapshot.MoveNext());
                Assert.Same(item, snapshot.Current);
            }
            Assert.False(snapshot.MoveNext());
        }
    }

    /// <summary>Checks growth through multiple chunks, a changed prefix, shrinking and failure after the prior length.</summary>
    [Fact]
    public void JsonPublishesExactlyTheCompletedItems()
    {
        var data = Enumerable.Range(0, 77).Select(i => "item-" + i).ToArray();
        var queue = new ConcurrentQueue<string>(data.Take(17));
        var bag = new ConcurrentBag<string>(data.Take(17));
        foreach (int size in new[] { 77, 67, 16, 33 })
        {
            var next = data.Take(size).ToArray();
            next[1] = "changed-" + size;
            string json = LuminPackSerializer.SerializeJson(next);
            LuminPackSerializer.DeserializeJson(json, ref queue);
            LuminPackSerializer.DeserializeJson(json, ref bag);
            Assert.Equal(next, queue.ToArray());
            Assert.Equal(Enumerable.Reverse(next), bag.ToArray());
        }
        string invalid = LuminPackSerializer.SerializeJson(data).TrimEnd(']') + ",false]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref queue));
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref bag));
        Assert.Equal(data, queue.ToArray());
        Assert.Equal(Enumerable.Reverse(data), bag.ToArray());
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[\"keep\",42]", ref queue));
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[\"keep\",42]", ref bag));
        Assert.Equal("keep", Assert.Single(queue));
        Assert.Equal("keep", Assert.Single(bag));
    }

    /// <summary>The binary bag stages its full block while a reused queue publishes the successful prefix.</summary>
    [Fact]
    public void BinaryTruncationKeepsTheOriginalFailureBehavior()
    {
        var data = Enumerable.Range(0, 127).Select(i => "item-" + i).ToArray();
        var queue = new ConcurrentQueue<string>(data);
        var bag = new ConcurrentBag<string>(data);
        byte[] q = LuminPackSerializer.Serialize(queue);
        byte[] b = LuminPackSerializer.Serialize(bag);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(q.AsSpan(0, q.Length - 1), ref queue));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(b.AsSpan(0, b.Length - 1), ref bag));
        Assert.Equal(data[..^1], queue.ToArray());
        Assert.True(bag.IsEmpty);
    }

    /// <summary>Validates both ranges before mutation and captures only the requested wrapped prefix.</summary>
    [Fact]
    public void ClaimedSlotsRespectBoundsAndReferenceOwnership()
    {
        string[] text = Enumerable.Range(0, 260).Select(i => "token-" + i).ToArray();
        var queue = new ConcurrentQueue<string>(text.Take(27));
        for (int i = 0; i < 22; i++)
            Assert.True(queue.TryDequeue(out _));
        LuminPackCollectionAccess.AppendConcurrentQueueStrings(queue, text[27..], 233);
        string[] target = Enumerable.Repeat("old", 42).ToArray();
        var bounds = Record.Exception(() => LuminPackExceptionHelper.ThrowSpanOutOfRange(43))!.GetType();
        Assert.Throws(bounds, () => LuminPackCollectionAccess.DrainConcurrentQueueStrings(queue, target, 43));
        Assert.Throws(bounds, () => LuminPackCollectionAccess.AppendConcurrentQueueStrings(queue, target, -1));
        Assert.All(target, item => Assert.Equal("old", item));
        Assert.Equal(238, queue.Count);
        Assert.Equal(41, LuminPackCollectionAccess.DrainConcurrentQueueStrings(queue, target, 41));
        Assert.True(queue.IsEmpty);
        for (int i = 0; i < 41; i++)
            Assert.Same(text[i + 22], target[i]);
        Assert.Equal("old", target[^1]);
        LuminPackCollectionAccess.AppendConcurrentQueueStrings(queue, target, 41);
        Array.Clear(target);
        Assert.Equal(text[22..63], queue.ToArray());
    }

    /// <summary>Each producer keeps its order while a competing consumer drains published prefixes.</summary>
    [Fact]
    public async Task ProducersAndDrainsKeepEveryItemExactlyOnce()
    {
        var queue = new ConcurrentQueue<string>();
        var inputs = Enumerable.Range(0, 3).Select(p => Enumerable.Range(0, 3000).Select(i => $"{p}-{i}").ToArray()).ToArray();
        using var start = new ManualResetEventSlim();
        var writers = inputs.Select(items => Task.Run(() =>
        {
            start.Wait();
            LuminPackCollectionAccess.AppendConcurrentQueueStrings(queue, items, items.Length);
        })).ToArray();
        var all = Task.WhenAll(writers);
        string[] buffer = new string[9000];
        var seen = new List<string>(buffer.Length);
        start.Set();
        do
        {
            int count = LuminPackCollectionAccess.DrainConcurrentQueueStrings(queue, buffer, buffer.Length);
            seen.AddRange(buffer.Take(count));
            await Task.Yield();
        } while (!all.IsCompleted || !queue.IsEmpty);
        await all;
        Assert.Equal(buffer.Length, seen.Count);
        for (int p = 0; p < inputs.Length; p++)
            Assert.Equal(inputs[p], seen.Where(item => item.StartsWith(p + "-", StringComparison.Ordinal)));
    }
}
#endif
