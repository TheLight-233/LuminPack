using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks both destinations of a frozen bag snapshot across copy boundaries.</summary>
public sealed class ConcurrentBagSnapshotTest
{
    /// <summary>Checks forward copies of common and unusual element widths against reverse snapshot order.</summary>
    [Fact]
    public void SnapshotPreservesElementBytesAndWriteBounds()
    {
        Check<byte>();
        Check<ushort>();
        Check<int>();
        Check<long>();
        Check<Guid>();
        Check<Triple>();
    }

#if NET10_0_OR_GREATER
    /// <summary>Identifies the stock compiled runtimes expected to pass the local queue probe.</summary>
    private static bool ExpectsSingleQueue => RuntimeFeature.IsDynamicCodeCompiled &&
        RuntimeInformation.ProcessArchitecture is (Architecture.X64 or Architecture.Arm64) &&
        Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null;

    /// <summary>Checks direct unaligned input, ownership of the decoded ring and exact allocating snapshots.</summary>
    [Fact]
    public void FreshScalarBagsOwnTheirPayload()
    {
        foreach (int count in new[] { 0, 1, 2, 3, 4, 7, 8, 31, 32, 33, 64, 255, 256, 257, 4095, 4096, 8191, 8192 })
        {
            int[] expected = Enumerable.Range(-5, count).ToArray();
            var bytes = new byte[2 + count * sizeof(int)];
            MemoryMarshal.AsBytes(expected.AsSpan()).CopyTo(bytes.AsSpan(1));
            var span = bytes.AsSpan(1);
            var reader = new LuminPackReader(ref span);
            var bag = LuminPackCollectionAccess.TryReadRawConcurrentBag<int>(ref reader, count);
            if (count == 0 || !ExpectsSingleQueue)
            {
                Assert.Null(bag);
                Assert.Equal(0, reader.Position);
                continue;
            }
            Assert.NotNull(bag);
            Assert.Equal(span.Length - 1, reader.Position);
            Array.Clear(bytes);
            Assert.Equal(Enumerable.Reverse(expected), bag.ToArray());
            bag.Add(107);
            Assert.True(bag.TryTake(out int item));
            Assert.Equal(107, item);
            var record = LuminPackCollectionAccess.TryAllocateBagRecord(bag);
            Assert.NotNull(record);
            Assert.Equal(count, BitConverter.ToInt32(record));
            Assert.True(MemoryMarshal.Cast<byte, int>(record.AsSpan(sizeof(int))).SequenceEqual(expected));
            Assert.ThrowsAny<Exception>(() => ReadShort(bytes, count));
            for (int index = count - 1; index >= 0; --index)
            {
                Assert.True(bag.TryTake(out int current));
                Assert.Equal(expected[index], current);
            }
            Assert.False(bag.TryTake(out _));
            bag.Add(101);
            Assert.Equal(new[] { 101 }, bag.ToArray());
        }

        static void ReadShort(byte[] bytes, int count)
        {
            var span = bytes.AsSpan(1, count * sizeof(int) - 1);
            var reader = new LuminPackReader(ref span);
            LuminPackCollectionAccess.TryReadRawConcurrentBag<int>(ref reader, count);
        }
    }

    /// <summary>Exercises the registered local queue, stealing, a new owner and a second empty transition.</summary>
    /// <param name="count">The number of elements in the input collection.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(4096)]
    public void FreshScalarBagsRetainOwnerAndStealOrder(int count)
    {
        int[] input = Enumerable.Range(1, count).ToArray();
        var bytes = MemoryMarshal.AsBytes(input.AsSpan());
        var reader = new LuminPackReader(ref bytes);
        var bag = LuminPackCollectionAccess.TryReadRawConcurrentBag<int>(ref reader, count);
        if (bag is null)
        {
            Assert.False(ExpectsSingleQueue);
            return;
        }
        Assert.Equal(count, bag.Count);
        Assert.True(bag.TryPeek(out int local));
        Assert.Equal(count, local);
        int stolen = 0;
        var thief = new Thread(() =>
        {
            if (bag.TryTake(out int first))
                stolen = first;
            bag.Add(-1);
        }) { IsBackground = true };
        thief.Start();
        Assert.True(thief.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, stolen);
        Assert.Equal(input.Skip(1).Prepend(-1).OrderBy(item => item), bag.OrderBy(item => item));
        bag.Clear();
        Assert.True(bag.IsEmpty);
        bag.Add(-2);
        Assert.True(bag.TryTake(out local));
        Assert.Equal(-2, local);
        Assert.False(bag.TryTake(out _));
    }

    /// <summary>Freezes a foreign owner's single queue during push and pop without publishing partial records.</summary>
    [Fact]
    public void SingleQueueSnapshotsObserveCompleteOwnerOperations()
    {
        var bag = new ConcurrentBag<int>();
        using var writer = new LuminBufferWriter(true);
        using var ready = new ManualResetEventSlim();
        using var start = new ManualResetEventSlim();
        using var stop = new ManualResetEventSlim();
        var owner = new Thread(() =>
        {
            for (int i = 0; i < 8; i++)
                bag.Add(i);
            ready.Set();
            start.Wait();
            while (!stop.IsSet)
            {
                bag.Add(8);
                bag.TryTake(out _);
            }
        }) { IsBackground = true };
        owner.Start();
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(10)));
            if (!LuminPackCollectionAccess.TryWriteRetainedBag(writer, bag))
            {
                Assert.False(ExpectsSingleQueue);
                return;
            }
            Assert.False(LuminPackCollectionAccess.TryWriteRetainedBag(writer, bag));
            int[] expected = Enumerable.Range(0, 9).ToArray();
            Assert.Equal(8, BitConverter.ToInt32(writer.ToArrayAndReset()));
            start.Set();
            for (int i = 0; i < 1024; i++)
            {
                if (!LuminPackCollectionAccess.TryWriteRetainedBag(writer, bag))
                {
                    Assert.Equal(0, writer.CurrentIndex);
                    continue;
                }
                byte[] bytes = writer.ToArrayAndReset();
                int count = BitConverter.ToInt32(bytes);
                Assert.InRange(count, 8, 9);
                Assert.Equal((count + 1) * sizeof(int), bytes.Length);
                Assert.True(MemoryMarshal.Cast<byte, int>(bytes.AsSpan(sizeof(int))).SequenceEqual(expected.AsSpan(0, count)));
            }
        }
        finally
        {
            stop.Set();
            start.Set();
            Assert.True(owner.Join(TimeSpan.FromSeconds(10)));
        }
        Assert.Equal(Enumerable.Range(0, 8).Reverse(), bag.ToArray());
    }

    /// <summary>Checks the first growth, a retained ring, foreign steals and declined first-item proofs.</summary>
    [Fact]
    public void StagedAppendPreservesCountsAndSubsequentOwnerOperations()
    {
        var bag = new ConcurrentBag<string?>();
        foreach (int count in new[] { 2, 7, 8, 31, 32, 33, 63, 64, 65, 4096, 4097, 17 })
        {
            bag.Clear();
            string?[] items = Enumerable.Range(0, count).Select(i => i % 9 == 5 ? null : i.ToString()).ToArray();
            bag.Add(items[0]);
            bool appended = LuminPackCollectionAccess.TryAppendStagedBag(bag, items, count);
            if (count == 2 && ExpectsSingleQueue)
                Assert.True(appended);
            if (!appended)
                for (int i = 1; i < count; i++)
                    bag.Add(items[i]);
            Assert.Equal(count, bag.Count);
            Assert.Equal(Enumerable.Reverse(items), bag.ToArray());
            bag.Add("last");
            Assert.True(bag.TryTake(out string? last));
            Assert.Equal("last", last);
            string? first = null;
            var thief = new Thread(() => bag.TryTake(out first)) { IsBackground = true };
            thief.Start();
            Assert.True(thief.Join(TimeSpan.FromSeconds(10)));
            Assert.Equal(items[0], first);
            Assert.Equal(items.Skip(1).Reverse(), bag.ToArray());
        }

        bag.Clear();
        bag.Add("first");
        bag.Add("concurrent");
        Assert.False(LuminPackCollectionAccess.TryAppendStagedBag(bag, new[] { "first", "second" }, 2));
        Assert.Equal(new[] { "concurrent", "first" }, bag.ToArray());
    }
#endif

#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
    /// <summary>Checks the local and leased snapshots retain the same references after the source changes.</summary>
    [Fact]
    public void ReferenceSnapshotsRemainIndependentOfTheBag()
    {
        foreach (int count in new[] { 0, 1, 31, 32, 33, 128 })
        {
            var items = new object?[count];
            for (int i = 0; i < items.Length; ++i)
                items[i] = i % 5 == 1 ? null : new object();
            var bag = new ConcurrentBag<object?>(items);
            LuminPackCollectionAccess.BagSnapshotBuffer<object?> buffer = default;
            var snapshot = LuminPackCollectionAccess.CaptureConcurrentBagInAddOrder(bag, ref buffer, out var rented);
            try
            {
                bag.Clear();
                bag.Add(new object());
                Assert.Equal(items.Length, snapshot.Length);
                for (int i = 0; i < items.Length; ++i)
                    Assert.Same(items[i], snapshot[i]);
#if NET10_0_OR_GREATER
                if (ExpectsSingleQueue)
                    Assert.Equal(count > 32, rented is not null);
#endif
            }
            finally
            {
                if (rented is not null)
                    ArrayPool<object?>.Shared.Return(rented, clearArray: true);
            }
        }
    }

    /// <summary>Checks empty, local and pooled string snapshots, including an oversized final record.</summary>
    [Fact]
    public void StringBagsPublishOneCompleteReversedSnapshot()
    {
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringBagRecord(null));
        foreach (int count in new[] { 0, 1, 2, 7, 8, 9, 15, 16, 17, 31, 32, 33, 63, 64, 65, 4096 })
        {
            var bag = new ConcurrentBag<string?>();
            for (int i = 0; i < count; i++)
                bag.Add((i % 5) switch { 0 => null, 1 => "", 2 => "\u00E9", 3 => "\u754C", _ => i.ToString() });
            CheckStringSnapshot(bag);
            bag.Add(new string('\u754C', 1030));
            CheckStringSnapshot(bag);
            Assert.True(bag.TryTake(out _));
        }
    }

    /// <summary>Compares a concrete root with an independent enumeration and a retained writer.</summary>
    /// <param name="bag">The quiescent bag to serialize.</param>
    private static void CheckStringSnapshot(ConcurrentBag<string?> bag)
    {
        string?[] snapshot = bag.ToArray();
        byte[] expected = global::LuminPack.LuminPackSerializer.Serialize(Enumerable.Reverse(snapshot).ToArray());
        byte[]? direct = LuminPackCollectionAccess.TryAllocateStringBagRecord(bag);
#if NET10_0_OR_GREATER
        if (ExpectsSingleQueue)
            Assert.NotNull(direct);
#endif
        if (direct is not null)
            Assert.Equal(expected, direct);
        Assert.Equal(expected, global::LuminPack.LuminPackSerializer.Serialize(bag));
        using var output = new LuminBufferWriter(true);
        global::LuminPack.LuminPackSerializer.Serialize(bag, output);
        Assert.Equal(expected, output.GetSpan().ToArray());
        Assert.Equal(snapshot, bag.ToArray());
    }
#endif

    /// <summary>Wraps several independent queues by stealing from each owner before its next push.</summary>
    [Fact]
    public void WrappedQueuesRebuildThePublicSnapshot()
    {
        var bag = new ConcurrentBag<int>();
        var labels = new ConcurrentBag<string?>();
        // Keep owners alive to prevent thread ID reuse. Drain each prefix before the next
        // owner starts so a steal never depends on which nonempty queue the runtime visits first.
        using var pushed = new AutoResetEvent(false);
        using var refill = new ManualResetEventSlim();
        var workers = new List<Thread>();
        try
        {
            for (int owner = 0; owner < 3; owner++)
            {
                int start = owner * 100;
                var worker = new Thread(() =>
                {
                    for (int i = 0; i < 17; i++)
                    {
                        bag.Add(start + i);
                        labels.Add((start + i).ToString());
                    }
                    pushed.Set();
                    refill.Wait();
                    for (int i = 17; i < 41; i++)
                    {
                        bag.Add(start + i);
                        labels.Add((start + i).ToString());
                    }
                }) { IsBackground = true };
                worker.Start();
                workers.Add(worker);
                Assert.True(pushed.WaitOne(TimeSpan.FromSeconds(10)));
                for (int i = 0; i < 17; i++)
                {
                    Assert.True(bag.TryTake(out int item));
                    Assert.Equal(start + i, item);
                    Assert.True(labels.TryTake(out string? label));
                    Assert.Equal(item.ToString(), label);
                }
            }
        }
        finally
        {
            refill.Set();
            foreach (var worker in workers)
                Assert.True(worker.Join(TimeSpan.FromSeconds(10)));
        }

#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
        CheckStringSnapshot(labels);
#endif
        int[] snapshot = bag.ToArray();
        Assert.Equal(72, snapshot.Length);
        int[] lease = LuminPackCollectionAccess.RentConcurrentBagInAddOrder(bag, out int count, out bool pooled);
        try
        {
            Assert.Equal(snapshot.Length, count);
            var rebuilt = new ConcurrentBag<int>();
            for (int i = 0; i < count; i++)
                rebuilt.Add(lease[i]);
            Assert.Equal(snapshot, rebuilt.ToArray());

            Span<byte> window = new byte[(count + 1) * sizeof(int)];
            var writer = new LuminPackWriter(ref window);
            if (LuminPackCollectionAccess.TryWriteConcurrentBagRawInAddOrder(ref writer, bag))
            {
                Assert.Equal(window.Length, writer.Position);
                Assert.Equal(count, BitConverter.ToInt32(window));
#if NET10_0_OR_GREATER
                if (LuminPackCollectionAccess.TryAllocateBagRecord(bag) is { } allocated)
                    Assert.True(window.SequenceEqual(allocated));
#endif
                Assert.True(window.Slice(sizeof(int)).SequenceEqual(MemoryMarshal.AsBytes(lease.AsSpan(0, count))));
            }
        }
        finally
        {
            if (pooled)
                ArrayPool<int>.Shared.Return(lease);
        }
    }

    /// <summary>Varies the payload length across small, full and partial vector groups.</summary>
    /// <typeparam name="T">An unmanaged value whose entire representation is meaningful.</typeparam>
    private static void Check<T>() where T : unmanaged
    {
        var items = new T[257];
        new Random(691).NextBytes(MemoryMarshal.AsBytes(items.AsSpan()));
        var bag = new ConcurrentBag<T>();
        for (int length = 0; length <= items.Length; length++)
        {
            if (length != 0)
                bag.Add(items[length - 1]);
            T[] expected = bag.ToArray();
            Array.Reverse(expected);
            ReadOnlySpan<byte> payload = MemoryMarshal.AsBytes(expected.AsSpan());
            T[] lease = LuminPackCollectionAccess.RentConcurrentBagInAddOrder(bag, out int count, out bool pooled);
            try
            {
                Assert.Equal(length, count);
                Assert.True(payload.SequenceEqual(MemoryMarshal.AsBytes(lease.AsSpan(0, count))));
            }
            finally
            {
                if (pooled)
                    ArrayPool<T>.Shared.Return(lease);
            }

            // Start at a deliberately unaligned address and leave no spare room in the writer.
            byte[] storage = new byte[3 + sizeof(int) + payload.Length + 64];
            storage.AsSpan().Fill(0xA5);
            Span<byte> window = storage.AsSpan(3, sizeof(int) + payload.Length);
            var writer = new LuminPackWriter(ref window);
            if (LuminPackCollectionAccess.TryWriteConcurrentBagRawInAddOrder(ref writer, bag))
            {
                Assert.Equal(window.Length, writer.Position);
                Assert.Equal(length, BitConverter.ToInt32(window));
                Assert.True(payload.SequenceEqual(window.Slice(sizeof(int))));
                Assert.False(storage.AsSpan(0, 3).ContainsAnyExcept((byte)0xA5));
                Assert.False(storage.AsSpan(3 + window.Length).ContainsAnyExcept((byte)0xA5));
            }
            else
            {
                Assert.Equal(0, writer.Position);
                Assert.False(storage.AsSpan().ContainsAnyExcept((byte)0xA5));
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Triple(byte A, byte B, byte C);
}
