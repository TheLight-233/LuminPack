#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Compares literal and escape handling with a caller-owned scalar writer.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonUtf16WriterWindowTest
{
    /// <summary>Tests every possible escape at every offset in overlapping head and tail loads.</summary>
    [Fact]
    public void ShortValuesAndKeysMatchScalarAtEveryLane()
    {
        using var owner = new LuminBufferWriter(true);
        using var state = new LuminPackWriterOptionalState();
        byte[] storage = new byte[4096];
        Check("");
        for (int length = 1; length <= 33; length++)
        {
            char[] text = Enumerable.Range(0, length).Select(i => "\u8000 !#\u00e9\uD83D\uDE00\uFFFF\u4E2D"[i % 9]).ToArray();
            Check(new string(text));
            Check(new string('\0', length));
            Check(new string('\\', length));
            for (int i = 0; i < length; i++)
            {
                char saved = text[i];
                for (int code = 0; code < 34; code++)
                {
                    text[i] = code == 32 ? '"' : code == 33 ? '\\' : (char)code;
                    Check(new string(text));
                }
                text[i] = saved;
            }
        }

        void Check(string value)
        {
            Span<byte> span = storage;
            var expected = new LuminPackJsonWriter(ref span, state);
            owner.ResetWrittenCount();
            var actual = new LuminPackJsonWriter(owner);
            Write<LuminPackUtf16LengthOptions>(ref expected, value);
            Write<LuminPackUtf16LengthOptions>(ref actual, value);
            Assert.Equal(expected.Depth, actual.Depth);
            Assert.Equal(expected.IsFirstElement, actual.IsFirstElement);
            Assert.True(expected.GetSpan().SequenceEqual(actual.GetSpan()));
        }
    }

    /// <summary>Tests escaped blocks and their tails with enough space for the largest possible expansion.</summary>
    [Fact]
    public void MultipleBlocksKeepExactBoundaries()
    {
        using var owner = new LuminBufferWriter(true);
        using var state = new LuminPackWriterOptionalState();
        Span<byte> storage = new byte[512 * 1024];
        ((System.Buffers.IBufferWriter<byte>)owner).GetSpan(storage.Length);
        foreach (int length in new[] { 33, 63, 64, 65, 127, 128, 129, 255, 256, 257, 511, 512, 513, 1023, 1024, 1025, 2048, 4096 })
        {
            char[] mixed = Enumerable.Range(0, length).Select(i => (i % 32) switch
            {
                0 => '\u001f', 1 => '"', 7 => '\\', 8 => '\r', 30 => '\n', 31 => '\0', _ => (char)(i + 32)
            }).ToArray();
            foreach (string value in new[] { new string('\0', length), new string(mixed), new string('\u4E2D', length) })
            {
                var expected = new LuminPackJsonWriter(ref storage, state);
                Write<TestStrictUtf16Length>(ref expected, value);
                owner.ResetWrittenCount();
                var actual = new LuminPackJsonWriter(owner);
                actual.Advance(1);
                Write<TestStrictUtf16Length>(ref actual, value);
                Assert.Equal(expected.Depth, actual.Depth);
                Assert.Equal(expected.IsFirstElement, actual.IsFirstElement);
                Assert.True(expected.GetSpan().SequenceEqual(actual.GetSpan().Slice(1)));
            }
        }
    }

    /// <summary>Verifies the worst-case reservation, including the last quote after a dense tail.</summary>
    [Fact]
    public void AllEscapesGrowOnlyBelowTheCompleteBound()
    {
        using var owner = new LuminBufferWriter(true);
        using var state = new LuminPackWriterOptionalState();
        Span<byte> storage = new byte[65536];
        foreach (int length in new[] { 31, 32, 33, 63, 64, 65, 257, 4096 })
        {
            string value = new string('\0', length);
            var expected = new LuminPackJsonWriter(ref storage, state);
            expected.WriteElement<LuminPackUtf16LengthOptions>(value, true);
            for (int extra = -2; extra <= 2; extra++)
            {
                owner.ResetWrittenCount();
                int room = expected.GetSpan().Length + extra;
                ((System.Buffers.IBufferWriter<byte>)owner).GetSpan(room + 8);
                var actual = new LuminPackJsonWriter(owner);
                int prefix = actual.Buffer.Length - room;
                actual.Buffer[prefix - 1] = 0xA1;
                actual.Advance(prefix);
                actual.WriteElement<LuminPackUtf16LengthOptions>(value, true);
                Assert.Equal(0xA1, actual.Buffer[prefix - 1]);
                Assert.True(expected.GetSpan().SequenceEqual(actual.GetSpan().Slice(prefix)));
            }
        }
    }

    /// <summary>Grows on either side of each bound, including odd offsets and partially fitting escapes.</summary>
    [Fact]
    public void PunctuationAndEscapesRespectTheCurrentWindow()
    {
        using var owner = new LuminBufferWriter(true);
        using var state = new LuminPackWriterOptionalState();
        Span<byte> storage = new byte[4096];
        foreach (string value in new[] { "", "x", "\0a\b\t", new string('"', 7), "1234567\\", new string('\u4E2D', 16),
            new string('\n', 17), new string('\u001F', 32), new string('x', 31) + "\\", new string('a', 33) })
        {
            var expected = new LuminPackJsonWriter(ref storage, state);
            Write<TestStrictUtf16Length>(ref expected, value);
            for (int room = 0; room <= 84; room++)
            {
                owner.ResetWrittenCount();
                var actual = new LuminPackJsonWriter(owner);
                int prefix = actual.Buffer.Length - room;
                actual.Buffer[prefix - 1] = 0xBD;
                actual.Advance(prefix);
                Write<TestStrictUtf16Length>(ref actual, value);
                Assert.Equal(0xBD, actual.Buffer[prefix - 1]);
                Assert.True(expected.GetSpan().SequenceEqual(actual.GetSpan().Slice(prefix)));
                Assert.Equal(expected.IsFirstElement, actual.IsFirstElement);
                Assert.Equal(expected.Depth, actual.Depth);
                // Return the grown window before the next boundary so the test has bounded storage.
                owner.ResetAndRelease();
            }
        }
    }

    /// <summary>Writes both punctuation states and the same string through the three collection entry points.</summary>
    /// <typeparam name="TOptions">The compiled UTF-16 profile.</typeparam>
    /// <param name="writer">The fixed scalar or owned writer.</param>
    /// <param name="value">The current literal or escape case.</param>
    private static void Write<TOptions>(ref LuminPackJsonWriter writer, string value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteObjectStart<TOptions>();
        writer.WritePropertyName<TOptions>(value);
        writer.Write<TOptions>(value);
        writer.WritePropertyName<TOptions>(value);
        writer.WriteArrayStart<TOptions>();
        writer.WriteElement<TOptions>(value, false);
        writer.WriteElement<TOptions>(value, true);
        writer.Write<TOptions>((string?)null);
        writer.WriteArrayEnd<TOptions>();
        writer.WritePropertyName<TOptions>("items");
        writer.WriteArrayStart<TOptions>();
        writer.WriteStringRun<TOptions>([value, null, value]);
        writer.WriteArrayEnd<TOptions>();
        writer.WriteObjectEnd<TOptions>();
    }
}
#endif
