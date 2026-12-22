extern alias SaveBenchmark;

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using JsonPerformanceProbe;
using SaveBenchmark::LuminPackBenchmark;
using LuminPack.Utility;
using static JsonPerformanceProbe.Codecs;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0 || args.Length % 2 == 0)
{
    Console.Error.WriteLine("Usage: <yybench executable> [--samples 15] [--warmup-ms 1000] [--cpu 0] [--data directory] [--cases comma-separated-names]");
    return 1;
}

string worker = Path.GetFullPath(args[0]);
int samples = 15;
int warmupMs = 1000;
string? dataDirectory = null;
int? cpu = null;
HashSet<string>? selected = null;
for (int i = 1; i < args.Length; i += 2)
{
    string value = args[i + 1];
    switch (args[i])
    {
        case "--samples": samples = int.Parse(value); break;
        case "--warmup-ms": warmupMs = int.Parse(value); break;
        case "--cpu": cpu = int.Parse(value); break;
        case "--data": dataDirectory = value; break;
        case "--cases": selected = value.Split(',', StringSplitOptions.TrimEntries).ToHashSet(); break;
        default: throw new ArgumentException($"Unknown option {args[i]}");
    }
}
if (samples is < 0 or > 1000)
    throw new ArgumentOutOfRangeException(nameof(samples));
if (warmupMs < 0)
    throw new ArgumentOutOfRangeException(nameof(warmupMs));
string tiered = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ??
    Environment.GetEnvironmentVariable("COMPlus_TieredCompilation") ?? "runtime default";
using var current = Process.GetCurrentProcess();
Pin(current);
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}, strict UTF-8, yyjson 0.13.0, samples={samples}, cpu={cpu?.ToString() ?? "any"}");
Console.WriteLine($"TieredCompilation={tiered}, warmup per operation >= {warmupMs} ms");
Console.WriteLine("Case              Operation      LP ns    C ns      LP/C median [p25,p75]      LP B/op   C requested B/op");

var random = new Random(923);
int AnyInt() => random.Next(int.MinValue, int.MaxValue);
T[] Values<T>(Func<int, T> make, int size = 2048)
{
    random = new Random(923);
    return Enumerable.Range(0, size).Select(make).ToArray();
}
static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
Run("save", Save, CharacterSaveData.Create());
Run("small", Integers, Values(_ => random.Next(1000)));
Run("int", Integers, Values(_ => AnyInt()));
Run("long", Longs, Values(_ => random.NextInt64(long.MinValue, long.MaxValue)));
Run("lints", ListOfInt, Values(_ => random.Next(-5000, 5000)).ToList());
Run("bool", Booleans, Values(_ => random.Next(2) == 1));
Run("dec", Doubles, Values(_ => random.Next(-50000, 50000) / 100.0));
Run("dbl", Doubles, Values(_ => random.NextDouble() * 1e7 - 1e6));
Run("exp", Doubles, Values(_ => Math.ScaleB(random.NextDouble(), random.Next(-950, 950))));
Run("flt", Singles, Values(_ => random.NextSingle() * 100 - 50));
Run("ldbl", ListOfDouble, Values(_ => random.NextDouble() * 1e7 - 1e6).ToList());
string[] shortText = Values(i => $"Test{i}_value", 512);
Run("str", Strings, shortText);
Run("lstr", ListOfString, shortText.ToList());
Run("ascii", Strings, Values(i => Repeat("abcdef ghij ", 8) + i, 256));
Run("latin", Strings, Values(i => Repeat("La br\u00e8ve enqu\u00eate \u00e9tait d\u00e9j\u00e0 pr\u00e8s de la c\u00f4te.", 3) + i, 256));
Run("cjk", Strings, Values(i => Repeat("\u6d4b\u8bd5\u6587\u672c\u4e2d\u6587\u5e8f\u5217\u5316", 5) + i, 256));
Run("emoji", Strings, Values(i => Repeat("\u6d4b\u8bd5\u6587\u672c\U0001f389Hello\u2728", 4) + i, 256));
Run("esc", Strings, Values(i => Repeat("a\\path\\subdir\\file\t\n", 4) + i, 256));
Run("dense", Strings, Values(i => Repeat("\n\t\\\"", 18) + i, 256));
Run("blob", Text, Repeat("a long sequence of plain ascii text with no special chars ", 600));
Run("escaped", Text, Repeat("a\\path\\subdir\\file\t\n", 1024));
Run("map", Map, Values(i => (Key: "Key" + i, Value: random.Next()), 512).ToDictionary());
Run("points", Points, Values(i => new Point { Id = i, X = i, Y = i * 100, Z = -i, R = 10, G = 20, B = 30, A = 255 }, 256));
Run("pwide", Points, Values(_ => new Point
{
    Id = AnyInt(), X = AnyInt(), Y = AnyInt(), Z = AnyInt(), R = AnyInt(), G = AnyInt(), B = AnyInt(), A = AnyInt()
}, 256));
Row[] records = Values(i => new Row
{
    Id = i, Name = "user-" + i, Created = 1788600000 + i, Visible = i % 4 != 0,
    Score = random.Next(1, 100000) * 0.125, Description = "a simple description of #" + i
}, 200);
Run("rows", Rows, records);
Run("lrows", ListOfRow, records.ToList());
if (dataDirectory != null)
{
    Run("canada", Canada);
    Run("citm_catalog", Events);
    Run("poet", Poems);
}
if (selected?.Count > 0)
    throw new ArgumentException($"Unknown or unavailable cases: {string.Join(", ", selected)}");
return 0;

void Pin(Process process)
{
    if (cpu is not int index)
        return;
    if ((uint)index >= Unsafe.SizeOf<IntPtr>() * 8)
        throw new ArgumentOutOfRangeException(nameof(cpu));
    if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        process.ProcessorAffinity = (nint)1 << index;
    else
        throw new PlatformNotSupportedException("CPU affinity requires Windows or Linux.");
}

void Run<T>(string name, Codec<T> codec, T? seed = null) where T : class
{
    if (selected != null && !selected.Remove(name))
        return;

    using var output = new LuminBufferWriter(true);
    byte[] input;
    if (seed == null)
        input = File.ReadAllBytes(Path.Combine(dataDirectory!, name + ".json"));
    else
    {
        codec.Write(seed, output);
        input = output.GetSpan().ToArray();
    }

    T model = null!;
    if (codec.Read(input, ref model) != input.Length || model == null)
        throw new InvalidDataException($"Incomplete LuminPack read of {name}");
    int written = Write();
    using var original = JsonDocument.Parse(input);
    Verify(original.RootElement, output.GetSpan().ToArray(), name + "/LuminPack");

    int Write()
    {
        output.Reset();
        codec.Write(model, output);
        return output.CurrentIndex;
    }

    int Read()
    {
        T target = null!;
        int consumed = codec.Read(input, ref target);
        return target == null ? 0 : consumed;
    }

    string directory = Path.GetFullPath(Path.Combine(".tmp", "yyjson-" + Guid.NewGuid().ToString("N")));
    Directory.CreateDirectory(directory);
    string source = Path.Combine(directory, "input.json");
    string result = Path.Combine(directory, "output.json");
    bool save = typeof(T) == typeof(CharacterSaveData);
    string rebuilt = Path.Combine(directory, "typed.json");
    try
    {
        File.WriteAllBytes(source, input);
        var start = new ProcessStartInfo(worker)
        {
            WorkingDirectory = directory,
            ArgumentList = { "input.json", "output.json" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        if (save)
            start.ArgumentList.Add("typed.json");
        using var child = Process.Start(start) ?? throw new IOException($"Cannot start {worker}");
        try
        {
            Pin(child);
            string Reply() => child.StandardOutput.ReadLine() ??
                throw new IOException($"Native worker stopped during {name}. Check the input, compiler flags and yyjson version.");
            var header = Reply().Split(' ');
            if (header.Length != (save ? 7 : 4) || header[0] != "0.13.0")
                throw new InvalidDataException("Expected the yyjson 0.13.0 worker");
            var nativeOutput = File.ReadAllBytes(result);
            if (nativeOutput.Length != int.Parse(header[2]))
                throw new InvalidDataException("Short native output");
            Verify(original.RootElement, nativeOutput, name + "/yyjson");
            Console.WriteLine($"{name} validated, bytes in={input.Length} LP={written} C={nativeOutput.Length} C pool={header[3]}");

            if (save)
            {
                // The C mapper has rebuilt the document from its owned structs after releasing
                // the input DOM. Also require an exact round trip through the generated reader.
                byte[] typed = File.ReadAllBytes(rebuilt);
                if (typed.Length != int.Parse(header[4]))
                    throw new InvalidDataException("Short typed C output");
                Verify(original.RootElement, typed, name + "/C model");
                T restored = null!;
                if (codec.Read(typed, ref restored) != typed.Length || restored == null)
                    throw new InvalidDataException("Incomplete typed C round trip");
                output.Reset();
                codec.Write(restored, output);
                if (!output.GetSpan().SequenceEqual(input))
                    throw new InvalidDataException("The C model changed the save graph");
                Console.WriteLine($"save typed C validated, bytes out={typed.Length} C arena used={header[5]} reserved={header[6]}");
            }

            double Native(char mode, int count)
            {
                child.StandardInput.WriteLine($"{mode} {count}");
                return double.Parse(Reply());
            }

            if (samples > 0)
            {
                var reads = new List<(string Label, char Mode, long Bytes)>
                {
                    ("read-pool", 'P', 0),
                    ("read-heap", 'R', long.Parse(header[1]))
                };
                var writes = new List<(string Label, char Mode, long Bytes)> { ("write", 'W', 0) };
                if (save)
                {
                    reads.Add(("read-typed", 'T', 0));
                    writes.Add(("write-typed", 'B', 0));
                }
                Measure(name, Read, input.Length, Native, reads);
                Measure(name, Write, written, Native, writes);
            }
        }
        finally
        {
            child.StandardInput.Close();
            child.WaitForExit();
        }
        if (child.ExitCode != 0)
            throw new InvalidDataException($"Native worker exited with code {child.ExitCode}");
    }
    finally
    {
        File.Delete(source);
        File.Delete(result);
        File.Delete(rebuilt);
        Directory.Delete(directory);
    }
}

void Measure(string name, Func<int> action, int expected, Func<char, int, double> native,
    List<(string Label, char Mode, long Bytes)> variants)
{
    // Use the same managed sample for every C comparison of this operation. Rotate the
    // order of all batches so that no implementation always follows an idle interval.
    int width = variants.Count + 1;
    var timings = Enumerable.Range(0, width).Select(_ => new double[samples]).ToArray();
    var counts = Enumerable.Repeat(4, width).ToArray();
    var allocations = new double[samples];

    double Managed(int count, out double allocated)
    {
        long total = 0;
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
            total += action();
        long elapsed = Stopwatch.GetTimestamp() - start;
        allocated = (double)(GC.GetAllocatedBytesForCurrentThread() - startBytes) / count;
        if (total != (long)expected * count)
            throw new InvalidDataException($"Unexpected byte count for {name}");
        return elapsed * 1e9 / Stopwatch.Frequency / count;
    }

    long startWarmup = Stopwatch.GetTimestamp();
    for (int round = 0, sample = 0; sample < samples; round++)
    {
        bool warming = round < 4 || Stopwatch.GetElapsedTime(startWarmup).TotalMilliseconds < warmupMs;
        for (int j = 0; j < width; ++j)
        {
            int i = (round + j) % width;
            double ns = i == 0
                ? Managed(counts[i], out allocations[sample])
                : native(variants[i - 1].Mode, counts[i]);
            if (!(ns > 0 && double.IsFinite(ns)))
                throw new InvalidDataException("Invalid timer result");
            if (warming)
                counts[i] = (int)Math.Clamp(10_000_000 / ns, 2, 100_000);
            else
                timings[i][sample] = ns;
        }
        if (!warming)
            sample++;
    }

    int mid = samples / 2;
    Array.Sort(allocations);
    double median = timings[0].Order().ElementAt(mid);
    for (int i = 0; i < variants.Count; ++i)
    {
        var times = timings[i + 1];
        var ratios = timings[0].Zip(times, (lp, c) => lp / c).Order().ToArray();
        Array.Sort(times);
        var (label, _, requested) = variants[i];
        Console.WriteLine($"{name,-17} {label,-11} {median,8:F0} {times[mid],8:F0} " +
            $"{ratios[mid],9:F3} [{ratios[samples / 4]:F3},{ratios[samples * 3 / 4]:F3}] " +
            $"{allocations[mid],12:F0} {requested,15}");
    }
}

static void Verify(JsonElement expected, byte[] encoded, string label)
{
    using var doc = JsonDocument.Parse(encoded);
    Compare(expected, doc.RootElement);

    void Compare(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
            throw new InvalidDataException($"{label} changed {a.ValueKind} to {b.ValueKind}");
        switch (a.ValueKind)
        {
            case JsonValueKind.Array:
                if (a.GetArrayLength() != b.GetArrayLength())
                    throw new InvalidDataException($"{label} changed an array length");
                var elements = b.EnumerateArray();
                foreach (var item in a.EnumerateArray())
                {
                    elements.MoveNext();
                    Compare(item, elements.Current);
                }
                break;
            case JsonValueKind.Object:
                if (a.EnumerateObject().Count() != b.EnumerateObject().Count())
                    throw new InvalidDataException($"{label} changed the number of properties");
                foreach (var property in a.EnumerateObject())
                    Compare(property.Value, b.GetProperty(property.Name));
                break;
            case JsonValueKind.Number:
                bool equal = a.TryGetInt64(out long integer)
                    ? (b.TryGetInt64(out long other) ? integer == other : JsonElement.DeepEquals(a, b))
                    : BitConverter.DoubleToInt64Bits(a.GetDouble()) == BitConverter.DoubleToInt64Bits(b.GetDouble());
                if (!equal)
                    throw new InvalidDataException($"{label} changed {a.GetRawText()} to {b.GetRawText()}");
                break;
            case JsonValueKind.String:
                if (a.GetString() != b.GetString())
                    throw new InvalidDataException($"{label} changed a string");
                break;
        }
    }
}
