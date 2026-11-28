extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that independently closed versioned payloads can share a consuming assembly.</summary>
internal static class SerializerVersionHelperCollisionRegression
{
    private const string JsonName = "JsonVersionCollisionGenericint";
    private const string VersionName = "Version_global_VersionCollision_Generic_int_";

    private const string Models = """
        using LuminPack.Attribute;
        namespace VersionCollision;
        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
        public sealed class Generic<T>
        {
            [LuminPackOldName("LegacyValue")] public T Value = default!;
            public int Sequence;
        }
        [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
        public sealed class Stable { public int Number; }
        """;

    private const string Template = """
        using System;
        using System.Linq;
        using System.Text;
        using LuminPack;
        using LuminPack.Option;
        namespace VersionCollision;
        public static partial class Entry
        {
            public static string[] METHOD()
            {
                var value = new Generic<ARGUMENT> { Value = VALUE, Sequence = 19 };
                byte[] binary = LuminPackSerializer.Serialize(value);
                Generic<ARGUMENT> copy = null!;
                int consumed = LuminPackSerializer.Deserialize(binary.AsSpan(), ref copy);
                if (consumed != binary.Length || copy.Sequence != 19 || !MATCH)
                    throw new InvalidOperationException("Versioned binary round trip or cursor changed.");

                string json = LuminPackSerializer.SerializeJson<Generic<ARGUMENT>, LuminPackUtf8LengthOptions>(value);
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                copy = null!;
                consumed = LuminPackSerializer.DeserializeJson<Generic<ARGUMENT>, LuminPackUtf8LengthOptions>(bytes.AsSpan(), ref copy);
                if (consumed != bytes.Length || copy.Sequence != 19 || !MATCH)
                    throw new InvalidOperationException("Versioned UTF-8 JSON round trip or cursor changed.");

                copy = null!;
                LuminPackSerializer.DeserializeJson(json.Replace("Value", "LegacyValue"), ref copy);
                if (copy.Sequence != 19 || !MATCH)
                    throw new InvalidOperationException("Versioned JSON alias did not select the closed payload.");
                return new[] { Convert.ToHexString(binary), json };
            }
        }
        """;

    /// <summary>Compiles singleton and combined payloads and checks names, incremental updates and exact wire bytes.</summary>
    /// <param name="references">The platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols:
            ["NET5_0_OR_GREATER", "NET8_0_OR_GREATER", "NET9_0_OR_GREATER"]);
        SyntaxTree models = Tree("Models.cs", Models);
        SyntaxTree scalar = Tree("Scalar.cs", Specialize("Scalar", "int", "81", "(copy.Value == value.Value)"));
        SyntaxTree array = Tree("Array.cs", Specialize("Array", "int[]", "new[] { 3, 9, 7 }", "copy.Value.SequenceEqual(value.Value)"));
        var scalarOnly = TestCompilation.Create("VersionHelperCollision", [models, scalar], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var arrayOnly = scalarOnly.ReplaceSyntaxTree(scalar, array);
        var both = scalarOnly.AddSyntaxTrees(array);
        var scalarOutput = Generate(NewDriver(), scalarOnly, out var driver);
        var arrayOutput = Generate(NewDriver(), arrayOnly, out _);
        CheckNames(scalarOutput, colliding: false);
        CheckNames(arrayOutput, colliding: false);

        var combined = Generate(driver, both, out driver);
        var reversed = Generate(NewDriver(), arrayOnly.AddSyntaxTrees(scalar), out _);
        var combinedNames = CheckNames(combined, colliding: true);
        Require(combinedNames.SequenceEqual(CheckNames(reversed, colliding: true)), "Helper identities depend on discovery order.");
        var removed = Generate(driver, scalarOnly, out driver);
        CheckNames(removed, colliding: false);
        var restored = Generate(driver, both, out _);
        Require(combinedNames.SequenceEqual(CheckNames(restored, colliding: true)), "Restored collision changed helper identities.");

        // Minimal JSON-only publication still emits version schema declarations in the binary contributions.
        var minimal = scalarOnly.RemoveAllSyntaxTrees().AddSyntaxTrees(Tree("MinimalModels.cs", Models.Replace("namespace VersionCollision;",
                "[assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.Minimal)]\nnamespace VersionCollision;")),
            Tree("JsonCalls.cs", """
                using LuminPack;
                using VersionCollision;
                public static class JsonCalls
                {
                    public static string Scalar() => LuminPackSerializer.SerializeJson(new Generic<int> { Value = 81 });
                    public static string Array() => LuminPackSerializer.SerializeJson(new Generic<int[]> { Value = new[] { 3, 9, 7 } });
                }
                """));
        CheckNames(Generate(NewDriver(), minimal, out _), colliding: true, checkStable: false);

        Assembly scalarAssembly = Emit(scalarOutput);
        Assembly arrayAssembly = Emit(arrayOutput);
        Assembly combinedAssembly = Emit(combined);
        // Each full record carries the previous schema hash and both exact descriptor words.
        const string scalarWire = "FB4202830B7565EF297FED9F4771E8CEC9B8FF88C1CE645FF80B04040000005100000013000000";
        const string arrayWire = "FB420285131CDC60B8B18F9F4771E8961906FF88C1CE645FF80B04100000000300000003000000090000000700000013000000";
        string[] scalarExpected = [scalarWire, "{\"Value\":81,\"Sequence\":19}"];
        string[] arrayExpected = [arrayWire, "{\"Value\":[3,9,7],\"Sequence\":19}"];
        CheckWire("Scalar", scalarAssembly, scalarExpected);
        CheckWire("Array", arrayAssembly, arrayExpected);
        Console.WriteLine("Passed exact versioned generic wire records, collision names and retained publication.");

        /// <summary>Compares exact wire output with either one closed payload or both in one compilation.</summary>
        /// <param name="method">The particular closed payload entry.</param>
        /// <param name="standalone">The assembly with one closed use of the payload.</param>
        /// <param name="expected">The established binary record and JSON text.</param>
        void CheckWire(string method, Assembly standalone, string[] expected)
        {
            string[] isolated = Invoke(standalone, method);
            string[] together = Invoke(combinedAssembly, method);
            Require(isolated.SequenceEqual(expected) && together.SequenceEqual(expected),
                method + " descriptor or payload wire changed. Standalone " + string.Join(" / ", isolated) +
                ", combined " + string.Join(" / ", together));
        }

        /// <summary>Parses one of the independently replaceable consuming files.</summary>
        /// <param name="name">The fixture filename.</param>
        /// <param name="source">The file's C# source.</param>
        /// <returns>The parsed fixture file.</returns>
        SyntaxTree Tree(string name, string source) => CSharpSyntaxTree.ParseText(source, parse, name);

        /// <summary>Creates the fixture's Next driver.</summary>
        /// <returns>The fresh driver.</returns>
        GeneratorDriver NewDriver() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
    }

    /// <summary>Spells one concrete call-site fixture without changing its generic declaration.</summary>
    /// <param name="method">The public test entry name.</param>
    /// <param name="argument">The payload's closed type argument.</param>
    /// <param name="value">The written field initializer.</param>
    /// <param name="match">The exact decoded-value check.</param>
    /// <returns>The consuming C# source.</returns>
    private static string Specialize(string method, string argument, string value, string match) => Template
        .Replace("METHOD", method).Replace("ARGUMENT", argument).Replace("VALUE", value).Replace("MATCH", match);

    /// <summary>Runs one generation and verifies its resulting compilation.</summary>
    /// <param name="driver">The fresh or retained generator driver.</param>
    /// <param name="input">The consuming compilation.</param>
    /// <param name="updated">Receives the driver for the next publication.</param>
    /// <returns>The compiled consumer with generated source included.</returns>
    private static Compilation Generate(GeneratorDriver driver, Compilation input, out GeneratorDriver updated)
    {
        updated = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        var errors = output.GetDiagnostics().Concat(diagnostics).Where(item => item.Severity == DiagnosticSeverity.Error);
        string failure = string.Join(Environment.NewLine, errors);
        Require(failure.Length == 0, failure);
        return output;
    }

    /// <summary>Checks exact legacy names and distinct names in the combined consumer.</summary>
    /// <param name="output">The resulting consumer compilation.</param>
    /// <param name="colliding">Whether both closed payloads are present.</param>
    /// <param name="checkStable">Whether the compilation retains the unrelated full-generation control.</param>
    /// <returns>The exact helper names in ordinal order.</returns>
    private static string[] CheckNames(Compilation output, bool colliding, bool checkStable = true)
    {
        var container = output.GetTypeByMetadataName("LuminPack.Generated.LuminPackExtensions_VersionHelperCollision")!;
        if (checkStable)
            Require(container.GetTypeMembers("JsonVersionCollisionStable", 0).Length == 1 &&
                container.GetTypeMembers("Version_global_VersionCollision_Stable", 0).Length == 1, "An unrelated helper was renamed.");
        string[] names = container.GetTypeMembers().Where(type => type.Arity == 0 &&
            (type.Name.StartsWith(JsonName, StringComparison.Ordinal) || type.Name.StartsWith(VersionName, StringComparison.Ordinal)))
            .Select(type => type.Name).Order(StringComparer.Ordinal).ToArray();
        if (!colliding)
            Require(names.SequenceEqual(new[] { JsonName, VersionName }), "Noncolliding helper names changed.");
        else
            Require(names.Length == 4 && names.Distinct(StringComparer.Ordinal).Count() == 4 &&
                names.All(name => name != JsonName && name != VersionName), "Closed payloads do not have distinct helper names.");
        return names;
    }

    /// <summary>Emits and loads an independent consumer assembly.</summary>
    /// <param name="output">The generated compilation.</param>
    /// <returns>The loaded consumer.</returns>
    private static Assembly Emit(Compilation output)
    {
        using var image = new MemoryStream();
        var result = output.Emit(image);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return Assembly.Load(image.ToArray());
    }

    /// <summary>Runs the consumer's public serializer calls.</summary>
    /// <param name="assembly">The generated consumer.</param>
    /// <param name="method">The particular closed payload entry.</param>
    /// <returns>The binary record and JSON text.</returns>
    private static string[] Invoke(Assembly assembly, string method) =>
        (string[])assembly.GetType("VersionCollision.Entry")!.GetMethod(method)!.Invoke(null, null)!;

    /// <summary>Reports a failure of the closed payload contract.</summary>
    /// <param name="condition">The expected condition.</param>
    /// <param name="message">The failure detail.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
