#if NET8_0_OR_GREATER
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the typed concurrent-stack range push against the framework range push.</summary>
public sealed class ConcurrentStackRangePushTest
{
#if NET10_0_OR_GREATER
    /// <summary>Checks the complete top-first bytes on both sides of the local and pooled window boundaries.</summary>
    [Fact]
    public void AllocatingStackRecordsPreserveOneChain()
    {
        Assert.Null(LuminPackCollectionAccess.TryAllocateStackRecord<int>(null));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStackRecord(new ConcurrentStack<(Guid, Guid, int)>()));
        foreach (int count in new[] { 0, 1, 8, 31, 32, 33, 63, 64, 65, 127, 128, 129, 4097, 66001 })
        {
            var items = Enumerable.Range(0, count).Select(i => ((long)i << 32) | (uint)~i).ToArray();
            var stack = new ConcurrentStack<long>(items);
            byte[]? record = LuminPackCollectionAccess.TryAllocateStackRecord(stack);
            if (record is null)
            {
                Assert.False(Environment.Is64BitProcess && System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled &&
                    Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null);
                return;
            }
            Assert.Equal(count, stack.Count);
            stack.Clear();
            stack.Push(-1);
            Assert.Equal(count, BitConverter.ToInt32(record));
            Assert.Equal(sizeof(int) + count * sizeof(long), record.Length);
            Array.Reverse(items);
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.AsBytes(items.AsSpan()).SequenceEqual(record.AsSpan(sizeof(int))));
        }
    }
#endif

    /// <summary>Checks both raw stack orders at an odd offset with exact and undersized output windows.</summary>
    [Fact]
    public void RawStackWritersRespectOrderAndWindow()
    {
        foreach (int count in new[] { 0, 1, 2, 8, 17, 257 })
        {
            long[] values = Enumerable.Range(0, count).Select(i => (long)i << 41 | (uint)(i * 19 + 1)).ToArray();
            var stack = new ConcurrentStack<long>(values);
            foreach (bool topFirst in new[] { true, false })
            {
                long[] ordered = topFirst ? stack.ToArray() : values;
                int width = sizeof(int) + count * sizeof(long);
                foreach (int length in new[] { width, width - 1, sizeof(int) - 1 })
                {
                    byte[] storage = new byte[length + 2];
                    storage[0] = storage[^1] = 0xA5;
                    var span = storage.AsSpan(1, length);
                    var writer = new global::LuminPack.Core.LuminPackWriter(ref span);
                    Exception? failure = null;
                    try
                    {
                        if (topFirst)
                            LuminPackCollectionAccess.WriteConcurrentStackTopFirst(ref writer, stack);
                        else
                            LuminPackCollectionAccess.WriteConcurrentStack(ref writer, stack);
                    }
                    catch (Exception error) { failure = error; }
                    Assert.Equal(0xA5, storage[0]);
                    Assert.Equal(0xA5, storage[^1]);
                    if (length < width)
                    {
                        Assert.NotNull(failure);
                        Assert.StartsWith("Span out of range", failure.Message);
                        Assert.Equal(0, writer.Position);
                        continue;
                    }
                    Assert.Null(failure);
                    Assert.Equal(width, writer.Position);
                    Assert.Equal(count, BitConverter.ToInt32(span));
                    Assert.True(span[sizeof(int)..].SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ordered.AsSpan())));
                }
            }
        }
    }

#if NET10_0_OR_GREATER
    /// <summary>Checks top-first input at an odd offset with an existing tail and every incomplete window.</summary>
    [Fact]
    public void RawRangeChecksTheCompleteWindowBeforePublication()
    {
        foreach (int count in new[] { 2, 3, 8, 17, 257 })
        {
            long[] values = Enumerable.Range(0, count).Select(i => (long)i << 39 | (uint)(i * 31)).ToArray();
            var input = new byte[1 + count * sizeof(long)];
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).CopyTo(input.AsSpan(1));
            var stack = new ConcurrentStack<long>([-2, -1]);
            var span = input.AsSpan(1);
            var reader = new global::LuminPack.Core.LuminPackReader(ref span);
            if (!LuminPackCollectionAccess.TryReadConcurrentStackRange(ref reader, stack, count))
            {
                Assert.Equal(0, reader.Position);
                Assert.Equal(new long[] { -1, -2 }, stack.ToArray());
                continue;
            }
            Assert.Equal(span.Length, reader.Position);
            Assert.Equal(values.Concat(new long[] { -1, -2 }), stack.ToArray());
            for (int end = 0; end < span.Length; end++)
            {
                var partial = span[..end];
                var truncated = new global::LuminPack.Core.LuminPackReader(ref partial);
                Exception? failure = null;
                try { LuminPackCollectionAccess.TryReadConcurrentStackRange(ref truncated, stack, count); }
                catch (Exception error) { failure = error; }
                Assert.NotNull(failure);
                Assert.Equal(0, truncated.Position);
                Assert.Equal(count + 2, stack.Count);
            }
        }
    }
#endif

    /// <summary>Pushes staged ranges onto empty and populated stacks and compares contents and order.</summary>
    [Fact]
    public void RangePushMatchesFrameworkPushRange()
    {
        foreach (int count in new[] { 0, 1, 2, 3, 16, 17, 257 })
        {
            Check(count, index => "s" + index);
            Check(count, index => (object)("o" + index));
            Check(count, index => index);
        }
    }

    /// <summary>Publishes complete ranges while other threads push and pop, so contended publication reaches the framework retry path.</summary>
    [Fact]
    public void ContendedRangePushesKeepEveryItem()
    {
        var stack = new ConcurrentStack<string>();
        const int Batches = 4000, Batch = 7;
        long popped = 0;
        var pushers = Enumerable.Range(0, 4).Select(thread => Task.Run(() =>
        {
            var items = new string[Batch];
            for (int batch = 0; batch < Batches; batch++)
            {
                for (int index = 0; index < Batch; index++)
                    items[index] = thread + ":" + batch + ":" + index;
                if ((batch & 1) == 0)
                    LuminPackCollectionAccess.PushConcurrentStackRange(stack, items, Batch);
                else
                    stack.PushRange(items, 0, Batch);
            }
        })).ToArray();
        var popper = Task.Run(() =>
        {
            var buffer = new string[5];
            while (!pushers.All(task => task.IsCompleted))
                Interlocked.Add(ref popped, stack.TryPopRange(buffer));
        });
        Task.WaitAll(pushers);
        popper.Wait();
        Assert.Equal(4L * Batches * Batch, popped + stack.Count);
    }

    /// <summary>Round-trips string stacks through binary and JSON reads into fresh and reused targets.</summary>
    [Fact]
    public void StringStackReadsKeepEnumerationOrder()
    {
        foreach (int count in new[] { 1, 8, 256 })
        {
            var source = new ConcurrentStack<string>(Enumerable.Range(0, count).Select(index => "value-" + index));
            var reused = new ConcurrentStack<string>(new[] { "old" });
            Assert.Equal(source.ToArray(), ConcreteReads.Read<ConcurrentStack<string>>(LuminPackSerializer.Serialize(source),
                static (ReadOnlySpan<byte> input, ref ConcurrentStack<string> target) => LuminPackSerializer.Deserialize(input, ref target))!.ToArray());
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref reused);
            Assert.Equal(source.ToArray(), reused.ToArray());
            var json = new ConcurrentStack<string>(new[] { "old" });
            LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref json);
            Assert.Equal(source.ToArray(), json.ToArray());
        }
    }

    /// <summary>Compares one helper publication with the framework range push.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="count">The staged item count.</param>
    /// <param name="create">Creates the item at an index.</param>
    private static void Check<T>(int count, Func<int, T> create)
    {
        var staged = new T[count + 5];
        for (int index = 0; index < count; index++)
            staged[index] = create(index);
        foreach (bool populated in new[] { false, true })
        {
            var expected = new ConcurrentStack<T>();
            var actual = new ConcurrentStack<T>();
            if (populated)
            {
                expected.Push(create(-1));
                actual.Push(create(-1));
            }
            expected.PushRange(staged, 0, count);
            LuminPackCollectionAccess.PushConcurrentStackRange(actual, staged, count);
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }
    }
}
#endif
