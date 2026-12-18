using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using JsonPerformanceProbe;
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
    if ((uint)index >= IntPtr.Size * 8)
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
    try
    {
        File.WriteAllBytes(source, input);
        using var child = Process.Start(new ProcessStartInfo(worker)
        {
            WorkingDirectory = directory,
            ArgumentList = { "input.json", "output.json" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        }) ?? throw new IOException($"Cannot start {worker}");
        try
        {
            Pin(child);
            string Reply() => child.StandardOutput.ReadLine() ??
                throw new IOException($"Native worker stopped during {name}. Check the input, compiler flags and yyjson version.");
            var header = Reply().Split(' ');
            if (header.Length != 4 || header[0] != "0.13.0")
                throw new InvalidDataException("Expected the yyjson 0.13.0 worker");
            var nativeOutput = File.ReadAllBytes(result);
            if (nativeOutput.Length != int.Parse(header[2]))
                throw new InvalidDataException("Short native output");
            Verify(original.RootElement, nativeOutput, name + "/yyjson");
            Console.WriteLine($"{name} validated, bytes in={input.Length} LP={written} C={nativeOutput.Length} C pool={header[3]}");

            double Native(char mode, int count)
            {
                child.StandardInput.WriteLine($"{mode} {count}");
                return double.Parse(Reply());
            }

            if (samples > 0)
            {
                Measure(name, "read-pool", Read, input.Length, n => Native('P', n), 0);
                Measure(name, "read-heap", Read, input.Length, n => Native('R', n), long.Parse(header[1]));
                Measure(name, "write", Write, written, n => Native('W', n), 0);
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
        Directory.Delete(directory);
    }
}

void Measure(string name, string operation, Func<int> action, int expected, Func<int, double> native, long requested)
{
    var managedTimes = new double[samples];
    var nativeTimes = new double[samples];
    var allocations = new double[samples];
    var ratios = new double[samples];
    int left = 4, right = 4;

    (double Time, double Allocated) Managed(int count)
    {
        long total = 0;
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
            total += action();
        long elapsed = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        if (total != (long)expected * count)
            throw new InvalidDataException($"Unexpected byte count for {operation} of {name}");
        return (elapsed * 1e9 / Stopwatch.Frequency / count, (double)allocated / count);
    }

    // Independently calibrate batches to about 10 ms. Alternate the order
    // within each round and take quantiles of paired ratios.
    static int Batch(double ns) => (int)Math.Clamp(10_000_000 / ns, 2, 100_000);
    long startWarmup = Stopwatch.GetTimestamp();
    for (int round = 0, sample = 0; sample < samples; round++)
    {
        bool warming = round < 4 || Stopwatch.GetElapsedTime(startWarmup).TotalMilliseconds < warmupMs;
        double c = (round & 1) == 0 ? native(right) : 0;
        var lp = Managed(left);
        if ((round & 1) != 0)
            c = native(right);
        if (!(lp.Time > 0 && c > 0 && double.IsFinite(c)))
            throw new InvalidDataException("Invalid timer result");
        if (warming)
        {
            left = Batch(lp.Time);
            right = Batch(c);
            continue;
        }

        managedTimes[sample] = lp.Time;
        nativeTimes[sample] = c;
        allocations[sample] = lp.Allocated;
        ratios[sample++] = lp.Time / c;
    }

    Array.Sort(managedTimes);
    Array.Sort(nativeTimes);
    Array.Sort(allocations);
    Array.Sort(ratios);
    int mid = samples / 2;
    Console.WriteLine($"{name,-17} {operation,-10} {managedTimes[mid],9:F0} {nativeTimes[mid],8:F0} " +
        $"{ratios[mid],9:F3} [{ratios[samples / 4]:F3},{ratios[samples * 3 / 4]:F3}] " +
        $"{allocations[mid],12:F0} {requested,15}");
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
                    ? b.TryGetInt64(out long other) && integer == other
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
