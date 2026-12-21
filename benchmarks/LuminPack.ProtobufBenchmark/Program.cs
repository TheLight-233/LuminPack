using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Google.Protobuf;

namespace LuminPack.ProtobufBenchmark;

/// <summary>Runs paired workload samples in one process, rotating the first writer or reader each round.</summary>
internal static class Program
{
    private static int consumed;

    /// <summary>Validates all fixtures, then emits sample durations and allocations as CSV.</summary>
    /// <param name="args">Use --verify, or pass a round count and optionally an earlier build directory.</param>
    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int rounds = args is ["--verify"] ? 0 : args.Length == 0 ? 21 : int.Parse(args[0]);
        if (rounds < 0 || args.Length > 2) throw new ArgumentException("Expected --verify or [rounds [baseline-directory]].");
        using var workloads = new Workloads();
        Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}, " +
            $"server GC {System.Runtime.GCSettings.IsServerGC}, Google.Protobuf {typeof(IMessage).Assembly.GetName().Version}");
        var previous = new Dictionary<string, Func<int>>();
        using var baseline = args.Length == 2 ? LoadBaseline(args[1], previous) : null;
        Console.WriteLine("Workload,Operation,Serializer,Bytes,Round,Nanoseconds,AllocatedBytes");
        foreach (var operation in workloads.Operations)
        {
            var calls = operation.Calls;
            if (baseline != null) calls = [.. calls, previous[operation.Name + operation.Kind]];
            int[] bytes = [operation.NativeBytes, operation.WireBytes, operation.ReferenceBytes, operation.WireBytes];
            string[] names = ["Native", "Wire", "Google", "Previous"];
            if (rounds == 0)
            {
                foreach (var call in calls) call();
                Console.Error.WriteLine($"Verified {operation.Name} {operation.Kind} ({string.Join('/', bytes.Take(calls.Length))} bytes)");
                continue;
            }

            var counts = Enumerable.Repeat(8, calls.Length).ToArray();
            // Warm every delegate before calibrating the batch sizes.
            foreach (var call in calls) Measure(call, 64);
            long start = Stopwatch.GetTimestamp();
            do
            {
                for (int i = 0; i < calls.Length; i++)
                {
                    double ns = Measure(calls[i], counts[i]).Elapsed;
                    counts[i] = (int)Math.Clamp(2_000_000 / ns, 1, 500_000);
                }
            } while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 600);

            for (int round = 0; round < rounds; round++)
            {
                for (int index = 0; index < calls.Length; index++)
                {
                    int i = (index + round) % calls.Length;
                    var sample = Measure(calls[i], counts[i]);
                    Console.WriteLine($"{operation.Name},{operation.Kind},{names[i]},{bytes[i]},{round},{sample.Elapsed:F3},{sample.Allocated:F3}");
                }
            }
        }
    }

    /// <summary>Measures a batch without allocating the timer or formatting output inside it.</summary>
    /// <param name="call">One verified operation.</param>
    /// <param name="count">The batch size calibrated during warmup.</param>
    /// <returns>Nanoseconds and allocated bytes per operation.</returns>
    private static (double Elapsed, double Allocated) Measure(Func<int> call, int count)
    {
        int sum = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) sum = unchecked(sum + call());
        double elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Volatile.Write(ref consumed, sum);
        return (elapsed / count, (double)allocated / count);
    }

    /// <summary>Loads an earlier Release build with its own Core and generated code in the same process.</summary>
    /// <param name="directory">The earlier build directory.</param>
    /// <param name="operations">The delegate table populated by that build.</param>
    /// <returns>The owner of the earlier build's buffers.</returns>
    private static IDisposable LoadBaseline(string directory, Dictionary<string, Func<int>> operations)
    {
        var loader = new AssemblyLoadContext("Previous");
        string root = Path.GetFullPath(directory);
        // Isolate Nino's static subtype registry along with both generated model assemblies.
        loader.LoadFromAssemblyPath(Path.Combine(root, "Nino.Core.dll"));
        loader.LoadFromAssemblyPath(Path.Combine(root, "Nino.dll"));
        loader.LoadFromAssemblyPath(Path.Combine(root, "LuminPack.Core.dll"));
        loader.LoadFromAssemblyPath(Path.Combine(root, "LuminPack.NinoBenchmark.dll"));
        var assembly = loader.LoadFromAssemblyPath(Path.Combine(root, "LuminPack.ProtobufBenchmark.dll"));
        var factory = assembly.GetType(typeof(Program).FullName!)!.GetMethod(nameof(Baseline), BindingFlags.Static | BindingFlags.NonPublic)!;
        return factory.CreateDelegate<Func<Dictionary<string, Func<int>>, IDisposable>>()(operations);
    }

    /// <summary>Exports concrete delegates without sharing serializer types between load contexts.</summary>
    /// <param name="operations">One wire operation per workload and destination mode.</param>
    /// <returns>The owner of the exported delegates.</returns>
    private static IDisposable Baseline(Dictionary<string, Func<int>> operations)
    {
        var fixture = new Workloads();
        foreach (var operation in fixture.Operations)
            operations.Add(operation.Name + operation.Kind, operation.Calls[1]);
        return fixture;
    }
}
