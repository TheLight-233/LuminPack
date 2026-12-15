#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks URI text reuse through the generated binary and JSON readers.</summary>
public sealed class JsonUriReuseTest
{
    /// <summary>Retains the original text without carrying over the source URI's nondefault parsing options.</summary>
    [Fact]
    public void BinaryReuseReparsesOnlyAfterValidatingTheWholeString()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8LengthOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            string original = new string("https://example.com/area/a/../asset?mode=7".AsSpan());
            var previous = new Uri(original, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
            Uri? value = previous;
            var bytes = LuminPackSerializer.Serialize<Uri, TOptions>(previous);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<Uri?, TOptions>(bytes.AsSpan(0, bytes.Length - 1), ref value));
            Assert.Same(previous, value);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<Uri?, TOptions>(bytes, ref value));
            var copy = Assert.IsType<Uri>(value);
            Assert.NotSame(previous, copy);
            Assert.Same(original, copy.OriginalString);
            Assert.Equal("https://example.com/area/asset?mode=7", copy.AbsoluteUri);
            var changed = new Uri(original[..^1] + "3");
            var other = LuminPackSerializer.Serialize<Uri, TOptions>(changed);
            LuminPackSerializer.Deserialize<Uri?, TOptions>(other, ref value);
            Assert.Equal(changed.OriginalString, value!.OriginalString);
            Assert.NotSame(original, value.OriginalString);
        }
    }

    /// <summary>Retains equal text while reparsing each URI and consuming the following value.</summary>
    [Fact]
    public void Utf16UriReadKeepsEqualTextAndReconstructsTheUri()
    {
        string original = new string("https://example.com/area/a/../asset?mode=7".AsSpan());
        const string changed = "https://example.com/area/a/../asset?mode=3";
        var previous = new Uri(original, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        Uri? value = previous;
        string first = $"[\"{original}\"";
        string second = $"{first},\"{changed}\"";
        ReadOnlySpan<byte> input = Encoding.Unicode.GetBytes($"{second},7]");
        using var state = new LuminPackReaderOptionalState();
        var reader = new LuminPackJsonReader(ref input, state);
        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());

        LuminPackSerializer.DeserializeJson<Uri?, LuminPackUtf16LengthOptions>(ref reader, ref value);
        var equal = Assert.IsType<Uri>(value);
        Assert.NotSame(previous, equal);
        Assert.Same(original, equal.OriginalString);
        Assert.Equal("https://example.com/area/asset?mode=7", equal.AbsoluteUri);
        Assert.Equal(first.Length * sizeof(char), reader.Position);

        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
        LuminPackSerializer.DeserializeJson<Uri?, LuminPackUtf16LengthOptions>(ref reader, ref value);
        var different = Assert.IsType<Uri>(value);
        Assert.NotSame(equal, different);
        Assert.NotSame(original, different.OriginalString);
        Assert.Equal(changed, different.OriginalString);
        Assert.Equal(second.Length * sizeof(char), reader.Position);
        Assert.Equal(7, reader.Read<int, LuminPackUtf16LengthOptions>());
        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
        reader.EnsureEndOfDocument<LuminPackUtf16LengthOptions>();
        Assert.Equal(input.Length, reader.Position);
    }
}
#endif
