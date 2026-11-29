#if LUMINPACK_NEXT_GENERATOR
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the state semantics of the registered JSON string formatter.</summary>
public sealed class JsonStringProfileTest
{
    /// <summary>Completes a selected null before selecting the following string through the compiled profile.</summary>
    /// <param name="utf8">Whether the input uses UTF-8 or UTF-16.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RegisteredStringReadsPastNullWithTheCompiledProfile(bool utf8)
    {
        const string document = "[null,\"café\",7]";
        if (utf8)
            CheckNullThenString<LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(document));
        else
            CheckNullThenString<LuminPackUtf16LengthOptions>(Encoding.Unicode.GetBytes(document));
    }

    /// <summary>Checks that absent input follows the concrete string state diagnostic.</summary>
    [Fact]
    public void RegisteredStringUsesTheOrdinaryAbsentInputDiagnostic()
    {
        var error = Assert.Throws<FormatException>(ReadEmptyUtf8);
        Assert.Equal("JSON input does not contain a value.", error.Message);
    }

    /// <summary>Reads the selected null and the pending string through open generic calls.</summary>
    /// <typeparam name="TProfile">The active document profile.</typeparam>
    /// <param name="input">The initialized reader's source bytes.</param>
    private static void CheckNullThenString<TProfile>(ReadOnlySpan<byte> input)
        where TProfile : struct, ILuminPackOptions
    {
        using var options = new LuminPackReaderOptionalState();
        var reader = new LuminPackJsonReader(ref input, options);
        Assert.True(reader.Read<TProfile>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        Assert.True(reader.Read<TProfile>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.Null, reader.CurrentTokenType);

        string previous = new string("café".AsSpan());
        string? value = previous;
        ReadRegistered<string?, TProfile>(ref reader, ref value);
        Assert.Null(value);
        Assert.Equal(LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);

        value = previous;
        ReadRegistered<string?, TProfile>(ref reader, ref value);
        Assert.Same(previous, value);
        Assert.Equal(7, reader.Read<int, TProfile>());
        Assert.True(reader.Read<TProfile>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
        reader.EnsureEndOfDocument<TProfile>();
        Assert.Equal(input.Length, reader.Position);
    }

    /// <summary>Reads absent input without preselecting a token.</summary>
    private static void ReadEmptyUtf8()
    {
        ReadOnlySpan<byte> input = default;
        using var options = new LuminPackReaderOptionalState();
        var reader = new LuminPackJsonReader(ref input, options);
        string? value = "unchanged";
        ReadRegistered<string?, LuminPackUtf8LengthOptions>(ref reader, ref value);
    }

    /// <summary>Leaves the payload open so the facade uses the registered formatter.</summary>
    /// <typeparam name="T">The payload resolved by formatter registration.</typeparam>
    /// <typeparam name="TProfile">The active document profile.</typeparam>
    /// <param name="reader">The initialized reader.</param>
    /// <param name="value">The destination passed by reference.</param>
    private static void ReadRegistered<T, TProfile>(ref LuminPackJsonReader reader, ref T value)
        where TProfile : struct, ILuminPackOptions =>
        LuminPackSerializer.DeserializeJson<T, TProfile>(ref reader, ref value);
}
#endif
