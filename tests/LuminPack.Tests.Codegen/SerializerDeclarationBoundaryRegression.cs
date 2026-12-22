extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that unsupported declaration edges are reported before publishing invalid formatter code.</summary>
internal static class SerializerDeclarationBoundaryRegression
{
    /// <summary>Compiles invalid and supported signatures together with the generated formatters.</summary>
    /// <param name="references">The platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string source = """
            using LuminPack.Attribute;

            [LuminPackable] file class FilePayload { public int Count; }
            file class FileContainer
            {
                [LuminPackable] public class FileNestedPayload { public int Count; }
            }
            public class Container
            {
                private class Hidden
                {
                    [LuminPackable] public class HiddenPayload { public int Count; }
                }
            }
            [LuminPackable] public class GenericCallback
            {
                [LuminPackOnSerialized] public void Notify<T>() { }
            }
            [LuminPackable] public class GenericPool
            {
                [LuminPackPoolRent] public static GenericPool Rent<T>() => new();
            }
            [LuminPackable] public class PrivatePool
            {
                [LuminPackPoolRent] private static PrivatePool Rent() => new();
            }
            [LuminPackable] public class ReferenceConstructor
            {
                public int Count;
                public ReferenceConstructor(ref int count) => Count = count;
            }
            [LuminPackable] public class IncompatibleConstructor
            {
                public int Count;
                public IncompatibleConstructor(string count) => Count = count.Length;
            }
            internal class AccessibleContainer
            {
                [LuminPackable] public class SupportedConstructor
                {
                    public int Count;
                    public SupportedConstructor(in long count) => Count = (int)count;
                    [LuminPackOnDeserialized] internal void Notify() { }
                }
            }
            [LuminPackable] public class SupportedPool
            {
                public int Count;
                [LuminPackPoolRent] internal static SupportedPool Rent() => new();
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols:
            ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"]);
        var tree = CSharpSyntaxTree.ParseText(source, parse, "DeclarationBoundaries.cs");
        var input = TestCompilation.Create("DeclarationBoundaries", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Diagnostic[] errors = output.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(item => item.ToString())));

        var expected = new (string Id, string Symbol)[]
        {
            ("LuminPack004", "Notify"),
            ("LuminPack031", "Rent"),
            ("LuminPack120", "FileNestedPayload"),
            ("LuminPack120", "FilePayload"),
            ("LuminPack120", "HiddenPayload"),
            ("LuminPack121", "Rent"),
            ("LuminPack122", "count"),
            ("LuminPack122", "count"),
        };
        var actual = diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)
            .Select(item => (item.Id, item.Location.SourceTree == tree
                ? source.Substring(item.Location.SourceSpan.Start, item.Location.SourceSpan.Length)
                : string.Empty)).OrderBy(item => item.Id, StringComparer.Ordinal)
            .ThenBy(item => item.Item2, StringComparer.Ordinal).ToArray();
        if (!actual.SequenceEqual(expected))
            throw new InvalidOperationException("Unexpected declaration diagnostics: " + string.Join(", ", actual.AsEnumerable()));

        var hints = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).Select(item => item.HintName).ToArray();
        foreach (string supported in new[] { "SupportedConstructor", "SupportedPool" })
            if (!hints.Any(hint => hint.Contains(supported, StringComparison.Ordinal)))
                throw new InvalidOperationException("Missing formatter for " + supported + ".");
        VerifyKeywordIdentifiers(references, parse);
        SerializerIntrinsicIdentifierRegression.Run(references);
        VerifyFileLocalCalls(references, parse);
        VerifyReadOnlyReferenceCompatibility(references);
        Console.WriteLine("Passed declaration diagnostics and supported constructor, callback and pool signatures.");
    }

    /// <summary>Compiles generated layout views against the modern framework's read-only references in C# 11 and 13.</summary>
    /// <param name="references">The modern framework and Core references.</param>
    private static void VerifyReadOnlyReferenceCompatibility(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections;
            using System.Runtime.InteropServices;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
            public sealed class Payload
            {
                [LuminPackOldName("Unsafe.AsRef(in name).class")]
                public long Score { get; private set; } = 31;
                [LuminPackOldName("ship.for")] public int @event;
                public PackedCell? Optional;
            }

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
            [StructLayout(LayoutKind.Explicit, Size = 16)]
            public struct PackedCell
            {
                [FieldOffset(0)] public byte Kind;
                [FieldOffset(8), LuminPackInclude] private readonly long _value;
                public PackedCell(byte kind, long _value) { Kind = kind; this._value = _value; }
                public long Value => _value;
            }

            public static class Entry
            {
                public static string Check()
                {
                    var value = new Payload { Optional = new PackedCell(5, 37) };
                    byte[] bytes = LuminPackSerializer.Serialize(value);
                    string json = LuminPackSerializer.SerializeJson(value);
                    string aliased = json.Replace("\"Score\"", "\"Unsafe.AsRef(in name).class\"", StringComparison.Ordinal);
                    CheckValue(LuminPackSerializer.Deserialize<Payload>(bytes));
                    CheckValue(LuminPackSerializer.DeserializeJson<Payload>(aliased));
                    Payload fromUtf16 = null;
                    LuminPackSerializer.DeserializeJson<Payload, LuminPackUtf16LengthOptions>(
                        System.Text.Encoding.Unicode.GetBytes(aliased), ref fromUtf16);
                    CheckValue(fromUtf16);
                    // Revision 1 stores the complete UTF-8 name before the fixed Int32 field.
                    var oldName = Convert.FromHexString("FB01020108736869702E666F7201400431000000");
                    var distinctName = Convert.FromHexString("FB01020109736869702E40666F7201400431000000");
                    if (LuminPackSerializer.Deserialize<Payload>(oldName).@event != 49 ||
                        LuminPackSerializer.Deserialize<Payload>(distinctName).@event != 0)
                        throw new InvalidOperationException("A revision-1 alias changed spelling.");
                    byte[] packed = LuminPackSerializer.Serialize(value.Optional);
                    if (LuminPackSerializer.Deserialize<PackedCell?>(packed).GetValueOrDefault().Value != 37)
                        throw new InvalidOperationException("The nullable payload address changed.");
                    var bits = new BitArray(new[] { true, false });
                    if (!LuminPackSerializer.Deserialize<BitArray>(LuminPackSerializer.Serialize(bits))[0])
                        throw new InvalidOperationException("The conditional formatter path changed.");
                    return Convert.ToHexString(bytes) + json + Convert.ToHexString(packed);
                }

                private static void CheckValue(Payload actual)
                {
                    if (actual.Score != 31 || actual.Optional is not { Kind: 5, Value: 37 })
                        throw new InvalidOperationException("The mirror or former JSON name changed.");
                }
            }
            """;
        string? previous = null;
        foreach (var language in new[] { LanguageVersion.CSharp11, LanguageVersion.CSharp13 })
        {
            var parse = new CSharpParseOptions(language,
                preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
                .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
            var tree = CSharpSyntaxTree.ParseText(source, parse, "LayoutReferences.cs");
            var input = TestCompilation.Create("LayoutReferences" + language, [tree], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            var driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            var errors = emitted.Diagnostics.Concat(diagnostics).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0 || driver.GetRunResult().Results.Any(result => result.Exception != null))
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(item => item.ToString())));
            bool bridge = language == LanguageVersion.CSharp11;
            var sources = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).Select(file => file.SourceText.ToString()).ToArray();
            if (sources.Any(text => text.Contains("LuminPackMarshal.AsRef(", StringComparison.Ordinal)) != bridge ||
                sources.Any(text => text.Contains("LuminPackMarshal.GetNullableValueRef(", StringComparison.Ordinal)) != bridge)
                throw new InvalidOperationException("Read-only references selected the wrong language path.");
            var observed = (string)System.Reflection.Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null)!;
            if (previous != null && previous != observed)
                throw new InvalidOperationException("The C# 11 layout bridge changed the wire bytes.");
            previous = observed;
        }
    }

    /// <summary>Verifies that facade calls for file-local payloads can use their explicitly registered formatter.</summary>
    /// <param name="references">The platform and runtime references.</param>
    /// <param name="parse">The consumer's language and framework options.</param>
    private static void VerifyFileLocalCalls(MetadataReference[] references, CSharpParseOptions parse)
    {
        parse = parse.WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        const string source = """
            using System;
            using System.Collections.Generic;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Core;
            using LuminPack.Option;

            file struct FilePoint { public int Coordinate; }
            file enum FileMode { Active = 1 }
            file class FileOwner<T> { public struct Nested { public T Item; } }
            [LuminPackable] internal class VisiblePayload { public int Number; }

            public static class Entry
            {
                public static void Check()
                {
                    LuminPackSerializer.Register<FilePoint>(
                        static (ref LuminPackWriter writer, in FilePoint value) => writer.Write(in value.Coordinate),
                        static (ref LuminPackReader reader, ref FilePoint value) => reader.Read(ref value.Coordinate),
                        static (ref LuminPackJsonWriter writer, in FilePoint value) => writer.Write<LuminPackUtf16LengthOptions>(value.Coordinate),
                        static (ref LuminPackJsonReader reader, ref FilePoint value) => value.Coordinate = reader.Read<int, LuminPackUtf16LengthOptions>());
                    var point = new FilePoint { Coordinate = 37 };
                    byte[] bytes = LuminPackSerializer.Serialize(point);
                    string json = LuminPackSerializer.SerializeJson(point);
                    if (!bytes.AsSpan().SequenceEqual(new byte[] { 37, 0, 0, 0 }) || json != "37" ||
                        LuminPackSerializer.Deserialize<FilePoint>(bytes).Coordinate != 37 ||
                        LuminPackSerializer.DeserializeJson<FilePoint>(json).Coordinate != 37)
                        throw new InvalidOperationException("A registered file-local payload did not round trip.");

                    CheckMissing(() => LuminPackSerializer.Serialize(new[] { point }));
                    CheckMissing(() => LuminPackSerializer.SerializeJson(new List<FilePoint[]> { new[] { point } }));
                    CheckMissing(() => LuminPackSerializer.Serialize(FileMode.Active));
                    CheckMissing(() => LuminPackSerializer.Serialize(new FileOwner<int>.Nested { Item = 41 }));
                    var visible = new VisiblePayload { Number = 43 };
                    if (LuminPackSerializer.Deserialize<VisiblePayload>(LuminPackSerializer.Serialize(visible)).Number != 43)
                        throw new InvalidOperationException("A visible internal type lost its static formatter.");
                }

                private static void CheckMissing(Action action)
                {
                    try { action(); }
                    catch (Exception exception) when (exception.Message.Contains("No formatter is registered for type")) { return; }
                    throw new InvalidOperationException("A file-local type did not reach registered dispatch.");
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, parse, "FileLocalCalls.cs");
        var input = TestCompilation.Create("FileLocalCalls", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        var errors = emitted.Diagnostics.Concat(diagnostics).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0 || driver.GetRunResult().Results.Any(result => result.Exception != null))
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(item => item.ToString())));
        var sources = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .Select(file => file.SourceText.ToString()).ToArray();
        if (!sources.Any(source => source.Contains("global::VisiblePayload", StringComparison.Ordinal)) ||
            sources.Any(source => new[] { "global::FilePoint", "global::FileMode", "global::FileOwner" }
                .Any(name => source.Contains(name, StringComparison.Ordinal))))
            throw new InvalidOperationException("Generated code did not distinguish visible and file-local payloads.");
        System.Reflection.Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
    }

    /// <summary>Compiles and exercises record and Union identifiers whose source spellings require escapes.</summary>
    /// <param name="references">The platform and runtime references.</param>
    /// <param name="parse">The consumer's language and framework options.</param>
    private static void VerifyKeywordIdentifiers(MetadataReference[] references, CSharpParseOptions parse)
    {
        parse = parse.WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        const string source = """
            using System;
            using LuminPack;
            using LuminPack.Attribute;

            namespace @namespace.@event
            {
                [LuminPackable]
                public sealed class @class { public int @for; }

                public class @struct<@int> where @int : unmanaged
                {
                    [LuminPackable]
                    public sealed class @ref<@string> where @string : class
                    {
                        public @int @operator;
                        public @string Text;
                    }
                }

                [LuminPackable, LuminPackUnion(7, typeof(@case))]
                public abstract partial class @switch { }

                [LuminPackable]
                public sealed partial class @case : @switch { public int Number; }

                public static class Entry
                {
                    public static void Check()
                    {
                        var item = new @class { @for = 13 };
                        var bytes = LuminPackSerializer.Serialize(item);
                        var json = LuminPackSerializer.SerializeJson(item);
                        if (!bytes.AsSpan().SequenceEqual(new byte[] { 1, 13, 0, 0, 0 }) || json != "{\"for\":13}" ||
                            LuminPackSerializer.Deserialize<@class>(bytes).@for != 13 ||
                            LuminPackSerializer.DeserializeJson<@class>(json).@for != 13)
                            throw new InvalidOperationException("An escaped record identifier changed its serialization contract.");

                        var generic = new @struct<int>.@ref<string> { @operator = 17, Text = "generic" };
                        var genericBinary = LuminPackSerializer.Deserialize<@struct<int>.@ref<string>>(LuminPackSerializer.Serialize(generic));
                        var genericJson = LuminPackSerializer.DeserializeJson<@struct<int>.@ref<string>>(LuminPackSerializer.SerializeJson(generic));
                        if (genericBinary.@operator != 17 || genericBinary.Text != "generic" ||
                            genericJson.@operator != 17 || genericJson.Text != "generic")
                            throw new InvalidOperationException("An escaped nested generic identifier lost its formatter.");

                        @switch root = new @case { Number = 19 };
                        byte[] unionBytes = LuminPackSerializer.Serialize(root);
                        string unionJson = LuminPackSerializer.SerializeJson(root);
                        var binaryRoot = LuminPackSerializer.Deserialize<@switch>(unionBytes);
                        var jsonRoot = LuminPackSerializer.DeserializeJson<@switch>(unionJson);
                        using var document = System.Text.Json.JsonDocument.Parse(unionJson);
                        const uint caseHash = 0x5035AA42u;
                        if (global::LuminPack.Core.LuminPackReader.Read<uint>(ref unionBytes.AsSpan(0, sizeof(uint))[0]) != caseHash ||
                            document.RootElement.GetProperty("$type").GetUInt32() != caseHash ||
                            binaryRoot is not @case { Number: 19 } || jsonRoot is not @case { Number: 19 })
                            throw new InvalidOperationException($"An escaped Union identifier lost its dispatch: binary={Convert.ToHexString(unionBytes)}, json={unionJson}, binaryType={binaryRoot?.GetType()}, jsonType={jsonRoot?.GetType()}.");
                    }
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, parse, "KeywordIdentifiers.cs");
        var input = TestCompilation.Create("KeywordIdentifiers", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        var errors = emitted.Diagnostics.Concat(diagnostics).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0 || driver.GetRunResult().Results.Any(result => result.Exception != null))
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(item => item.ToString())));
        System.Reflection.Assembly.Load(image.ToArray()).GetType("namespace.event.Entry")!.GetMethod("Check")!.Invoke(null, null);
    }
}
