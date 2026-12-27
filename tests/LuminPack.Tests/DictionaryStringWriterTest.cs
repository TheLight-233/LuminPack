using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;
/// <summary>Protects cached string headers in dense and sparse dictionary writers.</summary>
public class DictionaryStringWriterTest
{
#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
    /// <summary>A short pair must neither publish the count nor advance the enclosing writer.</summary>
    [Fact]
    public void PartialTextWindowKeepsHeaderAndCursorUnpublished()
    {
        var values = new Dictionary<string, string>
        {
            ["a"] = "one", ["b"] = "", ["c"] = null!, ["end"] = new string('\u03bb', 190)
        };
        byte[] expected = BitConverter.GetBytes(values.Count).Concat(values.SelectMany(pair =>
            LuminPackSerializer.Serialize(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();
        const int prefix = 3;
        foreach (int room in new[] { 0, 3, 4, 15, 23, expected.Length - 1, expected.Length })
        {
            byte[] backing = new byte[prefix + expected.Length + 2];
            backing.AsSpan().Fill(0xB5);
            Span<byte> window = backing.AsSpan(1, prefix + room);
            var writer = new LuminPackWriter(ref window);
            writer.Advance(prefix);
            bool rejected = false;
            try
            {
                LuminPackSerializer.Serialize<Dictionary<string, string>, LuminPackUtf16LengthOptions>(ref writer, values);
            }
            catch (Exception error) when (error.Message.StartsWith("Span out of range", StringComparison.Ordinal))
            {
                rejected = true;
            }

            Assert.Equal(room < expected.Length, rejected);
            Assert.Equal(prefix + (rejected ? 0 : expected.Length), writer.Position);
            Assert.All(backing[..(prefix + 1)], value => Assert.Equal(0xB5, value));
            Assert.All(backing[(prefix + 1 + room)..], value => Assert.Equal(0xB5, value));
            if (rejected)
                Assert.All(backing.AsSpan(prefix + 1, sizeof(int)).ToArray(), value => Assert.Equal(0xB5, value));
            else
                Assert.Equal(expected, window[prefix..].ToArray());
        }
    }

    /// <summary>Preserves the count, cursor and guard bytes when sparse text pairs end at a window boundary.</summary>
    [Fact]
    public void SparseValuesRespectExactAndShortWindows()
    {
        var values = new Dictionary<int, string>();
        for (int i = 0; i < 87; i++)
            values.Add(-i, "removed");
        for (int i = 0; i < 87; i++)
            if (i % 8 != 7)
                Assert.True(values.Remove(-i));
        string[] texts = [null!, "", "a", "abcd", "caf\u00e9", "a\u4e2d", new string('x', 17), new string('y', 129)];
        int index = 0;
        foreach (int key in values.Keys.ToArray())
            values[key] = texts[index++ % texts.Length];
        values.Add(int.MinValue, "restored");
        byte[] expected = BitConverter.GetBytes(values.Count).Concat(values.SelectMany(pair =>
            BitConverter.GetBytes(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();

        foreach (int prefix in new[] { 0, 1, 3 })
        foreach (int room in new[] { 3, 4, 12, expected.Length - 1, expected.Length, expected.Length + 16 })
        {
            var storage = new byte[prefix + room + 2];
            storage.AsSpan().Fill(0xB5);
            Span<byte> window = storage.AsSpan(1, prefix + room);
            var writer = new LuminPackWriter(ref window);
            writer.Advance(prefix);
            bool rejected = false;
            try
            {
                LuminPackSerializer.Serialize<Dictionary<int, string>, LuminPackUtf16LengthOptions>(ref writer, values);
            }
            catch (Exception error) when (error.Message.StartsWith("Span out of range", StringComparison.Ordinal))
            {
                rejected = true;
            }

            Assert.Equal(room < expected.Length, rejected);
            Assert.Equal(prefix + (rejected ? 0 : expected.Length), writer.Position);
            Assert.All(storage[..(prefix + 1)], value => Assert.Equal(0xB5, value));
            Assert.Equal(0xB5, storage[^1]);
            if (rejected)
                Assert.All(window.Slice(prefix, Math.Min(sizeof(int), room)).ToArray(), value => Assert.Equal(0xB5, value));
            else
                Assert.Equal(expected, window.Slice(prefix, expected.Length).ToArray());
        }
    }

    /// <summary>A cursor in the backing array can still precede or exceed its active span.</summary>
    /// <param name="before">Whether the cursor precedes the active span.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TextWindowRejectsOutOfRangeCursor(bool before)
    {
        var values = new Dictionary<string, string> { ["one"] = "a" };
        byte[] backing = new byte[132];
        backing.AsSpan().Fill(0xB5);
        Span<byte> window = backing.AsSpan(2, 128);
        var writer = new LuminPackWriter(ref window);
        int offset = before ? -1 : window.Length + 1;
        writer.Cursor = ref backing[2 + offset];
        bool rejected = false;
        try
        {
            LuminPackSerializer.Serialize<Dictionary<string, string>, LuminPackUtf16LengthOptions>(ref writer, values);
        }
        catch (Exception error) when (error.Message.StartsWith("Span out of range", StringComparison.Ordinal))
        {
            rejected = true;
        }

        Assert.True(rejected);
        Assert.Equal(offset, writer.Position);
        Assert.All(backing, value => Assert.Equal(0xB5, value));
    }
#endif

    /// <summary>Compares collection output with the original element operations across every string recording mode.</summary>
    /// <param name = "encoding">The payload encoding.</param>
    /// <param name = "recording">The string framing mode.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8, LuminPackStringRecording.Length)]
    [InlineData(LuminPackStringEncoding.UTF16, LuminPackStringRecording.Length)]
    [InlineData(LuminPackStringEncoding.UTF8, LuminPackStringRecording.Token)]
    [InlineData(LuminPackStringEncoding.UTF16, LuminPackStringRecording.Token)]
    public void DenseSparseAndGrowingPayloadsKeepElementFraming(LuminPackStringEncoding encoding, LuminPackStringRecording recording)
    {
        var option = new TestSerializationProfile
        {
            StringEncoding = encoding,
            StringRecording = recording
        };
        foreach (bool sparse in new[]
        {
            false,
            true
        }

        )
        {
            var keyStrings = new Dictionary<string, long>();
            var valueStrings = new Dictionary<int, string>();
            var bothStrings = new Dictionary<string, string>();
            for (int i = 0; i < 120; i++)
            {
                string key = i + "\u4e2d";
                string value = i == 70 ? new string ('x', 40000) : i % 3 == 0 ? "" : "v" + i + "\u00e9";
                keyStrings.Add(key, -i);
                valueStrings.Add(i, value);
                bothStrings.Add(key, value);
            }

            if (sparse)
                for (int i = 1; i < 120; i += 3)
                {
                    keyStrings.Remove(i + "\u4e2d");
                    valueStrings.Remove(i);
                    bothStrings.Remove(i + "\u4e2d");
                }

            byte[] storage = new byte[200000];
            Span<byte> span = storage;
            var state = new LuminPackWriterOptionalState();
            var writer = new LuminPackWriter(ref span, state);
            int index = 0;
            writer.WriteCollectionHeader(keyStrings.Count);
            foreach (var pair in keyStrings)
            {
                WriteText(ref writer, pair.Key, option);
                index = writer.Position;
                writer.Advance(global::LuminPack.Core.LuminPackWriter.Write(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(writer.Buffer), (nint)(uint)index), pair.Value));
            }

            byte[] keyBytes = TestProfileSerializer.Serialize(keyStrings, option);
            Assert.Equal(storage.AsSpan(0, writer.Position).ToArray(), keyBytes);
            Assert.Equal(keyStrings.ToArray(), TestProfileSerializer.Deserialize<Dictionary<string, long>>(keyBytes, option).ToArray());
            writer = new LuminPackWriter(ref span, state);
            index = 0;
            writer.WriteCollectionHeader(valueStrings.Count);
            foreach (var pair in valueStrings)
            {
                index = writer.Position;
                writer.Advance(global::LuminPack.Core.LuminPackWriter.Write(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(writer.Buffer), (nint)(uint)index), pair.Key));
                WriteText(ref writer, pair.Value, option);
            }

            byte[] valueBytes = TestProfileSerializer.Serialize(valueStrings, option);
            Assert.Equal(storage.AsSpan(0, writer.Position).ToArray(), valueBytes);
            Assert.Equal(valueStrings.ToArray(), TestProfileSerializer.Deserialize<Dictionary<int, string>>(valueBytes, option).ToArray());
            writer = new LuminPackWriter(ref span, state);
            index = 0;
            writer.WriteCollectionHeader(bothStrings.Count);
            foreach (var pair in bothStrings)
            {
                WriteText(ref writer, pair.Key, option);
                WriteText(ref writer, pair.Value, option);
            }

            byte[] bothBytes = TestProfileSerializer.Serialize(bothStrings, option);
            Assert.Equal(storage.AsSpan(0, writer.Position).ToArray(), bothBytes);
            Assert.Equal(bothStrings.ToArray(), TestProfileSerializer.Deserialize<Dictionary<string, string>>(bothBytes, option).ToArray());
        }
    }

    /// <summary>Writes one element through the original string core and recording-width lookup.</summary>
    /// <param name = "writer">The caller-owned destination.</param>
    /// <param name = "value">The element's text.</param>
    /// <param name = "option">The statically selected test profile.</param>
    private static void WriteText(ref LuminPackWriter writer, string value, TestSerializationProfile option) => writer.WriteFor(option, value);
}
