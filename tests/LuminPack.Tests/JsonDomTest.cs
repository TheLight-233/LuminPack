using System.Buffers;
using System.Text;
using System.Text.Json;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks document indexing, strict grammar, storage ownership and mutable tree edits.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDomTest
{
    /// <summary>Verifies ordinal duplicate lookup, decoded names, raw tokens and detached nested slices.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OriginalOrderAndDetachedSubtrees(bool utf8)
    {
        const string raw = """{"a":1,"\u0061":2,"A":3,"":null,"x/y":{"~":[true,false,{"m":"\n\"\\\/\b\f\r\t\u4e16\u754c\ud83d\ude00"}]}}""";
        string json = " \n\t" + raw + "  \r";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        Assert.Equal(5, root.GetPropertyCount());
        Assert.Equal(raw, root.GetRawText());
        Assert.Equal(utf8, root.IsUtf8);
        Assert.Equal(2, root["a"].GetInt32());
        Assert.Equal(2, root.GetProperty("a"u8).GetInt32());
        Assert.Equal(3, root["A"].GetInt32());
        Assert.True(root.TryGetProperty("", out var present));
        Assert.Null(present.GetString());
        Assert.False(root.TryGetProperty("missing", out var absent));
        Assert.Equal(LuminJsonValueKind.Undefined, absent.ValueKind);
        Assert.Throws<KeyNotFoundException>(() => root["missing"]);
        Assert.Throws<InvalidOperationException>(() => root[0]);
        Assert.Throws<InvalidOperationException>(() => root.GetBoolean());
        var names = new List<string>();
        foreach (var property in root.EnumerateObject())
        {
            names.Add(property.Name);
            Assert.True(property.NameEquals(property.Name));
            Assert.True(property.NameEquals(Encoding.UTF8.GetBytes(property.Name)));
        }
        Assert.Equal(new[] { "a", "a", "A", "", "x/y" }, names);
        Assert.Equal(raw, root.GetPointer("").GetRawText());
        Assert.Equal(LuminJsonValueKind.Null, root.GetPointer("/").ValueKind);
        var array = root.GetPointer("/x~1y/~0");
        Assert.True(array[0].GetBoolean());
        Assert.False(array[1].GetBoolean());
        Assert.Throws<ArgumentOutOfRangeException>(() => array[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => array[3]);
        foreach (string invalid in new[] { "a", "/~", "/~2", "/a/x", "/x~1y/~0/01", "/x~1y/~0/-", "/x~1y/~0/2147483648" })
            Assert.False(root.TryGetPointer(invalid, out _));
        var clone = array.Clone();
        var it = array.EnumerateArray();
        Assert.True(it.MoveNext());
        doc.Dispose();
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => root.ValueKind);
        Assert.Throws<ObjectDisposedException>(() => it.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => array.GetRawText());
        const string expected = "\n\"\\/\b\f\r\t\u4e16\u754c\ud83d\ude00";
        Assert.Equal(expected, clone[2]["m"].GetString());
        Assert.True(clone[2]["m"].ValueEquals(expected));
        Assert.True(clone[2]["m"].ValueEquals(Encoding.UTF8.GetBytes(expected)));
        Assert.False(clone[2]["m"].ValueEquals("m"));
        Assert.Equal(3, clone.GetArrayLength());
        Assert.Equal("[true,false," + clone[2].GetRawText() + "]", clone.GetRawText());
    }

    /// <summary>Checks malformed and truncated input, including invalid raw UTF and escaped surrogate syntax.</summary>
    [Fact]
    public void StrictValidationBeforePublication()
    {
        foreach (string invalid in new[] { "", " ", "{", "[", "[}", "{]", "{}", "[]", "null", "true", "false" }
                     .Select(s => s + "x").Concat(new[] { "", " ", "\u00a0null", "1 2", "null,", "truefalse", "False", "tru", "n\0ll",
                         "[1,]", "[,]", "[1 2]", "[1:2]", "[1}", "{\"a\":0,}", "{\"a\" 0}", "{1:1}", "{\"a\":}", "{\"a\"]",
                         "00", "-01", "-.1", ".3", "1.", "1e", "2E-", "+1", "-","1e999", "1.8e308", "NaN", "-Infinity",
                         "1\u0131", "1\u012e0", "\"a\nb\"", "\"\\q\"", "\"\\u333x\"", "\"\\ud800\"", "\"\\ud800\\u0000\"",
                         "\"\\udc00\"", "[\"\\udfff\"]", "{\"\\uDE00\":1}", "\"\\" }))
        {
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(invalid));
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(invalid)));
        }
        foreach (string invalid in new[] { "\"\ud800\"", "\"\ud800a\"", "\"\udc00\"", "{\"a\ud800\":0}" })
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(invalid));
        foreach (byte[] invalid in new byte[][] { [34, 0x80, 34], [34, 0xc0, 0x80, 34], [34, 0xed, 0xa0, 0x80, 34],
                     [34, 0xf4, 0x90, 0x80, 0x80, 34], [34, 0xf0, 0x9f, 0x99, 34], [34, 0x80, 92, 110, 34] })
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(invalid));
        string complete = """{"v":["\ud83d\ude00", -120.55e+2,{"a":false},null]}""";
        for (int i = 0; i < complete.Length; i++)
        {
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(complete.AsSpan(0, i)));
            Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(complete).AsSpan(0, i)));
        }
    }

    /// <summary>Places illegal and paired units at each position across multiple vector and scalar boundaries.</summary>
    [Fact]
    public void TextValidationAcrossVectorBoundaries()
    {
        for (int length = 0; length <= 66; length++)
        {
            string prefix = "[\"" + new string('x', length);
            const string suffix = "\",\"long enough for a full following window\"]";
            foreach (string invalid in new[] { "\ud800", "\udc00", "\udfff", "\u001f", "\\u000x", "\\q", "\\uD800\\uD800" })
                Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(prefix + invalid + suffix));
            byte[] invalidBytes = Encoding.UTF8.GetBytes(prefix + "x" + suffix);
            invalidBytes[prefix.Length] = 0x80;
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(invalidBytes));
            foreach (var ending in new[] { "\ud83d\ude00", "\u4e2d", "\\\"", "\\\\", "\\uD83D\\uDE00", "\uE000" })
            {
                string text = prefix + ending + suffix;
                using var chars = LuminJsonDocument.Parse(text);
                using var bytes = LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(text));
                Assert.Equal(chars.RootElement[0].GetString(), bytes.RootElement[0].GetString());
                Assert.Equal(text, bytes.RootElement.GetRawText());
            }
        }
    }

    /// <summary>Checks integer fast exits and floating-point limits in both encodings.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExactNumbers(bool utf8)
    {
        const string json = "[-2147483648,2147483647,2147483648,-2147483649,0,-0,4294967295,-9223372036854775808," +
            "18446744073709551615,0.1234567890123456789012345678,1e2,1.7976931348623157e308,5e-324,1.25,123456789,-999999999]";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        Assert.Equal(int.MinValue, root[0].GetInt32());
        Assert.Equal(int.MaxValue, root[1].GetInt32());
        Assert.Throws<FormatException>(() => root[2].GetInt32());
        Assert.Throws<FormatException>(() => root[3].GetInt32());
        Assert.Equal(0, root[4].GetInt32());
        Assert.Equal(0, root[5].GetInt32());
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(root[5].GetDouble()));
        Assert.Equal(uint.MaxValue, root[6].GetUInt32());
        Assert.Equal(long.MinValue, root[7].GetInt64());
        Assert.Equal(ulong.MaxValue, root[8].GetUInt64());
        Assert.Equal(0.1234567890123456789012345678m, root[9].GetDecimal());
        Assert.Equal(100d, root[10].GetDouble());
        Assert.Throws<FormatException>(() => root[10].GetInt32());
        Assert.Equal(double.MaxValue, root[11].GetDouble());
        Assert.Equal(double.Epsilon, root[12].GetDouble());
        Assert.Equal(1.25f, root[13].GetSingle());
        Assert.Throws<FormatException>(() => root[13].GetInt32());
        Assert.Equal(123456789, root[14].GetInt32());
        Assert.Equal(-999999999, root[15].GetInt32());
        Assert.Throws<InvalidOperationException>(() => root.GetInt32());
        Assert.Throws<InvalidOperationException>(() => root[4].GetString());
    }

    /// <summary>Forces multiple row-array growths and verifies the iterative parse and edit stacks.</summary>
    [Fact]
    public void DeepAndWideDocuments()
    {
        string deep = new string('[', 4096) + "1" + new string(']', 4096);
        Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(deep));
        Assert.Throws<FormatException>(() => LuminJsonDocument.Parse("[[[]]]", 2));
        using var doc = LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(deep), 4096);
        var root = doc.RootElement.ToNode();
        var target = root;
        for (int i = 1; i < 4096; i++)
            target = target[0];
        target[0] = 2;
        Assert.Equal(deep.Replace('1', '2'), root.ToJsonString());
        using var unbounded = LuminJsonDocument.Parse(deep, 0);
        Assert.Equal(1, unbounded.RootElement.GetArrayLength());
        string wide = "{" + string.Join(',', Enumerable.Range(0, 1000).Select(i => $"\"item{i}\":{i}")) +
            ",\"it\\u0065m20\":-1,\"\\u2603\":true}";
        string nested = "[" + string.Join(',', Enumerable.Range(0, 150).Select(i => i % 3 == 0 ? wide : $"[{i}]")) + "]";
        foreach (bool utf8 in new[] { false, true })
        {
            using var tree = Parse(nested, utf8);
            var array = tree.RootElement;
            Parallel.For(0, 48, i =>
            {
                for (int pass = 0; pass < 5; pass++)
                {
                    var item = array[3 * i];
                    Assert.Equal(-1, item["item20"].GetInt32());
                    Assert.Equal(756, item.GetProperty("item756"u8).GetInt32());
                    Assert.True(item["\u2603"].GetBoolean());
                    Assert.False(item.TryGetProperty("absent", out _));
                    Assert.Equal(3 * i + 1, array[3 * i + 1][0].GetInt32());
                }
            });
        }
    }

    /// <summary>Checks exact patches, sparse and dense edits, ordering, cycle rejection and independent snapshots.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MutableTreeEdits(bool utf8)
    {
        const string input = """{ "a" : -0.0e+2, "dupe":0,"d\u0075pe":1, "b" : [ 5, {"c":"\u0063"} , 3 ], "bool":false }""";
        using var doc = Parse(input, utf8);
        var obj = doc.RootElement.ToNode().AsObject();
        doc.Dispose();
        var list = obj["b"].AsArray();
        var nested = obj.GetPointer("/b/1").AsObject();
        Assert.Same(nested, list[1]);
        Assert.Equal(input, obj.ToJsonString());
        nested["c"] = "changed";
        obj["dupe"] = 42;
        list[0] = null;
        string patched = input.Replace("\"\\u0063\"", "\"changed\"").Replace("pe\":1", "pe\":42").Replace("[ 5,", "[ null,");
        Assert.Equal(patched, obj.ToJsonString());
        Assert.Equal(Encoding.UTF8.GetBytes(patched), obj.ToUtf8Bytes());
        Assert.Equal(LuminJsonValueKind.Null, list[0].ValueKind);
        var snapshot = obj.ToElement();
        Assert.Throws<InvalidOperationException>(() => nested["bad"] = obj);
        Assert.Throws<InvalidOperationException>(() => list.Add(nested));
        Assert.False(nested.ContainsKey("bad"));
        Assert.True(obj.Remove("dupe"));
        Assert.Equal(0, obj["dupe"].GetInt32());
        Assert.False(obj.Remove("unknown"));
        list.Insert(1, -7);
        list.Add(ulong.MaxValue);
        list.RemoveAt(2);
        Assert.Null(nested.Parent);
        obj.Add("reparented", nested);
        obj["bool"] = true;
        obj["empty"] = new LuminJsonArray();
        obj["a/b"] = new LuminJsonObject { ["~"] = 123.25m };
        Assert.Equal(123.25m, obj.GetPointer("/a~1b/~0").GetDecimal());
        Assert.Equal(42, snapshot["dupe"].GetInt32());
        var clone = obj.DeepClone().AsObject();
        Assert.Equal(ulong.MaxValue, clone["b"][3].GetUInt64());
        var names = new List<string>();
        foreach (var pair in obj)
            names.Add(pair.Key);
        Assert.Equal(new[] { "a", "dupe", "b", "bool", "reparented", "empty", "a/b" }, names);
        Assert.Equal("-0.0e+2", clone["a"].ToJsonString());
        Assert.True(clone["bool"].GetBoolean());
        Assert.Equal("changed", clone["reparented"]["c"].GetString());
        var it = list.GetEnumerator();
        Assert.True(it.MoveNext());
        list.Clear();
        Assert.Throws<InvalidOperationException>(() => it.MoveNext());
        Assert.Equal(0, list.Count);
        Assert.Equal(4, clone["b"].AsArray().Count);
        obj.Clear();
        Assert.Equal("{}", obj.ToJsonString());
        Assert.Null(list.Parent);
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminJsonValue.Create(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminJsonValue.Create(float.NegativeInfinity));
    }

    /// <summary>Checks both encodings, long escapes, borrowed offsets and writing into external chunks.</summary>
    [Fact]
    public void FragmentsAndLongNames()
    {
        string key = string.Concat(Enumerable.Repeat("a/b~\u2603", 100));
        string pointer = "/" + key.Replace("~", "~0").Replace("/", "~1");
        string text = string.Concat(Enumerable.Repeat("ab\u00e9\ud83d\ude03\\u4e16\\n", 1800));
        string raw = "{\"" + key + "\":\"" + text + "\"}";
        byte[] original = Encoding.UTF8.GetBytes("BAD" + raw + "BAD");
        using var borrowed = LuminJsonDocument.ParseBorrowed(original.AsMemory(3, original.Length - 6));
        using var copied = LuminJsonDocument.Parse(original.AsSpan(3, original.Length - 6));
        Assert.Equal(raw, borrowed.RootElement.GetRawText());
        borrowed.Dispose();
        Array.Fill(original, (byte)'!');
        Assert.Equal(raw, copied.RootElement.GetRawText());
        using var chars = LuminJsonDocument.Parse(raw);
        Assert.Equal(chars.RootElement.GetProperty(Encoding.UTF8.GetBytes(key)).GetString(),
            copied.RootElement.GetPointer(pointer).GetString());
        var output = new ArrayBufferWriter<byte>(4);
        chars.RootElement.WriteTo(output);
        Assert.Equal(raw, Encoding.UTF8.GetString(output.WrittenSpan));
        output.Clear();
        var writer = new LuminPackJsonWriter(output, null!, 5);
        writer.WriteArrayStart<LuminPackUtf16LengthOptions>();
        copied.RootElement.WriteTo<LuminPackUtf16LengthOptions>(ref writer);
        writer.Write<LuminPackUtf16LengthOptions>(7);
        writer.WriteArrayEnd<LuminPackUtf16LengthOptions>();
        writer.FlushToBufferWriter();
        Assert.Equal("[" + raw + ",7]", Encoding.Unicode.GetString(output.WrittenSpan));
        var node = copied.RootElement.ToNode().AsObject();
        node.Add("new", new LuminJsonArray { 1, true, null, "x\n\"" });
        output.Clear();
        node.WriteTo(output);
        using var reference = JsonDocument.Parse(output.WrittenMemory);
        Assert.Equal(4, reference.RootElement.GetProperty("new").GetArrayLength());
        Assert.Equal("x\n\"", reference.RootElement.GetProperty("new")[3].GetString());
    }

    /// <summary>Verifies raw string borrowing and decoded copies in each encoding pair.</summary>
    /// <param name="utf8">The document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BorrowAndCopyStrings(bool utf8)
    {
        using var doc = Parse("[\"\",\"\u00e9\ud83d\ude00\",\"\\u00e9\\ud83d\\ude00\",null,123]", utf8);
        var root = doc.RootElement;
        Assert.Equal(utf8, root[0].TryGetStringUtf8(out var emptyBytes));
        Assert.Equal(!utf8, root[0].TryGetStringUtf16(out var emptyChars));
        Assert.True(emptyBytes.IsEmpty && emptyChars.IsEmpty);
        Assert.Equal(utf8, root[1].TryGetStringUtf8(out var bytes));
        Assert.Equal(!utf8, root[1].TryGetStringUtf16(out var chars));
        const string text = "\u00e9\ud83d\ude00";
        Assert.Equal(text, utf8 ? Encoding.UTF8.GetString(bytes) : new string(chars));
        for (int i = 2; i < 5; i++)
        {
            Assert.False(root[i].TryGetStringUtf8(out _));
            Assert.False(root[i].TryGetStringUtf16(out _));
        }
        Span<byte> output = stackalloc byte[6];
        Span<char> characters = stackalloc char[3];
        foreach (int i in new[] { 1, 2 })
        {
            Assert.Equal(6, root[i].CopyString(output));
            Assert.Equal(3, root[i].CopyString(characters));
            Assert.Equal(text, Encoding.UTF8.GetString(output));
            Assert.Equal(text, new string(characters));
        }
        Assert.Throws<ArgumentException>(() => root[2].CopyString(new byte[5]));
        Assert.Throws<InvalidOperationException>(() => root[3].CopyString(new char[4]));
    }

    /// <summary>Splits UTF-8 inside every token and verifies that an owned document outlives both segments.</summary>
    [Fact]
    public void SegmentsAndVectorTails()
    {
        for (int i = 0; i <= 65; i++)
        {
            string prefix = new string('a', i);
            string json = "{\"" + prefix + "\":\"" + prefix + "\\u0041\ud83d\ude00" + prefix + "\\\\\"}";
            byte[] data = Encoding.UTF8.GetBytes(json);
            using var chars = LuminJsonDocument.Parse(json);
            string expected = prefix + "A\ud83d\ude00" + prefix + "\\";
            Assert.Equal(expected, chars.RootElement[prefix].GetString());
            for (int split = 0; split <= data.Length; split++)
            {
                var first = new Segment(data.AsMemory(0, split));
                var last = new Segment(data.AsMemory(split), first);
                var sequence = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
                using var doc = LuminJsonDocument.Parse(in sequence);
                Assert.True(doc.RootElement[prefix].ValueEquals(expected));
            }
            using var owned = LuminJsonDocument.Parse(new ReadOnlySequence<byte>(data));
            Array.Clear(data);
            Assert.Equal(json, owned.RootElement.GetRawText());
        }
    }

    /// <summary>Compares deterministic nested inputs and number spellings with the framework DOM.</summary>
    [Fact]
    public void DifferentialDocuments()
    {
        var random = new Random(3927);
        var alphabet = new[] { "a", "\n", "\t", "\\", "\"", "\0", "\u3000", "\u00e9", "\ud83d\ude00" };
        for (int sample = 0; sample < 128; sample++)
        {
            string key = string.Concat(Enumerable.Range(0, random.Next(60)).Select(_ => alphabet[random.Next(alphabet.Length)]));
            string number = Math.ScaleB(random.NextDouble() - 0.5, random.Next(-1020, 1020)).ToString("R",
                System.Globalization.CultureInfo.InvariantCulture);
            string json = "{\"rows\":[{\"key\":" + JsonSerializer.Serialize(key) + ",\"value\":" + number + "},true,null]}";
            using var reference = JsonDocument.Parse(json);
            var row = reference.RootElement.GetProperty("rows")[0];
            foreach (bool utf8 in new[] { true, false })
            {
                using var doc = Parse(json, utf8);
                var actual = doc.RootElement.GetPointer("/rows/0");
                Assert.Equal(row.GetRawText(), actual.GetRawText());
                Assert.Equal(row.GetProperty("key").GetString(), actual.GetProperty("key"u8).GetString());
                Assert.Equal(row.GetProperty("value").GetDouble(), actual["value"].GetDouble());
            }
        }
    }

    /// <summary>Checks scalar conversions and measures steady-state access after warming the escape and index leases.</summary>
    [Fact]
    public void WarmAccessDoesNotAllocate()
    {
        using var document = LuminJsonDocument.Parse("""{"a":[1,2,3],"b":"\u0041"}"""u8);
        var root = document.RootElement;
        var number = LuminJsonValue.Create(1.25m);
        var single = LuminJsonValue.Create(0.1f);
        Assert.Equal(1.25f, number.GetSingle());
        Assert.Equal(0.1m, single.GetDecimal());
        Assert.Equal(0.1, single.GetDouble());
        Assert.Equal(1.25d, number.GetDouble());
        Assert.Throws<FormatException>(() => number.GetInt64());
        Assert.Throws<InvalidOperationException>(() => LuminJsonValue.CreateNull().GetDouble());
        double Walk()
        {
            double sum = 0;
            foreach (var item in root.GetProperty("a"u8).EnumerateArray())
                sum += item.GetInt32();
            return root.GetPointer("/b").ValueEquals("A"u8) ? sum + number.GetDouble() : -1;
        }
        for (int i = 0; i < 128; i++)
            _ = Walk();
        double total = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++)
            total += Walk();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(512 * 7.25, total);
        Assert.Equal(0, allocated);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        /// <summary>Appends a possibly empty segment.</summary>
        /// <param name="memory">The segment's source window.</param>
        /// <param name="previous">The previous segment, when present.</param>
        public Segment(ReadOnlyMemory<byte> memory, Segment? previous = null)
        {
            Memory = memory;
            if (previous != null)
            {
                RunningIndex = previous.RunningIndex + previous.Memory.Length;
                previous.Next = this;
            }
        }
    }

    /// <summary>Parses the same text using either native code-unit representation.</summary>
    /// <param name="json">The source.</param>
    /// <param name="utf8">Selects UTF-8 when true.</param>
    /// <returns>A new document owner.</returns>
    private static LuminJsonDocument Parse(string json, bool utf8) => utf8
        ? LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(json)) : LuminJsonDocument.Parse(json);
}
