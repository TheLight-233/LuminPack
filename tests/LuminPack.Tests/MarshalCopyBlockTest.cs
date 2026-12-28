using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks exact ranges, dispatch boundaries and managed storage for the public Marshal copier.</summary>
[Collection(nameof(RuntimeStateCollection))]
public class MarshalCopyBlockTest
{
    /// <summary>Checks every short token length, the terminating zero and both sides of the exact output window.</summary>
    /// <param name="reserved">Whether the caller has already reserved the complete record.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Utf16TokenCopiesRespectTheReservedRange(bool reserved)
    {
        var storage = new byte[192];
        var expected = new byte[storage.Length];
        for (int length = 0; length <= 65; length++)
        {
            string value = new string(Enumerable.Range(0, length).Select(i => (char)(0x301 + i * 259)).ToArray());
            int width = (length + 1) * sizeof(char);
            for (int offset = 1; offset <= 32; offset++)
            {
                storage.AsSpan().Fill(0xD7);
                expected.AsSpan().Fill(0xD7);
                MemoryMarshal.AsBytes(value.AsSpan()).CopyTo(expected.AsSpan(offset));
                expected.AsSpan(offset + width - sizeof(char), sizeof(char)).Clear();
                Span<byte> window = storage.AsSpan(offset, width);
                var writer = new LuminPackWriter(ref window);
                writer.Write<LuminPackUtf16TokenOptions>(value, capacityReserved: reserved);
                Assert.Equal(width, writer.Position);
                Assert.True(storage.AsSpan().SequenceEqual(expected));
            }
        }
    }

    /// <summary>Checks unaligned collection writes at every tail and both sides of the bounded vector loop.</summary>
    [Fact]
    public void ReservedCollectionsUseExactlyTheDeclaredWidth()
    {
        var source = new byte[513 + 32];
        var destination = new byte[source.Length + sizeof(int) + 1];
        var expected = new byte[destination.Length];
        new Random(17231).NextBytes(source);
        for (int count = 0; count <= 513; count++)
        for (int offset = 1; offset <= 32; offset++)
        {
            Array.Fill(destination, (byte)0xD7);
            Array.Fill(expected, (byte)0xD7);
            var payload = source.AsSpan(32 - offset, count);
            BitConverter.TryWriteBytes(expected.AsSpan(offset), count);
            payload.CopyTo(expected.AsSpan(offset + sizeof(int)));
            int written = LuminPackWriter.WriteReservedSpan<byte>(ref destination[offset], false, payload);
            Assert.Equal(sizeof(int) + count, written);
            Assert.True(destination.AsSpan().SequenceEqual(expected));
        }
    }

    /// <summary>Checks every changed byte across unaligned comparison groups including overlapping tails.</summary>
    [Fact]
    public void ByteComparisonStaysInsideBothRanges()
    {
        var random = new Random(827);
        var a = new byte[32768 + 57];
        var b = new byte[32768 + 57];
        random.NextBytes(a);
        foreach (int length in Enumerable.Range(0, 514).Concat(new[] { 767, 768, 769, 1000, 4097, 32768 }))
        {
            int offset = 1 + length % 31;
            var first = a.AsSpan(3, length);
            var second = b.AsSpan(offset, length);
            first.CopyTo(second);
            b[offset - 1] = (byte)~a[2];
            b[offset + length] = (byte)~a[length + 3];
            Assert.True(LuminPackMarshal.MemoryCompare(first, second));
            Assert.True(LuminPackMarshal.MemoryCompare(first, first));
            Assert.False(LuminPackMarshal.MemoryCompare(first, b.AsSpan(offset, length + 1)));
            for (int i = 0; i < length; i++)
            {
                second[i] ^= (byte)(1 << (i & 7));
                Assert.False(LuminPackMarshal.MemoryCompare(first, second));
                second[i] ^= (byte)(1 << (i & 7));
            }
        }
    }

    /// <summary>Compares overlapping inputs ending at the array boundary, including every short vector tail.</summary>
    [Fact]
    public void ByteComparisonAcceptsOverlappingSlices()
    {
        foreach (int length in Enumerable.Range(15, 499).Concat(new[] { 1023, 1024 }))
        {
            foreach (int shift in new[] { 1, 3, 7, 13 })
            {
                var bytes = new byte[length + shift];
                Array.Fill(bytes, (byte)0x9b);
                var first = bytes.AsSpan(0, length);
                var last = bytes.AsSpan(shift);
                Assert.True(LuminPackMarshal.MemoryCompare(first, last));
                bytes[^1]++;
                Assert.False(LuminPackMarshal.MemoryCompare(first, last));
                bytes[^1]--;
                bytes[0]++;
                Assert.False(LuminPackMarshal.MemoryCompare(last, first));
            }
        }
    }

    /// <summary>Checks standard XXH3 outputs across all short/long boundaries and unaligned input slices.</summary>
    [Fact]
    public void RefHashKernelsRetainAllLengthBoundaries()
    {
        byte[] input = new byte[8192];
        new Random(73681).NextBytes(input);
        using var digest = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        Span<byte> word = stackalloc byte[8];
        for (int length = 0; length <= 4096; length++)
        for (int offset = 0; offset < 16; offset++)
        {
            var data = input.AsSpan(offset, length);
            ulong hash = LuminPack.Internal.XxHash3.Hash64Utf8(data);
            Assert.Equal(hash, LuminPack.Internal.XxHash3.Hash64(ref MemoryMarshal.GetReference(data), (uint)data.Length));
            WireBytes.WriteUInt64LittleEndian(word, hash);
            digest.AppendData(word);
            var chars = MemoryMarshal.Cast<byte, char>(data.Slice(0, length & ~1));
            Assert.Equal(LuminPack.Internal.XxHash3.Hash64Utf8(MemoryMarshal.AsBytes(chars)),
                LuminPack.Internal.XxHash3.Hash64Utf16(chars));
        }
        // Independently computed with System.IO.Hashing 10.0.13, XxHash3.HashToUInt64 and seed zero.
        Assert.Equal("286B64BC5B07CA994AA38EF7A5CF748D96D3FFC1ED9538CB31F28F26E621A4A8", Convert.ToHexString(digest.GetHashAndReset()));
    }

    /// <summary>Checks independent standard seed-zero vectors for the JSON name length bands.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="expected">The System.IO.Hashing 10.0.13 reference value.</param>
    [Theory]
    [InlineData("", 0x2D06800538D394C2UL)]
    [InlineData("a", 0xE6C632B61E964E1FUL)]
    [InlineData("abc", 0x78AF5F94892F3950UL)]
    [InlineData("Item", 0x6DA5FB32BA7D29CDUL)]
    [InlineData("Count", 0xA89017B09331A439UL)]
    [InlineData("Enabled", 0xB1908C6E6BE576B4UL)]
    [InlineData("Timestamp", 0x4751805ADDEBC0B4UL)]
    [InlineData("DisplayName", 0xDBFB57CBDE200BEAUL)]
    [InlineData("InventoryItemCount", 0x01E85C9D52144266UL)]
    [InlineData("\u540d\u79f0\U0001f680", 0x1843DA27FF5A8226UL)]
    public void NameHashMatchesStandardVectors(string name, ulong expected)
    {
        Assert.Equal(expected, LuminPack.Internal.XxHash3.Hash64Utf8(System.Text.Encoding.UTF8.GetBytes(name)));
    }

    /// <summary>Regresses length-insensitive short hashes and commutative long block accumulation.</summary>
    [Fact]
    public void NameHashDistinguishesRepeatedLengthsAndBlockPermutations()
    {
        Assert.Equal(0x2D06800538D394C2UL, LuminPack.Internal.XxHash3.Hash64(ref Unsafe.NullRef<byte>(), 0));
        var utf8 = new HashSet<ulong>();
        var utf16 = new HashSet<ulong>();
        for (int length = 0; length <= 256; length++)
        {
            string name = new string('a', length);
            Assert.True(utf8.Add(LuminPack.Internal.XxHash3.Hash64Utf8(System.Text.Encoding.UTF8.GetBytes(name))));
            Assert.True(utf16.Add(LuminPack.Internal.XxHash3.Hash64Utf16(name)));
        }
        const string first = "AAAAAAAA11111111BBBBBBBB22222222";
        const string second = "BBBBBBBB22222222AAAAAAAA11111111";
        Assert.NotEqual(LuminPack.Internal.XxHash3.Hash64Utf8(System.Text.Encoding.UTF8.GetBytes(first)),
            LuminPack.Internal.XxHash3.Hash64Utf8(System.Text.Encoding.UTF8.GetBytes(second)));
        Assert.NotEqual(LuminPack.Internal.XxHash3.Hash64Utf16(first), LuminPack.Internal.XxHash3.Hash64Utf16(second));
    }

    /// <summary>Checks every short and long tail against inaccessible pages, including unaligned UTF-16 names.</summary>
    [Fact]
    public void NameHashDoesNotReadOutsideGuardedPages()
    {
        if (!OperatingSystem.IsWindows())
            return;
        int page = Environment.SystemPageSize;
        nint pages = AllocatePages(0, (nuint)page * 3, 0x3000, 0x01);
        try
        {
            Assert.True(pages != 0);
            Assert.True(ProtectPages(pages + page, (nuint)page, 0x04, out _));
            new Random(79231).NextBytes(MemoryMarshal.CreateSpan(ref LuminPackMarshal.RefAt<byte>(pages + page), page));
            Assert.True(ProtectPages(pages + page, (nuint)page, 0x02, out _));
            for (int length = 0; length <= page; length++)
            foreach (bool atEnd in new[] { false, true })
            {
                nint source = atEnd ? pages + page * 2 - length : pages + page;
                var input = MemoryMarshal.CreateReadOnlySpan(ref LuminPackMarshal.RefAt<byte>(source), length);
                Assert.Equal(LuminPack.Internal.XxHash3.Hash64Utf8(input.ToArray()), LuminPack.Internal.XxHash3.Hash64Utf8(input));
                var chars = MemoryMarshal.Cast<byte, char>(input);
                Assert.Equal(LuminPack.Internal.XxHash3.Hash64Utf8(MemoryMarshal.AsBytes(chars)), LuminPack.Internal.XxHash3.Hash64Utf16(chars));
            }
        }
        finally
        {
            if (pages != 0)
                ReleasePages(pages, 0, 0x8000);
        }
    }

    /// <summary>Checks that span conversion retains partial output and legacy malformed-surrogate behavior.</summary>
    [Fact]
    public void SpanMarshalEncodingRetainsFailurePrefixes()
    {
        byte[] bytes = Enumerable.Repeat((byte)0xCD, 12).ToArray();
        Assert.Equal(-1, LuminPackMarshal.GetBytes("a\u00E9".AsSpan(), bytes.AsSpan(2, 2)));
        Assert.Equal((byte)'a', bytes[2]);
        Assert.Equal((byte)0xCD, bytes[3]);
        Assert.Equal(4, LuminPackMarshal.GetBytes("a\uD800b".AsSpan(), bytes.AsSpan(2, 8)));
        Assert.Equal(new byte[] { 97, 239, 191, 189 }, bytes.AsSpan(2, 4).ToArray());
        Assert.Equal((byte)0xCD, bytes[1]);
        Assert.Equal((byte)0xCD, bytes[6]);
        Assert.True(LuminPackMarshal.MemoryCompare(bytes, bytes));
        Assert.False(LuminPackMarshal.MemoryCompare(bytes, bytes.AsSpan(1)));
    }

    /// <summary>Checks all short lengths and source/destination cache-line offsets through both public overloads.</summary>
    [Fact]
    public void ShortCopiesPreserveExactRangesForEveryAlignment()
    {
        var source = AlignedBuffer(512);
        var destination = AlignedBuffer(512);
        new Random(732).NextBytes(source.Slice(0, 512));
        for (int length = 0; length <= 257; length++)
        for (int sourceOffset = 0; sourceOffset < 64; sourceOffset++)
        for (int destinationOffset = 0; destinationOffset < 64; destinationOffset++)
        {
            CheckCopy(destination.Slice(48 + destinationOffset, length + 32), source.Slice(sourceOffset, length));
        }
    }

    /// <summary>Checks the small, native and non-temporal dispatch boundaries with unaligned complete payloads.</summary>
    /// <param name="length">The exact payload byte count.</param>
    [Theory]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    [InlineData(4095)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(16383)]
    [InlineData(16384)]
    [InlineData(16385)]
    [InlineData(32767)]
    [InlineData(32768)]
    [InlineData(32769)]
    [InlineData(65536)]
    [InlineData(1048575)]
    [InlineData(1048576)]
    [InlineData(1048577)]
    [InlineData(4194304)]
    [InlineData(8388608)]
    public void BoundaryCopiesMatchSourceAndPreserveCanaries(int length)
    {
        var source = AlignedBuffer(length + 192);
        var destination = AlignedBuffer(length + 192);
        new Random(length).NextBytes(source.Slice(0, length + 64));
        foreach (int sourceOffset in new[] { 0, 1, 15, 31, 63 })
        foreach (int destinationOffset in new[] { 0, 1, 15, 31, 63 })
        {
            CheckCopy(destination.Slice(48 + destinationOffset, length + 32), source.Slice(sourceOffset, length));
        }
    }

    /// <summary>Checks zero count accepts null references without access.</summary>
    [Fact]
    public void EmptyCopiesDoNotAccessNullStorage()
    {
        LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.NullRef<byte>(), ref Unsafe.NullRef<byte>(), 0);
    }

    /// <summary>Checks medium copy lengths and all destination alignments within a 256-bit vector.</summary>
    [Fact]
    public void MediumCopiesPreserveExactRangesForEveryRemainder()
    {
        var source = AlignedBuffer(2048);
        var destination = AlignedBuffer(2048);
        new Random(431).NextBytes(source.Slice(0, 2048));
        for (int length = 257; length <= 1280; length++)
        foreach (int sourceOffset in new[] { 0, 1, 31, 63 })
        for (int destinationOffset = 0; destinationOffset < 32; destinationOffset++)
        {
            CheckCopy(destination.Slice(48 + destinationOffset, length + 32), source.Slice(sourceOffset, length));
        }
    }

    /// <summary>Checks protected endpoints of both the public copy and the reserved collection writer.</summary>
    [Fact]
    public void CopiesDoNotCrossProtectedPageBoundaries()
    {
        if (!OperatingSystem.IsWindows())
            return;

        const int capacity = 2 * 1024 * 1024;
        int page = Environment.SystemPageSize;
        nint sourcePages = AllocatePages(0, (nuint)capacity + 2 * (nuint)page, 0x3000, 0x01);
        nint destinationPages = AllocatePages(0, (nuint)capacity + 2 * (nuint)page, 0x3000, 0x01);
        try
        {
            Assert.True(sourcePages != 0 && destinationPages != 0, "Unable to reserve guarded test pages.");
            Assert.True(ProtectPages(sourcePages + page, capacity, 0x04, out _));
            Assert.True(ProtectPages(destinationPages + page, capacity, 0x04, out _));
            MemoryMarshal.CreateSpan(ref LuminPackMarshal.RefAt<byte>(sourcePages + page), capacity).Fill(0x73);
            Assert.True(ProtectPages(sourcePages + page, capacity, 0x02, out _));
            RangeCopy publicReference = LuminPackMarshal.CopyBlockUnaligned;

            foreach (int length in new[] { 15, 16, 17, 31, 32, 33, 47, 48, 49, 63, 64, 65, 95, 96, 97, 127, 128, 129, 159, 160, 161, 191, 192, 193, 223, 224, 225, 255, 256, 257, 511, 512, 513, 767, 768, 769, 1023, 1024, 1025, 4095, 4096, 4097, 8191, 8192, 8193, 16383, 16384, 16385, 32767, 32768, 32769, 1048575, 1048576, 1048577 })
            foreach (bool sourceEnd in new[] { false, true })
            foreach (bool destinationEnd in new[] { false, true })
            {
                nint source = sourceEnd ? sourcePages + page + capacity - length : sourcePages + page;
                nint destination = destinationEnd ? destinationPages + page + capacity - length : destinationPages + page;
                CheckGuardedKernel(publicReference, destination, source, length);

                // The payload must still end at the guard when the writer prepends its count.
                nint record = destinationEnd ? destination - sizeof(int) : destination;
                var bytes = MemoryMarshal.CreateSpan(ref LuminPackMarshal.RefAt<byte>(record), length + sizeof(int));
                bytes.Fill(0xA5);
                var payload = MemoryMarshal.CreateReadOnlySpan(ref LuminPackMarshal.RefAt<byte>(source), length);
                ref byte end = ref LuminPackWriter.WriteReservedSpanInline<byte>(ref LuminPackMarshal.RefAt<byte>(record), false, payload);
                Assert.Equal(bytes.Length, (int)Unsafe.ByteOffset(ref LuminPackMarshal.RefAt<byte>(record), ref end));
                Assert.Equal(length, BitConverter.ToInt32(bytes));
                Assert.True(bytes[sizeof(int)..].SequenceEqual(payload));
            }
        }
        finally
        {
            if (sourcePages != 0)
                ReleasePages(sourcePages, 0, 0x8000);
            if (destinationPages != 0)
                ReleasePages(destinationPages, 0, 0x8000);
        }
    }

    /// <summary>Checks compact string widening at both edges of an accessible native page.</summary>
    [Fact]
    public void CompactStringReadsStayInsideGuardedPages()
    {
        if (!OperatingSystem.IsWindows()) return;
        int page = Environment.SystemPageSize;
        nint pages = AllocatePages(0, (nuint)page * 3, 0x3000, 0x01);
        try
        {
            Assert.True(pages != 0, "Unable to reserve guarded test pages.");
            Assert.True(ProtectPages(pages + page, (nuint)page, 0x04, out _));
            for (int length = 1; length <= 16; length++)
            for (int value = 0; value < 256; value++)
            foreach (bool atEnd in new[] { false, true })
            {
                int width = sizeof(int) + length;
                nint record = atEnd ? pages + 2 * page - width : pages + page;
                var input = MemoryMarshal.CreateSpan(ref LuminPackMarshal.RefAt<byte>(record), width);
                WireBytes.WriteInt32LittleEndian(input, (length << 1) | 1);
                char[] chars = new char[length];
                for (int i = 0; i < length; i++)
                    chars[i] = (char)(input[sizeof(int) + i] = (byte)(value + i * 73));
                string expected = new string(chars);
                Assert.Equal(expected, ReadGuardedCompactString(record, width, null));
                Assert.Same(expected, ReadGuardedCompactString(record, width, expected));
                Assert.Equal(expected, ReadGuardedCompactString(record, width, new string('\u0100', length)));
            }
        }
        finally
        {
            if (pages != 0) ReleasePages(pages, 0, 0x8000);
        }
    }

    /// <summary>Reads one complete literal record from its exact native window.</summary>
    /// <param name="record">The beginning of the guarded record.</param>
    /// <param name="width">The complete readable width.</param>
    /// <param name="current">The immutable candidate, if any.</param>
    /// <returns>The decoded or reused string.</returns>
    private static string? ReadGuardedCompactString(nint record, int width, string? current)
    {
        ReadOnlySpan<byte> input = MemoryMarshal.CreateReadOnlySpan(ref LuminPackMarshal.RefAt<byte>(record), width);
        var reader = new global::LuminPack.Core.LuminPackReader(ref input);
        string? result = reader.Read<global::LuminPack.Option.LuminPackUtf16LengthOptions>(current);
        Assert.Equal(width, reader.Position);
        return result;
    }

    /// <summary>Checks large managed sources remain valid while the GC compacts their storage.</summary>
    [Fact]
    public void ManagedRangesRemainValidDuringCompactingGc()
    {
        byte[] source = new byte[1048577];
        byte[] destination = new byte[source.Length + 2];
        byte[] mediumSource = new byte[4095];
        byte[] mediumDestination = new byte[4097];
        new Random(1129).NextBytes(source);
        new Random(8191).NextBytes(mediumSource);
        ulong expectedHash = LuminPack.Internal.XxHash3.Hash64Utf8(source);
        using var cancellation = new CancellationTokenSource();
        GCLargeObjectHeapCompactionMode previousMode = GCSettings.LargeObjectHeapCompactionMode;
        Task pressure = Task.Run(() =>
        {
            while (!cancellation.IsCancellationRequested)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                Thread.Yield();
            }
        });
        try
        {
            for (int iteration = 0; iteration < 128; iteration++)
            {
                LuminPackMarshal.CopyBlockUnaligned(ref destination[1], ref source[0], (uint)source.Length);
                LuminPackMarshal.CopyBlockUnaligned(ref mediumDestination[1], ref mediumSource[0], (uint)mediumSource.Length);
                Assert.Equal(expectedHash, LuminPack.Internal.XxHash3.Hash64(ref source[0], (uint)source.Length));
            }
            Assert.True(source.AsSpan().SequenceEqual(destination.AsSpan(1, source.Length)));
            Assert.True(mediumSource.AsSpan().SequenceEqual(mediumDestination.AsSpan(1, mediumSource.Length)));
            Assert.Equal((byte)0, mediumDestination[0]);
            Assert.Equal((byte)0, mediumDestination[^1]);
            Assert.Equal((byte)0, destination[0]);
            Assert.Equal((byte)0, destination[^1]);
        }
        finally
        {
            cancellation.Cancel();
            pressure.GetAwaiter().GetResult();
            GCSettings.LargeObjectHeapCompactionMode = previousMode;
        }
    }

    /// <summary>Invokes a cached kernel with tracked storage references.</summary>
    /// <param name="destination">Writable exact range.</param>
    /// <param name="source">Readable non-overlapping exact range.</param>
    /// <param name="count">Exact byte count.</param>
    private delegate void RangeCopy(ref byte destination, ref byte source, uint count);

    /// <summary>Checks an exact copy whose source or destination can touch an inaccessible page.</summary>
    /// <param name="copy">The selected public or cached kernel.</param>
    /// <param name="destination">The writable exact range.</param>
    /// <param name="source">The read-only exact range.</param>
    /// <param name="length">The exact byte count.</param>
    private static void CheckGuardedKernel(RangeCopy copy, nint destination, nint source, int length)
    {
        MemoryMarshal.CreateSpan(ref LuminPackMarshal.RefAt<byte>(destination), length).Fill(0xA5);
        copy(ref LuminPackMarshal.RefAt<byte>(destination), ref LuminPackMarshal.RefAt<byte>(source), (uint)length);
        Assert.True(MemoryMarshal.CreateReadOnlySpan(ref LuminPackMarshal.RefAt<byte>(source), length).SequenceEqual(MemoryMarshal.CreateReadOnlySpan(ref LuminPackMarshal.RefAt<byte>(destination), length)));
    }

    /// <summary>Reserves native pages with an explicit initial protection.</summary>
    /// <param name="address">The preferred base address or null.</param>
    /// <param name="size">The complete reservation size.</param>
    /// <param name="allocationType">Windows reservation and commitment flags.</param>
    /// <param name="protection">The initial page protection.</param>
    /// <returns>The reserved base address, or zero on failure.</returns>
    [DllImport("kernel32.dll", EntryPoint = "VirtualAlloc", SetLastError = true)]
    private static extern nint AllocatePages(nint address, nuint size, uint allocationType, uint protection);

    /// <summary>Changes the protection of committed native pages.</summary>
    /// <param name="address">The first committed page.</param>
    /// <param name="size">The protected byte count.</param>
    /// <param name="protection">The requested page protection.</param>
    /// <param name="previousProtection">The prior protection of the first page.</param>
    /// <returns>Whether the protection changed successfully.</returns>
    [DllImport("kernel32.dll", EntryPoint = "VirtualProtect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProtectPages(nint address, nuint size, uint protection, out uint previousProtection);

    /// <summary>Releases a complete native page reservation.</summary>
    /// <param name="address">The reservation base address.</param>
    /// <param name="size">Zero when releasing the complete reservation.</param>
    /// <param name="freeType">The Windows release flag.</param>
    /// <returns>Whether the reservation was released successfully.</returns>
    [DllImport("kernel32.dll", EntryPoint = "VirtualFree", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleasePages(nint address, nuint size, uint freeType);

    /// <summary>Creates a cache-line-aligned window over stationary managed storage.</summary>
    /// <param name="length">The required window size.</param>
    /// <returns>The aligned window.</returns>
    private static Span<byte> AlignedBuffer(int length)
    {
        var buffer = GC.AllocateUninitializedArray<byte>(length + 63, pinned: true);
        nint address = LuminPackMarshal.AddressOf(ref MemoryMarshal.GetArrayDataReference(buffer));
        return buffer.AsSpan((int)(-address & 63), length);
    }

    /// <summary>Checks a disjoint copy and sixteen untouched bytes on each side of its destination.</summary>
    /// <param name="window">The writable range including both canaries.</param>
    /// <param name="source">The readable non-overlapping range.</param>
    private static void CheckCopy(Span<byte> window, ReadOnlySpan<byte> source)
    {
        window.Fill(0xA5);
        var destination = window.Slice(16, source.Length);
        LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(destination),
            ref MemoryMarshal.GetReference(source), (uint)source.Length);
        Assert.True(source.SequenceEqual(destination));
        Assert.False(window[..16].ContainsAnyExcept((byte)0xA5));
        Assert.False(window[^16..].ContainsAnyExcept((byte)0xA5));
    }
}
