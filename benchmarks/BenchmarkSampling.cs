using BenchmarkDotNet.Jobs;
using Perfolizer.Horology;
using Perfolizer.Mathematics.OutlierDetection;

namespace LuminPack.Benchmarks;

/// <summary>Shares a shorter sampling window between the main, DOM and Nino CI jobs.</summary>
internal static class BenchmarkSampling
{
    /// <summary>Retains the suite's original local settings unless the workflow requests the shorter profile.</summary>
    /// <param name="job">A job with its own runtime, launch count and full sampling settings.</param>
    /// <returns>The same runtime job with the requested sampling settings.</returns>
    internal static Job Apply(Job job) => Environment.GetEnvironmentVariable("LUMINPACK_BENCHMARK_PROFILE") switch
    {
        null or "" or "full" => job,
        "ci" => job.WithMinWarmupCount(8).WithMaxWarmupCount(30).WithIterationCount(15)
            .WithIterationTime(TimeInterval.FromMilliseconds(250))
            .WithMinIterationTime(TimeInterval.FromMilliseconds(125))
            .WithOutlierMode(OutlierMode.DontRemove),
        _ => throw new ArgumentException("LUMINPACK_BENCHMARK_PROFILE must be ci or full."),
    };
}
