using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using LuminPack;
using static LuminPackBenchmark.JsonDomFixtures;

namespace LuminPackBenchmark;

/// <summary>Compares read-only documents and editable trees on the same JSON inputs.</summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory, BenchmarkLogicalGroupRule.ByJob)]
[Config(typeof(BenchmarkConfig)), MemoryDiagnoser, MarkdownExporterAttribute.GitHub]
[MedianColumn, MinColumn, MaxColumn, CategoriesColumn]
public class JsonDomBenchmark
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = Depth };
    private const int MessageCount = 64;
    private readonly string _small = Small;
    private readonly byte[][] _messages = CreateMessages();
    private LuminJsonParser _messagesParser = null!;
    private LuminJsonParser _editParser = null!;
    private readonly byte[] _rows = Encoding.UTF8.GetBytes(Rows);
    private readonly byte[] _wide = Encoding.UTF8.GetBytes(Wide);
    private readonly byte[] _ints = Encoding.UTF8.GetBytes(Integers);
    private readonly byte[] _decimals = Encoding.UTF8.GetBytes(Decimals);
    private readonly byte[] _escaped = Encoding.UTF8.GetBytes(Escaped);
    private readonly ArrayBufferWriter<byte> _left = new(Rows.Length + 512);
    private readonly ArrayBufferWriter<byte> _right = new(Rows.Length + 512);
    private Utf8JsonWriter _writer = null!;
    private Documents _rowsDoc = null!, _wideDoc = null!, _intsDoc = null!, _decimalsDoc = null!, _escapedDoc = null!;

    private sealed class Documents(byte[] bytes) : IDisposable
    {
        internal readonly LuminJsonDocument Lumin = LuminJsonDocument.ParseBorrowed(bytes, Depth);
        internal readonly JsonDocument SystemText = JsonDocument.Parse(bytes, Options);

        /// <summary>Returns both document leases.</summary>
        public void Dispose()
        {
            Lumin.Dispose();
            SystemText.Dispose();
        }
    }

    /// <summary>Varies payloads, token widths and escaping across sequential reads.</summary>
    /// <returns>One batch shared by all three message consumers.</returns>
    private static byte[][] CreateMessages()
    {
        var inputs = new byte[MessageCount][];
        for (int i = 0; i < inputs.Length; i++)
        {
            string age = (i + 20).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string name = (i / 16) switch
            {
                0 => FormattableString.Invariant($"n{i:D4}"),
                1 => FormattableString.Invariant($"\\u{0x2600 + i:X4}"),
                2 => FormattableString.Invariant($"user-{i * i}"),
                _ => FormattableString.Invariant($"n{i:D4}")
            };
            inputs[i] = Encoding.UTF8.GetBytes(Small.Replace("\"age\":41", "\"age\":" + age).Replace("Lumin", name));
        }
        return inputs;
    }

    /// <summary>Validates all pairs and primes the retained documents before measurements.</summary>
    [GlobalSetup]
    public void SetUp()
    {
        SatoriRuntime.EnsureSatoriIfRequested();
        CleanUp();
        _writer = new Utf8JsonWriter(_right, new JsonWriterOptions { MaxDepth = Depth });
        _messagesParser = new LuminJsonParser();
        _editParser = new LuminJsonParser();
        _rowsDoc = new(_rows);
        _wideDoc = new(_wide);
        _intsDoc = new(_ints);
        _decimalsDoc = new(_decimals);
        _escapedDoc = new(_escaped);
        if (LuminPackParseUtf8() != SystemTextJsonParseUtf8() || LuminPackParseString() != SystemTextJsonParseString() ||
            LuminPackParseLookup() != SystemTextJsonParseLookup() || LuminPackLookup() != SystemTextJsonLookup() ||
            LuminPackWalkInt32() != SystemTextJsonWalkInt32() || LuminPackTypedInt32() != LuminPackWalkInt32() ||
            BitConverter.DoubleToInt64Bits(LuminPackTypedDouble()) != BitConverter.DoubleToInt64Bits(LuminPackWalkDouble()) ||
            LuminPackMessages() != SystemTextJsonMessages() || LuminPackReuseMessages() != LuminPackMessages() ||
            BitConverter.DoubleToInt64Bits(LuminPackWalkDouble()) != BitConverter.DoubleToInt64Bits(SystemTextJsonWalkDouble()) ||
            LuminPackCompareEscaped() != 512 || SystemTextJsonCompareEscaped() != 512 ||
            LuminPackWriteUtf8() != SystemTextJsonWriteUtf8() || !_left.WrittenSpan.SequenceEqual(_right.WrittenSpan) ||
            LuminPackEdit() != SystemTextJsonEdit() || LuminPackIndexedEdit() != SystemTextJsonEdit())
            throw new InvalidOperationException("JSON DOM benchmark results differ.");
    }

    /// <summary>Releases the retained writer and document leases between setups.</summary>
    [GlobalCleanup]
    public void CleanUp()
    {
        _messagesParser?.Dispose();
        _editParser?.Dispose();
        _writer?.Dispose();
        _rowsDoc?.Dispose();
        _wideDoc?.Dispose();
        _intsDoc?.Dispose();
        _decimalsDoc?.Dispose();
        _escapedDoc?.Dispose();
    }

    /// <summary>Reads one field from each new, independently disposable UTF-8 document.</summary>
    /// <returns>The sum of all ages in the batch.</returns>
    [Benchmark(OperationsPerInvoke = MessageCount), BenchmarkCategory("Messages")]
    public int LuminPackMessages()
    {
        int sum = 0;
        foreach (var message in _messages)
        {
            using var document = LuminJsonDocument.ParseBorrowed(message, Depth);
            sum += document.RootElement.GetProperty("age"u8).GetInt32();
        }
        return sum;
    }

    /// <summary>Reads the same fields with reusable storage across the batch.</summary>
    /// <returns>The sum of all ages in the batch.</returns>
    [Benchmark(OperationsPerInvoke = MessageCount), BenchmarkCategory("Messages")]
    public int LuminPackReuseMessages()
    {
        int sum = 0;
        foreach (var message in _messages)
            sum += _messagesParser.ParseBorrowed(message, Depth).GetProperty("age"u8).GetInt32();
        return sum;
    }

    /// <summary>Reads the same sequence using the reference document API.</summary>
    /// <returns>The sum of all ages in the batch.</returns>
    [Benchmark(Baseline = true, OperationsPerInvoke = MessageCount), BenchmarkCategory("Messages")]
    public int SystemTextJsonMessages()
    {
        int sum = 0;
        foreach (var message in _messages)
        {
            using var document = JsonDocument.Parse(message, Options);
            sum += document.RootElement.GetProperty("age"u8).GetInt32();
        }
        return sum;
    }

    /// <summary>Parses and disposes the borrowed UTF-8 row array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("ParseUtf8")]
    public int LuminPackParseUtf8()
    {
        using var document = LuminJsonDocument.ParseBorrowed(_rows, Depth);
        return (int)document.RootElement.ValueKind;
    }

    /// <summary>Parses and disposes the borrowed UTF-8 row array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("ParseUtf8")]
    public int SystemTextJsonParseUtf8()
    {
        using var document = JsonDocument.Parse(_rows, Options);
        return (int)document.RootElement.ValueKind;
    }

    /// <summary>Parses and disposes a small JSON string.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("ParseString")]
    public int LuminPackParseString()
    {
        using var document = LuminJsonDocument.Parse(_small, Depth);
        return (int)document.RootElement.ValueKind;
    }

    /// <summary>Parses and disposes a small JSON string.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("ParseString")]
    public int SystemTextJsonParseString()
    {
        using var document = JsonDocument.Parse(_small, Options);
        return (int)document.RootElement.ValueKind;
    }

    /// <summary>Parses a wide object and reads one integer property.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("ParseLookup")]
    public int LuminPackParseLookup()
    {
        using var document = LuminJsonDocument.ParseBorrowed(_wide, Depth);
        return document.RootElement.GetProperty("value64"u8).GetInt32();
    }

    /// <summary>Parses a wide object and reads one integer property.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("ParseLookup")]
    public int SystemTextJsonParseLookup()
    {
        using var document = JsonDocument.Parse(_wide, Options);
        return document.RootElement.GetProperty("value64"u8).GetInt32();
    }

    /// <summary>Reads a property from a retained wide object.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("Lookup")]
    public int LuminPackLookup() => _wideDoc.Lumin.RootElement.GetProperty("value64"u8).GetInt32();

    /// <summary>Reads a property from a retained wide object.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("Lookup")]
    public int SystemTextJsonLookup() => _wideDoc.SystemText.RootElement.GetProperty("value64"u8).GetInt32();

    /// <summary>Reads signed integers directly from retained slots.</summary>
    /// <returns>The sum in input order.</returns>
    [Benchmark, BenchmarkCategory("WalkInt32")]
    public int LuminPackTypedInt32()
    {
        int sum = 0;
        foreach (int item in _intsDoc.Lumin.RootElement.EnumerateInt32Array())
            sum += item;
        return sum;
    }

    /// <summary>Reads double values directly from retained slots.</summary>
    /// <returns>The sum in input order.</returns>
    [Benchmark, BenchmarkCategory("WalkDouble")]
    public double LuminPackTypedDouble()
    {
        double sum = 0;
        foreach (double item in _decimalsDoc.Lumin.RootElement.EnumerateDoubleArray())
            sum += item;
        return sum;
    }

    /// <summary>Sums the numbers in a retained array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("WalkInt32")]
    public int LuminPackWalkInt32()
    {
        int sum = 0;
        foreach (var item in _intsDoc.Lumin.RootElement.EnumerateArray())
            sum += item.GetInt32();
        return sum;
    }

    /// <summary>Sums the numbers in a retained array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("WalkInt32")]
    public int SystemTextJsonWalkInt32()
    {
        int sum = 0;
        foreach (var item in _intsDoc.SystemText.RootElement.EnumerateArray())
            sum += item.GetInt32();
        return sum;
    }

    /// <summary>Sums the numbers in a retained array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("WalkDouble")]
    public double LuminPackWalkDouble()
    {
        double sum = 0;
        foreach (var item in _decimalsDoc.Lumin.RootElement.EnumerateArray())
            sum += item.GetDouble();
        return sum;
    }

    /// <summary>Sums the numbers in a retained array.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("WalkDouble")]
    public double SystemTextJsonWalkDouble()
    {
        double sum = 0;
        foreach (var item in _decimalsDoc.SystemText.RootElement.EnumerateArray())
            sum += item.GetDouble();
        return sum;
    }

    /// <summary>Counts matching escaped strings.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("CompareEscaped")]
    public int LuminPackCompareEscaped()
    {
        int sum = 0;
        foreach (var item in _escapedDoc.Lumin.RootElement.EnumerateArray())
            sum += item.GetProperty("title"u8).ValueEquals("\u65e5\u672c\u8a9e\U0001f600"u8) ? 1 : 0;
        return sum;
    }

    /// <summary>Counts matching escaped strings.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("CompareEscaped")]
    public int SystemTextJsonCompareEscaped()
    {
        int sum = 0;
        foreach (var item in _escapedDoc.SystemText.RootElement.EnumerateArray())
            sum += item.GetProperty("title"u8).ValueEquals("\u65e5\u672c\u8a9e\U0001f600"u8) ? 1 : 0;
        return sum;
    }

    /// <summary>Writes the retained row array to a reusable UTF-8 buffer.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("WriteUtf8")]
    public int LuminPackWriteUtf8()
    {
        _left.ResetWrittenCount();
        _rowsDoc.Lumin.RootElement.WriteTo(_left);
        return _left.WrittenCount;
    }

    /// <summary>Writes the retained row array to a reusable UTF-8 buffer.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("WriteUtf8")]
    public int SystemTextJsonWriteUtf8()
    {
        _right.ResetWrittenCount();
        _writer.Reset(_right);
        _rowsDoc.SystemText.RootElement.WriteTo(_writer);
        _writer.Flush();
        return _right.WrittenCount;
    }

    /// <summary>Parses the same array and replaces a nested value during output.</summary>
    /// <returns>The entire edited JSON string, matching the tree-based operations.</returns>
    [Benchmark, BenchmarkCategory("Edit")]
    public string LuminPackIndexedEdit()
    {
        _left.ResetWrittenCount();
        var root = _editParser.ParseBorrowed(_rows, Depth);
        var target = root[256].GetProperty("items"u8)[1].GetProperty("id"u8);
        root.WriteTo(_left, new LuminJsonEdit(target, 17));
        return Encoding.UTF8.GetString(_left.WrittenSpan);
    }

    /// <summary>Parses a fresh tree, replaces one nested value and renders the result.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark, BenchmarkCategory("Edit")]
    public string LuminPackEdit()
    {
        var tree = LuminJsonNode.Parse(_rows, Depth);
        tree[256]["items"][1]["id"] = 17;
        return tree.ToJsonString();
    }

    /// <summary>Parses a fresh tree, replaces one nested value and renders the result.</summary>
    /// <returns>The result consumed by the benchmark harness.</returns>
    [Benchmark(Baseline = true), BenchmarkCategory("Edit")]
    public string SystemTextJsonEdit()
    {
        var tree = JsonNode.Parse(_rows, documentOptions: Options)!;
        tree[256]!["items"]![1]!["id"] = 17;
        return tree.ToJsonString();
    }
}
