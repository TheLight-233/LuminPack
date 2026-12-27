using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the compact Latin-1 form of UTF-16 length string records and the raw form it falls back to.</summary>
public sealed class CompactStringRecordTest
{
#if NET8_0_OR_GREATER
    /// <summary>Checks a partial final block, the high byte of each code unit and unaligned source addresses.</summary>
    [Fact]
    public void LongCompactRecordsCompareBothBytesInEveryLane()
    {
        foreach (int length in new[] { 33, 63, 64, 65, 79, 80, 95, 96, 127, 128, 129, 143, 159, 191, 192, 193, 255, 256, 257, 513 })
        {
            char[] chars = Enumerable.Range(0, length).Select(i => (char)((i * 137 + 33) & 255)).ToArray();
            var text = new string(chars);
            byte[] record = LuminPackSerializer.Serialize(text);
            Assert.Equal(length + sizeof(int), record.Length);
            int start = 1 + length % 15;
            var bytes = new byte[record.Length + start];
            record.CopyTo(bytes, start);
            ReadOnlySpan<byte> input = bytes.AsSpan(start);
            string? current = null;
            Assert.Equal(record.Length, LuminPackSerializer.Deserialize(input, ref current));
            Assert.Equal(text, current);
            string? original = current;
            Assert.Equal(record.Length, LuminPackSerializer.Deserialize(input, ref current));
            Assert.Same(original, current);
            foreach (int mask in new[] { 1, 256 })
            {
                for (int i = 0; i < length; i++)
                {
                    chars[i] = (char)(text[i] ^ mask);
                    string stale = new string(chars);
                    chars[i] = text[i];
                    current = stale;
                    Assert.Equal(record.Length, LuminPackSerializer.Deserialize(input, ref current));
                    Assert.NotSame(stale, current);
                    Assert.Equal(text, current);
                }
            }
        }
    }

    /// <summary>Verifies publication and cursor boundaries across alternating empty and occupied medium slots.</summary>
    [Fact]
    public void MediumRunsStopBeforeAnyTruncatedRecord()
    {
        string[] values = Enumerable.Range(17, 8).Select(i => new string((i & 1) == 0 ? '\u00E9' : '\u4E2D', i))
            .Concat(new[] { "tail", new string('x', 25) }).ToArray();
        byte[][] records = values.Select(value => LuminPackSerializer.Serialize(value)).ToArray();
        byte[] wire = records.SelectMany(record => record).ToArray();
        foreach (int firstOccupied in new[] { 0, 1, 4, 8, values.Length })
        {
            var original = new string?[values.Length];
            for (int i = firstOccupied; i < values.Length; i += 3)
            {
                original[i] = new string(values[i].ToCharArray());
                if (i + 1 < values.Length)
                    original[i + 1] = new string('z', values[i + 1].Length);
            }
            int complete = 0;
            int consumed = 0;
            for (int cut = 0; cut <= wire.Length; cut++)
            {
                if (complete < records.Length && cut == consumed + records[complete].Length)
                    consumed += records[complete++].Length;
                var slots = (string?[])original.Clone();
                ReadOnlySpan<byte> input = wire.AsSpan(0, cut);
                var reader = new LuminPackReader(ref input);
                Exception? failure = null;
                try
                {
                    reader.ReadStrings<LuminPackUtf16LengthOptions>(slots);
                }
                catch (Exception error)
                {
                    failure = error;
                }
                Assert.Equal(cut == wire.Length, failure is null);
                Assert.Equal(consumed, reader.Position);
                for (int i = 0; i < slots.Length; i++)
                {
                    if (i >= complete || original[i] == values[i])
                        Assert.Same(original[i], slots[i]);
                    else
                        Assert.Equal(values[i], slots[i]);
                }
            }
        }
    }

    /// <summary>Checks both windows of each paired record, including differences only in the UTF-16 high byte.</summary>
    [Fact]
    public void RetainedPrefixRequiresEveryCharacterAndHeader()
    {
        for (int width = 4; width <= 16; width++)
        {
            string[] values = Enumerable.Range(0, 7).Select(i =>
                new string(Enumerable.Range(0, width).Select(j => (char)((37 * i + 67 * j) & 255)).ToArray())).ToArray();
            byte[] wire = LuminPackSerializer.Serialize(values);
            for (int slot = 0; slot < values.Length; slot++)
            {
                for (int index = 0; index < width; index++)
                {
                    foreach (int mask in new[] { 1, 256 })
                    {
                        var copy = (string[])values.Clone();
                        char[] chars = copy[slot].ToCharArray();
                        chars[index] = (char)(chars[index] ^ mask);
                        var stale = copy[slot] = new string(chars);
                        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref copy));
                        Assert.NotSame(stale, copy![slot]);
                        Assert.Equal(values[slot], copy[slot]);
                        for (int i = 0; i < values.Length; i++)
                            if (i != slot)
                                Assert.Same(values[i], copy[i]);
                    }
                }
            }

            // The first two pairs match. The last header or its payload may be incomplete.
            for (int end = wire.Length - width - sizeof(int); end < wire.Length; end++)
            {
                var copy = (string[])values.Clone();
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, end), ref copy));
                for (int i = 0; i < values.Length; i++)
                    Assert.Same(values[i], copy![i]);
            }
        }
    }

    /// <summary>Exercises width changes, null slots and a wide second record after a matched run.</summary>
    [Fact]
    public void RetainedPairsResumeAtTheFirstDifferentWidth()
    {
        string?[] values = ["abcd", "efgh", "abcde", "fghij", "klmno", "abcdefg", "hijklmn", "A\u0100BCDEF", null,
            "01234567", "89abcdef", new string('x', 23), string.Empty];
        var copy = values.Select(s => s is null ? null : new string(s.AsSpan())).ToArray();
        var before = copy.ToArray();
        byte[] wire = LuminPackSerializer.Serialize(values);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref copy));
        for (int i = 0; i < values.Length; i++)
            Assert.Same(before[i], copy![i]);
    }

    /// <summary>Checks compact strings between fixed fields in exact-size tuple and pair entries.</summary>
    [Fact]
    public void EmbeddedShortStringsLeaveAdjacentFieldsIntact()
    {
        foreach (int length in Enumerable.Range(0, 18))
        {
            string compact = new string('\u00ff', length);
            foreach (string? text in new[] { compact, compact + '\u0100', null })
            {
                const int prefix = 0x12345678;
                var item = (prefix, text, true);
                var pair = new KeyValuePair<int, string?>(prefix, text);
                var tuple = Tuple.Create(prefix, text, true);
                byte[] record = LuminPackSerializer.Serialize(text);
                byte[] fields = BitConverter.GetBytes(prefix).Concat(record).ToArray();
                byte[] expected = fields.Append((byte)1).ToArray();
                Assert.Equal(fields, LuminPackSerializer.Serialize(pair));
                Assert.Equal(expected, LuminPackSerializer.Serialize(item));
                Assert.Equal(expected.Prepend((byte)3).ToArray(), LuminPackSerializer.Serialize(tuple));
            }
        }
    }

    /// <summary>Checks UTF-8 prefix expansion and the exact-size fallback against independent canonical headers.</summary>
    [Fact]
    public void Utf8VarIntWritesKeepExactBytesAcrossHeaderWidths()
    {
        foreach (int length in new[] { 3, 16, 42, 43, 63, 126, 127, 128, 5460, 5461 })
        foreach (char unit in new[] { 'x', '\u00E9', '\u6C34' })
        {
            string value = new string(unit, length);
            byte[] payload = System.Text.Encoding.UTF8.GetBytes(value);
            using var stream = new MemoryStream();
            using var reference = new BinaryWriter(stream);
            reference.Write7BitEncodedInt(payload.Length + 1);
            reference.Write7BitEncodedInt(length + 1);
            reference.Write(payload);
            byte[] expected = stream.ToArray();

            foreach (int room in new[] { expected.Length - 1, expected.Length, length * 3 + 6 })
            {
                byte[] storage = Enumerable.Repeat((byte)0xCC, room + 5).ToArray();
                Span<byte> window = storage.AsSpan(2, room);
                var writer = new LuminPackWriter(ref window);
                Exception? error = null;
                try { writer.Write<LuminPackUtf8VarIntOptions>(value); }
                catch (Exception failure) { error = failure; }
                int written = room < expected.Length ? 0 : expected.Length;
                Assert.Equal(room < expected.Length, error is not null);
                Assert.Equal(written, writer.Position);
                Assert.True(window[..written].SequenceEqual(expected.AsSpan(0, written)));
                Assert.True(storage.AsSpan(0, 2).IndexOfAnyExcept((byte)0xCC) < 0);
                Assert.True(storage.AsSpan(2 + written).IndexOfAnyExcept((byte)0xCC) < 0);
            }
        }
    }

    /// <summary>Protects all scalar/vector paths and the three-character terminator case.</summary>
    [Fact]
    public void ShortLatin1PayloadKeepsEveryLengthValueAndBoundary()
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || !global::System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated) return;
        for (int length = 1; length <= 16; length++)
        {
            for (int value = 0; value <= 255; value++)
                for (int position = 0; position < length; position++)
                {
                    char[] chars = new string('x', length).ToCharArray();
                    chars[position] = (char)value;
                    CheckShortLatin1Payload(new string(chars), valid: true);
                }
            foreach (char value in new[] { '\u0100', '\u4e2d', '\ud800', '\uffff' })
                for (int position = 0; position < length; position++)
                {
                    char[] chars = new string('x', length).ToCharArray();
                    chars[position] = value;
                    CheckShortLatin1Payload(new string(chars), valid: false);
                }
        }
    }

    /// <summary>Checks exact logical bytes and both sides of the complete reserved destination.</summary>
    /// <param name="text">The in-contract one-to-sixteen-character input.</param>
    /// <param name="valid">Whether every code unit is Latin-1.</param>
    private static void CheckShortLatin1Payload(string text, bool valid)
    {
        int capacity = text.Length * 2;
        byte[] storage = Enumerable.Repeat((byte)0xCD, capacity + 16).ToArray();
        Span<byte> payload = storage.AsSpan(8, capacity);
        int header = StringSerializer.TryWriteShortLatin1Payload(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(payload), text);
        Assert.Equal(valid ? text.Length * 2 + 1 : 0, header);
        if (valid)
        {
            for (int i = 0; i < text.Length; i++) Assert.Equal((byte)text[i], payload[i]);
        }
        else Assert.All(storage, value => Assert.Equal((byte)0xCD, value));
        Assert.All(storage.Take(8).Concat(storage.Skip(8 + capacity)), value => Assert.Equal((byte)0xCD, value));
    }
#endif


    /// <summary>Checks opt-in variable headers, exact-sized writes, payload guards and immutable reuse.</summary>
    [Fact]
    public void VarIntRecordsPreservePayloadsAndReuse()
    {
        VerifyVarIntRecords<LuminPackUtf16VarIntOptions>();
        VerifyVarIntRecords<LuminPackUtf8VarIntOptions>();
        Assert.Equal(new byte[] { 0 }, WriteVarInt<LuminPackUtf16VarIntOptions>(null));
        Assert.Equal(new byte[] { 1 }, WriteVarInt<LuminPackUtf16VarIntOptions>(""));
        Assert.Equal(new byte[] { 4, 97 }, WriteVarInt<LuminPackUtf16VarIntOptions>("a"));
        Assert.Equal(new byte[] { 3, 0x2D, 0x4E }, WriteVarInt<LuminPackUtf16VarIntOptions>("\u4E2D"));
        Assert.Equal(new byte[] { 0, 0 }, WriteVarInt<LuminPackUtf8VarIntOptions>(null));
        Assert.Equal(new byte[] { 1, 1 }, WriteVarInt<LuminPackUtf8VarIntOptions>(""));
        Assert.Equal(new byte[] { 2, 2, 97 }, WriteVarInt<LuminPackUtf8VarIntOptions>("a"));
        Assert.Equal(new byte[] { 3, 0, 0, 0, 97 }, LuminPackSerializer.Serialize("a"));
    }

    /// <summary>Checks noncanonical, truncated, overflowing and inconsistent variable headers before publication.</summary>
    [Fact]
    public void VarIntRecordsRejectInvalidHeadersBeforePublication()
    {
        foreach (byte[] bytes in new byte[][] { [], [128], [128, 0], [255, 255, 255, 255, 15], [128, 128, 128, 128, 128], [4] })
        {
            Assert.ThrowsAny<Exception>(() => ReadVarInt<LuminPackUtf16VarIntOptions>(bytes));
        }
        foreach (byte[] bytes in new byte[][] { [0], [0, 1], [1, 0], [2, 1, 97], [2, 3, 97], [2, 2, 255], [2, 2] })
            Assert.ThrowsAny<Exception>(() => ReadVarInt<LuminPackUtf8VarIntOptions>(bytes));
        foreach (byte[] bytes in new byte[][] { [128], [128, 0], [4] })
        {
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackReader(ref input);
            string? current = "previous";
            bool failed = false;
            try { reader.Read<LuminPackUtf16VarIntOptions>(ref current); }
            catch (Exception) { failed = true; }
            Assert.True(failed);
            Assert.Equal(0, reader.Position);
            Assert.Equal("previous", current);
        }
    }

    /// <summary>Checks that a failed UTF-8 reuse read leaves a preceding successful record published.</summary>
    [Fact]
    public void Utf8VarIntReuseFailureKeepsTheCurrentRecordAndCursor()
    {
        foreach (byte[] invalid in new byte[][] { [0, 1], [3, 4, 97, 98], [3, 3, 97], [2, 2, 255], [128, 0, 2] })
        {
            ReadOnlySpan<byte> input = new byte[] { 2, 2, 97 }.Concat(invalid).ToArray();
            var reader = new LuminPackReader(ref input);
            string? current = "b";
            reader.Read<LuminPackUtf8VarIntOptions>(ref current);
            Assert.Equal("a", current);

            Exception? error = null;
            try { reader.Read<LuminPackUtf8VarIntOptions>(ref current); }
            catch (Exception failure) { error = failure; }
            Assert.NotNull(error);
            Assert.Equal("a", current);
            Assert.Equal(3, reader.Position);
        }
    }

    /// <summary>Checks canonical short headers and the outlined tail at a nonzero input position.</summary>
    /// <param name="hex">The canonical encoded header.</param>
    /// <param name="expected">The original signed length.</param>
    [Theory]
    [InlineData("00", -1)]
    [InlineData("01", 0)]
    [InlineData("7F", 126)]
    [InlineData("8001", 127)]
    [InlineData("FF7F", 16382)]
    [InlineData("808001", 16383)]
    [InlineData("FFFFFF7F", 268435454)]
    [InlineData("FFFFFFFF07", int.MaxValue - 1)]
    [InlineData("8080808008", int.MaxValue)]
    public void VarIntHeaderPublishesOnlyTheCompleteCanonicalPrefix(string hex, int expected)
    {
        byte[] header = Convert.FromHexString(hex);
        byte[] input = new byte[header.Length + 2];
        input[0] = 0xA5;
        header.CopyTo(input, 1);
        input[^1] = 0x5A;
        int offset = 1;
        Assert.Equal(expected, LuminPackReader.ReadVarIntHeader(input, ref offset));
        Assert.Equal(header.Length + 1, offset);
        Assert.Equal((byte)0x5A, input[offset]);
        for (int cut = 0; cut < header.Length; cut++)
        {
            byte[] prefix = input.AsSpan(0, cut + 1).ToArray();
            offset = 1;
            Assert.ThrowsAny<Exception>(() => LuminPackReader.ReadVarIntHeader(prefix, ref offset));
            Assert.Equal(1, offset);
        }
    }

    /// <summary>Retains the original caller offset when short or long headers are noncanonical or overflowing.</summary>
    /// <param name="hex">The invalid header, excluding its preceding sentinel.</param>
    [Theory]
    [InlineData("8000")]
    [InlineData("FF00")]
    [InlineData("808000")]
    [InlineData("FFFFFFFF0F")]
    [InlineData("8180808008")]
    [InlineData("8080808080")]
    public void InvalidVarIntHeaderLeavesTheCallerOffsetUnpublished(string hex)
    {
        byte[] input = new byte[hex.Length / 2 + 1];
        input[0] = 0xA5;
        Convert.FromHexString(hex).CopyTo(input, 1);
        int offset = 1;
        Assert.ThrowsAny<Exception>(() => LuminPackReader.ReadVarIntHeader(input, ref offset));
        Assert.Equal(1, offset);
        Assert.Equal((byte)0xA5, input[0]);
    }

    /// <summary>Compares exact sizes and guarded writes across scalar, vector and header boundaries.</summary>
    /// <typeparam name="TOptions">The variable-length encoding profile.</typeparam>
    private static void VerifyVarIntRecords<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        var texts = new List<string?> { null, "", "a", "\0", "\u00E9", "\u4E2D", "\uD83D\uDE00" };
        foreach (int length in new[] { 2, 3, 7, 8, 15, 16, 31, 32, 42, 43, 62, 63, 64, 126, 127, 128, 8191, 8192, 16383, 16384 })
        {
            texts.Add(new string('a', length));
            texts.Add(new string('\u4E2D', length));
        }
        foreach (string? text in texts)
        {
            byte[] bytes = WriteVarInt<TOptions>(text);
            Assert.Equal(text, ReadVarInt<TOptions>(bytes));
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackReader(ref input);
            Assert.Same(text, reader.Read<TOptions>(text));
            Assert.Equal(bytes.Length, reader.Position);
            foreach (int cut in new[] { 0, 1, bytes.Length / 2, bytes.Length - 1 }.Distinct().Where(c => c >= 0 && c < bytes.Length))
                Assert.ThrowsAny<Exception>(() => ReadVarInt<TOptions>(bytes.AsSpan(0, cut).ToArray()));
        }
    }

    /// <summary>Writes into the exact evaluated size and checks bytes on both sides of the destination.</summary>
    /// <typeparam name="TOptions">The variable-length encoding profile.</typeparam>
    /// <param name="text">The nullable string.</param>
    /// <returns>The encoded record.</returns>
    private static byte[] WriteVarInt<TOptions>(string? text) where TOptions : struct, ILuminPackOptions
    {
        var evaluator = new LuminPackEvaluator();
        int size = evaluator.GetStringLength<TOptions>(ref text);
        byte[] guarded = Enumerable.Repeat((byte)0xCD, size + 16).ToArray();
        Span<byte> output = guarded.AsSpan(8, size);
        var writer = new LuminPackWriter(ref output);
        writer.Write<TOptions>(text);
        Assert.Equal(size, writer.Position);
        Assert.All(guarded.Take(8).Concat(guarded.Skip(8 + size)), b => Assert.Equal((byte)0xCD, b));
        return output.ToArray();
    }

    /// <summary>Reads one complete variable-length string record.</summary>
    /// <typeparam name="TOptions">The variable-length encoding profile.</typeparam>
    /// <param name="bytes">The record bytes.</param>
    /// <returns>The decoded nullable string.</returns>
    private static string? ReadVarInt<TOptions>(byte[] bytes) where TOptions : struct, ILuminPackOptions
    {
        ReadOnlySpan<byte> input = bytes;
        var reader = new LuminPackReader(ref input);
        string? value = reader.Read<TOptions>((string?)null);
        Assert.Equal(bytes.Length, reader.Position);
        return value;
    }

    /// <summary>Returns Latin-1 and non-Latin-1 texts across every short-length kernel and longer vector paths.</summary>
    /// <returns>Texts of lengths 1 to 70, 255, 256, 1000 and 100,000.</returns>
    private static IEnumerable<string> Texts()
    {
        foreach (int length in Enumerable.Range(1, 70).Concat(new[] { 255, 256, 1000, 100_000 }))
        {
            yield return new string('x', length);
            yield return string.Create(length, 0, static (span, _) =>
            {
                for (int i = 0; i < span.Length; i++)
                    span[i] = (char)(i * 37 % 256);
            });
            // One character above U+00FF at the start, the middle and the end exercises a failed narrowing at
            // every block position.
            foreach (int at in new[] { 0, length / 2, length - 1 })
            {
                char[] chars = new string('\u00e9', length).ToCharArray();
                chars[at] = '\u0100';
                yield return new string(chars);
            }
        }
    }

    /// <summary>Checks equal instances and every mismatching byte at both ends of the vector comparison range.</summary>
    [Fact]
    public void RawUtf16ReuseRequiresEveryCodeUnitToMatch()
    {
        for (int length = 1; length <= 34; length++)
        {
            string text = new string(Enumerable.Range(0, length).Select(i => (char)(0x4100 + 17 * i)).ToArray());
            byte[] wire = LuminPackSerializer.Serialize(text);
            Assert.Equal(sizeof(int) + length * sizeof(char), wire.Length);
            byte[] buffer = new byte[wire.Length + 3];
            wire.CopyTo(buffer, 3);
            ReadOnlySpan<byte> input = buffer.AsSpan(3);
            var existing = new string(text.ToCharArray());
            string? current = existing;
            Assert.Equal(input.Length, LuminPackSerializer.Deserialize(input, ref current));
            Assert.Same(existing, current);

            for (int i = 0; i < length; i++)
            {
                foreach (int mask in new[] { 1, 256 })
                {
                    char[] chars = text.ToCharArray();
                    chars[i] = (char)(chars[i] ^ mask);
                    string different = new string(chars);
                    current = different;
                    Assert.Equal(input.Length, LuminPackSerializer.Deserialize(input, ref current));
                    Assert.NotSame(different, current);
                    Assert.Equal(text, current);
                }
            }

            for (int end = sizeof(int); end < wire.Length; end++)
            {
                current = existing;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(buffer.AsSpan(3, end), ref current));
                Assert.Same(existing, current);
            }
        }
    }

    /// <summary>Checks exact framing, fresh reads and equal-storage reuse for both payload forms.</summary>
    [Fact]
    public void RecordsUseTheCompactFormExactlyForLatin1Text()
    {
        foreach (string text in Texts())
        {
            bool latin1 = text.All(c => c <= '\u00ff');
            byte[] bytes = LuminPackSerializer.Serialize(text);
            int header = WireBytes.Read<int>(bytes);
            if (latin1)
            {
                Assert.Equal((text.Length << 1) | 1, header);
                Assert.Equal(4 + text.Length, bytes.Length);
                Assert.Equal(text.Select(c => (byte)c), bytes.Skip(4));
            }
            else
            {
                Assert.Equal(text.Length * 2, header);
                Assert.True(MemoryMarshal.AsBytes(text.AsSpan()).SequenceEqual(bytes.AsSpan(4)));
            }

            string? fresh = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref fresh));
            Assert.Equal(text, fresh);
            string? existing = new string(text.ToCharArray());
            string? reused = existing;
            LuminPackSerializer.Deserialize(bytes, ref reused);
            Assert.Same(existing, reused);
        }
    }

    /// <summary>Checks exact reservations, including the three-byte catalog identifier of the UTC zone.</summary>
    /// <param name="text">The compact or raw text following the marker.</param>
    [Theory]
    [InlineData("\u00FF")]
    [InlineData("\u00E9Z")]
    [InlineData("UTC")]
    [InlineData("\u00E4\0\u00FF")]
    [InlineData("\u6771\u4EAC")]
    [InlineData("a\u0100c")]
    public void ExactReservedTextNeverWritesPastItsPayload(string text)
    {
        int width = LuminPack.Code.LuminPackTimeZoneInfoCache.Utf16SnapshotRecordLength(text);
        byte[] storage = Enumerable.Repeat((byte)0xCD, width + 10).ToArray();
        Span<byte> window = storage.AsSpan(5, width);
        var writer = new LuminPackWriter(ref window);
        LuminPack.Code.LuminPackTimeZoneInfoCache.WriteTimeZoneText<LuminPackUtf16LengthOptions>(
            ref writer, text, 1, capacityReserved: true);
        Assert.Equal(width, writer.Position);
        Assert.Equal(1, window[0]);
        Assert.True(window[1..].SequenceEqual(LuminPackSerializer.Serialize(text)));
        Assert.False(storage.AsSpan(0, 5).ContainsAnyExcept((byte)0xCD));
        Assert.False(storage.AsSpan(5 + width).ContainsAnyExcept((byte)0xCD));
    }

    /// <summary>Checks every classification failure position around grouped vector tails against literal records.</summary>
    [Fact]
    public void ReservedRecordsPreserveLiteralBytesAndCanaries()
    {
        foreach (int length in Enumerable.Range(0, 34).Concat(new[]
        {
            47, 48, 49, 62, 63, 64, 65, 95, 96, 97, 127, 128, 129, 143, 144, 145, 191, 192, 193,
            255, 256, 257, 319, 320, 321, 511, 512, 513, 1025
        }))
        {
            char[] chars = Enumerable.Range(0, length).Select(index => (char)((index * 73 + 91) & 255)).ToArray();
            for (int changed = -1; changed < length; changed++)
            {
                char previous = changed < 0 ? default : chars[changed];
                if (changed >= 0) chars[changed] = changed % 2 == 0 ? '\u0100' : '\uD800';
                string text = new string(chars);
                bool compact = length != 0 && changed < 0;
                int rawBound = sizeof(int) + length * sizeof(char);
                int width = sizeof(int) + length * (compact ? 1 : sizeof(char));
                byte[] expected = new byte[width];
                WireBytes.WriteInt32LittleEndian(expected, compact ? length * 2 + 1 : length * 2);
                if (compact)
                    for (int index = 0; index < length; index++) expected[sizeof(int) + index] = (byte)chars[index];
                else
                    MemoryMarshal.AsBytes(text.AsSpan()).CopyTo(expected.AsSpan(sizeof(int)));
                foreach (int offset in new[] { 0, 1, 15, 31, 63 })
                {
                    byte[] output = new byte[rawBound + 128];
                    output.AsSpan().Fill(0xCD);
                    int written = LuminPackWriter.WriteReservedUtf16Record(ref output[offset], text);
                    Assert.Equal(width, written);
                    Assert.True(output.AsSpan(offset, width).SequenceEqual(expected));
                    Assert.False(output.AsSpan(0, offset).ContainsAnyExcept((byte)0xCD));
                    Assert.False(output.AsSpan(offset + width).ContainsAnyExcept((byte)0xCD));
                }
                if (changed >= 0) chars[changed] = previous;
            }
        }
    }

    /// <summary>Compares consecutive compact and raw records at each narrowing position and destination alignment.</summary>
    [Fact]
    public void ConsecutiveMediumRecordsMatchIndividualWrites()
    {
        var texts = new List<string?>();
        for (int length = 17; length <= 32; length++)
        {
            char[] chars = Enumerable.Range(0, length).Select(i => (char)((i * 73 + 91) & 255)).ToArray();
            string compact = new string(chars);
            for (int i = 0; i < length; i++)
            {
                texts.Add(compact);
                chars[i] = i % 2 == 0 ? '\u0100' : '\uD800';
                texts.Add(new string(chars));
                chars[i] = compact[i];
            }
        }

        texts.AddRange(new string?[] { null, string.Empty, new string('ä', 16), new string('\uD800', 33), new string('z', 24) });
        string?[] values = texts.ToArray();
        int capacity = values.Sum(value => sizeof(int) + (value?.Length ?? 0) * sizeof(char));
        foreach (int offset in new[] { 0, 1, 15, 31 })
        {
            byte[] expected = Enumerable.Repeat((byte)0xA5, offset + capacity + 32).ToArray();
            byte[] actual = (byte[])expected.Clone();
            Span<byte> expectedSpan = expected.AsSpan(offset, capacity);
            var single = new LuminPackWriter(ref expectedSpan);
            foreach (string? value in values) single.Write<LuminPackUtf16LengthOptions>(value);

            Span<byte> actualSpan = actual.AsSpan(offset, capacity);
            var writer = new LuminPackWriter(ref actualSpan);
            writer.WriteStrings<LuminPackUtf16LengthOptions>(values);
            Assert.Equal(single.Position, writer.Position);
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Checks that a candidate differing in any single character is replaced.</summary>
    [Fact]
    public void ReuseRejectsEveryDifferingCharacter()
    {
        foreach (char fill in new[] { 'a', '\uD800' })
        {
            foreach (int length in new[] { 1, 3, 4, 7, 8, 15, 16, 17, 31, 32, 33, 64, 300 })
            {
                string text = new string(fill, length);
                byte[] bytes = LuminPackSerializer.Serialize(text);
                for (int at = 0; at < length; at++)
                {
                    foreach (char other in new[] { 'b', '\u00e1', '\u0161' })
                    {
                        char[] chars = text.ToCharArray();
                        chars[at] = other;
                        string? candidate = new string(chars);
                        LuminPackSerializer.Deserialize(bytes, ref candidate);
                        Assert.Equal(text, candidate);
                    }
                }
            }
        }
    }

    /// <summary>Checks that raw UTF-16 records written before the compact form still decode and reuse.</summary>
    [Fact]
    public void RawRecordsOfLatin1TextRemainReadable()
    {
        foreach (string text in new[] { "a", "abcd", "abcdefgh", new string('q', 33), "caf\u00e9" })
        {
            byte[] bytes = new byte[4 + text.Length * 2];
            WireBytes.Write<int>(bytes, text.Length * 2);
            MemoryMarshal.AsBytes(text.AsSpan()).CopyTo(bytes.AsSpan(4));
            string? fresh = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref fresh));
            Assert.Equal(text, fresh);
            string? existing = new string(text.ToCharArray());
            string? reused = existing;
            LuminPackSerializer.Deserialize(bytes, ref reused);
            Assert.Same(existing, reused);
            byte[] raw = Wrap(bytes);
            CompactModel? model = null;
            LuminPackSerializer.Deserialize(raw, ref model);
            Assert.Equal(text, Assert.Single(model!.Names));
            var previous = model.Names[0];
            LuminPackSerializer.Deserialize(raw, ref model);
            Assert.Same(previous, model!.Names[0]);
        }
    }

    /// <summary>Checks null, empty and malformed headers, including truncated compact payloads.</summary>
    [Fact]
    public void HeadersAreValidatedBeforeThePayloadIsRead()
    {
        string? value = "previous";
        LuminPackSerializer.Deserialize(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, ref value);
        Assert.Null(value);
        value = "previous";
        LuminPackSerializer.Deserialize(new byte[] { 0, 0, 0, 0 }, ref value);
        Assert.Equal(string.Empty, value);
        value = "previous";
        LuminPackSerializer.Deserialize(new byte[] { 1, 0, 0, 0 }, ref value);
        Assert.Equal(string.Empty, value);
        foreach (byte[] malformed in new[]
        {
            new byte[] { 0xFD, 0xFF, 0xFF, 0xFF },
            new byte[] { 7, 0, 0, 0, (byte)'a', (byte)'b' },
            new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, (byte)'a' },
            new byte[] { 8, 0, 0, 0, (byte)'a', 0, (byte)'b', 0 },
            new byte[] { 3, 0 },
        })
        {
            string? fresh = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(malformed, ref fresh));
            string? candidate = "ab";
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(malformed, ref candidate));
            Assert.ThrowsAny<Exception>(() => { CompactModel? model = null; LuminPackSerializer.Deserialize(Wrap(malformed), ref model); });
            Assert.ThrowsAny<Exception>(() => { var model = new CompactModel { Names = { "ab" } }; LuminPackSerializer.Deserialize(Wrap(malformed), ref model); });
        }
    }

    /// <summary>Checks that a destination sized for the compact record accepts it without growth.</summary>
    [Fact]
    public void ExactlySizedDestinationsHoldTheCompactRecord()
    {
        var state = new LuminPackWriterOptionalState();
        foreach (string text in new[] { "a", "abcdefg", new string('z', 16), new string('z', 300) })
        {
            Span<byte> destination = new byte[4 + text.Length];
            var writer = new LuminPackWriter(ref destination, state);
            writer.Write<LuminPackUtf16LengthOptions>(text);
            Assert.Equal(destination.Length, writer.Position);
            ReadOnlySpan<byte> input = destination;
            var reader = new LuminPackReader(ref input);
            Assert.Equal(text, reader.Read<LuminPackUtf16LengthOptions>((string?)null));
        }

        Assert.ThrowsAny<Exception>(() =>
        {
            Span<byte> local = new byte[5];
            var writer = new LuminPackWriter(ref local, state);
            writer.Write<LuminPackUtf16LengthOptions>("\u0100");
        });
    }

    /// <summary>Checks buffer growth, nested collection reuse and the size evaluator against the written bytes.</summary>
    [Fact]
    public void NestedRecordsGrowAndReuseThroughEveryReader()
    {
        var value = new CompactModel();
        foreach (string text in Texts().Take(200))
            value.Names.Add(text);
        value.Names.Add(null);
        value.Names.Add("");
        byte[] direct = LuminPackSerializer.Serialize(value);
        using var buffer = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(value, buffer);
        Assert.Equal(direct, buffer.ToArrayAndReset());
        CompactModel? restored = null;
        LuminPackSerializer.Deserialize(direct, ref restored);
        Assert.Equal(value.Names, restored!.Names);
        var names = restored.Names.ToArray();
        LuminPackSerializer.Deserialize(direct, ref restored);
        for (int i = 0; i < names.Length; i++)
            Assert.Same(names[i], restored.Names[i]);
    }

    /// <summary>Checks that time zone snapshots written in the compact form still reuse cached zones.</summary>
    [Fact]
    public void TimeZoneSnapshotsRoundTripInTheCompactForm()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Compact/Zone", TimeSpan.FromHours(3), "Compact Zone", "Compact Standard");
        byte[] bytes = LuminPackSerializer.Serialize(zone);
        TimeZoneInfo? first = null, second = null;
        LuminPackSerializer.Deserialize(bytes, ref first);
        LuminPackSerializer.Deserialize(bytes, ref second);
        Assert.Equal(zone.ToSerializedString(), first!.ToSerializedString());
        Assert.Same(first, second);
    }

    /// <summary>Frames one malformed string record as the single element of a model list.</summary>
    /// <param name="record">The string record.</param>
    /// <returns>The model payload.</returns>
    private static byte[] Wrap(byte[] record)
    {
        byte[] model = LuminPackSerializer.Serialize(new CompactModel { Names = { "" } });
        // The empty element's four-byte record is the payload's final field.
        return model.AsSpan(0, model.Length - 4).ToArray().Concat(record).ToArray();
    }

    /// <summary>Holds reusable strings read through the generated list path.</summary>
    [LuminPackable]
    public sealed partial class CompactModel
    {
        /// <summary>Stores the strings.</summary>
        public List<string?> Names = new();
    }

    /// <summary>Checks that the allocating time-zone writer sizes its array to the exact compact or raw record.</summary>
    [Fact]
    public void TimeZoneSnapshotsAreExactlySized()
    {
        foreach (string display in new[] { "Display", "\u00C9t\u00E9", "\u4E2D\u6587" })
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("Compact/" + display.Length, TimeSpan.FromMinutes(345), display, "Standard");
            string text = zone.ToSerializedString();
            byte[] bytes = LuminPackSerializer.Serialize(zone);
            bool latin1 = text.All(c => c <= 'ÿ');
            Assert.Equal(1 + 4 + (latin1 ? text.Length : text.Length * 2), bytes.Length);
            TimeZoneInfo? copy = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref copy));
            Assert.Equal(text, copy!.ToSerializedString());
        }
    }
}
