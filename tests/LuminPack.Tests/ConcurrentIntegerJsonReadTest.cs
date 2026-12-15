#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Concurrent;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the concurrent collection boundaries of the validated integer reader.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentIntegerJsonReadTest
{
    /// <summary>Verifies the two concurrent stack and bag orders alongside segment and snapshot ownership.</summary>
    /// <param name="size">The item count around the local work queue and segment boundaries.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(1025)]
    public void PreservesObservedQueueAndElementOrder(int size)
    {
        int[] source = Enumerable.Range(-11, size).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(source);
        var bytes = Encoding.UTF8.GetBytes(json);
        var queue = new ConcurrentQueue<int>(new[] { -3, -2, -1 });
        var bag = new ConcurrentBag<int> { 1, 2 };
        var stack = new ConcurrentStack<int>(new[] { 1, 2 });
        var priorQueue = queue;
        var priorBag = bag;
        var priorStack = stack;
        using var snapshot = queue.GetEnumerator();
        using var oldBlocking = new BlockingCollection<int>(2) { 71 };
        var blocking = oldBlocking;
        Assert.Equal(bytes.Length, LuminPackSerializer.DeserializeJson<ConcurrentQueue<int>, LuminPackUtf8LengthOptions>(bytes, ref queue));
        LuminPackSerializer.DeserializeJson(json, ref bag);
        LuminPackSerializer.DeserializeJson(json, ref stack);
        LuminPackSerializer.DeserializeJson(json, ref blocking);
        using var result = blocking;
        Assert.Same(priorQueue, queue);
        Assert.Same(priorBag, bag);
        Assert.Same(priorStack, stack);
        Assert.NotSame(oldBlocking, blocking);
        Assert.Equal(71, Assert.Single(oldBlocking));
        Assert.Equal(source, blocking.ToArray());
        Assert.Equal(source, queue.ToArray());
        Assert.Equal(source, stack.ToArray());
        Assert.Equal(Enumerable.Reverse(source), bag.ToArray());
        var saved = new List<int>();
        while (snapshot.MoveNext())
            saved.Add(snapshot.Current);
        Assert.Equal(new[] { -3, -2, -1 }, saved);

        ConcurrentQueue<int> fresh = null!;
        LuminPackSerializer.DeserializeJson(json, ref fresh);
        LuminPackSerializer.DeserializeJson("[6,7,8,9,10,11,12,13]", ref queue);
        Assert.Equal(source, fresh.ToArray());
        Assert.Equal(new[] { 6, 7, 8, 9, 10, 11, 12, 13 }, queue.ToArray());
        Assert.Equal(source, blocking.ToArray());
        Assert.Equal(source, stack.ToArray());
        Assert.Equal(Enumerable.Reverse(source), bag.ToArray());
    }

    /// <summary>Checks overflow leaves the ordinary staged or streaming prefix in each target.</summary>
    [Fact]
    public void OverflowRestoresOrdinaryFailureBoundaries()
    {
        const string invalid = "[3,4,5,6,9223372036854775808]";
        var queue = new ConcurrentQueue<long>(new long[] { 98 });
        var bag = new ConcurrentBag<long> { 97 };
        var stack = new ConcurrentStack<long>(new long[] { 96 });
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(invalid, ref queue));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(invalid, ref bag));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(invalid, ref stack));
        Assert.Equal(new long[] { 3, 4, 5, 6 }, queue.ToArray());
        Assert.Equal(new long[] { 6, 5, 4, 3 }, bag.ToArray());
        Assert.Equal(new long[] { 6, 5, 4, 3 }, stack.ToArray());
    }

    /// <summary>Checks an append after staging cannot drain concurrent enqueues a second time.</summary>
    [Fact]
    public void AppendKeepsInterleavedProducer()
    {
        var queue = new ConcurrentQueue<int>();
        queue.Enqueue(-1);
        int[] values = Enumerable.Range(0, 256).ToArray();
        global::LuminPack.Code.LuminPackCollectionAccess.AppendConcurrentQueueValues(queue, values, 255);
        Assert.Equal(Enumerable.Range(-1, 256), queue.ToArray());
    }
}
#endif
