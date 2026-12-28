using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LuminPack.Option;
using LuminPack;
using LuminPack.Core;
using LuminPack.Attribute;
using System.Runtime.InteropServices;
using LuminPack.Utility;
using LuminPack.Security;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises multi-segment loads with shared memory and unpublished replacement storage.</summary>
public sealed class SequenceLoadSafetyTest
{
    /// <summary>Later segments must see the original data through reuse, in-place growth and relocation.</summary>
    /// <param name="size">The size of each original half.</param>
    /// <param name="repeat">The number of times the swapped halves are requested.</param>
    [Theory]
    [InlineData(3, 1)]
    [InlineData(9000, 2)]
    [InlineData(16000, 4)]
    public void ReorderedSegmentsKeepTheirOriginalBytes(int size, int repeat)
    {
        using var owner = new LuminBufferWriter(true);
        var memory = ((IBufferWriter<byte>)owner).GetMemory(2 * size).Slice(0, 2 * size);
        memory.Span[..size].Fill(1);
        memory.Span[size..].Fill(2);
        owner.Advance(memory.Length);
        var first = new Segment(ReadOnlyMemory<byte>.Empty);
        var last = first;
        for (int i = 0; i < repeat; i++)
            last = last.Append(memory[size..]).Append(memory[..size]);
        var source = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
        var expected = source.ToArray();
        owner.LoadSequence(in source);
        Assert.True(owner.GetSpan().SequenceEqual(expected));
        Assert.False(owner.GetFullSpan()[expected.Length..].ContainsAnyExcept((byte)0));
    }

    /// <summary>A gap in running indices cannot publish unwritten bytes or discard existing storage.</summary>
    [Fact]
    public void InconsistentSequenceDoesNotPublishAnUninitializedSuffix()
    {
        using var owner = new LuminBufferWriter(true);
        int capacity = owner.TotalLength;
        owner.LoadSpan([42]);
        var first = new Segment(new byte[] { 1 });
        var last = first.Append(new byte[] { 2 }, gap: capacity * 3);
        var source = new ReadOnlySequence<byte>(first, 0, last, 1);
        Assert.Throws<InvalidDataException>(() => owner.LoadSequence(source));
        Assert.Equal(0, owner.CurrentIndex);
        Assert.Equal(capacity, owner.TotalLength);
        Assert.Equal(42, owner.GetFullSpan()[0]);
        owner.LoadSequence(new ReadOnlySequence<byte>(new byte[] { 3, 4 }));
        Assert.True(owner.GetSpan().SequenceEqual(new byte[] { 3, 4 }));
    }

    /// <summary>A segment that may refer to a slice of another writer's storage.</summary>
    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        /// <summary>Retains the supplied memory without copying it.</summary>
        /// <param name="memory">The segment contents.</param>
        public Segment(ReadOnlyMemory<byte> memory) => Memory = memory;

        /// <summary>Appends a segment with an optional inconsistency in its logical offset.</summary>
        /// <param name="memory">The next segment contents.</param>
        /// <param name="gap">The number of missing bytes.</param>
        /// <returns>The appended segment.</returns>
        public Segment Append(ReadOnlyMemory<byte> memory, int gap = 0)
        {
            var next = new Segment(memory) { RunningIndex = RunningIndex + Memory.Length + gap };
            Next = next;
            return next;
        }
    }
}

/// <summary>Checks exclusive writer ownership across cache maintenance and release.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class WriterLeaseSafetyTest
{
    /// <summary>Returning on another thread must never publish a disposed writer.</summary>
    [Fact]
    public void ClearingLocalCacheCannotDisposeAnotherThreadsRental()
    {
        const int rounds = 2000;
        using var barrier = new Barrier(2);
        LuminBufferWriter? lease = null;
        bool disposed = false;
        LuminBufferWriterPool.ClearThreadLocalCache();
        var worker = new Thread(() =>
        {
            for (int i = 0; i < rounds; i++)
            {
                barrier.SignalAndWait();
                LuminBufferWriterPool.Return(lease!);
                barrier.SignalAndWait();
                var next = LuminBufferWriterPool.Rent();
                disposed |= next._disposed;
                LuminBufferWriterPool.Return(next);
                LuminBufferWriterPool.ClearThreadLocalCache();
            }
        });
        worker.Start();
        for (int i = 0; i < rounds; i++)
        {
            lease = LuminBufferWriterPool.Rent();
            barrier.SignalAndWait();
            LuminBufferWriterPool.ClearThreadLocalCache();
            barrier.SignalAndWait();
        }
        worker.Join();
        Assert.False(disposed);
    }

    /// <summary>Disposal is terminal, while releasing storage alone permits another rental.</summary>
    [Fact]
    public void DisposedWriterCannotAcquireAnotherPin()
    {
        var writer = new LuminBufferWriter(true);
        writer.ResetAndRelease();
        Assert.False(writer.GetFullSpan().IsEmpty);
        writer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { writer.GetFullSpan(); });
        Assert.Throws<ObjectDisposedException>(() => { writer.LoadSpan([1]); });
        Assert.Throws<ObjectDisposedException>(() => { ((System.Buffers.IBufferWriter<byte>)writer).GetMemory(); });
        writer.Dispose();
        Assert.Equal(0, writer.TotalLength);
    }
}

/// <summary>Checks occupied reference slots and malformed string records.</summary>
public class AuditSafetyRegressionTest
{
#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Only an actual wide tag zero may dispatch the registered reader for zero.</summary>
    [Fact]
    public void RegisteredWideUnionHeadersPreserveTagZero()
    {
        int calls = 0;
        LuminPackSerializer.Register<AuditWideRoot, AuditWideCase>(0,
            static (ref LuminPackWriter writer, ref AuditWideRoot value) => { },
            (ref LuminPackReader reader, ref AuditWideRoot value) => { calls++; value = new AuditWideCase(); },
            static (ref LuminPackJsonWriter writer, ref AuditWideRoot value) => { },
            static (ref LuminPackJsonReader reader, ref AuditWideRoot value) => { });
        byte[] record = [255, 255, 255, 255, 0];
        AuditWideRoot? target = null;
        Assert.Equal(record.Length, LuminPackSerializer.Deserialize(record, ref target));
        Assert.IsType<AuditWideCase>(target);
        for (int marker = 251; marker <= byte.MaxValue; marker++)
        {
            record[4] = (byte)marker;
            Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(record, ref target));
        }
        Assert.Equal(1, calls);
    }
#endif

    /// <summary>Retains the aligned span through collection and preserves data when moving to larger pooled storage.</summary>
    [Fact]
    public void BufferWriterKeepsEachRentalAlignedAcrossCompaction()
    {
        using var owner = new LuminBufferWriter(useFirstBuffer: true);
        int initialCapacity = owner.TotalLength;
        for (int run = 0; run < 2; run++)
        {
            ref byte first = ref MemoryMarshal.GetReference(owner.DangerousGetBuffer());
            nint address = Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref first);
            Assert.Equal((nint)0, address & 63);

            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Assert.Equal(address, Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref first));

            if (run == 0)
            {
                first = 0x5A;
                owner.Advance(1);
                owner.EnsureCapacity(initialCapacity * 4);
            }
        }

        Assert.Equal(new byte[] { 0x5A }, owner.GetSpan().ToArray());
        Assert.True(owner.TotalLength >= initialCapacity * 4);
    }

    /// <summary>Replaces the full payload and clears unused bytes after in-place and relocating growth.</summary>
    /// <param name="length">The replacement payload length.</param>
    [Theory]
    [InlineData(46_000)]
    [InlineData(71_000)]
    public void ReplacementSpanInitializesGrownWindow(int length)
    {
        using var owner = new LuminBufferWriter(useFirstBuffer: true);
        var state = new object();
        owner.ReaderState.AddObjectReference(0, state);
        owner.WriterState.TrackReference(state);
        owner.DangerousGetBuffer().Fill(0xA5);
        owner.CompleteWrite(3);

        byte[] replacement = new byte[length];
        new Random(length).NextBytes(replacement);
        owner.LoadSpan(replacement);

        Assert.Equal(length, owner.CurrentIndex);
        Assert.True(owner.GetSpan().SequenceEqual(replacement));
        Assert.True(owner.TotalLength > length);
        Assert.Equal(-1, owner.DangerousGetBuffer()[length..].IndexOfAnyExcept((byte)0));
        Assert.Same(state, owner.ReaderState.GetObjectReference(0));
        Assert.Equal(~0, owner.WriterState.TrackReference(state));
    }

    /// <summary>Checks a single wide stack item from a sliced input and preserves the reused stack on a partial read.</summary>
    [Fact]
    public void RawSingletonConcurrentStackKeepsWideValueAndCursor()
    {
        var item = new Guid("506f350a-5081-4421-89d8-82f34467dc63");
        var source = new ConcurrentStack<Guid>(new[] { item });
        byte[] encoded = LuminPackSerializer.Serialize(source);
        byte[] sliced = new byte[encoded.Length + 4];
        encoded.CopyTo(sliced, 3);
        var target = new ConcurrentStack<Guid>(new[] { Guid.Empty, Guid.Empty });
        var original = target;

        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(sliced.AsSpan(3, encoded.Length - 1), ref target));
        Assert.Same(original, target);
        Assert.Equal(new[] { Guid.Empty, Guid.Empty }, target!.ToArray());

        Assert.Equal(encoded.Length, LuminPackSerializer.Deserialize(sliced.AsSpan(3), ref target));
        Assert.Same(original, target);
        Assert.Equal(new[] { item }, target!.ToArray());
    }

    /// <summary>Preserves the existing wide node and validates a sliced input before changing any nodes.</summary>
    [Fact]
    public void RawLinkedListReuseChecksWindowBeforeResizing()
    {
        var firstValue = new Guid("29f887ef-5741-42f9-8c56-cca5963dcac9");
        var secondValue = new Guid("6e35ab18-b09d-49cc-81c0-53597aeb6e8e");
        var target = new LinkedList<Guid>(new[] { Guid.Empty });
        var original = target;
        var firstNode = target.First;
        byte[] encoded = LuminPackSerializer.Serialize(new LinkedList<Guid>(new[] { firstValue, secondValue }));
        byte[] sliced = new byte[encoded.Length + 4];
        encoded.CopyTo(sliced, 3);

        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(sliced.AsSpan(3, encoded.Length - 1), ref target));
        Assert.Same(original, target);
        Assert.Equal(new[] { Guid.Empty }, target!.ToArray());

        Assert.Equal(encoded.Length, LuminPackSerializer.Deserialize(sliced.AsSpan(3), ref target));
        Assert.Same(original, target);
        Assert.Same(firstNode, target!.First);
        Assert.Equal(new[] { firstValue, secondValue }, target.ToArray());

        var surplus = target.Last;
        byte[] shorter = LuminPackSerializer.Serialize(new LinkedList<Guid>(new[] { secondValue }));
        Assert.Equal(shorter.Length, LuminPackSerializer.Deserialize(shorter, ref target));
        Assert.Same(firstNode, target!.First);
        Assert.Null(surplus!.List);
        Assert.Equal(new[] { secondValue }, target.ToArray());
    }

    /// <summary>Preserves the cursor and published prefix across each owned writer threshold check.</summary>
    /// <param name="entry">The current-cursor check, explicit-index check or safe advance.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OwnedWriterThresholdGrowthRefreshesTheWindow(int entry)
    {
        using var owner = new LuminBufferWriter(useFirstBuffer: true);
        byte[] prefix = [11, 17, 23];
        owner.LoadSpan(prefix);
        var writer = new LuminPackWriter(owner);
        int initialCapacity = writer.Buffer.Length;
        int threshold = checked((int)writer.BufferCheckLimit);

        switch (entry)
        {
            case 0:
                writer.Position = threshold;
                writer.CheckBuffer();
                break;
            case 1:
                Assert.Equal(threshold, writer.CheckBuffer(threshold));
                break;
            default:
                writer.AdvanceSafe(threshold - writer.Position);
                break;
        }

        int position = entry == 1 ? prefix.Length : threshold;
        Assert.Equal(position, writer.Position);
        Assert.True(writer.Buffer.Length > initialCapacity);
        Assert.True(writer.BufferCheckLimit > (uint)threshold);
        Assert.Equal(prefix, writer.Buffer[..prefix.Length].ToArray());

        writer.Write((byte)0xA5);
        Assert.Equal(position + 1, writer.Position);
        Assert.Equal((byte)0xA5, owner.DangerousGetBuffer()[position]);
    }

    /// <summary>Rejects incomplete dynamic payload destinations before copying or resetting the source.</summary>
    /// <param name="capacity">The destination's logical capacity.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(63)]
    public void BufferPayloadCopyChecksDestinationBeforeWriting(int capacity)
    {
        using var source = new LuminBufferWriter(true);
        byte[] payload = Enumerable.Repeat((byte)0x42, 64).ToArray();
        source.LoadSpan(payload);
        byte[] guarded = Enumerable.Repeat((byte)0xCC, 128).ToArray();
        Span<byte> destination = guarded.AsSpan(16, capacity);
        var writer = new LuminPackWriter(ref destination);
        bool rejected = false;
        try { source.WriteToAndReset(ref writer); }
        catch (Exception error)
        {
            Assert.StartsWith("Span out of range", error.Message);
            rejected = true;
        }
        Assert.True(rejected, "An incomplete payload destination was accepted.");
        Assert.All(guarded, value => Assert.Equal((byte)0xCC, value));
        Assert.Equal(0, writer.Position);
        Assert.Equal(payload, source.GetSpan().ToArray());
    }

    /// <summary>Grows at the published append position before copying and resets the source only after success.</summary>
    [Fact]
    public void BufferPayloadCopyGrowsBeforeAppending()
    {
        using var source = new LuminBufferWriter(true);
        using var destination = new LuminBufferWriter(true);
        byte[] payload = Enumerable.Range(0, 70_000).Select(index => (byte)index).ToArray();
        source.LoadSpan(payload);
        destination.LoadSpan(new byte[] { 11, 17, 23 });
        var writer = new LuminPackWriter(destination);
        source.WriteToAndReset(ref writer);
        destination.CompleteWrite(writer.Position);
        Assert.Equal(payload.Length + 3, writer.Position);
        Assert.Equal(new byte[] { 11, 17, 23 }, destination.GetSpan().Slice(0, 3).ToArray());
        Assert.Equal(payload, destination.GetSpan().Slice(3).ToArray());
        Assert.Equal(0, source.CurrentIndex);
    }

    /// <summary>Rejects compressed frames whose output width disagrees with the collection before touching reusable storage.</summary>
    /// <param name="decodedBytes">The forged frame's otherwise valid output width.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(12)]
    public void CompressedCollectionRequiresExactDecodedWidth(int decodedBytes)
    {
        byte[] compressed = LuminCompressor.Compress(new byte[decodedBytes]);
        byte[] record = new byte[8 + compressed.Length];
        BitConverter.GetBytes(2).CopyTo(record, 0);
        BitConverter.GetBytes(compressed.Length).CopyTo(record, 4);
        compressed.CopyTo(record, 8);
        int[] existing = { 1729, 8128 };
        int[]? target = existing;
        Assert.Throws<System.IO.InvalidDataException>(() => LuminPackReader.Read(record, ref target, 0, true, true));
        Assert.Same(existing, target);
        Assert.Equal(new[] { 1729, 8128 }, target);
        target = null;
        Assert.Throws<System.IO.InvalidDataException>(() => LuminPackReader.Read(record, ref target, 0, true, true));
        Assert.Null(target);
        Assert.Throws<System.IO.InvalidDataException>(() => ReadCompressedSpan(record, existing));
        Assert.Equal(new[] { 1729, 8128 }, existing);
    }
    /// <summary>Reads a compressed raw record into a caller-owned span.</summary>
    /// <param name="record">The complete encoded record.</param><param name="storage">The destination allocation.</param>
    private static void ReadCompressedSpan(byte[] record, int[] storage)
    {
        Span<int> target = storage;
        LuminPackReader.Read(record, ref target, 0, true, true);
    }
    /// <summary>Prevents platform jobs from silently exercising another architecture or SIMD width.</summary>
    [Fact]
    public void RequestedHardwareIsActuallySelected()
    {
        string architecture = Environment.GetEnvironmentVariable("LUMINPACK_REQUIRE_ARCH");
        if (!string.IsNullOrEmpty(architecture))
            Assert.Equal(architecture, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());
        if (Environment.GetEnvironmentVariable("LUMINPACK_REQUIRE_AVX2") == "1")
            Assert.True(System.Runtime.Intrinsics.X86.Avx2.IsSupported);
        if (Environment.GetEnvironmentVariable("LUMINPACK_REQUIRE_SSSE3") == "1")
            Assert.True(System.Runtime.Intrinsics.X86.Ssse3.IsSupported);
        if (Environment.GetEnvironmentVariable("LUMINPACK_REQUIRE_AVX512") == "1")
        {
            Assert.True(System.Runtime.Intrinsics.X86.Avx512BW.IsSupported);
            Assert.True(System.Runtime.Intrinsics.Vector512.IsHardwareAccelerated);
        }
    }
    /// <summary>Positive recorded character counts require exact, strict UTF-8 decoding on every target.</summary>
    [Fact]
    public void Utf8LengthRecordsRejectMalformedBytesAndCounts()
    {
        Assert.ThrowsAny<Exception>(() => ReadUtf8(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 65 }));
        Assert.ThrowsAny<Exception>(() => ReadUtf8(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0, 255 }));
        Assert.Equal("\uD83D\uDE00", ReadUtf8(new byte[] { 4, 0, 0, 0, 2, 0, 0, 0, 240, 159, 152, 128 }));
    }

    /// <summary>Reads one pinned UTF-8 record, including on pointer-cursor compatibility targets.</summary>
    /// <param name="bytes">The length-prefixed record.</param>
    /// <returns>The decoded text.</returns>
    private static string ReadUtf8(byte[] bytes)
    {
        using (bytes.AsMemory().Pin())
        {
            ReadOnlySpan<byte> span = bytes.AsSpan(0, bytes.Length);
            var reader = new LuminPackReader(ref span);
            return reader.Read<LuminPackUtf8LengthOptions>((string?)null)!;
        }
    }
    /// <summary>Strict UTF-8 JSON must reject invalid raw bytes in consumed and skipped tokens.</summary>
    /// <param name="escaped">Whether the malformed token also contains an escaped newline.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictJsonRejectsMalformedUtf8(bool escaped)
    {
        byte[] bytes = escaped ? new byte[] { 34, 255, 92, 110, 34 } : new byte[] { 34, 255, 34 };
        Assert.Throws<FormatException>(() => ReadStrict(bytes));
    }

    /// <summary>Reads one UTF-8 document with the strict profile.</summary>
    /// <param name="bytes">The complete document.</param>
    /// <returns>The decoded string.</returns>
    private static string ReadStrict(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        var reader = new LuminPackJsonReader(ref span, new LuminPackReaderOptionalState());
        reader.Read<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>();
        return reader.Read<string, LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>();
    }

    /// <summary>Packed framework values use their complete known widths, including SDK reference assemblies.</summary>
    [Fact]
    public void PackedGuidPreservesEveryByte()
    {
        var value = new AuditPackedGuid { Tag = 17, Id = new Guid("00112233-4455-6677-8899-aabbccddeeff") };
        byte[] bytes = LuminPackSerializer.Serialize(value);
        Assert.Equal(17, bytes.Length);
        Assert.Equal(value.Id.ToByteArray(), bytes.AsSpan(1).ToArray());
        AuditPackedGuid copy = default;
        LuminPackSerializer.Deserialize(bytes, ref copy);
        Assert.Equal(value.Id, copy.Id);
    }

    /// <summary>Overlapping fields must not inflate the minimum native payload beyond its actual stride.</summary>
    [Fact]
    public void OverlappingTaggedArrayReadsItsOwnOutput()
    {
        var value = new[] { new AuditOverlapping { A = 12345678901234, C = 27 } };
        byte[] bytes = LuminPackSerializer.Serialize(value);
        AuditOverlapping[] copy = null!;
        LuminPackSerializer.Deserialize(bytes, ref copy);
        Assert.Equal(value[0].A, copy[0].A);
        Assert.Equal(value[0].C, copy[0].C);
    }

    /// <summary>A rejected tag does not resize or overwrite an existing target array.</summary>
    [Fact]
    public void TaggedValidationPrecedesReuseAllocation()
    {
        var value = new[] { new AuditOverlapping { A = 19, C = 3 }, new AuditOverlapping { A = 20, C = 4 } };
        byte[] bytes = LuminPackSerializer.Serialize(value);
        bytes[4] = 255;
        var original = new[] { new AuditOverlapping { A = 42 } };
        var copy = original;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref copy));
        Assert.Same(original, copy);
        Assert.Equal(42, copy[0].A);
    }
    /// <summary>An empty map must not resolve the default key.</summary>
    [Fact]
    public void EmptyMapRejectsDefaultKey()
    {
        var map = new LuminCircleReferenceMap<uint, object>();
        Assert.False(map.TryGetValue(0, out _));
        Assert.False(map.ContainsKey(0));
        Assert.False(map.Remove(0));
        Assert.Equal(0, map.Count);
        Assert.ThrowsAny<Exception>(() => new LuminPackReaderOptionalState().GetObjectReference(0));
    }

    /// <summary>Removing an entry invalidates every lookup and cannot decrement the count again.</summary>
    [Fact]
    public void RemovedEntryCannotBeReadOrRemovedAgain()
    {
        var map = new LuminCircleReferenceMap<int, string>();
        map.Add(7, "previous");
        Assert.True(map.Remove(7));
        Assert.False(map.TryGetValue(7, out _));
        Assert.False(map.ContainsKey(7));
        Assert.False(map.Remove(7));
        Assert.Equal(0, map.Count);
        ref string value = ref map.GetValueRefOrAddDefault(7, out bool exists);
        Assert.False(exists);
        value = "current";
        Assert.True(map.TryGetValue(7, out string restored));
        Assert.Equal("current", restored);
        Assert.Equal(1, map.Count);
    }

    /// <summary>Deleting the first candidate cannot allow a duplicate still stored in the second table.</summary>
    [Fact]
    public void DeletedCandidateDoesNotHideAnExistingKey()
    {
        var map = new LuminCircleReferenceMap<int, string>(8);
        map.Add(1, "first");
        map.Add(9, "second");
        Assert.True(map.Remove(1));
        Assert.False(map.TryAdd(9, "duplicate"));
        Assert.Equal(1, map.Count);
        Assert.True(map.TryGetValue(9, out var value));
        Assert.Equal("second", value);
    }
}

#if LUMINPACK_NEXT_GENERATOR
/// <summary>A wide Union with one statically reserved case.</summary>
[LuminPackable, LuminPackWideTag, LuminPackUnion(17, typeof(AuditWideCase))]
public abstract partial class AuditWideRoot { }

/// <summary>A concrete case for the registered reader to return.</summary>
[LuminPackable]
public sealed partial class AuditWideCase : AuditWideRoot { }
#endif

/// <summary>A packed record containing opaque framework storage.</summary>
[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
public struct AuditPackedGuid
{
    public byte Tag;
    public Guid Id;
}

/// <summary>An explicit union whose logical field widths exceed its native stride.</summary>
[LuminPackable, StructLayout(LayoutKind.Explicit)]
public struct AuditOverlapping
{
    [FieldOffset(0)] public long A;
    [FieldOffset(0)] public long B;
    [FieldOffset(8)] public byte C;
}
