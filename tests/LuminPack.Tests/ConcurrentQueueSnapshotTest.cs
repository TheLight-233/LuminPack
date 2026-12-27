#if NET10_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks queue observations across ring, publication and writer boundaries.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentQueueSnapshotTest
{
    /// <summary>Matches framework order and complete byte representations for wrapped and extended rings.</summary>
    [Fact]
    public void WrappedSnapshotsPreserveEveryByte()
    {
        Verify<byte>();
        Verify<ushort>();
        Verify<int>();
        Verify<long>();
        Verify<Guid>();
        Verify<Triple>();
    }

    /// <summary>Exercises empty rings, partial preserved segments, all group tails and unaligned output.</summary>
    /// <typeparam name="T">The complete reference-free element storage.</typeparam>
    private static void Verify<T>() where T : unmanaged
    {
        var items = new T[260];
        new Random(331).NextBytes(MemoryMarshal.AsBytes(items.AsSpan()));
        for (int count = 0; count < items.Length; count++)
        {
            var queue = new ConcurrentQueue<T>();
            for (int i = 0; i < count % 33; i++)
            {
                queue.Enqueue(default);
                Assert.True(queue.TryDequeue(out _));
            }
            for (int index = 0; index < count; index++)
            {
                if (index == 23 || index == 96)
                    _ = queue.ToArray();
                queue.Enqueue(items[index]);
            }
            ReadOnlySpan<byte> expected = MemoryMarshal.AsBytes(items.AsSpan(0, count));
            byte[] storage = new byte[expected.Length + 35];
            storage.AsSpan().Fill(0xA5);
            Span<byte> window = storage.AsSpan(3, expected.Length);
            var writer = new LuminPackWriter(ref window);
            byte[]? record = LuminPackCollectionAccess.TryAllocateQueueRecord(queue);
            bool written = LuminPackCollectionAccess.TryWriteConcurrentQueueItems(ref writer, queue, out int observed);
            if (!written)
            {
                Assert.Null(record);
                Assert.Equal(0, observed);
                Assert.Equal(0, writer.Position);
                Assert.False(storage.AsSpan().ContainsAnyExcept((byte)0xA5));
                Assert.False(RuntimeFeature.IsDynamicCodeCompiled && RuntimeInformation.ProcessArchitecture is (Architecture.X64 or Architecture.Arm64) &&
                    Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null);
                return;
            }
            Assert.NotNull(record);
            Assert.Equal(count, BitConverter.ToInt32(record));
            Assert.True(expected.SequenceEqual(record.AsSpan(sizeof(int))));
            Assert.Equal(count, observed);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(expected.SequenceEqual(window));
            Assert.False(storage.AsSpan(0, 3).ContainsAnyExcept((byte)0xA5));
            Assert.False(storage.AsSpan(3 + expected.Length).ContainsAnyExcept((byte)0xA5));
            Assert.Equal(items.Take(count), queue);
            queue.Enqueue(items[count]);
            Assert.Equal(items.Take(count + 1), queue);
        }
    }

    /// <summary>Verifies actual count framing, trailing fields, growth and an existing external prefix.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(33)]
    [InlineData(1025)]
    [InlineData(66001)]
    public void GeneratedRootsAndMembersPreserveFraming(int count)
    {
        int[] items = Enumerable.Range(-137, count).ToArray();
        var queue = new ConcurrentQueue<int>(items);
        byte[] expected = LuminPackSerializer.Serialize(items);
        Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
        var external = new ArrayBufferWriter<byte>();
        external.Write(new byte[] { 1, 2, 3 });
        LuminPackSerializer.Serialize(queue, external);
        Assert.Equal(new byte[] { 1, 2, 3 }, external.WrittenSpan[..3].ToArray());
        Assert.True(external.WrittenSpan[3..].SequenceEqual(expected));
        var record = new QueueSnapshotRecord { Prefix = 79, Queue = queue, After = 1387 };
        var bytes = LuminPackSerializer.Serialize(record);
        QueueSnapshotRecord? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref copy));
        Assert.NotNull(copy);
        Assert.Equal(79, copy.Prefix);
        Assert.Equal(1387, copy.After);
        Assert.Equal(items, copy.Queue);
        Assert.Equal(items, queue);
    }

    /// <summary>Checks both sides of a ring wrap, multiple frozen segments and the local string storage boundary.</summary>
    [Fact]
    public void StringQueueSnapshotsKeepCompleteReferences()
    {
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringQueueRecord(null));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringBlockingRecord(null));
        foreach (int count in new[] { 0, 1, 7, 8, 9, 31, 32, 33, 63, 64, 65, 128, 4096 })
        {
            var queue = new ConcurrentQueue<string?>();
            for (int i = 0; i < 29; i++)
            {
                queue.Enqueue("removed");
                Assert.True(queue.TryDequeue(out _));
            }
            for (int i = 0; i < count; i++)
            {
                if (i == 17 || i == 52)
                    _ = queue.ToArray();
                queue.Enqueue((i % 7) switch
                {
                    0 => null,
                    1 => "",
                    2 => "\u00C5-" + i,
                    3 => "\u754C-" + i,
                    4 when i == 4 => new string('a', 4097),
                    _ => "slot-" + i
                });
            }
            var contents = queue.ToArray();
            byte[] expected = LuminPackSerializer.Serialize(contents);
            using var wrapper = new BlockingCollection<string?>(queue, count + 1);
            wrapper.CompleteAdding();
            byte[]? direct = LuminPackCollectionAccess.TryAllocateStringQueueRecord(queue);
            if (RuntimeFeature.IsDynamicCodeCompiled && RuntimeInformation.ProcessArchitecture is (Architecture.X64 or Architecture.Arm64) &&
                Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null)
                Assert.NotNull(direct);
            if (direct is not null)
            {
                Assert.Equal(expected, direct);
                Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringBlockingRecord(wrapper));
            }
            Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
            Assert.Equal(expected, LuminPackSerializer.Serialize(wrapper));
            Assert.Equal(contents, queue.ToArray());
            Assert.Equal(count, wrapper.Count);
        }

        using var other = new BlockingCollection<string?>(new ConcurrentStack<string?>(["first", null, "last"]));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringBlockingRecord(other));
        Assert.Equal(LuminPackSerializer.Serialize(other.ToArray()), LuminPackSerializer.Serialize(other));
        var disposed = new BlockingCollection<string?>();
        disposed.Dispose();
        Assert.Throws<ObjectDisposedException>(() => LuminPackSerializer.Serialize(disposed));
    }

    /// <summary>Checks a wrapped queue, bounded writes, completion and disposal of its blocking wrapper.</summary>
    [Fact]
    public void BlockingSnapshotsObserveTheOriginalProducer()
    {
        Assert.Null(LuminPackCollectionAccess.TryAllocateBlockingRecord<int>(null));
        foreach (int count in new[] { 0, 1, 7, 8, 31, 32, 33, 4097 })
        {
            var queue = new ConcurrentQueue<int>();
            using var source = new BlockingCollection<int>(queue, count + 1);
            for (int i = 0; i < 23; ++i)
            {
                source.Add(-1);
                Assert.Equal(-1, source.Take());
            }
            int[] items = Enumerable.Range(0, count).ToArray();
            foreach (int item in items)
                source.Add(item);
            byte[] expected = LuminPackSerializer.Serialize(items);
            byte[]? record = LuminPackCollectionAccess.TryAllocateBlockingRecord(source);
            if (LuminPackCollectionAccess.TryAllocateQueueRecord(queue) is not null)
                Assert.Equal(expected, record);
            Assert.Equal(expected, LuminPackSerializer.Serialize(source));
            Assert.True(source.TryAdd(-1));
            Assert.False(source.TryAdd(-2));
            source.CompleteAdding();
            Assert.Equal(LuminPackSerializer.Serialize(items.Append(-1).ToArray()), LuminPackSerializer.Serialize(source));
            Assert.Equal(count + 1, source.Count);
            Assert.Equal(count == 0 ? -1 : 0, source.Take());
        }

        var disposed = new BlockingCollection<int>();
        disposed.Dispose();
        Assert.Throws<ObjectDisposedException>(() => LuminPackSerializer.Serialize(disposed));
    }

    /// <summary>Checks that unsupported producers keep their enumeration order and do not start a fast write.</summary>
    [Fact]
    public void BlockingSnapshotsKeepCustomProducerEnumeration()
    {
        IProducerConsumerCollection<int>[] producers = [new DerivedQueue(), new ConcurrentStack<int>()];
        foreach (var producer in producers)
        {
            using var source = new BlockingCollection<int>(producer);
            source.Add(35);
            source.Add(76);
            source.Add(-1);
            Assert.Null(LuminPackCollectionAccess.TryAllocateBlockingRecord(source));
            Span<byte> storage = new byte[16];
            storage.Fill(0xBB);
            var writer = new LuminPackWriter(ref storage);
            Assert.False(LuminPackCollectionAccess.TryWriteBlockingQueueItems(ref writer, source, out int count));
            Assert.Equal(0, count);
            Assert.Equal(0, writer.Position);
            Assert.False(storage.ContainsAnyExcept((byte)0xBB));
            Assert.Equal(LuminPackSerializer.Serialize(producer.ToArray()), LuminPackSerializer.Serialize(source));
        }
    }

    /// <summary>Requires a fallback before writing a prefix or publishing a count for a derived type.</summary>
    [Fact]
    public void DerivedQueuesKeepPublicEnumeration()
    {
        Assert.Null(LuminPackCollectionAccess.TryAllocateQueueRecord<int>(null));
        Assert.Null(LuminPackCollectionAccess.TryAllocateQueueRecord(new ConcurrentQueue<(Guid, Guid, int)>()));
        ConcurrentQueue<int> queue = new DerivedQueue();
        Assert.Null(LuminPackCollectionAccess.TryAllocateQueueRecord(queue));
        queue.Enqueue(321);
        Span<byte> storage = stackalloc byte[sizeof(int)];
        storage.Fill(0xA5);
        var writer = new LuminPackWriter(ref storage);
        Assert.False(LuminPackCollectionAccess.TryWriteConcurrentQueueItems(ref writer, queue, out int count));
        Assert.Equal(0, count);
        Assert.Equal(0, writer.Position);
        Assert.False(storage.ContainsAnyExcept((byte)0xA5));
        Assert.Equal(LuminPackSerializer.Serialize(new[] { 321 }), LuminPackSerializer.Serialize(queue));
    }

    /// <summary>Stops a short fixed window before the first incomplete element without crossing either canary.</summary>
    [Fact]
    public void ShortWindowKeepsTheCompletePrefix()
    {
        var items = Enumerable.Range(1, 33).ToArray();
        var queue = new ConcurrentQueue<int>(items);
        byte[] storage = new byte[items.Length * sizeof(int) + 20];
        for (int size = 0; size < items.Length * sizeof(int); size++)
        {
            storage.AsSpan().Fill(0xA5);
            Span<byte> window = storage.AsSpan(3, size);
            var writer = new LuminPackWriter(ref window);
            try
            {
                Assert.False(LuminPackCollectionAccess.TryWriteConcurrentQueueItems(ref writer, queue, out _));
                Assert.Equal(0, writer.Position);
                return;
            }
            catch (Exception error) when (error.Message.Contains("Span out of range", StringComparison.Ordinal))
            {
                int count = size / sizeof(int);
                Assert.Equal(count * sizeof(int), writer.Position);
                Assert.True(MemoryMarshal.AsBytes(items.AsSpan(0, count)).SequenceEqual(window[..writer.Position]));
                Assert.False(storage.AsSpan(0, 3).ContainsAnyExcept((byte)0xA5));
                Assert.False(storage.AsSpan(3 + writer.Position).ContainsAnyExcept((byte)0xA5));
            }
        }
    }

    /// <summary>Ensures a warm generated writer reuses the output without renting or allocating an enumerator.</summary>
    [Fact]
    public void RepeatedWritesAllocateNoSnapshotState()
    {
        var queue = new ConcurrentQueue<int>(Enumerable.Range(0, 1024));
        using var buffer = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(queue, buffer);
        buffer.ResetWrittenCount();
        var writer = new LuminPackWriter(buffer);
        if (!LuminPackCollectionAccess.TryWriteConcurrentQueueItems(ref writer, queue, out _))
            return;
        LuminPackSerializer.Serialize(queue, buffer);
        buffer.ResetWrittenCount();
        long start = GC.GetAllocatedBytesForCurrentThread();
        LuminPackSerializer.Serialize(queue, buffer);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
        Assert.Equal(LuminPackSerializer.Serialize(queue.ToArray()), buffer.GetSpan().ToArray());
    }

    /// <summary>Each observation must be one contiguous subsequence even as the live head and tail move.</summary>
    [Fact]
    public async Task ConcurrentWritersPreserveFifoSnapshots()
    {
        var queue = new ConcurrentQueue<long>(Enumerable.Range(1, 128).Select(Encode));
        using var started = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        var producer = Task.Factory.StartNew(() =>
        {
            int next = 129;
            while (!stop.IsCancellationRequested)
            {
                queue.Enqueue(Encode(next++));
                queue.TryDequeue(out _);
                started.Set();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            for (int i = 0; i < 2000; i++)
            {
                byte[] wire = LuminPackSerializer.Serialize(queue);
                int count = BitConverter.ToInt32(wire);
                Assert.InRange(count, 128, 129);
                Assert.Equal(sizeof(int) + count * sizeof(long), wire.Length);
                int first = (int)BitConverter.ToInt64(wire, sizeof(int));
                for (int j = 0; j < count; j++)
                    Assert.Equal(Encode(first + j), BitConverter.ToInt64(wire, sizeof(int) + j * sizeof(long)));
            }
        }
        finally
        {
            stop.Cancel();
            await producer;
        }

        static long Encode(int value) => ((long)~value << 32) | (uint)value;
    }

    /// <summary>Checks slot publication and the backpatched count as a string queue moves across segments.</summary>
    [Fact]
    public async Task ConcurrentStringSnapshotsPreserveFifoOrder()
    {
        var items = Enumerable.Range(0, 256).Select(i => i.ToString()).ToArray();
        var queue = new ConcurrentQueue<string>(items.Take(128));
        using var started = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        var producer = Task.Factory.StartNew(() =>
        {
            int next = 128;
            while (!stop.IsCancellationRequested)
            {
                queue.Enqueue(items[next++ & 255]);
                queue.TryDequeue(out _);
                started.Set();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            for (int i = 0; i < 256; i++)
            {
                var wire = LuminPackSerializer.Serialize(queue);
                var snapshot = LuminPackSerializer.Deserialize<string[]>(wire)!;
                Assert.InRange(snapshot.Length, 128, 129);
                int first = Array.IndexOf(items, snapshot[0]);
                Assert.InRange(first, 0, 255);
                for (int j = 1; j < snapshot.Length; j++)
                    Assert.Equal(items[(first + j) & 255], snapshot[j]);
            }
        }
        finally
        {
            stop.Cancel();
            await producer;
        }
    }

    private sealed class DerivedQueue : ConcurrentQueue<int> { }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Triple(byte First, byte Second, byte Third);
}

/// <summary>Places a raw queue between two scalar fields to check cursor publication after backpatching.</summary>
[LuminPackable]
public sealed class QueueSnapshotRecord
{
    public byte Prefix;
    public ConcurrentQueue<int> Queue = null!;
    public int After;
}
#endif
