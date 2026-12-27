extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks the optional staged commit and the original publication path with a retained Next driver.</summary>
internal static class SerializerStableStringDictionaryRegression
{
    /// <summary>Removes and restores the runtime capability without changing the consumer source.</summary>
    /// <param name="references">The runtime and framework assemblies for the test compilation.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        var compilation = CSharpCompilation.Create("StagedDictionary",
            [CSharpSyntaxTree.ParseText(Source, parse, "StagedDictionary.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var previous = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryCommitStableStringKeys")));
        var noJsonBuilder = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadPreparedJsonStringMap")));
        var noFrozenBuilder = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadPreparedFrozenJsonMap")));
        var noJsonRefill = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryRefillJsonStringMap")));
        var noCapacity = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "GetObjectCapacityHint")));
        var noSeededName = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "ReadJsonDictionaryKey")));
        var noJsonEntries = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "CanScanSparseDictionary")));
        var noIntegerPair = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.TryWriteIntegerKeyProperty")));
        var noIntegerWrites = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.TryWriteIntegerKeyProperty",
                "LuminPackJsonWriter.TryWriteIntegerPropertyName")));
        var noPropertyWrite = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.TryWriteStringKeyProperty")));
        var noTextPair = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "ReadJsonTextProperty")));
        var noProperty = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadCompactProperty")));
        var noIntegerPrefix = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "ReadJsonIntegerPrefix")));
        var noIntegerPopulate = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryPopulateJsonIntegerKeys")));
        var noIntegerCommit = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryCommitStableIntegerKeys")));
        var noIntegerHead = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadIntegerProperty")));
        var noIntegerReaders = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadIntegerProperty",
                "LuminPackJsonReader.TryReadIntegerPropertyName")));
        var noIntegerName = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadIntegerPropertyName")));
        var noFreshMap = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "ReadFreshStringMap")));
        var noPayloadMap = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadFreshPayloadMap")));
        var noJsonPayload = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadFreshJsonPayloadMap")));
        var noFrozenJsonPayload = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadPreparedJsonPayloadMap")));
        var noFrozenPayload = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryReadPreparedPayloadMap")));
        var noMapRecord = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "TryAllocateStringMapRecord")));
        var noPayloadWindow = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
            FrameworkRuntimeMetadata.WithoutMethods(path, "WriteReservedUtf16Record")));
        string? transcript = null;
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        foreach (var input in new[] { compilation, previous, noJsonBuilder, noFrozenBuilder, noJsonRefill, noCapacity, noProperty, noSeededName, noJsonEntries, noIntegerPair, noIntegerWrites, noPropertyWrite, noTextPair, noIntegerPrefix, noIntegerPopulate, noIntegerCommit, noIntegerHead, noIntegerReaders, noIntegerName, noFreshMap, noPayloadMap, noJsonPayload, noFrozenJsonPayload, noFrozenPayload, noMapRecord, noPayloadWindow, compilation })
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            using var stream = new MemoryStream();
            var emit = output.Emit(stream);
            if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                    .Where(item => item.Severity == DiagnosticSeverity.Error)));

            string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()));
            bool expected = input != previous;
            if (generated.Contains("var capturedKey = slot.Key;", StringComparison.Ordinal) != (input != noJsonEntries) ||
                generated.Contains(".TryAllocateStringMapRecord(value)", StringComparison.Ordinal) != (input != noMapRecord) ||
                generated.Contains(".TryReadFreshPayloadMap<", StringComparison.Ordinal) != (input != noPayloadMap) ||
                generated.Contains(".TryReadFreshJsonPayloadMap<global::PlainEntry, JsonMapValueReader, TLuminProfile>", StringComparison.Ordinal) != (input != noJsonPayload) ||
                generated.Contains(".TryReadPreparedJsonPayloadMap<", StringComparison.Ordinal) != (input != noFrozenJsonPayload) ||
                generated.Contains(".TryReadPreparedPayloadMap<", StringComparison.Ordinal) != (input != noFrozenPayload) ||
                generated.Contains("TryWritePayloadEntries(ref operationState, map)", StringComparison.Ordinal) != (input != noPayloadWindow) ||
                generated.Contains("WriteAtBoundary(scoped ref LuminPackWriter operationState, string? key, global::Entry ", StringComparison.Ordinal) ||
                !generated.Contains("key = operationState.Read<TLuminProfile>((string?)null)!;", StringComparison.Ordinal) ||
                !generated.Contains("itemValue = operationState.Read<TLuminProfile>((string?)null)!;", StringComparison.Ordinal) ||
                generated.Contains(".ReadFreshStringMap<int, TLuminProfile>", StringComparison.Ordinal) != (input != noFreshMap) ||
                generated.Contains(".ReadFreshStringMap<string, TLuminProfile>", StringComparison.Ordinal) != (input != noFreshMap) ||
                generated.Contains(".TryReadPreparedFrozenJsonMap<string, TLuminProfile>(ref reader, staged)", StringComparison.Ordinal) != (input != noFrozenBuilder) ||
                generated.Contains(".TryReadPreparedJsonStringMap<int, TLuminProfile>(ref reader, value, false)", StringComparison.Ordinal) != (input != noJsonBuilder) ||
                generated.Contains(".TryReadPreparedJsonStringMap<string, TLuminProfile>(ref reader, staged, true)", StringComparison.Ordinal) != (input != noJsonBuilder) ||
                generated.Contains(".TryRefillJsonStringMap<int, TLuminProfile>", StringComparison.Ordinal) != (expected && input != noJsonRefill) ||
                generated.Contains(".TryReadCompactProperty<", StringComparison.Ordinal) != (input != noProperty) ||
                generated.Contains(".ReadJsonDictionaryKey<TLuminProfile>(", StringComparison.Ordinal) != (input != noSeededName) ||
                generated.Contains(".TryWriteStringKeyProperty<TLuminProfile>(", StringComparison.Ordinal) != (input != noPropertyWrite) ||
                generated.Contains(".ReadJsonTextProperty<TLuminProfile>(", StringComparison.Ordinal) != (input != noTextPair) ||
                generated.Contains(".ReadJsonIntegerPrefix<TLuminProfile,", StringComparison.Ordinal) !=
                    (input != noIntegerPrefix && input != noCapacity && input != noIntegerHead && input != noIntegerReaders) ||
                generated.Contains(".TryPopulateJsonIntegerKeys(value, entries, count)", StringComparison.Ordinal) != (input != noIntegerPopulate) ||
                generated.Contains(".TryCommitStableIntegerKeys(value, entries, count)", StringComparison.Ordinal) != (input != noIntegerCommit) ||
                generated.Contains(".TryWriteIntegerKeyProperty<TLuminProfile,", StringComparison.Ordinal) !=
                    (input != noIntegerPair && input != noIntegerWrites) ||
                generated.Contains(".TryWriteIntegerPropertyName<TLuminProfile,", StringComparison.Ordinal) != (input != noIntegerWrites) ||
                generated.Contains(".TryReadIntegerProperty<TLuminProfile, int>", StringComparison.Ordinal) !=
                    (input != noIntegerHead && input != noIntegerReaders) ||
                generated.Contains(".TryReadIntegerPropertyName<TLuminProfile, int>", StringComparison.Ordinal) !=
                    (input != noIntegerName && input != noIntegerReaders) ||
                generated.Contains(".GetObjectCapacityHint<", StringComparison.Ordinal) != (input != noCapacity) ||
                generated.Contains(".TryCommitStableStringKeys(value, entries, count)", StringComparison.Ordinal) != expected ||
                generated.Contains(".TryCommitStableStringKeys(destination, items, count)", StringComparison.Ordinal) != expected ||
                generated.Contains(".TryCommitStableStringKeys(value, pairs, length)", StringComparison.Ordinal) != expected ||
                generated.Contains(".TryGetDenseDictionaryView(seedSource, out var slots)", StringComparison.Ordinal) != expected ||
                !generated.Contains("destination.Add(slot.Key, slot.Value)", StringComparison.Ordinal) ||
                !generated.Contains("value.Add(pair.Key, pair.Value)", StringComparison.Ordinal) ||
                !generated.Contains("value.TryGetValue(key, out var existing)", StringComparison.Ordinal))
                throw new InvalidOperationException("The staged string dictionary did not follow the referenced Core or lost its fallback.");

            var calls = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Calls")!;
            calls.GetMethod("CheckLimitedMap")!.Invoke(null, null);
            string actual = (string)calls.GetMethod("PropertyTranscript")!.Invoke(null, null)!;
            transcript ??= actual;
            if (!actual.Contains("key=1", StringComparison.Ordinal) || actual != transcript)
                throw new InvalidOperationException("The fresh property loop changed the cursor, failure or published dictionary.");
        }
        VerifyWriteWindows(references, parse, path, original);
        Console.WriteLine("Verified staged dictionary publication, mixed write windows and older Core fallback.");
    }

    /// <summary>Removes either the dense layout probe or cursor publication API in isolation.</summary>
    /// <param name="references">The consumer references.</param>
    /// <param name="parse">The Next parse configuration.</param>
    /// <param name="path">The referenced runtime path.</param>
    /// <param name="original">The unmodified Core reference.</param>
    private static void VerifyWriteWindows(MetadataReference[] references, CSharpParseOptions parse, string path, MetadataReference original)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            using LuminPack.Utility;

            [LuminPackable]
            public sealed class Container
            {
                public Dictionary<int, long> Raw = new();
                // Shared owners with JSON operations also need the same key parser.
                public Dictionary<int, short> OtherRaw = new();
                public Dictionary<int, string> Text = new();
                public Dictionary<string, int> Keys = new();
                public Dictionary<short, string> ShortText = new();
                public Dictionary<long, string> LongText = new();
                public Dictionary<string, short> ShortKeys = new();
                public Dictionary<string, long> LongKeys = new();
            }

            public static class Calls
            {
                public static void RoundTrip()
                {
                    CheckTextKeys();
                    CheckTextPairs();
                    var input = new Container();
                    input.Raw.Add(7, -1);
                    input.OtherRaw.Add(int.MinValue, 81);
                    input.Text.Add(3, "entry");
                    input.Keys.Add("key", 8);
                    input.ShortText.Add(-2, "short");
                    input.LongText.Add(long.MaxValue, "long");
                    input.ShortKeys.Add("short", -4);
                    input.LongKeys.Add("long", long.MinValue);
                    var bytes = LuminPackSerializer.Serialize(input);
                    var result = new Container();
                    LuminPackSerializer.Deserialize(bytes, ref result);
                    if (result.Raw[7] != -1 || result.OtherRaw[int.MinValue] != 81 ||
                        result.Text[3] != "entry" || result.Keys["key"] != 8)
                        throw new Exception("A forwarded dictionary member changed.");
                    input.Raw.Add(13, 14);
                    input.Text.Add(11, "kept");
                    input.Raw.Remove(7);
                    input.Text.Remove(3);
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(input), ref result);
                    if (!input.Raw.SequenceEqual(result.Raw) || !input.Text.SequenceEqual(result.Text))
                        throw new Exception("A sparse raw or text entry changed.");
                    if (result.ShortText[-2] != "short" || result.LongText[long.MaxValue] != "long" ||
                        result.ShortKeys["short"] != -4 || result.LongKeys["long"] != long.MinValue)
                        throw new Exception("Shared text pair writers lost a closed key or value.");
                }

                private static void CheckTextPairs()
                {
                    var pairs = new Dictionary<string, string>
                    {
                        [""] = null, ["latin-1"] = "caf\u00E9", ["\u6771\u4EAC"] = "\u5357\u4EAC",
                        ["before growth"] = new string('\u03BB', 40000), ["tail"] = ""
                    };
                    byte[] expected = BitConverter.GetBytes(pairs.Count).Concat(pairs.SelectMany(pair =>
                        LuminPackSerializer.Serialize(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();
                    using var output = new LuminBufferWriter(true);
                    if (!LuminPackSerializer.Serialize(pairs).SequenceEqual(expected))
                        throw new Exception("An allocating string map lost its prefix or continuation.");
                    LuminPackSerializer.Serialize(in pairs, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A dense string pair crossed a growth boundary with the wrong cursor.");
                    output.ResetWrittenCount();
                    LuminPackSerializer.Serialize<Dictionary<string, string>, LuminPackDefaultOptions>(pairs, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A reserved string pair changed a null or text record.");
                    var utf8 = LuminPackSerializer.Serialize<Dictionary<string, string>, LuminPackUtf8LengthOptions>(pairs);
                    if (!utf8.SequenceEqual(BitConverter.GetBytes(pairs.Count).Concat(pairs.SelectMany(pair =>
                        LuminPackSerializer.Serialize<string, LuminPackUtf8LengthOptions>(pair.Key)
                            .Concat(LuminPackSerializer.Serialize<string, LuminPackUtf8LengthOptions>(pair.Value))))))
                        throw new Exception("A dense string pair ignored its UTF-8 profile.");

                    var byCode = pairs.Values.Select((text, index) => (text, index)).ToDictionary(x => -x.index, x => x.text);
                    expected = BitConverter.GetBytes(byCode.Count).Concat(byCode.SelectMany(pair =>
                        BitConverter.GetBytes(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();
                    using var small = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in byCode, small);
                    if (!small.GetSpan().SequenceEqual(expected))
                        throw new Exception("A raw key must remain adjacent to its nullable value across growth.");
                    output.ResetWrittenCount();
                    LuminPackSerializer.Serialize(in byCode, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A dense raw key or nullable string value changed.");
                    var codes = LuminPackSerializer.Serialize<Dictionary<int, string>, LuminPackUtf8LengthOptions>(byCode);
                    if (!codes.SequenceEqual(BitConverter.GetBytes(byCode.Count).Concat(byCode.SelectMany(pair =>
                        BitConverter.GetBytes(pair.Key).Concat(LuminPackSerializer.Serialize<string, LuminPackUtf8LengthOptions>(pair.Value))))))
                        throw new Exception("A raw key must retain the selected string profile.");
                }

                private static void CheckTextKeys()
                {
                    var map = new Dictionary<string, long>
                    {
                        [""] = -1, ["abcdefgh"] = long.MinValue, ["\u03BB"] = 1234,
                        [new string('x', 16384)] = 17, ["after growth"] = long.MaxValue
                    };
                    var expected = BitConverter.GetBytes(map.Count).Concat(map.SelectMany(pair =>
                        LuminPackSerializer.Serialize(pair.Key).Concat(BitConverter.GetBytes(pair.Value)))).ToArray();
                    using var writer = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in map, writer);
                    if (!writer.GetSpan().SequenceEqual(expected))
                        throw new Exception("A growing string-key dictionary lost its prefix or raw value.");
                    writer.ResetWrittenCount();
                    LuminPackSerializer.Serialize<Dictionary<string, long>, LuminPackDefaultOptions>(map, writer);
                    if (!writer.GetSpan().SequenceEqual(expected))
                        throw new Exception("A retained string-key dictionary changed its default profile.");
                    var destination = map.ToDictionary(pair => new string(pair.Key.ToCharArray()), _ => -17L);
                    var seeds = destination.Keys.ToArray();
                    var before = destination.GetEnumerator();
                    bool failed = false;
                    try { LuminPackSerializer.Deserialize(expected.AsSpan(0, expected.Length - 1), ref destination); }
                    catch (Exception) { failed = true; }
                    if (!failed || destination.Values.Any(item => item != -17) || !before.MoveNext())
                        throw new Exception("A truncated refill published a staged scalar or invalidated the dictionary.");
                    LuminPackSerializer.Deserialize(expected, ref destination);
                    if (!destination.SequenceEqual(map) || !destination.Keys.Zip(seeds, ReferenceEquals).All(same => same))
                        throw new Exception("A dense refill lost values or replaced equal key identities.");
                    var changed = new Dictionary<string, long>(map);
                    changed.Remove("abcdefgh");
                    changed.Add("different", 29);
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref destination);
                    if (!destination.SequenceEqual(changed))
                        throw new Exception("A changed staged key did not rebuild the dictionary in wire order.");
                    byte[] utf8 = LuminPackSerializer.Serialize<Dictionary<string, long>, LuminPackUtf8LengthOptions>(map);
                    if (!utf8.SequenceEqual(BitConverter.GetBytes(map.Count).Concat(map.SelectMany(pair =>
                            LuminPackSerializer.Serialize<string, LuminPackUtf8LengthOptions>(pair.Key)
                                .Concat(BitConverter.GetBytes(pair.Value))))))
                        throw new Exception("A UTF-8 dictionary used a UTF-16 reservation.");
                    map.Remove("abcdefgh");
                    var copy = LuminPackSerializer.Deserialize<Dictionary<string, long>>(LuminPackSerializer.Serialize(map));
                    if (!map.SequenceEqual(copy))
                        throw new Exception("A removed dictionary entry reached the string-key loop.");
                }

                public static void Write(IDictionary<int, string> mutable, IReadOnlyDictionary<string, long> view)
                {
                    LuminPackSerializer.Serialize(mutable);
                    LuminPackSerializer.Serialize(view);
                }
            }
            """;
        var compilation = CSharpCompilation.Create("MixedDictionary",
            [CSharpSyntaxTree.ParseText(source, parse, "MixedDictionary.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        foreach (var omitted in new[] { "", "TryGetDenseDictionaryView", "CommitRecords", "WriteReservedUtf16Record", "TryPopulateRawDictionary", "CanScanSparseDictionary", "" })
        {
            var input = omitted.Length == 0 ? compilation : compilation.ReplaceReference(original,
                MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, omitted)));
            driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            using var stream = new MemoryStream();
            var emit = output.Emit(stream);
            if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                    .Where(item => item.Severity == DiagnosticSeverity.Error)));

            string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()));
            bool dense = omitted != "TryGetDenseDictionaryView";
            bool fullWindow = omitted is "" or "TryPopulateRawDictionary" or "CanScanSparseDictionary";
            bool sparse = dense && omitted != "CanScanSparseDictionary";
            if (generated.Contains(".CanScanSparseDictionary()", StringComparison.Ordinal) != sparse ||
                generated.Contains("WriteSparseWindow<TLuminProfile>(", StringComparison.Ordinal) != sparse ||
                !generated.Contains("WriteSparse<TLuminProfile>(", StringComparison.Ordinal))
                throw new InvalidOperationException("A sparse dictionary lost its layout guard or fallback after hiding " + omitted + ".");
            if (generated.Contains(".TryPopulateRawDictionary(", StringComparison.Ordinal) != (omitted != "TryPopulateRawDictionary") ||
                !generated.Contains(".TryExpandDenseRawPairs(", StringComparison.Ordinal))
                throw new InvalidOperationException("A raw dictionary lost its optional bucket builder or its expansion fallback.");
            if (omitted.Length == 0)
            {
                var methods = driver.GetRunResult().GeneratedTrees.SelectMany(tree =>
                    tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
                var readers = methods.Where(method => method.Body?.ToString().Contains(".TryPopulateRawDictionary(", StringComparison.Ordinal) == true).ToArray();
                if (!readers.Any(method => method.Parent is TypeDeclarationSyntax { TypeParameterList: not null }) ||
                    readers.Any(method => !method.AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal)))
                    throw new InvalidOperationException("A shared integer dictionary reader lost its inline entry.");
                foreach (string helper in new[] { "ReadViaAdd", "BuildRawEntries" })
                {
                    var fallbacks = methods.Where(method => method.Identifier.ValueText == helper).ToArray();
                    if (fallbacks.Length == 0 || fallbacks.Any(method =>
                            !method.AttributeLists.ToString().Contains("NoInlining", StringComparison.Ordinal)))
                        throw new InvalidOperationException("The dictionary fallback must stay out of line: " + helper);
                }
            }
            if (generated.Contains("slotView._comparer is null", StringComparison.Ordinal) != dense ||
                generated.Contains("ReadOtherSlots(ref reader, destination, count, matched)", StringComparison.Ordinal) != dense ||
                !generated.Contains("ReferenceEquals(value.Comparer", StringComparison.Ordinal))
                throw new InvalidOperationException("The raw slot prefix lost its comparer or layout guard after hiding " + omitted + ".");
            if (generated.Contains("WriteTextTail<TLuminProfile>(ref writer, ref cursor,", StringComparison.Ordinal) != fullWindow ||
                generated.Contains(".WriteReservedUtf16Record(ref cursor, key)", StringComparison.Ordinal) != fullWindow ||
                generated.Contains("width += LuminPackWriter.WriteReservedUtf16Record(", StringComparison.Ordinal) != fullWindow ||
                generated.Contains("ReadDenseValues<TLuminProfile>(ref operationState, view, items, count)", StringComparison.Ordinal) !=
                    (omitted != "TryGetDenseDictionaryView") ||
                generated.Contains("TryWriteDense(ref operationState, dictionary)", StringComparison.Ordinal) !=
                    (fullWindow || omitted == "WriteReservedUtf16Record") ||
                !generated.Contains("WriteKnown(ref operationState,", StringComparison.Ordinal) ||
                !generated.Contains("WriteInterface(ref operationState,", StringComparison.Ordinal))
                throw new InvalidOperationException("A mixed interface writer lost its layout or cursor gate after hiding " + omitted + ".");
            System.Reflection.Assembly.Load(stream.ToArray()).GetType("Calls")!.GetMethod("RoundTrip")!.Invoke(null, null);
        }
    }

    private const string Source = """
        using System.Collections.Frozen;
        using System.Collections.Generic;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        using Strict = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions,
            LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

        [LuminPackable]
        public sealed class PlainEntry
        {
            public int Number;
            public string Text;
            public List<int> Values;
        }

        [LuminPackable]
        public sealed class Entry
        {
            public int Number;
            public string Text;
            [LuminPackOnDeserialized] public void After() { }
        }

        [LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
        public sealed class BoundedMap
        {
            public Dictionary<string, string> Map;
        }

        [LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
        public sealed class BoundedObjects
        {
            public Dictionary<string, Entry> Items;
            public FrozenDictionary<string, Entry> Frozen;
        }

        public static class Calls
        {
            public static void CheckLimitedMap()
            {
                var integerMap = LuminPackSerializer.DeserializeJson<Dictionary<int, int>>("{\"-2147483648\":3,\"1\":1,\"\\u0031\":2}");
                if (integerMap.Count != 2 || integerMap[int.MinValue] != 3 || integerMap[1] != 2)
                    throw new System.Exception("A JSON integer key changed sign or lost the last duplicate.");
                if (LuminPackSerializer.SerializeJson(integerMap) != "{\"-2147483648\":3,\"1\":2}" ||
                    LuminPackSerializer.SerializeJson(new Dictionary<ushort, bool> { [7] = true }) != "{\"7\":true}")
                    throw new System.Exception("JSON integer key writers changed the property format.");
                const string keys = "{\"1\":12,\"2\":13,\"3\":14,\"4\":15,\"5\":16,\"6\":17,\"7\":18,\"8\":19}";
                var wide = new Dictionary<int, long>(8) { [0] = 1 };
                var narrow = new Dictionary<int, short>(8) { [0] = 1 };
                LuminPackSerializer.DeserializeJson(keys, ref wide);
                LuminPackSerializer.DeserializeJson(keys, ref narrow);
                if (wide.Count != 8 || narrow.Count != 8 || wide[8] != 19 || narrow[8] != 19)
                    throw new System.Exception("A shared integer dictionary lost a changed key.");
                var oldMap = integerMap;
                LuminPackSerializer.DeserializeJson("{\"-2147483648\":4,\"1\":5}", ref integerMap);
                if (!object.ReferenceEquals(oldMap, integerMap) || integerMap[int.MinValue] != 4 || integerMap[1] != 5)
                    throw new System.Exception("A JSON integer refill changed the destination or lost a staged value.");
                var textPairs = LuminPackSerializer.DeserializeJson<FrozenDictionary<string, string>>("{\"x\":\"a\",\"b\":\"b\\n\",\"c\":null}");
                if (textPairs.Count != 3 || textPairs["b"] != "b\n" || textPairs["c"] != null)
                    throw new System.Exception("The JSON property loop lost a string, escape or null.");
                var pairs = new Dictionary<string, string> { [""] = null, ["caf\u00e9"] = "value", ["\u03bb"] = "\u6771\u4eac" };
                var plainPairs = LuminPackSerializer.Serialize(pairs);
                var fresh = LuminPackSerializer.Deserialize<Dictionary<string, string>>(plainPairs);
                var utf8 = LuminPackSerializer.Serialize<Dictionary<string, string>, LuminPackUtf8LengthOptions>(pairs);
                var alternate = LuminPackSerializer.Deserialize<Dictionary<string, string>, LuminPackUtf8LengthOptions>(utf8);
                if (!System.Linq.Enumerable.SequenceEqual(pairs, fresh) || !System.Linq.Enumerable.SequenceEqual(pairs, alternate))
                    throw new System.Exception("A fresh dictionary changed a string pair or its insertion order.");
                var retained = fresh["caf\u00e9"];
                LuminPackSerializer.Deserialize(plainPairs, ref fresh);
                if (!object.ReferenceEquals(retained, fresh["caf\u00e9"]))
                    throw new System.Exception("Refilling an existing dictionary discarded an equal string value.");
                Dictionary<string, string> partial = null;
                bool truncated = false;
                try { LuminPackSerializer.Deserialize(plainPairs[..^1], ref partial); }
                catch (System.Exception) { truncated = true; }
                if (!truncated || partial != null)
                    throw new System.Exception("A fresh dictionary published an incomplete final value.");

                var entries = new Dictionary<string, PlainEntry> { ["first"] = new PlainEntry { Values = new List<int>() },
                    ["removed"] = null, ["end"] = null };
                entries.Remove("removed");
                var payloads = new Dictionary<string, PlainEntry>();
                for (int i = 0; i < 16; ++i)
                    payloads.Add("item-" + i, new PlainEntry { Number = i, Text = "name", Values = new List<int> { i } });
                if (LuminPackSerializer.SerializeJson(pairs) != "{\"\":null,\"caf\u00e9\":\"value\",\"\u03bb\":\"\u6771\u4eac\"}")
                    throw new System.Exception("A string property changed dictionary order or null handling.");
                var numbers = new Dictionary<string, int> { ["first"] = 7, ["next"] = 1234 };
                if (LuminPackSerializer.SerializeJson(numbers) != "{\"first\":7,\"next\":1234}")
                    throw new System.Exception("A string property changed integer framing.");
                string jsonPayloads = LuminPackSerializer.SerializeJson(payloads);
                for (int i = 0; i < 4; ++i)
                {
                    var frozenPayload = LuminPackSerializer.DeserializeJson<FrozenDictionary<string, PlainEntry>>(jsonPayloads);
                    if (frozenPayload.Count != payloads.Count || frozenPayload["item-7"].Number != 7 || frozenPayload["item-5"].Values[0] != 5)
                        throw new System.Exception("Incorrect frozen JSON payload map.");
                    var decoded = LuminPackSerializer.DeserializeJson<Dictionary<string, PlainEntry>>(jsonPayloads);
                    if (decoded.Count != payloads.Count || decoded["item-7"].Number != 7 || decoded["item-15"].Values[0] != 15)
                        throw new System.Exception("A JSON object dictionary lost an entry or selected the wrong value reader.");
                }
                var direct = LuminPackSerializer.Serialize(entries);
                if (!System.Linq.Enumerable.SequenceEqual(direct, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, PlainEntry>>(entries)))
                    throw new System.Exception("The interface and concrete object pairs diverged.");
                foreach (bool longKeys in new[] { false, true })
                {
                    var items = new Dictionary<string, Entry>();
                    for (int i = 0; i < 12; ++i)
                        items.Add((longKeys ? "exceeds-" : "k") + i, new Entry { Number = i, Text = longKeys ? "ok" : "long text" });
                    var ordinary = LuminPackSerializer.Serialize(items);
                    for (int i = 0; i < 5; ++i)
                    {
                        var roundTrip = LuminPackSerializer.Deserialize<Dictionary<string, Entry>>(ordinary);
                        foreach (var pair in items)
                            if (roundTrip[pair.Key].Text != pair.Value.Text || roundTrip[pair.Key].Number != pair.Value.Number)
                                throw new System.Exception("A fresh object dictionary lost a key or a value.");
                    }
                    var frozen = LuminPackSerializer.Deserialize<FrozenDictionary<string, Entry>>(ordinary);
                    foreach (var pair in items)
                        if (frozen[pair.Key].Text != pair.Value.Text || frozen[pair.Key].Number != pair.Value.Number)
                            throw new System.Exception("A frozen object map lost a key or a value.");
                    var limited = LuminPackSerializer.Serialize(new BoundedObjects { Frozen = frozen });
                    bool accepted = true;
                    try { _ = LuminPackSerializer.Deserialize<BoundedObjects>(limited); }
                    catch (System.IO.InvalidDataException) { accepted = false; }
                    if (accepted) throw new System.Exception("A frozen object map skipped an enclosing text limit.");
                    var constrained = LuminPackSerializer.Serialize(new BoundedObjects { Items = items });
                    bool rejected = false;
                    try { _ = LuminPackSerializer.Deserialize<BoundedObjects>(constrained); }
                    catch (System.Exception) { rejected = true; }
                    if (!rejected) throw new System.Exception("A fresh object dictionary skipped an enclosing text limit.");
                    var map = new Dictionary<string, string>();
                    for (int i = 0; i < 12; ++i)
                        map.Add((longKeys ? "exceeds-" : "k") + i, longKeys ? "ok" : "long value");
                    var plain = LuminPackSerializer.Serialize(map);
                    if (!System.Linq.Enumerable.SequenceEqual(plain, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, string>>(map)))
                        throw new System.Exception("The read-only dictionary entry changed the counted string pairs.");
                    for (int i = 0; i < 5; ++i)
                        _ = LuminPackSerializer.Deserialize<Dictionary<string, string>>(plain);
                    var bytes = LuminPackSerializer.Serialize(new BoundedMap { Map = map });
                    try { _ = LuminPackSerializer.Deserialize<BoundedMap>(bytes); }
                    catch (System.Exception) { continue; }
                    throw new System.Exception("An ordered dictionary skipped the key or value length limit.");
                }
            }

            public static string PropertyTranscript()
            {
                var log = new System.Text.StringBuilder();
                string[] endings = {
                    "}", ",\"key\":2}", ",\"\\u006bey\":-3}", ",\"\":-2147483648}",
                    ",\n    \"long name past the first block\": 2147483647}", ",\"\u03bb\":17}",
                    ",\"a\":01}", ",\"a\":", ",\"a\": }", ",\"a\":-2147483649}",
                    ",\"a\":false}", ",\"bad\\q\":5}", ",\"a\" \t:0}", ",\"a\": [0]}",
                    ",\"a\":1.3}", ",\"a\":1]", ",\"a\":2,}", ",", " \"new\":3}"
                };
                foreach (string suffix in endings)
                {
                    System.ReadOnlySpan<byte> bytes = System.Text.Encoding.UTF8.GetBytes("{\"key\":1" + suffix);
                    var reader = new LuminPack.Core.LuminPackJsonReader(ref bytes, new LuminPackReaderOptionalState());
                    Dictionary<string, int> map = null;
                    try { LuminPackSerializer.DeserializeJson<Dictionary<string, int>, Strict>(ref reader, ref map); }
                    catch (System.Exception e) { log.Append(e.GetType().FullName); }
                    log.AppendLine($"{reader.Position},{reader.Depth},{reader.GrammarState},{reader.CurrentTokenType}");
                    if (map != null)
                        foreach (var pair in map) log.AppendLine($"{pair.Key}={pair.Value}");
                    reader.OptionState.Reset();
                }
                return log.ToString();
            }

            public static void ReadJson(string json, ref Dictionary<string, int> numbers, ref IDictionary<string, string> mutable,
                ref IReadOnlyDictionary<string, long> view, ref SortedList<string, string> list)
            {
                LuminPackSerializer.DeserializeJson(json, ref numbers);
                LuminPackSerializer.DeserializeJson(json, ref mutable);
                LuminPackSerializer.DeserializeJson(json, ref view);
                LuminPackSerializer.DeserializeJson(json, ref list);
            }

            public static void Read(byte[] bytes, ref Dictionary<string, int> numbers,
                ref Dictionary<string, string> text, ref Dictionary<string, Entry> objects)
            {
                LuminPackSerializer.Deserialize(bytes, ref numbers);
                LuminPackSerializer.Deserialize(bytes, ref text);
                LuminPackSerializer.Deserialize(bytes, ref objects);
            }
        }
        """;
}
