using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using ReuseNode = LuminPackUnitTest.DeserializeReuseTest.ReuseNode;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;
using StrictUtf16 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf16LengthOptions, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks object framing and compatibility for JSON dictionaries.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDictionaryObjectTest
{
    /// <summary>Integer property names use the declared width in both encodings.</summary>
    [Fact]
    public void IntegerPropertiesKeepTheirWidthAndValueShape()
    {
        var map = new Dictionary<long, int[]?> { [long.MinValue] = [1, 2], [long.MaxValue] = null };
        string json = LuminPackSerializer.SerializeJson(map);
        Assert.Equal("""{"-9223372036854775808":[1,2],"9223372036854775807":null}""", json);
        var copy = LuminPackSerializer.DeserializeJson<Dictionary<long, int[]?>, StrictUtf8>(Encoding.UTF8.GetBytes(json));
        Assert.Equal(map[long.MinValue], copy[long.MinValue]);
        Assert.Null(copy[long.MaxValue]);
        var unsigned = new Dictionary<ulong, byte> { [ulong.MaxValue] = 8 };
        Assert.Equal("""{"18446744073709551615":8}""", LuminPackSerializer.SerializeJson(unsigned));
        LuminPackSerializer.DeserializeJson("""{"\u0031":3,"1":7}""", ref unsigned);
        Assert.Equal((byte)7, Assert.Single(unsigned).Value);
        Assert.Equal("{}", LuminPackSerializer.SerializeJson(new Dictionary<int, string>()));
    }

    /// <summary>Checks the property convention across the specialized map owners and integer widths.</summary>
    [Fact]
    public void IntegerPropertiesUseTheSameShapeAcrossOwners()
    {
        const string json = """{"7":9}""";
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<SortedList<byte, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<SortedDictionary<sbyte, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<ConcurrentDictionary<short, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<ReadOnlyDictionary<ushort, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<ImmutableSortedDictionary<int, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<ImmutableDictionary<uint, int>>(json)));
        Assert.Equal(json, LuminPackSerializer.SerializeJson(
            LuminPackSerializer.DeserializeJson<FrozenDictionary<long, int>>(json)));
        IReadOnlyDictionary<ulong, int> view = new SortedList<ulong, int> { [7] = 9 };
        Assert.Equal(json, LuminPackSerializer.SerializeJson(view));
    }

#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks width, sign and token state on unaligned input in both strict profiles.</summary>
    [Fact]
    public void IntegerPropertyProbeChecksBoundsBeforeAdvancing()
    {
        CheckNames<sbyte>("-128", sbyte.MinValue, "127", sbyte.MaxValue, "-129", "128");
        CheckNames<byte>("0", 0, "255", byte.MaxValue, "-1", "256");
        CheckNames<short>("-32768", short.MinValue, "32767", short.MaxValue, "-32769", "32768");
        CheckNames<ushort>("0", 0, "65535", ushort.MaxValue, "-1", "65536");
        CheckNames<int>("-2147483648", int.MinValue, "2147483647", int.MaxValue, "-2147483649", "2147483648");
        CheckNames<uint>("0", 0, "4294967295", uint.MaxValue, "-1", "4294967296");
        CheckNames<long>("-9223372036854775808", long.MinValue, "9223372036854775807", long.MaxValue,
            "-9223372036854775809", "9223372036854775808");
        CheckNames<ulong>("0", 0, "18446744073709551615", ulong.MaxValue, "-1", "18446744073709551616");

        static void CheckNames<TKey>(string minText, TKey min, string maxText, TKey max, string below, string above)
            where TKey : unmanaged
        {
            CheckName<StrictUtf8, TKey>(Encoding.UTF8, minText, min);
            CheckName<StrictUtf8, TKey>(Encoding.UTF8, maxText, max);
            CheckName<StrictUtf16, TKey>(Encoding.Unicode, minText, min);
            CheckName<StrictUtf16, TKey>(Encoding.Unicode, maxText, max);
            foreach (string name in new[] { below, above, "", "-0", "01", "-", "+1", "1.0", "\\u0031", "184467440737095516159" })
            {
                CheckName<StrictUtf8, TKey>(Encoding.UTF8, name, null);
                CheckName<StrictUtf16, TKey>(Encoding.Unicode, name, null);
            }
        }

        static void CheckName<TOptions, TKey>(Encoding encoding, string name, TKey? expected)
            where TOptions : struct, ILuminPackOptions where TKey : unmanaged
        {
            byte[] bytes = [0xcc, .. encoding.GetBytes("{\"" + name + "\":7}"), 0xcc];
            ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            var before = (reader.Position, reader.Depth, reader.CurrentTokenType, reader.GrammarState);
            var selected = reader;
            Assert.Equal(expected.HasValue, selected.TryReadIntegerProperty<TOptions, TKey>(true, out var selectedKey));
            if (expected.HasValue)
            {
                Assert.Equal(expected.Value, selectedKey);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.Number, selected.CurrentTokenType);
                Assert.Equal(7, selected.Read<int, TOptions>());
            }
            else
                Assert.Equal(before, (selected.Position, selected.Depth, selected.CurrentTokenType, selected.GrammarState));
            Assert.Equal(expected.HasValue, reader.TryReadIntegerPropertyName<TOptions, TKey>(out var key));
            if (expected.HasValue)
                Assert.Equal(expected.Value, key);
            else
            {
                Assert.Equal(before, (reader.Position, reader.Depth, reader.CurrentTokenType, reader.GrammarState));
                Assert.Equal(name == "\\u0031" ? "1" : name, reader.Read<string, TOptions>());
            }
            Assert.True(reader.Read<TOptions>());
            Assert.Equal(7, reader.Read<int, TOptions>());
        }
    }

    /// <summary>Verifies the first and subsequent property grammar against ordinary token reads.</summary>
    [Fact]
    public void CompactIntegerHeadsPreserveTheSelectedValue()
    {
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<StrictUtf8>(Encoding.UTF8);
        Check<StrictUtf16>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            const string json = """{"-123456789":-9,"256":"text","0":true,"2147483647":null,"8":[1]}""";
            byte[] bytes = [0xcc, .. encoding.GetBytes(json), 0xcc];
            ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<TOptions>();
            var ordinary = reader;
            foreach (int expected in new[] { -123456789, 256, 0, int.MaxValue, 8 })
            {
                Assert.True(ordinary.Read<TOptions>());
                Assert.True(ordinary.TryReadIntegerPropertyName<TOptions, int>(out var original));
                Assert.True(ordinary.Read<TOptions>());
                Assert.True(reader.TryReadIntegerProperty<TOptions, int>(false, out var key));
                Assert.Equal(expected, key);
                Assert.Equal(original, key);
                Assert.Equal((ordinary.Position, ordinary.Depth, ordinary.CurrentTokenType, ordinary.GrammarState),
                    (reader.Position, reader.Depth, reader.CurrentTokenType, reader.GrammarState));
                reader.Skip<TOptions>();
                ordinary.Skip<TOptions>();
            }
            Assert.False(reader.TryReadIntegerProperty<TOptions, int>(false, out _));
            Assert.True(reader.Read<TOptions>());
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ObjectEnd, reader.CurrentTokenType);
        }
    }

    /// <summary>Checks truncated values and non-ASCII decimal lookalikes in every position of a four-unit group.</summary>
    [Fact]
    public void CompactIntegerMissDoesNotConsumeASeparatorOrAnIncompleteUnit()
    {
        Check<StrictUtf8>(Encoding.UTF8);
        Check<StrictUtf16>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            foreach (string name in new[] { "1\\u0032", "-0", "01", "12345", "18446744073709551615",
                "1:345", "12?45", "123/5", "1234:", "1\u0130345", "12\u043845", "123\u40315", "1234\uff39" })
            {
                bool valid = name is "12345" or "18446744073709551615";
                byte[] bytes = encoding.GetBytes("{\"7\":0,\"" + name + "\":1");
                int minimum = encoding.GetByteCount("{\"7\":0,");
                for (int length = minimum; length <= bytes.Length; length++)
                {
                    ReadOnlySpan<byte> input = bytes.AsSpan(0, length);
                    var reader = new LuminPackJsonReader(ref input, null!);
                    reader.TryConsumeObjectStart<TOptions>();
                    Assert.True(reader.TryReadIntegerProperty<TOptions, int>(false, out _));
                    Assert.Equal(0, reader.Read<int, TOptions>());
                    var before = (reader.Position, reader.Depth, reader.CurrentTokenType, reader.GrammarState);
                    bool hit = reader.TryReadIntegerProperty<TOptions, ulong>(false, out var key);
                    Assert.Equal(valid && length == bytes.Length, hit);
                    if (hit)
                        Assert.Equal(name == "12345" ? 12345UL : ulong.MaxValue, key);
                    else
                        Assert.Equal(before, (reader.Position, reader.Depth, reader.CurrentTokenType, reader.GrammarState));
                }
            }
        }
    }
#endif

    /// <summary>Invalid property names cannot publish a partially decoded dictionary.</summary>
    /// <param name="name">A noncanonical or out-of-range Int32.</param>
    [Theory]
    [InlineData("")]
    [InlineData("+1")]
    [InlineData("01")]
    [InlineData("-0")]
    [InlineData("1e2")]
    [InlineData("1\\u0000")]
    [InlineData("2147483648")]
    [InlineData("-2147483649")]
    public void InvalidIntegerPropertyKeepsDestination(string name)
    {
        var map = new Dictionary<int, int> { [7] = 42 };
        string json = "{\"1\":2,\"" + name + "\":3}";
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json, ref map));
        Assert.Equal(42, Assert.Single(map).Value);
    }

    /// <summary>Exercises fresh string keys through both the compact scanner and ordinary value formatters.</summary>
    [Fact]
    public void FreshPropertiesSelectTheValueAfterEachKey()
    {
        for (int length = 0; length <= 65; length++)
        {
            string key = new string('k', length);
            string json = "{\n  \"" + key + "\": [1,-2,3],\"\\u0061\" : [4],\"a\":[5],\"\u03bb\":[],\"tail\":null}";
            var values = LuminPackSerializer.DeserializeJson<Dictionary<string, int[]>, StrictUtf8>(Encoding.UTF8.GetBytes(json));
            Assert.Equal(4, values.Count);
            Assert.Equal(new[] { 1, -2, 3 }, values[key]);
            Assert.Equal(new[] { 5 }, values["a"]);
            Assert.Empty(values["\u03bb"]);
            Assert.Null(values["tail"]);
        }

        var words = LuminPackSerializer.DeserializeJson<Dictionary<string, string>, StrictUtf8>(
            """{"name":"first","name":"second","quote\"":"\u0061","end":""}"""u8);
        Assert.Equal("second", words["name"]);
        Assert.Equal("a", words["quote\""]);
        Assert.Empty(words["end"]);
    }

    /// <summary>Checks that a fast prefix cannot hide a malformed separator, key or value.</summary>
    [Fact]
    public void FreshPropertyFailuresLeaveSyntaxChecksInPlace()
    {
        foreach (string suffix in new[] { ",}", " \"b\":1}", ",\"b\":", ",\"b\": }", ",\"b\"::1}", ",\"b\":01}",
            ",\"b\":2147483648}", ",\"bad\\q\":2}", ",\"b\":1]", ",\"b\":-}", ",\f\"b\":3}", ",\"b\"\u0000:2}" })
        {
            byte[] data = Encoding.UTF8.GetBytes("{\"a\":1" + suffix);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<Dictionary<string, int>, StrictUtf8>(data));
        }

        byte[] invalid = """{"a":1,"abcdefghijklmnopqrst":2,"tail":3}"""u8.ToArray();
        for (int i = 8; i < 28; i++)
        {
            byte saved = invalid[i];
            invalid[i] = 0xff;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<Dictionary<string, int>, StrictUtf8>(invalid));
            invalid[i] = saved;
        }
    }

    /// <summary>Checks property framing for every short name length and non-literal characters at each offset.</summary>
    [Fact]
    public void ShortPropertiesStayWithinTheirWindow()
    {
        for (int length = 0; length <= 33; length++)
        {
            string name = new string('k', length);
            Verify(name, name);
            for (int i = 0; i < length; i++)
            {
                string prefix = name[..i];
                string suffix = name[(i + 1)..];
                foreach (var (input, encoded) in new[] { ("\"", "\\\""), ("\\", "\\\\"), ("\n", "\\n"), ("\0", "\\u0000"), ("\u03bb", "\u03bb") })
                    Verify(prefix + input + suffix, prefix + encoded + suffix);
            }
        }

        static void Verify(string name, string encoded)
        {
            byte[] expected = Encoding.UTF8.GetBytes("{\"" + encoded + "\":null,\"" + encoded + "\":null}");
            byte[] guarded = Enumerable.Repeat((byte)0xcc, expected.Length + 2).ToArray();
            Span<byte> output = guarded.AsSpan(1, expected.Length);
            var writer = new LuminPackJsonWriter(ref output, null!);
            writer.WriteObjectStart<StrictUtf8>();
            writer.WritePropertyName<StrictUtf8>(name);
            writer.WriteNull<StrictUtf8>();
            writer.WritePropertyName<StrictUtf8>(name);
            writer.WriteNull<StrictUtf8>();
            writer.WriteObjectEnd<StrictUtf8>();
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(output.SequenceEqual(expected));
            Assert.Equal(0xcc, guarded[0]);
            Assert.Equal(0xcc, guarded[^1]);
        }
    }

    /// <summary>Falls back to the normal escape writer on a partial property without advancing beyond the buffer.</summary>
    [Fact]
    public void EscapedNameRetainsPartialWritePosition()
    {
        const string name = "aaa\u0001aaaaaaa\u00dfaaaaa\raaaaaa";
        byte[] guarded = Enumerable.Repeat((byte)0xcc, 32).ToArray();
        Span<byte> output = guarded.AsSpan(1, 30);
        var writer = new LuminPackJsonWriter(ref output, null!);
        writer.WriteObjectStart<StrictUtf8>();
        Exception? error = null;
        try
        {
            writer.WritePropertyName<StrictUtf8>(name);
        }
        catch (Exception exception)
        {
            error = exception;
        }

        Assert.NotNull(error);
        Assert.Equal(output.Length, writer.Position);
        Assert.True(output.SequenceEqual("{\"aaa\\u0001aaaaaaa\u00dfaaaaa\\raaa"u8));
        Assert.Equal(0xcc, guarded[0]);
        Assert.Equal(0xcc, guarded[^1]);
    }

    /// <summary>Leaves the quote and grammar untouched when the fast name probe cannot select a property.</summary>
    [Fact]
    public void CompactNameMissesPreserveReaderState()
    {
        for (int length = 0; length <= 32; length++)
        foreach (string suffix in new[] { "", "\"", "\":", "\" :1}", "\"!1}", "\\n\":1}", "\u03bb\":1}", "\u0001\":1}" })
        {
            string text = "{\"" + new string('a', length) + suffix;
            ReadOnlySpan<byte> input = Encoding.UTF8.GetBytes(text);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeObjectStart<StrictUtf8>();
            int position = reader.Position;
            byte grammar = reader.GrammarState;
            var token = reader.CurrentTokenType;
            Assert.False(reader.TryReadCompactProperty<StrictUtf8>(out _));
            Assert.Equal(position, reader.Position);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(token, reader.CurrentTokenType);
        }
    }

    /// <summary>Checks that interface roots use properties for known dictionaries and pairs for other implementations.</summary>
    [Fact]
    public void InterfaceWritersKeepPairsForUnknownStorage()
    {
        var source = new Dictionary<string, int> { ["name"] = 7 };
        IDictionary<string, int> writable = source;
        IReadOnlyDictionary<string, int> readable = source;
        Assert.Equal("""{"name":7}""", LuminPackSerializer.SerializeJson(writable));
        string json = LuminPackSerializer.SerializeJson(readable);
        Assert.Equal("""{"name":7}""", json);

        IReadOnlyDictionary<string, int> copy = null!;
        LuminPackSerializer.DeserializeJson(json, ref copy);
        Assert.Equal(7, copy["name"]);

        foreach (IDictionary<string, int> standard in new IDictionary<string, int>[]
        {
            new SortedList<string, int>(source), new SortedDictionary<string, int>(source),
            new ConcurrentDictionary<string, int>(source), new ReadOnlyDictionary<string, int>(source)
        })
            Assert.Equal(json, LuminPackSerializer.SerializeJson(standard));
        foreach (IReadOnlyDictionary<string, int> standard in new IReadOnlyDictionary<string, int>[]
        {
            source.ToImmutableDictionary(), source.ToImmutableSortedDictionary(), source.ToFrozenDictionary()
        })
            Assert.Equal(json, LuminPackSerializer.SerializeJson(standard));
        readable = new NullKeyDictionary();
        Assert.Equal("""[{"Key":null,"Value":7}]""", LuminPackSerializer.SerializeJson(readable));
    }

    /// <summary>Checks that escaped object keys and matching values retain identity across staging growth.</summary>
    [Fact]
    public void ObjectReadsGrowStagingAndReuseMatchingKeysAndValues()
    {
        string key = new("stable".ToCharArray());
        var item = new ReuseNode();
        var original = new Dictionary<string, ReuseNode>(StringComparer.OrdinalIgnoreCase)
        {
            [key] = item,
            ["removed"] = new()
        };
        var destination = original;
        string moreEntries = string.Join(",", Enumerable.Range(0, 80).Select(index => $"\"extra{index}\":null"));
        string json = """{"sta\u0062le":{"Number":41},""" + moreEntries + ""","STABLE":{"Number":42}}""";
        LuminPackSerializer.DeserializeJson<Dictionary<string, ReuseNode>, StrictUtf8>(Encoding.UTF8.GetBytes(json), ref destination);

        Assert.Same(original, destination);
        Assert.Same(StringComparer.OrdinalIgnoreCase, destination.Comparer);
        Assert.Equal(81, destination.Count);
        Assert.False(destination.ContainsKey("removed"));
        Assert.Same(key, destination.Keys.Single(candidate => StringComparer.OrdinalIgnoreCase.Equals(key, candidate)));
        Assert.Same(item, destination["Stable"]);
        Assert.Equal(42, item.Number);
        Assert.Null(destination["extra79"]);
    }

    /// <summary>Checks an empty object clears a large reused map without staging its old entries.</summary>
    [Fact]
    public void EmptyObjectClearsWithoutSnapshotAllocation()
    {
        byte[] pairArray = "[]"u8.ToArray();
        byte[] propertyObject = "{ \n }"u8.ToArray();
        ConcurrentDictionary<string, int> pairTarget = new SnapshotFallbackDictionary();
        ConcurrentDictionary<string, int> objectTarget = new SnapshotFallbackDictionary();
        var original = objectTarget;
        for (int index = 0; index < 32; index++)
        {
            pairTarget["warmup"] = index;
            objectTarget["warmup"] = index;
            Clear(pairArray, ref pairTarget);
            Clear(propertyObject, ref objectTarget);
        }
        for (int index = 0; index < 4096; index++)
        {
            string key = index.ToString();
            pairTarget[key] = index;
            objectTarget[key] = index;
        }

        long pairAllocation = Clear(pairArray, ref pairTarget);
        long objectAllocation = Clear(propertyObject, ref objectTarget);

        Assert.Equal(pairAllocation, objectAllocation);
        Assert.Same(original, objectTarget);
        Assert.Empty(objectTarget);
    }

    /// <summary>Measures one strict JSON clear on the current thread.</summary>
    /// <param name="input">An empty JSON dictionary.</param>
    /// <param name="target">The existing dictionary.</param>
    /// <returns>The bytes allocated by the read and clear.</returns>
    private static long Clear(byte[] input, ref ConcurrentDictionary<string, int> target)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        LuminPackSerializer.DeserializeJson<ConcurrentDictionary<string, int>, StrictUtf8>(input, ref target);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Checks object framing errors leave the old entries in place.</summary>
    /// <param name="json">A malformed object after a valid first entry.</param>
    [Theory]
    [InlineData("""{"incoming":{"Number":7},"truncated":}""")]
    [InlineData("""{"incoming":{"Number":7}""")]
    [InlineData("""{"incoming":{"Number":7},"bad" null}""")]
    public void InvalidObjectsDoNotPublishTheStagedEntries(string json)
    {
        var old = new ReuseNode { Number = 137 };
        var original = new Dictionary<string, ReuseNode> { ["old"] = old };
        var destination = original;
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        Assert.Throws<FormatException>(() =>
            LuminPackSerializer.DeserializeJson<Dictionary<string, ReuseNode>, StrictUtf8>(bytes, ref destination));

        Assert.Same(original, destination);
        var entry = Assert.Single(destination);
        Assert.Equal("old", entry.Key);
        Assert.Same(old, entry.Value);
        Assert.Equal(137, old.Number);
    }

    /// <summary>Uses the framework enumerator when an entry snapshot is requested.</summary>
    private sealed class SnapshotFallbackDictionary() : ConcurrentDictionary<string, int>(1, 4096);

    /// <summary>Provides an externally implemented read-only map that enumerates a null key.</summary>
    private sealed class NullKeyDictionary : IReadOnlyDictionary<string, int>
    {
        /// <inheritdoc/>
        public int Count => 1;
        /// <inheritdoc/>
        public IEnumerable<string> Keys => [null!];
        /// <inheritdoc/>
        public IEnumerable<int> Values => [7];
        /// <inheritdoc/>
        public int this[string key] => key is null ? 7 : throw new KeyNotFoundException();
        /// <inheritdoc/>
        public bool ContainsKey(string key) => key is null;
        /// <inheritdoc/>
        public bool TryGetValue(string key, out int value)
        {
            value = key is null ? 7 : default;
            return key is null;
        }

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<string, int>> GetEnumerator()
        {
            yield return new(null!, 7);
        }

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
