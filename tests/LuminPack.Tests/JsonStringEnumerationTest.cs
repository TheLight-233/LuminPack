#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Buffers;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Compares captured strings with the original sequence separator and scalar calls.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringEnumerationTest
{
    /// <summary>Checks exact and partial windows, including non-ASCII text after a complete ASCII block.</summary>
    [Fact]
    public void CapturedItemsKeepBoundariesAndBytes()
    {
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16LengthOptions>();
        Check<TestStrictUtf8Length>();
        Check<TestStrictUtf16Length>();
    }

    /// <summary>Varies the cursor alignment, punctuation and exceptional input lanes.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    private static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        List<string?> items = [null, "", "a", "ab", "abc", "\0", "\u00e9", "\u6771\u4eac", "\n\t", "\uD83D\uDE00"];
        foreach (int length in new[] { 4, 7, 8, 15, 16, 17, 31, 32, 33, 47, 63, 64, 65, 97, 128 })
        {
            string prefix = new string('a', length - 1);
            items.Add(prefix + "z");
            items.Add(prefix + "\\");
            items.Add(prefix + "\uD83D\uDE00");
            items.Add(prefix + "\u00e9");
            items.Add(new string('\u001f', length));
            items.Add("\"" + prefix + "\n\0");
        }

        using var reference = new LuminBufferWriter(true);
        foreach (bool comma in new[] { false, true })
        foreach (string? text in items)
        {
            reference.ResetWrittenCount();
            var expected = new LuminPackJsonWriter(reference) { IsFirstElement = comma };
            WriteScalar<TOptions>(ref expected, text, comma);
            int width = expected.Position;
            foreach (int room in new[] { 0, 1, width - 1, width, width + 1, 2048 })
            {
                using var owner = new LuminBufferWriter(true);
                ((IBufferWriter<byte>)owner).GetSpan(room + 1);
                var actual = new LuminPackJsonWriter(owner) { IsFirstElement = comma };
                int offset = actual.Buffer.Length - room;
                actual.Buffer[offset - 1] = 0xcd;
                actual.Advance(offset);
                actual.WriteEnumerationString<TOptions>(text, comma);
                Assert.Equal(0xcd, actual.Buffer[offset - 1]);
                Assert.Equal(expected.IsFirstElement, actual.IsFirstElement);
                Assert.Equal(expected.Depth, actual.Depth);
                Assert.True(expected.GetSpan().SequenceEqual(actual.GetSpan().Slice(offset)));
            }
        }
    }

    /// <summary>Rejects a public cursor outside the retained span before writing a separator.</summary>
    [Fact]
    public void InvalidCursorCannotWriteOutsideTheWindow()
    {
        byte[] bytes = new byte[144];
        Array.Fill(bytes, (byte)0x9f);
        foreach (int cursor in new[] { 7, 137 })
        {
            Span<byte> window = bytes.AsSpan(8, 128);
            var writer = new LuminPackJsonWriter(ref window, default!);
            writer.Cursor = ref bytes[cursor];
            Exception? failure = null;
            try { writer.WriteEnumerationString<LuminPackUtf16LengthOptions>("entry", separate: true); }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.False(bytes.AsSpan().ContainsAnyExcept((byte)0x9f));
        }
    }

    /// <summary>Checks every fixed-buffer failure position and both guards around the window.</summary>
    [Fact]
    public void FixedOutputPreservesThePartialScalarPrefix()
    {
        foreach (bool comma in new[] { true, false })
        foreach (string? text in new[] { null, "", "simple", "mixed\t\u4e2d\u00e9", new string('z', 32) + "\n" })
        for (int room = 0; room <= 80; room++)
        {
            Compare<TestStrictUtf8Length>();
            Compare<LuminPackUtf16TokenOptions>();

            void Compare<TOptions>() where TOptions : struct, ILuminPackOptions
            {
                var expected = Write<TOptions>(false);
                var actual = Write<TOptions>(true);
                Assert.Equal(expected.Error, actual.Error);
                Assert.Equal(expected.Position, actual.Position);
                Assert.Equal(expected.First, actual.First);
                Assert.Equal(expected.Bytes, actual.Bytes);
            }

            (Type? Error, int Position, bool First, byte[] Bytes) Write<TOptions>(bool combined)
                where TOptions : struct, ILuminPackOptions
            {
                byte[] bytes = new byte[room + 16];
                Array.Fill(bytes, (byte)0xcc);
                Span<byte> window = bytes.AsSpan(5, room);
                var writer = new LuminPackJsonWriter(ref window, default!) { IsFirstElement = comma };
                Type? error = null;
                try
                {
                    if (combined)
                        writer.WriteEnumerationString<TOptions>(text, comma);
                    else
                        WriteScalar<TOptions>(ref writer, text, comma);
                }
                catch (Exception failure) { error = failure.GetType(); }
                return (error, writer.Position, writer.IsFirstElement, bytes);
            }
        }
    }

    /// <summary>Executes the separator and the string formatter in their original order.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <param name="writer">The writer positioned before this element.</param>
    /// <param name="text">The captured value.</param>
    /// <param name="comma">Whether this element requires a comma.</param>
    private static void WriteScalar<TOptions>(ref LuminPackJsonWriter writer, string? text, bool comma)
        where TOptions : struct, ILuminPackOptions
    {
        if (comma)
            writer.WriteByteRaw<TOptions>((byte)',');
        writer.SetFirstElement(true);
        writer.Write<TOptions>(text);
    }
}
#endif
