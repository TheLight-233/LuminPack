namespace LuminPackUnitTest;

/// <summary>Provides the apphost entry point for focused test areas.</summary>
internal static class AreaProgram
{
    /// <summary>Executes the requested allocation check.</summary>
    /// <param name="args">The worker command.</param>
    /// <returns>Zero for a completed check.</returns>
    private static int Main(string[] args) => JsonDomTest.RunAllocationWorker(args) ? 0 : 1;
}
