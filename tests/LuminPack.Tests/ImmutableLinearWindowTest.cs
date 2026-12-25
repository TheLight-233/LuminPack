#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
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
        var stack = ImmutableStack.CreateRange(inputs.Reverse());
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
