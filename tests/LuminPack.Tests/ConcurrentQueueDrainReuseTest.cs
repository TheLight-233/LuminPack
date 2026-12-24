#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that reused concurrent queues refill their retained segment instead of allocating a new growth chain.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentQueueDrainReuseTest
{
#if NET10_0_OR_GREATER
    /// <summary>Checks unaligned fresh reads at segment boundaries and the fallback cursor contract.</summary>
    [Fact]
    public void RawQueueConsumesOnlyCompletePrefixes()
    {
        foreach (int count in new[] { 0, 1, 7, 31, 32, 33, 64, 65, 257, 4097 })
        {
            long[] expected = Enumerable.Range(0, count).Select(i => long.MinValue + i * 17L).ToArray();
            byte[] bytes = new byte[2 + count * sizeof(long)];
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan()).CopyTo(bytes.AsSpan(1));
            var span = bytes.AsSpan(1);
            var reader = new LuminPack.Core.LuminPackReader(ref span);
            var queue = LuminPackCollectionAccess.TryReadRawConcurrentQueue<long>(ref reader, count);
            if (queue is null)
            {
                Assert.Equal(0, reader.Position);
                Assert.False(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled &&
                    System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is
                        (System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.Arm64) &&
                    Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null);
                continue;
            }
            Assert.Equal(span.Length - 1, reader.Position);
            Array.Clear(bytes);
            using var snapshot = queue.GetEnumerator();
            queue.Enqueue(91);
            foreach (long item in expected)
            {
                Assert.True(queue.TryDequeue(out long actual));
                Assert.Equal(item, actual);
                Assert.True(snapshot.MoveNext());
                Assert.Equal(item, snapshot.Current);
            }
            Assert.False(snapshot.MoveNext());
            Assert.Equal(91L, Assert.Single(queue));
            if (count > 0)
                Assert.ThrowsAny<Exception>(() => ReadShort(bytes, count));
        }

        Span<byte> empty = default;
        var input = new LuminPack.Core.LuminPackReader(ref empty);
        Assert.Null(LuminPackCollectionAccess.TryReadRawConcurrentQueue<long>(ref input, -1));
        Assert.Null(LuminPackCollectionAccess.TryReadRawConcurrentQueue<long>(ref input, 1_048_577));
        Assert.Equal(0, input.Position);

        static void ReadShort(byte[] bytes, int count)
        {
            var span = bytes.AsSpan(1, count * sizeof(long) - 1);
            var reader = new LuminPack.Core.LuminPackReader(ref span);
            try { LuminPackCollectionAccess.TryReadRawConcurrentQueue<long>(ref reader, count); }
            finally { Assert.Equal(0, reader.Position); }
        }
    }
#endif

    /// <summary>Checks a partially populated lease, ring wrap, growth, frozen snapshots and exact reference identity.</summary>
    /// <param name="count">The live prefix of the source array.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(1000)]
    [InlineData(4097)]
    public void FreshQueueAndBlockingCollectionOwnTheDecodedPrefix(int count)
    {
        object?[] items = Enumerable.Range(0, count + 3).Select(i => i % 5 == 1 ? null : new object()).ToArray();
        object?[] expected = items[..count];
        var queue = LuminPackCollectionAccess.CreateConcurrentQueue(items, count);
        using var blocking = LuminPackCollectionAccess.CreateBlockingCollection(items, count);
        Array.Clear(items);
        Assert.Equal(count, queue.Count);
        Assert.Equal(count, blocking.Count);
        for (int i = 0; i < count; i++)
        {
            Assert.True(queue.TryDequeue(out object? item));
            Assert.Same(expected[i], item);
            Assert.True(blocking.TryTake(out object? other));
            Assert.Same(expected[i], other);
            queue.Enqueue(item);
        }

        object last = new object();
        queue.Enqueue(last);
        using var snapshot = queue.GetEnumerator();
        LuminPackCollectionAccess.DrainConcurrentQueue(queue);
        Assert.True(queue.IsEmpty);
        queue.Enqueue(last);
        foreach (object? item in expected)
        {
            Assert.True(snapshot.MoveNext());
            Assert.Same(item, snapshot.Current);
        }
        Assert.True(snapshot.MoveNext());
        Assert.Same(last, snapshot.Current);
        Assert.False(snapshot.MoveNext());
        Assert.Same(last, Assert.Single(queue));
        Assert.Empty(blocking);
    }

    /// <summary>Verifies managed-struct fallback and validates a prefix before any allocation or transfer.</summary>
    [Fact]
    public void ManagedStructQueuePreservesValuesAndRejectsInvalidCounts()
    {
        object[] covariant = Enumerable.Range(0, 65).Select(i => i.ToString()).ToArray();
        Assert.Equal(covariant, LuminPackCollectionAccess.CreateConcurrentQueue(covariant, covariant.Length).ToArray());
        var data = Enumerable.Range(0, 257).Select(i => (i, i.ToString())).ToArray();
        var queue = LuminPackCollectionAccess.CreateConcurrentQueue(data, 256);
        Assert.Equal(data[..256], queue.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminPackCollectionAccess.CreateConcurrentQueue(data, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminPackCollectionAccess.CreateConcurrentQueue(data, 258));
    }

    /// <summary>Repeated binary reuse of the same shape keeps identity, order and allocates nothing for scalars.</summary>
    [Fact]
    public void RepeatedScalarReuseAllocatesNoSegments()
    {
        foreach (int count in new[] { 8, 256, 4096 })
        {
            var source = new ConcurrentQueue<int>(Enumerable.Range(0, count));
            byte[] wire = LuminPackSerializer.Serialize(source);
            var target = new ConcurrentQueue<int>(Enumerable.Range(100, count));
            var alias = target;
            LuminPackSerializer.Deserialize(wire, ref target);
            LuminPackSerializer.Deserialize(wire, ref target);
            long before = GC.GetAllocatedBytesForCurrentThread();
            LuminPackSerializer.Deserialize(wire, ref target);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Same(alias, target);
            Assert.Equal(source.ToArray(), target.ToArray());
            Assert.Equal(0, allocated);
        }
    }

    /// <summary>String and JSON reuse keep order, identity and an earlier snapshot.</summary>
    [Fact]
    public void StringReuseKeepsOrderAndSnapshots()
    {
        var source = new ConcurrentQueue<string>(Enumerable.Range(0, 300).Select(index => "item-" + index));
        var target = new ConcurrentQueue<string>(new[] { "old", "older" });
        var snapshot = target.ToArray();
        using var enumerator = target.GetEnumerator();
        var alias = target;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
        Assert.Same(alias, target);
        Assert.Equal(source.ToArray(), target.ToArray());
        Assert.Equal(new[] { "old", "older" }, snapshot);
        var json = new ConcurrentQueue<string>(new[] { "old" });
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref json);
        Assert.Equal(source.ToArray(), json.ToArray());
    }
}
#endif
