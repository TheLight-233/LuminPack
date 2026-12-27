using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides json streaming writer test functionality.</summary>
public class JsonStreamingWriterTest
{
    /// <summary>Checks the committed prefix, exception and cursor around each floating-point capacity boundary.</summary>
    [Fact]
    public void FloatingRunsPreserveScalarOutputAndFailureOrder()
    {
        CheckFloatingWindows<LuminPackUtf8LengthOptions>();
        CheckFloatingWindows<LuminPackUtf16TokenOptions>();
        CheckFloatingWindows<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>();
        CheckFloatingWindows<LuminPackOptions<LuminPackUtf8TokenOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>();
    }

    /// <summary>Compares full and partial runs with the individual scalar operations.</summary>
    /// <typeparam name="TOptions">The compiled encoding and grammar profile.</typeparam>
    private static void CheckFloatingWindows<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        float[] singles = [0.125f, -0f, float.MaxValue, float.Epsilon, 1234.567f, float.PositiveInfinity, 1f];
        double[] doubles = [0.125, -0d, double.MaxValue, double.Epsilon, Math.PI, double.NaN, 1d];
        foreach (bool single in new[] { false, true })
        foreach (bool first in new[] { false, true })
        for (int capacity = 0; capacity <= 192; capacity++)
        {
            var expected = Run(false);
            var actual = Run(true);
            Assert.Equal(expected.Error, actual.Error);
            Assert.Equal(expected.Position, actual.Position);
            Assert.Equal(expected.First, actual.First);
            Assert.True(expected.Output.AsSpan().SequenceEqual(actual.Output));

            (Type? Error, int Position, bool First, byte[] Output) Run(bool batch)
            {
                byte[] bytes = new byte[capacity + 16];
                bytes.AsSpan().Fill(0xCD);
                Span<byte> window = bytes.AsSpan(5, capacity);
                var writer = new LuminPackJsonWriter(ref window, default!) { IsFirstElement = first };
                Type? error = null;
                try
                {
                    if (batch && single)
                        writer.WriteFloatingPointRun<TOptions>(singles, readBeforeSeparator: false);
                    else if (batch)
                        writer.WriteFloatingPointRun<TOptions>(doubles, readBeforeSeparator: true);
                    else if (single)
                        foreach (float item in singles)
                            writer.Write<TOptions>(item);
                    else
                        foreach (double item in doubles)
                            writer.Write<TOptions>(item);
                }
                catch (Exception failure) { error = failure.GetType(); }
                return (error, writer.Position, writer.IsFirstElement, bytes);
            }
        }
    }

    /// <summary>Checks when the next element is captured if the separator triggers an output callback.</summary>
    /// <param name="capture">Whether to read the item before the separator.</param>
    /// <param name="expected">The expected JSON after the callback.</param>
    [Theory]
    [InlineData(false, "[1,42.5,3.25]")]
    [InlineData(true, "[1,2.5,3.25]")]
    public void FloatingRunsRespectCaptureOrder(bool capture, string expected)
    {
        double[] values = [2.5, 3.25];
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, default!, 2);
        writer.WriteArrayStart<LuminPackUtf8LengthOptions>();
        writer.WriteByteRaw<LuminPackUtf8LengthOptions>((byte)'1');
        writer.SetFirstElement(false);
        output.OnGetMemory = () => values[0] = 42.5;
        writer.WriteFloatingPointRun<LuminPackUtf8LengthOptions>(values, capture);
        writer.WriteArrayEnd<LuminPackUtf8LengthOptions>();
        writer.FlushToBufferWriter();
        Assert.Equal(expected, Encoding.UTF8.GetString(output.ToArray()));
    }

    /// <summary>Checks aliasing between a pending source item and its JSON separator.</summary>
    /// <param name="capture">Whether to read the item before the separator.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingFloatingRunsKeepScalarLoadOrder(bool capture)
    {
        Assert.Equal(Write(false), Write(true));

        byte[] Write(bool batch)
        {
            byte[] bytes = new byte[160];
            Span<byte> window = bytes;
            Span<float> items = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(window[..12]);
            items[0] = 2.5f;
            items[1] = 3.25f;
            items[2] = 4.5f;
            var writer = new LuminPackJsonWriter(ref window, default!) { IsFirstElement = false };
            if (batch)
                writer.WriteFloatingPointRun<LuminPackUtf8LengthOptions>(items, capture);
            else
            {
                for (int i = 0; i < items.Length; i++)
                {
                    float item = items[i];
                    writer.WriteByteRaw<LuminPackUtf8LengthOptions>((byte)',');
                    writer.SetFirstElement(true);
                    writer.Write<LuminPackUtf8LengthOptions>(capture ? item : items[i]);
                }
            }
            return writer.GetSpan().ToArray();
        }
    }

    /// <summary>Checks exact UTF-8 decimal output across the 64-bit and base-billion quotient boundaries.</summary>
    [Fact]
    public void DecimalCoefficientsPreserveDigitsAndScaleAcrossSegments()
    {
        // At 2^64 * 10^9 the first quotient still needs 65 bits.
        (uint High, uint Middle, uint Low)[] coefficients =
        [
            (0, 0, 0), (0, uint.MaxValue, uint.MaxValue), (1, 0, 0), (1, 0, 1),
            (999_999_999, uint.MaxValue, uint.MaxValue), (1_000_000_000, 0, 0),
            (1_000_000_000, 0, 1), (1_000_000_000, 0, 999_999_999),
            (uint.MaxValue, uint.MaxValue, uint.MaxValue)
        ];
        var values = new List<decimal>();
        foreach (var (high, middle, low) in coefficients)
        {
            for (byte scale = 0; scale <= 28; scale++)
            {
                values.Add(new decimal((int)low, (int)middle, (int)high, false, scale));
                values.Add(new decimal((int)low, (int)middle, (int)high, true, scale));
            }
        }

        decimal[] payload = values.ToArray();
        var output = new ChunkWriter();
        LuminPackSerializer.SerializeJson<decimal[], LuminPackUtf8LengthOptions>(payload, output);
        Assert.Equal(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload), output.ToArray());
        Assert.True(output.CommitCount > 1);
    }

    /// <summary>Checks bounded and pooled integer digits through guarded segmented output in both encodings.</summary>
    [Fact]
    public void BigIntegerFormatsCrossOutputSegments()
    {
        CheckBigIntegerSegments<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckBigIntegerSegments<LuminPackUtf16LengthOptions>(Encoding.Unicode);
    }

    /// <summary>Checks decimal output uses the external-output path without losing pooled storage prematurely.</summary>
    /// <param name="encoding">The document encoding.</param>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckBigIntegerSegments<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        var values = new[] { System.Numerics.BigInteger.Zero, System.Numerics.BigInteger.MinusOne,
            -(System.Numerics.BigInteger.One << 808), System.Numerics.BigInteger.One << 848,
            -(System.Numerics.BigInteger.One << 8192) + 17 };
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 1);
        writer.WriteArrayStart<TOptions>();
        foreach (var value in values) writer.WriteBigInteger<TOptions>(value);
        writer.WriteArrayEnd<TOptions>();
        writer.FlushToBufferWriter();
        string expected = "[" + string.Join(",", values.Select(value => "\"" + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"")) + "]";
        Assert.Equal(encoding.GetBytes(expected), output.ToArray());
        Assert.True(output.CommitCount > 1);
    }

    /// <summary>Checks null and all version component widths through segmented output in both encodings.</summary>
    [Fact]
    public void VersionFormatsCrossOutputSegments()
    {
        CheckVersionSegments<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckVersionSegments<LuminPackUtf16LengthOptions>(Encoding.Unicode);
    }

    /// <summary>Checks bounded version text uses the external-output path and preserves every byte.</summary>
    /// <param name="encoding">The document encoding.</param>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckVersionSegments<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        var values = new Version?[] { null, new(1, 2), new(1, 2, 3), new(1, 2, 3, 4), new(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue) };
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 1);
        writer.WriteArrayStart<TOptions>();
        for (int repeat = 0; repeat < 64; repeat++)
            foreach (var value in values) writer.WriteVersion<TOptions>(value);
        writer.WriteArrayEnd<TOptions>();
        writer.FlushToBufferWriter();
        const string record = "null,\"1.2\",\"1.2.3\",\"1.2.3.4\",\"2147483647.2147483647.2147483647.2147483647\"";
        Assert.Equal(encoding.GetBytes("[" + string.Join(",", Enumerable.Repeat(record, 64)) + "]"), output.ToArray());
        Assert.True(output.CommitCount > 1);
    }

    /// <summary>Checks builder snapshots precede callbacks that can mutate their source in either encoding.</summary>
    [Fact]
    public void StringBuilderSnapshotsSurviveOutputCallbacks()
    {
        CheckBuilderSnapshot<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckBuilderSnapshot<LuminPackUtf16LengthOptions>(Encoding.Unicode);
    }

    /// <summary>Checks stack and pooled snapshots through guarded, segmented output.</summary>
    /// <param name="encoding">The document encoding.</param>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckBuilderSnapshot<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        foreach (int length in new[] { 32, 257, 30000 })
        {
            string original = new string('x', length) + "\u00e9\u4e2d\"\\\n\ud83d\ude00";
            var builder = new StringBuilder(original);
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 1);
            output.OnGetMemory = () => builder.Clear().Append("changed");
            writer.WriteStringBuilder<TOptions>(builder);
            writer.FlushToBufferWriter();
            Assert.Equal(encoding.GetBytes(LuminPackSerializer.SerializeJson<string, TOptions>(original)), output.ToArray());
            Assert.Equal("changed", builder.ToString());
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Exercises both overlapping stores for every pair of eight-character escape masks.</summary>
    [Fact]
    public void Utf8ShortEscapesUseExactlyTheSelectedBytes()
    {
        const string escapes = "\t\n\r\"\\";
        const string codes = "tnr\"\\";
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var input = new char[32];
        var expected = new byte[66];
        input.AsSpan(0, 16).Fill('"');
        expected[0] = (byte)'"';
        for (int i = 0; i < 16; i++)
        {
            expected[2 * i + 1] = (byte)'\\';
            expected[2 * i + 2] = (byte)'"';
        }
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            int written = 33;
            for (int bit = 0; bit < 16; bit++)
            {
                if ((mask & (1 << bit)) == 0)
                    expected[written++] = (byte)(input[16 + bit] = (char)('a' + bit));
                else
                {
                    input[16 + bit] = escapes[bit % escapes.Length];
                    expected[written++] = (byte)'\\';
                    expected[written++] = (byte)codes[bit % codes.Length];
                }
            }
            expected[written++] = (byte)'"';
            owner.Reset();
            var writer = new LuminPackJsonWriter(owner);
            writer.Write<TestStrictUtf8Length>(new string(input));
            Assert.True(writer.GetSpan().SequenceEqual(expected.AsSpan(0, written)));
        }
    }

    /// <summary>Checks both ends of overlapping ASCII groups, including low bytes that look like escapes.</summary>
    [Fact]
    public void Utf8MediumBlocksValidateEveryLaneBeforeStoring()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        for (int length = 17; length <= 32; length++)
        {
            string text = new('x', length);
            CheckUtf8String(owner, text);
            for (int i = 0; i < length; i++)
            foreach (char c in "\u001f\"\\\u0080\u00ff\u0122\u015c\u07ff\u8000\ud800\udc00")
                CheckUtf8String(owner, text[..i] + c + text[(i + 1)..]);
        }
    }

    /// <summary>Exercises partial private windows around each packed store and the exact string length.</summary>
    [Fact]
    public void Utf8PrivateWindowsGrowWithoutCommittingSpeculativeBytes()
    {
        foreach (string pattern in new[] { "abcd", "a\u0080\u07ff", "\u0800\uffff", "a\u0122\u754c\ud83d\ude00", "\udbff\udfff\u015c" })
        {
            string value = string.Concat(Enumerable.Repeat(pattern, 19));
            byte[] expected = Encoding.UTF8.GetBytes("\"" + value + "\"");
            for (int room = value.Length; room <= 3 * value.Length + 3; room++)
            {
                using var owner = new LuminPack.Utility.LuminBufferWriter(true);
                var writer = new LuminPackJsonWriter(owner);
                int start = writer.Buffer.Length - room;
                writer.Buffer[start - 1] = 0xcc;
                writer.Advance(start);
                writer.Write<TestStrictUtf8Length>(value);
                Assert.Equal((byte)0xcc, writer.GetSpan()[start - 1]);
                Assert.True(writer.GetSpan().Slice(start).SequenceEqual(expected));
            }
        }
    }

    /// <summary>Exercises optional first bytes in both lanes and a late return to general escaping.</summary>
    [Fact]
    public void Utf8PairsShareEscapeMasksWithoutExposingUnusedBytes()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var block = new char[64];
        for (int mask = 0; mask <= byte.MaxValue; mask++)
        {
            block.AsSpan(0, 32).Fill('a');
            for (int i = 0; i < 32; i++)
            {
                int bit = (i & 8) == 0 ? mask : ~mask;
                block[32 + i] = (bit & (1 << (i & 7))) == 0 ? 'b' : (char)(128 + (mask * 32 + i) % (2048 - 128));
            }
            CheckUtf8String(owner, new string(block));
        }

        for (int i = 0; i < 64; i++)
        foreach (string insert in new[] { "\0", "\\", "\"", "\n", "\u0800", "\ud800\udc00", "\udc00" })
            CheckUtf8String(owner, new string('\u07ff', i) + insert + new string('\u0080', 63 - i));
    }

    /// <summary>Exercises all sixteen optional lead bits, including low-byte aliases of JSON escapes.</summary>
    [Fact]
    public void Utf8PairBlocksMatchEveryWidthMask()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        Span<char> input = stackalloc char[49];
        input.Fill('a');
        Span<byte> expected = stackalloc byte[100];
        expected[0] = (byte)'"';
        const string wide = "\u0080\u00ff\u0100\u011f\u0122\u015c\u07ff";
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            for (int lane = 0; lane < 16; lane++)
                input[16 + lane] = (mask & (1 << lane)) != 0 ? wide[lane % wide.Length] : (char)('a' + lane);
            input[32] = '\u07ff';
            int length = Encoding.UTF8.GetBytes(input, expected.Slice(1));
            expected[length + 1] = (byte)'"';
            owner.Reset();
            var writer = new LuminPackJsonWriter(owner);
            writer.Write<TestStrictUtf8Length>(new string(input));
            Assert.True(writer.GetSpan().SequenceEqual(expected.Slice(0, length + 2)));
        }
    }

    /// <summary>Compares all three-byte scalar values and mixed tails against the UTF-8 encoder.</summary>
    [Fact]
    public void Utf8TripleBlocksStopAtEscapesAndSurrogates()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var block = new char[128];
        for (int start = 0x800; start <= 0xffff; start += block.Length)
        {
            if (start is >= 0xd800 and <= 0xdfff)
                continue;
            for (int i = 0; i < block.Length; i++)
                block[i] = (char)(start + i);
            CheckUtf8String(owner, new string(block));
        }

        foreach (int length in new[] { 7, 8, 9, 15, 16, 17, 23, 24, 31, 32, 33, 64, 65, 256, 257 })
            CheckUtf8String(owner, new string('\u754c', length));
        foreach (string insert in new[] { "ab", "\u0080\u07ff", "\u0001", "\\", "\"", "\n", "\ud800", "\udfff", "\ud83d\ude00" })
        for (int i = 0; i < 48; i++)
            CheckUtf8String(owner, new string('\u754c', i) + insert + new string('\u0800', 47 - i));
    }

    /// <summary>Checks short literals and every overlap in the last sixteen UTF-16 units.</summary>
    [Fact]
    public void Utf8ShortAndOverlappingTriplesPreserveBoundaries()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        string[] inserts = ["\u00e9", "\u07ff", "a", "\"", "\\", "\n", "\0", "\ud800", "\udfff", "\ud83d\ude00"];
        for (int length = 1; length <= 48; length++)
        {
            string text = new string(Enumerable.Range(0, length).Select(i => (char)(0x0800 + i * 719)).ToArray());
            CheckUtf8String(owner, text);
            // An invalid lane in the overlapping vector must leave the last
            // complete block intact and resume at the first unencoded unit.
            int start = length < 8 ? 0 : length / 16 * 16;
            for (int index = start; index < length; index++)
            foreach (string insert in inserts)
                CheckUtf8String(owner, text[..index] + insert + text[(index + 1)..]);
        }
    }

    /// <summary>Exercises every local width combination and both halves of a UTF-16 surrogate pair.</summary>
    [Fact]
    public void Utf8MixedGroupsKeepEveryScalarAndBoundary()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var block = new char[64];
        for (int shape = 0; shape < 81; shape++)
        {
            int code = shape;
            for (int i = 0; i < 4; i++)
            {
                block[i] = "z\u07ff\u4e2d"[code % 3];
                code /= 3;
            }
            for (int i = 4; i < block.Length; i++)
                block[i] = block[i % 4];
            CheckUtf8String(owner, "\u754c" + new string(block) + "\u0080a");
        }

        const string mixed = "a\u07ff\u4e2d\ud83d\ude00\u0080\u0800x";
        string text = string.Concat(Enumerable.Repeat(mixed, 12));
        for (int i = 0; i < 48; i++)
        foreach (string insert in new[] { "\ud800\udc00", "\udbff\udfff", "\ud800", "\udc00", "\n", "\\", "\"", "\u001f" })
            CheckUtf8String(owner, text.Insert(i, insert));

        // Exercise a private window that fits the actual bytes but not the three-byte upper bound.
        CheckUtf8String(owner, string.Concat(Enumerable.Repeat("\u754c\ud83d\ude00abcd", 1700)));
        CheckUtf8String(owner, string.Concat(Enumerable.Repeat(mixed, 2400)));
    }

    /// <summary>Checks the two-byte contributions of every legal high and low surrogate combination.</summary>
    [Fact]
    public void Utf8SupplementaryScalarsMatchTheFramework()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var block = new char[2048];
        for (int high = 0xd800; high <= 0xdbff; high++)
        {
            for (int i = 0; i < 1024; i++)
            {
                block[2 * i] = (char)high;
                block[2 * i + 1] = (char)(0xdc00 + i);
            }
            string value = new(block);
            owner.Reset();
            var writer = new LuminPackJsonWriter(owner);
            writer.Write<TestStrictUtf8Length>(value);
            byte[] expected = Encoding.UTF8.GetBytes("\"" + value + "\"");
            Assert.True(writer.GetSpan().SequenceEqual(expected));
        }
    }

    /// <summary>Checks exact escaping, replacement and UTF-8 narrowing around every block boundary.</summary>
    [Fact]
    public void Utf8StringBlocksKeepEscapesAndUnicodeInsideTheWindow()
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        string ascii = new string(Enumerable.Range(0, 128).Select(i => (char)i).ToArray());
        string[] inserts = { "", ascii, "\u0080\u07ff\u0800\u8000\uffff", "\ud800!\udc00", "\ud83d\ude00", "\\\r\t\"\n\b\f" };
        foreach (int offset in new[] { 0, 1, 7, 8, 15, 16, 17, 31, 32, 33, 63, 64, 65, 127, 128, 129, 255, 256, 257, 4095 })
        foreach (string insert in inserts)
        {
            string value = new string('x', offset) + insert + "abc";
            CheckUtf8String(owner, value);
            CheckUtf8String(owner, "\"\ud83d\ude00" + value + "\ud800");
        }
    }

    /// <summary>Compares the retained, fixed and segmented paths against scalar JSON escape rules.</summary>
    /// <param name="owner">Reusable output with room for vectorized stores.</param>
    /// <param name="value">The UTF-16 input, possibly including unpaired surrogates.</param>
    private static void CheckUtf8String(LuminPack.Utility.LuminBufferWriter owner, string value)
    {
        var escaped = new StringBuilder("\"");
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': escaped.Append("\\\""); break;
                case '\\': escaped.Append("\\\\"); break;
                case '\t': escaped.Append("\\t"); break;
                case '\r': escaped.Append("\\r"); break;
                case '\n': escaped.Append("\\n"); break;
                case < ' ': escaped.Append("\\u").Append(((int)c).ToString("x4")); break;
                default: escaped.Append(c); break;
            }
        }
        byte[] expected = Encoding.UTF8.GetBytes(escaped.Append('"').ToString());
        owner.Reset();
        var retained = new LuminPackJsonWriter(owner);
        retained.Write<TestStrictUtf8Length>(value);
        Assert.True(retained.GetSpan().SequenceEqual(expected));

        foreach (int capacity in new[] { expected.Length - 1, expected.Length, value.Length * 6 + 2 })
        {
            byte[] data = Enumerable.Repeat((byte)0xcc, capacity + 17).ToArray();
            Span<byte> window = data.AsSpan(1, capacity);
            var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState());
            Exception? error = null;
            try { writer.Write<LuminPackUtf8LengthOptions>(value); }
            catch (Exception failure) { error = failure; }
            Assert.Equal(capacity < expected.Length, error is not null);
            Assert.Equal((byte)0xcc, data[0]);
            Assert.True(data.AsSpan(1 + Math.Min(capacity, expected.Length)).IndexOfAnyExcept((byte)0xcc) < 0);
            if (error is null)
                Assert.True(writer.GetSpan().SequenceEqual(expected));
        }

        var output = new ChunkWriter();
        var segmented = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 17);
        segmented.Write<TestStrictUtf8Length>(value);
        segmented.FlushToBufferWriter();
        Assert.Equal(expected, output.ToArray());
    }

    /// <summary>Checks the original whole-payload boundary for direct temporal writes in both encodings.</summary>
    [Fact]
    public void TemporalWindowsKeepExactBytesAndPartialWrites()
    {
        var offset = new DateTimeOffset(2024, 2, 29, 12, 34, 56, TimeSpan.FromMinutes(-210)).AddTicks(1234567);
        IFormattable[] values =
        [
            new DateOnly(2024, 2, 29), TimeOnly.MaxValue, offset.UtcDateTime, offset.DateTime, offset,
            TimeSpan.Zero, TimeSpan.FromSeconds(37), TimeSpan.FromTicks(1), TimeSpan.MinValue, TimeSpan.MaxValue
        ];
        foreach (var value in values)
        {
            string text = value.ToString(value is TimeSpan ? "c" : "O", System.Globalization.CultureInfo.InvariantCulture);
            CheckTemporalWindows<LuminPackUtf8LengthOptions>(value, text, Encoding.UTF8);
            CheckTemporalWindows<LuminPackUtf16LengthOptions>(value, text, Encoding.Unicode);
        }
    }

    /// <summary>Checks all fixed span cuts, including odd addresses and a non-first element.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="value">The captured date, clock or duration.</param>
    /// <param name="text">The expected framework text.</param>
    /// <param name="encoding">The physical output encoding.</param>
    private static void CheckTemporalWindows<TOptions>(IFormattable value, string text, Encoding encoding)
        where TOptions : struct, ILuminPackOptions
    {
        int unit = encoding.GetByteCount("a");
        foreach (bool first in new[] { false, true })
        foreach (int offset in new[] { 1, 2 })
        {
            byte[] expected = encoding.GetBytes((first ? "\"" : ",\"") + text + "\"");
            int opening = first ? unit : 2 * unit;
            for (int room = 0; room <= expected.Length + 2; room++)
            {
                byte[] data = Enumerable.Repeat((byte)0xCC, offset + room + 2).ToArray();
                Span<byte> window = data.AsSpan(offset, room);
                var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState()) { IsFirstElement = first };
                Exception? error = null;
                try
                {
                    switch (value)
                    {
                        case DateOnly date: writer.Write<TOptions>(date); break;
                        case TimeOnly clock: writer.Write<TOptions>(clock); break;
                        case DateTime stamp: writer.Write<TOptions>(stamp); break;
                        case DateTimeOffset stamp: writer.Write<TOptions>(stamp); break;
                        case TimeSpan duration: writer.Write<TOptions>(duration); break;
                    }
                }
                catch (Exception failure) { error = failure; }
                int wholeUnits = room / unit * unit;
                int written = room < expected.Length - unit ? Math.Min(wholeUnits, opening) : Math.Min(wholeUnits, expected.Length);
                Assert.Equal(room < expected.Length, error is not null);
                Assert.Equal(written, writer.Position);
                Assert.True(window[..written].SequenceEqual(expected.AsSpan(0, written)));
                Assert.True(data.AsSpan(0, offset).IndexOfAnyExcept((byte)0xCC) < 0);
                Assert.True(data.AsSpan(offset + written).IndexOfAnyExcept((byte)0xCC) < 0);
            }
        }
    }

    /// <summary>Verifies the committed comma, quotes and whole date payload at every fixed-span boundary.</summary>
    [Fact]
    public void FixedRoundTripUtf8KeepsPartialWrites()
    {
        string[] payloads =
        {
            "2000-02-29", "00:00:00.0000000", "2024-02-29T01:02:03.0000000-03:30",
            "9999-12-31T23:59:59.9999999Z", "0001-01-01T00:00:00.0000000"
        };
        var offset = new DateTimeOffset(2024, 2, 29, 1, 2, 3, TimeSpan.FromMinutes(-210));
        foreach (bool first in new[] { true, false })
        for (int kind = 0; kind < payloads.Length; kind++)
        {
            string payload = payloads[kind];
            byte[] complete = Encoding.UTF8.GetBytes((first ? "\"" : ",\"") + payload + "\"");
            int opening = first ? 1 : 2;
            for (int length = 0; length <= complete.Length; length++)
            {
                byte[] storage = new byte[complete.Length + 2];
                storage.AsSpan().Fill(0xCC);
                Span<byte> window = storage.AsSpan(1, length);
                var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState()) { IsFirstElement = first };
                Exception? error = null;
                try
                {
                    switch (kind)
                    {
                        case 0: writer.Write<LuminPackUtf8LengthOptions>(new DateOnly(2000, 2, 29)); break;
                        case 1: writer.Write<LuminPackUtf8LengthOptions>(TimeOnly.MinValue); break;
                        case 2: writer.Write<LuminPackUtf8LengthOptions>(offset); break;
                        case 3: writer.Write<LuminPackUtf8LengthOptions>(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)); break;
                        default: writer.Write<LuminPackUtf8LengthOptions>(DateTime.MinValue); break;
                    }
                }
                catch (Exception failure) { error = failure; }

                int written = length < opening + payload.Length ? Math.Min(length, opening) : length;
                Assert.Equal(length < complete.Length, error is not null);
                Assert.Equal(written, writer.Position);
                Assert.True(window[..written].SequenceEqual(complete.AsSpan(0, written)));
                Assert.Equal((byte)0xCC, storage[0]);
                foreach (byte tail in storage.AsSpan(1 + written))
                    Assert.Equal((byte)0xCC, tail);
            }
        }
    }

    /// <summary>Checks aligned and odd UTF-16 windows with room for each successive part of a GUID.</summary>
    [Fact]
    public void Utf16GuidKeepsPartialWritesAtEveryWindowBoundary()
    {
        Guid value = Guid.Parse("fedcba98-7654-3210-fedc-ba9876543210");
        foreach (bool first in new[] { false, true })
        foreach (int offset in new[] { 1, 2 })
        {
            byte[] expected = Encoding.Unicode.GetBytes((first ? "\"" : ",\"") + value.ToString("D") + "\"");
            int opening = first ? 2 : 4;
            for (int length = 0; length <= expected.Length; length++)
            {
                byte[] storage = Enumerable.Repeat((byte)0xCC, offset + expected.Length + 2).ToArray();
                Span<byte> window = storage.AsSpan(offset, length);
                var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState()) { IsFirstElement = first };
                Exception? error = null;
                try { writer.Write<LuminPackUtf16LengthOptions>(value); }
                catch (Exception failure) { error = failure; }

                int wholeUnits = length & ~1;
                int written = length < expected.Length - 2 ? Math.Min(wholeUnits, opening) : wholeUnits;
                Assert.Equal(length < expected.Length, error is not null);
                Assert.Equal(written, writer.Position);
                Assert.True(window[..written].SequenceEqual(expected.AsSpan(0, written)));
                foreach (byte head in storage.AsSpan(0, offset)) Assert.Equal((byte)0xCC, head);
                foreach (byte tail in storage.AsSpan(offset + written)) Assert.Equal((byte)0xCC, tail);
            }
        }
    }

    /// <summary>Checks narrowing, signs and decimal widths around 64-bit and power-of-ten boundaries.</summary>
    [Fact]
    public void Quoted128BitIntegersFitTheirExactJsonWindows()
    {
        var signed = new List<Int128> { Int128.MinValue, (Int128)long.MinValue - 1, long.MinValue, long.MaxValue, (Int128)long.MaxValue + 1, Int128.MaxValue };
        var unsigned = new List<UInt128> { 0, ulong.MaxValue, (UInt128)ulong.MaxValue + 1, UInt128.MaxValue };
        Int128 power = 1;
        for (int digit = 1; digit <= 39; digit++)
        {
            signed.AddRange([power - 1, power, -power, -power + 1]);
            unsigned.AddRange([(UInt128)power - 1, (UInt128)power, (UInt128)power + 1]);
            if (digit < 39) power *= 10;
        }
        foreach (bool utf8 in new[] { false, true })
        {
            foreach (var number in signed) CheckQuoted128BitInteger(number, default, true, utf8);
            foreach (var number in unsigned) CheckQuoted128BitInteger(default, number, false, utf8);
        }
    }

    /// <summary>Compares the quoted decimal with invariant formatting and checks the output guards.</summary>
    /// <param name="signedValue">The signed integer, when selected.</param>
    /// <param name="unsignedValue">The unsigned integer, when selected.</param>
    /// <param name="signed">Whether to write the signed value.</param>
    /// <param name="utf8">Whether the document uses UTF-8.</param>
    private static void CheckQuoted128BitInteger(Int128 signedValue, UInt128 unsignedValue, bool signed, bool utf8)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        string digits = signed ? signedValue.ToString(culture) : unsignedValue.ToString(culture);
        byte[] expected = (utf8 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(",\"" + digits + "\"");
        byte[] storage = Enumerable.Repeat((byte)0xCC, expected.Length + 4).ToArray();
        Span<byte> window = storage.AsSpan(2, expected.Length);
        var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState()) { IsFirstElement = false };
        if (utf8)
        {
            if (signed) writer.Write<LuminPackUtf8LengthOptions>(signedValue);
            else writer.Write<LuminPackUtf8LengthOptions>(unsignedValue);
        }
        else
        {
            if (signed) writer.Write<LuminPackUtf16LengthOptions>(signedValue);
            else writer.Write<LuminPackUtf16LengthOptions>(unsignedValue);
        }
        Assert.Equal(expected.Length, writer.Position);
        Assert.True(window.SequenceEqual(expected));
        Assert.Equal((byte)0xCC, storage[1]);
        Assert.Equal((byte)0xCC, storage[^2]);
    }

    /// <summary>Checks bounded modern and established scalar formats through segmented output and its canaries.</summary>
    [Fact]
    public void ModernScalarFormatsCrossOutputSegments()
    {
        CheckModernScalarSegments<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        CheckModernScalarSegments<LuminPackUtf16LengthOptions>(Encoding.Unicode);
    }

    /// <summary>Compares segmented scalar output with its established literal text.</summary>
    /// <param name="encoding">The document byte encoding.</param>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void CheckModernScalarSegments<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), initialSizeHint: 1);
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(DateOnly.MinValue);
        writer.Write<TOptions>(TimeOnly.MaxValue);
        writer.Write<TOptions>(Int128.MinValue);
        writer.Write<TOptions>(UInt128.MaxValue);
        writer.Write<TOptions>(DateTime.MaxValue);
        writer.Write<TOptions>(DateTimeOffset.MinValue);
        writer.Write<TOptions>(Guid.Empty);
        writer.Write<TOptions>(TimeSpan.MinValue);
        writer.WriteArrayEnd<TOptions>();
        writer.FlushToBufferWriter();
        const string expected = "[\"0001-01-01\",\"23:59:59.9999999\",\"-170141183460469231731687303715884105728\",\"340282366920938463463374607431768211455\",\"9999-12-31T23:59:59.9999999\",\"0001-01-01T00:00:00.0000000+00:00\",\"00000000-0000-0000-0000-000000000000\",\"-10675199.02:48:05.4775808\"]";
        Assert.Equal(encoding.GetBytes(expected), output.ToArray());
        Assert.True(output.CommitCount > 1);
    }
#endif

    /// <summary>Verifies streaming matches contiguous output across chunks.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8)]
    [InlineData(LuminPackStringEncoding.UTF16)]
    public void StreamingMatchesContiguousOutputAcrossChunks(LuminPackStringEncoding encoding)
    {
        var option = new TestSerializationProfile { StringEncoding = encoding };
        var value = new IBufferModel
        {
            Id = 123,
            Name = new string('\u4e2d', 30_000) + "😀\uD800\n\t\"\\" + new string('é', 2000),
            Numbers = Enumerable.Range(0, 2000).ToList()
        };
        using var contiguous = new LuminPack.Utility.LuminBufferWriter(true);
        TestProfileSerializer.SerializeJson(value, contiguous, option);
        byte[] expectedBytes = contiguous.GetSpan().ToArray();
        var output = new ChunkWriter();
        TestProfileSerializer.SerializeJson(value, output, option);
        Assert.Equal(expectedBytes, output.ToArray());
        Assert.True(output.CommitCount > 1);
        Assert.InRange(output.MaxSizeHint, 1, 4096);
    }

    /// <summary>Checks boolean punctuation, partial writes and canaries on short UTF-8 and UTF-16 windows.</summary>
    /// <param name="value">The boolean to write.</param>
    /// <param name="first">Whether the writer starts without a separator.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BooleanWritesKeepEncodingSpecificBoundaries(bool value, bool first)
    {
        foreach (int unit in new[] { 1, 2 })
        {
            byte[] expected = (unit == 1 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(
                (first ? "" : ",") + (value ? "true" : "false"));
            for (int capacity = 0; capacity <= expected.Length; capacity++)
            {
                byte[] storage = new byte[expected.Length + 2];
                storage.AsSpan().Fill(0xCC);
                Span<byte> window = storage.AsSpan(1, capacity);
                var writer = new LuminPackJsonWriter(ref window, new LuminPackWriterOptionalState()) { IsFirstElement = first };
                Exception? error = null;
                try
                {
                    if (unit == 1)
                        writer.Write<LuminPackUtf8LengthOptions>(value);
                    else
                        writer.Write<LuminPackUtf16LengthOptions>(value);
                }
                catch (Exception failure) { error = failure; }
                int written = unit == 2 ? capacity & ~1 :
                    capacity == expected.Length ? capacity : Math.Min(capacity, first ? 0 : 1);
                Assert.Equal(capacity < expected.Length, error is not null);
                Assert.Equal(written, writer.Position);
                Assert.True(window[..written].SequenceEqual(expected.AsSpan(0, written)));
                Assert.Equal((byte)0xCC, storage[0]);
                foreach (byte tail in storage.AsSpan(1 + written))
                    Assert.Equal((byte)0xCC, tail);
            }
        }
    }

    /// <summary>Checks overlapping in-chunk copies, empty fragments and raw UTF-16 across chunk boundaries.</summary>
    [Fact]
    public void RawFragmentsPreserveOverlapAndCommitBoundaries()
    {
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), initialSizeHint: 8);
        writer.WriteRaw("abcd"u8);
        writer.Position = 2;
        writer.WriteRaw(writer.Buffer[..4]);
        writer.WriteRaw("gh"u8);
        writer.WriteRaw(ReadOnlySpan<byte>.Empty);
        writer.WriteRaw(ReadOnlySpan<char>.Empty);
        Assert.Equal(0, output.CommitCount);

        string tail = new string('\u6C34', 4100) + "\U0001F687";
        writer.WriteRaw(tail.AsSpan());
        writer.FlushToBufferWriter();
        byte[] expected = "ababcdgh"u8.ToArray().Concat(System.Runtime.InteropServices.MemoryMarshal.AsBytes(tail.AsSpan()).ToArray()).ToArray();
        Assert.Equal(expected, output.ToArray());
        Assert.True(output.CommitCount > 1);
        Assert.InRange(output.MaxSizeHint, 1, 4096);
    }

#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks the separator callback sees the original load order of mutable and captured string slots.</summary>
    [Fact]
    public void StringMemoryKeepsItsCaptureOrderAtASeparator()
    {
        foreach (bool mutable in new[] { true, false })
        {
            string[] values = ["a", "b", "c"];
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, default!, 4);
            output.OnGetMemory = () => { values[1] = "changed"; values[2] = "last"; };
            if (mutable)
            {
                Memory<string> input = values;
                LuminPackSerializer.SerializeJson<Memory<string>, TestUtf8Length>(ref writer, in input);
            }
            else
            {
                ReadOnlyMemory<string> input = values;
                LuminPackSerializer.SerializeJson<ReadOnlyMemory<string>, TestUtf8Length>(ref writer, in input);
            }
            writer.FlushToBufferWriter();
            Assert.Equal(2, output.CommitCount);
            Assert.Equal(mutable ? "[\"a\",\"changed\",\"last\"]" : "[\"a\",\"b\",\"last\"]", Encoding.UTF8.GetString(output.ToArray()));
        }
    }

    /// <summary>Checks that a segment callback can change the next pair but cannot replace the captured value.</summary>
    [Fact]
    public void DictionaryPropertiesCaptureOnePairAcrossAChunkBoundary()
    {
        Check<TestUtf8Length>(Encoding.UTF8, 3);
        Check<TestUtf16Length>(Encoding.Unicode, 6);

        static void Check<TOptions>(Encoding encoding, int initial) where TOptions : struct, ILuminPackOptions
        {
            var map = new Dictionary<string, string> { ["current"] = "original", ["next"] = "old" };
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, default!, initial);
            output.OnGetMemory = () =>
            {
                map["current"] = "replaced";
                map["next"] = "changed";
            };
            LuminPackSerializer.SerializeJson<Dictionary<string, string>, TOptions>(ref writer, in map);
            writer.FlushToBufferWriter();
            Assert.Equal(2, output.CommitCount);
            Assert.Equal("{\"current\":\"original\",\"next\":\"changed\"}", encoding.GetString(output.ToArray()));
        }
    }

    /// <summary>Checks that sparse maps consult live links after a callback and retain the pair already being written.</summary>
    /// <param name="clear">Whether to clear the complete map instead of removing the next entry.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparseDictionaryChangesAffectOnlyUpcomingEntries(bool clear)
    {
        foreach (int holes in new[] { 0, 1, 2, 3, 4, 6, 7, 8, 15, 31 })
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["first"] = "saved" };
            for (int i = 0; i < holes; i++)
                map.Add("hole-" + i, "unused");
            map.Add("gone", "removed");
            map.Add("last", "old");
            for (int i = 0; i < holes; i++)
                map.Remove("hole-" + i);
            IReadOnlyDictionary<string, string> wrapper = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(map);
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, default!, 3);
            output.OnGetMemory = () =>
            {
                output.OnGetMemory = null;
                if (clear)
                    map.Clear();
                else
                {
                    map["FIRST"] = "new";
                    map.Remove("gone");
                    map["last"] = "changed";
                }
            };
            LuminPackSerializer.SerializeJson<IReadOnlyDictionary<string, string>, TestUtf8Length>(ref writer, in wrapper);
            writer.FlushToBufferWriter();
            Assert.Null(output.OnGetMemory);
            Assert.Equal(clear ? "{\"first\":\"saved\"}" : "{\"first\":\"saved\",\"last\":\"changed\"}",
                Encoding.UTF8.GetString(output.ToArray()));
        }
    }

    /// <summary>Adding a key during the final property still runs the framework version check.</summary>
    [Fact]
    public void SparseDictionaryInsertionInvalidatesEvenTheFinalMove()
    {
        var map = new Dictionary<string, int> { ["removed"] = -1, ["current"] = 5 };
        map.Remove("removed");
        var baseline = map.GetEnumerator();
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, default!, 6);
        output.OnGetMemory = () =>
        {
            output.OnGetMemory = null;
            map.Add("new", 8);
        };
        InvalidOperationException? failure = null;
        try
        {
            LuminPackSerializer.SerializeJson<Dictionary<string, int>, TestUtf16Length>(ref writer, in map);
        }
        catch (InvalidOperationException error)
        {
            failure = error;
        }
        Assert.Null(output.OnGetMemory);
        Assert.NotNull(failure);
        var expected = Assert.Throws<InvalidOperationException>(() => baseline.MoveNext());
        Assert.Equal(expected.Message, failure!.Message);
    }

    /// <summary>Compares same-bucket edits and growth during the first property with the public iterator.</summary>
    /// <param name="grow">Whether to force a table replacement after removing the next node.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcurrentPropertyWriterRetainsIteratorTiming(bool grow)
    {
        Check<TestUtf8Length>(Encoding.UTF8, 3);
        Check<TestStrictUtf16Length>(Encoding.Unicode, 6);

        void Check<TOptions>(Encoding encoding, int initial) where TOptions : struct, ILuminPackOptions
        {
            static ConcurrentDictionary<string, string> Create() => new(1, 17, new SingleBucket())
            {
                ["first"] = "first string", ["second"] = "second string", ["third"] = "third string"
            };

            var reference = Create();
            string[] keys = reference.Select(pair => pair.Key).ToArray();
            void Change(ConcurrentDictionary<string, string> values)
            {
                values[keys[0]] = "new current";
                Assert.True(values.TryRemove(keys[1], out _));
                values[keys[2]] = "new last";
                if (grow)
                    for (int i = 0; i < 128; i++)
                        values["added" + i] = "new table";
            }

            var expected = new Dictionary<string, string>();
            foreach (var pair in reference)
            {
                if (expected.Count == 0)
                    Change(reference);
                expected.Add(pair.Key, pair.Value);
            }

            var map = Create();
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, default!, initial);
            output.OnGetMemory = () =>
            {
                output.OnGetMemory = null;
                Change(map);
                Assert.NotEmpty(LuminPackSerializer.SerializeJson<ConcurrentDictionary<string, string>, TOptions>(map));
            };
            LuminPackSerializer.SerializeJson<ConcurrentDictionary<string, string>, TOptions>(ref writer, in map);
            writer.FlushToBufferWriter();
            Assert.Null(output.OnGetMemory);
            Assert.Equal(LuminPackSerializer.SerializeJson<Dictionary<string, string>, TOptions>(expected), encoding.GetString(output.ToArray()));
        }
    }

    /// <summary>Ensures an output callback cannot replace the remaining captured stack nodes.</summary>
    [Fact]
    public void ConcurrentStackWriterKeepsItsOriginalChain()
    {
        var stack = new ConcurrentStack<long>([long.MinValue, 0, -1, long.MaxValue]);
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, default!, 3);
        output.OnGetMemory = () =>
        {
            output.OnGetMemory = null;
            stack.Clear();
            stack.Push(99);
        };
        LuminPackSerializer.SerializeJson<ConcurrentStack<long>, TestUtf8Length>(ref writer, in stack);
        writer.FlushToBufferWriter();
        Assert.Equal(99, Assert.Single(stack));
        Assert.Equal("[9223372036854775807,-1,0,-9223372036854775808]", Encoding.UTF8.GetString(output.ToArray()));
    }

    /// <summary>Keeps all property names on a single chain for iterator timing checks.</summary>
    private sealed class SingleBucket : IEqualityComparer<string>
    {
        /// <inheritdoc/>
        public bool Equals(string? x, string? y) => x == y;

        /// <inheritdoc/>
        public int GetHashCode(string obj) => 0;
    }

    /// <summary>Checks the version after a callback changes the current item, including the final iteration.</summary>
    /// <param name="map">Whether to exercise complete property capture instead of single items.</param>
    /// <param name="single">Whether the first item is also the last.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void SortedWritersStopAfterTheCapturedItem(bool map, bool single)
    {
        var pairs = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["aaa"] = "original" };
        var items = new SortedSet<string>(StringComparer.Ordinal) { "aaa" };
        if (!single)
        {
            pairs.Add("bbb", "old");
            items.Add("bbb");
        }
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, default!, 3);
        output.OnGetMemory = () =>
        {
            output.OnGetMemory = null;
            pairs["aaa"] = "replacement";
            pairs.Add("ccc", "added");
            items.Add("ccc");
        };
        bool failed = false;
        try
        {
            if (map)
                LuminPackSerializer.SerializeJson<SortedDictionary<string, string>, TestUtf8Length>(ref writer, in pairs);
            else
                LuminPackSerializer.SerializeJson<SortedSet<string>, TestUtf8Length>(ref writer, in items);
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }
        Assert.True(failed);
        writer.FlushToBufferWriter();
        Assert.Equal(map ? "{\"aaa\":\"original\"" : "[\"aaa\"", Encoding.UTF8.GetString(output.ToArray()));
    }
#endif

    /// <summary>Verifies raw fragments and escaped property names cross chunks.</summary>
    /// <param name="encoding">The encoding used by this operation.</param>
    [Theory]
    [InlineData(LuminPackStringEncoding.UTF8)]
    [InlineData(LuminPackStringEncoding.UTF16)]
    public void RawFragmentsAndEscapedPropertyNamesCrossChunks(LuminPackStringEncoding encoding)
    {
        string name = new string('\u4e2d', 4000) + "\"\\\n😀";
        var value = new Dictionary<string, string> { [name] = new string('x', 9000) + "😀" };
        var output = new ChunkWriter();
        byte[] expected;
        if (encoding == LuminPackStringEncoding.UTF8)
        {
            LuminPackSerializer.SerializeJson<Dictionary<string, string>, TestUtf8Length>(value, output);
            expected = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson<Dictionary<string, string>, TestUtf8Length>(value));
        }
        else
        {
            LuminPackSerializer.SerializeJson<Dictionary<string, string>, TestUtf16Length>(value, output);
            expected = Encoding.Unicode.GetBytes(LuminPackSerializer.SerializeJson<Dictionary<string, string>, TestUtf16Length>(value));
        }
        Assert.Equal(expected, output.ToArray());
        Assert.InRange(output.MaxSizeHint, 1, 4096);
    }

    /// <summary>Verifies explicit streaming writer counts and flushes exactly once.</summary>
    [Fact]
    public void ExplicitStreamingWriterCountsAndFlushesExactlyOnce()
    {
        var output = new ChunkWriter();
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 1);
        writer.Write<LuminPack.Option.LuminPackUtf8LengthOptions>("😀");
        writer.FlushToBufferWriter();
        long count = writer.BytesWritten;
        writer.FlushToBufferWriter();
        Assert.Equal(6, count);
        Assert.Equal(Encoding.UTF8.GetBytes("\"😀\""), output.ToArray());
        writer.WriteByteRaw<LuminPack.Option.LuminPackUtf8LengthOptions>((byte)' ');
        writer.FlushToBufferWriter();
        Assert.Equal(7, writer.BytesWritten);
        Assert.Equal(Encoding.UTF8.GetBytes("\"😀\" "), output.ToArray());
    }

    /// <summary>Checks sparse UTF-16 escapes across external output segments and final flushing.</summary>
    [Fact]
    public void Utf16LiteralRunsKeepExternalSegmentPublication()
    {
        foreach (int length in new[] { 0, 7, 15, 16, 17, 31, 32, 33, 256, 4096 })
        {
            string prefix = new('x', length);
            string suffix = new('\u4E2D', length);
            string value = prefix + "\n\"\\\0" + suffix + "\t";
            var output = new ChunkWriter();
            var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 1);
            writer.Write<LuminPack.Option.LuminPackDefaultOptions>(value);
            writer.FlushToBufferWriter();
            byte[] expected = Encoding.Unicode.GetBytes("\"" + prefix + "\\n\\\"\\\\\\u0000" + suffix + "\\t\"");
            Assert.Equal(expected, output.ToArray());
            Assert.Equal(expected.Length, writer.BytesWritten);
            int commits = output.CommitCount;
            writer.FlushToBufferWriter();
            Assert.Equal(commits, output.CommitCount);
        }
    }

    /// <summary>Checks sparse escapes, exact destinations and growth around the scalar and vector run boundaries.</summary>
    /// <param name="length">The number of ordinary code units between escapes.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(256)]
    [InlineData(20_000)]
    public void Utf16SparseEscapesKeepExactBytesAcrossDestinations(int length)
    {
        string ascii = new('x', length);
        string unicode = new('\u4E2D', length);
        string content = "\n" + ascii + "\"" + unicode + "\\\t\0\b\f" + ascii + "\r" + unicode + "\uD83D\uDE80";
        string escaped = "\\n" + ascii + "\\\"" + unicode + "\\\\\\t\\u0000\\u0008\\u000c" + ascii + "\\r" + unicode + "\uD83D\uDE80";
        foreach (bool property in new[] { false, true })
        {
            byte[] expected = Encoding.Unicode.GetBytes(property ? "{\"" + escaped + "\":null}" : "\"" + escaped + "\"");
            byte[] guarded = Enumerable.Repeat((byte)0xCC, expected.Length + 32).ToArray();
            Span<byte> destination = guarded.AsSpan(16, expected.Length);
            var writer = new LuminPackJsonWriter(ref destination, new LuminPackWriterOptionalState());
            if (property)
            {
                writer.WriteObjectStart<LuminPackDefaultOptions>();
                writer.WritePropertyName<LuminPackDefaultOptions>(content.AsSpan());
                writer.WriteNull<LuminPackDefaultOptions>();
                writer.WriteObjectEnd<LuminPackDefaultOptions>();
            }
            else writer.Write<LuminPackDefaultOptions>(content);
            Assert.Equal(expected, writer.GetSpan().ToArray());
            Assert.All(guarded.Take(16), value => Assert.Equal((byte)0xCC, value));
            Assert.All(guarded.Skip(expected.Length + 16), value => Assert.Equal((byte)0xCC, value));

            Array.Fill(guarded, (byte)0xCC);
            Span<byte> shortDestination = guarded.AsSpan(16, expected.Length - 2);
            var shortWriter = new LuminPackJsonWriter(ref shortDestination, new LuminPackWriterOptionalState());
            bool rejected = false;
            try
            {
                if (property)
                {
                    shortWriter.WriteObjectStart<LuminPackDefaultOptions>();
                    shortWriter.WritePropertyName<LuminPackDefaultOptions>(content.AsSpan());
                    shortWriter.WriteNull<LuminPackDefaultOptions>();
                    shortWriter.WriteObjectEnd<LuminPackDefaultOptions>();
                }
                else shortWriter.Write<LuminPackDefaultOptions>(content);
            }
            catch (Exception) { rejected = true; }
            Assert.True(rejected, "An undersized UTF-16 destination was accepted.");
            Assert.All(guarded.Take(16), value => Assert.Equal((byte)0xCC, value));
            Assert.All(guarded.Skip(shortDestination.Length + 16), value => Assert.Equal((byte)0xCC, value));

            using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
            var growing = new LuminPackJsonWriter(buffer, new LuminPackWriterOptionalState());
            if (property)
            {
                growing.WriteObjectStart<LuminPackDefaultOptions>();
                growing.WritePropertyName<LuminPackDefaultOptions>(content.AsSpan());
                growing.WriteNull<LuminPackDefaultOptions>();
                growing.WriteObjectEnd<LuminPackDefaultOptions>();
            }
            else growing.Write<LuminPackDefaultOptions>(content);
            Assert.Equal(expected, growing.GetSpan().ToArray());
        }
    }

    /// <summary>Checks changing escape density after a sparse prefix without losing a following literal tail.</summary>
    [Fact]
    public void Utf16SparseRunsKeepDenseTransitionsAndFollowingValues()
    {
        foreach (int run in new[] { 1, 15, 16, 17, 31, 32, 33, 64 })
        {
            string ordinary = new('\u4E2D', run);
            string alternating = string.Concat(Enumerable.Repeat(ordinary + "\n", 128));
            string value = "\n" + new string('x', 256) + "\t" + alternating + new string('\\', 128) + new string('z', 1024);
            string escaped = "\\n" + new string('x', 256) + "\\t" +
                string.Concat(Enumerable.Repeat(ordinary + "\\n", 128)) + new string('\\', 256) + new string('z', 1024);
            using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
            var writer = new LuminPackJsonWriter(buffer, new LuminPackWriterOptionalState());
            writer.WriteArrayStart<LuminPackDefaultOptions>();
            writer.Write<LuminPackDefaultOptions>(value);
            writer.Write<LuminPackDefaultOptions>("tail");
            writer.WriteArrayEnd<LuminPackDefaultOptions>();
            Assert.Equal(Encoding.Unicode.GetBytes("[\"" + escaped + "\",\"tail\"]"), writer.GetSpan().ToArray());
        }
    }

    /// <summary>Preserves the escape captured before an external output callback changes a mutable property name.</summary>
    [Fact]
    public void Utf16EscapeIsCapturedBeforeExternalPrefixPublication()
    {
        string prefix = new('x', 5000);
        char[] name = (prefix + "\nsuffix").ToCharArray();
        int requests = 0;
        var output = new ChunkWriter
        {
            OnGetMemory = () =>
            {
                if (++requests == 2) name[prefix.Length] = '\t';
            }
        };
        var writer = new LuminPackJsonWriter(output, new LuminPackWriterOptionalState(), 4096);
        writer.WriteObjectStart<LuminPack.Option.LuminPackDefaultOptions>();
        writer.WritePropertyName<LuminPack.Option.LuminPackDefaultOptions>(name.AsSpan());
        writer.Write<LuminPack.Option.LuminPackDefaultOptions>(7);
        writer.WriteObjectEnd<LuminPack.Option.LuminPackDefaultOptions>();
        writer.FlushToBufferWriter();
        Assert.Equal('\t', name[prefix.Length]);
        Assert.Equal(Encoding.Unicode.GetBytes("{\"" + prefix + "\\nsuffix\":7}"), output.ToArray());
    }

    /// <summary>Verifies output failure does not leak serializer operation state.</summary>
    [Fact]
    public void OutputFailureDoesNotLeakSerializerOperationState()
    {
        var value = new IBufferModel { Id = 7, Name = new string('\u4e2d', 10_000) };
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.SerializeJson(value, new FailingWriter()));
        var output = new ArrayBufferWriter<byte>();
        LuminPackSerializer.SerializeJson(value, output);
        // The default JSON byte encoding is UTF-16.
        Assert.Equal(Encoding.Unicode.GetBytes(LuminPackSerializer.SerializeJson(value)), output.WrittenSpan.ToArray());
    }

    /// <summary>Provides failing writer functionality.</summary>
    private sealed class FailingWriter : IBufferWriter<byte>
    {
        /// <summary>Advances the current buffer position by the supplied number of bytes.</summary>
        /// <param name="count">The number of entries involved in the operation.</param>
        public void Advance(int count) => throw new InvalidOperationException("Injected output failure");
        /// <summary>Obtains the memory for the supplied input.</summary>
        /// <param name="sizeHint">The size hint used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        public Memory<byte> GetMemory(int sizeHint = 0) => new byte[Math.Max(1, sizeHint)];
        /// <summary>Obtains the span for the supplied input.</summary>
        /// <param name="sizeHint">The size hint used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }

    /// <summary>Provides chunk writer functionality.</summary>
    private sealed class ChunkWriter : IBufferWriter<byte>
    {
        private readonly MemoryStream _committed = new();
        private byte[]? _current;
        private int _capacity;
        /// <summary>Gets or sets the max size hint.</summary>
        public int MaxSizeHint { get; private set; }
        /// <summary>Gets or sets the commit count.</summary>
        public int CommitCount { get; private set; }
        /// <summary>Gets or sets an optional callback before a newly acquired output segment is exposed.</summary>
        public Action? OnGetMemory { get; set; }
        /// <summary>Advances the current buffer position by the supplied number of bytes.</summary>
        /// <param name="count">The number of entries involved in the operation.</param>
        public void Advance(int count)
        {
            Assert.NotNull(_current);
            Assert.InRange(count, 0, _capacity);
            Assert.All(_current.Take(16), value => Assert.Equal((byte)0xCC, value));
            Assert.All(_current.Skip(16 + _capacity), value => Assert.Equal((byte)0xCC, value));
            _committed.Write(_current, 16, count);
            _current = null;
            CommitCount++;
        }
        /// <summary>Obtains the memory for the supplied input.</summary>
        /// <param name="sizeHint">The size hint used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Assert.Null(_current);
            _capacity = Math.Max(1, sizeHint);
            MaxSizeHint = Math.Max(MaxSizeHint, sizeHint);
            _current = Enumerable.Repeat((byte)0xCC, _capacity + 32).ToArray();
            OnGetMemory?.Invoke();
            return _current.AsMemory(16, _capacity);
        }
        /// <summary>Obtains the span for the supplied input.</summary>
        /// <param name="sizeHint">The size hint used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
        /// <summary>Verifies to array.</summary>
        /// <returns>The result of the operation.</returns>
        public byte[] ToArray() => _committed.ToArray();
    }
}
