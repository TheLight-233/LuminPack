#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies stack links and queue reversals at exact and split output limits.</summary>
public sealed partial class ImmutableLinearWindowTest
{
#if NET10_0_OR_GREATER
    /// <summary>Checks the complete forward string stack with compact pairs and individual wide records.</summary>
    [Fact]
    public void StringStackHonorsExactAndShortOutputWindows()
    {
        string[] inputs = ["abcdefgh", "0123456789ab", null!, "x", "a\u0100bcdefg", new string('é', 16),
            "123456789", "", new string('w', 57), "abcdefgh", "87654321"];
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(inputs));
        byte[] expected = inputs.SelectMany(item => LuminPackSerializer.Serialize(item)).ToArray();
        var output = new byte[expected.Length + 2];
        Assert.Equal(inputs.Length, Write(expected.Length));
        Assert.Equal(expected, output[1..^1]);
        foreach (int room in new[] { 0, 3, 8, 39, 40, 41, expected.Length - 1 })
        {
            Array.Fill(output, (byte)0x87);
            Assert.ThrowsAny<Exception>(() => Write(room));
            Assert.Equal(0x87, output[0]);
            Assert.All(output[(1 + room)..], value => Assert.Equal(0x87, value));
        }

        int Write(int size)
        {
            var window = output.AsSpan(1, size);
            var writer = new LuminPackWriter(ref window);
            return LuminPackCollectionAccess.WriteImmutableStringStack(ref writer, stack);
        }
    }
#endif

    /// <summary>Checks concrete and interface writes, including compact pairs at every output boundary.</summary>
    [Fact]
    public void StringStacksPreserveProfilesAndEnumerationOrder()
    {
        string[] items = ["abcdefgh", new string('é', 16), "0123456789", "ab\u0100defgh", "", null!, "end"];
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(items));
        IImmutableStack<string> view = stack;
        byte[] expected = LuminPackSerializer.Serialize(items);
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in stack));
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in view));

        var external = new ExternalLinearCollection<string>(items);
        Assert.Equal(expected, LuminPackSerializer.Serialize<IImmutableStack<string>>(external));
        Assert.Equal(1, external.Enumerations);
        Assert.Equal(BitConverter.GetBytes(-1), LuminPackSerializer.Serialize<ImmutableStack<string>>(null!));
        Assert.Equal(BitConverter.GetBytes(0), LuminPackSerializer.Serialize<IImmutableStack<string>>(ImmutableStack<string>.Empty));

        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8VarIntOptions>();
        Check<LuminPackUtf8TokenOptions>();

        void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            byte[] wire = LuminPackSerializer.Serialize<string[], TOptions>(items);
            Assert.Equal(wire, LuminPackSerializer.Serialize<ImmutableStack<string>, TOptions>(stack));
            Assert.Equal(wire, LuminPackSerializer.Serialize<IImmutableStack<string>, TOptions>(view));
        }
    }

    /// <summary>Exercises every stack direction, the local limit and repeated growth with an already staged suffix.</summary>
    [Fact]
    public void AllocatingRecordsPreserveTheQueueCacheAndEveryNode()
    {
        foreach (int count in new[] { 0, 1, 2, 7, 63, 127, 128, 129, 255, 256, 257, 8193, 65539 })
        {
            int[] items = Enumerable.Range(0, count).Select(i => unchecked(i * 7919 - 337)).ToArray();
            byte[] expected = new byte[sizeof(int) * (count + 1)];
            BitConverter.GetBytes(count).CopyTo(expected, 0);
            MemoryMarshal.AsBytes(items.AsSpan()).CopyTo(expected.AsSpan(sizeof(int)));

            var stack = ImmutableStack.CreateRange(Enumerable.Reverse(items));
            IImmutableStack<int> stackView = stack;
            Assert.Equal(expected, LuminPackSerializer.Serialize(stack));
            Assert.Equal(expected, LuminPackSerializer.Serialize(stackView));
            foreach (int front in new[] { 0, count / 2, count }.Distinct())
            {
                var queue = ImmutableQueue.CreateRange(items[..front]);
                for (int i = front; i < count; ++i)
                    queue = queue.Enqueue(items[i]);
                IImmutableQueue<int> view = queue;
                bool known = LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out _, out _, out bool reverse);
                Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
                Assert.Equal(expected, LuminPackSerializer.Serialize(view));
                if (known)
                {
                    Assert.True(LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out _, out _, out bool after));
                    Assert.Equal(reverse, after);
                }
                Assert.Equal(items, queue.ToArray());
                Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
                Assert.Equal(expected, LuminPackSerializer.Serialize(view));
            }
        }
    }

    /// <summary>Checks null markers, odd-width windows and an unrelated implementation of both immutable interfaces.</summary>
    [Fact]
    public void AllocatingRecordsRespectNullAndInterfaceEnumeration()
    {
        ImmutableQueue<int> missingQueue = null!;
        ImmutableStack<int> missingStack = null!;
        Assert.Equal(BitConverter.GetBytes(-1), LuminPackSerializer.Serialize(missingQueue));
        Assert.Equal(BitConverter.GetBytes(-1), LuminPackSerializer.Serialize(missingStack));
        var external = new ExternalLinearCollection<int>([31, -9, 42]);
        IImmutableStack<int> stack = external;
        IImmutableQueue<int> queue = external;
        byte[] expected = LuminPackSerializer.Serialize(new[] { 31, -9, 42 });
        Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
        Assert.Equal(expected, LuminPackSerializer.Serialize(stack));
        Assert.Equal(2, external.Enumerations);

        byte[] narrow = Enumerable.Range(0, 513).Select(i => unchecked((byte)i)).ToArray();
        var ordered = ImmutableQueue<byte>.Empty;
        foreach (byte item in narrow)
            ordered = ordered.Enqueue(item);
        Assert.Equal(BitConverter.GetBytes(narrow.Length).Concat(narrow).ToArray(), LuminPackSerializer.Serialize(ordered));
    }

    /// <summary>A non-framework interface value with only an enumeration contract.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="values">The items in enumeration order.</param>
    private sealed class ExternalLinearCollection<T>(T[] values) : IImmutableStack<T>, IImmutableQueue<T>
    {
        internal int Enumerations;
        public bool IsEmpty => false;
        public T Peek() => throw new InvalidOperationException();
        public IImmutableStack<T> Pop() => throw new InvalidOperationException();
        public IImmutableStack<T> Push(T value) => throw new InvalidOperationException();
        public IImmutableQueue<T> Dequeue() => throw new InvalidOperationException();
        public IImmutableQueue<T> Enqueue(T value) => throw new InvalidOperationException();
        IImmutableStack<T> IImmutableStack<T>.Clear() => throw new InvalidOperationException();
        IImmutableQueue<T> IImmutableQueue<T>.Clear() => throw new InvalidOperationException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Counts each public enumeration.</summary>
        /// <returns>A new enumerator over the expected wire order.</returns>
        public IEnumerator<T> GetEnumerator()
        {
            Enumerations++;
            foreach (T item in values)
                yield return item;
        }
    }

    /// <summary>Rejects every incomplete element without touching the next slice.</summary>
    [Fact]
    public void RawStackHelperChecksCallerSpanEvenWithDefaultCapacityPolicy()
    {
        var stack = ImmutableStack.Create(11, 22, 33);
        var wire = stack.SelectMany(value => BitConverter.GetBytes(value)).ToArray();
        foreach (bool check in new[] { true, false })
        {
            Verify(wire, (ref LuminPackWriter writer) =>
                Assert.Equal(3, LuminPackCollectionAccess.WriteImmutableRawStack(ref writer, stack, check)));
        }
    }

    /// <summary>Checks every short write boundary across closed element types and the empty sentinel.</summary>
    [Fact]
    public void VerifiedNodeTraversalKeepsTheCompleteStorageOfEachHead()
    {
        CheckStack(Array.Empty<byte>());
        CheckStack(new byte[] { 255, 0, 254, 1, 128, 3, 4, 7, 11 });
        CheckStack(new[] { (A: (byte)1, B: (byte)2, C: (byte)3), ((byte)4, (byte)5, (byte)6) });
        CheckStack(new[] { Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty });
    }

    /// <summary>Compares the bounded raw writer with the public top-first sequence.</summary>
    /// <typeparam name="T">The unmanaged element type.</typeparam>
    /// <param name="items">Values in wire order.</param>
    private static void CheckStack<T>(T[] items) where T : unmanaged
    {
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(items));
        var wire = MemoryMarshal.AsBytes(items.AsSpan()).ToArray();
        foreach (bool check in new[] { true, false })
            Verify(wire, (ref LuminPackWriter writer) =>
                Assert.Equal(items.Length, LuminPackCollectionAccess.WriteImmutableRawStack(ref writer, stack, check)));
        Assert.Equal(items, stack.ToArray());
    }

    /// <summary>Checks the count, ordered stacks and uncached back-stack lease on generated owners.</summary>
    [Fact]
    public void QueueAndStackWritersStayWithinTheCallerSpan()
    {
        int[] input = [7, -11, int.MaxValue, 37, -1, 0, 17];
        var expected = BitConverter.GetBytes(input.Length).Concat(input.SelectMany(value => BitConverter.GetBytes(value))).ToArray();
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(input));
        IImmutableStack<int> stackView = stack;
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in stack));
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in stackView));

        var queue = ImmutableQueue<int>.Empty;
        foreach (var item in input)
            queue = queue.Enqueue(item);
        IImmutableQueue<int> queueView = queue;
        var supported = LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out _, out _, out bool reversed);
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in queue));
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in queueView));
        if (supported && reversed)
        {
            Assert.True(LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out _, out _, out reversed));
            Assert.True(reversed);
        }
        Assert.Equal(input, queue.ToArray());
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in queue));
        Verify(expected, (ref LuminPackWriter writer) => LuminPackSerializer.Serialize(ref writer, in queueView));
    }

    /// <summary>Checks Boolean aliases, scalar member writes and the final cursor in a containing record.</summary>
    [Fact]
    public void NestedQueuesAndStacksRespectTheOuterWindow()
    {
        var payload = new WindowPayload
        {
            Flags = ImmutableQueue<bool>.Empty.Enqueue(true).Enqueue(false).Enqueue(true),
            Values = ImmutableStack.Create(17L, -3L),
        };
        byte[] wire = [2, 3, 0, 0, 0, 1, 0, 1, 2, 0, 0, 0, .. BitConverter.GetBytes(-3L), .. BitConverter.GetBytes(17L)];
        Verify(wire, (ref LuminPackWriter writer) =>
        {
            // The outer object owns one fixed marker before either dynamic collection begins.
            writer.EnsureAdditionalCapacity(1);
            LuminPackSerializer.Serialize(ref writer, in payload);
        });
    }

    /// <summary>Supplies both counted member shapes without a known total byte width.</summary>
    [LuminPackable]
    public sealed partial class WindowPayload
    {
        public ImmutableQueue<bool> Flags = ImmutableQueue<bool>.Empty;
        public ImmutableStack<long> Values = ImmutableStack<long>.Empty;
    }

    /// <summary>Checks each growth boundary with references, null elements and duplicate values.</summary>
    [Fact]
    public void ReversalLeasePreservesEveryElement()
    {
        foreach (int count in new[] { 0, 1, 2, 15, 16, 17, 31, 32, 33, 63, 64, 65, 255, 256, 257, 8193 })
        {
            var values = Enumerable.Range(0, count).Select(i => i % 13 == 0 ? null : "item-" + (i % 23)).ToArray();
            var stack = ImmutableStack.CreateRange(values);
            var rented = LuminPackCollectionAccess.RentImmutableQueueReversal(stack, out int length);
            try
            {
                Assert.Equal(values.Length, length);
                Assert.True(values.AsSpan().SequenceEqual(rented.AsSpan(0, length)));
                // The prefix may overlap the original suffix. Only its vacated part must be empty.
                int start = Math.Max(length, rented.Length - length);
                for (int i = start; i < rented.Length; i++)
                    Assert.Null(rented[i]);
            }
            finally
            {
                System.Buffers.ArrayPool<string?>.Shared.Return(rented, clearArray: true);
            }
        }
    }

    private delegate void Write(ref LuminPackWriter writer);

    /// <summary>Checks all strict prefixes, exact fit and a window with spare capacity.</summary>
    /// <param name="wire">The full record including any header.</param>
    /// <param name="write">The tested writer.</param>
    private static void Verify(byte[] wire, Write write)
    {
        for (int length = 0; length <= wire.Length + 2; length++)
        {
            byte[] bytes = Enumerable.Repeat((byte)0xBD, wire.Length + 16).ToArray();
            if (length < wire.Length)
                Assert.StartsWith("Span out of range", Assert.ThrowsAny<Exception>(Run).Message);
            else
            {
                Run();
                Assert.True(bytes.AsSpan(5, wire.Length).SequenceEqual(wire));
            }
            Assert.False(bytes.AsSpan(0, 5).ContainsAnyExcept((byte)0xBD));
            Assert.False(bytes.AsSpan(5 + Math.Min(length, wire.Length)).ContainsAnyExcept((byte)0xBD));

            void Run()
            {
                var destination = bytes.AsSpan(5, length);
                var writer = new LuminPackWriter(ref destination);
                write(ref writer);
                if (length >= wire.Length)
                    Assert.Equal(wire.Length, writer.Position);
            }
        }
    }
}
#endif
