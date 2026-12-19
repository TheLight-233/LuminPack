extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

if (typeof(Compilation).Assembly.GetName().Version != new Version(3, 8, 0, 0))
    throw new InvalidOperationException("The classic generator must run on the actual Roslyn 3.8 compiler.");

NextCompatibilityRegression.Run();

var references = CompatibilityCompilationReferences.Create();
var parse = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "LUMINPACK_IL_REWRITE" });
const string source = """
    using LuminPack;
    using LuminPack.Attribute;
    using Marker = LuminPack.Attribute.LuminPackableAttribute;

    [Marker, LuminPackOption(IncludeDerivedTypes = true)]
    public partial class Base { public int Id; }

    public class Leaf : Base { public System.Collections.Generic.List<int> Values; }
    public static class Entry
    {
        public static byte[] Save(Leaf value) => LuminPackSerializer.Serialize(value);
    }
    """;
var tree = CSharpSyntaxTree.ParseText(source, parse, "Source.cs");
var part = CSharpSyntaxTree.ParseText("public partial class Base { public int Number; }", parse, "Part.cs");
var input = CSharpCompilation.Create("Assembly-CSharp", new[] { tree, part }, references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { new ModelBasedGenerator() }, parseOptions: parse);
driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
if (driver.GetRunResult().Results.Single().Exception is { } failure)
    throw new InvalidOperationException("Classic discovery failed.", failure);
var errors = diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
if (errors.Length != 0)
    throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
var files = driver.GetRunResult().Results.Single().GeneratedSources;
if (!files.Any(f => f.HintName.EndsWith(".Leaf.g.cs", StringComparison.Ordinal)) ||
    files.Any(f => f.HintName.Contains("LuminPackJsonGenerator") && f.HintName.EndsWith(".Leaf.g.cs", StringComparison.Ordinal)))
    throw new InvalidOperationException("Classic discovery lost a derived payload or retained an unused JSON operation.");

var invalid = CSharpSyntaxTree.ParseText("""
    using LuminPack.Attribute;
    public class Invalid { [LuminPackOption(TrackReferences = true)] public int Number; }
    """, parse, "Invalid.cs");
driver = driver.RunGeneratorsAndUpdateCompilation(input.ReplaceSyntaxTree(tree, invalid), out _, out diagnostics);
if (!diagnostics.Any(d => d.Location.SourceTree == invalid && d.GetMessage().Contains("TrackReferences")) ||
    driver.GetRunResult().Results.Single().GeneratedSources.Any(f => f.HintName.EndsWith(".Leaf.g.cs", StringComparison.Ordinal)))
    throw new InvalidOperationException("Classic generation lost a diagnostic or retained stale source.");
Console.WriteLine("Roslyn 3.8 discovery, operation selection and diagnostics passed.");
