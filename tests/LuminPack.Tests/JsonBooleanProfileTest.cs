#if LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies that Boolean JSON state entries use the caller's compiled document profile.</summary>
public sealed class JsonBooleanProfileTest
{
    /// <summary>Reads a Boolean either after the opening array token or after a previous array value.</summary>
    /// <param name="hasLeadingNumber">Whether an integer precedes the first Boolean.</param>
    /// <param name="registered">Whether to use the open generic formatter lookup.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Utf8StateReadSelectsTheNextBoolean(bool hasLeadingNumber, bool registered)
    {
        ReadOnlySpan<byte> input = hasLeadingNumber ? "[7,true,false]"u8 : "[true,false,7]"u8;
        using var options = new LuminPackReaderOptionalState();
        var reader = new LuminPackJsonReader(ref input, options);
        Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        if (hasLeadingNumber)
            Assert.Equal(7, reader.Read<int, LuminPackUtf8LengthOptions>());

        bool value = false;
        if (registered)
            ReadRegistered(ref reader, ref value);
        else
            LuminPackSerializer.DeserializeJson<bool, LuminPackUtf8LengthOptions>(ref reader, ref value);

        Assert.True(value);
        Assert.Equal(hasLeadingNumber ? 7 : 5, reader.Position);
        Assert.False(reader.Read<bool, LuminPackUtf8LengthOptions>());
        if (!hasLeadingNumber)
            Assert.Equal(7, reader.Read<int, LuminPackUtf8LengthOptions>());
        Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
        reader.EnsureEndOfDocument<LuminPackUtf8LengthOptions>();
        Assert.Equal(input.Length, reader.Position);
    }

    /// <summary>Exercises the registered state read without emitting a closed call at this site.</summary>
    /// <typeparam name="T">The payload resolved at runtime.</typeparam>
    /// <param name="reader">The initialized JSON reader at its current stream position.</param>
    /// <param name="value">The payload destination.</param>
    private static void ReadRegistered<T>(ref LuminPackJsonReader reader, ref T value) =>
        LuminPackSerializer.DeserializeJson<T, LuminPackUtf8LengthOptions>(ref reader, ref value);
}
#endif
