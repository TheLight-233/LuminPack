using System.Buffers.Binary;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks strict UTF-8 record boundaries, canonical reuse and cursor publication.</summary>
public sealed class Utf8RecordRunTest
{
    /// <summary>Exercises every vector tail and the first and last scalars of each UTF-8 width.</summary>
    [Fact]
    public void UniformRunsAndSplitPairsMatchThePlatformEncoder()
    {
        for (int n = 1; n <= 65; n++)
        {
            CheckRecords(new string('\u007f', n));
            CheckRecords(new string(n % 2 == 0 ? '\u0080' : '\u07ff', n));
            CheckRecords(new string(n % 2 == 0 ? '\u0800' : '\uffff', n));
            CheckRecords(string.Concat(Enumerable.Repeat("\U00010000\U0010ffff", n)));
            CheckRecords(new string('\ud7ff', n) + "\U0001f31f" + new string('\ue000', 33) + "\\\"\t");
        }
    }

    /// <summary>Exercises each legal shuffle and each position of a supplementary scalar in mixed groups.</summary>
    [Fact]
    public void MixedGroupsKeepAllBytesIncludingBinaryControlCharacters()
    {
        const string widths = "A\u07ff\u4e2d";
        for (int mask = 0; mask < 81; mask++)
        {
            int combination = mask;
            var group = new char[4];
            for (int i = 0; i < group.Length; i++, combination /= 3)
                group[i] = widths[combination % 3];
            string run = string.Concat(Enumerable.Repeat(new string(group) + "\u0800\u00ff\\\"", 9));
            CheckRecords(run);
            CheckRecords(new string('\u4e2d', 16) + run + "\u0001\n");
        }

        for (int split = 0; split < 16; split++)
        {
            string start = new string('\u4e2d', 152 + split);
            string text = start + "\U0001f31f" + new string('\u03b2', 180) + "\U00010000";
            CheckRecords(text);
            CheckLengthRecord(text + "\0\t\\\"");
        }

        for (int mask = 0; mask < 256; mask++)
        {
            var group = new char[8];
            for (int bit = 0; bit < group.Length; bit++)
                group[bit] = (mask & (1 << bit)) == 0 ? '\u007f' : '\u0080';
            CheckRecords(string.Concat(Enumerable.Repeat("a\u07ff\u0080bc\u00ffde" + new string(group), 4)));
        }
    }

    /// <summary>Changes a single retained unit in every lane, including the overlapping tail and the chunk boundary.</summary>
    [Fact]
    public void ReuseRequiresEveryUnitToMatch()
    {
        foreach (string text in new[]
        {
            new string('\u4e2d', 35), new string('\u07ff', 31),
            string.Concat(Enumerable.Repeat("\U00010000\U0010ffff", 9)),
            new string('\u0800', 159) + "\U0001f31f" + new string('\u4e2d', 41)
        })
        {
            byte[] record = CreateLengthRecord(text);
            var candidate = text.ToCharArray();
            for (int i = 0; i < candidate.Length; i++)
            {
                candidate[i] ^= (char)1;
                string changed = new(candidate);
                candidate[i] = text[i];
                ReadOnlySpan<byte> input = record;
                var reader = new LuminPackReader(ref input);
                string? actual = changed;
                reader.Read<LuminPackUtf8LengthOptions>(ref actual);
                Assert.Equal(text, actual);
                Assert.NotSame(changed, actual);
                Assert.Equal(record.Length, reader.Position);
            }
        }
    }

    /// <summary>Validates the same text in all three built-in UTF-8 record formats.</summary>
    /// <param name="text">Nonempty input without embedded zero characters.</param>
    private static void CheckRecords(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        CheckRecord<LuminPackUtf8LengthOptions>(text, CreateLengthRecord(text, bytes));
        var variable = new List<byte>();
        AppendHeader(variable, bytes.Length);
        AppendHeader(variable, text.Length);
        variable.AddRange(bytes);
        CheckRecord<LuminPackUtf8VarIntOptions>(text, variable.ToArray());
        CheckRecord<LuminPackUtf8TokenOptions>(text, [.. bytes, 0]);
    }

    /// <summary>Checks the fixed-length profile, including embedded zero characters.</summary>
    /// <param name="text">The source string, possibly containing zero characters.</param>
    private static void CheckLengthRecord(string text) =>
        CheckRecord<LuminPackUtf8LengthOptions>(text, CreateLengthRecord(text));

    /// <summary>Builds the two fixed length fields independently of the serializer.</summary>
    /// <param name="text">The original string.</param>
    /// <param name="bytes">The platform encoding if already available.</param>
    /// <returns>The complete fixed-length record.</returns>
    private static byte[] CreateLengthRecord(string text, byte[]? bytes = null)
    {
        bytes ??= Encoding.UTF8.GetBytes(text);
        byte[] record = new byte[8 + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(record, bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(4), text.Length);
        bytes.CopyTo(record, 8);
        return record;
    }

    /// <summary>Appends a string length with the non-null bias.</summary>
    /// <param name="bytes">The expected record.</param>
    /// <param name="length">The byte count or UTF-16 unit count.</param>
    private static void AppendHeader(List<byte> bytes, int length)
    {
        int value = length + 1;
        while (value >= 128)
        {
            bytes.Add((byte)((value & 127) | 128));
            value >>= 7;
        }
        bytes.Add((byte)value);
    }

    /// <summary>Compares exact and worst-case windows and reuses only a complete canonical match.</summary>
    /// <typeparam name="TOptions">The compiled string profile.</typeparam>
    /// <param name="text">The UTF-16 source.</param>
    /// <param name="expected">The complete expected record.</param>
    private static void CheckRecord<TOptions>(string text, byte[] expected) where TOptions : struct, ILuminPackOptions
    {
        const int offset = 5;
        byte[] storage = new byte[offset + text.Length * 3 + 40];
        foreach (int capacity in new[] { expected.Length, storage.Length - offset - 7 })
        {
            storage.AsSpan().Fill(0xa5);
            var window = storage.AsSpan(offset, capacity);
            var writer = new LuminPackWriter(ref window);
            writer.Write<TOptions>(text);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(window[..expected.Length].SequenceEqual(expected));
            Assert.False(storage.AsSpan(0, offset).ContainsAnyExcept((byte)0xa5));
            Assert.False(storage.AsSpan(offset + expected.Length).ContainsAnyExcept((byte)0xa5));
        }

        string equal = new(text.ToCharArray());
        string changed = text[..^1] + "!";
        foreach (string? previous in new string?[] { null, equal, changed })
        {
            ReadOnlySpan<byte> source = storage.AsSpan(offset, expected.Length);
            var reader = new LuminPackReader(ref source);
            string? actual = previous;
            reader.Read<TOptions>(ref actual);
            Assert.Equal(expected.Length, reader.Position);
            Assert.Equal(text, actual);
            if (ReferenceEquals(previous, equal))
                Assert.Same(previous, actual);
            else
                Assert.NotSame(previous, actual);
        }
    }

    /// <summary>Rejects overlong forms, surrogate encodings and out-of-range scalars across block boundaries.</summary>
    [Fact]
    public void BadBytesAndCountsNeverPublishTheUnvalidatedRecord()
    {
        byte[][] illegal =
        [
            [0xc0, 0x80], [0xc1, 0xbf], [0xe0, 0x9f, 0xbf], [0xed, 0xa0, 0x80],
            [0xf0, 0x8f, 0xbf, 0xbf], [0xf4, 0x90, 0x80, 0x80], [0xf5, 0x80, 0x80, 0x80]
        ];
        for (int split = 0; split < 16; split++)
        {
            string start = "\u4e2d:" + new string('a', split);
            string suffix = new string('\u4e2d', 64);
            foreach (byte[] bad in illegal)
            {
                string scalar = bad.Length == 4 ? "\U00010000" : bad.Length == 3 ? "\u0800" : "\u0080";
                string text = start + scalar + suffix;
                byte[] payload = Encoding.UTF8.GetBytes(text);
                bad.CopyTo(payload, Encoding.UTF8.GetByteCount(start));
                Reject(payload, text.Length, text);
            }
        }

        foreach (string text in new[] { new string('a', 33), new string('\u007f', 65),
            new string('\u4e2d', 33), new string('\u03b2', 48),
            string.Concat(Enumerable.Repeat("\U0010ffff", 24)), new string('\u0800', 23) + "\U00010000" })
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            Reject(bytes, text.Length + 1, text);
            Reject(bytes, text.Length - 1, text);
            Reject(bytes[..^1], text.Length, text);
            for (int i = 0; i < bytes.Length; i++)
            {
                byte saved = bytes[i];
                bytes[i] = 0xff;
                Reject(bytes, text.Length, text);
                bytes[i] = saved;
            }
        }
    }

    /// <summary>Asserts failure at a nonzero record position for both fresh and reused strings.</summary>
    /// <param name="bytes">The complete malformed payload.</param>
    /// <param name="characters">The declared positive count.</param>
    /// <param name="existing">The string most similar to the payload.</param>
    private static void Reject(byte[] bytes, int characters, string existing)
    {
        const int start = 3;
        byte[] storage = new byte[start + 8 + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(storage.AsSpan(start), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(storage.AsSpan(start + 4), characters);
        bytes.CopyTo(storage, start + 8);
        foreach (string? original in new[] { null, existing })
        {
            ReadOnlySpan<byte> input = storage;
            var reader = new LuminPackReader(ref input);
            reader.Advance(start);
            string? current = original;
            try
            {
                reader.Read<LuminPackUtf8LengthOptions>(ref current);
            }
            catch (Exception error)
            {
                Assert.Contains("Failed in Utf8", error.Message);
                Assert.Same(original, current);
                Assert.Equal(start, reader.Position);
                continue;
            }
            Assert.Fail("Accepted malformed UTF-8 or an inconsistent character count.");
        }
    }

    /// <summary>Checks invalid UTF-16 preserves the original strict prefix and leaves the header unpublished.</summary>
    [Fact]
    public void UnpairedSurrogatesDoNotPublishAnIncompleteRecord()
    {
        foreach (char invalid in new[] { '\ud800', '\udfff' })
        for (int split = 0; split < 32; split++)
        {
            string prefix = new string('\u4e2d', 16) + new string('x', split);
            string text = prefix + invalid + new string('\u4e2d', 40);
            var bytes = new byte[text.Length * 3 + 8];
            bytes.AsSpan().Fill(0xa5);
            var span = bytes.AsSpan();
            var writer = new LuminPackWriter(ref span);
            try
            {
                writer.Write<LuminPackUtf8LengthOptions>(text);
            }
            catch (Exception error)
            {
                Assert.Contains("InvalidData", error.Message);
                Assert.Equal(0, writer.Position);
                Assert.False(span[..8].ContainsAnyExcept((byte)0xa5));
                var expected = Encoding.UTF8.GetBytes(prefix);
                Assert.True(span.Slice(8, expected.Length).SequenceEqual(expected));
                Assert.False(span[(8 + expected.Length)..].ContainsAnyExcept((byte)0xa5));
                continue;
            }
            Assert.Fail("Accepted an unpaired surrogate.");
        }
    }
}
