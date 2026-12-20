using System.Diagnostics;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Runs isolated checks using the test assembly's own runtime and architecture.</summary>
internal static class TestWorker
{
    /// <summary>Starts the selected check and reports its diagnostics on failure.</summary>
    /// <param name="argument">The worker command to execute.</param>
    internal static void Run(string argument)
    {
        // The SDK host can be x64 even when VSTest runs a self-contained x86 assembly.
        // Use this assembly's apphost so the worker retains the tested architecture.
        string assemblyPath = typeof(TestWorker).Assembly.Location;
        string appHost = Path.ChangeExtension(assemblyPath, OperatingSystem.IsWindows() ? ".exe" : null);
        Assert.True(File.Exists(appHost), "The isolated test worker apphost is missing: " + appHost);
        var start = new ProcessStartInfo(appHost)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(argument);
        using var worker = Process.Start(start)!;
        var output = worker.StandardOutput.ReadToEndAsync();
        var error = worker.StandardError.ReadToEndAsync();
        // Allow for apphost startup and the worker's independent, bounded synchronization waits.
        bool finished = worker.WaitForExit(120_000);
        if (!finished)
        {
            worker.Kill(entireProcessTree: true);
            worker.WaitForExit();
        }
        string diagnostics = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        Assert.True(finished, "Worker " + argument + " timed out. " + diagnostics);
        Assert.True(worker.ExitCode == 0, "Worker exit code " + worker.ExitCode + ": " + diagnostics);
    }
}
