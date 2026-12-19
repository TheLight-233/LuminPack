#if LUMINPACK_ROSLYN_38
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using LuminPack.SourceGenerator.Next.Analysis;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LuminPack.SourceGenerator.Next.Pipeline;

internal static partial class NextPipeline
{
    /// <summary>Collects one compilation's inputs for hosts without incremental providers.</summary>
    /// <param name="context">The classic generator execution.</param>
    internal static void Execute(GeneratorExecutionContext context)
    {
        var token = context.CancellationToken;
        // Roslyn 3.8 has no post-initialization phase. Bind consumer calls against the same
        // declarations we publish, without treating the facade itself as consumer input.
        var fixedTrees = new List<SyntaxTree>();
        PublishFixed((hint, text) =>
        {
            context.AddSource(hint, text);
            fixedTrees.Add(CSharpSyntaxTree.ParseText(text, (CSharpParseOptions)context.ParseOptions, hint, token));
        });
        Compilation compilation = context.Compilation.AddSyntaxTrees(fixedTrees);
        var declarations = ImmutableArray.CreateBuilder<ModeledPayload>();
        var derived = ImmutableArray.CreateBuilder<ModeledPayload>();
        var invocations = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
        var names = ImmutableArray.CreateBuilder<SimpleNameSyntax>();
        var usage = GeneratedOperations.None;
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var diagnostics = new HashSet<DiagnosticInfo>();
        foreach (SyntaxTree tree in context.Compilation.SyntaxTrees)
        {
            SemanticModel? model = null;
            foreach (SyntaxNode node in tree.GetRoot(token).DescendantNodes())
            {
                token.ThrowIfCancellationRequested();
                if (node is TypeDeclarationSyntax type)
                {
                    if (type.AttributeLists.Count != 0)
                        Analyze(type);
                    if (type.BaseList != null && type is ClassDeclarationSyntax or RecordDeclarationSyntax &&
                        AnalyzeDerivedDeclaration(type, model ??= compilation.GetSemanticModel(tree), token) is { } payload)
                        derived.Add(payload);
                }
                else if (node is FieldDeclarationSyntax { AttributeLists.Count: > 0 } field)
                {
                    foreach (var variable in field.Declaration.Variables)
                        Analyze(variable);
                }
                else if (node is PropertyDeclarationSyntax { AttributeLists.Count: > 0 } or IndexerDeclarationSyntax { AttributeLists.Count: > 0 })
                    Analyze(node);
                else if (SerializerCallAnalysis.IsCandidate(node))
                    invocations.Add((InvocationExpressionSyntax)node);
                else if (node is SimpleNameSyntax name)
                {
                    if (name.Identifier.ValueText == "BinaryEquals")
                        names.Add(name);
                    if (OperationUsageAnalysis.IsUsageCandidate(name))
                        usage |= OperationUsageAnalysis.Usage(name, compilation, token);
                }
            }

            void Analyze(SyntaxNode node)
            {
                model ??= compilation.GetSemanticModel(tree);
                if (model.GetDeclaredSymbol(node, token) is not { } symbol || !seen.Add(symbol))
                    return;
                var attributes = symbol.GetAttributes();
                if (symbol is INamedTypeSymbol type && TypeModelFactory.HasDirectPackableMarker(type))
                    declarations.Add(AnalyzeDeclaration(type, compilation, token));
                var options = attributes.Where(a => a.AttributeClass?.ToDisplayString() == OptionAttribute).ToImmutableArray();
                if (!options.IsEmpty)
                    foreach (var diagnostic in InvalidOptionScopes(symbol, options))
                        if (diagnostics.Add(diagnostic))
                            context.ReportDiagnostic(DiagnosticDescriptors.Create(diagnostic, compilation));
            }
        }

        declarations.AddRange(derived);
        declarations.AddRange(ExternalPayloads(compilation, token));
        var declared = declarations.ToImmutable();
        var comparisons = SerializerCallAnalysis.AnalyzeComparisons(compilation, names.ToImmutable(), token);
        PublishComparison(context, ComparisonSource(comparisons));
        var calls = SerializerCallAnalysis.Analyze(compilation, invocations.ToImmutable(), token).AddRange(comparisons);
        PublishElement(context, UsesElement(calls));
        if (ExportContract(context.AnalyzerConfigOptions))
            PublishContract(context, compilation, declared, calls);
        bool report = ReportOutput(context.AnalyzerConfigOptions);
        var request = CreateRequest(declared, calls, new ProjectFacts(compilation), usage, report);
        foreach (var diagnostic in request.Diagnostics)
            context.ReportDiagnostic(DiagnosticDescriptors.Create(diagnostic, compilation));
        foreach (var source in request.Render(new PublicationCache(), token, report))
            context.AddSource(PublicationHint(source.Kind, source.Hint), source.Text);
    }
}
#endif
