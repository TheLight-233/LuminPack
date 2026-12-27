using LuminPack.Utility;

namespace LuminPackUnitTest;

/// <summary>
/// Focused corruption, aliasing, and large-window regression coverage for LuminPack compression.
/// </summary>
internal static class CompressionSafetyPerfTest
{
    /// <summary>Verifies run.</summary>
    /// <param name="results">The results used by this operation.</param>
    public static void Run(List<string> results)
    {
        RunCase(results, nameof(TurboFrames), TurboFrames);
        RunCase(results, nameof(Lum3WrappedProbes), Lum3WrappedProbes);
        RunCase(results, nameof(Lum3ShortDistanceTails), Lum3ShortDistanceTails);
        RunCase(results, nameof(TurboEntropyTables), TurboEntropyTables);
        RunCase(results, nameof(TurboHuffmanLaneBoundaries), TurboHuffmanLaneBoundaries);
        RunCase(results, nameof(TurboMixedCommandPlanes), TurboMixedCommandPlanes);
        RunCase(results, nameof(TurboTemplateFieldLimit), TurboTemplateFieldLimit);
        RunCase(results, nameof(RejectMalformedLum3), RejectMalformedLum3);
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
    }

    /// <summary>Checks exact raw, period and progression frames plus the SIMD and block boundaries.</summary>
    private static void TurboFrames()
    {
        Assert(LuminCompressor.Compress(Array.Empty<byte>()).AsSpan().SequenceEqual("LUM3\0\0\0\0\0"u8),
            "The default empty frame changed.");
        Assert(LuminCompressor.Compress(new byte[256]).AsSpan().SequenceEqual("LUM3\0\x01\0\0\x02\0"u8),
            "The default period frame changed.");
        var split = Convert.FromHexString("4C554D33400000000127413132333435F1010003000000");
        var expected = Enumerable.Repeat((byte)'A', 64).ToArray();
        "12345"u8.CopyTo(expected.AsSpan(59));
        Assert(LuminCompressor.Decompress(split).AsSpan().SequenceEqual(expected), "Invalid split command decoding.");
        split[17] = 2;
        ExpectInvalidFrame(split, "A match before the start of output was accepted.");
        byte[] sequence = new byte[64];
        for (int i = 0; i < 16; i++)
            WireBytes.WriteInt32LittleEndian(sequence.AsSpan(i * 4), 3 + i * 7);
        Assert(LuminCompressor.Compress(sequence).AsSpan().SequenceEqual("LUM3@\0\0\0\x03\x03\0\0\0\x07\0\0\0"u8),
            "The LUM3 progression frame changed.");
        foreach (int n in new[] { 0, 1, 31, 32, 63, 64, 1023, 4095, 4096, 16384, 65535, 65536, 1048599 })
        {
            var raw = BuildPseudoRandomPayload(n);
            for (int j = 48; j < n; j++)
                if (j % 48 < 38) raw[j] = raw[j - 48];
            foreach (var profile in new[] { LuminCompression.Turbo, LuminCompression.Fast,
                LuminCompression.Balanced, LuminCompression.Compact })
            {
                var frame = LuminCompressor.Compress(raw, profile);
                Assert(frame.AsSpan(0, 4).SequenceEqual("LUM3"u8) && frame.Length <= n + 9, "Invalid LUM3 bound.");
                Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(raw), "LUM3 round trip failed.");
                if (profile == LuminCompression.Turbo)
                    Assert(frame.AsSpan().SequenceEqual(LuminCompressor.Compress(raw)), "Turbo must be the default.");
            }
        }
    }

    /// <summary>Checks that an empty hash slot cannot produce a self-match at a window boundary.</summary>
    private static void Lum3WrappedProbes()
    {
        // End a long run so position 65536 occurs in each of the four ordered probes
        // and in the first single probe. Its low 16 bits equal the empty slot value.
        foreach (int offset in new[] { 0, 1, 2, 3, 16 })
        {
            byte[] input = new byte[65536 + 257];
            int start = 65536 - offset;
            for (int i = start; i < input.Length; i++)
                input[i] = (byte)(1 + (i - start) % 251);
            foreach (var profile in new[] { LuminCompression.Turbo, LuminCompression.Fast,
                         LuminCompression.Balanced, LuminCompression.Compact })
            {
                byte[] frame = LuminCompressor.Compress(input, profile);
                Assert(frame[8] == (profile == LuminCompression.Fast ? 1 : 6),
                    "Window boundary input did not exercise the command encoder.");
                Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(input),
                    "Wrapped probe selected its own position.");
            }
        }
    }

    /// <summary>Checks single-command tails on both sides of the widened match copy limits.</summary>
    private static void Lum3ShortDistanceTails()
    {
        foreach (int tail in new[] { 5, 30, 31, 32 })
        foreach (int length in new[] { 31, 32, 33, 65, 258, 259 })
        {
            const int prefix = 16;
            int size = prefix + length + tail;
            // A split command stores both length extensions before its literal data.
            int command = 11 + prefix + tail;
            byte[] frame = new byte[command + 7];
            "LUM3"u8.CopyTo(frame);
            WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), size);
            frame[8] = 1;
            frame[9] = prefix - 15;
            frame[10] = (byte)(length - 19);
            "abcdefghijklmnop"u8.CopyTo(frame.AsSpan(11));
            frame.AsSpan(11 + prefix, tail).Fill(0xE1);
            frame[command] = 0xFF;
            frame[command + 3] = 3;

            byte[] expected = new byte[size];
            frame.AsSpan(11, prefix).CopyTo(expected);
            expected.AsSpan(size - tail).Fill(0xE1);
            byte[] guarded = new byte[size + 64];
            for (int distance = 1; distance <= prefix; distance++)
            {
                frame[command + 1] = (byte)distance;
                for (int i = prefix; i < size - tail; i++)
                    expected[i] = expected[i - distance];
                guarded.AsSpan().Fill(0xDB);
                Assert(LuminCompressor.Decompress(frame, guarded.AsSpan(17, size)) == size &&
                    guarded.AsSpan(17, size).SequenceEqual(expected), "Short-distance match changed.");
                Assert(guarded.AsSpan(0, 17).IndexOfAnyExcept((byte)0xDB) < 0 &&
                    guarded.AsSpan(17 + size).IndexOfAnyExcept((byte)0xDB) < 0, "Match overran its destination.");
            }
            frame[command + 1] = prefix + 1;
            ExpectInvalidFrame(frame, "Tail match preceded its available history.");
        }
    }

    /// <summary>Exercises packed lengths, a Huffman literal stream and a partial final lane.</summary>
    private static void TurboEntropyTables()
    {
        byte[] raw = BuildPseudoRandomPayload(131113);
        for (int i = 0; i < raw.Length; i++)
            raw[i] = i >= 11 && i % 11 < 7 ? raw[i - 11] : (byte)(raw[i] & 15);

        byte[] frame = LuminCompressor.Compress(raw);
        // Nine frame bytes, eight block bytes and the first stream size precede the code lengths.
        const int table = 21;
        Assert(frame[8] == 6 && frame[12] < 128 && WireBytes.Read<int>(frame.AsSpan(17)) != 0,
            "Expected a Huffman-coded literal stream without delta filtering.");
        byte[] guarded = new byte[raw.Length + 2];
        guarded.AsSpan().Fill(0xDB);
        Assert(LuminCompressor.Decompress(frame, guarded.AsSpan(1, raw.Length)) == raw.Length &&
            guarded.AsSpan(1, raw.Length).SequenceEqual(raw), "Entropy stream did not round trip.");
        Assert(guarded[0] == 0xDB && guarded[^1] == 0xDB, "Entropy decoder wrote outside the output.");

        foreach (byte pair in new byte[] { 0xFF, 0x11, 0 })
        {
            frame.AsSpan(table, 128).Fill(pair);
            ExpectInvalidFrame(frame, "Invalid, oversubscribed or empty code lengths were accepted.");
        }
    }

    /// <summary>Checks all lane ends with an independent one-bit codebook and a longer last lane.</summary>
    private static void TurboHuffmanLaneBoundaries()
    {
        const int lanes = 13, width = 1261, size = lanes * width + 2;
        const int table = 21, sizes = table + 128, data = sizes + 4 * (lanes - 1);
        const int bytes = (width + 7) / 8;
        byte[] frame = new byte[data + lanes * bytes + 7];
        "LUM3"u8.CopyTo(frame);
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), size);
        frame[8] = 6;
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(9), size);
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(17), frame.Length - table);
        frame[table] = 0x11;
        byte[] expected = new byte[size];
        for (int lane = 0; lane < lanes; lane++)
        {
            if (lane < lanes - 1)
                WireBytes.WriteInt32LittleEndian(frame.AsSpan(sizes + lane * 4), bytes);
            int count = lane == lanes - 1 ? width + 2 : width;
            for (int i = 0; i < count; i++)
            {
                byte bit = (byte)((i + lane) & 1);
                expected[lane * width + i] = bit;
                frame[data + lane * bytes + (i >> 3)] |= (byte)(bit << (i & 7));
            }
        }
        Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(expected), "Huffman lane boundary changed.");
        for (int lane = 0; lane < lanes; lane++)
        {
            int last = data + (lane + 1) * bytes - 1;
            frame[last] |= 0x80;
            ExpectInvalidFrame(frame, "Nonzero Huffman lane padding was accepted.");
            frame[last] &= 0x7F;
        }
        // Shorten one lane or consume the entire implicit last lane.
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(sizes), bytes - 1);
        ExpectInvalidFrame(frame, "A Huffman lane read past its end.");
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(sizes), 2 * bytes);
        ExpectInvalidFrame(frame, "An empty final Huffman lane was accepted.");
    }

    /// <summary>Combines raw distance planes with escapes in both halves of a length vector and a scalar tail.</summary>
    private static void TurboMixedCommandPlanes()
    {
        const int groups = 128, tail = 15, commands = groups * 16 + tail;
        const int data = commands + 5, packed = groups * (8 + 4) + tail + 8;
        const int low = 21 + data, high = low + 4 + commands;
        const int literals = high + 4 + commands, matches = literals + 4 + commands;
        const int size = data + 4 * commands + groups * (15 + 16 + 17 + 18) + tail * 2;
        byte[] frame = new byte[matches + 4 + packed];
        "LUM3"u8.CopyTo(frame);
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), size);
        frame[8] = 6;
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(9), data);
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(13), commands * 4);
        // Zero distance bytes encode a distance of one. Each match repeats its own literal.
        frame.AsSpan(literals + 4, commands).Fill(1);
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(matches), -packed);
        int escapes = matches + 4 + groups * 8;
        for (int g = 0; g < groups; g++)
        {
            int pair = matches + 4 + g * 8;
            frame[pair] = frame[pair + 5] = 0x0F;
            frame[pair + 1] = frame[pair + 7] = 0xF0;
            for (int j = 0; j < 4; j++)
                frame[escapes++] = (byte)(15 + j);
        }
        frame.AsSpan(escapes, tail).Fill(2);

        byte[] expected = new byte[size];
        int cursor = 0;
        for (int i = 0; i < commands; i++)
        {
            int index = commands - 1 - i;
            int extra = index >= groups * 16 ? 2 : (index & 15) switch
            {
                0 => 15, 5 => 16, 9 => 17, 15 => 18, _ => 0
            };
            frame[21 + i] = (byte)i;
            expected.AsSpan(cursor, 5 + extra).Fill((byte)i);
            cursor += 5 + extra;
        }
        Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(expected), "Mixed command planes changed.");
        ExpectInvalidFrame(frame[..(high + 4 + commands - 1)], "Truncated raw distance plane was accepted.");
        frame[matches + 4] = 0xFF;
        ExpectInvalidFrame(frame, "An escape beyond the packed length payload was accepted.");
    }

    /// <summary>Fills all 32 variable slots and exercises the extra delimiter after the last field.</summary>
    private static void TurboTemplateFieldLimit()
    {
        var text = new System.Text.StringBuilder();
        for (int row = 0; row < 64; row++)
        {
            // A unique first separator prevents a shorter repeating prefix.
            for (int column = 0; column < 31; column++)
                text.Append(row * 127 + column).Append(column == 0 ? '|' : ',');
            text.Append((row & 1) == 0 ? "true;" : "false;");
        }
        byte[] raw = System.Text.Encoding.ASCII.GetBytes(text.ToString());
        byte[] frame = LuminCompressor.Compress(raw);
        Assert(frame[8] == 9 && frame[9] == 32, "Expected a full-width template.");
        Assert(LuminCompressor.Decompress(frame).AsSpan().SequenceEqual(raw), "Template did not round trip.");
        frame[9] = 33;
        ExpectInvalidFrame(frame, "Template exceeded the descriptor table.");
    }

    /// <summary>Checks reserved modes, malformed command streams and automatic expansion limits.</summary>
    private static void RejectMalformedLum3()
    {
        var frame = LuminCompressor.Compress(new byte[256]);
        foreach (byte mode in new byte[] { 0, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 255 })
        {
            frame[8] = mode;
            ExpectInvalidFrame(frame, "Malformed LUM3 mode was accepted.");
        }
        frame[8] = 2;
        WireBytes.WriteInt32LittleEndian(frame.AsSpan(4), 64 * 1024 * 1024 + 1);
        Assert(LuminCompressor.GetDecompressedSize(frame) == 64 * 1024 * 1024 + 1, "Size inspection rejected a valid frame.");
        ExpectInvalidFrame(frame, "Automatic expansion exceeded the high-ratio cap.");
        byte[] raw = BuildLargeWindowPayload(192 * 1024);
        raw[0] ^= 1; // Break the row prefix so this exercises the block writer.
        var block = LuminCompressor.Compress(raw);
        Assert(block[8] == 6, "Expected a block frame.");
        WireBytes.WriteInt32LittleEndian(block.AsSpan(13), int.MaxValue);
        ExpectInvalidFrame(block, "Invalid command plane size was accepted.");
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
            int bound = LuminCompressor.GetMaxCompressedSize(length, LuminCompression.Lum2);
            byte[] buffer = Enumerable.Repeat((byte)0xA5, bound + 16).ToArray();
            int count = LuminCompressor.Compress(input, buffer.AsSpan(7, bound), LuminCompression.Lum2);
            Assert(count <= bound, "Compression exceeded its advertised bound.");
            Assert(buffer.AsSpan(0, 7).ToArray().All(b => b == 0xA5)
                && buffer.AsSpan(7 + count).ToArray().All(b => b == 0xA5), "Compression overwrote its exact output.");
            byte[] frame = buffer.AsSpan(7, count).ToArray();
            if (length <= 20)
                Assert(LuminCompressor.Compress(input, LuminCompression.Lum2).AsSpan().SequenceEqual(frame),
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
            Assert(LuminCompressor.Decompress(LuminCompressor.Compress(stale, LuminCompression.Lum2)).AsSpan().SequenceEqual(stale),
                "Changing the active hash width broke the round trip.");
            Assert(LuminCompressor.Compress(input, LuminCompression.Lum2).AsSpan().SequenceEqual(expected),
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

            int bound = LuminCompressor.GetMaxCompressedSize(input.Length, LuminCompression.Lum2);
            byte[] buffer = Enumerable.Repeat((byte)0xA5, bound + 2).ToArray();
            int written = LuminCompressor.Compress(input, buffer.AsSpan(1, bound), LuminCompression.Lum2);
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

            int bound = LuminCompressor.GetMaxCompressedSize(input.Length, LuminCompression.Lum2);
            byte[] output = Enumerable.Repeat((byte)0xA5, bound + 2).ToArray();
            int written = LuminCompressor.Compress(input, output.AsSpan(1, bound), LuminCompression.Lum2);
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
        Assert(LuminCompressor.Compress(repeated, LuminCompression.Lum2).AsSpan().SequenceEqual(expected),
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
        byte[] valid = LuminCompressor.Compress(new byte[65536], LuminCompression.Lum2);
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
        Assert(LuminCompressor.GetMaxCompressedSize(0, LuminCompression.Lum2) == 8, "The empty-frame bound changed.");
        Assert(LuminCompressor.GetMaxCompressedSize(2_130_836_464, LuminCompression.Lum2) == int.MaxValue, "The maximum bound overflowed.");
        foreach (int length in new[] { -1, int.MinValue, 2_130_836_465, int.MaxValue })
        {
            try
            {
                LuminCompressor.GetMaxCompressedSize(length, LuminCompression.Lum2);
            }
            catch (ArgumentOutOfRangeException)
            {
                continue;
            }
            throw new InvalidOperationException("An unrepresentable compression bound was accepted.");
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
