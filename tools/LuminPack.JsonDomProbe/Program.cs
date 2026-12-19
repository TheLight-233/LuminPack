using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LuminPack;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int samples = 15;
int milliseconds = 100;
HashSet<string>? selected = null;
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 == args.Length)
        throw new ArgumentException("Expected --samples N, --ms N or --cases small,rows,ints,decimals,wide,escaped.");
    string value = args[i + 1];
    switch (args[i])
    {
        case "--samples": samples = int.Parse(value); break;
        case "--ms": milliseconds = int.Parse(value); break;
        case "--cases": selected = value.Split(',', StringSplitOptions.TrimEntries).ToHashSet(); break;
        default: throw new ArgumentException($"Unknown option {args[i]}");
    }
}
if (milliseconds is < 1 or > 60_000 || samples is < 3 or > 1001 || samples % 2 == 0)
    throw new ArgumentException("Use an odd sample count from 3 through 1001 and a sample duration from 1 through 60000 ms.");

const int depth = 1024;
var options = new JsonDocumentOptions { MaxDepth = depth };
const string small = """{"id":1,"age":41,"name":"Lumin","items":[{"id":3,"tag":"one"},{"id":4,"tag":"two"}],"active":true,"foo":null,"price":1.25}""";
const string escaped = """{"title":"\u65e5\u672c\u8a9e\ud83d\ude00","quoted":"\u0041\uD83D\uDE42\n\"\\\b","escaped\u0020name":"\t"}""";
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}, max depth {depth}, {samples} pairs of {milliseconds} ms per operation");
Console.WriteLine($"TieredCompilation={Setting("TieredCompilation")}, ReadyToRun={Setting("ReadyToRun")}, EnableHWIntrinsic={Setting("EnableHWIntrinsic")}");
Console.WriteLine("Case       Operation            LP ns         STJ ns     LP/STJ median [p25,p75]      LP B/op    STJ B/op");
Run("small", small);
Run("rows", "[" + string.Join(',', Enumerable.Repeat(small, 512)) + "]");
Run("ints", "[" + string.Join(',', Enumerable.Range(0, 10000)) + "]");
Run("decimals", "[" + string.Join(',', Enumerable.Range(0, 10000).Select(i => $"{i}.1534e-2")) + "]");
Run("wide", "{" + string.Join(',', Enumerable.Range(0, 512).Select(i => $"\"value{i}\":{i}")) + "}");
Run("escaped", "[" + string.Join(',', Enumerable.Repeat(escaped.Replace(@"\u65e5\u672c\u8a9e", "\u65e5\u672c\u8a9e"), 512)) + "]");
if (selected is { Count: > 0 })
    throw new ArgumentException($"Unknown cases {string.Join(", ", selected)}");

static string Setting(string name) => Environment.GetEnvironmentVariable("DOTNET_" + name)
    ?? Environment.GetEnvironmentVariable("COMPlus_" + name) ?? "default";

void Run(string name, string json)
{
    if (selected != null && !selected.Remove(name))
        return;
    ReadOnlyMemory<byte> bytes = Encoding.UTF8.GetBytes(json);
    using var lp = LuminJsonDocument.ParseBorrowed(bytes, depth);
    using var stj = JsonDocument.Parse(bytes, options);
    if (!lp.RootElement.GetRawUtf8().SequenceEqual(bytes.Span) || stj.RootElement.GetRawText() != json)
        throw new InvalidOperationException($"Raw input mismatch in {name}.");
    Measure("parse UTF-8", () =>
    {
        using var doc = LuminJsonDocument.ParseBorrowed(bytes, depth);
        return (int)doc.RootElement.ValueKind;
    }, () =>
    {
        using var doc = JsonDocument.Parse(bytes, options);
        return (int)doc.RootElement.ValueKind;
    });
    Measure("parse string", () =>
    {
        using var doc = LuminJsonDocument.Parse(json, depth);
        return (int)doc.RootElement.ValueKind;
    }, () =>
    {
        using var doc = JsonDocument.Parse(json, options);
        return (int)doc.RootElement.ValueKind;
    });

    if (name == "small")
    {
        Measure("lookup string", () => (int)lp.RootElement["name"].ValueKind, () => (int)stj.RootElement.GetProperty("name").ValueKind);
        Measure("lookup UTF-8", () => (int)lp.RootElement.GetProperty("name"u8).ValueKind, () => (int)stj.RootElement.GetProperty("name"u8).ValueKind);
    }
    if (name == "wide")
    {
        Measure("parse + lookup", () =>
        {
            using var doc = LuminJsonDocument.ParseBorrowed(bytes, depth);
            return doc.RootElement["value64"].GetInt32();
        }, () =>
        {
            using var doc = JsonDocument.Parse(bytes, options);
            return doc.RootElement.GetProperty("value64").GetInt32();
        });
        Measure("repeat lookup", () => lp.RootElement["value64"].GetInt32(), () => stj.RootElement.GetProperty("value64").GetInt32());
    }
    if (name == "ints")
    {
        Measure("walk int32", () =>
        {
            int sum = 0;
            foreach (var item in lp.RootElement.EnumerateArray())
                sum += item.GetInt32();
            return sum;
        }, () =>
        {
            int sum = 0;
            foreach (var item in stj.RootElement.EnumerateArray())
                sum += item.GetInt32();
            return sum;
        });
    }
    if (name == "decimals")
    {
        Measure("walk double", () =>
        {
            double sum = 0;
            foreach (var item in lp.RootElement.EnumerateArray())
                sum += item.GetDouble();
            return BitConverter.DoubleToInt64Bits(sum);
        }, () =>
        {
            double sum = 0;
            foreach (var item in stj.RootElement.EnumerateArray())
                sum += item.GetDouble();
            return BitConverter.DoubleToInt64Bits(sum);
        });
    }
    if (name is "small" or "rows")
    {
        var left = new ArrayBufferWriter<byte>(bytes.Length + 512);
        var right = new ArrayBufferWriter<byte>(bytes.Length + 512);
        using var writer = new Utf8JsonWriter(right, new JsonWriterOptions { MaxDepth = depth });
        Measure("write UTF-8", () =>
        {
            left.ResetWrittenCount();
            lp.RootElement.WriteTo(left);
            return left.WrittenCount;
        }, () =>
        {
            right.ResetWrittenCount();
            writer.Reset(right);
            stj.RootElement.WriteTo(writer);
            writer.Flush();
            return right.WrittenCount;
        });
        if (!left.WrittenSpan.SequenceEqual(right.WrittenSpan))
            throw new InvalidOperationException($"Writer output mismatch in {name}.");
        string EditLumin()
        {
            var tree = LuminJsonNode.Parse(bytes.Span, depth);
            var target = name == "rows" ? tree[256] : tree;
            target["items"][1]["id"] = 17;
            return tree.ToJsonString();
        }
        string EditSystem()
        {
            var tree = JsonNode.Parse(bytes.Span, documentOptions: options)!;
            var target = name == "rows" ? tree[256]! : tree;
            target["items"]![1]!["id"] = 17;
            return tree.ToJsonString();
        }
        if (EditLumin() != EditSystem())
            throw new InvalidOperationException($"Editing output mismatch in {name}.");
        Measure("parse/edit/text", () => EditLumin().Length, () => EditSystem().Length);
    }

    void Measure(string operation, Func<long> run, Func<long> reference)
    {
        if (run() != reference())
            throw new InvalidOperationException($"Result mismatch in {name} {operation}.");
        var ratios = new double[samples];
        var time = new double[samples];
        var baseline = new double[samples];
        var allocated = new double[samples];
        var other = new double[samples];
        for (int index = -3; index < samples; index++)
        {
            bool reverse = (index & 1) != 0;
            var a = Sample(reverse ? reference : run);
            var b = Sample(reverse ? run : reference);
            if (index < 0)
                continue;
            if (reverse)
                (a, b) = (b, a);
            ratios[index] = a.Nanoseconds / b.Nanoseconds;
            time[index] = a.Nanoseconds;
            baseline[index] = b.Nanoseconds;
            allocated[index] = a.Bytes;
            other[index] = b.Bytes;
        }
        Array.Sort(ratios);
        Array.Sort(time);
        Array.Sort(baseline);
        Array.Sort(allocated);
        Array.Sort(other);
        int m = samples / 2;
        Console.WriteLine($"{name,-10} {operation,-16} {time[m],10:F1} {baseline[m],13:F1}    {ratios[m],6:F3} [{ratios[samples / 4]:F3},{ratios[3 * samples / 4]:F3}]   {allocated[m],10:F1} {other[m],11:F1}");
    }
}

(double Nanoseconds, double Bytes) Sample(Func<long> operation)
{
    long count = 0;
    long checksum = 0;
    long ticks = milliseconds * Stopwatch.Frequency / 1000;
    long bytes = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    do
    {
        for (int i = 0; i < 16; i++)
            checksum = unchecked(checksum + operation());
        count += 16;
    } while (Stopwatch.GetTimestamp() - start < ticks);
    long elapsed = Stopwatch.GetTimestamp() - start;
    bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
    GC.KeepAlive(checksum);
    return (elapsed * 1e9 / Stopwatch.Frequency / count, (double)bytes / count);
}
