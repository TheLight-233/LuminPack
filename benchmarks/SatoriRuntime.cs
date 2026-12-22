global using LuminPack.Benchmarks;
using System.Reflection;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Toolchains;
using BenchmarkDotNet.Toolchains.CsProj;
using BenchmarkDotNet.Toolchains.DotNetCli;

namespace LuminPack.Benchmarks;

/// <summary>Runs BenchmarkDotNet measurements against the prepared Satori runtime.</summary>
internal static class SatoriRuntime
{
    // BenchmarkDotNet groups compatible builds by toolchain identity. Use one per host process.
    private static readonly IToolchain SharedToolchain = new Toolchain("Satori", new ProjectPathCsProjGenerator(),
        new DotNetCliBuilder("net10.0"), new Executor());

    /// <summary>Directs the child apphost to the private runtime while the SDK continues to build the harness.</summary>
    /// <param name="job">The runtime-independent benchmark settings.</param>
    /// <returns>A job that requires Satori in its measured process.</returns>
    internal static Job Apply(Job job)
    {
        string? root = typeof(SatoriRuntime).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "LuminPack.SatoriRuntime")?.Value;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(Path.Combine(root, "host", "fxr")) ||
            !Directory.Exists(Path.Combine(root, "shared", "Microsoft.NETCore.App")))
            throw new InvalidOperationException("Build the benchmark with the .NET 11 SDK and LuminPackUseSatori=true before timing.");
        // Pin the harness target even if the SDK host rolled forward to .NET 11.
        return job.WithRuntime(CoreRuntime.Core10_0)
            .WithToolchain(SharedToolchain)
            .WithEnvironmentVariable("LUMINPACK_BENCHMARK_SATORI", "1")
            .WithEnvironmentVariable("DOTNET_ROOT", root)
            .WithEnvironmentVariable("DOTNET_ROOT_X64", root)
            .WithEnvironmentVariable("DOTNET_ROOT_ARM64", root)
            .WithEnvironmentVariable("DOTNET_ROOT(x64)", root)
            .WithEnvironmentVariable("DOTNET_ROOT(arm64)", root)
            .WithEnvironmentVariable("DOTNET_ROLL_FORWARD", "Major");
    }

    /// <summary>Rejects fallback to a stock runtime in a measured process, leaving untimed verification independent.</summary>
    internal static void EnsureSatoriIfRequested()
    {
        if (Environment.GetEnvironmentVariable("LUMINPACK_BENCHMARK_SATORI") == "1" &&
            !(GC.GetConfigurationVariables().TryGetValue("SatoriGC", out object? active) && active is true))
            throw new InvalidOperationException("The measured process did not start with Satori GC.");
    }
}

/// <summary>Builds the generated project from the recorded benchmark project path.</summary>
internal sealed class ProjectPathCsProjGenerator : CsProjGenerator
{
    /// <summary>Targets the benchmark framework while allowing a private runtime at launch.</summary>
    internal ProjectPathCsProjGenerator() : base("net10.0", null!, null!, null!)
    {
    }

    /// <summary>Launches the apphost so the private DOTNET_ROOT applies to the measured process.</summary>
    /// <returns>The platform apphost extension.</returns>
    protected override string GetExecutableExtension() => OperatingSystem.IsWindows() ? ".exe" : string.Empty;

    /// <summary>Uses the project path recorded at build time instead of searching the repository.</summary>
    /// <param name="benchmarkTarget">The benchmark target type.</param>
    /// <param name="logger">The logger used when the recorded path is unavailable.</param>
    /// <returns>The benchmark project file.</returns>
    protected override FileInfo GetProjectFilePath(Type benchmarkTarget, ILogger logger)
    {
        string? path = benchmarkTarget.Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "LuminPack.ProjectPath")?.Value;
        return !string.IsNullOrEmpty(path) && File.Exists(path)
            ? new FileInfo(path)
            : base.GetProjectFilePath(benchmarkTarget, logger);
    }
}
