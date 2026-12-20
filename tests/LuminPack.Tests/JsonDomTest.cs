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

    /// <summary>Checks short names and escaped duplicates before and after repeated wide-object probes.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShortNamesAcrossLookupModes(bool utf8)
    {
        string[] names = { "", "a", "ab", "abc", "abcd", "abcde", "abcdef", "abcdefg", "abcdefgh", "abcdefghi", "a\u00e9", "\U0001F600" };
        string fields = string.Join(',', names.Select((name, i) => $"\"{name}\":{i}"));
        string padding = string.Join(',', Enumerable.Range(0, 48).Select(i => $"\"pad{i}\":{i}"));
        foreach (string middle in new[] { "", ",\"nested\":[{},[1]]" })
        {
            string json = "{" + fields + middle + "," + padding + ",\"abcd\\u0065fg\":91,\"\\ud83d\\ude00\":92}";
            using var doc = Parse(json, utf8);
            var root = doc.RootElement;
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.Equal(91, root.GetProperty("abcdefg"u8).GetInt32());
                Assert.Equal(92, root["\U0001F600"].GetInt32());
                Assert.False(root.TryGetProperty("abcdXfgh"u8, out var missing));
                Assert.Equal(LuminJsonValueKind.Undefined, missing.ValueKind);
                Assert.Equal(0, root[""].GetInt32());
                for (int i = 0; i < names.Length; i++)
                {
                    string name = names[i];
                    int expected = name switch { "abcdefg" => 91, "\U0001F600" => 92, _ => i };
                    Assert.Equal(expected, root[name].GetInt32());
                    Assert.Equal(expected, root.GetProperty(Encoding.UTF8.GetBytes(name)).GetInt32());
                }
            }
            Assert.Equal(json, root.GetRawText());
        }
    }

    /// <summary>Checks array cursor copies, exhaustion and lifetime across flat and nested siblings.</summary>
    [Fact]
    public void ArrayCursorBoundaries()
    {
        using var doc = LuminJsonDocument.Parse("[[],[1,-2147483648],[[],2,[3]],4]"u8);
        var root = doc.RootElement;
        var empty = root[0].EnumerateArray();
        Assert.False(empty.MoveNext());
        Assert.Throws<InvalidOperationException>(() => empty.Current);
        for (int i = 1; i <= 2; i++)
        {
            var array = root[i];
            var cursor = array.EnumerateArray();
            Assert.Throws<InvalidOperationException>(() => cursor.Current);
            Assert.True(cursor.MoveNext());
            var copy = cursor;
            for (int item = 1; item < array.GetArrayLength(); item++)
            {
                Assert.True(cursor.MoveNext());
                Assert.Equal(array[item].GetRawText(), cursor.Current.GetRawText());
            }
            Assert.False(cursor.MoveNext());
            Assert.False(cursor.MoveNext());
            Assert.Throws<InvalidOperationException>(() => cursor.Current);
            Assert.Equal(array[0].GetRawText(), copy.Current.GetRawText());
            Assert.True(copy.MoveNext());
            Assert.Equal(i == 1 ? int.MinValue : 2, copy.Current.GetInt32());
        }
        var live = root[1].EnumerateArray();
        Assert.True(live.MoveNext());
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => live.Current);
        Assert.Throws<ObjectDisposedException>(() => live.MoveNext());
    }

    /// <summary>Resumes pending sibling patches after crossing the local traversal stack and pool boundaries.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NestedEditStackBoundaries(bool utf8)
    {
        foreach (int depth in new[] { 1, 3, 4, 5, 16, 17, 33 })
        {
            string input = string.Concat(Enumerable.Repeat("[ 0, ", depth)) + "1.00e2" +
                string.Concat(Enumerable.Repeat(", 2 ]", depth));
            var tree = utf8 ? LuminJsonNode.Parse(Encoding.UTF8.GetBytes(input)) : LuminJsonNode.Parse(input);
            var current = tree;
            for (int i = 0; i < depth; i++)
            {
                current[2] = -2;
                current[0] = 7;
                current = current[1];
            }
            string expected = input.Replace("[ 0,", "[ 7,").Replace(", 2 ]", ", -2 ]");
            Assert.Equal(expected, tree.ToJsonString());
            var output = new ArrayBufferWriter<byte>();
            tree.WriteTo(output);
            Assert.Equal(Encoding.UTF8.GetBytes(expected), output.WrittenSpan.ToArray());
        }
    }

    /// <summary>Checks that a scalar patch preserves its raw surroundings and the enclosing writer's state.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SinglePatchPreservesSourceAndWriter(bool utf8)
    {
        const string json = "{ \"a\":-0.0e+2, \"items\" : [ 0, { \"id\":1, \"i\\u0064\" : 4, " +
            "\"text\":\"\u65e5\u672c\u8a9e\" } ], \"end\":\"\\t\" }";
        var tree = utf8 ? LuminJsonNode.Parse(Encoding.UTF8.GetBytes(json)) : LuminJsonNode.Parse(json);
        tree["items"][1]["id"] = -1234;
        string expected = json.Replace(" : 4,", " : -1234,");
        Assert.Equal(expected, tree.ToJsonString());
        Assert.Equal(Encoding.UTF8.GetBytes(expected), tree.ToUtf8Bytes());

        var output = new ArrayBufferWriter<byte>();
        var writer = new LuminPackJsonWriter(output, null!, 5);
        writer.WriteArrayStart<LuminPackUtf8LengthOptions>();
        writer.Write<LuminPackUtf8LengthOptions>(1);
        tree.WriteTo<LuminPackUtf8LengthOptions>(ref writer);
        Assert.Equal(1, writer.Depth);
        Assert.False(writer.IsFirstElement);
        writer.Write<LuminPackUtf8LengthOptions>(2);
        writer.WriteArrayEnd<LuminPackUtf8LengthOptions>();
        writer.FlushToBufferWriter();
        Assert.Equal("[1," + expected + ",2]", Encoding.UTF8.GetString(output.WrittenSpan));

        tree["items"][1]["id"] = null;
        Assert.Equal(json.Replace(" : 4,", " : null,"), tree.ToJsonString());
    }

    /// <summary>Checks last-match lookup and original key spelling across sparse and dense edits.</summary>
    /// <param name="visitOther">Whether to materialize a second slot before expansion.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparseNameHintKeepsDuplicateOrderAndEscapedSpelling(bool visitOther)
    {
        var duplicates = LuminJsonNode.Parse("""{"na\u006de":0,"name":1,"n\u0061me":2}""").AsObject();
        var iterator = duplicates.GetEnumerator();
        Assert.True(iterator.MoveNext());
        Assert.Equal(0, iterator.Current.Value.GetInt32());
        Assert.Equal(2, duplicates["name"].GetInt32());
        duplicates["name"] = 3;
        Assert.Equal("""{"na\u006de":0,"name":1,"n\u0061me":3}""", duplicates.ToJsonString());

        var tree = LuminJsonNode.Parse("""{"n\u0061me":1, "a":2}""").AsObject();
        var first = tree["name"];
        Assert.Same(first, tree[new string("name".ToCharArray())]);
        tree["name"] = 4;
        Assert.Null(first.Parent);
        Assert.Equal("""{"n\u0061me":4, "a":2}""", tree.ToJsonString());
        if (visitOther)
            Assert.Equal(2, tree["a"].GetInt32());
        tree.Add("b", 3);
        Assert.Equal("""{"n\u0061me":4,"a":2,"b":3}""", tree.ToJsonString());
        Assert.True(tree.Remove("name"));
        Assert.Equal("""{"a":2,"b":3}""", tree.ToJsonString());
    }

    /// <summary>Checks a graft with the same row index but a different source document.</summary>
    [Fact]
    public void GraftedPatchKeepsItsOwnSourceWindow()
    {
        var owner = LuminJsonNode.Parse("""{ "old" : { "wrong" : 0 } }""");
        var donor = LuminJsonNode.Parse("""{"new":{"right":1,"tail":-0.00}}""").AsObject();
        var child = donor["new"];
        Assert.True(donor.Remove("new"));
        child["right"] = 23;
        owner["old"] = child;
        Assert.Equal("""{ "old" : {"right":23,"tail":-0.00} }""", owner.ToJsonString());
    }

    /// <summary>Checks sparse path validation when the output requests more space.</summary>
    /// <param name="replace">Whether the callback edits or only visits another property.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SinglePatchDetectsOutputMutation(bool replace)
    {
        string json = "{\"prefix\":\"" + new string('x', 4096) + "\",\"nested\":{\"value\":1},\"other\":false}";
        var tree = LuminJsonNode.Parse(Encoding.UTF8.GetBytes(json));
        tree["nested"]["value"] = 2;
        var output = new MutatingOutput(() =>
        {
            if (replace)
                tree["nested"]["value"] = 3;
            else
                _ = tree["other"];
        });
        Assert.Throws<InvalidOperationException>(() => tree.WriteTo(output));
    }

    /// <summary>Changes an active tree once, on the first committed output chunk.</summary>
    private sealed class MutatingOutput : IBufferWriter<byte>
    {
        private readonly ArrayBufferWriter<byte> _output = new(256);
        private Action? _change;

        /// <summary>Captures the edit until the first output chunk.</summary>
        /// <param name="change">Action to run while writing the tree.</param>
        internal MutatingOutput(Action change) => _change = change;

        /// <inheritdoc/>
        public void Advance(int count)
        {
            _output.Advance(count);
            var change = _change;
            _change = null;
            change?.Invoke();
        }

        /// <inheritdoc/>
        public Memory<byte> GetMemory(int sizeHint = 0) => _output.GetMemory(sizeHint);

        /// <inheritdoc/>
        public Span<byte> GetSpan(int sizeHint = 0) => _output.GetSpan(sizeHint);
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

    /// <summary>Checks sorted indexed replacements, source spelling and both input encodings.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IndexedEditsPreserveSourceAndWriteTypedValues(bool utf8)
    {
        const string input = """ { "a":-0.00e+12, "a":4, "\u0062":[1,2.0,"x",true,null,0,0,0,0], "other": { "v":3 } } """;
        using var doc = Parse(input, utf8);
        var root = doc.RootElement;
        var b = root["b"];
        var output = new ArrayBufferWriter<byte>();
        using var replacement = Parse("""[1.2300,"\u0041",{}]""", !utf8);
        LuminJsonEdit[] edits =
        [
            new(root["a"], long.MinValue),
            new(b[0], ulong.MaxValue),
            new(b[1], 1.25m),
            new(b[2], "x\t\"\\\ud83d\ude42"),
            new(b[3], false),
            new(b[4], replacement.RootElement),
            new(b[5], (string?)null),
            new(b[6], 1.25f),
            new(b[7], -2.5),
            new(b[8], uint.MaxValue)
        ];
        root.WriteTo(output, edits);
        string written = Encoding.UTF8.GetString(output.WrittenSpan);
        Assert.StartsWith("""{ "a":-0.00e+12, "a":-9223372036854775808, "\u0062":[18446744073709551615,1.25,""", written);
        Assert.EndsWith(""",false,[1.2300,"\u0041",{}],null,1.25,-2.5,4294967295], "other": { "v":3 } }""", written);
        using var expected = JsonDocument.Parse(output.WrittenMemory);
        Assert.Equal("x\t\"\\\ud83d\ude42", expected.RootElement.GetProperty("b")[2].GetString());
        Assert.Equal(input.Trim(), root.GetRawText());
        Assert.Equal(4, root["a"].GetInt32());
        output.Clear();
        b.WriteTo(output, new LuminJsonEdit(b[2], int.MinValue));
        Assert.Equal("[1,2.0,-2147483648,true,null,0,0,0,0]", Encoding.UTF8.GetString(output.WrittenSpan));
        output.Clear();
        root.WriteTo(output, new LuminJsonEdit(root, ulong.MaxValue));
        Assert.Equal("18446744073709551615", Encoding.UTF8.GetString(output.WrittenSpan));
        output.Clear();
        root.WriteTo(output, new LuminJsonEdit(root, long.MinValue));
        Assert.Equal("-9223372036854775808", Encoding.UTF8.GetString(output.WrittenSpan));
        output.Clear();
        root.WriteTo(output, ReadOnlySpan<LuminJsonEdit>.Empty);
        Assert.Equal(input.Trim(), Encoding.UTF8.GetString(output.WrittenSpan));
    }

    /// <summary>Rejects overlaps, out-of-order values, keys, unrelated documents and stale targets.</summary>
    [Fact]
    public void IndexedEditValidationPrecedesOutput()
    {
        using var parser = new LuminJsonParser();
        byte[] input = """{"one" : [1,2],"two":3}"""u8.ToArray();
        var root = parser.ParseBorrowed(input);
        var a = root["one"];
        var properties = root.EnumerateObject();
        Assert.True(properties.MoveNext());
        var name = properties.Current.NameElement;
        var target = new LuminJsonEdit(a[0], 9);
        var output = new ArrayBufferWriter<byte>();
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, default(LuminJsonEdit)));
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, new LuminJsonEdit(name, 42)));
        Assert.Throws<ArgumentException>(() => a.WriteTo(output, new LuminJsonEdit(root["two"], 4)));
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, new LuminJsonEdit(root.Clone()["two"], 4)));
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, new[] { new LuminJsonEdit(a, 3), target }));
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, new[] { new LuminJsonEdit(a[1], 3), target }));
        Assert.Throws<ArgumentException>(() => root.WriteTo(output, new[] { target, target }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuminJsonEdit(a, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LuminJsonEdit(a, float.PositiveInfinity));
        Assert.Throws<FormatException>(() => new LuminJsonEdit(a, "\udfff"));
        var other = LuminJsonDocument.Parse("[1]"u8);
        var badSource = new LuminJsonEdit(a[1], other.RootElement);
        other.Dispose();
        Assert.Throws<ObjectDisposedException>(() => root.WriteTo(output, new[] { target, badSource }));
        var second = parser.ParseBorrowed(input);
        Assert.Throws<ObjectDisposedException>(() => second.WriteTo(output, target));
        Assert.Equal(0, output.WrittenCount);
    }

    /// <summary>Checks edited slots against the original occurrence in shared and changed records.</summary>
    [Fact]
    public void IndexedEditsSelectTheCorrectRepeatedRecord()
    {
        const string row = """{"key":"\u0061","items":[{"id":1},{"id":2}],"enabled":true}""";
        var rows = Enumerable.Repeat(row, 600).ToArray();
        byte[] input = Encoding.UTF8.GetBytes("[" + string.Join(',', rows) + "]");
        using var doc = LuminJsonDocument.ParseBorrowed(input);
        var root = doc.RootElement;
        var output = new ArrayBufferWriter<byte>();
        int[] selected = [0, 1, 20, 256, 599];
        var edits = selected.Select(i => new LuminJsonEdit(root[i]["items"][1]["id"], i + 100)).ToArray();
        foreach (int i in selected)
            rows[i] = row.Replace(":2}", ":" + (i + 100) + "}");
        root.WriteTo(output, edits);
        Assert.Equal("[" + string.Join(',', rows) + "]", Encoding.UTF8.GetString(output.WrittenSpan));
        Assert.True(input.AsSpan().SequenceEqual(root.GetRawUtf8()));
    }

    /// <summary>Requires byte identity and a matching depth before reusing a completed subtree.</summary>
    [Fact]
    public void LargeDocumentsValidateNonAdjacentSubtrees()
    {
        const string row = """{"title":"Repeated record with a shared prefix long enough to include all sampled bytes, with distinct escaped and numeric fields after the prefix","data":["\ud83d\ude42",1]}""";
        const string suffix = """{"title":"Repeated record with a shared prefix long enough to include all sampled bytes, with distinct escaped and numeric fields after the prefix","data":["\u0041",42]}""";
        var parts = Enumerable.Range(0, 400).Select(i => i % 2 == 0 ? row : "null").ToArray();
        parts[46] = suffix;
        string Json(string tail) => "{\"items\":[" + string.Join(",\n ", parts) + "," + tail + "]}";
        byte[] Input(string tail) => Encoding.UTF8.GetBytes(Json(tail));
        using var parser = new LuminJsonParser();
        var result = parser.ParseBorrowed(Input(row), 4);
        var records = result["items"];
        Assert.Equal(401, records.GetArrayLength());
        Assert.Equal(row, records[48].GetRawText());
        Assert.Equal("A", records[46]["data"][0].GetString());
        Assert.Equal(42, records[46]["data"][1].GetInt32());
        var clone = records[400].Clone();
        var output = new ArrayBufferWriter<byte>();
        result.WriteTo(output, new LuminJsonEdit(records[198]["data"][1], 77));
        parts[198] = row.Replace(",1]", ",77]");
        Assert.Equal(Json(row), Encoding.UTF8.GetString(output.WrittenSpan));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(Input("[" + row + "]"), 4));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(Input(row.Replace(",1]", ",01]")), 4));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(Input(row.Replace("de42", "0041")), 4));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(Input(row + "0"), 4));
        var recovered = parser.ParseBorrowed(Input("[" + row + "]"), 5);
        Assert.Equal(row, recovered["items"][400][0].GetRawText());
        Assert.True(clone["data"][0].ValueEquals("🙂"u8));
    }

    /// <summary>Compares direct numeric traversal with scalar conversions and lifetime checks.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NumericArrayCursorsPreserveConversions(bool utf8)
    {
        const string json = "[[-2147483648,-1,-0,0,2147483647],[1.25,0,-0,-0.0,1e200,-1.5,18446744073709551615],[],[1.0],[2147483648],[true],[{}]]";
        using var doc = utf8 ? LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(json)) : LuminJsonDocument.Parse(json);
        var root = doc.RootElement;
        var ints = root[0].EnumerateInt32Array();
        Assert.Throws<InvalidOperationException>(() => ints.Current);
        Assert.True(ints.MoveNext());
        var copy = ints;
        Assert.Equal(int.MinValue, copy.Current);
        int i = 0;
        do
        {
            Assert.Equal(root[0][i++].GetInt32(), ints.Current);
        } while (ints.MoveNext());
        Assert.Equal(5, i);
        Assert.False(ints.MoveNext());
        Assert.Throws<InvalidOperationException>(() => ints.Current);
        Assert.Equal(int.MinValue, copy.Current);
        i = 0;
        foreach (double value in root[1].EnumerateDoubleArray())
            Assert.Equal(BitConverter.DoubleToInt64Bits(root[1][i++].GetDouble()), BitConverter.DoubleToInt64Bits(value));
        Assert.Equal(7, i);
        Assert.False(root[2].EnumerateDoubleArray().MoveNext());
        Assert.False(root[2].EnumerateInt32Array().MoveNext());
        Assert.Throws<FormatException>(() => root[3].EnumerateInt32Array().MoveNext());
        Assert.Throws<FormatException>(() => root[4].EnumerateInt32Array().MoveNext());
        Assert.Throws<InvalidOperationException>(() => root[5].EnumerateDoubleArray().MoveNext());
        Assert.Throws<InvalidOperationException>(() => root[6].EnumerateInt32Array().MoveNext());
        Assert.Throws<InvalidOperationException>(() => root.EnumerateDoubleArray());
        Assert.Throws<InvalidOperationException>(() => root[0][0].EnumerateInt32Array());
        Assert.False(default(LuminJsonElement.NumberEnumerator<double>).MoveNext());
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => copy.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => copy.Current);
    }

    /// <summary>Rejects numeric iterators from both successful and failed previous generations.</summary>
    [Fact]
    public void NumericArrayCursorsTrackParserLifetime()
    {
        using var parser = new LuminJsonParser();
        var cursor = parser.ParseBorrowed("[1,2]"u8.ToArray()).EnumerateInt32Array();
        Assert.True(cursor.MoveNext());
        var next = parser.ParseBorrowed("[1.0,2.0]"u8.ToArray()).EnumerateDoubleArray();
        Assert.Throws<ObjectDisposedException>(() => cursor.Current);
        Assert.Throws<ObjectDisposedException>(() => cursor.MoveNext());
        Assert.True(next.MoveNext());
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("[1,"u8.ToArray()));
        Assert.Throws<ObjectDisposedException>(() => next.Current);
        Assert.Throws<ObjectDisposedException>(() => next.MoveNext());
    }

    /// <summary>Verifies all scalar kinds and the context around each slot on a reused short layout.</summary>
    [Fact]
    public void SequentialLayoutsValidateValuesBoundariesAndDepth()
    {
        using var parser = new LuminJsonParser();
        byte[] Message(string number, string text, string value) =>
            Encoding.UTF8.GetBytes("{\"id\":" + number + ",\"nested\":[{\"text\":" + text + "}],\"last\":" + value + "}");
        byte[] first = Message("1234", "\"\\u0041\"", "true");
        var result = parser.ParseBorrowed(first, 3);
        Assert.Equal(1234, result.GetProperty("id"u8).GetInt32());
        Array.Fill(first, (byte)0xff);
        var next = parser.ParseBorrowed(Message("-1.5", "\"\\u2603\"", "null"), 3);
        Assert.Equal(-1.5, next.GetProperty("id"u8).GetDouble());
        Assert.True(next["nested"][0]["text"].ValueEquals("☃"u8));
        Assert.Equal(LuminJsonValueKind.Null, next["last"].ValueKind);
        var changed = parser.ParseBorrowed(Message("true", "\"123456\"", "1e-2"), 3);
        Assert.True(changed["id"].GetBoolean());
        Assert.Equal("123456", changed["nested"][0]["text"].GetString());
        Assert.Equal(0.01, changed["last"].GetDouble());
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(Message("true", "\"123456\"", "1e-2"), 2));
        foreach (byte[] invalid in new[]
        {
            Message("0123", "\"\\u0041\"", "null"), Message("1.2e", "\"\\u0041\"", "true"),
            Message("1234", "\"\\uDFFF\"", "true"), Message("1234", "\"\\u001X\"", "true"),
            Message("1234", "\"\\u0041\"", "true").Select(b => b == ':' ? (byte)';' : b).ToArray(),
            Message("1234", "\"\\u0041\"", "nulL")
        })
        {
            var valid = parser.ParseBorrowed(Message("1234", "\"\\u0041\"", "true"));
            Assert.Throws<FormatException>(() => parser.ParseBorrowed(invalid));
            Assert.Throws<ObjectDisposedException>(() => valid.GetPropertyCount());
        }
        var shifted = parser.ParseBorrowed(Message("1", "\"long text\"", "false"));
        Assert.Equal("long text", shifted["nested"][0]["text"].GetString());
        Assert.False(shifted["last"].GetBoolean());
    }

    /// <summary>Exercises variable names, escaped keys and duplicate lookup across parser generations.</summary>
    [Fact]
    public void SequentialLayoutsRecheckNamesAndLastOccurrences()
    {
        using var parser = new LuminJsonParser();
        for (int i = 0; i < 32; i++)
        {
            string second = i % 2 == 0 ? "other" : "value";
            byte[] input = Encoding.UTF8.GetBytes("{\"value\":100,\"" + second + "\":200}");
            var root = parser.ParseBorrowed(input);
            Assert.Equal(i % 2 == 0 ? 100 : 200, root.GetProperty("value"u8).GetInt32());
            Assert.Equal(i % 2 == 0, root.TryGetProperty("other"u8, out _));
        }
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("""{"value":100,1234567:200}"""u8.ToArray()));
        for (int i = 0; i < 8; i++)
        {
            var key = i % 2 == 0 ? "\\u0061" : "\\u0062";
            var root = parser.ParseBorrowed(Encoding.UTF8.GetBytes("{\"a\":1,\"" + key + "\" : 2}"));
            Assert.Equal(i % 2 == 0 ? 2 : 1, root.GetProperty("a"u8).GetInt32());
        }
        for (int size = 3; size <= 258; size++)
        {
            var json = Encoding.UTF8.GetBytes("{\"tail\":" + new string(' ', Math.Max(0, size - 10)) + "1}");
            parser.ParseBorrowed(json);
            byte[] valid = json.ToArray();
            valid[valid.Length - 2] = (byte)'2';
            Assert.Equal(2, parser.ParseBorrowed(valid)["tail"].GetInt32());
            json[json.Length - 1] = (byte)']';
            Assert.Throws<FormatException>(() => parser.ParseBorrowed(json));
        }
    }

    /// <summary>Alternates several layouts and checks names, independent storage and recovery.</summary>
    [Fact]
    public void SequentialLayoutsSwitchBetweenMessageWidths()
    {
        using var parser = new LuminJsonParser();
        LuminJsonElement saved = default;
        for (int i = 0; i < 100; i++)
        {
            string value = (100 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string json = (i % 4) switch
            {
                0 => "{\"name\":\"one\",\"id\":" + value + "}",
                1 => "{\"id\":0,\"name\":\"\\u2603\",\"id\":" + value + "}",
                2 => "{\"tag\":true,\"child\":[{},1],\"id\":" + value + "}",
                _ => "{\"id\":" + value + ",\"items\":[\"\\u0041\",[2,3]],\"active\":false}"
            };
            byte[] input = Encoding.UTF8.GetBytes(json);
            var root = parser.ParseBorrowed(input, 3);
            Assert.Equal(100 + i, root.GetProperty("id"u8).GetInt32());
            Assert.Equal(json, root.GetRawText());
            if (i % 4 == 1)
                Assert.True(root.GetProperty("name"u8).ValueEquals("☃"u8));
            if (i % 4 == 3)
            {
                Assert.Equal("A", root["items"][0].GetString());
                Assert.Equal(3, root["items"][1][1].GetInt32());
            }
            if (i == 1)
                saved = root.Clone();
            Array.Fill(input, (byte)0xcc);
        }
        Assert.Equal(101, saved.GetProperty("id"u8).GetInt32());
        Assert.True(saved["name"].ValueEquals("☃"u8));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("""{"name":"one","id":010}"""u8.ToArray(), 3));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed(
            """{"id":123,"items":["\u0041",[2,3]],"active":false}"""u8.ToArray(), 2));
        var ok = parser.ParseBorrowed("""{"name":"one","id":429}"""u8.ToArray(), 3);
        Assert.Equal(429, ok.GetProperty("id"u8).GetInt32());
    }

    /// <summary>Prevents a custom byte source from returning or reusing an active parser's storage.</summary>
    [Fact]
    public void SequentialParserGuardsAgainstReentrantInput()
    {
        using var parser = new LuminJsonParser();
        using var manager = new CallbackMemory("[]"u8.ToArray());
        var old = parser.ParseBorrowed("[1]"u8.ToArray());
        manager.OnAccess = parser.Dispose;
        Assert.Throws<InvalidOperationException>(() => parser.ParseBorrowed(manager.Window));
        Assert.Throws<ObjectDisposedException>(() => old.GetArrayLength());
        manager.OnAccess = () => parser.ParseBorrowed("[2]"u8.ToArray());
        Assert.Throws<InvalidOperationException>(() => parser.ParseBorrowed(manager.Window));
        manager.OnAccess = null;
        Assert.Equal(0, parser.ParseBorrowed(manager.Window).GetArrayLength());
        Assert.Equal(3, parser.ParseBorrowed("[3]"u8.ToArray())[0].GetInt32());
    }

    private sealed class CallbackMemory(byte[] bytes) : MemoryManager<byte>
    {
        public Action? OnAccess { get; set; }
        public ReadOnlyMemory<byte> Window => CreateMemory(bytes.Length);

        /// <inheritdoc />
        public override Span<byte> GetSpan()
        {
            OnAccess?.Invoke();
            return bytes;
        }

        /// <inheritdoc />
        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Unpin() { }

        /// <inheritdoc />
        protected override void Dispose(bool disposing) { }
    }

    /// <summary>Ensures no view can dereference a later generation of a sequential parser.</summary>
    [Fact]
    public void ReusableParserInvalidatesViewsOnSuccessFailureAndDisposal()
    {
        using var parser = new LuminJsonParser();
        var first = parser.ParseBorrowed("""{"id":1,"rows":[2,"\u0061"]}"""u8.ToArray());
        var properties = first.EnumerateObject();
        Assert.True(properties.MoveNext());
        var property = properties.Current;
        var rows = first["rows"].EnumerateArray();
        Assert.True(rows.MoveNext());
        var item = rows.Current;
        var saved = first["rows"][1].Clone();
        Assert.Equal(1, first.GetProperty("id"u8).GetInt32());
        var second = parser.ParseBorrowed("""{"key":"\n","id":3}"""u8.ToArray());
        Assert.Throws<ObjectDisposedException>(() => first.GetRawText());
        Assert.Throws<ObjectDisposedException>(() => first.GetProperty("id"u8));
        Assert.Throws<ObjectDisposedException>(() => first.TryGetPointer("", out _));
        Assert.Throws<ObjectDisposedException>(() => property.Name);
        Assert.Throws<ObjectDisposedException>(() => property.Value);
        Assert.Throws<ObjectDisposedException>(() => rows.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => rows.Current);
        Assert.Throws<ObjectDisposedException>(() => properties.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => properties.Current);
        Assert.Throws<ObjectDisposedException>(() => item.NumberKind);
        Assert.Throws<ObjectDisposedException>(() => item.TryGetInt32(out _));
        Assert.Throws<ObjectDisposedException>(() => item.GetDouble());
        Assert.Equal(3, second.GetProperty("id"u8).GetInt32());
        Assert.True(second["key"].TryGetStringUtf8(out var text));
        Assert.True(text.SequenceEqual("\n"u8));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("""["\t\uD800"]"""u8.ToArray()));
        Assert.Throws<ObjectDisposedException>(() => { _ = second.GetRawUtf8().Length; });
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("[[0]]"u8.ToArray(), 1));
        Assert.Throws<FormatException>(() => parser.ParseBorrowed("[1] false"u8.ToArray()));
        var last = parser.ParseBorrowed("  [1] \t "u8.ToArray());
        Assert.Equal(1, last[0].GetInt32());
        parser.Dispose();
        Assert.Throws<ObjectDisposedException>(() => last.GetArrayLength());
        Assert.Throws<ObjectDisposedException>(() => parser.ParseBorrowed("[]"u8.ToArray()));
        Assert.True(saved.ValueEquals("a"u8));
    }

    /// <summary>Checks that lookup tables, cursors and grown buffers are scoped to one input.</summary>
    [Fact]
    public void ReusableParserResetsIndicesAndRecoversAfterGrowth()
    {
        using var parser = new LuminJsonParser();
        string[] entries = Enumerable.Range(0, 512).Select(i => $"\"key{i}\":{i}").ToArray();
        foreach (int round in Enumerable.Range(0, 3))
        {
            byte[] input = Encoding.UTF8.GetBytes("!{" + string.Join(",", entries) + "}!");
            var root = parser.ParseBorrowed(input.AsMemory(1, input.Length - 2));
            for (int i = 0; i < entries.Length; i++)
                Assert.Equal(i, root["key" + i].GetInt32());
            Array.Reverse(entries);
            string broken = "[\"" + new string('a', 100000) + "\\u0000\"," + new string('[', 4000);
            Assert.Throws<FormatException>(() => parser.ParseBorrowed(Encoding.UTF8.GetBytes(broken), 0));
            Assert.Throws<ObjectDisposedException>(() => root.TryGetString(out _));
            var recovered = parser.ParseBorrowed(Encoding.UTF8.GetBytes("{\"a\":" + round + "}"));
            Assert.Equal(round, recovered.GetProperty("a"u8).GetInt32());
        }
    }

    /// <summary>Checks map collisions, names beyond the inline positions and changes to a later key.</summary>
    [Fact]
    public void RecurringObjectLookupsKeepLastWins()
    {
        const string first = """{"id":1,"a":"test","nested":["a"],"i":2,"\u0069d":3,"":4,"n":5}""";
        const string renamed = """{"id":6,"a":"test","nested":["a"],"i":7,"\u0069d":8,"":9,"id":10}""";
        string json = "[" + string.Join(",", Enumerable.Repeat(first, 12)) + "," + renamed + "]";
        using var doc = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(json));
        for (int i = 0; i < 13; i++)
        {
            var row = doc.RootElement[i];
            Assert.Equal(7, row.GetPropertyCount());
            Assert.Equal(i == 12 ? 10 : 3, row.GetProperty("id"u8).GetInt32());
            Assert.Equal(i == 12 ? 7 : 2, row.GetProperty("i"u8).GetInt32());
            Assert.Equal(i == 12 ? 9 : 4, row.GetProperty(""u8).GetInt32());
            Assert.True(row.GetProperty("a"u8).ValueEquals("test"u8));
            Assert.Equal(i == 12 ? 10 : 3, row.Clone().GetProperty("id"u8).GetInt32());
        }
    }

    /// <summary>Checks that immutable decoded text survives growth, subtree rebasing and disposal.</summary>
    [Fact]
    public void EscapedUtf8ArenaRetainsRawSpelling()
    {
        string prefix = new string('q', 70001);
        string suffix = new string('s', 139997);
        string raw = "\"" + prefix + "\\u0000\\uD83D\\uDE42" + suffix + "\\n\"";
        string text = prefix + "\0\ud83d\ude42" + suffix + "\n";
        string body = "{\"\\u0061\":" + raw + ",\"n\":\"\\t\\r\\b\\f\"}";
        byte[] source = Encoding.UTF8.GetBytes("[\"\\u2603\"," + body + ",\"\\u2602\"]");
        byte[] original = source.ToArray();
        var doc = LuminJsonDocument.ParseBorrowed(source);
        var child = doc.RootElement[1];
        var value = child["a"];
        Assert.True(value.TryGetStringUtf8(out var bytes));
        Assert.True(bytes.SequenceEqual(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(raw, value.GetRawText());
        Assert.True(child["n"].ValueEquals("\t\r\b\f"u8));
        var name = child.EnumerateObject();
        Assert.True(name.MoveNext());
        Assert.True(name.Current.NameElement.TryGetStringUtf8(out var decodedName));
        Assert.True(decodedName.SequenceEqual("a"u8));
        var clone = child.Clone();
        var scalar = value.Clone();
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => value.TryGetStringUtf8(out _));
        Assert.Equal(original, source);
        source.AsSpan().Clear();
        Assert.Equal(body, clone.GetRawText());
        Assert.Equal(text, clone["a"].GetString());
        Assert.True(scalar.ValueEquals(Encoding.UTF8.GetBytes(text)));
        Assert.Equal(raw, scalar.GetRawText());
    }

    /// <summary>Checks mixed nested widths, duplicate decoded keys and reusing only equal record bytes.</summary>
    [Fact]
    public void RecordRunsKeepIndependentOffsetsAndDecodedText()
    {
        const string first = """{"id":1,"k":{"long":[{"v":"\uD83D\uDE42","i":2}],"a":3},"\u0061":"\u0000","a":"\t"}""";
        const string second = """{"id":100,"k":{"long":[{"v":"\u00e9","i":2345}],"a":3},"\u0061":"\u0000","a":"\t"}""";
        const string third = """{"id":12,"k":{"long":[{"v":"\u0061","i":2.25e+3}],"a":314},"\u0061":"\u0000","a":"\b"}""";
        string[] records = [first, first, first, second, third, """{"other":[{},[],0]}""", second];
        string json = "[" + string.Join(",\r\n  ", records) + "]";
        byte[] input = Encoding.UTF8.GetBytes(json);
        using var doc = LuminJsonDocument.ParseBorrowed(input);
        var root = doc.RootElement;
        Assert.Equal(records.Length, root.GetArrayLength());
        Assert.Equal(2345, root[3]["k"]["long"][0]["i"].GetInt32());
        Assert.Equal(2250d, root[4]["k"]["long"][0]["i"].GetDouble());
        Assert.Equal(314, root[4]["k"]["a"].GetInt32());
        Assert.True(root[4].GetProperty("a"u8).ValueEquals("\b"u8));
        Assert.Equal(0, root[5]["other"][0].GetPropertyCount());
        Assert.Equal(0, root[5]["other"][1].GetArrayLength());
        int index = 0;
        foreach (var record in root.EnumerateArray())
        {
            Assert.Equal(records[index], record.GetRawText());
            Assert.Equal(records[index], record.Clone().GetRawText());
            index++;
        }
        var copy = root.Clone();
        var selected = root[3]["k"].Clone();
        doc.Dispose();
        input.AsSpan().Clear();
        Assert.True(selected["long"][0]["v"].ValueEquals("\u00e9"u8));
        Assert.True(copy[2]["k"]["long"][0]["v"].ValueEquals("\ud83d\ude42"u8));
        Assert.True(copy[4]["a"].ValueEquals("\b"u8));
        var edited = copy.ToNode();
        edited[2]["k"]["a"] = 8;
        records[2] = first.Replace("\"a\":3", "\"a\":8");
        Assert.Equal("[" + string.Join(",\r\n  ", records) + "]", edited.ToJsonString());
    }

    /// <summary>Checks bailout, invalid suffixes, changed token sizes and depth limits during array indexing.</summary>
    [Fact]
    public void RecordRunsValidateEveryChangedTokenAndDelimiter()
    {
        const string flat = """{"escaped\u0020key":"\uD83D\uDE42","id":15,"value":"\t"}""";
        const string nested = """{"a":{"s":"\u005c","n":1},"b":[true,3],"c":false}""";
        foreach (string template in new[] { flat, nested })
        {
            byte[] Valid(string row) => Encoding.UTF8.GetBytes("[" + template + "," + row + "]");
            string changed = template.Replace("15", "159").Replace(":1}", ":1234}");
            using var grown = LuminJsonDocument.Parse(Valid(changed));
            Assert.Equal(changed, grown.RootElement[1].GetRawText());
            if (template == flat)
                Assert.Equal(159, grown.RootElement[1]["id"].GetInt32());
            else
                Assert.Equal(1234, grown.RootElement[1]["a"]["n"].GetInt32());
            foreach (string malformed in new[]
            {
                template.Substring(0, template.Length - 1), template + "x",
                template.Replace(":", ";"), template.Replace(",", ",,"),
                template.Replace("\\u", "\\x"), template.Replace(":1", ":01")
            })
                Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(Valid(malformed)));
            for (int size = 0; size < template.Length; size++)
            {
                string prefix = "[" + template + "," + template.Substring(0, size);
                Assert.Throws<FormatException>(() => LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(prefix)));
            }
        }
        byte[] tooDeep = Encoding.UTF8.GetBytes("[" + flat + "," + flat.Replace("15", "[0]") + "]");
        Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(tooDeep, 2));
        using var changedDepth = LuminJsonDocument.ParseBorrowed(tooDeep, 3);
        Assert.Equal(0, changedDepth.RootElement[1]["id"][0].GetInt32());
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
        Assert.Equal(utf8, root[2].TryGetStringUtf8(out var decoded));
        if (utf8)
            Assert.True(decoded.SequenceEqual(Encoding.UTF8.GetBytes(text)));
        Assert.False(root[2].TryGetStringUtf16(out _));
        for (int i = 3; i < 5; i++)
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
    public void WarmAccessDoesNotAllocate() => TestWorker.Run("--dom-warm");

    /// <summary>Runs one allocation check without test host activity or shared pool pressure.</summary>
    /// <param name="args">The command supplied to the test apphost.</param>
    /// <returns>True for a recognized DOM worker command.</returns>
    internal static bool RunAllocationWorker(string[] args)
    {
        if (args.Length != 1)
            return false;
        switch (args[0])
        {
            case "--dom-warm": MeasureWarmAccess(); break;
            case "--dom-utf8": MeasureFailedReads(true); break;
            case "--dom-utf16": MeasureFailedReads(false); break;
            default: return false;
        }
        return true;
    }

    /// <summary>Warms and measures DOM access in the isolated worker.</summary>
    private static void MeasureWarmAccess()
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

    /// <summary>Checks both source encodings at each signed, unsigned and floating-point boundary.</summary>
    /// <param name="utf8">Selects byte input when true.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryReadNumbers(bool utf8)
    {
        foreach (string text in new[]
        {
            "1", "-0", "9999", "-1234", "123456789", "12.0", "1e+2",
            "-2147483648", "2147483647", "2147483648", "4294967295", "4294967296",
            "-9223372036854775808", "9223372036854775807", "9223372036854775808", "18446744073709551615",
            "9007199254740993", "-9223372036854775809", "18446744073709551616", "123456789012345678901",
            "1.0", "1e2", "-0.0", "0.1", "1.25", "-65.613616999999977", "1.2345678901234567890123456789",
            "79228162514264337593543950335", "79228162514264337593543950336", "1e-400", "5e-324",
            "3.4028235e38", "1e39", "1.7976931348623157e308"
        })
        {
            using var doc = Parse(text, utf8);
            var item = doc.RootElement;
            var node = item.ToNode();
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            bool signed = long.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out long i64);
            bool unsigned = ulong.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out ulong u64);
            var kind = signed || unsigned ? LuminJsonNumberKind.Integer : LuminJsonNumberKind.Floating;
            Assert.Equal(kind, item.NumberKind);
            Assert.Equal(kind, node.NumberKind);
            Assert.Equal(int.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out int i32), item.TryGetInt32(out int a));
            Assert.Equal(i32, a);
            Assert.Equal(uint.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out uint u32), item.TryGetUInt32(out uint b));
            Assert.Equal(u32, b);
            Assert.Equal(signed, item.TryGetInt64(out long c));
            Assert.Equal(i64, c);
            Assert.Equal(unsigned, item.TryGetUInt64(out ulong d));
            Assert.Equal(u64, d);
            Assert.Equal(signed, node.TryGetInt64(out c));
            Assert.Equal(i64, c);
            Assert.Equal(unsigned, node.TryGetUInt64(out d));
            Assert.Equal(u64, d);
            Assert.True(item.TryGetDouble(out double wide));
            Assert.Equal(BitConverter.DoubleToInt64Bits(double.Parse(text, culture)), BitConverter.DoubleToInt64Bits(wide));
            Assert.Equal(wide, item.GetDouble());
            Assert.True(node.TryGetDouble(out var nodeDouble));
            Assert.Equal(wide, nodeDouble);
            float expected = float.Parse(text, culture);
            Assert.Equal(float.IsFinite(expected), item.TryGetSingle(out float narrow));
            Assert.Equal(BitConverter.SingleToInt32Bits(float.IsFinite(expected) ? expected : 0), BitConverter.SingleToInt32Bits(narrow));
            if (float.IsFinite(expected))
                Assert.Equal(narrow, item.GetSingle());
            Assert.Equal(decimal.TryParse(text, System.Globalization.NumberStyles.Float, culture, out decimal number),
                item.TryGetDecimal(out decimal exact));
            Assert.Equal(decimal.GetBits(number), decimal.GetBits(exact));
            if (exact != 0)
                Assert.Equal(exact, item.GetDecimal());
            Assert.False(item.TryGetString(out var str));
            Assert.Null(str);
            Assert.False(item.TryGetBoolean(out bool flag));
            Assert.False(flag);
        }

        foreach (int width in new[] { 511, 512, 513, 4096 })
        {
            using var doc = Parse("0.1" + new string('0', width - 4) + "1", utf8);
            var item = doc.RootElement;
            Assert.Equal(LuminJsonNumberKind.Floating, item.NumberKind);
            Assert.True(item.TryGetDouble(out double wide));
            Assert.Equal(0.1, wide);
            Assert.True(item.TryGetSingle(out float narrow));
            Assert.Equal(0.1f, narrow);
            Assert.True(item.TryGetDecimal(out decimal exact));
            Assert.Equal(0.1m, exact);
            Assert.False(item.TryGetInt64(out long integer));
            Assert.Equal(0, integer);
        }
        foreach (string text in new[] { "+", "+1", "NaN", "Infinity", "-Infinity", "1e309" })
            Assert.Throws<FormatException>(() => Parse(text, utf8));
    }

    /// <summary>Distinguishes a missing value, explicit null and successful default-valued reads.</summary>
    /// <param name="utf8">Selects byte input when true.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryReadNonNumbers(bool utf8)
    {
        using var doc = Parse("""[null,{},[],"","a\u00e9\u4E2D\ud83d\ude00\t",false,true,"42","NaN"]""", utf8);
        var root = doc.RootElement;
        for (int i = -1; i < root.GetArrayLength(); i++)
        {
            var item = i < 0 ? default : root[i];
            Assert.Equal(LuminJsonNumberKind.Undefined, item.NumberKind);
            Assert.False(item.TryGetInt32(out int a));
            Assert.False(item.TryGetUInt32(out uint b));
            Assert.False(item.TryGetInt64(out long c));
            Assert.False(item.TryGetUInt64(out ulong d));
            Assert.False(item.TryGetSingle(out float e));
            Assert.False(item.TryGetDouble(out double f));
            Assert.False(item.TryGetDecimal(out decimal g));
            Assert.Equal((0, 0U, 0L, 0UL, 0f, 0d, 0m), (a, b, c, d, e, f, g));
            bool str = item.ValueKind == LuminJsonValueKind.String;
            Assert.Equal(str, item.TryGetString(out var text));
            Assert.Equal(str ? item.GetString() : null, text);
            Assert.Equal(i is 5 or 6, item.TryGetBoolean(out bool flag));
            Assert.Equal(i == 6, flag);
            if (i < 0)
                continue;
            var node = item.ToNode();
            Assert.Equal(item.NumberKind, node.NumberKind);
            Assert.False(node.TryGetDouble(out f));
            Assert.Equal(0, f);
            Assert.Equal(str, node.TryGetString(out var decoded));
            Assert.Equal(text, decoded);
            Assert.Equal(i is 5 or 6, node.TryGetBoolean(out bool boolean));
            Assert.Equal(flag, boolean);
        }
        Assert.Null(root[0].GetString());
        Assert.True(root[4].ValueEquals("a\u00e9\u4e2d\U0001f600\t"));
        Assert.True(root[4].ValueEquals("a\u00e9\u4e2d\U0001f600\t"u8));
        Assert.False(root[4].ValueEquals("a\u00e9\u4e2d"));
        Assert.False(root[4].ValueEquals("a\u00e9\u4e2d\U0001f601\t"u8));
        Assert.False(root[4].ValueEquals("a\u00e9\u4e2d\U0001f600\t!"));
    }

    /// <summary>Ensures Try reads report invalid ownership even when the requested kind differs.</summary>
    [Fact]
    public void TryReadsRequireLiveStorage()
    {
        var doc = LuminJsonDocument.Parse("42"u8);
        var item = doc.RootElement;
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => item.NumberKind);
        Assert.Throws<ObjectDisposedException>(() => item.TryGetInt32(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetUInt32(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetInt64(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetUInt64(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetSingle(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetDouble(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetDecimal(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetString(out _));
        Assert.Throws<ObjectDisposedException>(() => item.TryGetBoolean(out _));
    }

    /// <summary>Checks the source token, explicit numeric representations and snapshots after edits.</summary>
    [Fact]
    public void TryReadEditedNodes()
    {
        var tree = LuminJsonNode.Parse("""{"items":[1e2,42],"duplicate":1,"duplicate":null}""").AsObject();
        Assert.False(tree["duplicate"].TryGetString(out var absent));
        Assert.Null(absent);
        Assert.True(tree.Remove("duplicate"));
        Assert.True(tree["duplicate"].TryGetInt32(out int one));
        Assert.Equal(1, one);
        var items = tree["items"].AsArray();
        Assert.Equal(LuminJsonNumberKind.Floating, items[0].NumberKind);
        Assert.False(items[0].TryGetInt64(out _));
        Assert.True(items[1].TryGetUInt32(out uint u32));
        Assert.Equal(42U, u32);
        items[0] = LuminJsonValue.Create(ulong.MaxValue);
        Assert.Equal(LuminJsonNumberKind.Integer, items[0].NumberKind);
        Assert.False(items[0].TryGetInt64(out long signed));
        Assert.Equal(0, signed);
        Assert.True(items[0].TryGetUInt64(out ulong unsigned));
        Assert.Equal(ulong.MaxValue, unsigned);
        items.RemoveAt(0);
        Assert.True(items[0].TryGetInt32(out int current));
        Assert.Equal(42, current);
        var child = new LuminJsonObject { ["values"] = new LuminJsonArray() };
        var values = child["values"].AsArray();
        values.Add(LuminJsonValue.Create(false));
        values.Add(LuminJsonValue.Create(""));
        Assert.True(values[0].TryGetBoolean(out bool flag));
        Assert.False(flag);
        Assert.True(values[1].TryGetString(out var empty));
        Assert.Equal("", empty);
        Assert.False(child.TryGetBoolean(out _));
        Assert.False(values.TryGetInt32(out _));
        foreach (var integer in new[] { LuminJsonValue.Create(int.MinValue), LuminJsonValue.Create(long.MinValue),
            LuminJsonValue.Create(uint.MaxValue), LuminJsonValue.Create(ulong.MaxValue), LuminJsonValue.Create(1m) })
        {
            Assert.Equal(LuminJsonNumberKind.Integer, integer.NumberKind);
            Assert.True(integer.TryGetInt64(out _) || integer.TryGetUInt64(out _));
            Assert.True(integer.TryGetDouble(out double number));
            Assert.Equal(integer.GetDouble(), number);
        }
        foreach (var real in new[] { LuminJsonValue.Create(1.0f), LuminJsonValue.Create(1.0d), LuminJsonValue.Create(-0.0d) })
        {
            items[0] = real;
            Assert.Equal(LuminJsonNumberKind.Floating, items[0].NumberKind);
            Assert.True(real.TryGetInt64(out signed));
            Assert.Equal(real.GetInt64(), signed);
            Assert.True(real.TryGetSingle(out float single));
            Assert.Equal(real.GetSingle(), single);
            Assert.Equal(LuminJsonNumberKind.Integer, real.ToElement().NumberKind);
            Assert.Equal(LuminJsonNumberKind.Integer, real.DeepClone().NumberKind);
        }
        foreach (decimal number in new[] { 1.0m, 1.00m, 18446744073709551616m, decimal.MinValue })
        {
            var real = LuminJsonValue.Create(number);
            Assert.Equal(LuminJsonNumberKind.Floating, real.NumberKind);
            Assert.Equal(real.NumberKind, real.ToElement().NumberKind);
            Assert.False(real.TryGetInt64(out _));
            Assert.False(real.TryGetUInt64(out _));
            Assert.True(real.TryGetDecimal(out decimal result));
            Assert.Equal(decimal.GetBits(number), decimal.GetBits(result));
        }
        var fraction = LuminJsonValue.Create(0.1f);
        Assert.True(fraction.TryGetDouble(out double wide));
        Assert.Equal(fraction.GetDouble(), wide);
        Assert.True(fraction.TryGetDecimal(out decimal exact));
        Assert.Equal(fraction.GetDecimal(), exact);
    }

    /// <summary>Measures mismatched types, numeric overflows and canonical edited values after warmup.</summary>
    /// <param name="utf8">Selects byte input when true.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedTryReadsDoNotAllocate(bool utf8) =>
        TestWorker.Run(utf8 ? "--dom-utf8" : "--dom-utf16");

    /// <summary>Measures failed reads after warming the selected encoding.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    private static void MeasureFailedReads(bool utf8)
    {
        using var doc = Parse("""[null,1.0,-1,18446744073709551616,1e39,"123"]""", utf8);
        var root = doc.RootElement;
        var missing = default(LuminJsonElement);
        var edited = LuminJsonValue.Create(double.MaxValue);
        var original = root[4].ToNode();
        var scaled = LuminJsonValue.Create(1.00m);
        bool Check() => !missing.TryGetString(out _) && !root[0].TryGetDecimal(out _) &&
            !root[1].TryGetInt32(out _) && !root[2].TryGetUInt32(out _) && !root[3].TryGetUInt64(out _) &&
            !root[4].TryGetSingle(out _) && !root[5].TryGetDouble(out _) && !root[5].TryGetBoolean(out _) &&
            !original.TryGetDecimal(out _) && !edited.TryGetSingle(out _) && !edited.TryGetDecimal(out _) &&
            !scaled.TryGetInt64(out _) && scaled.NumberKind == LuminJsonNumberKind.Floating &&
            root[3].NumberKind == LuminJsonNumberKind.Floating;
        bool result = true;
        for (int i = 0; i < 128; i++)
            result &= Check();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++)
            result &= Check();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result);
        Assert.Equal(0, allocated);
    }

    /// <summary>Exercises compact runs through index growth, mixed tails and incomplete separators.</summary>
    /// <param name="utf8">Selects byte input when true.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompactRunsRespectBoundaries(bool utf8)
    {
        const int count = 70000;
        string json = "[" + string.Concat(Enumerable.Repeat("1,", count)) +
            """-2,0.12345678901234567,true,null,{"v" :       3},[4,5], "a\n\u00e9"]""";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        Assert.Equal(count + 7, root.GetArrayLength());
        Assert.Equal(1, root[count - 1].GetInt32());
        Assert.Equal(-2, root[count].GetInt32());
        Assert.Equal(0.12345678901234567, root[count + 1].GetDouble());
        Assert.True(root[count + 2].GetBoolean());
        Assert.Equal(LuminJsonValueKind.Null, root[count + 3].ValueKind);
        Assert.Equal(3, root[count + 4]["v"].GetInt32());
        Assert.Equal(5, root[count + 5][1].GetInt32());
        Assert.True(root[count + 6].ValueEquals("a\n\u00e9"));
        Assert.Equal(json, root.GetRawText());
        foreach (string invalid in new[] { "1,2", "[1,-]", "[1,2,]", "[1,01]", "[1,0.e1]", "[1,2e-]", "[1,2,3}" })
            Assert.Throws<FormatException>(() => Parse(invalid, utf8));
        for (int i = 0; i <= 24; i++)
        {
            string prefix = "[1,2,0." + new string('1', i);
            Assert.Throws<FormatException>(() => Parse(prefix + "x12345678]", utf8));
            Assert.Throws<FormatException>(() => Parse(prefix + "e+]", utf8));
            byte[] bytes = Encoding.UTF8.GetBytes("[\"\\n" + new string('x', i) + "xabcdefghijklmnopqrstuvwxy0123456789\"]");
            bytes[4 + i] = 0x80;
            Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(bytes));
        }
    }

    /// <summary>Exercises decoded numeric payloads without losing raw spellings or cross-type conversions.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedNumberWalks(bool utf8)
    {
        string numbers = string.Join(",", Enumerable.Repeat("-0,1.25,1e2,5e-324,9007199254740993,1.00", 64));
        string json = "{\"a\":[" + numbers + "],\"b\":[9.75,true]}";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        var array = root["a"];
        var first = array[0];
        var second = array[1];
        for (int pass = 0; pass < 4; pass++)
        {
            var partial = array.EnumerateArray();
            Assert.True(partial.MoveNext());
            Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(partial.Current.GetDouble()));
        }
        for (int pass = 0; pass < 2; pass++)
        {
            int count = 0;
            foreach (var value in array.EnumerateArray())
            {
                Assert.Equal(LuminJsonValueKind.Number, value.ValueKind);
                count++;
            }
            Assert.Equal(384, count);
        }
        Assert.True(first.TryGetDouble(out double zero));
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(zero));
        for (int pass = 0; pass < 4; pass++)
        {
            int i = 0;
            foreach (var value in array.EnumerateArray())
            {
                double expected = (i++ % 6) switch
                {
                    0 => -0d, 1 => 1.25, 2 => 100, 3 => double.Epsilon, 4 => 9007199254740992d, _ => 1
                };
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(value.GetDouble()));
            }
        }
        Assert.Equal("1e2", array[2].GetRawText());
        Assert.False(array[2].TryGetInt32(out _));
        Assert.Equal(9007199254740993L, array[4].GetInt64());
        Assert.Equal(decimal.GetBits(1.00m), decimal.GetBits(array[5].GetDecimal()));
        Assert.Equal(9.75, root["b"][0].GetDouble());
        Assert.False(root["b"][1].TryGetDouble(out _));
        Assert.Equal(json, root.GetRawText());
        var clone = array.Clone();
        var tree = root.ToNode();
        tree["a"][1] = 7;
        Assert.Equal(1.25, second.GetDouble());
        Assert.Equal(7, tree["a"][1].GetInt32());
        doc.Dispose();
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => second.GetDouble());
        Assert.Throws<ObjectDisposedException>(() => first.TryGetDouble(out _));
        Assert.Equal(1.25, clone[1].GetDouble());
    }

    /// <summary>Reads mixed arrays concurrently and checks lookup tables next to eager numeric rows.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConcurrentMixedReads(bool utf8)
    {
        string keys = string.Join(",", Enumerable.Range(0, 80).Select(i => $"\"k{i}\":{i}"));
        string numbers = string.Join(",", Enumerable.Repeat("0,-0,-2147483648,2147483647", 64));
        using var doc = Parse("{\"items\":[" + numbers + "],\"obj\":{" + keys + ",\"k0\":99}}", utf8);
        var array = doc.RootElement["items"];
        var obj = doc.RootElement["obj"];
        for (int pass = 0; pass < 2; pass++)
            foreach (var value in array.EnumerateArray())
                Assert.True(value.TryGetInt32(out _));
        Parallel.For(0, 32, _ =>
        {
            int i = 0;
            foreach (var item in array.EnumerateArray())
            {
                int expected = (i++ & 3) switch { 2 => int.MinValue, 3 => int.MaxValue, _ => 0 };
                Assert.Equal(expected, item.GetInt32());
            }
            Assert.Equal(256, i);
        });
        Assert.True(array[2].TryGetInt32(out int minimum));
        Assert.Equal(int.MinValue, minimum);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(array[1].GetDouble()));
        Parallel.For(0, 32, i =>
        {
            Assert.Equal(i == 0 ? 99 : i, obj["k" + i].GetInt32());
            Assert.Equal(99, obj["k0"].GetInt32());
            Assert.Equal(int.MaxValue, array[3].GetInt32());
        });
        var retained = array[1];
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => retained.GetInt32());
        Assert.Throws<ObjectDisposedException>(() => retained.TryGetInt32(out _));

        foreach (var invalid in new[] { "null", "false", "\"42\"", "1.0", "2147483648" })
        {
            using var mixed = Parse("[" + numbers + "," + invalid + ",4]", utf8);
            var root = mixed.RootElement;
            for (int pass = 0; pass < 5; pass++)
            {
                int accepted = 0;
                foreach (var value in root.EnumerateArray())
                    if (value.TryGetInt32(out _))
                        accepted++;
                Assert.Equal(257, accepted);
            }
            Assert.False(root[256].TryGetInt32(out _));
            Assert.Equal(invalid, root[256].GetRawText());
            Assert.Equal(4, root[257].GetInt32());
        }
    }

    /// <summary>Checks large flat arrays and the last eagerly decoded value.</summary>
    [Fact]
    public void LargeNumberArrays()
    {
        foreach (int count in new[] { 127, 128, 65536, 65537 })
        {
            string numbers = string.Concat(Enumerable.Repeat("1,", count - 1));
            var array = LuminJsonElement.Parse("[" + numbers + "-7]");
            for (int pass = 0; pass < 4; pass++)
            {
                int sum = 0;
                foreach (var number in array.EnumerateArray())
                    sum += number.GetInt32();
                Assert.Equal(count - 8, sum);
                Assert.True(array[count - 1].TryGetInt32(out int last));
                Assert.Equal(-7, last);
            }
        }
    }

    /// <summary>Compares eagerly decoded numbers with the framework parsers across deterministic samples.</summary>
    /// <param name="utf8">Selects the document encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DecodedNumbersMatchFramework(bool utf8)
    {
        var random = new Random(7411);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        for (int sample = 0; sample < 2048; sample++)
        {
            string text;
            switch (sample & 3)
            {
                case 0:
                    text = random.NextInt64(0, long.MaxValue).ToString(culture);
                    break;
                case 1:
                    ulong high = (ulong)(uint)random.Next() << 32 | (uint)random.Next();
                    text = (sample & 8) == 0 ? high.ToString(culture) : "-" + (high % 9000000000000000000UL).ToString(culture);
                    break;
                case 2:
                    text = (random.NextDouble() * Math.Pow(10, random.Next(-30, 30))).ToString("R", culture);
                    break;
                default:
                    text = random.Next(0, 1_000_000).ToString(culture) + "." +
                        random.Next(0, 1_000_000).ToString("D6", culture) + "e" + random.Next(-20, 20).ToString(culture);
                    break;
            }
            using var doc = Parse(text, utf8);
            var item = doc.RootElement;
            var node = item.ToNode();
            bool signed = long.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out long i64);
            bool unsigned = ulong.TryParse(text, System.Globalization.NumberStyles.Integer, culture, out ulong u64);
            Assert.Equal(signed || unsigned ? LuminJsonNumberKind.Integer : LuminJsonNumberKind.Floating, item.NumberKind);
            Assert.Equal(signed, item.TryGetInt64(out long actualInt));
            Assert.Equal(i64, actualInt);
            Assert.Equal(signed, node.TryGetInt64(out actualInt));
            Assert.Equal(i64, actualInt);
            Assert.Equal(unsigned, item.TryGetUInt64(out ulong actualUnsigned));
            Assert.Equal(u64, actualUnsigned);
            Assert.True(item.TryGetDouble(out double actualDouble));
            Assert.Equal(BitConverter.DoubleToInt64Bits(double.Parse(text, culture)), BitConverter.DoubleToInt64Bits(actualDouble));
            Assert.Equal(BitConverter.DoubleToInt64Bits(actualDouble), BitConverter.DoubleToInt64Bits(item.GetDouble()));
            bool singleParsed = float.TryParse(text, System.Globalization.NumberStyles.Float, culture, out float expectedSingle);
            bool singleOk = item.TryGetSingle(out float actualSingle);
            Assert.Equal(singleParsed && float.IsFinite(expectedSingle), singleOk);
            if (singleOk)
                Assert.Equal(BitConverter.SingleToInt32Bits(expectedSingle), BitConverter.SingleToInt32Bits(actualSingle));
            bool decimalParsed = decimal.TryParse(text, System.Globalization.NumberStyles.Float, culture, out decimal expectedDecimal);
            Assert.Equal(decimalParsed, item.TryGetDecimal(out decimal actualDecimal));
            if (decimalParsed)
                Assert.Equal(decimal.GetBits(expectedDecimal), decimal.GetBits(actualDecimal));
        }
    }

    /// <summary>Checks literal and escaped UTF-8 names, controls and multibyte tails around short probes.</summary>
    [Fact]
    public void ShortUtf8NamesAndEscapedScalars()
    {
        foreach (int scalar in new[] { 0x80, 0x7ff, 0x800, 0xffff, 0x10000, 0x1f600, 0x10ffff })
        {
            string decoded = char.ConvertFromUtf32(scalar);
            string escaped = string.Concat(decoded.Select(c => "\\u" + ((int)c).ToString("X4")));
            for (int length = 0; length <= 17; length++)
            {
                string prefix = new string('a', length);
                string raw = "{\"" + prefix + escaped + "\":\"" + prefix + escaped + "\",\"post\":123456789}";
                byte[] expected = Encoding.UTF8.GetBytes(prefix + decoded);
                using var doc = LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(raw));
                var item = doc.RootElement.GetProperty(expected);
                Assert.True(item.ValueEquals(expected));
                Assert.False(item.ValueEquals(expected.AsSpan(0, expected.Length - 1)));
                expected[expected.Length - 1] ^= 1;
                Assert.False(item.ValueEquals(expected));
                Assert.Equal(raw, doc.RootElement.GetRawText());
                byte[] illegal = Encoding.UTF8.GetBytes("{\"" + prefix + "\":0,\"another\":123456789}");
                illegal[2 + length] = 0x1f;
                Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(illegal));
            }
        }
    }

    /// <summary>Exercises UTF-8 scalar boundaries before a quote, an escape and mixed text.</summary>
    [Fact]
    public void Utf8StringBoundaries()
    {
        string unicode = "\u0080\u07ff\u0800\ud7ff\ue000\uffff\U00010000\U0010ffff";
        var malformed = new byte[][]
        {
            new byte[] { 0x80 }, new byte[] { 0xc0, 0x80 }, new byte[] { 0xc1, 0xbf },
            new byte[] { 0xc2, 0x7f }, new byte[] { 0xdf, 0xc0 }, new byte[] { 0xe0, 0x9f, 0xbf },
            new byte[] { 0xed, 0xa0, 0x80 }, new byte[] { 0xed, 0xbf, 0xbf }, new byte[] { 0xef, 0x80, 0x7f },
            new byte[] { 0xf0, 0x8f, 0xbf, 0xbf }, new byte[] { 0xf4, 0x90, 0x80, 0x80 },
            new byte[] { 0xf5, 0x80, 0x80, 0x80 }, new byte[] { 0xf0, 0x90, 0x80, 0xc0 },
            new byte[] { 0xc2 }, new byte[] { 0xe1, 0x80 }, new byte[] { 0xf0, 0x90, 0x80 }
        };
        for (int length = 0; length <= 17; length++)
        {
            string prefix = new string('a', length);
            string name = prefix + unicode;
            string raw = "{\"" + name + "\":\"" + name + "\\u0061" + unicode + "suffix\\t\"}";
            using var doc = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(raw));
            var value = doc.RootElement.GetProperty(Encoding.UTF8.GetBytes(name));
            Assert.True(value.ValueEquals(Encoding.UTF8.GetBytes(name + "a" + unicode + "suffix\t")));
            Assert.Equal(raw, doc.RootElement.GetRawText());
            foreach (byte[] bad in malformed)
            {
                byte[] bytes = Encoding.UTF8.GetBytes("\"" + prefix).Concat(bad)
                    .Concat("\\ntrailing-text\""u8.ToArray()).ToArray();
                Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(bytes));
                byte[] truncated = Encoding.UTF8.GetBytes("\"" + prefix + unicode).Concat(bad).Append((byte)'"').ToArray();
                Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(truncated));
            }
        }
    }

    /// <summary>Requires ordinal comparison up to each escape, including across vector boundaries.</summary>
    [Fact]
    public void EscapedLiteralRuns()
    {
        foreach (int count in Enumerable.Range(0, 34).Concat(new[] { 63, 64, 65, 255, 256, 257, 1024 }))
        {
            string run = new string('a', count);
            string escaped = run + "\\\\" + run + "\\uD83D\\uDE00" + run + "\\n" + run;
            string decoded = run + "\\" + run + "😀" + run + "\n" + run;
            string json = "{\"" + escaped + "\":\"" + escaped + "\"}";
            using var doc = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(json));
            byte[] query = Encoding.UTF8.GetBytes(decoded);
            var item = doc.RootElement.GetProperty(query);
            Assert.True(item.ValueEquals(query));
            Assert.True(item.ValueEquals(decoded.AsSpan()));
            Assert.False(item.ValueEquals(query.AsSpan(0, query.Length - 1)));
            Assert.False(item.ValueEquals(Encoding.UTF8.GetBytes(decoded + "x")));
            foreach (int offset in new[] { 0, count, count + 1, 2 * count, 2 * count + 1, query.Length - 1 })
            {
                query[offset] ^= 1;
                Assert.False(item.ValueEquals(query));
                Assert.False(doc.RootElement.TryGetProperty(query, out _));
                query[offset] ^= 1;
            }
            Assert.Equal(json, doc.RootElement.GetRawText());
        }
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
