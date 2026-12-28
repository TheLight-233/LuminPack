using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that batched string runs, string pairs and immutable-queue stack walks write exactly what one record
/// write per element does, across storage growth.</summary>
public sealed class StringRunWriteTest
{
    /// <summary>Returns strings covering null, empty, compact, raw, short-kernel and growth-forcing records.</summary>
    /// <param name="count">The number of strings.</param>
    /// <returns>The strings.</returns>
    private static string?[] Mixed(int count)
    {
        var values = new string?[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = (i % 11) switch
            {
                0 => null,
                1 => "",
                2 => "v" + i,
                3 => "\u00E9t\u00E9-" + i,
                4 => "\u4E2D\u6587-" + i,
                5 => new string('x', 4 + i % 13),
                6 => new string('y', 300 + i % 50),
                7 => new string('\u0100', 1 + i % 20),
                8 => i % 97 == 8 ? new string('z', 70_000) : "w",
                9 => new string('q', 16),
                _ => new string('ÿ', 17 + i % 40),
            };
        }
        return values;
    }

    /// <summary>Concatenates the root record of each string, which is also its element record.</summary>
    /// <param name="values">The strings.</param>
    /// <returns>The records.</returns>
    private static IEnumerable<byte> Records(IEnumerable<string?> values) => values.SelectMany(value => LuminPackSerializer.Serialize(value));

    /// <summary>Prefixes a count header.</summary>
    /// <param name="count">The count.</param>
    /// <param name="payload">The element records.</param>
    /// <returns>The complete collection record.</returns>
    private static byte[] Counted(int count, IEnumerable<byte> payload)
    {
        var header = new byte[4];
        WireBytes.Write<int>(header, count);
        return header.Concat(payload).ToArray();
    }

    /// <summary>Checks the raw bound and exact bytes at each width, including overlapping vector tails.</summary>
    [Fact]
    public void MixedPrefixesKeepCodeUnitsAndRespectRawBounds()
    {
        for (int length = 1; length <= 70; length++)
        {
            char[] text = Enumerable.Range(0, length).Select(i => (char)((i * 37 + 255) & 255)).ToArray();
            Verify(new string(text));
            foreach (int index in new[] { 0, length / 2, length - 1 })
            {
                char original = text[index];
                text[index] = index == 0 ? '\u0100' : '\uD800';
                Verify(new string(text));
                text[index] = original;
            }
        }

        static void Verify(string text)
        {
            string?[] items = [text, null, "", "\u00FF", "ab", "\u0100b", "xyz", "tail", text];
            var expected = new List<byte>();
            int count = 0, required = 0;
            foreach (string? item in items)
            {
                int length = item?.Length ?? 0;
                int raw = sizeof(int) + length * sizeof(char);
                // Earlier compact records may have needed more room than the next record's end.
                int capacity = expected.Count + raw;
                if (capacity > required)
                {
                    Check(capacity - 1, count + 1);
                    required = capacity;
                }
                bool compact = length > 0 && item!.All(unit => unit <= 255);
                int header = item is null ? -1 : compact ? (length << 1) | 1 : length * sizeof(char);
                var bytes = new byte[sizeof(int)];
                WireBytes.Write<int>(bytes, header);
                expected.AddRange(bytes);
                if (compact)
                    expected.AddRange(item!.Select(unit => (byte)unit));
                else
                    expected.AddRange(MemoryMarshal.AsBytes(item.AsSpan()).ToArray());
                count++;
                Check(required, count);
            }

            void Check(int capacity, int slots)
            {
                byte[] buffer = Enumerable.Repeat((byte)0xA5, capacity + 8).ToArray();
                Span<byte> window = buffer.AsSpan(3, capacity);
                var writer = new LuminPackWriter(ref window);
                Assert.Equal(count, writer.WriteStringPrefix<LuminPackUtf16LengthOptions>(items.AsSpan(0, slots)));
                Assert.Equal(expected.Count, writer.Position);
                var reference = Enumerable.Repeat((byte)0xA5, buffer.Length).ToArray();
                expected.CopyTo(reference, 3);
                Assert.Equal(reference, buffer);
            }
        }
    }

    /// <summary>Checks every small pair width, compact bytes, wide fallback and unaligned window boundaries.</summary>
    [Fact]
    public void ShortPairsKeepIndependentRecordWidths()
    {
        for (int first = 4; first < 8; first++)
        for (int second = 4; second < 8; second++)
        {
            string a = new string('ë', first);
            string b = new string('ÿ', second);
            foreach (string?[] pair in new string?[][] { [a, b], [a, new string('\u01ff', second)], [new string('\u0100', first), b] })
            {
                var expected = Records(pair).ToArray();
                int capacity = 2 * sizeof(int) + 2 * (first + second);
                byte[] output = Enumerable.Repeat((byte)0x9a, capacity + 2).ToArray();
                Span<byte> window = output.AsSpan(1, capacity);
                var writer = new LuminPackWriter(ref window);
                writer.WriteStrings<LuminPackUtf16LengthOptions>(pair);
                Assert.Equal(expected.Length, writer.Position);
                Assert.Equal(expected, output[1..(expected.Length + 1)]);
                Assert.Equal(0x9a, output[0]);
                Assert.All(output[(expected.Length + 1)..], value => Assert.Equal(0x9a, value));
            }
        }
    }

    /// <summary>Checks lists, arrays and immutable arrays of strings whose records cross several growth boundaries.</summary>
    [Fact]
    public void StringSpansMatchPerElementRecords()
    {
        foreach (int count in new[] { 0, 1, 7, 64, 3000 })
        {
            string?[] values = Mixed(count);
            byte[] expected = Counted(count, Records(values));
            Assert.Equal(expected, LuminPackSerializer.Serialize(values.ToList()));
            Assert.Equal(expected, LuminPackSerializer.Serialize(values));
            Assert.Equal(expected, LuminPackSerializer.Serialize(ImmutableArray.Create(values)));

            List<string?>? list = null;
            LuminPackSerializer.Deserialize(expected, ref list);
            Assert.Equal(values, list);
        }
    }

    /// <summary>Checks each pair of short widths with exact, partial and full raw capacity.</summary>
    [Fact]
    public void ShortStringPairsFitOnlyInsideTheirWindow()
    {
        for (int left = 4; left <= 16; left++)
        {
            for (int right = 4; right <= 16; right++)
            {
                string a = new string('\u00ff', left);
                string b = new string('\u00e9', right);
                Check([a, b, a, b, a]);
                if (left == right && left >= 8)
                {
                    Check([a, b, a, b, a, b, a, b, a, b, a, null, "end"]);
                    Check([a, b, a, b, a, b, a, b[..^1] + '\u754c', "change", a, b, a, b]);
                }
                Check([a, b, a, b[..^1] + '\u0100', null, "", "tail"]);
                Check([a, b, '\u0100' + a[1..], b, new string('x', 17)]);
            }
        }

        string seven = new string('à', 7);
        Check([seven, seven, seven, seven]);
        Check([seven, seven, seven, seven[..^1] + '\u0100']);
        Check([seven, seven, '\u0100' + seven[1..], seven]);
        Check([seven, seven, seven, seven, seven, null, "", "à", seven]);

        string equal = new string('ÿ', 12);
        string?[] changes = Enumerable.Range(4, 13).Select(i => new string('ç', i)).ToArray();
        Check([equal, equal, equal, equal, equal, equal, equal, "short", .. changes, null, "", "à", equal]);
        Check([equal, equal, equal, equal, equal, equal, "12345678", "123456789", .. changes,
            equal[..^1] + '\u0100', "à", "éè", "ûµä", new string('x', 17), equal]);

        static void Check(string?[] items)
        {
            byte[] expected = Records(items).ToArray();
            int raw = items.Sum(LuminPackWriter.Utf16RecordBound);
            foreach (int capacity in new[] { expected.Length, raw - 1, raw })
            {
                byte[] storage = Enumerable.Repeat((byte)0x5a, capacity + 10).ToArray();
                Span<byte> output = storage.AsSpan(5, capacity);
                var writer = new LuminPackWriter(ref output);
                writer.WriteStrings<LuminPackUtf16LengthOptions>(items);
                Assert.Equal(expected.Length, writer.Position);
                Assert.Equal(expected, writer.GetSpan().ToArray());
                Assert.False(storage.AsSpan(0, 5).ContainsAnyExcept((byte)0x5a));
                Assert.False(storage.AsSpan(5 + capacity).ContainsAnyExcept((byte)0x5a));

                ReadOnlySpan<byte> input = writer.GetSpan();
                var reader = new LuminPackReader(ref input);
                var result = new string?[items.Length];
                result[1] = items[1];
                reader.ReadStrings<LuminPackUtf16LengthOptions>(result);
                Assert.Same(items[1], result[1]);
                Assert.Equal(items, result);
                Assert.Equal(expected.Length, reader.Position);
            }
        }
    }

    /// <summary>Checks compact windows on either side of an unaligned field and verifies failure before any store.</summary>
    [Fact]
    public void ShortLatin1PairsKeepTheGapAndRejectWideInputBeforeWriting()
    {
        if (!System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated || Unsafe.SizeOf<IntPtr>() != 8)
            return;

        const int gap = 5;
        const byte guard = 0xa7;
        for (int left = 8; left <= 16; left++)
        for (int right = 8; right <= 16; right++)
        {
            string first = new string(Enumerable.Range(0, left).Select(i => (char)(255 - i)).ToArray());
            string second = new string(Enumerable.Range(0, right).Select(i => (char)(3 * i)).ToArray());
            int width = 2 * sizeof(int) + left + right;
            var expected = Enumerable.Repeat(guard, width + gap + 2).ToArray();
            var bytes = expected.ToArray();
            LuminPackSerializer.Serialize(first).CopyTo(expected, 1);
            LuminPackSerializer.Serialize(second).CopyTo(expected, 1 + sizeof(int) + left + gap);
            Assert.Equal(width, LuminPackWriter.TryWriteLatin1Pair(ref bytes[1], first, second, left, right, gap));
            Assert.Equal(expected, bytes);

            bytes.AsSpan().Fill(guard);
            for (int i = 0; i < left + right; i++)
            {
                string a = i < left ? first[..i] + '\u0100' + first[(i + 1)..] : first;
                int index = i - left;
                string b = index < 0 ? second : second[..index] + '\uD800' + second[(index + 1)..];
                Assert.Equal(0, LuminPackWriter.TryWriteLatin1Pair(ref bytes[1], a, b, left, right, gap));
                Assert.False(bytes.AsSpan().ContainsAnyExcept(guard));
            }
        }
    }

    /// <summary>Checks medium compact and raw records across both raw and exact compact output bounds.</summary>
    [Fact]
    public void MixedMediumStringSpansKeepCompleteRecordsAndCanaries()
    {
        var items = new List<string?> { "short", null, "" };
        for (int length = 16; length <= 65; length++)
        {
            string compact = new string('é', length);
            items.Add(compact);
            foreach (int offset in new[] { 0, length / 2, length - 1 })
            {
                char[] raw = compact.ToCharArray();
                raw[offset] = '\u4E2D';
                items.Add(new string(raw));
            }
        }

        string?[] values = items.ToArray();
        byte[] expected = Records(values).ToArray();
        foreach (int capacity in new[] { expected.Length, values.Sum(LuminPackWriter.Utf16RecordBound) })
        {
            byte[] storage = Enumerable.Repeat((byte)0xA5, capacity + 10).ToArray();
            Span<byte> destination = storage.AsSpan(5, capacity);
            var writer = new LuminPackWriter(ref destination);
            writer.WriteStrings<LuminPackUtf16LengthOptions>(values);

            Assert.Equal(expected.Length, writer.Position);
            Assert.Equal(expected, writer.GetSpan().ToArray());
            Assert.False(storage.AsSpan(0, 5).ContainsAnyExcept((byte)0xA5));
            Assert.False(storage.AsSpan(5 + capacity).ContainsAnyExcept((byte)0xA5));

            ReadOnlySpan<byte> input = writer.GetSpan();
            var reader = new LuminPackReader(ref input);
            var decoded = new string?[values.Length];
            reader.ReadStrings<LuminPackUtf16LengthOptions>(decoded);
            Assert.Equal(values, decoded);
            Assert.Equal(expected.Length, reader.Position);
        }
    }

    /// <summary>Checks the cursor, published slots and retained references at every truncation of a mixed string run.</summary>
    /// <param name="medium">Whether to start with occupied medium-width compact and raw slots.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StringSpanReadsPublishTheSamePrefixAsSingleRecords(bool medium)
    {
        string?[] values = ["four", "se\u00ffven!", "12345678", "123456789", new string('\u00e9', 16), "keep",
            "replace", new string('x', 17), "abc", "\u4e2d\u6587", null, "", "z"];
        if (medium)
            values = [new string('x', 17), new string('\u754c', 17), new string('á', 24), new string('\u5b57', 24),
                new string('ÿ', 20), new string('\u8a9e', 22), new string('a', 18), new string('x', 25), null, "", "end"];
        var initial = new string?[values.Length];
        if (medium)
        {
            initial[0] = new string('x', 17);
            initial[1] = new string('\u754c', 16) + "x";
            initial[2] = new string('á', 23) + "y";
            initial[3] = new string('\u5b57', 24);
        }
        initial[5] = new string(values[5]!.ToCharArray());
        initial[6] = "previous";
        CheckStringPrefix(values, initial);
    }

    /// <summary>Checks tiny compact strings across truncated records and transitions to the general decoder.</summary>
    /// <param name="characters">Whether the run starts with one-character strings.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TinyRunsRetainEqualCandidatesAndRespectRecordWidths(bool characters)
    {
        string?[] values = characters
            ? ["a", "\0", "\u00ff", "!", " ", "d", "ef", "ghi", "", null]
            : ["ab", "\u00ff\0x", "xy", "xyz", "pp", "seq", "four", "\u754c", null, ""];
        string?[] initial = [null, "old", "xy", "\u0178yz", "pp", new string(values[5]!.ToCharArray()), "old", "", null, "end"];
        CheckStringPrefix(values, initial);
    }

    /// <summary>Compares compact and raw records with a changed high or low byte in each lane.</summary>
    [Fact]
    public void ExtendedRunsRetainOnlyExactStrings()
    {
        foreach (int length in new[] { 25, 31, 32, 33, 40, 47, 48, 49, 56, 63, 64, 65, 79, 95, 96, 97, 128, 161 })
        {
            foreach (char fill in new[] { '\u00ff', '\u5b57' })
            {
                string text = new(fill, length);
                var bytes = new byte[3 + sizeof(int) + length * (fill > 255 ? 2 : 1)];
                LuminPackSerializer.Serialize(text).CopyTo(bytes, 3);
                ReadOnlySpan<byte> payload = bytes.AsSpan(3);
                var slot = new string?[1];
                char[] chars = text.ToCharArray();
                for (int i = 0; i < length; i++)
                {
                    foreach (int mask in new[] { 1, 256 })
                    {
                        chars[i] = (char)(fill ^ mask);
                        slot[0] = new string(chars);
                        chars[i] = fill;
                        var first = new LuminPackReader(ref payload);
                        first.ReadStrings<LuminPackUtf16LengthOptions>(slot);
                        Assert.Equal(payload.Length, first.Position);
                        Assert.Equal(text, slot[0]);
                        string? same = slot[0];
                        var again = new LuminPackReader(ref payload);
                        again.ReadStrings<LuminPackUtf16LengthOptions>(slot);
                        Assert.Same(same, slot[0]);
                    }
                }
            }
        }
    }

    /// <summary>Rejects an impossible compact or raw width after publishing a valid long string.</summary>
    /// <param name="header">A length word whose payload cannot fit in the input.</param>
    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(int.MaxValue - 1)]
    [InlineData(int.MaxValue - 3)]
    public void ExtendedRunsRejectOversizedRecords(int header)
    {
        string value = new('a', 68);
        byte[] bytes = LuminPackSerializer.Serialize(value).Concat(new byte[sizeof(int)]).ToArray();
        int offset = bytes.Length - sizeof(int);
        WireBytes.WriteInt32LittleEndian(bytes.AsSpan(offset), header);
        ReadOnlySpan<byte> input = bytes;
        var reader = new LuminPackReader(ref input);
        string?[] slots = [null, "previous"];
        Exception? failure = null;
        try { reader.ReadStrings<LuminPackUtf16LengthOptions>(slots); }
        catch (Exception error) { failure = error; }
        Assert.NotNull(failure);
        Assert.IsNotType<OverflowException>(failure);
        Assert.Equal(offset, reader.Position);
        Assert.Equal(value, slots[0]);
        Assert.Equal("previous", slots[1]);
    }

    /// <summary>Checks reuse and partial publication at every byte across successive width and encoding changes.</summary>
    [Fact]
    public void ExtendedRunsRespectEveryRecordBoundary()
    {
        string?[] values = [new string('a', 25), new string('\u5b57', 32), new string('b', 33), new string('c', 48),
            new string('d', 49), new string('\u5b57', 64), new string('e', 65), new string('\u754c', 80),
            new string('f', 129), new string('g', 41), new string('h', 26), null, "", "end"];
        var initial = new string?[values.Length];
        for (int i = 0; i < 11; i++)
            initial[i] = i % 3 == 0 ? new string(values[i]!.ToCharArray()) : i % 3 == 1 ? null : "old";
        initial[5] = new string(values[5]!.ToCharArray());
        CheckStringPrefix(values, initial);
    }

    /// <summary>Compares batch and individual cursor, failure and slot publication at all input lengths.</summary>
    /// <param name="values">The records to read.</param>
    /// <param name="initial">Prior slots, with a matching candidate at index five.</param>
    private static void CheckStringPrefix(string?[] values, string?[] initial)
    {
        byte[] records = Records(values).ToArray();
        for (int length = 0; length <= records.Length; length++)
        {
            string?[] expected = (string?[])initial.Clone();
            string?[] actual = (string?[])initial.Clone();
            ReadOnlySpan<byte> input = records.AsSpan(0, length);
            var single = new LuminPackReader(ref input);
            var batch = new LuminPackReader(ref input);
            Exception? singleFailure = null;
            Exception? batchFailure = null;
            try
            {
                for (int i = 0; i < expected.Length; i++)
                    single.Read<LuminPackUtf16LengthOptions>(ref expected[i]);
            }
            catch (Exception ex) { singleFailure = ex; }
            try { batch.ReadStrings<LuminPackUtf16LengthOptions>(actual); }
            catch (Exception ex) { batchFailure = ex; }
            Assert.Equal(length == records.Length, singleFailure is null);
            Assert.Equal(singleFailure?.GetType(), batchFailure?.GetType());
            Assert.Equal(single.Position, batch.Position);
            Assert.Equal(expected, actual);
            Assert.Same(initial[5], actual[5]);
        }
    }

    /// <summary>Checks that every binary profile keeps its own records through the batched entry point.</summary>
    [Fact]
    public void EveryProfileMatchesSingleRecordWrites()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            string?[] values = Mixed(500);
            var batched = LuminBufferWriterPool.Rent();
            var single = LuminBufferWriterPool.Rent();
            try
            {
                var first = new LuminPackWriter(batched);
                first.WriteStrings<TOptions>(values);
                first.WriteStringPairs<TOptions>(values, Enumerable.Reverse(values).ToArray());
                var second = new LuminPackWriter(single);
                foreach (string? value in values) second.Write<TOptions>(value);
                string?[] reversed = Enumerable.Reverse(values).ToArray();
                for (int i = 0; i < values.Length; i++)
                {
                    second.CheckBuffer();
                    second.Write<TOptions>(values[i]);
                    second.Write<TOptions>(reversed[i]);
                }
                Assert.Equal(second.GetSpan().ToArray(), first.GetSpan().ToArray());
            }
            finally
            {
                LuminBufferWriterPool.Return(batched);
                LuminBufferWriterPool.Return(single);
            }
        }
    }

    /// <summary>Checks both sorted dictionary writers against individual string records across buffer growth.</summary>
    [Fact]
    public void TreeStringPairsMatchPerElementRecordsAcrossGrowth()
    {
        var sorted = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        string?[] values = Mixed(180);
        for (int i = 0; i < values.Length; i++)
            sorted.Add(i.ToString("D3") + (i == 40 ? new string('\u0100', 70_000) : ""), values[i]);
        var immutable = sorted.ToImmutableSortedDictionary(StringComparer.Ordinal);
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf8VarIntOptions>();

        void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            byte[] expected = Counted(sorted.Count, sorted.SelectMany(pair =>
                LuminPackSerializer.Serialize<string, TOptions>(pair.Key).Concat(LuminPackSerializer.Serialize<string, TOptions>(pair.Value))));
            Assert.Equal(expected, LuminPackSerializer.Serialize<SortedDictionary<string, string?>, TOptions>(sorted));
            Assert.Equal(expected, LuminPackSerializer.Serialize<ImmutableSortedDictionary<string, string>, TOptions>(immutable));
        }
    }

    /// <summary>Checks every short fixed destination, including a compact pair that fits only through scalar writes.</summary>
    [Fact]
    public void CapturedStringPairsKeepFixedBufferBoundaries()
    {
        KeyValuePair<string, string?>[] pairs = [new("", null), new("key", "compact"), new("raw", "\u0100")];
        for (int room = 0; room <= 64; room++)
        {
            var expected = Run(false, room);
            var actual = Run(true, room);
            Assert.Equal(expected.failure, actual.failure);
            Assert.Equal(expected.position, actual.position);
            Assert.Equal(expected.bytes, actual.bytes);
        }

        (Type? failure, int position, byte[] bytes) Run(bool batch, int room)
        {
            byte[] bytes = Enumerable.Repeat((byte)0xA5, room + 8).ToArray();
            Span<byte> destination = bytes.AsSpan(4, room);
            var writer = new LuminPackWriter(ref destination);
            try
            {
                for (int i = 0; i < pairs.Length; i++)
                {
                    if (batch)
                    {
                        i += writer.WriteStringPairPrefix<LuminPackUtf16LengthOptions>(pairs.AsSpan(i));
                        if (i == pairs.Length) break;
                    }
                    writer.CheckBuffer();
                    writer.Write<LuminPackUtf16LengthOptions>(pairs[i].Key);
                    writer.Write<LuminPackUtf16LengthOptions>(pairs[i].Value);
                }
            }
            catch (Exception ex) { return (ex.GetType(), writer.Position, bytes); }
            return (null, writer.Position, bytes);
        }
    }

    /// <summary>Checks dense and sparse dictionary records and cursor publication across retained-buffer growth.</summary>
    [Fact]
    public void DictionaryStringPairsKeepRecordsAndFollowingCursor()
    {
        string?[] values = Mixed(200);
        var strings = new Dictionary<string, string?>(StringComparer.Ordinal);
        var scalars = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < values.Length; index++)
        {
            string key = index.ToString("D3") + (index == 41 ? new string('\u0100', 70_000) : "\u00e9");
            strings.Add(key, values[index]);
            scalars.Add(key, index);
        }

        Check();
        strings.Remove("015\u00e9");
        scalars.Remove("015\u00e9");
        Check();

        void Check()
        {
            const int tail = 91;
            byte[] tailBytes = LuminPackSerializer.Serialize(tail);
            byte[] expectedStrings = Counted(strings.Count, strings.SelectMany(pair => Records([pair.Key, pair.Value])));
            byte[] expectedScalars = Counted(scalars.Count, scalars.SelectMany(pair =>
                LuminPackSerializer.Serialize(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value))));
            IReadOnlyDictionary<string, string?> textInterface = strings;
            Assert.Equal(expectedStrings, LuminPackSerializer.Serialize(textInterface));
            using var textBuffer = new LuminBufferWriter(true);
            using var scalarBuffer = new LuminBufferWriter(true);
            var textWriter = new LuminPackWriter(textBuffer);
            var scalarWriter = new LuminPackWriter(scalarBuffer);
            LuminPackSerializer.Serialize(ref textWriter, in strings);
            LuminPackSerializer.Serialize(ref scalarWriter, in scalars);
            textWriter.Write(tail);
            scalarWriter.Write(tail);
            Assert.Equal(expectedStrings.Concat(tailBytes), textWriter.GetSpan().ToArray());
            Assert.Equal(expectedScalars.Concat(tailBytes), scalarWriter.GetSpan().ToArray());
        }
    }

    /// <summary>Checks the wire order of both parts of a wrapped queue and the bottom-to-top stack storage.</summary>
    [Fact]
    public void WrappedQueueAndStackMatchIndividualStringRecords()
    {
        string?[] values = Mixed(96);
        var queue = new Queue<string?>(values);
        for (int i = 0; i < 31; i++) queue.Enqueue(queue.Dequeue());
        string?[] ordered = values.Skip(31).Concat(values.Take(31)).ToArray();
        var stack = new Stack<string?>(ordered);
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf8VarIntOptions>();

        void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            byte[] records = ordered.SelectMany(text => LuminPackSerializer.Serialize<string, TOptions>(text)).ToArray();
            byte[] stackBytes = Counted(ordered.Length, records);
            Assert.Equal(stackBytes, LuminPackSerializer.Serialize<Stack<string?>, TOptions>(stack));
            Assert.Equal(Counted(ordered.Length, new byte[8].Concat(stackBytes)), LuminPackSerializer.Serialize<Queue<string?>, TOptions>(queue));
        }
    }

    /// <summary>Checks that every bounded prefix writes exactly the complete records accepted by individual raw bounds.</summary>
    [Fact]
    public void StringPrefixRespectsTheRemainingFixedBuffer()
    {
        string?[] values = [new string('a', 17), new string('\u0100', 32), null, "", "a", "compact", "réservé", "\u0100\u0301", "end"];
        CheckStringPrefix(values);
    }

    /// <summary>Checks raw admission near the end of repeated compact pairs and a transition to wide text.</summary>
    [Fact]
    public void RepeatedCompactPairsRespectEveryPrefixBoundary()
    {
        for (int length = 4; length <= 16; length++)
        {
            string?[] values = Enumerable.Range(0, 6).Select(i => new string((char)(255 - i), length)).ToArray();
            CheckStringPrefix(values);
            values[5] = new string('\u0100', length);
            CheckStringPrefix(values);
        }
        CheckStringPrefix(["abcd", "efghijk", "lmno", "pqrst", "uvwxyz", "abcdefg"]);
    }

    /// <summary>Checks grouped markers and short strings at every group and buffer boundary.</summary>
    [Fact]
    public void NullAndEmptyRunsRespectEveryPrefixBoundary()
    {
        for (int length = 0; length <= 11; length++)
        {
            string?[] prefix = Enumerable.Range(0, length).Select(i => (i & 1) == 0 ? null : string.Empty).ToArray();
            CheckStringPrefix([.. prefix, "abc", null, "", "a", "xy", "long text", null, "\u0100", "end"]);
            CheckStringPrefix([.. Enumerable.Repeat<string?>(null, length), "", "abcd", "abcde", "abcdef", null]);
            CheckStringPrefix([.. Enumerable.Repeat("", length), null, "a", "xy", "\u00FF\u0100z", new string('x', 17)]);
        }
        CheckStringPrefix(["abcd", null, "xy", "", null, "abcdefgh", null, "abcdefghi", null]);
        CheckStringPrefix(["", null, "", null, null, "", null, "", null, "", null, "abc"]);
    }

    /// <summary>Compares the committed cursor, record count and guard bytes at every capacity.</summary>
    /// <param name="values">The contiguous string records.</param>
    private static void CheckStringPrefix(string?[] values)
    {
        int rawBound = values.Sum(value => sizeof(int) + (value?.Length ?? 0) * sizeof(char));
        for (int room = 0; room <= rawBound; room++)
        {
            byte[] actual = Enumerable.Repeat((byte)0xA5, room + 8).ToArray();
            byte[] expected = (byte[])actual.Clone();
            Span<byte> full = actual.AsSpan(3, room + 2);
            Span<byte> reference = expected.AsSpan(3, room + 2);
            var batch = new LuminPackWriter(ref full) { Position = 2 };
            var single = new LuminPackWriter(ref reference) { Position = 2 };
            int count = 0;
            foreach (string? value in values)
            {
                if (sizeof(int) + (value?.Length ?? 0) * sizeof(char) > reference.Length - single.Position) break;
                single.CheckBuffer();
                single.Write<LuminPackUtf16LengthOptions>(value);
                count++;
            }
            Assert.Equal(count, batch.WriteStringPrefix<LuminPackUtf16LengthOptions>(values));
            Assert.Equal(single.Position, batch.Position);
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Checks string-keyed sorted lists, whose pairs alternate key and value records.</summary>
    [Fact]
    public void SortedListPairsMatchPerElementRecords()
    {
        foreach (int count in new[] { 0, 1, 50, 2500 })
        {
            string?[] values = Mixed(count);
            var list = new SortedList<string, string?>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++) list.Add("k" + i.ToString("D5") + (i % 5 == 0 ? new string('è', i % 30) : ""), values[i]);
            byte[] expected = Counted(count, list.SelectMany(pair => Records(new[] { pair.Key, pair.Value })));
            Assert.Equal(expected, LuminPackSerializer.Serialize(list));

            SortedList<string, string?>? read = null;
            LuminPackSerializer.Deserialize(expected, ref read);
            Assert.Equal(list, read!);
        }
    }

    /// <summary>Checks key and raw scalar framing on both sides of a growth-forcing key.</summary>
    [Fact]
    public void SortedListScalarPairsMatchPerElementRecordsAcrossGrowth()
    {
        var list = new SortedList<string, long>(StringComparer.Ordinal) { [""] = long.MinValue };
        for (int i = 0; i < 96; i++)
        {
            string key = i.ToString("D3") + (i % 3 == 0 ? new string('\u0100', i == 48 ? 70_000 : 12) : "\u00e9");
            list.Add(key, long.MaxValue - i);
        }
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf8VarIntOptions>();

        void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            byte[] expected = Counted(list.Count, list.SelectMany(pair =>
                LuminPackSerializer.Serialize<string, TOptions>(pair.Key).Concat(LuminPackSerializer.Serialize<long, TOptions>(pair.Value))));
            Assert.Equal(expected, LuminPackSerializer.Serialize<SortedList<string, long>, TOptions>(list));
        }
    }

    /// <summary>Checks immutable queues before and after their back stack is reversed, and through their interface.</summary>
    [Fact]
    public void ImmutableQueueStacksMatchTheEnumeration()
    {
        var queue = ImmutableQueue<string?>.Empty;
        foreach (string? value in Mixed(400)) queue = queue.Enqueue(value);
        queue = queue.Dequeue().Enqueue("tail-1").Enqueue(null).Enqueue("tail-2");
        byte[] expected = Counted(queue.Count(), Records(queue));

        // A fresh queue has an uncached back stack. Serialization borrows traversal storage until a caller enumerates it.
        string?[] items = queue.ToArray().Append("late").ToArray();
        var fresh = ImmutableQueue.CreateRange(queue.ToArray()).Enqueue("late");
        Assert.False(LuminPackCollectionAccess.TryGetImmutableQueueStacks(fresh, out _, out _));
        byte[] freshExpected = Counted(items.Length, Records(items));
        Assert.Equal(freshExpected, LuminPackSerializer.Serialize(fresh));
        Assert.False(LuminPackCollectionAccess.TryGetImmutableQueueStacks(fresh, out _, out _));
        Assert.Equal(items, fresh.ToArray());
        Assert.True(LuminPackCollectionAccess.TryGetImmutableQueueStacks(fresh, out _, out _));
        Assert.Equal(freshExpected, LuminPackSerializer.Serialize(fresh));

        Assert.Equal(expected, LuminPackSerializer.Serialize(queue));
        IImmutableQueue<string?> asInterface = queue;
        Assert.Equal(expected, LuminPackSerializer.Serialize(asInterface));
        ImmutableQueue<string?>? read = null;
        LuminPackSerializer.Deserialize(expected, ref read);
        Assert.Equal(queue, read!);

        var numbers = ImmutableQueue<int>.Empty;
        for (int i = 0; i < 1000; i++) numbers = i % 3 == 0 && !numbers.IsEmpty ? numbers.Dequeue().Enqueue(i) : numbers.Enqueue(i);
        ImmutableQueue<int>? readNumbers = null;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(numbers), ref readNumbers);
        Assert.Equal(numbers, readNumbers!);
        Assert.Equal(new[] { "a" }, RoundTrip(ImmutableQueue<string>.Empty.Enqueue("a")));
        Assert.Empty(RoundTrip(ImmutableQueue<string>.Empty));

        static ImmutableQueue<string> RoundTrip(ImmutableQueue<string> value)
        {
            ImmutableQueue<string>? result = null;
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(value), ref result);
            return result!;
        }
    }

    /// <summary>Checks that reused memory keeps its exact storage, and other lengths publish new storage.</summary>
    [Fact]
    public void ReusedMemoryKeepsItsStorage()
    {
        byte[] bytes = LuminPackSerializer.Serialize((Memory<int>)Enumerable.Range(0, 100).ToArray());
        int[] backing = new int[120];
        Memory<int> target = backing.AsMemory(10, 100);
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.True(target.Span.SequenceEqual(Enumerable.Range(0, 100).ToArray()));
        Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray<int>(target, out var segment));
        Assert.Same(backing, segment.Array);
        Assert.Equal(10, segment.Offset);
        Assert.Equal(0, backing[9]);
        Assert.Equal(0, backing[110]);

        Memory<int> shorter = new int[99];
        LuminPackSerializer.Deserialize(bytes, ref shorter);
        Assert.Equal(100, shorter.Length);
        Assert.True(shorter.Span.SequenceEqual(Enumerable.Range(0, 100).ToArray()));
    }
}
