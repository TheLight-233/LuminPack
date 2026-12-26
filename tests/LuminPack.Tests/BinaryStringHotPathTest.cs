using System.Text;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides binary string hot path test functionality.</summary>
public partial class BinaryStringHotPathTest
{
    /// <summary>Checks complete reserved records, including a wide last code unit after a compact prefix.</summary>
    [Fact]
    public void ReservedLengthRecordsKeepExactWireAndReuse()
    {
        foreach (int length in Enumerable.Range(0, 70).Concat(new[] { 95, 96, 97, 127, 128, 129, 257 }))
        foreach (string? text in new[] { null, new string('\u00ff', length), new string('x', length) + '\u4e2d', "\ud800" + new string('x', length) })
        {
            bool compact = text is { Length: > 0 } && text.All(c => c <= 255);
            int header = text == null ? -1 : text.Length * 2 + (compact ? 1 : 0);
            byte[] payload = text == null ? [] : compact ? Encoding.Latin1.GetBytes(text) : MemoryMarshal.AsBytes(text.AsSpan()).ToArray();
            byte[] bytes = Enumerable.Repeat((byte)0xCC, LuminPackWriter.Utf16RecordBound(text) + 2).ToArray();
            int written = LuminPackWriter.WriteReservedUtf16Record(ref bytes[1], text);
            Assert.Equal(sizeof(int) + payload.Length, written);
            Assert.Equal(header, WireBytes.Read<int>(bytes.AsSpan(1)));
            Assert.Equal(payload, bytes.AsSpan(1 + sizeof(int), payload.Length).ToArray());
            Assert.Equal(0xCC, bytes[0]);
            Assert.Equal(0xCC, bytes[^1]);
            ReadOnlySpan<byte> input = bytes.AsSpan(1, written);
            var reader = new LuminPackReader(ref input);
            string? decoded = reader.Read<LuminPackUtf16LengthOptions>((string?)null);
            Assert.Equal(text, decoded);
            Assert.Equal(written, reader.Position);
            reader.Position = 0;
            Assert.Same(text, reader.Read<LuminPackUtf16LengthOptions>(text));
            Assert.Equal(written, reader.Position);
        }
    }

    /// <summary>Checks changed lengths and both bytes of every retained character through the Latin-1 vector widths.</summary>
    [Fact]
    public void ShortLatin1ReuseComparesBothBytesOfEveryCharacter()
    {
        for (int length = 4; length <= 65; length++)
        {
            var chars = Enumerable.Range(0, length).Select(i => (char)(0xFF - i)).ToArray();
            string expected = new string(chars);
            byte[] storage = new byte[1 + sizeof(int) + length];
            WireBytes.Write<int>(storage.AsSpan(1), 2 * length + 1);
            Encoding.Latin1.GetBytes(expected, storage.AsSpan(1 + sizeof(int)));
            ReadOnlySpan<byte> input = storage.AsSpan(1);
            var reader = new LuminPackReader(ref input);
            Assert.Same(expected, reader.Read<LuminPackUtf16LengthOptions>(expected));
            foreach (string previous in new[] { expected[..^1], expected + "a" })
            {
                reader.Position = 0;
                Assert.Equal(expected, reader.Read<LuminPackUtf16LengthOptions>(previous));
                Assert.Equal(input.Length, reader.Position);
            }
            foreach (int mask in new[] { 1, 256 })
            for (int index = 0; index < length; index++)
            {
                chars[index] ^= (char)mask;
                string candidate = new string(chars);
                chars[index] = expected[index];
                reader.Position = 0;
                Assert.Equal(expected, reader.Read<LuminPackUtf16LengthOptions>(candidate));
                Assert.Equal(input.Length, reader.Position);
            }
        }
    }

    /// <summary>Checks the middle and overlapping tails of unaligned raw UTF-16 records.</summary>
    [Fact]
    public void MediumUtf16ComparesEveryCodeUnit()
    {
        for (int length = 16; length <= 25; length++)
        {
            string expected = new string('\u6F22', length);
            var bytes = new byte[1 + sizeof(int) + 2 * length];
            WireBytes.Write<int>(bytes.AsSpan(1), 2 * length);
            MemoryMarshal.AsBytes(expected.AsSpan()).CopyTo(bytes.AsSpan(1 + sizeof(int)));
            ReadOnlySpan<byte> input = bytes.AsSpan(1);
            var reader = new LuminPackReader(ref input);
            Assert.Same(expected, reader.Read<LuminPackUtf16LengthOptions>(expected));
            for (int index = 0; index < length; index++)
            {
                char[] candidate = expected.ToCharArray();
                candidate[index] ^= (char)0x0101;
                reader.Position = 0;
                Assert.Equal(expected, reader.Read<LuminPackUtf16LengthOptions>(new string(candidate)));
                Assert.Equal(input.Length, reader.Position);
            }
        }
    }

    /// <summary>Checks adjacent compact records with no spare bytes at the end of an unaligned slice.</summary>
    [Fact]
    public void PairedStringsUseExactWindowsAcrossVectorWidths()
    {
        int[] widths = [1, 3, 4, 7, 8, 16, 17, 31, 32, 33, 63, 64, 65, 129];
        foreach (int leftWidth in widths)
        foreach (int rightWidth in widths)
        {
            string a = new string('\u00e9', leftWidth);
            string b = new string('\u00ff', rightWidth - 1) + "x";
            byte[] storage = new byte[1 + LuminPackWriter.Utf16RecordBound(a) + LuminPackWriter.Utf16RecordBound(b)];
            int offset = 1 + LuminPackWriter.WriteReservedUtf16Record(ref storage[1], a);
            int end = offset + LuminPackWriter.WriteReservedUtf16Record(ref storage[offset], b);
            ReadOnlySpan<byte> input = storage.AsSpan(1, end - 1);
            var reader = new LuminPackReader(ref input);
            string? first = null, second = null;
            reader.ReadStringPair<LuminPackUtf16LengthOptions>(ref first, ref second);
            Assert.Equal(a, first);
            Assert.Equal(b, second);
            Assert.Equal(input.Length, reader.Position);

            reader.Position = 0;
            first = a;
            second = b;
            reader.ReadStringPair<LuminPackUtf16LengthOptions>(ref first, ref second);
            Assert.Same(a, first);
            Assert.Same(b, second);
            Assert.Equal(input.Length, reader.Position);
        }
    }

    /// <summary>Checks every truncated tail after a long compact record and sequential writes to one slot.</summary>
    [Fact]
    public void PairedStringsCommitTheFirstSlotBeforeTheTail()
    {
        string first = new string('\u00f1', 73);
        foreach (string? second in new[] { null, "", "ab", "abcd", new string('y', 16), new string('x', 17), "\u0100" })
        {
            byte[] storage = new byte[LuminPackWriter.Utf16RecordBound(first) + LuminPackWriter.Utf16RecordBound(second)];
            int firstWidth = LuminPackWriter.WriteReservedUtf16Record(ref storage[0], first);
            int width = firstWidth + LuminPackWriter.WriteReservedUtf16Record(ref storage[firstWidth], second);
            for (int length = firstWidth; length < width; length++)
            {
                ReadOnlySpan<byte> window = storage.AsSpan(0, length);
                var reader = new LuminPackReader(ref window);
                string? left = first;
                string? right = "unchanged";
                Exception? failure = null;
                try { reader.ReadStringPair<LuminPackUtf16LengthOptions>(ref left, ref right); }
                catch (Exception error) { failure = error; }
                Assert.NotNull(failure);
                Assert.Same(first, left);
                Assert.Equal("unchanged", right);
                Assert.Equal(firstWidth, reader.Position);
            }

            // Retain enough bytes beyond a short final token to exercise the complete pair window.
            ReadOnlySpan<byte> source = storage;
            var pair = new LuminPackReader(ref source);
            string? shared = first;
            pair.ReadStringPair<LuminPackUtf16LengthOptions>(ref shared, ref shared);
            Assert.Equal(second, shared);
            Assert.Equal(width, pair.Position);
        }
    }

    /// <summary>Publishes only the completed string if the second header or its payload is malformed.</summary>
    /// <param name="header">The invalid second record header.</param>
    [Theory]
    [InlineData(-2)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MaxValue - 1)]
    public void PairRejectsTheSecondRecordBeforeMoving(int header)
    {
        byte[] input = new byte[80];
        int firstWidth = LuminPackWriter.WriteReservedUtf16Record(ref input[0], "valid");
        WireBytes.Write<int>(input.AsSpan(firstWidth), header);
        string? first = null;
        string? second = "retained";
        ReadOnlySpan<byte> source = input;
        var reader = new LuminPackReader(ref source);
        Exception? failure = null;
        try { reader.ReadStringPair<LuminPackUtf16LengthOptions>(ref first, ref second); }
        catch (Exception error) { failure = error; }
        Assert.NotNull(failure);
        Assert.IsNotType<OverflowException>(failure);
        Assert.Equal(firstWidth, reader.Position);
        Assert.Equal("valid", first);
        Assert.Equal("retained", second);
    }

    /// <summary>Uses different closed kernels over the same state without retaining a mutable mode snapshot.</summary>
    [Fact]
    public void WriterModeSnapshotsFollowOptionMutationsAndCopies()
    {
        var state = new LuminPackWriterOptionalState();
        foreach (var encoding in new[] { LuminPackStringEncoding.UTF8, LuminPackStringEncoding.UTF16 })
        foreach (var recording in new[] { LuminPackStringRecording.Length, LuminPackStringRecording.Token })
        {
            var profile = new TestSerializationProfile { StringEncoding = encoding, StringRecording = recording };
            Span<byte> destination = new byte[64];
            var writer = new LuminPackWriter(ref destination, state);
            Span<byte> expected = new byte[64];
            var original = new LuminPackWriter(ref expected, state);
            writer.WriteFor(profile, "abc");
            if (encoding == LuminPackStringEncoding.UTF16)
            {
                if (recording == LuminPackStringRecording.Token) original.Write<LuminPackUtf16TokenOptions>("abc");
                else original.Write<LuminPackUtf16LengthOptions>("abc");
            }
            else if (recording == LuminPackStringRecording.Token) original.Write<LuminPackUtf8TokenOptions>("abc");
            else original.Write<LuminPackUtf8LengthOptions>("abc");
            Assert.Equal(original.Position, writer.Position);
            Assert.True(destination.SequenceEqual(expected));
        }
    }

    /// <summary>Verifies both dispatch overloads preserve all modes.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    /// <param name="recording">The recording used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, LuminPackStringRecording.Length)]
    [InlineData(LuminPackStringEncoding.UTF16, LuminPackStringRecording.Length)]
    [InlineData(LuminPackStringEncoding.UTF8, LuminPackStringRecording.Token)]
    [InlineData(LuminPackStringEncoding.UTF16, LuminPackStringRecording.Token)]
    public void BothDispatchOverloadsPreserveAllModes(LuminPackStringEncoding encoding, LuminPackStringRecording recording)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding, StringRecording = recording };
        var state = new LuminPackWriterOptionalState();
        var readState = new LuminPackReaderOptionalState();
        foreach (string? text in new[] { null, "", "a", "abcd1234", "\u4E2D\u6587\u00E9\uD83C\uDF1F" })
        {
            Span<byte> first = new byte[256], second = new byte[256];
            var writer1 = new LuminPackWriter(ref first, state);
            var writer2 = new LuminPackWriter(ref second, state);
            writer1.Advance(3);
            writer2.Advance(3);
            writer1.WriteFor(option, text);
            writer2.WriteFor(option, text);
            Assert.Equal(writer1.Position, writer2.Position);
            Assert.Equal(first.ToArray(), second.ToArray());
            var reader = new LuminPackReader(ref first, readState) { Position = 3 };
            Assert.Equal(recording == LuminPackStringRecording.Token ? text ?? "" : text, reader.ReadFor(option));
            Assert.Equal(writer1.Position, reader.Position);
        }
    }

    /// <summary>Verifies dispatch and direct writer match wire format at every short boundary.</summary>
    [Fact]
    public void DispatchAndDirectWriterMatchWireFormatAtEveryShortBoundary()
    {
        foreach (int length in Enumerable.Range(0, 70).Concat(new[] { 127, 128, 129, 257 }))
            foreach (string text in new[] { new string('x', length), new string('\u4e2d', length), string.Concat(Enumerable.Repeat("\u00e9\ud83c\udf1f", length)) })
                foreach (bool direct in new[] { false, true })
                {
                    var expected = Encoding.UTF8.GetBytes(text);
                    byte[] bytes = Enumerable.Repeat((byte)0xCC, expected.Length + 14).ToArray();
                    Span<byte> destination = bytes.AsSpan(1, expected.Length + 12);
                    var writer = new LuminPackWriter(ref destination);
                    int index = 4;
                    writer.Position = index;
                    // The library default is UTF-16; this checks the explicit UTF-8 length profile's two entries.
                    if (direct) writer.Write<LuminPackUtf8LengthOptions>(text); else writer.Write<LuminPackUtf8LengthOptions>(text, capacityReserved: false);
                    int written = writer.Position - index - 8;
                    Assert.Equal(expected.Length, written);
                    Assert.Equal(4, index);
                    Assert.Equal(expected.Length, WireBytes.Read<int>(bytes.AsSpan(5)));
                    Assert.Equal(text.Length, WireBytes.Read<int>(bytes.AsSpan(9)));
                    Assert.Equal(expected, bytes.AsSpan(13, written).ToArray());
                    Assert.All(bytes.Take(5).Concat(bytes.Skip(13 + written)), b => Assert.Equal((byte)0xCC, b));
                    ReadOnlySpan<byte> input = bytes.AsSpan(1, expected.Length + 12);
                    var reader = new LuminPackReader(ref input);
                    reader.Position = index;
                    Assert.Equal(text, reader.Read<LuminPackUtf8LengthOptions>((string?)null));
                    Assert.Equal(12 + written, reader.Position);
                }
    }

    /// <summary>Verifies slow decoder preserves unknown length and rejects forged length without advancing.</summary>
    [Fact]
    public void SlowDecoderPreservesUnknownLengthAndRejectsForgedLengthWithoutAdvancing()
    {
        foreach (string text in new[] { "abc", "abcdefgh", new string('a', 69), "\u4E2D\u6587\u00E9\uD83C\uDF1F" })
        {
            byte[] payload = Encoding.UTF8.GetBytes(text);
            foreach (int declared in new[] { 0, -1, text.Length, text.Length + 1, int.MaxValue })
            {
                byte[] bytes = new byte[8 + payload.Length];
                WireBytes.Write<int>(bytes, payload.Length);
                WireBytes.Write<int>(bytes.AsSpan(4), declared);
                payload.CopyTo(bytes, 8);
                if (declared <= 0 || declared == text.Length) Assert.Equal(text, Read(bytes));
                else Assert.ThrowsAny<Exception>(() => Read(bytes));
            }
        }

        // <summary>Reads  from the current input.</summary>
        // <param name="bytes">The bytes used by this operation.</param>
        // <returns>The result of the operation.</returns>
        static string? Read(byte[] bytes)
        {
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackReader(ref input);
            try { return reader.Read<LuminPackUtf8LengthOptions>((string?)null); }
            catch { Assert.Equal(0, reader.Position); throw; }
        }
    }

    /// <summary>Preserves exact payloads and destination boundaries for compact Latin-1 and raw UTF-16 records.</summary>
    [Fact]
    public void ComputedUtf16LengthsCopyExactRawCodeUnits()
    {
        var options = new TestSerializationProfile { StringEncoding = LuminPackStringEncoding.UTF16 };
        var state = new LuminPackWriterOptionalState();
        foreach (string text in Enumerable.Range(0, 70).Select(length => new string('x', length))
            .Concat(Enumerable.Range(1, 70).Select(length => new string('\u4e2d', length)))
            .Concat(new[] { "\uD800", "\uDC00", "first\0last", "\u4e2d\ud83c\udf1f\u00e9", new string('y', 100_000), new string('\u4e2e', 100_000) }))
        {
            bool compact = text.Length > 0 && text.All(c => c <= '\u00ff');
            int payloadLength = text.Length * (compact ? 1 : sizeof(char));
            byte[] bytes = Enumerable.Repeat((byte)0xCC, text.Length * sizeof(char) + 6).ToArray();
            Span<byte> destination = bytes.AsSpan(1, text.Length * sizeof(char) + sizeof(int));
            var writer = new LuminPackWriter(ref destination, state);
            writer.Write<LuminPackUtf16LengthOptions>(text);
            int written = writer.Position - 4;
            Assert.Equal(payloadLength, written);
            Assert.Equal(compact ? (text.Length << 1) | 1 : payloadLength, WireBytes.Read<int>(bytes.AsSpan(1)));
            if (compact)
                Assert.True(text.Select(c => (byte)c).SequenceEqual(bytes.Skip(5).Take(payloadLength)));
            else
                Assert.True(MemoryMarshal.AsBytes(text.AsSpan()).SequenceEqual(bytes.AsSpan(5, payloadLength)));
            Assert.Equal(0xCC, bytes[0]);
            Assert.Equal(0xCC, bytes[^1]);
        }
    }

    /// <summary>Verifies growth and invalid utf16 use the original fallback.</summary>
    [Fact]
    public void GrowthAndInvalidUtf16UseTheOriginalFallback()
    {
        var buffer = LuminBufferWriterPool.Rent();
        try
        {
            foreach (string text in new[] { new string('x', 200_000), new string('\u4e2d', 100_000), "short_after_growth" })
            {
                var writer = new LuminPackWriter(buffer);
                writer.Write<LuminPackUtf8LengthOptions>(text);
                int written = writer.Position - 8;
                Assert.Equal(Encoding.UTF8.GetByteCount(text), written);
                ReadOnlySpan<byte> input = writer.GetSpan();
                var reader = new LuminPackReader(ref input);
                Assert.Equal(text, reader.Read<LuminPackUtf8LengthOptions>((string?)null));
                Assert.Equal(input.Length, reader.Position);
            }
        }
        finally { LuminBufferWriterPool.Return(buffer); }

        foreach (string invalid in new[] { "\uD800", "abcd\uD800efgh", "\uDC00" + new string('x', 70) })
            Assert.ThrowsAny<Exception>(() => WriteInvalid(invalid));

        // <summary>Writes invalid to the current output.</summary>
        // <param name="value">The value consumed or produced by this operation.</param>
        static void WriteInvalid(string value)
        {
            Span<byte> span = new byte[512];
            var writer = new LuminPackWriter(ref span);
            writer.Write<LuminPackUtf8LengthOptions>(value);
        }
    }
}
