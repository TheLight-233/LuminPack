extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>Checks Unity Union dispatch, record framing and string list writes against non-Unity targets.</summary>
internal static class SerializerUnionUnityDispatchRegression
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Core;
        using LuminPack.Option;

        [LuminPackable]
        [LuminPackUnion(1, typeof(SealedCase))]
        [LuminPackUnion(2, typeof(OpenCase))]
        [LuminPackUnion(3, typeof(OpenDerived))]
        [LuminPackUnion(4, typeof(TextCase))]
        [LuminPackUnion(5, typeof(OpenLeaf))]
        [LuminPackUnion(6, typeof(MixedCase))]
        public abstract partial class Root { }
        [LuminPackable] public sealed partial class SealedCase : Root { public int Value; }
        [LuminPackable] public partial class OpenCase : Root { public int Value; }
        [LuminPackable] public sealed partial class OpenDerived : OpenCase { public int Extra; }
        [LuminPackable] public sealed partial class TextCase : Root { public int Id; public string Text = ""; }
        [LuminPackable] public partial class OpenLeaf : Root { public int Value; }
        [LuminPackable] public sealed partial class MixedCase : Root
        {
            public string Label = "";
            public List<int> Items = new();
        }
        public sealed class UnlistedLeaf : OpenLeaf { }
        public sealed class UnknownOpen : OpenCase { }

        [LuminPackable]
        [LuminPackUnion(1, typeof(HiddenCase))]
        public abstract partial class HiddenRoot
        {
            public new Type GetType() => typeof(HiddenRoot);
        }
        [LuminPackable] public sealed partial class HiddenCase : HiddenRoot { public int Value; }

        #if UNITY_2022_3_OR_NEWER
        namespace LuminPack
        {
            public static partial class LuminPackSerializer
            {
                // Reenter before the default table is assigned. A caught failure must not poison the closed slot.
                public static readonly bool Reentered = TryEarlyLookup(new MixedCase());

                private static bool TryEarlyLookup<T>(T value)
                {
                    try { Serialize<T>(value); }
                    catch (NullReferenceException) { return true; }
                    return false;
                }
            }
        }
        #endif

        public static class Entry
        {
            private static byte[] WriteOpen<T>(T value) => LuminPackSerializer.Serialize(value);
            private static T ReadOpen<T>(byte[] data) => LuminPackSerializer.Deserialize<T>(data);
            private static byte[] WriteUtf8<T>(T value) => LuminPackSerializer.Serialize<T, LuminPackUtf8LengthOptions>(value);
            private static T ReadUtf8<T>(byte[] data) => LuminPackSerializer.Deserialize<T, LuminPackUtf8LengthOptions>(data);
            private static T JsonOpen<T>(T value) => LuminPackSerializer.DeserializeJson<T>(LuminPackSerializer.SerializeJson(value));

            private static void CheckProfiles()
            {
                #if UNITY_2022_3_OR_NEWER
                if (!LuminPackSerializer.Reentered)
                    throw new Exception("The uninitialized facade unexpectedly resolved a generated operation.");
                #endif
                var mixed = new MixedCase { Label = "edge", Items = new List<int> { 1, 10, 100 } };
                var standard = LuminPackSerializer.Serialize(mixed);
                var utf8 = LuminPackSerializer.Serialize<MixedCase, LuminPackUtf8LengthOptions>(mixed);
                var payload = LuminPackSerializer.Serialize<Root, LuminPackUtf8LengthOptions>(mixed);
                if (standard.AsSpan().SequenceEqual(utf8) || !utf8.AsSpan(1).SequenceEqual(payload.AsSpan(4)))
                    throw new Exception("Storage reservation lost the compiled string profile.");
                Root restored = null!;
                LuminPackSerializer.Deserialize<Root, LuminPackUtf8LengthOptions>(payload, ref restored);
                if (restored is not MixedCase { Label: "edge", Items: [1, 10, 100] })
                    throw new Exception("Mixed case fields changed.");

                Func<MixedCase, byte[]> open = WriteOpen<MixedCase>;
                for (int pass = 0; pass < 2; pass++)
                {
                    if (!standard.AsSpan().SequenceEqual(open(mixed)) || !utf8.AsSpan().SequenceEqual(WriteUtf8(mixed)) ||
                        ReadOpen<MixedCase>(standard).Label != "edge" || ReadUtf8<MixedCase>(utf8).Items[2] != 100 ||
                        JsonOpen(mixed).Label != "edge" || ReadOpen<int>(WriteOpen(42)) != 42)
                        throw new Exception("A generated formatter crossed a payload, operation or profile boundary.");
                }
                LuminPackSerializer.Register<MixedCase>(
                    static (ref LuminPackWriter writer, in MixedCase value) => writer.Write((byte)77),
                    static (ref LuminPackReader reader, ref MixedCase value) => value = new MixedCase { Label = reader.Read<byte>().ToString() });
                if (open(mixed) is not [77] || ReadOpen<MixedCase>([77]).Label != "77" || JsonOpen(mixed).Label != "edge")
                    throw new Exception("A late binary registration must take precedence and leave generated JSON available.");
            }

            private static void CheckShortTagWrite(Root input)
            {
                byte[] storage = [91, 92, 93, 94, 95];
                var shortWindow = storage.AsSpan(1, 3);
                var writer = new LuminPackWriter(ref shortWindow);
                try
                {
                    LuminPackSerializer.Serialize<Root>(ref writer, in input);
                    throw new Exception("A Union tag exceeded the destination window.");
                }
                catch (Exception error) when (error.GetType().Name == "LuminPackException")
                {
                    if (writer.CurrentIndex != 0 || storage is not [91, 92, 93, 94, 95])
                        throw new Exception("An incomplete tag reservation changed the cursor or output.");
                }
            }

            private static void CheckTruncatedCase()
            {
                Root input = new OpenDerived { Value = 13, Extra = 14 };
                var full = LuminPackSerializer.Serialize(input);
                for (int length = 0; length < full.Length; length++)
                {
                    var seed = new OpenDerived { Value = 91, Extra = 92 };
                    Root result = seed;
                    try
                    {
                        LuminPackSerializer.Deserialize(full.AsSpan(0, length), ref result);
                        throw new Exception("A truncated Union tag or field run was accepted.");
                    }
                    catch (Exception error) when (error.GetType().Name == "LuminPackException")
                    {
                        if (!ReferenceEquals(seed, result) || seed is not { Value: 91, Extra: 92 })
                            throw new Exception("A truncated fixed run changed the reused case.");
                    }
                }
            }

            private static void CheckCaseReuse(Root input, Root seed, bool reuse)
            {
                Root binary = seed;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(input), ref binary);
                if (binary.GetType() != input.GetType() || ReferenceEquals(binary, seed) != reuse)
                    throw new Exception("Binary Union reuse must match the exact wire case.");
                Root json = seed;
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(input), ref json);
                if (json.GetType() != input.GetType() || ReferenceEquals(json, seed) != reuse)
                    throw new Exception("JSON Union reuse must match the exact wire case.");
            }

            private static void CheckLists<TOptions>() where TOptions : struct, ILuminPackOptions
            {
                string[] values = { null!, "", "a", "é", "\u6f22\u5b57", "abcdefgh", "12345678", "last", "extra" };
                foreach (int count in new[] { 0, 1, 7, 8, 9 })
                    Check(values[..count]);
                Check(new[] { "before", new string('\u754c', 131072), "after" });

                static void Check(string[] items)
                {
                    var expected = LuminPackSerializer.Serialize<string[], TOptions>(items);
                    var list = LuminPackSerializer.Serialize<List<string>, TOptions>(new List<string>(items));
                    if (!expected.AsSpan().SequenceEqual(list))
                        throw new Exception("List and array string framing differ for " + typeof(TOptions));
                }
            }

            public static void Check()
            {
                // Standalone tags reserve four bytes. Fixed case writers have a separate headroom contract.
                CheckShortTagWrite(null!);
                CheckShortTagWrite(new TextCase());
                CheckTruncatedCase();
                CheckCaseReuse(new SealedCase { Value = 21 }, new SealedCase(), true);
                CheckCaseReuse(new TextCase { Id = 42 }, new OpenCase(), false);
                CheckCaseReuse(new OpenCase(), new OpenDerived(), false);
                // No declared case derives from OpenLeaf, but its declaration still allows other subclasses.
                CheckCaseReuse(new OpenLeaf(), new UnlistedLeaf(), false);
                CheckLists<LuminPackDefaultOptions>();
                CheckLists<LuminPackUtf16LengthOptions>();
                CheckLists<LuminPackUtf8LengthOptions>();
                CheckLists<LuminPackUtf16VarIntOptions>();
                CheckLists<LuminPackUtf8VarIntOptions>();
                CheckLists<LuminPackUtf16TokenOptions>();
                CheckLists<LuminPackUtf8TokenOptions>();
                var text = new TextCase { Id = 42, Text = "text" };
                var ordinary = LuminPackSerializer.Serialize(text);
                var tagged = LuminPackSerializer.Serialize<Root>(text);
                if (ordinary[0] != 2 || !ordinary.AsSpan(1).SequenceEqual(tagged.AsSpan(4)))
                    throw new Exception("The Union tag must replace the object header and retain the same fields.");
                var seed = new TextCase();
                var copy = seed;
                LuminPackSerializer.Deserialize(ordinary, ref copy);
                if (!ReferenceEquals(copy, seed) || copy is not { Id: 42, Text: "text" })
                    throw new Exception("Concrete object reuse or field read changed.");
                var empty = LuminPackSerializer.Serialize<TextCase>(null!);
                if (empty is not [255] || LuminPackSerializer.Serialize<Root>(null!) is not [0, 0, 0, 0])
                    throw new Exception("Null object or Union marker changed.");
                LuminPackSerializer.Deserialize(empty, ref copy);
                if (!ReferenceEquals(copy, seed))
                    throw new Exception("A null object root discarded the seed.");
                Root[] roots =
                {
                    new SealedCase { Value = 11 },
                    new OpenCase { Value = 12 },
                    new OpenDerived { Value = 13, Extra = 14 },
                    text
                };
                foreach (Root root in roots)
                {
                    Root restored = null!;
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(root), ref restored);
                    if (restored == null || restored.GetType() != root.GetType())
                        throw new Exception("Binary case changed: " + root.GetType().Name + " -> " + (restored == null ? "null" : restored.GetType().Name));
                    string json = LuminPackSerializer.SerializeJson(root);
                    Root fromJson = null!;
                    LuminPackSerializer.DeserializeJson(json, ref fromJson);
                    if (fromJson == null || fromJson.GetType() != root.GetType())
                        throw new Exception("JSON case changed: " + root.GetType().Name + " -> " + (fromJson == null ? "null" : fromJson.GetType().Name));
                    if (root is OpenDerived && ((OpenDerived)restored).Extra != 14)
                        throw new Exception("OpenDerived payload changed.");
                    if (root is TextCase && restored is not TextCase { Id: 42, Text: "text" })
                        throw new Exception("Union payload field read changed.");
                }
                // UNKNOWN_CHECK
                HiddenRoot hidden = new HiddenCase { Value = 21 };
                HiddenRoot hiddenCopy = null!;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(hidden), ref hiddenCopy);
                if (hiddenCopy is not HiddenCase { Value: 21 })
                    throw new Exception("Hidden GetType binary dispatch failed.");
                HiddenRoot hiddenJson = null!;
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(hidden), ref hiddenJson);
                if (hiddenJson is not HiddenCase { Value: 21 })
                    throw new Exception("Hidden GetType JSON dispatch failed.");
                CheckProfiles();
            }
        }
        """;

    /// <summary>Compiles and executes the fixture with and without Unity symbols.</summary>
    /// <param name="references">Platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        Verify(references, "UnionUnityDispatch", unity: true, modern: false);
        Verify(references, "UnionStandardDispatch", unity: false, modern: false);
        Verify(references, "UnionDefaultDispatch", unity: false, modern: true);
        Console.WriteLine("Passed Unity and non-Unity dispatch, object and payload framing, root reuse, string lists and binary/JSON round trips.");
    }

    /// <summary>Verifies one generated fixture and its emitted runtime behavior.</summary>
    /// <param name="references">Platform and runtime references.</param>
    /// <param name="name">The unique compilation name.</param>
    /// <param name="unity">Whether the consuming project defines Unity symbols.</param>
    /// <param name="modern">Whether the consumer targets .NET 8 or newer.</param>
    private static void Verify(MetadataReference[] references, string name, bool unity, bool modern)
    {
        string[] symbols = unity
            ? ["NETSTANDARD2_1", "UNITY_2022_3_OR_NEWER"]
            : modern ? ["NET5_0_OR_GREATER", "NET8_0_OR_GREATER", "NET9_0_OR_GREATER"] : ["NETSTANDARD2_1"];
        var parse = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse, preprocessorSymbols: symbols);
        const string unityUnknown = """
                Root unknown = new UnknownOpen { Value = 15 };
                Root unknownCopy = null!;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(unknown), ref unknownCopy);
                if (unknownCopy is not OpenCase { Value: 15 })
                    throw new Exception("A Unity type pattern did not match a derived subtype as its case.");
                if (unknownCopy.GetType() != typeof(OpenCase))
                    throw new Exception("A Unity type pattern did not dispatch a derived subtype as its base case.");
            """;
        const string exactUnknown = """
                bool rejected = false;
                try { LuminPackSerializer.Serialize<Root>(new UnknownOpen { Value = 15 }); }
                catch (Exception) { rejected = true; }
                if (!rejected)
                    throw new Exception("A derived instance of a non-sealed case matched an exact branch.");
            """;
        string source = Source.Replace("// UNKNOWN_CHECK", unity ? unityUnknown : exactUnknown, StringComparison.Ordinal);
        var compilation = TestCompilation.Create(name, [CSharpSyntaxTree.ParseText(source, parse, "Models.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
        Require(errors.Length == 0, string.Join(Environment.NewLine, errors));
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees);
        Require(generated.Contains("StorageProfile<TLuminProfile>.ReserveNativeSpans", StringComparison.Ordinal) == unity &&
            generated.Contains("GeneratedLookup<T, TOptions>.Key", StringComparison.Ordinal) == unity &&
            generated.Contains("GeneratedLookup<T, TOptions>.Position.Slot", StringComparison.Ordinal) == unity,
            "Only Unity should cache closed profile decisions, formatter keys and table indices.");
        Require(generated.Contains("as global::SealedCase", StringComparison.Ordinal) == unity &&
            generated.Contains("AsExact<global::OpenLeaf>", StringComparison.Ordinal),
            "Only sealed Unity cases can use an assignability check for reuse.");
        Require(generated.Contains("Read<uint>(ref tagCursor)", StringComparison.Ordinal) == unity &&
            generated.Contains("Write(ref tagCursor,", StringComparison.Ordinal) == unity,
            "Only Unity should read and write through the captured Union tag address.");
        Require(generated.Contains("StringListProfile<TOptions>.Utf16Length", StringComparison.Ordinal) == unity,
            "The direct short string list writer must be confined to Unity.");
        if (unity)
        {
            Require(!generated.Contains("typeof(TLuminFraming)", StringComparison.Ordinal),
                "Unity retained a runtime framing comparison in a binary record.");
            Require(generated.Contains("value is global::SealedCase", StringComparison.Ordinal) &&
                generated.Contains("value is global::OpenCase", StringComparison.Ordinal) &&
                generated.Contains("value is global::OpenDerived", StringComparison.Ordinal) &&
                generated.Contains("value is global::HiddenCase", StringComparison.Ordinal),
                "Unity missed a Union type pattern.");
            Require(generated.IndexOf("value is global::OpenDerived", StringComparison.Ordinal) <
                generated.IndexOf("value is global::OpenCase", StringComparison.Ordinal),
                "Unity did not place a derived Union case before its base case.");
            Require(!generated.Contains("GetType() == typeof(global::SealedCase)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::OpenCase)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::OpenDerived)", StringComparison.Ordinal) &&
                !generated.Contains("GetType() == typeof(global::HiddenCase)", StringComparison.Ordinal),
                "Unity retained a GetType comparison for a Union case.");
            Require(!generated.Contains("object caseValue = value;", StringComparison.Ordinal),
                "Unity retained a hidden GetType receiver for an all-pattern Union.");
        }
        else
        {
            Require(generated.Contains("typeof(TLuminFraming)", StringComparison.Ordinal),
                "Non-Unity records lost their shared framing implementation.");
            foreach (string sealedCase in new[] { "SealedCase", "OpenCase", "OpenDerived", "TextCase" })
                Require(generated.Contains("GetType() == typeof(global::" + sealedCase + ")", StringComparison.Ordinal),
                    "Non-Unity lost the exact comparison for " + sealedCase + ".");
            Require(generated.Contains("object caseValue = value;", StringComparison.Ordinal) &&
                generated.Contains("caseValue.GetType() == typeof(global::HiddenCase)", StringComparison.Ordinal),
                "Non-Unity lost the hidden GetType receiver.");
            Require(!generated.Contains("value is global::SealedCase", StringComparison.Ordinal),
                "Non-Unity changed to a type pattern for a sealed Union case.");
        }
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
    }

    /// <summary>Reports a failed Union dispatch contract.</summary>
    /// <param name="condition">The required invariant.</param>
    /// <param name="message">The failure detail.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
