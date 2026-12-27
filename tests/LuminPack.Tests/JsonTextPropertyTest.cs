#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthStrings, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;
using StrictUtf16 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf16LengthStrings, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks the property reader shared by mutable, frozen and immutable JSON maps.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonTextPropertyTest
{
    /// <summary>Distinguishes a selected first token from a reader waiting for its next property.</summary>
    /// <param name="selected">Whether the caller selects the first name.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetainsEqualLiteralAndEscapedCandidates(bool selected)
    {
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<LuminPackUtf16TokenOptions>(Encoding.Unicode);
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<StrictUtf16>(Encoding.Unicode);
        Check<StrictUtf8>(Encoding.UTF8);

        void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            string key = new('k', 15);
            string value = new('v', 17);
            string json = "{\"" + key + "\":\"" + value + "\",\"" + key + "\":\"" + value +
                "\", \"key\\n\" : \"\\u0031\\u0032\", \"empty\":null}";
            byte[] buffer = [0xcc, .. encoding.GetBytes(json), 0xcc];
            ReadOnlySpan<byte> input = buffer.AsSpan(1, buffer.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<TOptions>();
            if (selected)
                Assert.True(reader.Read<TOptions>());
            for (int i = 0; i < 2; i++)
            {
                Assert.True(LuminPackMarshal.ReadJsonTextProperty<TOptions>(ref reader, key, selected && i == 0, value,
                    out string decodedKey, out string decodedValue));
                Assert.Same(key, decodedKey);
                Assert.Same(value, decodedValue);
            }
            string escaped = new(['k', 'e', 'y', '\n']);
            string digits = new(['1', '2']);
            Assert.True(LuminPackMarshal.ReadJsonTextProperty<TOptions>(ref reader, escaped, false, digits, out var name, out var text));
            Assert.Same(escaped, name);
            Assert.Same(digits, text);
            Assert.True(LuminPackMarshal.ReadJsonTextProperty<TOptions>(ref reader, key, false, value, out name, out text));
            Assert.Equal("empty", name);
            Assert.Null(text);
            Assert.False(LuminPackMarshal.ReadJsonTextProperty<TOptions>(ref reader, key, false, value, out _, out _));
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ObjectEnd, reader.CurrentTokenType);
            Assert.Equal(input.Length, reader.Position);
        }
    }

    /// <summary>Reads shorter and longer objects without losing, reordering or modifying the source slots.</summary>
    /// <param name="length">The incoming property count.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(17)]
    public void ReadOnlyCandidatesStayAligned(int length)
    {
        var previous = Enumerable.Range(0, 8).ToDictionary(i => "item-" + i, i => new string('a', i + 1));
        var target = new ReadOnlyDictionary<string, string>(previous);
        var input = Enumerable.Range(0, length).ToDictionary(i => "item-" + i, i => new string('a', i + 1));
        string json = LuminPackSerializer.SerializeJson(input);
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.Equal(input.ToArray(), target.ToArray());
        Assert.Equal(8, previous.Count);
        foreach (var pair in previous.Zip(target))
        {
            Assert.Same(pair.First.Key, pair.Second.Key);
            Assert.Same(pair.First.Value, pair.Second.Value);
        }
    }

    /// <summary>Checks that prior strings and the published map survive late errors and subsequent replacements.</summary>
    [Fact]
    public void OrderedInputsKeepTheirValueAndFailurePolicies()
    {
        var pairs = Enumerable.Range(0, 32).ToDictionary(i => "key-" + i.ToString("D2"), i => new string('z', i + 1));
        string json = LuminPackSerializer.SerializeJson(pairs);
        var sorted = LuminPackSerializer.DeserializeJson<ImmutableSortedDictionary<string, string>>(json);
        var original = sorted;
        LuminPackSerializer.DeserializeJson(json, ref sorted);
        Assert.Same(original, sorted);
        string bad = json[..^1] + ",\"last\":";
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(bad, ref sorted));
        Assert.Same(original, sorted);
        var frozen = LuminPackSerializer.DeserializeJson<FrozenDictionary<string, string>>(json);
        var retained = frozen;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(bad, ref frozen));
        Assert.Same(retained, frozen);
        string changed = json.Replace("\"zz\"", "\"updated\"", StringComparison.Ordinal);
        LuminPackSerializer.DeserializeJson(changed, ref frozen);
        Assert.Equal("updated", frozen["key-01"]);
        Assert.Equal("zz", retained["key-01"]);
        Assert.Equal(32, frozen.Count);
    }
}
#endif
