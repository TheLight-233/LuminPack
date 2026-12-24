extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static partial class SerializerFrameworkEntryRegression
{
    /// <summary>Checks framework scalar metadata selection inside objects, nullable fields and nested containers.</summary>
    /// <param name="references">Platform and runtime metadata references.</param>
    private static void VerifyModernScalarFields(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Runtime.InteropServices;
            using System.Text;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [LuminPackable] public class ModernScalars
            {
                public DateOnly Date;
                public TimeOnly Time;
                public Int128 Signed;
                public UInt128 Unsigned;
                public Half Half;
                public Rune Rune;
            }
            [LuminPackable] public class ScalarGraph
            {
                public ModernScalars Value;
                public ModernScalars[] Records;
                public List<DateOnly[]> Dates;
                public List<TimeOnly> Times;
                public Int128[] Signed;
                public UInt128[] Unsigned;
                public Half[] Halves;
                public Rune[] Runes;
                public DateOnly? OptionalDate;
                public TimeOnly? OptionalTime;
                public Int128? OptionalSigned;
                public UInt128? OptionalUnsigned;
                public Half? OptionalHalf;
                public Rune? OptionalRune;
            }
            public static class FrameworkEntry
            {
                public static void Check()
                {
                    var item = new ModernScalars { Date = new DateOnly(2024, 2, 29), Time = new TimeOnly(12, 34, 56).Add(TimeSpan.FromTicks(1234567)),
                        Signed = Int128.MinValue + 1, Unsigned = UInt128.MaxValue, Half = (Half)0.5f, Rune = new Rune(0x1F600) };
                    Raw(LuminPackSerializer.Serialize(item.Date), item.Date);
                    Raw(LuminPackSerializer.Serialize(item.Time), item.Time);
                    Raw(LuminPackSerializer.Serialize(item.Signed), item.Signed);
                    Raw(LuminPackSerializer.Serialize(item.Unsigned), item.Unsigned);
                    Raw(LuminPackSerializer.Serialize(item.Half), item.Half);
                    Raw(LuminPackSerializer.Serialize(item.Rune), item.Rune);
                    var graph = new ScalarGraph { Value = item, Records = new[] { item }, Dates = new() { new[] { item.Date, DateOnly.MinValue, DateOnly.MaxValue } },
                        Times = new() { item.Time, TimeOnly.MinValue, TimeOnly.MaxValue }, Signed = new[] { item.Signed, Int128.MaxValue },
                        Unsigned = new[] { item.Unsigned, UInt128.MinValue }, Halves = new[] { item.Half, Half.MinValue }, Runes = new[] { item.Rune, new Rune('a') },
                        OptionalDate = item.Date, OptionalTime = item.Time, OptionalSigned = item.Signed,
                        OptionalUnsigned = item.Unsigned, OptionalHalf = item.Half, OptionalRune = item.Rune };
                    byte[] bytes = LuminPackSerializer.Serialize(graph);
                    ScalarGraph binary = null;
                    Require(LuminPackSerializer.Deserialize(bytes, ref binary) == bytes.Length, "Binary consumption");
                    Require(LuminPackSerializer.Serialize(binary).AsSpan().SequenceEqual(bytes), "Binary scalar graph bytes");
                    for (int length = 0; length < bytes.Length; length++)
                    {
                        ScalarGraph truncated = null;
                        bool failed = false;
                        try { LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref truncated); }
                        catch { failed = true; }
                        Require(failed, "Truncated scalar graph accepted");
                    }
                    Profile<LuminPackUtf8LengthOptions>(graph);
                    Profile<LuminPackUtf16LengthOptions>(graph);
                }
                private static void Profile<TOptions>(ScalarGraph graph) where TOptions : struct, ILuminPackOptions
                {
                    string json = LuminPackSerializer.SerializeJson<ScalarGraph, TOptions>(graph);
                    Require(json.Contains("\"Date\":\"2024-02-29\"") && json.Contains("\"Time\":\"12:34:56.1234567\"") &&
                        json.Contains("\"Signed\":\"-170141183460469231731687303715884105727\"") &&
                        json.Contains("\"Unsigned\":\"340282366920938463463374607431768211455\"") &&
                        json.Contains("\"Half\":0.5") && json.Contains("\"Rune\":128512"), "Scalar JSON forms");
                    var encoding = default(TOptions).StringEncoding == LuminPackStringEncoding.UTF8 ? Encoding.UTF8 : Encoding.Unicode;
                    byte[] bytes = encoding.GetBytes(json);
                    ScalarGraph result = null;
                    Require(LuminPackSerializer.DeserializeJson<ScalarGraph, TOptions>(bytes, ref result) == bytes.Length, "JSON consumption");
                    Require(LuminPackSerializer.SerializeJson<ScalarGraph, TOptions>(result) == json, "JSON scalar graph");
                    var original = result;
                    LuminPackSerializer.DeserializeJson<ScalarGraph, TOptions>(bytes, ref result);
                    Require(ReferenceEquals(original, result) && LuminPackSerializer.SerializeJson<ScalarGraph, TOptions>(result) == json, "JSON reuse");
                    graph.OptionalDate = null; graph.OptionalTime = null; graph.OptionalSigned = null;
                    graph.OptionalUnsigned = null; graph.OptionalHalf = null; graph.OptionalRune = null;
                    json = LuminPackSerializer.SerializeJson<ScalarGraph, TOptions>(graph);
                    LuminPackSerializer.DeserializeJson<ScalarGraph, TOptions>(encoding.GetBytes(json), ref result);
                    Require(result.OptionalDate is null && result.OptionalTime is null && result.OptionalSigned is null &&
                        result.OptionalUnsigned is null && result.OptionalHalf is null && result.OptionalRune is null, "Nullable scalars");
                    graph.OptionalDate = graph.Value.Date; graph.OptionalTime = graph.Value.Time; graph.OptionalSigned = graph.Value.Signed;
                    graph.OptionalUnsigned = graph.Value.Unsigned; graph.OptionalHalf = graph.Value.Half; graph.OptionalRune = graph.Value.Rune;
                }
                private static void Raw<T>(byte[] bytes, T value) where T : unmanaged
                    => Require(bytes.AsSpan().SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1))), "Raw scalar wire");
                private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
            }
            """;
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"]).WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
            var compilation = CSharpCompilation.Create("ModernScalarFields" + mode + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "ModernScalars.cs")], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
            var driver = Create(parse).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Require(!diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            CheckModernScalarWrites(driver, true);
            Execute(output);
            if (mode == "Minimal") VerifyModernScalarCapability(references, compilation, parse, driver);
        }
    }

    /// <summary>Checks actual runtime API selection and exact retained output when the reference changes in either direction.</summary>
    /// <param name="references">The current platform and modern runtime references.</param>
    /// <param name="compilation">The modern consumer compilation.</param>
    /// <param name="parse">The consumer language and conditional symbols.</param>
    /// <param name="driver">The already populated modern driver.</param>
    private static void VerifyModernScalarCapability(MetadataReference[] references, CSharpCompilation compilation, CSharpParseOptions parse, GeneratorDriver driver)
    {
        string runtime = typeof(LuminPack.Core.LuminPackJsonWriter).Assembly.Location;
        string portable = Path.GetFullPath("src/core/LuminPack.Core/bin/Release/netstandard2.1/LuminPack.Core.dll");
        Require(File.Exists(portable), "Build the netstandard2.1 runtime before the framework compatibility regression.");
        var original = references.Single(reference => string.Equals(reference.Display, runtime, StringComparison.OrdinalIgnoreCase));
        var compatibility = compilation.WithReferences(references.Where(reference => !ReferenceEquals(reference, original))
            .Append(MetadataReference.CreateFromFile(portable)));
        VerifyQuotedScalarCapability(compilation, compatibility, parse);
        VerifyTimestampLayout(compilation, parse);
        foreach (var target in new[] { compatibility, compilation })
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(target, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Require(Trees(driver).SequenceEqual(Trees(Create(parse).RunGenerators(target))), "A modern scalar runtime reference change retained stale output.");
            CheckModernScalarWrites(driver, ReferenceEquals(target, compilation));
            using var image = new MemoryStream();
            var result = output.Emit(image);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        }
    }

    /// <summary>Checks direct and generic timestamp calls after switching the assembly layout in a retained driver.</summary>
    /// <param name="compilation">The consumer with modern framework references.</param>
    /// <param name="parse">The caller's compiler feature set.</param>
    private static void VerifyTimestampLayout(CSharpCompilation compilation, CSharpParseOptions parse)
    {
        const string source = """
            using System;
            using System.Runtime.CompilerServices;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Utility;
            [assembly: LuminPackOption(StructLayout = LuminPackStructLayout.LAYOUT)]
            public static class FrameworkEntry
            {
                private static byte[] Write<T>(T value) => LuminPackSerializer.Serialize(value);
                private static T Read<T>(byte[] bytes) => LuminPackSerializer.Deserialize<T>(bytes);
                public static void Check()
                {
                    var value = new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.FromMinutes(-210));
                    int width = LuminPackStructLayout.LAYOUT == LuminPackStructLayout.Native ? Unsafe.SizeOf<DateTimeOffset>() : 10;
                    var direct = LuminPackSerializer.Serialize(value);
                    var registered = Write(value);
                    using var retained = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(value, retained);
                    if (!retained.ToArrayAndReset().AsSpan().SequenceEqual(direct))
                        throw new Exception("Retained timestamp storage differs from the allocating entry.");
                    LuminPackSerializer.Serialize(value, retained);
                    LuminPackSerializer.Serialize(value, retained);
                    var pair = retained.ToArrayAndReset();
                    if (pair.Length != 2 * width || !pair.AsSpan(0, width).SequenceEqual(direct) ||
                        !pair.AsSpan(width).SequenceEqual(direct))
                        throw new Exception("A timestamp append overwrote the preceding record.");
                    var result = default(DateTimeOffset);
                    if (LuminPackSerializer.Deserialize(direct.AsSpan(), ref result) != width || !value.EqualsExact(result) ||
                        !value.EqualsExact(LuminPackSerializer.Deserialize<DateTimeOffset>(direct.AsSpan())))
                        throw new Exception("Inconsistent timestamp span entry.");
                    if (direct.Length != width || !direct.AsSpan().SequenceEqual(registered) ||
                        !value.EqualsExact(Read<DateTimeOffset>(registered)) ||
                        LuminPackSerializer.Serialize(new[] { value }).Length != 4 + width)
                        throw new Exception("Inconsistent timestamp layout.");
                }
            }
            """;
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator().AsSourceGenerator()], parseOptions: parse);
        foreach (string layout in new[] { "Tagged", "Native", "Packed", "Tagged" })
        {
            var tree = CSharpSyntaxTree.ParseText(source.Replace("LAYOUT", layout), parse, "Timestamp.cs");
            var target = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
            driver = driver.RunGeneratorsAndUpdateCompilation(target, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            var entries = driver.GetRunResult().GeneratedTrees.SelectMany(tree =>
                tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).Where(method =>
                method.Identifier.ValueText.StartsWith("LuminIntercept_DateTimeOffset_", StringComparison.Ordinal)).ToArray();
            var reads = entries.Where(method => method.ParameterList.Parameters[0].Type!.ToString()
                .Contains("ReadOnlySpan<byte>", StringComparison.Ordinal)).ToArray();
            Require(reads.Length == 2 && reads.All(method => method.ToString().Contains("LuminPackDateTimeOffset.ReadReserved(",
                StringComparison.Ordinal) == (layout != "Native")), "Incorrect direct timestamp span read in " + layout);
            var writes = entries.Where(method => method.ReturnType.ToString() == "byte[]").ToArray();
            Require(writes.Length != 0 && writes.All(method => method.ToString().Contains("LuminPackDateTimeOffset.WriteReserved(",
                StringComparison.Ordinal) == (layout != "Native")), "Incorrect direct timestamp entry in " + layout);
            Execute(output);
        }
    }

    /// <summary>Exercises each quoted scalar with the real portable and modern runtime references.</summary>
    /// <param name="modern">The modern consumer compilation.</param>
    /// <param name="portable">The compilation referencing the portable runtime.</param>
    /// <param name="parse">The consumer language and conditional symbols.</param>
    private static void VerifyQuotedScalarCapability(CSharpCompilation modern, CSharpCompilation portable, CSharpParseOptions parse)
    {
        const string source = """
            using System;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;

            [LuminPackable]
            public class Quoted
            {
                public Guid Trace;
                public DateTime Start;
                public DateTimeOffset End;
                public TimeSpan Duration;
                public TimeOnly Clock;
                public Int128 Signed;
                public UInt128 Unsigned;
            }

            public static class FrameworkEntry
            {
                public static int Read(ReadOnlySpan<byte> bytes, ref Quoted value) =>
                    LuminPackSerializer.DeserializeJson<Quoted, LuminPackUtf8LengthOptions>(bytes, ref value);
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, parse, "Quoted.cs");
        GeneratorDriver driver = CreateNext();
        foreach (var reference in new[] { modern, portable, modern })
        {
            var target = reference.RemoveAllSyntaxTrees().AddSyntaxTrees(tree);
            driver = driver.RunGeneratorsAndUpdateCompilation(target, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Require(Trees(driver).SequenceEqual(Trees(CreateNext().RunGenerators(target))), "A quoted scalar runtime reference change retained stale output.");
            CheckQuotedScalarReaders(driver, ReferenceEquals(reference, modern));
            using var image = new MemoryStream();
            var result = output.Emit(image);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        }

        GeneratorDriver CreateNext() => CSharpGeneratorDriver.Create(
            [new ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator().AsSourceGenerator()], parseOptions: parse);
    }

    /// <summary>Checks separate capabilities for the portable and modern quoted scalar types.</summary>
    /// <param name="driver">The completed generation.</param>
    /// <param name="modern">Whether the referenced runtime supplies all quoted scalar readers.</param>
    private static void CheckQuotedScalarReaders(GeneratorDriver driver, bool modern)
    {
        string text = string.Join("\n", Trees(driver));
        if (text.Contains("using Bcl = global::System;", StringComparison.Ordinal))
            text = text.Replace("Bcl.", "global::System.", StringComparison.Ordinal);
        string method = modern ? "ReadQuotedScalar" : "ReadCommonQuotedScalar";
        foreach (string type in new[] { "Guid", "DateTime", "DateTimeOffset", "TimeSpan" })
            Require(text.Contains($"reader.{method}<global::System.{type}, TLuminProfile>()", StringComparison.Ordinal),
                "The common quoted scalar reader was not selected for " + type);
        foreach (string type in new[] { "TimeOnly", "Int128", "UInt128" })
        {
            string call = modern
                ? $"reader.ReadQuotedScalar<global::System.{type}, TLuminProfile>()"
                : $"global::System.{type}.Parse(reader.Read<string, TLuminProfile>()!";
            Require(text.Contains(call, StringComparison.Ordinal),
                "An incompatible quoted scalar reader was selected for " + type);
        }
    }

    /// <summary>Checks all four concrete scalar roots use the available writer overload or their established text fallback.</summary>
    /// <param name="driver">The completed generation.</param>
    /// <param name="hasTypedWriter">Whether the referenced runtime supplies typed scalar formatting.</param>
    private static void CheckModernScalarWrites(GeneratorDriver driver, bool hasTypedWriter)
    {
        var roots = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .SelectMany(source => source.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method.Identifier.ValueText == "RootWriteJson" && method.ParameterList.Parameters.Count == 2).ToArray();
        foreach (string type in new[] { "DateOnly", "TimeOnly", "Int128", "UInt128" })
        {
            var writes = roots.Where(method => method.ParameterList.Parameters[1].Type!.ToString() == "global::System." + type).ToArray();
            Require(writes.Length != 0, "The modern scalar write root disappeared: " + type);
            foreach (var write in writes)
            {
                bool convertsToString = write.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "ToString");
                Require(convertsToString != hasTypedWriter, "The modern scalar selected an incompatible writer: " + type);
            }
        }
    }
}
