using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Option;
using Xunit;

/// <summary>Verifies the isolated proposal's scalar destination selection and input boundaries.</summary>
public sealed class ScalarStorageReuseTest
{
#if NET8_0_OR_GREATER
    /// <summary>Checks fresh, retained and replaced arrays at exact payload boundaries.</summary>
    [Fact]
    public void RawArraysCheckTheWholePayloadBeforeSelectingStorage()
    {
        foreach (int count in new[] { 0, 1, 2, 3, 4, 5, 8, 9, 16, 17, 129, 2048, 8192 })
        {
            var source = Enumerable.Range(0, count).Select(i => long.MinValue + i * 29L).ToArray();
            var bytes = LuminPackSerializer.Serialize(source);
            var pair = new byte[1 + bytes.Length * 2];
            bytes.CopyTo(pair, 1);
            bytes.CopyTo(pair, bytes.Length + 1);
            ReadOnlySpan<byte> input = pair.AsSpan(1);
            var reader = new LuminPack.Core.LuminPackReader(ref input);
            long[]? target = null;
            reader.ReadRawArray(ref target, count);
            Assert.Equal(source, target);
            Assert.Equal(bytes.Length, reader.Position);
            var retained = target!;
            Array.Clear(retained);
            reader.ReadRawArray(ref target, count);
            Assert.Same(retained, target);
            Assert.Equal(source, target);
            Assert.Equal(bytes.Length * 2, reader.Position);
            if (count == 0)
                Assert.Same(Array.Empty<long>(), target);

            long[]? other = new long[count + 1];
            var previous = other;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref other));
            Assert.NotSame(previous, other);
            Assert.Equal(source, other);

            int first = count <= 17 ? 0 : bytes.Length - 1;
            for (int length = first; length < bytes.Length; length++)
            {
                Reject(bytes.AsSpan(0, length), count, int.MaxValue, 0);
                Reject(bytes.AsSpan(0, length), count + 1, 0, 0);
            }
            if (count != 0)
                Reject(bytes, count, count - 1, sizeof(int));
        }

        foreach (int count in new[] { -2, int.MinValue, int.MaxValue, 1 << 30 })
            Reject(BitConverter.GetBytes(count), 1, int.MaxValue, 0);

        ReadOnlySpan<byte> marker = BitConverter.GetBytes(-1);
        var nullReader = new LuminPack.Core.LuminPackReader(ref marker);
        long[]? result = [11];
        nullReader.ReadRawArray(ref result, 0);
        Assert.Null(result);
        Assert.Equal(sizeof(int), nullReader.Position);

        static void Reject(ReadOnlySpan<byte> input, int length, int maximum, int position)
        {
            var reader = new LuminPack.Core.LuminPackReader(ref input);
            long[]? target = Enumerable.Repeat(41L, length).ToArray();
            var original = target;
            Exception? failure = null;
            try { reader.ReadRawArray(ref target, maximum); }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(position, reader.Position);
            Assert.Same(original, target);
            Assert.All(original, item => Assert.Equal(41L, item));
        }
    }
#endif

    /// <summary>Verifies null ref targets receive a checked fresh list and subsequent reads retain identity.</summary>
    [Fact]
    public void FreshListsRequireTheCompletePayload()
    {
        foreach (int count in new[] { 0, 1, 8, 17, 257 })
        {
            var values = Enumerable.Range(0, count).Select(i => long.MinValue + i).ToList();
            var bytes = LuminPackSerializer.Serialize(values);
            List<long>? target = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
            Assert.Null(target);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.NotNull(target);
            Assert.Equal(values, target);
            var identity = target;
            target.Add(97);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Same(identity, target);
            Assert.Equal(values, target);
        }
    }

    /// <summary>Checks both creation paths, count framing and version changes on raw list reads.</summary>
    [Fact]
    public void RawListRecordsConsumeOnlyTheirCheckedBytes()
    {
        foreach (int count in new[] { 0, 1, 8, 33, 129, 2048, 4096, 8192 })
        {
            var source = Enumerable.Range(0, count).Select(i => i * 7919 - 1).ToList();
            byte[] bytes = LuminPackSerializer.Serialize(source);
            byte[] pair = new byte[1 + bytes.Length * 2];
            bytes.CopyTo(pair, 1);
            bytes.CopyTo(pair, 1 + bytes.Length);
            var target = LuminPackSerializer.Deserialize<List<int>>(bytes);
            Assert.Equal(source, target);
            Assert.Equal(count, target!.Capacity);

            List<int>? allocated = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(pair.AsSpan(1), ref allocated));
            Assert.Equal(source, allocated);
            Assert.Equal(count, allocated!.Capacity);
            var original = allocated;
            var iterator = allocated.GetEnumerator();
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(pair.AsSpan(1 + bytes.Length, bytes.Length - 1), ref allocated));
            Assert.Same(original, allocated);
            Assert.Equal(source, allocated);
            Assert.Equal(count != 0, iterator.MoveNext());
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(pair.AsSpan(1 + bytes.Length), ref allocated));
            Assert.Same(original, allocated);
            Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
        }

        foreach (int count in new[] { -2, int.MinValue, int.MaxValue, 1 << 30 })
        {
            byte[] header = BitConverter.GetBytes(count);
            List<int>? list = new() { 37 };
            var identity = list;
            var iterator = list.GetEnumerator();
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(header, ref list));
            Assert.Same(identity, list);
            Assert.True(iterator.MoveNext());
            Assert.Equal(37, iterator.Current);
            IList<int>? blank = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(header, ref blank));
            Assert.Null(blank);
        }
    }

    /// <summary>Publishes exact growth after a complete record while preserving identity and invalidating old enumerators.</summary>
    [Fact]
    public void RawListGrowthReplacesOnlyTheBackingArray()
    {
        foreach (int count in new[] { 1, 2, 3, 4, 8, 17, 64, 1025, 8192 })
        {
            var source = Enumerable.Range(0, count).Select(i => int.MinValue + 23 * i).ToList();
            byte[] record = LuminPackSerializer.Serialize(source);
            byte[] input = new byte[record.Length + 2];
            record.CopyTo(input, 1);
            input[^1] = 91;
            foreach (int capacity in new[] { 0, count / 2, count - 1 })
            {
                var target = new List<int>(capacity);
                for (int i = 0; i < capacity; i++)
                    target.Add(i + 37);
                var original = target;
                var iterator = original.GetEnumerator();
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(input.AsSpan(1, record.Length - 1), ref target));
                Assert.Same(original, target);
                Assert.Equal(capacity, original.Capacity);
                Assert.Equal(Enumerable.Range(37, capacity), original);
                Assert.Equal(capacity > 0, iterator.MoveNext());

                Assert.Equal(record.Length, LuminPackSerializer.Deserialize(input.AsSpan(1), ref target));
                Assert.Same(original, target);
                Assert.Equal(count, original.Capacity);
                Assert.Equal(source, original);
                Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
                Assert.Equal(91, input[^1]);
                original.Add(37);
                Assert.Equal(37, original[^1]);
            }
        }

        List<int> derived = new DerivedList { 7 };
        var originalDerived = derived;
        var expanded = Enumerable.Range(1, 13).ToList();
        var wire = LuminPackSerializer.Serialize(expanded);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref derived));
        Assert.Same(originalDerived, derived);
        Assert.Equal(expanded, derived);
    }

    /// <summary>Reads unaligned records from reused list storage without disturbing bytes beyond the new count.</summary>
    [Fact]
    public void ConcreteListsReadOverlappingStorage()
    {
        Span<byte> empty = default;
        var reader = new LuminPack.Core.LuminPackReader(ref empty);
        foreach (int count in new[] { 0, 1, 4, 8, 9, 16, 17, 24, 31, 32, 33, 64, 127, 128, 129, 1024 })
        {
            int[] source = Enumerable.Range(0, count).Select(i => i * 7919 - 257).ToArray();
            byte[] record = LuminPackSerializer.Serialize(source);
            foreach (int offset in new[] { 0, 1, 4, 13 })
            foreach (int previous in new[] { count / 2, count, count + 8 })
            {
                int[] storage = reader.CreateFreshListArray<int>(count + 8, out var list);
                list.RemoveRange(previous, list.Count - previous);
                var original = list;
                var iterator = list.GetEnumerator();
                Span<byte> bytes = MemoryMarshal.AsBytes(storage.AsSpan());
                bytes.Fill(0xAD);
                record.CopyTo(bytes.Slice(offset));
                byte[] expected = bytes.ToArray();
                MemoryMarshal.AsBytes(source.AsSpan()).CopyTo(expected);
                Assert.Equal(record.Length, LuminPackSerializer.Deserialize(bytes.Slice(offset, record.Length), ref list));
                Assert.Same(original, list);
                Assert.Equal(storage.Length, list.Capacity);
                Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
                Assert.Equal(source, list);
                Assert.True(bytes.SequenceEqual(expected));
            }
        }
    }

    /// <summary>Checks the capacity, initial references and subsequent version transitions of fresh list storage.</summary>
    [Fact]
    public void InitialListStorageContainsOnlyDefaultItems()
    {
        Span<byte> span = default;
        var reader = new LuminPack.Core.LuminPackReader(ref span);
        foreach (int length in new[] { 0, 1, 2, 8, 63, 4097 })
        {
            var storage = reader.CreateFreshListArray<string>(length, out var list);
            Assert.Equal(length, list.Count);
            Assert.Equal(length, list.Capacity);
            Assert.Equal(length, storage.Length);
            Assert.All(storage, item => Assert.Null(item));
            if (length > 0)
            {
                storage[length - 1] = "tail";
                Assert.Equal("tail", list[length - 1]);
            }
            var iterator = list.GetEnumerator();
            list.Add("new");
            Assert.Throws<InvalidOperationException>(() => iterator.MoveNext());
            Assert.Equal("new", list[^1]);
        }
        Assert.Equal(0, reader.Position);
    }

    /// <summary>Checks unchanged raw bits across the supported scalar storage widths.</summary>
    [Fact]
    public void FrameworkWidthsKeepTheirCompleteRawPayload()
    {
        CheckWidth<byte>([0, 255, 17], static (ReadOnlySpan<byte> bytes, ref IEnumerable<byte> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<short>([short.MinValue, -1, short.MaxValue], static (ReadOnlySpan<byte> bytes, ref IEnumerable<short> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<int>([int.MinValue, 0, int.MaxValue], static (ReadOnlySpan<byte> bytes, ref IEnumerable<int> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<long>([long.MinValue, -1, long.MaxValue], static (ReadOnlySpan<byte> bytes, ref IEnumerable<long> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<Vector3>([new(1, -2, 3), new(4, 5, -6)], static (ReadOnlySpan<byte> bytes, ref IEnumerable<Vector3> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<decimal>([decimal.MinValue, 1.0000000000000000000000000001m, decimal.MaxValue], static (ReadOnlySpan<byte> bytes, ref IEnumerable<decimal> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<Matrix3x2>([Matrix3x2.Identity, new(1, 2, 3, 4, 5, 6)], static (ReadOnlySpan<byte> bytes, ref IEnumerable<Matrix3x2> value) => LuminPackSerializer.Deserialize(bytes, ref value));
        CheckWidth<Matrix4x4>([Matrix4x4.Identity, Matrix4x4.CreateScale(137)], static (ReadOnlySpan<byte> bytes, ref IEnumerable<Matrix4x4> value) => LuminPackSerializer.Deserialize(bytes, ref value));
    }

    /// <summary>Reads a concrete generated sequence entry.</summary>
    /// <typeparam name="T">The closed raw framework scalar.</typeparam>
    /// <param name="bytes">The complete input window.</param>
    /// <param name="value">The selected destination storage.</param>
    /// <returns>The consumed record width.</returns>
    private delegate int ReadSequence<T>(ReadOnlySpan<byte> bytes, ref IEnumerable<T> value);

    /// <summary>Builds an independent raw fixture and checks array identity, bits and count transitions.</summary>
    /// <typeparam name="T">The raw framework scalar.</typeparam>
    /// <param name="values">The complete nonempty raw payload.</param>
    /// <param name="read">The concrete generated read operation.</param>
    private static void CheckWidth<T>(T[] values, ReadSequence<T> read) where T : unmanaged
    {
        ReadOnlySpan<byte> payload = MemoryMarshal.AsBytes(values.AsSpan());
        byte[] bytes = new byte[sizeof(int) + payload.Length];
        WireBytes.Write<int>(bytes, values.Length);
        payload.CopyTo(bytes.AsSpan(sizeof(int)));
        T[] storage = new T[values.Length];
        IEnumerable<T> target = storage;
        Assert.Equal(bytes.Length, read(bytes, ref target));
        Assert.Same(storage, target);
        Assert.True(payload.SequenceEqual(MemoryMarshal.AsBytes(storage.AsSpan())));
        Assert.Equal(4, read(new byte[4], ref target));
        Assert.Empty(target);
        Assert.Equal(4, read([255, 255, 255, 255], ref target));
        Assert.Null(target);
    }

    /// <summary>Never observes an existing custom memory manager while selecting scalar storage.</summary>
    [Fact]
    public void MemoryManagerRemainsUnobserved()
    {
        using var manager = new UnobservedManager();
        Memory<int> target = manager.View();
        Memory<int> source = new[] { 3, 5, 7 };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Equal(source.ToArray(), target.ToArray());
        Assert.Equal(0, manager.Observations);
        Assert.Equal(new[] { 101, 103, 107 }, manager.Items);
    }
    /// <summary>Checks exact List and array destinations through all profiles.</summary>
    [Fact]
    public void ExactInterfaceStorageRetainsIdentity()
    {
        CheckInterfaces<LuminPackUtf8LengthOptions>();
        CheckInterfaces<LuminPackUtf8TokenOptions>();
        CheckInterfaces<LuminPackUtf16LengthOptions>();
        CheckInterfaces<LuminPackUtf16TokenOptions>();
    }

    /// <summary>Runs every selected interface family with changed contents and complete widths.</summary>
    /// <typeparam name="TOptions">The unchanged compile-time binary profile.</typeparam>
    private static void CheckInterfaces<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        IList<int> source = new List<int> { 3, 5, 7 };
        byte[] bytes = LuminPackSerializer.Serialize<IList<int>, TOptions>(source);
        IEnumerable<int> sequence = new int[3];
        ICollection<int> collection = new List<int> { 101 };
        IList<int> list = new List<int> { 103 };
        IReadOnlyList<int> readOnlyList = new int[3];
        IReadOnlyCollection<int> readOnlyCollection = new List<int> { 107 };
        object[] original = [sequence, collection, list, readOnlyList, readOnlyCollection];
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<IEnumerable<int>, TOptions>(bytes, ref sequence));
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ICollection<int>, TOptions>(bytes, ref collection));
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<IList<int>, TOptions>(bytes, ref list));
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<IReadOnlyList<int>, TOptions>(bytes, ref readOnlyList));
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<IReadOnlyCollection<int>, TOptions>(bytes, ref readOnlyCollection));
        object[] actual = [sequence, collection, list, readOnlyList, readOnlyCollection];
        for (int i = 0; i < actual.Length; i++)
        {
            Assert.Same(original[i], actual[i]);
            Assert.Equal(source, (IEnumerable<int>)actual[i]);
        }
    }

    /// <summary>Publishes a complete, exact-capacity list for fresh scalar list interfaces.</summary>
    [Fact]
    public void RawListInterfacesPublishCompleteStorage()
    {
        foreach (int count in new[] { 0, 1, 8, 9, 17, 32, 33, 64, 128, 129, 1023, 1024, 1025,
            3071, 3072, 3073, 4095, 4096, 4097, 6144, 8175, 8176, 8177, 8191, 8192, 8193 })
        {
            int[] source = Enumerable.Range(0, count).Select(i => ~i).ToArray();
            byte[] data = LuminPackSerializer.Serialize(source);
            IList<int>? target = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(data.AsSpan(0, data.Length - 1), ref target));
            Assert.Null(target);
            Assert.Equal(data.Length, LuminPackSerializer.Deserialize(data, ref target));
            var list = Assert.IsType<List<int>>(target);
            Assert.Equal(count, list.Capacity);
            Assert.Equal(source, list);
            var enumerator = list.GetEnumerator();
            Assert.Equal(data.Length, LuminPackSerializer.Deserialize(data, ref target));
            Assert.Same(list, target);
            Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
            list.Add(37);
            Assert.Equal(37, list[^1]);
        }
    }

    /// <summary>Preserves exact mutable slice offsets and surrounding storage.</summary>
    [Fact]
    public void MutableSlicesKeepOffsetsAndCanaries()
    {
        Memory<int> source = new[] { 11, 13, 17 };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        int[] storage = [101, 0, 0, 0, 103];
        Memory<int> memory = storage.AsMemory(1, 3);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref memory));
        Assert.True(MemoryMarshal.TryGetArray((ReadOnlyMemory<int>)memory, out var slice));
        Assert.Same(storage, slice.Array);
        Assert.Equal(1, slice.Offset);
        Assert.Equal(new[] { 101, 11, 13, 17, 103 }, storage);
        ArraySegment<int> segment = new(storage, 1, 3);
        byte[] segmentBytes = LuminPackSerializer.Serialize(new ArraySegment<int>(new[] { 19, 23, 29 }));
        Assert.Equal(segmentBytes.Length, LuminPackSerializer.Deserialize(segmentBytes, ref segment));
        Assert.Same(storage, segment.Array);
        Assert.Equal(1, segment.Offset);
        Assert.Equal(new[] { 101, 19, 23, 29, 103 }, storage);
    }

    /// <summary>Checks exact, truncated and overlapping raw stack windows before publishing their size.</summary>
    [Fact]
    public void RawStackRecordsOnlyPublishCompleteDisjointPayloads()
    {
        foreach (int count in new[] { 1, 2, 3, 4, 32, 33, 64, 96, 128, 129, 1024, 4096, 4097 })
        {
            var values = Enumerable.Range(0, count).Select(i => i * 7919 - 47).ToArray();
            var source = new Stack<int>(values);
            var record = LuminPackSerializer.Serialize(source);
            Assert.Equal(source, LuminPackSerializer.Deserialize<Stack<int>>(record));
            var target = new Stack<int>(count);
            var slots = LuminPack.Code.LuminPackCollectionAccess.PrepareStackRefill(target, count);
            if (slots.IsEmpty)
                continue;

            slots.Fill(-1);
            var alias = MemoryMarshal.AsBytes(slots);
            var overlap = new LuminPack.Core.LuminPackReader(ref alias);
            Assert.False(LuminPack.Code.LuminPackCollectionAccess.TryReadStackStorage(ref overlap, target, count));
            Assert.Equal(0, overlap.Position);
            Assert.Empty(target);
            Assert.ThrowsAny<Exception>(() => Read(target, record, count, record.Length - 1));
            Assert.Empty(target);
            foreach (int slot in slots)
                Assert.Equal(-1, slot);

            Assert.True(Read(target, record, count, record.Length));
            Assert.Equal(source, target);
        }

        static bool Read(Stack<int> stack, byte[] record, int count, int length)
        {
            var input = record.AsSpan(sizeof(int), length - sizeof(int));
            var reader = new LuminPack.Core.LuminPackReader(ref input);
            return LuminPack.Code.LuminPackCollectionAccess.TryReadStackStorage(ref reader, stack, count);
        }
    }

    /// <summary>Checks short copies, aligned body tails and overlap in both directions against a snapshot copy.</summary>
    [Fact]
    public void RawSpanReadsTolerateUnalignedOverlap()
    {
        var lengths = Enumerable.Range(0, 514).Concat(new[] { 1023, 1024, 1025 })
            .Concat(Enumerable.Range(4095, 130)).Concat(new[] { 8192, 16383, 16384, 16385 });
        foreach (int length in lengths)
        {
            // Try every partial overlap and both disjoint boundaries for the shortest copies.
            IEnumerable<int> shifts = length <= 16
                ? Enumerable.Range(-length - 1, length * 2 + 3)
                : new[] { -33, -16, -7, -1, 0, 1, 15, 16, 31, length, length + 1 };
            foreach (int displacement in shifts)
            {
                const int source = 39;
                int destination = source + displacement;
                byte[] storage = Enumerable.Range(0, 2 * length + 80).Select(i => unchecked((byte)(i * 43 + (i >> 8)))).ToArray();
                byte[] expected = (byte[])storage.Clone();
                storage.AsSpan(source, length).CopyTo(expected.AsSpan(destination));
                ReadOnlySpan<byte> input = storage.AsSpan(source, length);
                var reader = new LuminPack.Core.LuminPackReader(ref input);
                reader.Read<byte>(storage.AsSpan(destination, length));
                Assert.Equal(length, reader.Position);
                Assert.True(expected.AsSpan().SequenceEqual(storage));
            }
        }
    }

    /// <summary>Checks the generated memory and segment owners when a slice overlaps its own wire record.</summary>
    /// <param name="useMemory">Whether to use a mutable memory slice instead of an array segment.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScalarSliceReadsPreserveAliasedBytes(bool useMemory)
    {
        foreach (int length in new[] { 1, 3, 4, 7, 8, 9, 15, 16, 17, 23, 24, 25, 31, 32, 33, 47, 48, 49, 63, 64, 65, 129 })
        {
            int[] values = Enumerable.Range(0, length).Select(i => i * 7001 - 100).ToArray();
            byte[] record = LuminPackSerializer.Serialize(values);
            foreach (int offset in new[] { -17, -4, -1, 0, 1, 4, 17 })
            {
                const int destination = 9;
                int[] storage = Enumerable.Repeat(-11, length + 18).ToArray();
                var wire = MemoryMarshal.AsBytes(storage.AsSpan()).Slice((destination - 1) * sizeof(int) + offset, record.Length);
                record.AsSpan().CopyTo(wire);
                int[] expected = (int[])storage.Clone();
                values.CopyTo(expected, destination);
                if (useMemory)
                {
                    Memory<int> memory = storage.AsMemory(destination, length);
                    Assert.Equal(record.Length, LuminPackSerializer.Deserialize(wire, ref memory));
                    Assert.True(memory.Equals(storage.AsMemory(destination, length)));
                }
                else
                {
                    var segment = new ArraySegment<int>(storage, destination, length);
                    Assert.Equal(record.Length, LuminPackSerializer.Deserialize(wire, ref segment));
                    Assert.Same(storage, segment.Array);
                    Assert.Equal(destination, segment.Offset);
                    Assert.Equal(length, segment.Count);
                }
                Assert.Equal(expected, storage);
            }
        }
    }

    /// <summary>Rejects incomplete scalar payloads before modifying reused destinations.</summary>
    [Fact]
    public void TruncationDoesNotMutateSelectedStorage()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new[] { 3, 5, 7 });
        for (int length = 0; length < bytes.Length; length++)
        {
            int[] storage = [101, 103, 107];
            IEnumerable<int> target = storage;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref target));
            Assert.Same(storage, target);
            Assert.Equal(new[] { 101, 103, 107 }, storage);
            Memory<int> memory = storage;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref memory));
            Assert.Equal(new[] { 101, 103, 107 }, storage);
        }
    }

    /// <summary>Uses fresh storage for different shapes and retains matrix identity for matching shapes.</summary>
    [Fact]
    public void MatrixSelectionChecksEveryDimensionAndLowerBound()
    {
        int[,] source = { { 3, 5 }, { 7, 11 } };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        int[,] matching = new int[2, 2];
        object original = matching;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref matching));
        Assert.Same(original, matching);
        Assert.Equal(source.Cast<int>(), matching.Cast<int>());
        int[,] different = new int[1, 4];
        original = different;
        LuminPackSerializer.Deserialize(bytes, ref different);
        Assert.NotSame(original, different);
        int[,] lowerBounds = (int[,])Array.CreateInstance(typeof(int), [2, 2], [1, 1]);
        original = lowerBounds;
        LuminPackSerializer.Deserialize(bytes, ref lowerBounds);
        Assert.NotSame(original, lowerBounds);
        Assert.Equal(0, lowerBounds.GetLowerBound(0));
        for (int length = 0; length < bytes.Length; length++)
        {
            int[,] target = { { 101, 103 }, { 107, 109 } };
            object old = target;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref target));
            Assert.Same(old, target);
            Assert.Equal(new[] { 101, 103, 107, 109 }, target.Cast<int>());
        }
    }

    /// <summary>A derived List remains an excluded implementation.</summary>
    [Fact]
    public void DerivedListsKeepFreshReplacement()
    {
        IList<int> source = new[] { 3, 5, 7 };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var derived = new DerivedList { 101 };
        IList<int> target = derived;
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.NotSame(derived, target);
        Assert.IsType<List<int>>(target);
        Assert.Equal(101, derived[0]);
    }

    /// <summary>Represents an implementation excluded by the exact framework type gate.</summary>
    private sealed class DerivedList : List<int>;

    /// <summary>Detects observing calls on an excluded memory owner.</summary>
    private sealed class UnobservedManager : MemoryManager<int>
    {
        public readonly int[] Items = [101, 103, 107];
        public int Observations;

        /// <summary>Constructs the view without invoking GetSpan.</summary>
        /// <returns>The existing manager-owned memory.</returns>
        public Memory<int> View() => CreateMemory(Items.Length);

        /// <summary>Records observing span access.</summary>
        /// <returns>The old backing storage.</returns>
        public override Span<int> GetSpan() { Observations++; return Items; }

        /// <summary>Records observing backing-array inspection.</summary>
        /// <param name="segment">The exposed old array.</param>
        /// <returns>Always true for this deliberately observable owner.</returns>
        protected override bool TryGetArray(out ArraySegment<int> segment) { Observations++; segment = new(Items); return true; }

        /// <summary>Rejects observing pin operations.</summary>
        /// <param name="elementIndex">The requested element offset.</param>
        /// <returns>No pin handle is created.</returns>
        public override MemoryHandle Pin(int elementIndex = 0) => throw new InvalidOperationException("The old memory owner must remain unobserved.");

        /// <summary>Rejects unbalanced unpin operations.</summary>
        public override void Unpin() => throw new InvalidOperationException("The old memory owner must remain unobserved.");

        /// <summary>Releases no resources owned outside this test.</summary>
        /// <param name="disposing">Whether disposal was requested explicitly.</param>
        protected override void Dispose(bool disposing) { }
    }
}
