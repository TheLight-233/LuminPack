using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks overlong remaining windows, row length limits and oversized selected values.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDomLimitRegressionTest
{
    private const int RowLimit = (1 << 29) - 1;

    /// <summary>Captures small selected values from windows longer than the row length limit.</summary>
    [Fact]
    public void SelectedValueIgnoresOverlongRemainingWindow()
    {
        byte[] buffer = GC.AllocateUninitializedArray<byte>(RowLimit + 2);
        buffer.AsSpan().Fill((byte)' ');
        try
        {
            foreach (int tail in new[] { 16, RowLimit, RowLimit + 1 })
            {
                "[1,2"u8.CopyTo(buffer);
                buffer[tail] = (byte)']';
                ReadOnlySpan<byte> input = buffer.AsSpan(0, tail + 1);
                var reader = new LuminPackJsonReader(ref input, null!);
                Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
                Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
                using (var document = LuminJsonDocument.ReadFrom<LuminPackUtf8LengthOptions>(ref reader))
                {
                    Assert.Equal(1, document.RootElement.GetInt32());
                    Assert.Equal(2, reader.Position);
                }
                buffer[tail] = (byte)' ';
            }

            const string objectJson = """{"v":42}""";
            Encoding.ASCII.GetBytes(objectJson).AsSpan().CopyTo(buffer);
            ReadOnlySpan<byte> objectInput = buffer.AsSpan(0, RowLimit + 2);
            var objectReader = new LuminPackJsonReader(ref objectInput, null!);
            Assert.True(objectReader.Read<LuminPackUtf8LengthOptions>());
            using (var document = LuminJsonDocument.ReadFrom<LuminPackUtf8LengthOptions>(ref objectReader))
                Assert.Equal(42, document.RootElement.GetProperty("v"u8).GetInt32());
            buffer.AsSpan(0, objectJson.Length).Fill((byte)' ');

            "[1]x"u8.CopyTo(buffer);
            ReadOnlySpan<byte> boundaryInput = buffer.AsSpan(0, RowLimit + 2);
            var boundaryReader = new LuminPackJsonReader(ref boundaryInput, null!);
            Assert.True(boundaryReader.Read<LuminPackUtf8LengthOptions>());
            AssertCaptureFails<LuminPackUtf8LengthOptions>(ref boundaryReader);
            buffer.AsSpan(0, 4).Fill((byte)' ');

            "[1}"u8.CopyTo(buffer);
            ReadOnlySpan<byte> malformedInput = buffer.AsSpan(0, RowLimit + 2);
            var malformedReader = new LuminPackJsonReader(ref malformedInput, null!);
            Assert.True(malformedReader.Read<LuminPackUtf8LengthOptions>());
            AssertCaptureFails<LuminPackUtf8LengthOptions>(ref malformedReader);
            buffer.AsSpan(0, 3).Fill((byte)' ');

            buffer.AsSpan().Fill((byte)'a');
            buffer[0] = (byte)'"';
            buffer[RowLimit] = (byte)'"';
            buffer[RowLimit + 1] = (byte)' ';
            ReadOnlySpan<byte> oversizedInput = buffer.AsSpan(0, RowLimit + 2);
            var oversizedReader = new LuminPackJsonReader(ref oversizedInput, null!);
            Assert.True(oversizedReader.Read<LuminPackUtf8LengthOptions>());
            AssertCaptureFails<LuminPackUtf8LengthOptions>(ref oversizedReader);
        }
        finally
        {
            buffer.AsSpan().Clear();
        }
    }

    /// <summary>Preserves the complete document length limit at the exact row boundary.</summary>
    [Fact]
    public void DocumentLengthLimitRemainsEnforced()
    {
        byte[] buffer = GC.AllocateUninitializedArray<byte>(RowLimit + 2);
        buffer.AsSpan().Fill((byte)' ');
        try
        {
            "123"u8.CopyTo(buffer);
            using (var document = LuminJsonDocument.ParseBorrowed(buffer.AsMemory(0, RowLimit)))
                Assert.Equal(123, document.RootElement.GetInt32());

            var exception = Assert.Throws<FormatException>(() =>
                LuminJsonDocument.ParseBorrowed(buffer.AsMemory(0, RowLimit + 1)));
            Assert.Contains("supported input length", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            buffer.AsSpan().Clear();
        }
    }

    /// <summary>Captures UTF-16 selected values across the same row length boundary on large-memory hosts.</summary>
    [Fact]
    public void Utf16SelectedValueBoundary()
    {
        if (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes < 4L * 1024 * 1024 * 1024)
            return;
        char[] buffer = GC.AllocateUninitializedArray<char>(RowLimit + 2);
        buffer.AsSpan().Fill(' ');
        try
        {
            foreach (int tail in new[] { RowLimit, RowLimit + 1 })
            {
                "[1,2".AsSpan().CopyTo(buffer);
                buffer[tail] = ']';
                ReadOnlySpan<byte> input = MemoryMarshal.AsBytes(buffer.AsSpan(0, tail + 1));
                var reader = new LuminPackJsonReader(ref input, null!);
                Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
                Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
                using (var document = LuminJsonDocument.ReadFrom<LuminPackUtf16LengthOptions>(ref reader))
                {
                    Assert.Equal(1, document.RootElement.GetInt32());
                    Assert.Equal(4, reader.Position);
                }
                buffer[tail] = ' ';
            }
        }
        finally
        {
            buffer.AsSpan().Clear();
        }
    }

    /// <summary>Asserts that selected-value capture rejects the current reader token.</summary>
    /// <typeparam name="TOptions">The enclosing JSON profile.</typeparam>
    /// <param name="reader">A reader positioned on the selected token.</param>
    private static void AssertCaptureFails<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions
    {
        bool failed = false;
        try
        {
            using var document = LuminJsonDocument.ReadFrom<TOptions>(ref reader);
        }
        catch (FormatException)
        {
            failed = true;
        }
        Assert.True(failed);
    }
}
