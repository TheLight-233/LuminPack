#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks reference envelopes around positional records that otherwise admit a single reservation.</summary>
public sealed class ReferenceTrackedCollectionTest
{
    /// <summary>Exercises both first occurrences and back references in the owned binary writer.</summary>
    [Fact]
    public void InlineListFieldsDoNotBypassReferenceHeaders()
    {
        var item = new Entry { Number = 137, Text = "first", Values = new() { 1, 2, 3 } };
        var input = new List<Entry?> { item, null, item };
        var expected = LuminPackSerializer.Serialize(input.ToArray());

        IList<Entry?> list = input;
        var listBytes = LuminPackSerializer.Serialize(list);
        Assert.Equal(expected, listBytes);
        list = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(listBytes, ref list));
        Check(list);

        IReadOnlyList<Entry?> readOnly = input;
        var readOnlyBytes = LuminPackSerializer.Serialize(readOnly);
        Assert.Equal(expected, readOnlyBytes);
        readOnly = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(readOnlyBytes, ref readOnly));
        Check(readOnly);

        IEnumerable<Entry?> sequence = input;
        var sequenceBytes = LuminPackSerializer.Serialize(sequence);
        Assert.Equal(expected, sequenceBytes);
        sequence = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(sequenceBytes, ref sequence));
        Check(sequence);

        ICollection<Entry?> collection = input;
        var collectionBytes = LuminPackSerializer.Serialize(collection);
        Assert.Equal(expected, collectionBytes);
        collection = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(collectionBytes, ref collection));
        Check(collection);

        IReadOnlyCollection<Entry?> view = input;
        var viewBytes = LuminPackSerializer.Serialize(view);
        Assert.Equal(expected, viewBytes);
        view = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(viewBytes, ref view));
        Check(view);

        Stack<Entry?> stack = new(input);
        var stackBytes = LuminPackSerializer.Serialize(stack);
        Assert.Equal(expected, stackBytes);
        stack = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(stackBytes, ref stack));
        Check(stack);

        static void Check(IEnumerable<Entry?> sequence)
        {
            var entries = sequence.ToArray();
            Assert.Equal(3, entries.Length);
            var first = Assert.IsType<Entry>(entries[0]);
            Assert.Null(entries[1]);
            Assert.Same(first, entries[2]);
            Assert.Equal(137, first.Number);
            Assert.Equal("first", first.Text);
            Assert.Equal(new[] { 1, 2, 3 }, first.Values);
        }
    }

    /// <summary>Only the first definition may claim a retained object shared by multiple old slots.</summary>
    /// <param name="count">The number of distinct definitions before a repeated id and a null.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(129)]
    public void RefillSplitsAndRejoinsAliases(int count)
    {
        var shared = new Entry { Number = -1 };
        var joined = LuminPackSerializer.Serialize(Enumerable.Repeat(shared, count + 2).ToArray());
        var slots = LuminPackSerializer.Deserialize<Entry?[]>(joined);
        var original = slots;
        var retained = slots[0];
        Assert.All(slots, item => Assert.Same(retained, item));

        var separate = new Entry?[count + 2];
        for (int i = 0; i < count; ++i)
            separate[i] = new Entry { Number = i, Text = i.ToString(), Values = [i] };
        separate[^2] = separate[count - 1];
        var bytes = LuminPackSerializer.Serialize(separate);
        for (int pass = 0; pass < 2; ++pass)
        {
            LuminPackSerializer.Deserialize(bytes, ref slots);
            Assert.Same(original, slots);
            Assert.Same(retained, slots[0]);
            for (int i = 0; i < count; ++i)
            {
                var item = Assert.IsType<Entry>(slots[i]);
                Assert.Equal(i, item.Number);
                Assert.Equal(i.ToString(), item.Text);
                Assert.Equal(i, Assert.Single(item.Values));
            }
            Assert.Same(slots[count - 1], slots[^2]);
            Assert.Null(slots[^1]);
            LuminPackSerializer.Deserialize(joined, ref slots);
            Assert.All(slots, item => Assert.Same(retained, item));
        }
    }

    /// <summary>A versioned list must split previously aliased slots without overwriting the earlier definition.</summary>
    [Fact]
    public void VersionedListClaimsEachRetainedReferenceOnce()
    {
        var shared = new VersionedItem { Number = 42 };
        var slots = new List<VersionedItem?> { shared, shared, null };
        var first = new VersionedItem { Number = 11 };
        var second = new VersionedItem { Number = 22 };
        var bytes = LuminPackSerializer.Serialize(new List<VersionedItem?> { first, second, first });
        LuminPackSerializer.Deserialize(bytes, ref slots);
        Assert.Same(shared, slots[0]);
        Assert.Equal(11, shared.Number);
        Assert.NotSame(shared, slots[1]);
        Assert.Equal(22, slots[1]?.Number);
        Assert.Same(shared, slots[2]);
    }

    /// <summary>Checks both id widths, split retained aliases and subsequent back references.</summary>
    [Fact]
    public void ShortDefinitionsKeepDistinctAndSharedIdsAcrossTheByteBoundary()
    {
        var records = Enumerable.Range(0, 131).Select(i => new VersionedItem { Number = i }).ToList();
        var input = new List<VersionedItem?>(records) { null, records[127], records[128] };
        byte[] bytes = LuminPackSerializer.Serialize(input);
        var shared = new VersionedItem { Number = -1 };
        var target = Enumerable.Repeat<VersionedItem?>(shared, input.Count).ToList();
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Same(shared, target[0]);
        Check(target);
        Check(LuminPackSerializer.Deserialize<List<VersionedItem?>>(bytes)!);

        static void Check(List<VersionedItem?> values)
        {
            for (int i = 0; i < 131; ++i)
                Assert.Equal(i, values[i]?.Number);
            Assert.Null(values[131]);
            Assert.Same(values[127], values[132]);
            Assert.Same(values[128], values[133]);
        }
    }

    /// <summary>A short record stages its scalar prefix and string before publishing the receiver and cursor.</summary>
    /// <param name="reuse">Whether a retained object is available for the second definition.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortDefinitionCommitsOnlyAfterTheLastField(bool reuse)
    {
        Span<byte> storage = new byte[512];
        var writer = new LuminPackWriter(ref storage, new LuminPackWriterOptionalState());
        var first = new TaggedText { Number = 1, Text = "first" };
        var second = new TaggedText { Number = -2, Text = "second", Stamp = long.MaxValue };
        writer.Write(first);
        int boundary = writer.Position;
        writer.Write(second);
        Assert.Equal(0, storage[boundary + 4]);

        for (int end = boundary; end <= writer.Position; ++end)
        {
            ReadOnlySpan<byte> input = storage[..end];
            var state = new LuminPackReaderOptionalState();
            var reader = new LuminPackReader(ref input, state);
            TaggedText? initial = null;
            reader.Read(ref initial);
            Assert.Equal(boundary, reader.Position);
            Assert.Equal(1, reader.EnterVersionScope());
            var retained = new TaggedText { Number = 7, Text = "old", Stamp = -3 };
            TaggedText? value = reuse ? retained : null;
            Exception? failure = null;
            try { reader.Read(ref value); }
            catch (Exception error) { failure = error; }

            Assert.Equal(1, reader.EnterVersionScope());
            Assert.Same(initial, state.GetObjectReference(0));
            if (end != writer.Position)
            {
                Assert.NotNull(failure);
                Assert.Equal(boundary, reader.Position);
                Assert.Same(reuse ? retained : null, value);
                Assert.Equal(7, retained.Number);
                Assert.Equal("old", retained.Text);
                Assert.Equal(-3, retained.Stamp);
                if (end >= boundary + 2)
                {
                    var shell = Assert.IsType<TaggedText>(state.GetObjectReference(1));
                    if (reuse) Assert.Same(retained, shell);
                    else Assert.Null(shell.Text);
                }
                continue;
            }
            Assert.Null(failure);
            Assert.Equal(end, reader.Position);
            Assert.Same(value, state.GetObjectReference(1));
            if (reuse) Assert.Same(retained, value);
            Assert.Equal(second.Number, value!.Number);
            Assert.Equal(second.Text, value.Text);
            Assert.Equal(second.Stamp, value.Stamp);
        }
    }

    /// <summary>Reused slots must split by definition and rejoin by id across the compact id boundary.</summary>
    [Fact]
    public void RecursiveDefinitionsKeepEachCycleAndReuseOnlyOneAlias()
    {
        var graph = Enumerable.Range(0, 130).Select(i => new Link { Value = i }).ToArray();
        for (int i = 0; i < graph.Length; i += 2)
        {
            graph[i].Next = graph[i + 1];
            graph[i + 1].Next = graph[i];
        }
        var retained = new Link { Value = -1 };
        retained.Next = retained;
        var slots = Enumerable.Repeat(retained, graph.Length).ToArray();
        byte[] bytes = LuminPackSerializer.Serialize(graph);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref slots));
        Assert.Same(retained, slots[0]);
        for (int i = 0; i < slots.Length; ++i)
        {
            Assert.Equal(i, slots[i].Value);
            Assert.Same(slots[i ^ 1], slots[i].Next);
        }
    }

    [ThreadStatic]
    private static byte[]? s_initializationInput;

    /// <summary>Checks the member count after a type initializer can observe and change the input.</summary>
    [Fact]
    public void FixedDefinitionRechecksTheMarkerAfterTypeInitialization()
    {
        var bytes = new byte[] { 1, 0, 1, 19, 0, 0, 0 };
        ReadOnlySpan<byte> input = bytes;
        var state = new LuminPackReaderOptionalState();
        var reader = new LuminPackReader(ref input, state);
        InitializingEntry? target = null;
        Exception? failure = null;
        s_initializationInput = bytes;
        try { reader.Read(ref target); }
        catch (Exception error) { failure = error; }
        finally { s_initializationInput = null; }
        Assert.Equal(2, bytes[2]);
        Assert.IsType<InvalidDataException>(failure);
        Assert.Equal(3, reader.Position);
        Assert.Null(target);
        Assert.Equal(0, Assert.IsType<InitializingEntry>(state.GetObjectReference(0)).Value);
    }

    /// <summary>A record with implicit instance construction and an observable first use.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed class InitializingEntry
    {
        /// <summary>Changes the member count during shell registration.</summary>
        static InitializingEntry()
        {
            if (s_initializationInput is { } bytes)
                bytes[2] = 2;
        }

        /// <summary>A fixed field after the marker.</summary>
        public int Value;
    }

    /// <summary>Checks the published cursor, registration and receiver at each fixed definition boundary.</summary>
    [Theory]
    [InlineData(0u)]
    [InlineData(128u)]
    [InlineData(65536u)]
    public void FixedDefinitionReadsKeepTheCheckedPrefix(uint id)
    {
        Span<byte> bytes = new byte[32];
        var writer = new LuminPackWriter(ref bytes);
        writer.WriteObjectHeader(3);
        writer.WriteVarInt(id);
        int marker = writer.Position;
        writer.WriteObjectHeader(3);
        writer.Write((byte)7);
        writer.Write(-4123456789000L);
        writer.Write(57);
        int end = writer.Position;
        writer.WriteObjectReferenceId(id);
        foreach (bool reuse in new[] { false, true })
        {
            for (int size = marker; size <= end; size++)
            {
                ReadOnlySpan<byte> input = bytes[..(size == end ? writer.Position : size)];
                var state = new LuminPackReaderOptionalState();
                var reader = new LuminPackReader(ref input, state);
                var previous = reuse ? new SpacedEntry { Kind = 9, Stamp = 41, Count = 8 } : null;
                SpacedEntry? target = previous;
                Exception? error = null;
                try { reader.Read(ref target); }
                catch (Exception failure) { error = failure; }
                if (size < end)
                {
                    Assert.NotNull(error);
                    Assert.Equal(Math.Min(marker + 1, size), reader.Position);
                    Assert.Same(previous, target);
                    if (size == marker)
                        Assert.ThrowsAny<Exception>(() => state.GetObjectReference(id));
                    else
                    {
                        var shell = Assert.IsType<SpacedEntry>(state.GetObjectReference(id));
                        if (reuse)
                            Assert.Same(previous, shell);
                        Assert.Equal(reuse ? 9 : 0, shell.Kind);
                        Assert.Equal(reuse ? 41 : 0, shell.Stamp);
                        Assert.Equal(reuse ? 8 : 0, shell.Count);
                    }
                    continue;
                }

                Assert.Null(error);
                Assert.Equal(end, reader.Position);
                if (reuse)
                    Assert.Same(previous, target);
                Assert.Same(target, state.GetObjectReference(id));
                Assert.Equal(7, target!.Kind);
                Assert.Equal(-4123456789000L, target.Stamp);
                Assert.Equal(57, target.Count);
                SpacedEntry? link = null;
                reader.Read(ref link);
                Assert.Same(target, link);
                Assert.Equal(writer.Position, reader.Position);
            }
        }
    }

    /// <summary>Distinguishes inner null, mismatched count and duplicate registration on a full buffer.</summary>
    [Fact]
    public void FixedDefinitionErrorsKeepRegistrationOrder()
    {
        foreach (byte inner in new byte[] { 255, 2, 3 })
        {
            var bytes = new byte[16];
            bytes[0] = 3;
            bytes[2] = inner;
            ReadOnlySpan<byte> input = bytes;
            var state = new LuminPackReaderOptionalState();
            var prior = new SpacedEntry();
            if (inner == 3)
                state.AddObjectReference(0, prior);
            var reader = new LuminPackReader(ref input, state);
            SpacedEntry? target = null;
            Exception? error = null;
            try { reader.Read(ref target); }
            catch (Exception failure) { error = failure; }
            Assert.NotNull(error);
            Assert.Null(target);
            Assert.Equal(inner == 2 ? 3 : 2, reader.Position);
            if (inner == 255)
            {
                Assert.IsType<FormatException>(error);
                Assert.ThrowsAny<Exception>(() => state.GetObjectReference(0));
            }
            else if (inner == 2)
            {
                Assert.IsType<InvalidDataException>(error);
                Assert.IsType<SpacedEntry>(state.GetObjectReference(0));
            }
            else
                Assert.Same(prior, state.GetObjectReference(0));
        }
    }

    /// <summary>Compares a tracked span with its individual element writers, including the next collection in the same scope.</summary>
    /// <param name="firstId">The next id before either collection starts.</param>
    /// <param name="slack">The available space relative to the worst-case reservation.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(126, 0)]
    [InlineData(126, -1)]
    [InlineData(65534, 0)]
    public void TrackedWindowsKeepTheOuterIdentityTable(int firstId, int slack)
    {
        using var actualState = new LuminPackWriterOptionalState();
        using var expectedState = new LuminPackWriterOptionalState();
        for (int i = 0; i < firstId; i++)
        {
            var prior = new object();
            actualState.TrackReference(prior);
            expectedState.TrackReference(prior);
        }
        var rows = Enumerable.Range(0, 37).Select(i => new FixedEntry
        {
            Kind = (byte)i, Stamp = -17L * i, Active = (i & 1) != 0
        }).ToArray();
        rows[3] = null!;
        rows[4] = rows[2];
        rows[5] = rows[0];
        var list = Enumerable.Reverse(rows).ToList();
        list[0] = new FixedEntry { Stamp = long.MaxValue };
        // Two member markers, at most five id bytes, and ten bytes of direct fields.
        int room = sizeof(int) + 17 * rows.Length + slack;
        byte[] actual = new byte[room + 2];
        byte[] expected = new byte[room + 2];
        expected.AsSpan().Fill(0xcc);
        actual.AsSpan().Fill(0xcc);
        for (int pass = 0; pass != 2; pass++)
        {
            Span<byte> target = actual.AsSpan(1, room);
            Span<byte> control = expected.AsSpan(1, room);
            var writer = new LuminPackWriter(ref target, actualState);
            var reference = new LuminPackWriter(ref control, expectedState);
            reference.WriteCollectionHeader(rows.Length);
            if (pass == 0)
            {
                foreach (var row in rows) reference.Write(row);
                LuminPackSerializer.Serialize(ref writer, in rows);
            }
            else
            {
                foreach (var row in list) reference.Write(row);
                LuminPackSerializer.Serialize(ref writer, in list);
            }
            Assert.Equal(reference.Position, writer.Position);
            Assert.Equal(expected, actual);
            Assert.Same(actualState, writer.Options);
            Assert.Equal(~firstId, actualState.TrackReference(rows[0]));
            Assert.Equal(~(firstId + 2), actualState.TrackReference(rows[2]));
        }
        Assert.Equal(~(firstId + rows.Length - 3), actualState.TrackReference(list[0]));
    }

    /// <summary>Null slots leave the context lazy and short output publishes only earlier items.</summary>
    [Fact]
    public void TrackedWindowPreservesLazyStateAndShortOutput()
    {
        Span<byte> data = stackalloc byte[1024];
        var writer = new LuminPackWriter(ref data);
        var empty = new FixedEntry?[32];
        LuminPackSerializer.Serialize(ref writer, in empty);
        Assert.Null(writer.Options);
        Assert.Equal(36, writer.Position);
        for (int i = sizeof(int); i < writer.Position; i++)
            Assert.Equal(LuminPackCode.NullObject, data[i]);

        using var state = new LuminPackWriterOptionalState();
        var item = new FixedEntry { Kind = 17 };
        var rows = new FixedEntry?[32];
        rows[1] = item;
        data.Fill(0xcc);
        Span<byte> shortOutput = data[..(sizeof(int) + 1 + 16)];
        writer = new LuminPackWriter(ref shortOutput, state);
        Exception? failure = null;
        try { LuminPackSerializer.Serialize(ref writer, in rows); }
        catch (Exception error) { failure = error; }
        Assert.NotNull(failure);
        Assert.Equal(sizeof(int) + 1, writer.Position);
        Assert.Equal(LuminPackCode.NullObject, data[sizeof(int)]);
        Assert.Equal(~0, state.TrackReference(item));
        foreach (byte value in data[writer.Position..])
            Assert.Equal(0xcc, value);
    }

    /// <summary>Checks both positional markers, each id width and the scalar fallback for nonadjacent fields.</summary>
    [Fact]
    public void FixedDefinitionsPreserveHeadersAndIdentityAcrossIdWidths()
    {
        using var state = new LuminPackWriterOptionalState();
        Span<byte> bytes = stackalloc byte[64];
        Span<byte> expected = stackalloc byte[64];
        int next = 0;
        foreach (int id in new[] { 0, 127, 128, 65535, 65536 })
        {
            while (next < id)
            {
                state.TrackReference(new object());
                next++;
            }
            var item = new FixedEntry { Kind = 5, Stamp = -1234567890123L, Active = true };
            bytes.Fill(0xcc);
            var writer = new LuminPackWriter(ref bytes, state);
            writer.Write(item);
            writer.Write(item);
            next++;

            var reference = new LuminPackWriter(ref expected);
            reference.WriteObjectHeader(3);
            reference.WriteVarInt((uint)id);
            reference.WriteObjectHeader(3);
            reference.Write(item.Kind);
            reference.Write(item.Stamp);
            reference.Write(item.Active);
            reference.WriteObjectReferenceId((uint)id);
            Assert.Equal(reference.Position, writer.Position);
            Assert.True(bytes[..writer.Position].SequenceEqual(expected[..reference.Position]));
            Assert.Equal(0xcc, bytes[writer.Position]);
            Assert.Equal(~id, state.TrackReference(item));
        }
    }

    /// <summary>The reservation precedes every store even if the first id would fit in one byte.</summary>
    [Fact]
    public void FixedDefinitionRejectsShortStorageBeforeWriting()
    {
        using var state = new LuminPackWriterOptionalState();
        Span<byte> bytes = stackalloc byte[16];
        bytes.Fill(0xcc);
        var writer = new LuminPackWriter(ref bytes, state);
        var item = new FixedEntry();
        Exception? failure = null;
        try { writer.Write(item); }
        catch (Exception error) { failure = error; }
        Assert.NotNull(failure);
        Assert.Equal(0, writer.Position);
        foreach (byte value in bytes)
            Assert.Equal(0xcc, value);
        Assert.Equal(~0, state.TrackReference(item));
    }

    /// <summary>An active definition uses its own id even when the parent and child have the same scalar values.</summary>
    [Fact]
    public void RecursiveWritesKeepTheRegisteredOwnerAcrossIdWidths()
    {
        using var state = new LuminPackWriterOptionalState();
        for (int i = 0; i < 127; i++)
            Assert.Equal(i, state.TrackReference(new object()));

        var child = new Link { Value = 7 };
        child.Next = child;
        var root = new Link { Value = 7, Next = child };
        Span<byte> bytes = stackalloc byte[64];
        var writer = new LuminPackWriter(ref bytes, state);
        writer.Write(root);
        writer.Write(child);
        root.Next = root;
        writer.Write(root);
        Assert.True(bytes[..writer.Position].SequenceEqual(Convert.FromHexString(
            "027F0207000000028580000207000000FA858000FA858000FA7F")));
        Assert.Equal(129, state.TrackReference(new object()));

        state.Reset();
        writer.Position = 0;
        writer.Write(root);
        Assert.True(bytes[..writer.Position].SequenceEqual(Convert.FromHexString("02000207000000FA00")));
    }

    /// <summary>Failed recursive lookups retain the registered shell without publishing the incomplete definition.</summary>
    [Fact]
    public void RecursiveBackReferenceConsumesOnlyCompleteIdComponents()
    {
        Span<byte> storage = new byte[32];
        var writer = new LuminPackWriter(ref storage);
        writer.WriteObjectHeader(2);
        writer.WriteVarInt(0u);
        writer.WriteObjectHeader(2);
        writer.Write(21);
        int start = writer.Position;
        writer.WriteObjectReferenceId(128);

        for (int end = start; end <= writer.Position; ++end)
        {
            ReadOnlySpan<byte> input = storage[..end];
            var state = new LuminPackReaderOptionalState();
            state.AddObjectReference(128, new object());
            var reader = new LuminPackReader(ref input, state);
            Link? value = null;
            Exception? failure = null;
            try { reader.Read(ref value); }
            catch (Exception error) { failure = error; }

            Assert.NotNull(failure);
            if (end == writer.Position)
                Assert.IsType<InvalidDataException>(failure);
            Assert.Equal(end == writer.Position ? end : Math.Min(end, start + 2), reader.Position);
            Assert.Null(value);
            var shell = Assert.IsType<Link>(state.GetObjectReference(0));
            Assert.Equal(21, shell.Value);
            Assert.Null(shell.Next);
        }
    }

    /// <summary>Checks marker and id widths, exact tails, failed conversions and lazy reference state.</summary>
    [Fact]
    public void ReferenceHeadersMatchComponentReads()
    {
        byte[] bytes = [19, 0, 0, 157, 255, 1, 0, 8, 2, 0, 0];
        foreach (bool hasState in new[] { false, true })
        {
            for (int marker = 0; marker <= byte.MaxValue; marker++)
            {
                bytes[1] = (byte)marker;
                bytes[2] = 127;
                Compare(bytes, hasState);
            }
            foreach (byte marker in new byte[] { 0, 249, LuminPackCode.ReferenceId, LuminPackCode.NullObject })
            {
                bytes[1] = marker;
                for (int tag = 0; tag <= byte.MaxValue; tag++)
                {
                    bytes[2] = (byte)tag;
                    Compare(bytes, hasState);
                    if (tag is 0 or 127 or >= 128 and <= 135)
                        for (int end = 1; end < bytes.Length; end++)
                            Compare(bytes.AsSpan(0, end), hasState);
                }
            }
        }

        // Keep invalid cursors inside the backing array so only the reader window is out of bounds.
        byte[] storage = new byte[20];
        foreach (int position in new[] { -4, -1, 8, 9 })
        {
            var expected = Decode(storage.AsSpan(4, 8), true, false, position);
            Assert.NotNull(expected.Error);
            Assert.Equal(position, expected.Position);
            Assert.Equal(expected, Decode(storage.AsSpan(4, 8), true, true, position));
        }

        static void Compare(ReadOnlySpan<byte> input, bool hasState) =>
            Assert.Equal(Decode(input, hasState, false), Decode(input, hasState, true));

        static (byte Marker, uint Id, int Position, bool State, Type? Error, string? Message) Decode(
            ReadOnlySpan<byte> input, bool hasState, bool combined, int position = 1)
        {
            var reader = new LuminPackReader(ref input, hasState ? new LuminPackReaderOptionalState() : null);
            reader.Cursor = ref System.Runtime.CompilerServices.Unsafe.Add(ref reader.Cursor, position);
            try
            {
                uint id = 0;
                byte marker;
                if (combined)
                    marker = reader.ReadReferenceHeader(out id);
                else if (reader.TryReadObjectHead(out marker))
                {
                    if (marker > LuminPackCode.ReferenceId)
                        throw new FormatException("Invalid object reference header.");
                    if (marker == LuminPackCode.ReferenceId)
                        _ = reader.OptionState;
                    id = reader.ReadVarIntUInt32();
                }
                return (marker, id, reader.Position, reader.Options != null, null, null);
            }
            catch (Exception error)
            {
                return (0, 0, reader.Position, reader.Options != null, error.GetType(), error.Message);
            }
        }
    }

    /// <summary>Direct reads consume complete header components, then publish only a validated reference.</summary>
    [Fact]
    public void DirectReferencesCheckTheIdAndTypeBeforePublication()
    {
        var retained = new Entry { Number = 1 };
        var other = new Entry { Number = 2 };
        var state = new LuminPackReaderOptionalState();
        state.AddObjectReference(0, new object());
        state.AddObjectReference(127, retained);
        state.AddObjectReference(128, other);
        state.AddObjectReference(65536, retained);
        foreach (uint id in new uint[] { 0, 1, 127, 128, 65536 })
        {
            Span<byte> storage = new byte[8];
            var writer = new LuminPackWriter(ref storage);
            writer.Write((byte)23);
            writer.WriteObjectReferenceId(id);
            for (int size = 1; size <= writer.Position; ++size)
            {
                ReadOnlySpan<byte> input = storage[..size];
                var reader = new LuminPackReader(ref input, state);
                reader.Advance(1);
                Entry? target = retained;
                Exception? failure = null;
                try { reader.Read(ref target); }
                catch (Exception error) { failure = error; }

                if (size == writer.Position && id >= 127)
                {
                    Assert.Null(failure);
                    Assert.Same(id == 128 ? other : retained, target);
                }
                else
                {
                    Assert.NotNull(failure);
                    if (size == writer.Position && id == 0)
                        Assert.IsType<InvalidDataException>(failure);
                    Assert.Same(retained, target);
                }
                Assert.Equal(size == writer.Position ? size : Math.Min(size, 3), reader.Position);
                Assert.Same(state, reader.Options);
            }
        }
    }

    /// <summary>A tracked definition whose wire offsets need not be the runtime offsets.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed class SpacedEntry
    {
        /// <summary>Identifies the category.</summary>
        public byte Kind;

        /// <summary>A wide field at an unaligned wire offset.</summary>
        public long Stamp;

        /// <summary>The trailing scalar.</summary>
        public int Count;
    }

    /// <summary>Uses a field order that can differ from the runtime layout.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed class FixedEntry
    {
        /// <summary>The leading byte.</summary>
        public byte Kind;

        /// <summary>A wider field after the byte.</summary>
        public long Stamp;

        /// <summary>The final marker.</summary>
        public bool Active;
    }

    /// <summary>Stores an ordinary scalar and a tracked link to another definition.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed class Link
    {
        /// <summary>Identifies the node.</summary>
        public int Value;

        /// <summary>The next node or a back reference.</summary>
        public Link? Next;
    }

    /// <summary>Mixes a fixed prefix with variable text and a fixed suffix.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
    public sealed class TaggedText
    {
        /// <summary>The scalar prefix.</summary>
        [LuminPackOrder(0)] public int Number;

        /// <summary>The variable field.</summary>
        [LuminPackOrder(1)] public string? Text;

        /// <summary>The trailing scalar.</summary>
        [LuminPackOrder(2)] public long Stamp;
    }

    /// <summary>Tracks the identity of a version-tolerant value.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
    public sealed class VersionedItem
    {
        /// <summary>Distinguishes independent definitions in the same input.</summary>
        [LuminPackOrder(0)] public int Number;
    }

    /// <summary>Combines identity tracking with inline scalar, string and list storage.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed partial class Entry
    {
        /// <summary>The scalar prefix.</summary>
        public int Number;

        /// <summary>The text field.</summary>
        public string Text = string.Empty;

        /// <summary>The reservable raw list.</summary>
        public List<int> Values = new();
    }
}
#endif
