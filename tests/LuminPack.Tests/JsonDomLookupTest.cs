using System.Buffers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks DOM property lookup, duplicate ordering, escaped names and lazy lookup tables.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDomLookupTest
{
    /// <summary>Checks every byte of short keys and values, including the final token in the input.</summary>
    [Fact]
    public void ShortTextMatchesEveryByteAndLength()
    {
        foreach (string prefix in new[] { "a", "\u00e9", "\u65e5", "\U0001f642" })
        {
            for (int suffix = 0; suffix <= 9; suffix++)
            {
                string name = prefix + new string('x', suffix);
                byte[] query = Encoding.UTF8.GetBytes(name);
                string quoted = "\"" + name + "\"";
                using var doc = Parse("{" + quoted + ":null," + quoted + ":" + quoted + "}", true);
                var root = doc.RootElement;
                var value = root.GetProperty(query);
                Assert.Equal(quoted, value.GetRawText());
                Assert.True(value.ValueEquals(name));
                Assert.False(value.ValueEquals(query.AsSpan(1)));
                for (int i = 0; i < query.Length; i++)
                {
                    Assert.True(root.GetProperty(query).ValueEquals(query));
                    query[i] ^= 1;
                    Assert.False(root.TryGetProperty(query, out _));
                    Assert.False(value.ValueEquals(query));
                    query[i] ^= 1;
                }
                var copy = root.Clone();
                doc.Dispose();
                Assert.Throws<ObjectDisposedException>(() => root.GetProperty(query));
                Assert.True(copy.GetProperty(query).ValueEquals(query));
            }
        }
    }

    /// <summary>Exercises shared root cursors, collisions, escapes and keys beyond a byte-sized row index.</summary>
    [Fact]
    public void SharedRootLookupsKeepTheLastDecodedName()
    {
        string json = """{"":0,"aa":1,"ab":2,"abcde":3,"aa":4,"a\u0062":5,"abc":6,"nested":{"aa":7},"array":["""
            + string.Join(',', Enumerable.Range(0, 300)) + """],"after":8}""";
        using var doc = Parse(json, true);
        var root = doc.RootElement;
        Parallel.For(0, 2048, i =>
        {
            switch (i % 4)
            {
                case 0:
                    Assert.Equal(4, root.GetProperty("aa"u8).GetInt32());
                    Assert.Equal(7, root.GetProperty("nested"u8).GetProperty("aa"u8).GetInt32());
                    Assert.False(root.TryGetProperty("ac"u8, out _));
                    break;
                case 1:
                    Assert.Equal(5, root.GetProperty("ab"u8).GetInt32());
                    Assert.Equal(3, root.GetProperty("abcde"u8).GetInt32());
                    break;
                case 2:
                    Assert.Equal(8, root.GetProperty("after"u8).GetInt32());
                    Assert.Equal(0, root.GetProperty(ReadOnlySpan<byte>.Empty).GetInt32());
                    break;
                default:
                    Assert.Equal(6, root.GetProperty("abc"u8).GetInt32());
                    Assert.Equal(5, root.GetProperty("ab").GetInt32());
                    break;
            }
        });
        Assert.Equal(4, root.GetProperty("aa"u8).GetInt32());
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => root.GetProperty("aa"u8));
    }

    /// <summary>Checks both halves and the odd tail of flat scans before and after index publication.</summary>
    /// <param name="count">Number of properties, including both short-key duplicates.</param>
    [Theory]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(65)]
    public void ShortKeysInFlatObjects(int count)
    {
        for (int width = 4; width <= 8; width++)
        {
            var name = new string('x', width);
            var near = name[..^1] + "y";
            var other = "y" + name[1..];
            var keys = Enumerable.Range(0, count - 4).Select(i => $"\"k{i}\":{i}");
            string json = "{\"" + near + "\":2,\"" + name + "\":1," + string.Join(',', keys) +
                ",\"\\u0078" + name[1..] + "\":3,\"" + other + "\":4}";
            foreach (string query in new[] { name, near, other, new string('y', width), "k0" })
            {
                using var doc = Parse(json, true);
                var root = doc.RootElement;
                byte[] bytes = Encoding.UTF8.GetBytes(query);
                int expected = query == name ? 3 : query == near ? 2 : query == other ? 4 : query == "k0" ? 0 : -1;
                for (int pass = 0; pass < 8; pass++)
                {
                    Assert.Equal(expected >= 0, root.TryGetProperty(bytes, out var value));
                    if (expected >= 0)
                        Assert.Equal(expected, value.GetInt32());
                    Assert.False(root.TryGetProperty("absent"u8, out _));
                }
            }
        }
    }

    /// <summary>Verifies duplicate names, all short/long name lengths and both query encodings.</summary>
    /// <param name="utf8">Whether the document is parsed from UTF-8 bytes.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateAndBoundedLengthLookups(bool utf8)
    {
        var builder = new StringBuilder("{");
        builder.Append("\"a\":1,\"\\u0061\":2,\"a\":3,");
        for (int i = 0; i <= 20; i++)
        {
            if (i != 0)
                builder.Append(',');
            string name = new string((char)('a' + i % 26), i) + i;
            builder.Append(JsonSerializer.Serialize(name)).Append(':').Append(i);
        }
        builder.Append(",\"empty\":0}");
        string json = builder.ToString();
        using var document = Parse(json, utf8);
        var root = document.RootElement;

        Assert.Equal(3, root.GetProperty("a").GetInt32());
        Assert.Equal(3, root.GetProperty("a"u8).GetInt32());
        Assert.Equal(3, root.GetProperty("a".AsSpan()).GetInt32());
        Assert.Equal(3, root.GetProperty(Encoding.UTF8.GetBytes("a")).GetInt32());

        for (int i = 0; i <= 20; i++)
        {
            string name = new string((char)('a' + i % 26), i) + i;
            Assert.Equal(i, root.GetProperty(name).GetInt32());
            Assert.Equal(i, root.GetProperty(name.AsSpan()).GetInt32());
            Assert.Equal(i, root.GetProperty(Encoding.UTF8.GetBytes(name)).GetInt32());
            Assert.True(root.TryGetProperty(name, out var value));
            Assert.Equal(i, value.GetInt32());
            Assert.True(root.TryGetProperty(Encoding.UTF8.GetBytes(name), out value));
            Assert.Equal(i, value.GetInt32());
        }
        Assert.False(root.TryGetProperty("missing", out _));
        Assert.False(root.TryGetProperty("missing"u8, out _));
        Assert.False(root.TryGetProperty("".AsSpan(), out _));
        Assert.False(root.TryGetProperty(ReadOnlySpan<byte>.Empty, out _));
    }

    /// <summary>Verifies escaped document names match decoded queries in both directions.</summary>
    /// <param name="utf8">Whether the document is parsed from UTF-8 bytes.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EscapedNameLookups(bool utf8)
    {
        const string json = """{"plain":0,"esc\u0061ped":1,"plain":2,"tab\tname":3,"\u65e5\u672c\u8a9e":4,"\ud83d\ude00":5,"esc\u0061ped":6}""";
        using var document = Parse(json, utf8);
        var root = document.RootElement;
        Assert.Equal(2, root.GetProperty("plain").GetInt32());
        Assert.Equal(2, root.GetProperty("plain"u8).GetInt32());
        Assert.Equal(6, root.GetProperty("escaped").GetInt32());
        Assert.Equal(6, root.GetProperty("escaped"u8).GetInt32());
        Assert.Equal(3, root.GetProperty("tab\tname").GetInt32());
        Assert.Equal(3, root.GetProperty("tab\tname"u8).GetInt32());
        Assert.Equal(4, root.GetProperty("\u65e5\u672c\u8a9e").GetInt32());
        Assert.Equal(4, root.GetProperty("\u65e5\u672c\u8a9e"u8).GetInt32());
        Assert.Equal(5, root.GetProperty("\U0001F600").GetInt32());
        Assert.Equal(5, root.GetProperty("\U0001F600"u8).GetInt32());
        Assert.False(root.TryGetProperty("esc", out _));
        Assert.False(root.TryGetProperty("plai"u8, out _));
        Assert.False(root.TryGetProperty("t", out _));
    }

    /// <summary>Exercises lazy lookup tables for flat and nested wide objects with duplicates and escapes.</summary>
    /// <param name="utf8">Whether the document is parsed from UTF-8 bytes.</param>
    /// <param name="nested">Whether values are containers instead of scalars.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void WideObjectTableLookups(bool utf8, bool nested)
    {
        var builder = new StringBuilder("{");
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        for (int i = 0; i < 80; i++)
        {
            string name = i % 7 == 0 ? $"escaped{i}" : $"key_{i}_" + new string('x', i % 11);
            names.Add(name);
            if (builder.Length > 1)
                builder.Append(',');
            if (i % 7 == 0)
                builder.Append("\"esc\\u0061ped").Append(i).Append("\":");
            else
                builder.Append(JsonSerializer.Serialize(name)).Append(':');
            if (nested)
                builder.Append(i % 3 == 0 ? $"{{\"v\":{i}}}" : $"[{i}]");
            else
                builder.Append(i);
            expected[name] = i;
        }
        builder.Append(",\"key_0_\":123}");
        names.Add("key_0_");
        expected["key_0_"] = 123;
        string json = builder.ToString();
        using var document = Parse(json, utf8);
        var root = document.RootElement;

        // Repeated mixed hits and misses force fingerprint accumulation and table publication.
        for (int pass = 0; pass < 4; pass++)
        {
            for (int i = names.Count - 1; i >= 0; i--)
            {
                string name = names[i];
                var value = root.GetProperty(name);
                int want = expected[name];
                if (nested && name != "key_0_")
                {
                    if (want % 3 == 0)
                        Assert.Equal(want, value.GetProperty("v").GetInt32());
                    else
                        Assert.Equal(want, value[0].GetInt32());
                }
                else
                    Assert.Equal(want, value.GetInt32());
                Assert.Equal(value.GetRawText(), root.GetProperty(Encoding.UTF8.GetBytes(name)).GetRawText());
            }
            Assert.False(root.TryGetProperty("absent", out _));
            Assert.False(root.TryGetProperty("escaped99"u8, out _));
        }
        Assert.Equal(123, root.GetProperty("key_0_").GetInt32());
    }

    /// <summary>Checks exact and overlapping words at every byte alignment before and after table publication.</summary>
    [Fact]
    public void UnalignedNameAndValueWindows()
    {
        string[] names = Enumerable.Range(0, 48).Select(i => $"{i:D2}" + new string('x', 6 + i % 19)).ToArray();
        string json = "{" + string.Join(",", names.Select(name => $"\"{name}\":\"{name}\"")) + "}";
        for (int offset = 0; offset < 8; offset++)
        {
            byte[] input = Encoding.UTF8.GetBytes(new string(' ', offset) + json);
            using var doc = LuminJsonDocument.ParseBorrowed(input.AsMemory(offset));
            var root = doc.RootElement;
            foreach (string name in names)
            {
                byte[] query = Encoding.UTF8.GetBytes(new string(' ', offset) + name);
                var key = query.AsSpan(offset);
                var value = root.GetProperty(key);
                Assert.True(value.ValueEquals(key));
                key[key.Length / 2] = (byte)'!';
                Assert.False(value.ValueEquals(key));
                Assert.False(root.TryGetProperty(key, out _));
            }
        }
    }

    /// <summary>Verifies that four-byte names retain their content when mapped to a bucket.</summary>
    /// <param name="utf8">Selects four UTF-8 bytes or two UTF-16 code units per key.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FourByteKeysUseMultipleBuckets(bool utf8)
    {
        string[] names = Enumerable.Range(0, 100).Select(i => i.ToString(utf8 ? "D4" : "D2")).ToArray();
        string properties = string.Join(",", names.Select((name, i) => $"\"{name}\":{i}"));
        using var doc = Parse("{" + properties + ",\"\\u0030" + names[0].Substring(1) + "\":100}", utf8);
        var root = doc.RootElement;
        for (int i = 0; i < 8; i++)
            Assert.False(root.TryGetProperty("missing", out _));

        // Check distribution without relying on timing, a seed or a particular bucket number.
        var field = typeof(LuminJsonDocument).GetField("_firstTable", BindingFlags.Instance | BindingFlags.NonPublic);
        var table = Assert.IsType<int[]>(field!.GetValue(doc));
        int occupied = 0;
        for (int i = 1; i <= root.GetPropertyCount(); i++)
            if (table[i] != 0)
                occupied++;
        Assert.True(occupied > 1);
        for (int i = 0; i < names.Length; i++)
        {
            int expected = i == 0 ? 100 : i;
            Assert.Equal(expected, root.GetProperty(names[i]).GetInt32());
            Assert.Equal(expected, root.GetProperty(Encoding.UTF8.GetBytes(names[i])).GetInt32());
        }
    }

    /// <summary>Checks duplicate semantics when a table build follows earlier duplicate matches.</summary>
    [Fact]
    public void WideDuplicateLastMatch()
    {
        var builder = new StringBuilder("{");
        for (int i = 0; i < 40; i++)
            builder.Append($"\"pad{i}\":{i},");
        builder.Append("\"dup\":1,\"\\u0064up\":2,\"dup\":3}");
        using var document = LuminJsonDocument.Parse(builder.ToString());
        var root = document.RootElement;
        for (int pass = 0; pass < 8; pass++)
        {
            Assert.False(root.TryGetProperty("no", out _));
            Assert.Equal(3, root.GetProperty("dup").GetInt32());
            Assert.Equal(3, root.GetProperty("dup"u8).GetInt32());
        }
    }

    /// <summary>Verifies string comparisons across plain/escaped tokens and both input encodings.</summary>
    /// <param name="utf8">Whether the document is parsed from UTF-8 bytes.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StringComparisonMatrix(bool utf8)
    {
        var builder = new StringBuilder("[");
        for (int i = 0; i <= 20; i++)
        {
            if (i != 0)
                builder.Append(',');
            string text = new string((char)('a' + i % 26), i);
            builder.Append(JsonSerializer.Serialize(text));
        }
        builder.Append(",\"\\\\\\\"tab\\t\\u65e5\\ud83d\\ude00\"]");
        string json = builder.ToString();
        using var document = Parse(json, utf8);
        var root = document.RootElement;
        for (int i = 0; i <= 20; i++)
        {
            string text = new string((char)('a' + i % 26), i);
            Assert.True(root[i].ValueEquals(text));
            Assert.True(root[i].ValueEquals(Encoding.UTF8.GetBytes(text)));
            Assert.False(root[i].ValueEquals(text + "x"));
            Assert.False(root[i].ValueEquals(Encoding.UTF8.GetBytes(text + "x")));
        }
        Assert.True(root[21].ValueEquals("\\\"tab\t\u65e5\U0001F600"));
        Assert.True(root[21].ValueEquals(Encoding.UTF8.GetBytes("\\\"tab\t\u65e5\U0001F600")));
    }

    /// <summary>Checks that editable trees remain independent and use the same duplicate rules.</summary>
    [Fact]
    public void EditableTreeSnapshotAndLookup()
    {
        byte[] input = Encoding.UTF8.GetBytes("{\"a\":1,\"a\":2,\"items\":[{\"id\":3},{\"id\":4}]}");
        var tree = LuminJsonNode.Parse(input);
        input.AsSpan().Clear();
        Assert.Equal(2, tree["a"].GetInt32());
        tree["items"][1]["id"] = 17;
        tree["a"] = 9;
        var buffer = new ArrayBufferWriter<byte>();
        tree.WriteTo(buffer);
        Assert.Equal("""{"a":1,"a":9,"items":[{"id":3},{"id":17}]}""", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>Parses one test document in the selected storage mode.</summary>
    /// <param name="json">The complete JSON value.</param>
    /// <param name="utf8">Whether to use borrowed UTF-8 bytes.</param>
    /// <returns>The parsed document.</returns>
    private static LuminJsonDocument Parse(string json, bool utf8) => utf8
        ? LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(json))
        : LuminJsonDocument.Parse(json);
}
