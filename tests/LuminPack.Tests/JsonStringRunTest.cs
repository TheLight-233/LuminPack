#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks fresh string runs, the transition to scalar handling and destination ownership.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringRunTest
{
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
            bool supported = IntPtr.Size == 8 && BitConverter.IsLittleEndian && (Sse2.IsSupported || AdvSimd.Arm64.IsSupported);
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
