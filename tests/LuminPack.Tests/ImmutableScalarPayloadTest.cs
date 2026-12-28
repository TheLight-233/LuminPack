#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises the exact byte, identity and lifetime requirements of immutable scalar reads.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableScalarPayloadTest
{
    /// <summary>Checks slicing, replacement of a changed input buffer and the retention budget.</summary>
    /// <param name="count">The number of integers in the record.</param>
    /// <param name="shared">Whether a live result is eligible for exact byte reuse.</param>
    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(16, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void ListSnapshotIsBoundedAndIndependentOfItsInput(int count, bool shared)
    {
        var source = ImmutableList.CreateRange(Enumerable.Range(0, count));
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var storage = new byte[bytes.Length + 7];
        bytes.CopyTo(storage, 3);
        // Small trees require a repeated sample before a complete byte snapshot is admitted.
        ImmutableList<int> sample = null!;
        LuminPackSerializer.Deserialize(bytes, ref sample);
        ImmutableList<int> first = null!;
        ImmutableList<int> second = null!;
        LuminPackSerializer.Deserialize(bytes, ref first);
        LuminPackSerializer.Deserialize(storage.AsSpan(3, bytes.Length), ref second);
        Assert.Equal(shared, ReferenceEquals(first, second));
        Assert.Equal(source, second);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref second));
        Assert.Equal(source, second);
        foreach (int index in new[] { 0, count / 2, count - 1 })
        {
            BitConverter.GetBytes(~index).CopyTo(bytes, sizeof(int) * (index + 1));
            LuminPackSerializer.Deserialize(bytes, ref second);
            Assert.NotSame(first, second);
            Assert.Equal(~index, second[index]);
            Assert.Equal(index, first[index]);
        }
    }

    /// <summary>Reads one fully checked scalar tree into an optional destination.</summary>
    /// <typeparam name="T">The closed list or set type.</typeparam>
    /// <param name="source">The complete record or a deliberately truncated prefix.</param>
    /// <param name="value">The candidate and decoded result.</param>
    /// <returns>The number of bytes consumed.</returns>
    private delegate int ReadTree<T>(ReadOnlySpan<byte> source, ref T value);

    /// <summary>Checks that both the snapshot and builder stop at the end of the same unaligned record.</summary>
    /// <param name="count">The number of integers on either side of the small tree boundary.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(17)]
    public void TreeReadsConsumeExactlyOneRecord(int count)
    {
        int[] original = Enumerable.Range(0, count).Select(i => 3 * i).ToArray();
        int[] changed = (int[])original.Clone();
        changed[^1]++;
        byte[] record = LuminPackSerializer.Serialize(original);
        byte[] next = LuminPackSerializer.Serialize(changed);
        byte[] input = new byte[3 + record.Length + next.Length];
        record.CopyTo(input, 3);
        next.CopyTo(input, 3 + record.Length);

        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableList<int> value) =>
            LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableSortedSet<int> value) =>
            LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableHashSet<int> value) =>
            LuminPackSerializer.Deserialize(bytes, ref value));

        void Check<T>(ReadTree<T> read) where T : class, IEnumerable<int>
        {
            T target = null!;
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(record.Length, read(input.AsSpan(3), ref target));
                Assert.Equal(original, target.OrderBy(item => item));
            }

            T retained = target;
            int offset = 3 + record.Length;
            Assert.ThrowsAny<Exception>(() => read(input.AsSpan(offset, next.Length - 1), ref target));
            Assert.Same(retained, target);
            Assert.Equal(next.Length, read(input.AsSpan(offset), ref target));
            Assert.NotSame(retained, target);
            Assert.Equal(changed, target.OrderBy(item => item));
            Assert.Equal(original, retained.OrderBy(item => item));
        }
    }

    /// <summary>Records successive end edits and still compares bytes outside all sampled words.</summary>
    /// <param name="count">The byte count around the three-word sampling boundary.</param>
    [Theory]
    [InlineData(23)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(49)]
    public void TreeEndSamplesNeverAuthorizeAnEdit(int count)
    {
        Check(ImmutableList<byte>.Empty, static (ReadOnlySpan<byte> bytes, ref ImmutableList<byte> value) =>
            LuminPackSerializer.Deserialize(bytes, ref value));
        Check(ImmutableSortedSet<byte>.Empty, static (ReadOnlySpan<byte> bytes, ref ImmutableSortedSet<byte> value) =>
            LuminPackSerializer.Deserialize(bytes, ref value));

        void Check<T>(T current, ReadTree<T> read) where T : class, IEnumerable<byte>
        {
            byte[] items = Enumerable.Range(0, count).Select(i => (byte)(4 * i)).ToArray();
            foreach (int index in new[] { 0, 0, count - 1, count - 1, count / 2, count / 2 })
            {
                var prior = current;
                byte[] saved = prior.ToArray();
                items[index]++;
                byte[] wire = LuminPackSerializer.Serialize(items);
                byte[] input = new byte[wire.Length + 3];
                wire.CopyTo(input, 3);
                Assert.ThrowsAny<Exception>(() => read(input.AsSpan(3, wire.Length - 1), ref current));
                Assert.Same(prior, current);
                Assert.Equal(wire.Length, read(input.AsSpan(3), ref current));
                Assert.NotSame(prior, current);
                Assert.Equal(items, current.ToArray());
                Assert.Equal(saved, prior.ToArray());
                if (Unsafe.SizeOf<IntPtr>() == 8 && count >= 24 && saved.Length != 0)
                {
                    T fresh = null!;
                    Assert.Equal(wire.Length, read(wire, ref fresh));
                    Assert.Same(current, fresh);
                }
            }

            // At 49 bytes both changes are in the unsampled gaps. At smaller
            // lengths they exercise edits crossing the boundaries of the words.
            T retained = current;
            byte[] before = retained.ToArray();
            items[9]++;
            items[^10]++;
            byte[] changed = LuminPackSerializer.Serialize(items);
            Assert.Equal(changed.Length, read(changed, ref current));
            Assert.Equal(items, current.ToArray());
            Assert.Equal(before, retained.ToArray());
        }
    }

    /// <summary>Checks sub-word samples, shifted inputs, type identity and complete byte comparisons.</summary>
    [Fact]
    public void ShortTreeSnapshotsCheckEveryByte()
    {
        for (int count = 1; count < 8; count++)
        {
            byte[] items = Enumerable.Range(0, count).Select(i => (byte)(i * 8 + 3)).ToArray();
            Check(static (ReadOnlySpan<byte> bytes, ref ImmutableList<byte> target) =>
                LuminPackSerializer.Deserialize(bytes, ref target), () => items.ToImmutableList());
            Check(static (ReadOnlySpan<byte> bytes, ref ImmutableHashSet<byte> target) =>
                LuminPackSerializer.Deserialize(bytes, ref target), () => items.ToImmutableHashSet());
            Check(static (ReadOnlySpan<byte> bytes, ref ImmutableSortedSet<byte> target) =>
                LuminPackSerializer.Deserialize(bytes, ref target), () => items.ToImmutableSortedSet());
            Check<IImmutableSet<byte>>(static (ReadOnlySpan<byte> bytes, ref IImmutableSet<byte> target) =>
                LuminPackSerializer.Deserialize(bytes, ref target), () => items.ToImmutableHashSet());

            void Check<T>(ReadTree<T> read, Func<T> create) where T : class, IEnumerable<byte>
            {
                byte[] record = LuminPackSerializer.Serialize(items);
                byte[] buffer = new byte[record.Length + 5];
                record.CopyTo(buffer, 3);
                T warm = null!;
                T first = null!;
                T next = null!;
                Assert.Equal(record.Length, read(record, ref warm));
                Assert.Equal(record.Length, read(record, ref first));
                Assert.Equal(record.Length, read(buffer.AsSpan(3, record.Length), ref next));
                Assert.Same(first, next);
                Assert.Equal(items, first.ToArray());
                T supplied = create();
                Assert.NotSame(first, supplied);
                Assert.Equal(record.Length, read(record, ref supplied));
                Assert.NotSame(first, supplied);
                Assert.Equal(items, supplied.ToArray());
                Assert.ThrowsAny<Exception>(() => read(buffer.AsSpan(3, record.Length - 1), ref next));
                Assert.Same(first, next);

                for (int i = 0; i < count; i++)
                {
                    int offset = 3 + sizeof(int) + i;
                    buffer[offset]++;
                    next = first;
                    Assert.Equal(record.Length, read(buffer.AsSpan(3, record.Length), ref next));
                    Assert.NotSame(first, next);
                    Assert.Equal(items[i] + 1, next.ElementAt(i));
                    Assert.Equal(items, first.ToArray());
                    buffer[offset]--;
                }
            }
        }
    }

    /// <summary>Distinguishes payloads with equal admission samples and checks cross-owner result identity.</summary>
    [Fact]
    public void SmallTreeSamplesNeverSupplyTheResult()
    {
        int[] items = [0, 12, 24, 36, 48, 60, 72, 0];
        byte[] wire = LuminPackSerializer.Serialize(items);
        IImmutableList<int> first = null!;
        LuminPackSerializer.Deserialize(wire, ref first);
        ImmutableList<int> second = null!;
        LuminPackSerializer.Deserialize(wire, ref second);
        IImmutableList<int> copy = null!;
        LuminPackSerializer.Deserialize(wire, ref copy);
        Assert.Same(second, copy);
        var changed = (int[])items.Clone();
        changed[4]++;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref copy);
        Assert.NotSame(second, copy);
        Assert.Equal(changed, copy);
        Assert.Equal(items, second);

        int[] distinct = Enumerable.Range(30, 8).ToArray();
        byte[] setWire = LuminPackSerializer.Serialize(distinct);
        ImmutableHashSet<int> hash = null!;
        LuminPackSerializer.Deserialize(setWire, ref hash);
        LuminPackSerializer.Deserialize(setWire, ref hash);
        IImmutableSet<int> view = null!;
        LuminPackSerializer.Deserialize(setWire, ref view);
        Assert.Same(hash, view);
        ImmutableSortedSet<int> sorted = null!;
        LuminPackSerializer.Deserialize(setWire, ref sorted);
        LuminPackSerializer.Deserialize(setWire, ref sorted);
        ImmutableSortedSet<int> again = null!;
        LuminPackSerializer.Deserialize(setWire, ref again);
        Assert.Same(sorted, again);
        Assert.Equal(distinct, again);
        setWire[sizeof(int) * 3] ^= 0x40;
        LuminPackSerializer.Deserialize(setWire, ref again);
        Assert.NotSame(sorted, again);
        Assert.Equal(distinct, sorted);
    }

    /// <summary>Checks unaligned groups, scalar tails, adjacent records and changes outside the sampled words.</summary>
    [Fact]
    public void LinearSequencesRequireTheCompleteWindow()
    {
        foreach (int count in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 15, 16, 17, 127, 128, 129 })
        {
            long[] values = Enumerable.Range(0, count).Select(i => long.MinValue + i * 131L).ToArray();
            long[] changed = (long[])values.Clone();
            // The middle element is sampled through its first four bytes. A high
            // bit in the second element leaves all three samples intact from eight entries.
            changed[count == 1 ? 0 : 1] ^= 1L << 49;
            byte[] first = LuminPackSerializer.Serialize(values);
            byte[] second = LuminPackSerializer.Serialize(changed);
            Check(static (ReadOnlySpan<byte> bytes, ref ImmutableStack<long> value) => LuminPackSerializer.Deserialize(bytes, ref value));
            Check(static (ReadOnlySpan<byte> bytes, ref IImmutableStack<long> value) => LuminPackSerializer.Deserialize(bytes, ref value));
            Check(static (ReadOnlySpan<byte> bytes, ref ImmutableQueue<long> value) => LuminPackSerializer.Deserialize(bytes, ref value));
            Check(static (ReadOnlySpan<byte> bytes, ref IImmutableQueue<long> value) => LuminPackSerializer.Deserialize(bytes, ref value));

            void Check<T>(ReadTree<T> read) where T : class, IEnumerable<long>
            {
                byte[] input = new byte[3 + first.Length + second.Length];
                first.CopyTo(input, 3);
                second.CopyTo(input, 3 + first.Length);
                T target = null!;
                for (int i = 0; i < 3; i++)
                    Assert.Equal(first.Length, read(input.AsSpan(3), ref target));
                var prior = target;
                Assert.Equal(values, prior);
                Assert.ThrowsAny<Exception>(() => read(input.AsSpan(3 + first.Length, second.Length - 1), ref target));
                Assert.Same(prior, target);
                Assert.Equal(second.Length, read(input.AsSpan(3 + first.Length), ref target));
                Assert.NotSame(prior, target);
                Array.Clear(input);
                Assert.Equal(changed, target);
                Assert.Equal(values, prior);
            }
        }
    }

    /// <summary>Checks reverse construction, cross-entry hits, byte limits and failed suffix validation.</summary>
    /// <param name="count">The number of elements in the top-first record.</param>
    /// <param name="retained">Whether the payload is within the stack's retention window.</param>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(7, false)]
    [InlineData(127, false)]
    [InlineData(128, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void StacksCaptureExactlyTheValidatedWindow(int count, bool retained)
    {
        int[] items = Enumerable.Range(1, count).ToArray();
        byte[] wire = LuminPackSerializer.Serialize(items);
        ImmutableStack<int> original = null!;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref original));
        IImmutableStack<int> copy = null!;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref copy));
        Assert.Equal(retained, ReferenceEquals(original, copy));
        Assert.Equal(items, copy);
        Assert.Equal(wire, LuminPackSerializer.Serialize(copy));

        var before = copy;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref copy));
        Assert.Same(before, copy);
        wire[^1] ^= 1;
        ImmutableStack<int> changed = null!;
        LuminPackSerializer.Deserialize(wire, ref changed);
        Assert.NotSame(original, changed);
        Assert.Equal(wire, LuminPackSerializer.Serialize(changed));
        Assert.Equal(items, original);
        wire[^1] ^= 1;
        IImmutableStack<int> replacement = ImmutableStack.Create(-1);
        LuminPackSerializer.Deserialize(wire, ref replacement);
        Assert.Equal(items, replacement);
        Assert.NotSame(original, replacement);
    }

    /// <summary>Checks concrete type discrimination when interfaces and concrete readers see identical bytes.</summary>
    [Fact]
    public void InterfaceResultKeepsItsConcreteType()
    {
        var items = Enumerable.Range(50, 67).ToArray();
        byte[] wire = LuminPackSerializer.Serialize(items);
        ImmutableSortedSet<int> sorted = null!;
        IImmutableSet<int> set = null!;
        IImmutableList<int> list = null!;
        IImmutableQueue<int> queue = null!;
        LuminPackSerializer.Deserialize(wire, ref sorted);
        LuminPackSerializer.Deserialize(wire, ref set);
        Assert.IsType<ImmutableHashSet<int>>(set);
        Assert.Equal(items, set);
        LuminPackSerializer.Deserialize(wire, ref list);
        Assert.Equal(items, list);
        LuminPackSerializer.Deserialize(wire, ref queue);
        Assert.Equal(items, queue);
        ImmutableQueue<int> actual = null!;
        LuminPackSerializer.Deserialize(wire, ref actual);
        Assert.Same(queue, actual);
        Assert.Equal(items, sorted);
    }

    /// <summary>Checks packed pairs, changes in the last value, duplicate keys and failed publication.</summary>
    [Fact]
    public void DictionaryPayloadOmitsPaddingAndPreservesDuplicateChecks()
    {
        var map = Enumerable.Range(0, 37).ToImmutableSortedDictionary(i => i, i => (long)i << 40);
        byte[] wire = LuminPackSerializer.Serialize(map);
        ImmutableSortedDictionary<int, long> sorted = null!;
        IImmutableDictionary<int, long> first = null!;
        ImmutableDictionary<int, long> same = null!;
        LuminPackSerializer.Deserialize(wire, ref sorted);
        LuminPackSerializer.Deserialize(wire, ref first);
        Assert.IsType<ImmutableDictionary<int, long>>(first);
        LuminPackSerializer.Deserialize(wire, ref same);
        Assert.Same(first, same);
        Assert.Equal(map.ToArray(), same.ToArray());
        wire[^1] ^= 1;
        LuminPackSerializer.Deserialize(wire, ref same);
        Assert.NotSame(first, same);
        Assert.NotEqual(first[36], same[36]);
        Assert.Equal(map[36], first[36]);
        Assert.Equal(map[36], sorted[36]);
        IImmutableDictionary<int, long> previous = first;
        Array.Copy(wire, 4, wire, wire.Length - 12, 4);
        Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref previous));
        Assert.Same(first, previous);
    }

    /// <summary>Checks that numerically equal values cannot hide distinct floating-point storage.</summary>
    [Fact]
    public void DifferentFloatingBitsReplaceTheResult()
    {
        var items = new double[64];
        ImmutableList<double> list = null!;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        var original = list;
        items[51] = -0d;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        Assert.NotSame(original, list);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(list[51]));
        items[51] = BitConverter.Int64BitsToDouble(0x7ff8000000000001);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        items[51] = BitConverter.Int64BitsToDouble(0x7ff8000000000002);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        Assert.Equal(0x7ff8000000000002, BitConverter.DoubleToInt64Bits(list[51]));
    }

#if NET10_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Exercises alternating private copies, changes of rank and partially matching inputs.</summary>
    /// <param name="length">The number of elements in each native window.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(33)]
    [InlineData(257)]
    public void TreeChangesRequireOneCompleteDifferingElement(int length)
    {
        var items = Enumerable.Range(0, length).Select(i => i * 8).ToArray();
        byte[] first = LuminPackSerializer.Serialize(items);
        var alternate = items.Select(i => i + 2).ToArray();
        byte[] second = LuminPackSerializer.Serialize(alternate);
        ImmutableList<int> left = null!;
        ImmutableList<int> right = null!;
        for (int i = 0; i < 5; i++)
        {
            left = LuminPackSerializer.Deserialize<ImmutableList<int>>(first);
            right = LuminPackSerializer.Deserialize<ImmutableList<int>>(second);
        }
        if (Unsafe.SizeOf<IntPtr>() == 8)
        {
            Assert.Same(left, LuminPackSerializer.Deserialize<ImmutableList<int>>(first));
            Assert.Same(right, LuminPackSerializer.Deserialize<ImmutableList<int>>(second));
        }
        var target = right;
        LuminPackSerializer.Deserialize(first, ref target);
        Assert.NotSame(left, target);
        Assert.Equal(items, target);
        Assert.Equal(alternate, right);

        foreach (bool ordered in new[] { true, false })
        {
            int[] prior = ordered ? items : items.Reverse().ToArray();
            var list = ImmutableList<int>.Empty;
            var set = ImmutableSortedSet<int>.Empty;
            for (int step = 0; step < 9; step++)
            {
                int[] next = prior.ToArray();
                if (step >= 2)
                    next[length / 2] = step switch
                    {
                        2 => next[length / 2] + 1,
                        3 => -1,
                        4 => next[1],
                        5 => int.MaxValue,
                        _ => step
                    };
                if (step == 6)
                    next[^2] ^= 1;
                if (step == 7)
                    next[0] = int.MinValue;
                byte[] bytes = LuminPackSerializer.Serialize(next);
                var savedList = list;
                var savedSet = set;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes[..^1], ref list));
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes[..^1], ref set));
                Assert.Same(savedList, list);
                Assert.Same(savedSet, set);
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref list));
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref set));
                Array.Clear(bytes);
                Assert.Equal(next, list);
                Assert.Equal(next.Distinct().OrderBy(i => i), set);
                if (step > 0)
                {
                    Assert.Equal(prior, savedList);
                    Assert.Equal(prior.Distinct().OrderBy(i => i), savedSet);
                }
                prior = next;
            }
        }
    }

    /// <summary>Checks single and multiple edits through one closed owner without interleaving other snapshots.</summary>
    [Fact]
    public void TreeEditsPreserveFloatingPointStorageAndPriorResults()
    {
        var values = Enumerable.Range(-32, 64).Select(i => (float)i).ToArray();
        byte[] original = LuminPackSerializer.Serialize(values);
        values[32] = BitConverter.Int32BitsToSingle(int.MinValue);
        byte[] negativeZero = LuminPackSerializer.Serialize(values);
        values[16] += 0.5f;
        values[53] -= 0.5f;
        byte[] twoEdits = LuminPackSerializer.Serialize(values);
        var list = LuminPackSerializer.Deserialize<ImmutableList<float>>(original);
        LuminPackSerializer.Deserialize(original, ref list);
        var priorList = list;
        LuminPackSerializer.Deserialize(negativeZero, ref list);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(list[32]));
        Assert.Equal(0, BitConverter.SingleToInt32Bits(priorList[32]));
        LuminPackSerializer.Deserialize(twoEdits, ref list);
        Assert.Equal(twoEdits, LuminPackSerializer.Serialize(list));

        var set = LuminPackSerializer.Deserialize<ImmutableSortedSet<float>>(original);
        LuminPackSerializer.Deserialize(original, ref set);
        var priorSet = set;
        LuminPackSerializer.Deserialize(negativeZero, ref set);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(set[32]));
        Assert.Equal(0, BitConverter.SingleToInt32Bits(priorSet[32]));
        LuminPackSerializer.Deserialize(twoEdits, ref set);
        Assert.Equal(twoEdits, LuminPackSerializer.Serialize(set));
        Assert.Equal(original, LuminPackSerializer.Serialize(priorSet));
    }

    /// <summary>Exercises the shortest legal middle sample and edits outside all three sampled words.</summary>
    /// <param name="count">The number of one-byte elements in each unaligned input.</param>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    public void LinearSamplesStayInsideTheCheckedPayload(int count)
    {
        byte[] items = Enumerable.Range(1, count).Select(i => (byte)i).ToArray();
        byte[] record = LuminPackSerializer.Serialize(items);
        byte[] buffer = new byte[record.Length + 1];
        record.CopyTo(buffer, 1);
        ImmutableStack<byte> stack = null!;
        ImmutableQueue<byte> queue = null!;
        for (int read = 0; read < 4; read++)
        {
            Assert.Equal(record.Length, LuminPackSerializer.Deserialize(buffer.AsSpan(1), ref stack));
            Assert.Equal(record.Length, LuminPackSerializer.Deserialize(buffer.AsSpan(1), ref queue));
        }
        var oldStack = stack;
        var oldQueue = queue;
        foreach (int index in new[] { count >> 1, 4, count - 1 })
        {
            buffer[1 + sizeof(int) + index] ^= 0x80;
            LuminPackSerializer.Deserialize(buffer.AsSpan(1), ref stack);
            LuminPackSerializer.Deserialize(buffer.AsSpan(1), ref queue);
            Assert.Equal(buffer.AsSpan(1 + sizeof(int)).ToArray(), stack.ToArray());
            Assert.Equal(stack.ToArray(), queue.ToArray());
            Assert.Equal(items, oldStack.ToArray());
            Assert.Equal(items, oldQueue.ToArray());
        }
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(buffer.AsSpan(1, record.Length - 1), ref queue));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(buffer.AsSpan(1, record.Length - 1), ref stack));
    }

    /// <summary>Checks tiny alternating hash sets, including duplicate values and a changed middle key.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TinyHashSetReplacementsKeepDistinctRoots(int length)
    {
        int[] a = Enumerable.Range(-length, length).ToArray();
        int[] b = Enumerable.Range(1, length).ToArray();
        byte[] left = LuminPackSerializer.Serialize(a);
        byte[] right = LuminPackSerializer.Serialize(b);
        var target = ImmutableHashSet<int>.Empty;
        var saved = new List<ImmutableHashSet<int>>();
        for (int i = 0; i < 10; i++)
        {
            var record = i % 2 == 0 ? left : right;
            Assert.Equal(record.Length, LuminPackSerializer.Deserialize(record, ref target));
            if (i >= 2)
                Assert.NotSame(saved[i - 2], target);
            Assert.True(target.SetEquals(i % 2 == 0 ? a : b));
            saved.Add(target);
        }

        var changed = a.ToArray();
        changed[length / 2] = b[0];
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref target);
        Assert.True(target.SetEquals(changed));
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(Enumerable.Repeat(9, length).ToArray()), ref target);
        Assert.Equal(9, Assert.Single(target));
        for (int i = 0; i < saved.Count; i++)
            Assert.True(saved[i].SetEquals(i % 2 == 0 ? a : b));
    }

    /// <summary>Switches live destinations without returning a peer root or accepting an incomplete match.</summary>
    [Fact]
    public void ReplacingAnImmutableRootPreservesBothPreviousValues()
    {
        int[] first = Enumerable.Range(0, 32).ToArray();
        int[] second = Enumerable.Range(128, 32).ToArray();
        byte[] a = LuminPackSerializer.Serialize(first);
        byte[] b = LuminPackSerializer.Serialize(second);
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableList<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableSortedSet<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableHashSet<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref IImmutableQueue<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        Check(static (ReadOnlySpan<byte> bytes, ref ImmutableStack<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));

        void Check<T>(ReadTree<T> read) where T : class, IEnumerable<int>
        {
            T left = null!;
            T right = null!;
            for (int round = 0; round < 4; round++)
            {
                left = right = null!;
                Assert.Equal(a.Length, read(a, ref left));
                Assert.Equal(b.Length, read(b, ref right));
            }

            T target = right;
            for (int round = 0; round < 3; round++)
            {
                Assert.Equal(a.Length, read(a, ref target));
                Assert.NotSame(left, target);
                Assert.Equal(first, target.ToArray());
                Assert.Equal(second, right.ToArray());
                if (Unsafe.SizeOf<IntPtr>() == 8 && RuntimeFeature.IsDynamicCodeCompiled &&
                    left is ImmutableStack<int> previous && target is ImmutableStack<int> replacement)
                    Assert.Same(previous.Pop(), replacement.Pop());
                left = target;
                Assert.Equal(a.Length, read(a, ref target));
                Assert.Same(left, target);
                Assert.Equal(b.Length, read(b, ref target));
                Assert.NotSame(right, target);
                Assert.Equal(second, target.ToArray());
                Assert.Equal(first, left.ToArray());
                right = target;
            }

            var other = first.ToArray();
            other[5] = 45;
            byte[] changed = LuminPackSerializer.Serialize(other);
            Assert.ThrowsAny<Exception>(() => read(changed.AsSpan(0, changed.Length - 1), ref target));
            Assert.Same(right, target);
            Assert.Equal(changed.Length, read(changed, ref target));
            Assert.NotSame(left, target);
            Assert.Equal(other.OrderBy(x => x), target.OrderBy(x => x));
            Assert.Equal(first, left.ToArray());
            Assert.Equal(second, right.ToArray());
        }
    }

    /// <summary>Warms two records with identical endpoints and checks the complete middle and actual result type.</summary>
    /// <param name="count">The number of integers in the queue.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(257)]
    public void AlternatingQueuesNeedCompleteMatches(int count)
    {
        int[] first = Enumerable.Range(0, count).ToArray();
        int[] second = first.ToArray();
        second[count / 2] = -13;
        byte[] a = LuminPackSerializer.Serialize(first);
        byte[] b = LuminPackSerializer.Serialize(second);
        ImmutableQueue<int> left = null!;
        IImmutableQueue<int> right = null!;
        for (int round = 0; round < 4; ++round)
        {
            left = LuminPackSerializer.Deserialize<ImmutableQueue<int>>(a);
            right = LuminPackSerializer.Deserialize<IImmutableQueue<int>>(b);
            Assert.Equal(first, left);
            Assert.Equal(second, right);
        }
        if (Unsafe.SizeOf<IntPtr>() == 8)
        {
            Assert.Same(left, LuminPackSerializer.Deserialize<IImmutableQueue<int>>(a));
            Assert.Same(right, LuminPackSerializer.Deserialize<ImmutableQueue<int>>(b));
        }
        var destination = right;
        Assert.Equal(a.Length, LuminPackSerializer.Deserialize(a, ref destination));
        Assert.NotSame(left, destination);
        Assert.Equal(first, destination);
        Assert.Equal(second, right);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(a.AsSpan(0, a.Length - 1), ref destination));
        Assert.Equal(first, destination);
        Array.Clear(a);
        Array.Clear(b);
        Assert.Equal(first, left);
        Assert.Equal(second, right);
    }

    /// <summary>Ensures a full-capacity payload cannot permanently evict a second small, differently typed record.</summary>
    [Fact]
    public void SmallerPayloadsCanShareStorageAfterALargeStack()
    {
        byte[] wide = LuminPackSerializer.Serialize(Enumerable.Range(0, 8192).ToArray());
        var big = LuminPackSerializer.Deserialize<ImmutableStack<int>>(wide);
        Assert.Equal(0, big.Peek());
        byte[] bytes = LuminPackSerializer.Serialize(Enumerable.Range(10, 9).ToArray());
        ImmutableStack<int> stack = null!;
        ImmutableQueue<int> queue = null!;
        for (int i = 0; i < 4; ++i)
        {
            stack = LuminPackSerializer.Deserialize<ImmutableStack<int>>(bytes);
            queue = LuminPackSerializer.Deserialize<ImmutableQueue<int>>(bytes);
        }
        Assert.Equal(Enumerable.Range(10, 9), stack);
        Assert.Equal(Enumerable.Range(10, 9), queue);
        if (Unsafe.SizeOf<IntPtr>() == 8)
        {
            Assert.Same(stack, LuminPackSerializer.Deserialize<IImmutableStack<int>>(bytes));
            Assert.Same(queue, LuminPackSerializer.Deserialize<IImmutableQueue<int>>(bytes));
        }
        Assert.Equal(Enumerable.Range(0, 8192), big);
    }

    /// <summary>Checks the complete bytes of unaligned scalar windows including different floating point bit patterns.</summary>
    [Fact]
    public void ShortStacksAndQueuesRetainEveryBit()
    {
        long[] bits = [0, long.MinValue, 1, 0x7ff8000000000000, 0x7ff8000000000001, 3, 4, 5];
        double[] items = Array.ConvertAll(bits, BitConverter.Int64BitsToDouble);
        byte[] source = LuminPackSerializer.Serialize(items);
        byte[] storage = new byte[source.Length + 3];
        source.CopyTo(storage, 3);
        for (int i = 0; i < 5; ++i)
        {
            var stack = LuminPackSerializer.Deserialize<ImmutableStack<double>>(storage.AsSpan(3));
            var queue = LuminPackSerializer.Deserialize<ImmutableQueue<double>>(storage.AsSpan(3));
            Assert.Equal(bits, stack.Select(BitConverter.DoubleToInt64Bits));
            Assert.Equal(bits, queue.Select(BitConverter.DoubleToInt64Bits));
            bits[4] ^= 1;
            storage[3 + sizeof(int) + 4 * sizeof(long)] ^= 1;
        }
    }
#endif

    /// <summary>Checks that a retained byte snapshot does not keep its result tree alive.</summary>
    [Fact]
    public void PayloadHoldsOnlyAWeakResult()
    {
        var weak = ReadUnrooted();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.TryGetTarget(out _));
    }

    /// <summary>Deserializes a cacheable list outside the collecting stack frame.</summary>
    /// <returns>The only surviving reference to the result.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<ImmutableList<int>> ReadUnrooted()
    {
        byte[] bytes = LuminPackSerializer.Serialize(Enumerable.Range(1, 96).ToArray());
        ImmutableList<int> list = null!;
        LuminPackSerializer.Deserialize(bytes, ref list);
        return new WeakReference<ImmutableList<int>>(list);
    }
}
#endif
