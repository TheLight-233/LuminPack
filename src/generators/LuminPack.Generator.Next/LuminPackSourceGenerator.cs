using LuminPack.SourceGenerator.Next.Pipeline;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator;

/// <summary>Generates binary, JSON and formatter files from the shared Next pipeline.</summary>
#if LUMINPACK_ROSLYN_38
[Generator]
public sealed class LuminPackSourceGenerator : ISourceGenerator
{
    /// <inheritdoc/>
    public void Initialize(GeneratorInitializationContext context) { }

    /// <inheritdoc/>
    public void Execute(GeneratorExecutionContext context) => NextPipeline.Execute(context);
}
#else
[Generator(LanguageNames.CSharp)]
public sealed class LuminPackSourceGenerator : IIncrementalGenerator
{
    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context) => NextPipeline.Initialize(context);
}
#endif
