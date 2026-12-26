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
