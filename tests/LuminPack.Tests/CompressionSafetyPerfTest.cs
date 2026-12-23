using LuminPack.Utility;

namespace LuminPackUnitTest;

/// <summary>
/// Focused corruption, aliasing, and large-window regression coverage for LuminZ and LZAV.
/// </summary>
internal static class CompressionSafetyPerfTest
{
    /// <summary>Verifies run.</summary>
    /// <param name="results">The results used by this operation.</param>
    public static void Run(List<string> results)
    {
        RunCase(results, nameof(LargeWindowMaintainsCompressionAndRoundTrips),
            LargeWindowMaintainsCompressionAndRoundTrips);
        RunCase(results, nameof(AliasedWriterRoundTripsWithoutOverwritingInput),
            AliasedWriterRoundTripsWithoutOverwritingInput);
        RunCase(results, nameof(EveryTruncatedPrefixIsRejected),
            EveryTruncatedPrefixIsRejected);
        RunCase(results, nameof(DeclaredOutputMismatchIsRejected),
            DeclaredOutputMismatchIsRejected);
        RunCase(results, nameof(EmptyFrameWithTrailingBodyIsRejected),
            EmptyFrameWithTrailingBodyIsRejected);
        RunCase(results, nameof(ExtendedLengthCannotExceedDeclaredOutput),
            ExtendedLengthCannotExceedDeclaredOutput);
        RunCase(results, nameof(ImplausibleOutputIsRejectedBeforeBufferGrowth),
            ImplausibleOutputIsRejectedBeforeBufferGrowth);
        RunCase(results, nameof(CompactLengthBoundariesRoundTrip), CompactLengthBoundariesRoundTrip);
        RunCase(results, nameof(SharedTableKeepsShortAndLongMatches), SharedTableKeepsShortAndLongMatches);
        RunCase(results, nameof(ShortLiteralWritesStayInsideFrame), ShortLiteralWritesStayInsideFrame);
        RunCase(results, nameof(PackedDistancesPreserveLengthBytes), PackedDistancesPreserveLengthBytes);
        RunCase(results, nameof(ShortLiteralRunsPreserveMatchSources), ShortLiteralRunsPreserveMatchSources);
        RunCase(results, nameof(InvalidShortSequencesDoNotStageBytes), InvalidShortSequencesDoNotStageBytes);
        RunCase(results, nameof(PeriodicMatchesStayInsideDestination), PeriodicMatchesStayInsideDestination);
        RunCase(results, nameof(MatchCountersFindEveryMismatch), MatchCountersFindEveryMismatch);
        RunCase(results, nameof(CompactLengthsRejectMalformedFrames), CompactLengthsRejectMalformedFrames);
        RunCase(results, nameof(CompressedBoundsRejectOverflow), CompressedBoundsRejectOverflow);
        RunCase(results, nameof(LzavMatchesUpstreamBlocks), LzavMatchesUpstreamBlocks);
        RunCase(results, nameof(LzavCarriesWideOffsets), LzavCarriesWideOffsets);
        RunCase(results, nameof(LzavPeriodicReferencesStayInBounds), LzavPeriodicReferencesStayInBounds);
        RunCase(results, nameof(LzavRejectsMalformedBlocks), LzavRejectsMalformedBlocks);
    }

    /// <summary>Verifies large window maintains compression and round trips.</summary>
    private static void LargeWindowMaintainsCompressionAndRoundTrips()
    {
        // Short, locally repeated records force the matcher to keep scanning
        // after both the 64 KiB and 128 KiB position-wrap boundaries.
        byte[] payload = BuildLargeWindowPayload(192 * 1024);
        using var source = CreateWriter(payload);
        using var compressed = new LuminBufferWriter(true);
        using var restored = new LuminBufferWriter(true);

        int compressedLength = source.CompressTo(compressed);
        Assert(compressedLength == compressed.CurrentIndex,
            "CompressTo did not publish its exact output length.");
        Assert(compressedLength < payload.Length / 2,
            $"Large-window compression regressed: {compressedLength} bytes for {payload.Length} input bytes.");

        int restoredLength = compressed.DecompressTo(restored);
        Assert(restoredLength == payload.Length,
            $"Decompressed {restoredLength} bytes; expected {payload.Length}.");
        Assert(restored.GetSpan().SequenceEqual(payload),
            "Large-window compression round-trip changed the payload.");
    }

    /// <summary>Verifies aliased writer round trips without overwriting input.</summary>
    private static void AliasedWriterRoundTripsWithoutOverwritingInput()
    {
        byte[] payload = BuildLargeWindowPayload(96 * 1024);
        using var buffer = CreateWriter(payload);

        int compressedLength = buffer.CompressTo(buffer);
        Assert(compressedLength == buffer.CurrentIndex && compressedLength < payload.Length,
            "Aliased CompressTo did not publish a valid compressed payload.");

        int restoredLength = buffer.DecompressTo(buffer);
        Assert(restoredLength == payload.Length,
            $"Aliased DecompressTo restored {restoredLength} bytes; expected {payload.Length}.");
        Assert(buffer.GetSpan().SequenceEqual(payload),
            "Using the same LuminBufferWriter as source and destination corrupted the payload.");
    }

    /// <summary>Verifies every truncated prefix is rejected.</summary>
    private static void EveryTruncatedPrefixIsRejected()
    {
        byte[] payload = BuildPseudoRandomPayload(257);
        byte[] frame = Compress(payload);
        using var truncated = CreateWriter(frame);
        using var destination = new LuminBufferWriter(true);

        for (int length = 0; length < frame.Length; length++)
        {
            PublishLength(truncated, length);
            ExpectInvalidData(
                () => truncated.DecompressTo(destination),
                $"A {length}-byte prefix of a {frame.Length}-byte frame was accepted.");
        }

        PublishLength(truncated, frame.Length);
        Assert(truncated.DecompressTo(destination) == payload.Length,
            "The complete frame failed after truncated-prefix validation.");
        Assert(destination.GetSpan().SequenceEqual(payload),
            "The complete frame round-trip changed the payload.");
    }

    /// <summary>Verifies declared output mismatch is rejected.</summary>
    private static void DeclaredOutputMismatchIsRejected()
    {
        byte[] payload = BuildPseudoRandomPayload(511);
        byte[] frame = Compress(payload);
        int declaredLength = WireBytes.Read<int>(frame.AsSpan(4));

        byte[] tooLong = (byte[])frame.Clone();
        WireBytes.WriteInt32LittleEndian(tooLong.AsSpan(4), declaredLength + 1);
        ExpectInvalidFrame(tooLong, "A frame that produced fewer bytes than declared was accepted.");

        byte[] tooShort = (byte[])frame.Clone();
        WireBytes.WriteInt32LittleEndian(tooShort.AsSpan(4), declaredLength - 1);
        ExpectInvalidFrame(tooShort, "A frame that produced more bytes than declared was accepted.");
    }

    /// <summary>Verifies empty frame with trailing body is rejected.</summary>
    private static void EmptyFrameWithTrailingBodyIsRejected()
    {
        byte[] frame =
        {
            (byte)'L', (byte)'U', (byte)'M', (byte)'2',
            0, 0, 0, 0,
            0
        };

        ExpectInvalidFrame(frame, "An empty frame with a trailing body byte was accepted.");
    }

    /// <summary>Verifies extended length cannot exceed declared output.</summary>
    private static void ExtendedLengthCannotExceedDeclaredOutput()
    {
        byte[] frame = new byte[8 + 1 + 64];
        frame[0] = (byte)'L';
        frame[1] = (byte)'U';
        frame[2] = (byte)'M';
        frame[3] = (byte)'2';
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), 1);
        frame[8] = 0xF0;
        frame.AsSpan(9).Fill(byte.MaxValue);

        ExpectInvalidFrame(frame,
            "A literal-length chain larger than the declared output was accepted.");
    }

    /// <summary>Verifies implausible output is rejected before buffer growth.</summary>
    private static void ImplausibleOutputIsRejectedBeforeBufferGrowth()
    {
        byte[] frame =
        {
            (byte)'L', (byte)'U', (byte)'M', (byte)'2',
            0xFF, 0xFF, 0xFF, 0x7F,
            0
        };

        using var source = CreateWriter(frame);
        using var destination = new LuminBufferWriter(true);
        int originalCapacity = destination.TotalLength;
        ExpectInvalidData(
            () => source.DecompressTo(destination),
            "A tiny frame declaring an implausibly large output was accepted.");
        Assert(destination.TotalLength == originalCapacity,
            "The destination grew before the implausible output length was rejected.");
    }

    /// <summary>Exercises compact-length transitions, stale tables, exact buffers and high-ratio allocating reads.</summary>
    private static void CompactLengthBoundariesRoundTrip()
    {
        foreach (int length in new[] { 0, 1, 14, 15, 19, 20, 21, 142, 143, 146, 147, 254, 255, 256, 269, 270, 273, 274, 397, 398, 401, 402,
                     16398, 16399, 16402, 16403, 65535, 65536, 131073, 2097171 })
        foreach (bool repetitive in new[] { false, true })
        {
            byte[] input = BuildPseudoRandomPayload(length);
            if (repetitive)
                input.AsSpan().Fill(0x41);
            int bound = LuminCompressor.GetMaxCompressedSize(length);
            byte[] buffer = Enumerable.Repeat((byte)0xA5, bound + 16).ToArray();
            int count = LuminCompressor.Compress(input, buffer.AsSpan(7, bound));
            Assert(count <= bound, "Compression exceeded its advertised bound.");
            Assert(buffer.AsSpan(0, 7).ToArray().All(b => b == 0xA5)
                && buffer.AsSpan(7 + count).ToArray().All(b => b == 0xA5), "Compression overwrote its exact output.");
            byte[] frame = buffer.AsSpan(7, count).ToArray();
            if (length <= 20)
                Assert(LuminCompressor.Compress(input).AsSpan().SequenceEqual(frame),
                    "Allocating compression changed the length or content of a literal-only frame.");
            Assert(frame.AsSpan(0, 4).SequenceEqual("LUM2"u8), "The compact frame signature changed.");
            Assert(LuminCompressor.GetDecompressedSize(frame) == length, "The declared output length changed.");
            Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(input), "A compact-length round trip failed.");
            if (repetitive && length >= 65536)
                Assert(count <= 22, "A long repeated run did not use a compact match length.");
        }
    }

    /// <summary>Checks both the four-byte fallback and the longer primary candidate in an exact LUM2 frame.</summary>
    private static void SharedTableKeepsShortAndLongMatches()
    {
        // The second ABCD changes its fifth byte. It must still match four
        // bytes without evicting the first ABCD1 needed by the third probe.
        byte[] input = Enumerable.Repeat((byte)'!', 4096).ToArray();
        "zABCD1ABCD2ABCD1"u8.CopyTo(input);
        byte[] expected = Convert.FromHexString("4C554D3200100000607A4142434431050011320A001F210100FFD81D502121212121");
        byte[] earlier = Convert.FromHexString("4C554D3200100000607A41424344310500103205002F31210100FFD81D502121212121");
        Assert(LuminCompressor.Decompress(earlier).AsSpan().SequenceEqual(input), "The four-byte lookup frame no longer decodes.");
        Assert(LuminCompressor.Decompress(expected).AsSpan().SequenceEqual(input), "The shared-table frame no longer decodes.");

        foreach (int size in new[] { 2048, 2049, 65535, 65536, 131073 })
        {
            byte[] stale = BuildPseudoRandomPayload(size);
            Assert(LuminCompressor.Decompress(LuminCompressor.Compress(stale)).AsSpan().SequenceEqual(stale),
                "Changing the active hash width broke the round trip.");
            Assert(LuminCompressor.Compress(input).AsSpan().SequenceEqual(expected),
                $"The shared table lost the longer match after a {size}-byte input.");
        }
    }

    /// <summary>Bounds fixed-width literal writes with only the distance and final sequence as headroom.</summary>
    private static void ShortLiteralWritesStayInsideFrame()
    {
        for (int literals = 1; literals <= 17; literals++)
        {
            // A unique period followed by a single match at or near the last legal probe.
            byte[] input = new byte[Math.Max(21, literals + 13)];
            for (int i = 0; i < input.Length; i++)
                input[i] = (byte)(1 + i % literals);

            int bound = LuminCompressor.GetMaxCompressedSize(input.Length);
            byte[] buffer = Enumerable.Repeat((byte)0xA5, bound + 2).ToArray();
            int written = LuminCompressor.Compress(input, buffer.AsSpan(1, bound));
            int expected = 8 + 1 + (literals >= 15 ? 1 : 0) + literals + 2 + 1 + 5;
            Assert(written == expected && buffer[0] == 0xA5 && buffer.Skip(1 + written).All(b => b == 0xA5),
                $"The encoder crossed the exact frame boundary for {literals} literals.");
            Assert(LuminCompressor.Decompress(buffer.AsSpan(1, written)).AsSpan().SequenceEqual(input),
                $"A fixed-width copy changed the payload for {literals} literals.");
        }
    }

    /// <summary>Checks the exact distance, extension and next token at both packed-store cutoffs.</summary>
    private static void PackedDistancesPreserveLengthBytes()
    {
        foreach (int literals in new[] { 1, 2, 3, 7, 8, 9 })
        foreach (int length in new[] { 18, 19, 20, 272, 273, 274, 275, 401, 402 })
        {
            // One complete period seeds a single match up to the final five literals.
            byte[] input = new byte[literals + length + 5];
            for (int i = 0; i < input.Length; i++)
                input[i] = (byte)('A' + i % literals);

            var expected = new List<byte>("LUM2"u8.ToArray());
            expected.AddRange(BitConverter.GetBytes(input.Length));
            expected.Add((byte)((literals << 4) | Math.Min(length - 4, 15)));
            expected.AddRange(input.AsSpan(0, literals).ToArray());
            expected.Add((byte)literals);
            expected.Add(0);
            if (length >= 19)
                AppendLength(expected, length - 19);
            expected.Add(0x50);
            expected.AddRange(input.AsSpan(input.Length - 5).ToArray());

            int bound = LuminCompressor.GetMaxCompressedSize(input.Length);
            byte[] output = Enumerable.Repeat((byte)0xA5, bound + 2).ToArray();
            int written = LuminCompressor.Compress(input, output.AsSpan(1, bound));
            Assert(output.AsSpan(1, written).SequenceEqual(expected.ToArray())
                && output[0] == 0xA5 && output.Skip(written + 1).All(b => b == 0xA5),
                $"A packed store changed the frame or its guard for {literals} literals and a {length}-byte match.");
        }
    }

    /// <summary>Exercises short literal copies between two matches with both tight and roomy final sequences.</summary>
    private static void ShortLiteralRunsPreserveMatchSources()
    {
        byte[] prefix = BuildPseudoRandomPayload(32);
        foreach (int literals in Enumerable.Range(0, 10))
        foreach (int length in new[] { 4, 5, 8, 9, 16, 17, 18, 19, 31, 32, 33 })
        foreach (int distance in new[] { 1, 3, length - 1, length, 36 + literals })
        foreach (int tail in new[] { 0, 7 })
        {
            // A four-byte match after the seed makes a zero-literal second sequence legal.
            var expected = new List<byte>(prefix);
            expected.AddRange(prefix.AsSpan(0, 4).ToArray());
            int size = expected.Count + literals + length + tail;
            var frame = new List<byte>("LUM2"u8.ToArray());
            frame.AddRange(BitConverter.GetBytes(size));
            frame.AddRange([0xF0, 17]);
            frame.AddRange(prefix);
            frame.AddRange([32, 0]);
            frame.Add((byte)((literals << 4) | Math.Min(length - 4, 15)));
            for (int i = 0; i < literals; i++)
            {
                expected.Add((byte)(0xD0 + i));
                frame.Add(expected[^1]);
            }
            frame.Add((byte)distance);
            frame.Add(0);
            if (length >= 19)
                AppendLength(frame, length - 19);
            for (int i = 0; i < length; i++)
                expected.Add(expected[^distance]);
            frame.Add((byte)(tail << 4));
            for (int i = 0; i < tail; i++)
            {
                frame.Add(0xE3);
                expected.Add(0xE3);
            }

            byte[] output = Enumerable.Repeat((byte)0xA5, size + 2).ToArray();
            Assert(LuminCompressor.Decompress(frame.ToArray(), output.AsSpan(1, size)) == size
                && output.AsSpan(1, size).SequenceEqual(expected.ToArray()) && output[0] == 0xA5 && output[^1] == 0xA5,
                $"A short run changed output for {literals} literals, distance {distance}, length {length}, tail {tail}.");
        }
    }

    /// <summary>Rejects invalid distances and lengths before a short literal copy can touch match storage.</summary>
    private static void InvalidShortSequencesDoNotStageBytes()
    {
        foreach (int literals in Enumerable.Range(1, 8))
        foreach (int distance in new[] { 0, literals + 1, literals })
        {
            byte[] frame = new byte[24];
            "LUM2"u8.CopyTo(frame);
            WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), 12);
            // For a valid distance, a saturated match nibble exceeds the available output.
            frame[8] = (byte)((literals << 4) | (distance == literals ? 15 : 0));
            frame[9 + literals] = (byte)distance;
            byte[] output = Enumerable.Repeat((byte)0xA5, 12).ToArray();
            ExpectInvalidData(() => LuminCompressor.Decompress(frame, output), "An invalid short sequence was accepted.");
            Assert(output.All(value => value == 0xA5), "An invalid match caused a speculative literal write.");
        }
    }

    /// <summary>Builds exact frames for every short distance and vector boundary, including overlapping matches.</summary>
    private static void PeriodicMatchesStayInsideDestination()
    {
        int[] distances = Enumerable.Range(1, 17).Concat(new[] { 31, 32, 33, 63, 64, 65, 127, 256, 65535 }).ToArray();
        // Cover every phase of the vector tail around both entry thresholds and the upper bound.
        int[] lengths = Enumerable.Range(4, 93).Concat(new[] { 127, 128, 129, 135, 191, 192, 193 })
            .Concat(Enumerable.Range(255, 66)).Concat(Enumerable.Range(960, 66)).Append(4097).ToArray();
        foreach (int distance in distances)
        foreach (int length in lengths)
        {
            byte[] expected = new byte[distance + length + 5];
            for (int i = 0; i < distance; i++)
                expected[i] = (byte)(i * 17 + 31);
            for (int i = distance; i < distance + length; i++)
                expected[i] = expected[i - distance];
            expected.AsSpan(distance + length).Fill(0xE3);
            var frame = new List<byte>("LUM2"u8.ToArray());
            frame.AddRange(BitConverter.GetBytes(expected.Length));
            frame.Add((byte)((Math.Min(distance, 15) << 4) | Math.Min(length - 4, 15)));
            if (distance >= 15)
                AppendLength(frame, distance - 15);
            frame.AddRange(expected.AsSpan(0, distance).ToArray());
            frame.Add((byte)distance);
            frame.Add((byte)(distance >> 8));
            if (length >= 19)
                AppendLength(frame, length - 19);
            frame.Add(0x50);
            frame.AddRange(expected.AsSpan(distance + length).ToArray());
            byte[] destination = Enumerable.Repeat((byte)0xA5, expected.Length + 16).ToArray();
            Assert(LuminCompressor.Decompress(frame.ToArray(), destination.AsSpan(7, expected.Length)) == expected.Length,
                "A periodic frame returned the wrong output length.");
            Assert(destination.AsSpan(7, expected.Length).SequenceEqual(expected),
                $"Periodic expansion failed for distance {distance}, length {length}.");
            Assert(destination.AsSpan(0, 7).ToArray().All(b => b == 0xA5)
                && destination.AsSpan(7 + expected.Length).ToArray().All(b => b == 0xA5),
                "Periodic expansion crossed the destination boundary.");
        }
    }

    /// <summary>Counts equal bytes through the production bounded match entry.</summary>
    /// <param name="left">The later input position.</param>
    /// <param name="right">The candidate input position.</param>
    /// <param name="end">The exclusive end of the later input.</param>
    /// <returns>The equal prefix length.</returns>
    private delegate int MatchCounter(ref byte left, ref byte right, ref byte end);

    /// <summary>Checks all mismatch positions across four-vector groups and bounded tails.</summary>
    private static void MatchCountersFindEveryMismatch()
    {
        byte[] left = BuildPseudoRandomPayload(1040);
        byte[] right = (byte[])left.Clone();
        // Keep the two method names visible to the NativeAOT trimmer.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var prefix = typeof(LuminCompressor).GetMethod("ExtendMatchPrefix", flags)!;
        var loop = typeof(LuminCompressor).GetMethod("ExtendMatch", flags)!;
        CheckMatchCounter(prefix.CreateDelegate<MatchCounter>(), left, right);
        CheckMatchCounter(loop.CreateDelegate<MatchCounter>(), left, right);
    }

    /// <summary>Compares every possible first mismatch with the expected prefix length.</summary>
    /// <param name="count">The bounded match entry to check.</param>
    /// <param name="left">The unchanged reference bytes.</param>
    /// <param name="right">An initially identical copy for single-byte mutations.</param>
    private static void CheckMatchCounter(MatchCounter count, byte[] left, byte[] right)
    {
        foreach (int start in new[] { 0, 1, 7 })
        foreach (int length in new[] { 0, 1, 7, 8, 15, 16, 17, 23, 24, 25, 31, 32, 33, 48, 63, 64, 65, 80, 127, 128, 129, 144, 255, 256, 257, 272, 1024 })
        {
            Assert(count(ref left[start], ref right[start], ref left[start + length]) == length,
                "An equal prefix stopped early.");
            for (int mismatch = 0; mismatch < length; mismatch++)
            {
                right[start + mismatch] ^= 0x80;
                Assert(count(ref left[start], ref right[start], ref left[start + length]) == mismatch,
                    $"Mismatch at {mismatch} of {length} bytes was not found exactly.");
                right[start + mismatch] ^= 0x80;
            }
        }
    }

    /// <summary>Rejects noncanonical, truncated and overflowing lengths before growth for high-ratio frames.</summary>
    private static void CompactLengthsRejectMalformedFrames()
    {
        byte[] expected = [(byte)'L', (byte)'U', (byte)'M', (byte)'2', 0x98, 1, 0, 0,
            0x1F, 0x41, 1, 0, 0xFF, 0x80, 1, 0x50, 0x41, 0x41, 0x41, 0x41, 0x41];
        byte[] repeated = Enumerable.Repeat((byte)0x41, 408).ToArray();
        Assert(LuminCompressor.Compress(repeated).AsSpan().SequenceEqual(expected),
            "The escaped-length wire fixture changed.");
        Assert(LuminCompressor.Decompress(expected).AsSpan().SequenceEqual(repeated),
            "The escaped-length wire fixture was not decoded.");
        var maximum = new List<byte>("LUM2"u8.ToArray());
        maximum.AddRange(BitConverter.GetBytes(int.MaxValue));
        maximum.AddRange(new byte[] { 0x1F, 0x41, 1, 0 });
        AppendLength(maximum, int.MaxValue - 20);
        maximum.Add(0);
        Assert(LuminCompressor.GetDecompressedSize(maximum.ToArray()) == int.MaxValue,
            "The largest structurally valid length could not be inspected without allocation.");
        ExpectInvalidData(() => LuminCompressor.GetAutomaticDecompressedSize(maximum.ToArray()),
            "An oversized high-ratio frame passed the automatic output limit.");
        foreach (byte[] extension in new byte[][] { [0x80], [0x80, 0], [0xFF, 0xFF, 0xFF, 0xFF, 8],
                     [0x80, 0x80, 0x80, 0x80, 0x80, 1], [0xFF, 0xFF, 0xFF, 0xFF, 7] })
        {
            var frame = new List<byte>("LUM2"u8.ToArray());
            frame.AddRange(BitConverter.GetBytes(1_000_000));
            frame.AddRange(new byte[] { 0x1F, 0x41, 1, 0 });
            frame.Add(255);
            frame.AddRange(extension);
            byte[] bytes = frame.ToArray();
            ExpectInvalidData(() => LuminCompressor.GetDecompressedSize(bytes), "A malformed compact length was accepted.");
            ExpectInvalidFrame(bytes, "A malformed high-ratio frame was accepted.");
        }
        byte[] valid = LuminCompressor.Compress(new byte[65536]);
        Assert(LuminCompressor.GetAutomaticDecompressedSize(valid) == 65536,
            "A bounded high-ratio frame was rejected.");
        for (int length = 0; length < valid.Length; length++)
        {
            byte[] truncated = valid.AsSpan(0, length).ToArray();
            ExpectInvalidFrame(truncated, "A truncated high-ratio frame was accepted.");
        }
        valid[3] = (byte)'Z';
        ExpectInvalidFrame(valid, "An earlier frame signature was accepted as compact lengths.");
    }

    /// <summary>Checks the advertised compression bound at its representable limits.</summary>
    private static void CompressedBoundsRejectOverflow()
    {
        Assert(LuminCompressor.GetMaxCompressedSize(0) == 8, "The empty-frame bound changed.");
        Assert(LuminCompressor.GetMaxCompressedSize(2_130_836_464) == int.MaxValue, "The maximum bound overflowed.");
        foreach (int length in new[] { -1, int.MinValue, 2_130_836_465, int.MaxValue })
        {
            try
            {
                LuminCompressor.GetMaxCompressedSize(length);
            }
            catch (ArgumentOutOfRangeException)
            {
                continue;
            }
            throw new InvalidOperationException("An unrepresentable compression bound was accepted.");
        }
    }

    /// <summary>Checks the byte stream produced by lzav_compress_default in LZAV 7.2.</summary>
    private static void LzavMatchesUpstreamBlocks()
    {
        // Generated by avaneev/lzav at 5a60cfd78e6f6dd8347a905d520b8d03ff5ea2f4.
        // Only the constant 25-byte suffix of the uniform fixtures is factored out.
        foreach ((int size, string prefix) in new (int, string)[]
        {
            (31, "45000F414141414141"),
            (32, "45414152000009"),
            (45, "4541415F000009"),
            (46, "4541415000000009"),
            (300, "4541415000FE0009"),
            (301, "4541415000FFFF000009"),
            (32813, "4541415000FFFF7F0009"),
            (32814, "4541415000FF008001000009"),
            (262143, "4541415000FFD1FF07000009"),
            (262144, "4641415000FFD1FF07000009"),
            (262145, "4641415000FFD2FF07000009")
        })
        {
            byte[] input = new byte[size];
            Array.Fill(input, (byte)'A');
            CheckLzavBlock(input, [.. Convert.FromHexString(prefix), .. input.AsSpan(0, 25)]);
        }

        CheckLzavBlock([0x41], Convert.FromHexString("450141000000000000000000000000000000000000000000000000"));
        CheckLzavBlock(Array.Empty<byte>(), Array.Empty<byte>());
        string part = string.Concat(Enumerable.Repeat("abcdefghi", 5)) +
            string.Concat(Enumerable.Repeat("abcdefA", 5)) + string.Concat(Enumerable.Repeat("repeat ", 4));
        byte[] data = System.Text.Encoding.ASCII.GetBytes(part + part + part + "0123456789ABCDEFGHIJKLMNO");
        CheckLzavBlock(data, Convert.FromHexString(
            "4549616263646566676869504116C141D2E0502002C7726570656174205020015283D006BE0009" +
            "303132333435363738394142434445464748494A4B4C4D4E4F"));
    }

    /// <summary>Checks encoding and decoding independently against a reference block.</summary>
    /// <param name="input">The original bytes.</param>
    /// <param name="block">The exact upstream bytes.</param>
    private static void CheckLzavBlock(byte[] input, byte[] block)
    {
        int bound = LuminCompressor.Lzav.GetMaxCompressedSize(input.Length);
        byte[] output = new byte[bound + 2];
        Array.Fill(output, (byte)0xA5);
        int length = LuminCompressor.Lzav.Compress(input, output.AsSpan(1, bound));
        Assert(output.AsSpan(1, length).SequenceEqual(block), $"LZAV bytes changed for {input.Length} bytes.");
        Assert(output[0] == 0xA5 && output.AsSpan(1 + length).IndexOfAnyExcept((byte)0xA5) < 0,
            "LZAV compression wrote outside the returned block.");
        byte[] restored = new byte[input.Length + 2];
        int count = LuminCompressor.Lzav.Decompress(block, restored.AsSpan(1, input.Length));
        Assert(restored[0] == 0 && restored[^1] == 0 && restored.AsSpan(1, count).SequenceEqual(input),
            "The upstream LZAV block decoded incorrectly or crossed the destination boundary.");
    }

    /// <summary>Checks the three-, two- and one-byte offsets of consecutive format-4 references.</summary>
    private static void LzavCarriesWideOffsets()
    {
        // The reference headers come from lzav_write_blk_4. The second and
        // third distances consume six and five bits of the preceding offset.
        const int start = 131072;
        byte[] expected = new byte[start + 16 + 12 + 21 + 25];
        for (int i = 0; i < start; i++)
            expected[i] = unchecked((byte)(i * 29 + 3));
        int position = start;
        foreach ((int distance, int length) in new[] { (start, 16), (start - 1, 12), (31, 21) })
        {
            expected.AsSpan(position - distance, length).CopyTo(expected.AsSpan(position));
            position += length;
        }
        for (int i = 0; i < 25; i++)
            expected[position + i] = (byte)i;
        byte[] block =
        [
            .. Convert.FromHexString("4500FFF0FF0300"), .. expected.AsSpan(0, start),
            .. Convert.FromHexString("7C0040FCE8FFFB5000010009"), .. expected.AsSpan(position)
        ];
        byte[] output = new byte[expected.Length];
        int count = LuminCompressor.Lzav.Decompress(block, output);
        Assert(output.AsSpan(0, count).SequenceEqual(expected), "LZAV lost a carried offset across reference widths.");
    }

    /// <summary>Exercises overlapping reference copies and ordered wide transfers at different end positions.</summary>
    private static void LzavPeriodicReferencesStayInBounds()
    {
        foreach (int period in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 14, 15, 16, 17, 19, 20, 31, 32, 33, 63, 64, 65, 257, 2049 })
        {
            foreach (int run in new[] { 5, 6, 19, 20, 21, 31, 32, 33, 63, 64, 65, 512 })
            {
                byte[] input = BuildPseudoRandomPayload(period + 1 + run + 89);
                for (int i = period + 1; i < period + 1 + run; i++)
                    input[i] = input[i - period];
                byte[] compressed = new byte[LuminCompressor.Lzav.GetMaxCompressedSize(input.Length)];
                int size = LuminCompressor.Lzav.Compress(input, compressed);
                byte[] restored = new byte[input.Length + 2];
                Array.Fill(restored, (byte)0xB3);
                int count = LuminCompressor.Lzav.Decompress(compressed.AsSpan(0, size), restored.AsSpan(1, input.Length));
                Assert(restored[0] == 0xB3 && restored[^1] == 0xB3 && restored.AsSpan(1, count).SequenceEqual(input),
                    $"LZAV damaged a reference with period {period} and length {run}.");
            }
        }
    }

    /// <summary>Rejects truncated blocks, invalid headers, lengths, padding, distances and overlapping storage.</summary>
    private static void LzavRejectsMalformedBlocks()
    {
        byte[] block = [.. Convert.FromHexString("45414152000009"), .. new byte[25]];
        byte[] destination = new byte[32];
        for (int i = 0; i < block.Length; i++)
            ExpectInvalidData(() => LuminCompressor.Lzav.Decompress(block.AsSpan(0, i), destination),
                $"LZAV accepted a truncated block of {i} bytes.");
        foreach (int size in new[] { 0, 31, 33, 128 })
            ExpectInvalidData(() => LuminCompressor.Lzav.Decompress(block, new byte[size]),
                "LZAV accepted an incorrect destination length.");

        foreach (string prefix in new[]
        {
            "35414152000009", "47414152000009", "45014152000009", "45814152000009",
            "45414101000009", "45414152200009", "45414152004009", "4500FFFFFFFFFF",
            "4541415000FFFFFFFFFF0009", "4541415000FF00000009", "4541415000FF008000000009"
        })
        {
            byte[] damaged = [.. Convert.FromHexString(prefix), .. new byte[25]];
            ExpectInvalidData(() => LuminCompressor.Lzav.Decompress(damaged, destination),
                $"LZAV accepted a malformed block starting with {prefix}.");
        }

        byte[] shortBlock = new byte[27];
        shortBlock[0] = 0x45;
        shortBlock[1] = 1;
        shortBlock[^1] = 1;
        ExpectInvalidData(() => LuminCompressor.Lzav.Decompress(shortBlock, new byte[1]),
            "LZAV accepted nonzero short-block padding.");
        ExpectInvalidData(() => LuminCompressor.Lzav.Decompress([.. block, 0], destination),
            "LZAV accepted trailing bytes.");
        ExpectInvalidData(() => LuminCompressor.Decompress(block, destination),
            "The LUM2 reader accepted a raw LZAV block.");

        Assert(LuminCompressor.Lzav.GetMaxCompressedSize(0) == 32 &&
            LuminCompressor.Lzav.GetMaxCompressedSize(262143) == 274658 &&
            LuminCompressor.Lzav.GetMaxCompressedSize(262144) == 264071 &&
            LuminCompressor.Lzav.GetMaxCompressedSize(2_132_089_466) == int.MaxValue, "The LZAV bound changed.");
        byte[] shared = new byte[100];
        foreach (Action action in new Action[]
        {
            () => LuminCompressor.Lzav.GetMaxCompressedSize(-1),
            () => LuminCompressor.Lzav.GetMaxCompressedSize(2_132_089_467),
            () => LuminCompressor.Lzav.Compress(destination, new byte[66]),
            () => LuminCompressor.Lzav.Compress(shared.AsSpan(0, 32), shared.AsSpan(1)),
            () => LuminCompressor.Lzav.Decompress(block, block)
        })
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                continue;
            }
            throw new InvalidOperationException("LZAV accepted an invalid size or alias.");
        }
    }

    /// <summary>Appends a canonical base-128 length to an independently constructed wire fixture.</summary>
    /// <param name="frame">The frame receiving the extension.</param>
    /// <param name="length">The nonnegative extension value.</param>
    private static void AppendLength(List<byte> frame, int length)
    {
        if (length < 255)
        {
            frame.Add((byte)length);
            return;
        }
        frame.Add(255);
        uint value = (uint)(length - 255);
        do
        {
            uint next = value & 127;
            value >>= 7;
            frame.Add((byte)(next | (value == 0 ? 0u : 128u)));
        }
        while (value != 0);
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="payload">The payload used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    private static byte[] Compress(byte[] payload)
    {
        using var source = CreateWriter(payload);
        using var destination = new LuminBufferWriter(true);
        source.CompressTo(destination);
        return destination.GetSpan().ToArray();
    }

    /// <summary>Verifies expect invalid frame.</summary>
    /// <param name="frame">The frame used by this operation.</param>
    /// <param name="message">The message describing the failure.</param>
    private static void ExpectInvalidFrame(byte[] frame, string message)
    {
        using var source = CreateWriter(frame);
        using var destination = new LuminBufferWriter(true);
        ExpectInvalidData(() => source.DecompressTo(destination), message);
    }

    /// <summary>Verifies expect invalid data.</summary>
    /// <param name="action">The action used by this operation.</param>
    /// <param name="message">The message describing the failure.</param>
    private static void ExpectInvalidData(Action action, string message)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    /// <summary>Verifies build large window payload.</summary>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <returns>The result of the operation.</returns>
    private static byte[] BuildLargeWindowPayload(int length)
    {
        const int RecordSize = 32;
        byte[] payload = new byte[length];

        for (int record = 0, offset = 0; offset < payload.Length; record++, offset += RecordSize)
        {
            int recordLength = Math.Min(RecordSize, payload.Length - offset);
            int prefixLength = Math.Min(24, recordLength);
            for (int i = 0; i < prefixLength; i++)
                payload[offset + i] = (byte)(0x31 + (i * 17));

            uint state = unchecked((uint)record * 2_654_435_761u + 0x9E37_79B9u);
            for (int i = prefixLength; i < recordLength; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                payload[offset + i] = (byte)state;
            }
        }

        return payload;
    }

    /// <summary>Verifies build pseudo random payload.</summary>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <returns>The result of the operation.</returns>
    private static byte[] BuildPseudoRandomPayload(int length)
    {
        byte[] payload = new byte[length];
        uint state = 0xA341_316Cu;
        for (int i = 0; i < payload.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            payload[i] = (byte)state;
        }

        return payload;
    }

    /// <summary>Creates writer from the supplied input.</summary>
    /// <param name="payload">The payload used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    private static LuminBufferWriter CreateWriter(ReadOnlySpan<byte> payload)
    {
        var writer = new LuminBufferWriter(true);
        writer.EnsureCapacity(payload.Length);
        payload.CopyTo(writer.DangerousGetBuffer());
        PublishLength(writer, payload.Length);
        return writer;
    }

    /// <summary>Verifies publish length.</summary>
    /// <param name="writer">The writer receiving the output data.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    private static void PublishLength(LuminBufferWriter writer, int length)
    {
        var method = typeof(LuminBufferWriter).GetMethod(
            "SetWrittenCount",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (method is null)
            throw new MissingMethodException(typeof(LuminBufferWriter).FullName, "SetWrittenCount");
        method.Invoke(writer, [length]);
    }

    /// <summary>Verifies run case.</summary>
    /// <param name="results">The results used by this operation.</param>
    /// <param name="name">The name used by this operation.</param>
    /// <param name="test">The test used by this operation.</param>
    private static void RunCase(List<string> results, string name, Action test)
    {
        try
        {
            test();
            results.Add($"✓ {name} - PASSED");
        }
        catch (Exception ex)
        {
            results.Add($"✗ {name} - ERROR: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Verifies assert.</summary>
    /// <param name="condition">The condition used by this operation.</param>
    /// <param name="message">The message describing the failure.</param>
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
