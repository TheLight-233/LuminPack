#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks fresh string runs, the transition to scalar handling and destination ownership.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringRunTest
{
    /// <summary>Checks initialized UTF-8 slots, fresh appends, repeated nulls and mixed-width content.</summary>
    [Fact]
    public void Utf8RefillsPreserveOnlyEqualStringsAndListOperations()
    {
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<TestStrictUtf8Length>();
        Check<TestStrictUtf8Token>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            string?[] expected = ["small", "next", null, null, "", "\u4e2d\u00ff\ud83d\ude00", "a\tb", "changed", new string('\u00e8', 70)];
            var json = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(expected).Replace("next", "n\\u0065xt"));
            string?[] before = expected.Select(x => x is null ? null : new string(x.AsSpan())).ToArray();
            before[2] = "old";
            before[7] = null;
            string?[] array = before.ToArray();
            var list = before.ToList();
            var enumerator = list.GetEnumerator();
            var original = array;
            LuminPackSerializer.DeserializeJson<string?[], TOptions>(json, ref array);
            LuminPackSerializer.DeserializeJson<List<string?>, TOptions>(json, ref list);
            Assert.Equal(expected, array);
            Assert.Same(original, array);
            Assert.Equal(expected, list);
            Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
            foreach (int i in new[] { 0, 1, 5, 6, 8 })
            {
                Assert.Same(before[i], array[i]);
                Assert.Same(before[i], list[i]);
            }
            list.RemoveRange(2, list.Count - 2);
            LuminPackSerializer.DeserializeJson<List<string?>, TOptions>(json, ref list);
            Assert.Equal(expected, list);
            Assert.Same(before[1], list[1]);
        }
    }

    /// <summary>Leaves a malformed UTF-8 token to the strict reader after publishing all completed list entries.</summary>
    [Fact]
    public void StrictUtf8RejectsInvalidSequencesInAnInitializedRun()
    {
        byte[] first = Encoding.UTF8.GetBytes("[\"first\",null,null,\"second\",\"");
        foreach (byte[] invalid in new byte[][] { [0xFF], [0xC0, 0x80], [0xED, 0xA0, 0x80], [0xF4, 0x90, 0x80, 0x80] })
        {
            byte[] input = [.. first, .. invalid, 34, 93];
            var prior = new string("second".AsSpan());
            var list = new List<string?> { "old", "old", "old", prior, "\uFFFD", "tail" };
            Assert.Throws<FormatException>(() =>
                LuminPackSerializer.DeserializeJson<List<string?>, TestStrictUtf8Length>(input, ref list));
            Assert.Equal(new string?[] { "first", null, null, "second", "\uFFFD", "tail" }, list);
            Assert.Same(prior, list[3]);
        }
    }

    /// <summary>Ensures queue publishers see every earlier slot when an unescape throws.</summary>
    /// <param name="count">The prefix size across the staging and refill boundaries.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(33)]
    public void Utf8QueueFailuresPublishTheCompletePrefix(int count)
    {
        string?[] values = Enumerable.Range(0, count).Select(i => i % 6 == 2 ? null : "entry-" + i).ToArray();
        byte[] bytes = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(values)[..^1] + ",\"broken\\");
        var queue = new Queue<string?>(Enumerable.Repeat("old", 16));
        var concurrent = new ConcurrentQueue<string?>(queue);
        Assert.Throws<FormatException>(() =>
            LuminPackSerializer.DeserializeJson<Queue<string?>, LuminPackUtf8LengthOptions>(bytes, ref queue));
        Assert.Throws<FormatException>(() =>
            LuminPackSerializer.DeserializeJson<ConcurrentQueue<string?>, LuminPackUtf8LengthOptions>(bytes, ref concurrent));
        Assert.Equal(values, queue);
        Assert.Equal(values, concurrent);
    }

    /// <summary>Bound every input window and stop before the separator of the next unread slot.</summary>
    [Fact]
    public void PrefixStopsAtTheFirstUnprovenToken()
    {
        byte[] data = Encoding.UTF8.GetBytes(" [\"abcd\",\"abcdefghijklmno\",\"bad\\tstring\",\"abcdefghijklmnop\"]");
        for (int length = 7; length < data.Length; length++)
        {
            ReadOnlySpan<byte> input = data.AsSpan(1, length);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeArrayStart<TestStrictUtf8Length>();
            Assert.True(reader.Read<TestStrictUtf8Length>());
            string[] slots = ["before", "x", "y", "after"];
            Assert.Equal(0, reader.ReadFreshStringRun<TestStrictUtf8Length>(Span<string>.Empty));
            Assert.Equal(0, reader.ReadFreshStringRun<TestUtf8Length>(slots));
            Assert.Equal(0, reader.ReadFreshStringRun<TestStrictUtf16Length>(slots));
            int count = reader.ReadFreshStringRun<TestStrictUtf8Length>(slots.AsSpan(1, 2));
            bool supported = Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && (Sse2.IsSupported || AdvSimd.Arm64.IsSupported);
            Assert.Equal(!supported || length < 18 ? 0 : length < 25 ? 1 : 2, count);
            Assert.Equal(count == 2 ? 25 : count == 1 ? 7 : 1, reader.Position);
            Assert.Equal(count == 0 ? LuminPackJsonReader.JsonTokenType.String : LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
            Assert.Equal(new[] { "before", count > 0 ? "abcd" : "x", count > 1 ? "abcdefghijklmno" : "y", "after" }, slots);
        }
    }

    /// <summary>Preserve existing list slots while appending and keep failed replacement arrays private.</summary>
    [Fact]
    public void InvalidSuffixPublishesOnlyCompletedListItems()
    {
        string seed = new('q', 9);
        string[] prefix = [seed, .. Enumerable.Range(1, 129).Select(i => "key-" + i)];
        string head = "[\"" + string.Join("\",\"", prefix) + "\"";
        foreach (string suffix in new[] { "", "}", ",]", ",\"bad\\qstring\"]", ",\"bad\u001f\"]", ",\"\\uD800\"]", "\"missing comma\"]",
            ",\"bad\\qstring with more than sixteen characters\"]", ",\"" + new string('x', 64) })
        {
            var bytes = Encoding.UTF8.GetBytes(head + suffix);
            string[] array = null!;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(bytes, ref array));
            Assert.Null(array);
            var list = new List<string> { seed };
            var original = list;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Length>(bytes, ref list));
            Assert.Same(original, list);
            Assert.Same(seed, list![0]);
            Assert.Equal(prefix, list);
        }
    }

    /// <summary>Validate every predicted boundary, including short last tokens and a width change.</summary>
    [Fact]
    public void EqualWidthsAreOnlyHints()
    {
        for (int width = 0; width <= 34; width++)
        {
            string[] items = Enumerable.Range(0, 41).Select(i => new string((char)('a' + i % 26), width)).ToArray();
            items[12] = "x\t\"\\";
            items[14] = new string('a', width + 1);
            items[15] = "\u00e9";
            items[32] = string.Empty;
            items[33] = new string(' ', width);
            byte[] data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(items);
            var array = LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(data);
            Assert.Equal(items, array);
            var list = new List<string> { items[0] };
            LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Length>(data, ref list);
            Assert.Equal(items, list);
            Assert.Same(items[0], list![0]);

            // A read can only consume a complete value and never the following comma.
            int stride = width + 3;
            int first = 1 + 5 * stride;
            for (int end = first; end < first + stride; end++)
            {
                ReadOnlySpan<byte> window = data.AsSpan(0, end);
                var reader = new LuminPackJsonReader(ref window, null!);
                reader.TryConsumeArrayStart<TestStrictUtf8Length>();
                Assert.True(reader.Read<TestStrictUtf8Length>());
                string[] slots = new string[9];
                slots[^1] = "guard";
                int count;
                try
                {
                    count = reader.ReadFreshStringRun<TestStrictUtf8Length>(slots.AsSpan(0, 8));
                }
                catch (FormatException)
                {
                    // With a full scan block and no closing quote the ordinary
                    // decoder can start the sixth value and report truncation.
                    Assert.InRange(end, first + 17, first + width + 1);
                    Assert.Equal(first + 1, reader.Position);
                    Assert.Equal(items[..5], slots[..5]);
                    Assert.Null(slots[5]);
                    Assert.Equal("guard", slots[^1]);
                    continue;
                }
                Assert.InRange(count, 0, 6);
                Assert.Equal(count == 0 ? 1 : count * stride, reader.Position);
                Assert.True(reader.Position <= end);
                Assert.Equal(items.AsSpan(0, count).ToArray(), slots.AsSpan(0, count).ToArray());
                Assert.Equal("guard", slots[^1]);
            }
        }
    }

    /// <summary>Never consume a malformed byte inside a group of equally spaced ASCII literals.</summary>
    [Fact]
    public void MalformedEqualWidthRunKeepsTheValidatedListPrefix()
    {
        foreach (int width in new[] { 1, 2, 3, 4, 7, 8, 13, 15, 16, 17, 23, 31, 32 })
        {
            var items = Enumerable.Repeat(new string('a', width), 19).ToArray();
            byte[] data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(items);
            int start = 2 + 8 * (width + 3);
            for (int i = 0; i < width + 3; i++)
            {
                byte original = data[start + i];
                data[start + i] = i % 2 == 0 ? (byte)0xff : (byte)0x1f;
                string[] array = null!;
                Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(data, ref array));
                Assert.Null(array);
                var list = new List<string>();
                Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Length>(data, ref list));
                Assert.Equal(items.Take(i > width ? 9 : 8), list);
                data[start + i] = original;
            }
        }
    }

    /// <summary>Compares shared-prefix array and list runs with independent checked string reads.</summary>
    [Fact]
    public void AdjacentStringsKeepDistinctStorageAndScratch()
    {
        string[] tokens =
        [
            string.Concat(Enumerable.Repeat("\u4e2d\U0001f389\u00e9", 12)),
            string.Concat(Enumerable.Repeat("a\\\\directory\\t", 8)),
            string.Concat(Enumerable.Repeat("\\n\\t\\\\\\\"", 18)),
            new string('p', 48) + "\\\\",
            new string('t', 60) + "\\u00e9",
            new string('k', 32) + "\\uD83D\\uDE00",
            new string('\u4e2d', 341),
            new string('\u4e2d', 342)
        ];
        foreach (string token in tokens)
        foreach (int width in new[] { 0, 1, 7, 15, 16, 17 })
        {
            string head = token + new string('p', width);
            string[] bodies = [token + "x", token + "y", token, head, head, token + "\\n", token + "\U0001f389", "done"];
            byte[] data = Encoding.UTF8.GetBytes("[\"" + string.Join("\",\"", bodies) + "\"]");
            var expected = System.Text.Json.JsonSerializer.Deserialize<string[]>(data)!;
            var array = LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(data);
            var list = LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Length>(data);
            Assert.Equal(expected, array);
            Assert.Equal(expected, list);
            Assert.NotSame(array[3], array[4]);
            Assert.NotSame(list[3], list[4]);

            ReadOnlySpan<byte> window = data;
            var batch = new LuminPackJsonReader(ref window, null!);
            var scalar = new LuminPackJsonReader(ref window, null!);
            batch.Utf8StringScratch = new byte[2048];
            scalar.Utf8StringScratch = new byte[2048];
            batch.TryConsumeArrayStart<TestStrictUtf8Length>();
            scalar.TryConsumeArrayStart<TestStrictUtf8Length>();
            Assert.True(batch.Read<TestStrictUtf8Length>());
            string[] slots = new string[5];
            int taken = batch.ReadFreshStringRun<TestStrictUtf8Length>(slots);
            if (taken == 0)
                continue;
            for (int i = 0; i < taken; i++)
            {
                Assert.True(scalar.Read<TestStrictUtf8Length>());
                string item = null!;
                scalar.Read<TestStrictUtf8Length>(ref item);
                Assert.Equal(item, slots[i]);
            }
            Assert.Equal(scalar.Position, batch.Position);
            Assert.Equal(scalar.CurrentTokenType, batch.CurrentTokenType);
            Assert.Equal(scalar.GrammarState, batch.GrammarState);
            Assert.Equal(scalar.Utf8StringScratch, batch.Utf8StringScratch);
        }
    }

    /// <summary>Never treats matching bytes as proof beyond a complete scalar or escape.</summary>
    [Fact]
    public void PrefixMissesLeaveTheFirstChangedByteForValidation()
    {
        string head = new string('a', 48);
        foreach (var pair in new[] { ("\\n", "\\t"), ("\\u0061", "\\u0062"), ("\u4e00", "\u4e01"), ("\U00010000", "\U00010001") })
        {
            byte[] input = Encoding.UTF8.GetBytes("[\"" + head + pair.Item1 + "\",\"" + head + pair.Item2 + "\",\"" + head + "\"]");
            var expected = System.Text.Json.JsonSerializer.Deserialize<string[]>(input);
            Assert.Equal(expected, LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(input));
        }

        string common = string.Concat(Enumerable.Repeat("\u03b1\u4e2d\U0001f600", 13));
        string before = "[\"" + common + "0\",\"" + common + "1\",\"";
        byte[] full = Encoding.UTF8.GetBytes(before + common + "2\",\"" + common + "3\"]");
        int start = Encoding.UTF8.GetByteCount(before);
        for (int i = start; i <= start + Encoding.UTF8.GetByteCount(common); i++)
        {
            byte saved = full[i];
            full[i] = 0xff;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(full));
            full[i] = saved;
        }

        foreach (string invalid in new[] { "\\q", "\\uD800", "\u001f", "\n" })
        {
            byte[] input = Encoding.UTF8.GetBytes(before + common + invalid + "\",\"" + common + "\"]");
            var list = new List<string>();
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Length>(input, ref list));
            Assert.Equal(new[] { common + "0", common + "1" }, list);
        }
    }

    /// <summary>A high byte or control in any lane must take the validating reader.</summary>
    [Fact]
    public void InvalidBytesCannotBecomeAscii()
    {
        foreach (byte invalid in new byte[] { 0, 31, 0x80, 0xc0, 0xe0, 0xf4, 0xff })
        {
            byte[] bytes = "[\"first\",\"abcdefghijklmno\",\"next-value\"]"u8.ToArray();
            for (int i = 10; i < 25; i++)
            {
                byte saved = bytes[i];
                bytes[i] = invalid;
                Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(bytes));
                bytes[i] = saved;
            }
        }
    }

    /// <summary>Exercise the transition between full ASCII vectors, escaped strings and multi-byte scalars.</summary>
    [Fact]
    public void LongLiteralsResumeAtTheFirstEscapedString()
    {
        string[] values = ["seed", .. Enumerable.Range(15, 100).Select(length => new string('z', length)),
            new string('x', 64) + "\n", "after\\escape", new string('\u96ea', 40), "done", null!, "a-long-final-string"];
        using var output = new LuminBufferWriter(true);
        LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, output);
        byte[] bytes = output.GetSpan().ToArray();
        Assert.Equal(values, System.Text.Json.JsonSerializer.Deserialize<string[]>(bytes));
        Assert.Equal(values, LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(bytes));
        Assert.Equal(values, LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Token>(bytes));
    }

    /// <summary>Copy only verified encoded prefixes and keep the actual characters of changed slots.</summary>
    [Fact]
    public void ChangingStringsShareOnlyAnIdenticalEncodedPrefix()
    {
        string[] parts = ["\u00e9", "\u6d77\U0001f9ed", "\t\\\"\r\n", "x\u001f", "A\ud800x", "\U0001f345"];
        using var output = new LuminBufferWriter(true);
        foreach (string part in parts)
        foreach (int width in new[] { 0, 1, 2, 3, 4, 7, 8, 15, 16, 17, 31, 32, 33 })
        {
            string shared = string.Concat(Enumerable.Repeat(part, 39));
            var values = Enumerable.Range(0, 24).Select(i => shared + new string((char)('A' + i), width)).ToArray();
            values[4] = shared + "\\'";
            values[7] = shared + "\u0000";
            values[10] = shared + "\U0001f603";
            values[12] = shared + "\ud800!";
            values[15] = shared + "\u0080";
            values[17] = shared[..^1] + "z";
            values[19] = shared[..8] + "X" + shared[9..];
            values[21] = null!;
            byte[] expected = ScalarArray(values);
            output.Reset();
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, output);
            Assert.Equal(expected, output.GetSpan().ToArray());
            using var fresh = new LuminBufferWriter(true);
            LuminPackSerializer.SerializeJson<List<string>, TestStrictUtf8Length>(values.ToList(), fresh);
            Assert.Equal(expected, fresh.GetSpan().ToArray());
        }
    }

    /// <summary>Resume at capacity boundaries, including a split supplementary scalar and a later null.</summary>
    [Fact]
    public void SharedWritesResumeAcrossGrowthAndSurrogateChanges()
    {
        string prefix = new('\u5317', 1018);
        string[] items = Enumerable.Range(0, 73).Select(i => prefix + i).ToArray();
        items[1] = prefix + "\ud83c\udf50";
        items[2] = prefix + "\ud83c\udf52";
        items[3] = prefix + "\ud83c";
        items[4] = prefix + "\ud83cZ";
        items[51] = null!;
        items[54] = prefix + "last";
        using var output = new LuminBufferWriter(true);
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < items.Length; j++)
                if (items[j] != null)
                    items[j] = new string(items[j].AsSpan());
            output.Reset();
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(items, output);
            Assert.Equal(ScalarArray(items), output.GetSpan().ToArray());
        }
    }

    /// <summary>Every slot, including the admission samples, must reflect its current value.</summary>
    [Fact]
    public void RepeatedLiteralsTrackChangesAcrossArraysAndLists()
    {
        string[] values = Enumerable.Range(0, 24).Select(i => new string('\u96ea', 40) + i).ToArray();
        values[2] = null!;
        values[3] = "";
        values[4] = "a\\b\"c\n";
        using var output = new LuminBufferWriter(true);
        for (int i = 0; i < 4; i++)
            Check();
        foreach (int at in new[] { 0, 1, 2, 3, 4, 7, values.Length / 2, values.Length - 1 })
        {
            string saved = values[at];
            foreach (string next in new[] { "a", "", null!, "\t\"\\\0", new string('z', 107), "\ud83d\ude00", "\ud800!" })
            {
                values[at] = next;
                Check();
            }
            values[at] = saved;
            Check();
        }
        Array.Reverse(values, 5, 6);
        Check();

        void Check()
        {
            byte[] expected = ScalarArray(values);
            output.Reset();
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, output);
            Assert.Equal(expected, output.GetSpan().ToArray());
            output.GetSpan().Fill(0xcd);
            output.Reset();
            LuminPackSerializer.SerializeJson<List<string>, TestStrictUtf8Token>(values.ToList(), output);
            Assert.Equal(expected, output.GetSpan().ToArray());
        }
    }

    /// <summary>Check exact copy boundaries, retention limits, unrelated windows and owner growth.</summary>
    [Fact]
    public void LiteralBodiesStayWithinTheCurrentWindow()
    {
        int[] widths = [63, 64, 65, 127, 128, 129, 191, 192, 193, 33, 257];
        using var source = new LuminBufferWriter(true);
        foreach (int count in new[] { 7, 8, 32, 256, 512, 513 })
        {
            string[] values = Enumerable.Range(0, count)
                .Select(i => new string((char)('a' + i % 26), widths[i % widths.Length])).ToArray();
            byte[] expected = ScalarArray(values);
            for (int i = 0; i < 3; i++)
            {
                source.Reset();
                LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, source);
                Assert.Equal(expected, source.GetSpan().ToArray());
            }
            source.ResetAndRelease();
            using var target = new LuminBufferWriter(true);
            var writer = new LuminPackJsonWriter(target);
            writer.WriteArrayStart<TestStrictUtf8Length>();
            writer.Write<TestStrictUtf8Length>(new string('x', 32700));
            writer.WriteArrayStart<TestStrictUtf8Length>();
            writer.WriteStringRun<TestStrictUtf8Length>(values);
            writer.WriteArrayEnd<TestStrictUtf8Length>();
            writer.Write<TestStrictUtf8Length>("tail");
            writer.WriteArrayEnd<TestStrictUtf8Length>();
            byte[] actual = writer.GetSpan().ToArray();
            Assert.True(actual.AsSpan(32704, expected.Length).SequenceEqual(expected));
            Assert.True(actual.AsSpan().EndsWith(",\"tail\"]"u8));

            var external = new System.Buffers.ArrayBufferWriter<byte>(1);
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, external);
            Assert.Equal(expected, external.WrittenSpan.ToArray());
        }
    }

    /// <summary>The thread must neither root old text nor rely on a retained entry surviving collection.</summary>
    [Fact]
    public void LiteralKeysAreCollectibleAndNewValuesCanBeWrittenAfterGc()
    {
        var values = Enumerable.Range(0, 32).Select(i => new string('a', 80) + i).ToArray();
        using var buffer = new LuminBufferWriter(true);
        var weak = FillAndReplace(values, buffer);
        GC.Collect();
        Assert.False(weak.IsAlive);
        byte[] expected = ScalarArray(values);
        for (int i = 0; i < 3; i++)
        {
            buffer.Reset();
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, buffer);
            Assert.Equal(expected, buffer.GetSpan().ToArray());
        }
    }

    /// <summary>Release the original sample after its writer frame has exited.</summary>
    /// <param name="values">A mutable source with one slot to replace.</param>
    /// <param name="buffer">A caller-owned writer reused for several operations.</param>
    /// <returns>A weak reference to the displaced string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference FillAndReplace(string[] values, LuminBufferWriter buffer)
    {
        var weak = new WeakReference(values[0]);
        for (int i = 0; i < 3; i++)
        {
            buffer.Reset();
            LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, buffer);
        }
        values[0] = new string('b', 100);
        return weak;
    }

    /// <summary>Write every element independently for an exact reference.</summary>
    /// <param name="values">The current contents of the array.</param>
    /// <returns>The bytes produced by the scalar writer.</returns>
    private static byte[] ScalarArray(string[] values)
    {
        using var output = new LuminBufferWriter(true);
        var writer = new LuminPackJsonWriter(output);
        writer.WriteArrayStart<TestStrictUtf8Length>();
        foreach (string item in values)
            writer.Write<TestStrictUtf8Length>(item);
        writer.WriteArrayEnd<TestStrictUtf8Length>();
        return writer.GetSpan().ToArray();
    }

    /// <summary>Compare owned list batches and the external element loop with scalar output.</summary>
    [Fact]
    public void ListWritesMatchScalarAcrossDestinations()
    {
        var values = Enumerable.Range(0, 512).Select(i => "key-" + i).ToList();
        values.AddRange([null!, "", "tab\t", new string('z', 99), "\u96ea\ud83d\ude00", "last"]);
        using var buffer = new LuminBufferWriter(true);
        var writer = new LuminPackJsonWriter(buffer);
        writer.WriteArrayStart<TestStrictUtf8Length>();
        for (int i = 0; i < values.Count; i++)
            writer.WriteElement<TestStrictUtf8Length>(values[i], i != 0);
        writer.WriteArrayEnd<TestStrictUtf8Length>();
        byte[] expected = writer.GetSpan().ToArray();
        buffer.Reset();
        LuminPackSerializer.SerializeJson<List<string>, TestStrictUtf8Length>(values, buffer);
        Assert.Equal(expected, buffer.GetSpan().ToArray());
        var external = new System.Buffers.ArrayBufferWriter<byte>(1);
        LuminPackSerializer.SerializeJson<List<string>, TestStrictUtf8Length>(values, external);
        Assert.Equal(expected, external.WrittenSpan.ToArray());
        buffer.Reset();
        LuminPackSerializer.SerializeJson<List<string>, TestUtf8Length>(values, buffer);
        Assert.Equal(expected, buffer.GetSpan().ToArray());
        buffer.Reset();
        LuminPackSerializer.SerializeJson<List<string>, TestStrictUtf16Length>(values, buffer);
        Assert.Equal(values, LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf16Length>(buffer.GetSpan().ToArray()));
    }

    /// <summary>Compare owner growth, unaligned fixed windows and the generated array against scalar writes.</summary>
    [Fact]
    public void MixedRunsMatchScalarBytes()
    {
        var items = new List<string> { "first", "second", "", null!, "x", "ab", "abc" };
        for (int length = 4; length <= 33; length++)
        {
            foreach (char ch in new[] { 'a', '\u007f', '\u0080', '\u0122', '\u805c', '\uffff', '"', '\\', '\n', '\0' })
            {
                items.Add(new string('x', length));
                items.Add(new string('y', length - 1) + ch);
            }
        }
        string[] values = items.ToArray();
        using var writerBuffer = new LuminBufferWriter(true);
        var scalar = new LuminPackJsonWriter(writerBuffer);
        scalar.WriteArrayStart<TestStrictUtf8Length>();
        foreach (string item in values)
            scalar.Write<TestStrictUtf8Length>(item);
        scalar.WriteArrayEnd<TestStrictUtf8Length>();
        byte[] expected = scalar.GetSpan().ToArray();
        using var output = new LuminBufferWriter(true);
        LuminPackSerializer.SerializeJson<string[], TestStrictUtf8Length>(values, output);
        Assert.Equal(expected, output.GetSpan().ToArray());
        Assert.Equal(values, LuminPackSerializer.DeserializeJson<string[], TestStrictUtf8Length>(expected));
        Assert.Equal(values, LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf8Token>(expected));
        byte[] guarded = Enumerable.Repeat((byte)0xa5, expected.Length + 2).ToArray();
        Span<byte> window = guarded.AsSpan(1, expected.Length);
        var writer = new LuminPackJsonWriter(ref window, null!);
        writer.WriteArrayStart<TestStrictUtf8Length>();
        writer.WriteStringRun<TestStrictUtf8Length>(values);
        Assert.False(writer.IsFirstElement);
        writer.WriteArrayEnd<TestStrictUtf8Length>();
        Assert.Equal(expected, writer.GetSpan().ToArray());
        Assert.Equal(0xa5, guarded[0]);
        Assert.Equal(0xa5, guarded[^1]);
    }
}
#endif
