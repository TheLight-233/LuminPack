extern alias ModelBasedAnalyzer;

using System.Reflection;
using LuminPack.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextInputGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

internal static partial class SerializerCompiledOptionRegression
{
    /// <summary>Executes only the untrusted-input read-site check contracts.</summary>
    /// <param name="references">The actual framework and runtime references.</param>
    internal static void VerifyInputFacts(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER"]);
        VerifyInputFacts(parse, references);
        VerifyNextInputLimits(parse.WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]), references);
    }

    /// <summary>Checks frozen read-site limits, recursive depth counting and retained-driver invalidation in both emission tiers.</summary>
    /// <param name="parse">The supported consuming language and framework.</param>
    /// <param name="references">The current runtime metadata.</param>
    private static void VerifyInputFacts(CSharpParseOptions parse, MetadataReference[] references)
    {
        const string source = """
            using System;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [LuminPackable, LuminPackOption(UntrustedData=true, MaxDepth=4, MaxCollectionLength=8)]
            public class ProofRoot { public ProofChild Child; }
            [LuminPackable]
            public class ProofChild { public int Number; public bool Flag; public bool[] Bits = Array.Empty<bool>(); }
            [LuminPackable]
            public class TrustedTwin { public ProofChild Child; }
            public static class Entry
            {
                public static void Check()
                {
                    var value = new ProofRoot { Child = new ProofChild { Number=17, Flag=true, Bits=new[] { true, false, true } } };
                    byte[] bytes = LuminPackSerializer.Serialize(value);
                    if (!bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize(new TrustedTwin { Child = value.Child })))
                        throw new Exception("Untrusted records changed the ordinary wire.");
                    ProofRoot copy = null;
                    if (LuminPackSerializer.Deserialize(bytes, ref copy) != bytes.Length || copy.Child.Number != 17 ||
                        !copy.Child.Flag || copy.Child.Bits.Length != 3 || copy.Child.Bits[1])
                        throw new Exception("Read-site checks changed the original read.");
                    // Root marker, child marker, Number, Flag, Bits count, Bits.
                    foreach (int offset in new[] { 1, 6, 12 })
                    {
                        byte[] forged = (byte[])bytes.Clone();
                        forged[offset] = offset == 1 ? (byte)0 : (byte)2;
                        ProofRoot target = new ProofRoot();
                        bool rejected = false;
                        try { LuminPackSerializer.Deserialize(forged, ref target); }
                        catch (System.IO.InvalidDataException) { rejected = true; }
                        if (!rejected || target.Child != null)
                            throw new Exception("A nested record bypassed its checks or was published after a failure.");
                    }
                    var previous = copy.Child;
                    LuminPackSerializer.Deserialize(bytes, ref copy);
                    if (!ReferenceEquals(previous, copy.Child)) throw new Exception("The checked child stopped reusing its original instance.");
                    value.Child.Bits = new bool[9];
                    bool oversized = false;
                    try { LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(value), ref copy); }
                    catch (System.IO.InvalidDataException) { oversized = true; }
                    if (!oversized) throw new Exception("The frozen collection limit was bypassed.");
                    value.Child = null;
                    bytes = LuminPackSerializer.Serialize(value);
                    copy = new ProofRoot { Child = new ProofChild() };
                    LuminPackSerializer.Deserialize(bytes, ref copy);
                    if (copy.Child != null) throw new Exception("A null child retained a previously populated value.");
                }
            }
            """;
        foreach (string mode in new[] { "Full", "Minimal" })
        {
            var original = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode), parse, "InputFacts.cs");
            var input = TestCompilation.Create("InputFacts" + mode, [original], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                [new LuminPackSourceGenerator().AsSourceGenerator(), new LuminPackAggregateGenerator().AsSourceGenerator()], parseOptions: parse);
            VerifyInputFactOutput(ref driver, input, parse, recursive: false);
            var recursive = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode)
                .Replace("Bits = Array.Empty<bool>();", "Bits = Array.Empty<bool>(); public ProofChild Next;"), parse, "InputFacts.cs");
            var changed = input.ReplaceSyntaxTree(original, recursive);
            VerifyInputFactOutput(ref driver, changed, parse, recursive: true);
            VerifyInputFactOutput(ref driver, input, parse, recursive: false);
        }
    }

    /// <summary>Executes an evolved graph and compares its complete retained output with a fresh generator.</summary>
    /// <param name="driver">The retained driver updated by the graph edit.</param>
    /// <param name="input">The finite or recursive input graph.</param>
    /// <param name="parse">The exact source language settings.</param>
    /// <param name="recursive">Whether the graph is recursive and must count its depth.</param>
    private static void VerifyInputFactOutput(ref GeneratorDriver driver, Compilation input, CSharpParseOptions parse, bool recursive)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length != 0) throw new InvalidOperationException(string.Join("\n", errors.Select(error => error.ToString())));
        var sources = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).ToArray();
        string text = string.Concat(sources.Select(file => file.SourceText.ToString()));
        const string policy = "global::LuminPack.Security.LuminPackInputPolicy.";
        // Boolean domains are checked by the separate or the fused load-and-check kernels.
        bool Has(params string[] calls) => calls.Any(call => text.Contains(policy + call + "(", StringComparison.Ordinal));
        if (text.Contains("LuminPackSafeSchema", StringComparison.Ordinal) || !text.Contains(policy + "ReadNullMarker(ref reader, 1)", StringComparison.Ordinal) ||
            !Has("CheckBoolean", "ReadBoolean", "ReadBatch") || !Has("CheckBooleans", "ReadBooleans") ||
            !text.Contains(", 8)", StringComparison.Ordinal))
            throw new InvalidOperationException("The generated reads lost their frozen read-site checks.");
        if (text.Contains(policy + "EnterDepth(ref reader, 4)", StringComparison.Ordinal) != recursive)
            throw new InvalidOperationException("Depth counting must follow exactly the recursive input graph.");
        GeneratorDriver fresh = CSharpGeneratorDriver.Create(
            [new LuminPackSourceGenerator().AsSourceGenerator(), new LuminPackAggregateGenerator().AsSourceGenerator()], parseOptions: parse);
        fresh = fresh.RunGenerators(input);
        var retainedText = sources.Select(file => file.HintName + "\n" + file.SourceText).Order(StringComparer.Ordinal);
        var freshText = fresh.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .Select(file => file.HintName + "\n" + file.SourceText).Order(StringComparer.Ordinal);
        if (!retainedText.SequenceEqual(freshText)) throw new InvalidOperationException("A retained input graph reused stale checks.");
        using var image = new MemoryStream();
        var emit = output.Emit(image);
        if (!emit.Success) throw new InvalidOperationException(string.Join("\n", emit.Diagnostics));
        Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
    }

    /// <summary>Verifies explicit input limits and collection reuse in the Next generator.</summary>
    /// <param name="parse">The consuming compilation's parse options.</param>
    /// <param name="references">The current framework and runtime references.</param>
    private static void VerifyNextInputLimits(CSharpParseOptions parse, MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections.Frozen;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;
            using System.IO;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [assembly: LuminPackOption(UntrustedData = false)]
            [LuminPackable, LuminPackOption(MaxCollectionLength = 2)]
            public class BoundedArrays { public int[] Values; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxCollectionLength = 2)]
            public class BoundedLists { public List<int> Values; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxCollectionLength = 2)]
            public class BoundedMap { public Dictionary<int, long> Values; }
            [LuminPackable, LuminPackOption(UntrustedData = true, MaxCollectionLength = 2)]
            public class BoundedListView { public IList<int> Values; }
            [LuminPackable, LuminPackOption(UntrustedData = true, MaxCollectionLength = 2)]
            public class BoundedWrapper { public System.Collections.ObjectModel.Collection<int> Values; }
            [LuminPackable, LuminPackOption(MaxInputBytes = 2, UntrustedData = false)]
            public class BoundedDocument { public bool Flag; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxStringLength = 2)]
            public class BoundedText { public string Value; }
            [LuminPackable]
            public class SlotRow { public int Id; public string Text; public List<int> Items; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxCollectionLength = 2, MaxStringLength = 5)]
            public class BoundedSlots
            {
                public SlotRow[,] Matrix;
                public System.Collections.ObjectModel.ReadOnlyCollection<SlotRow> Wrapper;
                public List<SlotRow> List;
                public Queue<SlotRow> Queue;
            }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxStringLength = 4)]
            public class BoundedNames { public ImmutableArray<string> Names; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxCollectionLength = 2)]
            public class BoundedStack { public ImmutableStack<int> Values; }
            [LuminPackable, LuminPackOption(UntrustedData = true, MaxCollectionLength = 2)]
            public class BoundedQueue { public IImmutableQueue<int> Values; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxStringLength = 2)]
            public class BoundedSet { public ImmutableHashSet<string> Items; public IImmutableSet<string> View; }
            [LuminPackable, LuminPackOption(UntrustedData = false, MaxStringLength = 2)]
            public class BoundedFrozen { public FrozenSet<string> Items; public FrozenDictionary<string, string> Pairs; }
            [LuminPackable, LuminPackOption(MaxDepth = 1)]
            public class BoundedDepth { public BoundedDepth Child; }
            public static class Entry
            {
                public static void Check()
                {
                    CheckCollectionReuse();
                    CheckImmutableReads();
                    CheckNestedSlots();
                    var document = new BoundedDocument { Flag = true };
                    var binary = LuminPackSerializer.Serialize(document);
                    LuminPackSerializer.Deserialize(binary, ref document);
                    Array.Resize(ref binary, binary.Length + 1);
                    Reject(() => LuminPackSerializer.Deserialize(binary, ref document),
                        "The declared binary document limit was lost in a trusted scope.");
                    Reject(() => LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(document), ref document),
                        "The declared document limit was lost in a trusted scope.");
                    var text = new BoundedText { Value = "abc" };
                    Reject(() => LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(text), ref text),
                        "The declared string limit was lost in a trusted scope.");
                    var names = Enumerable.Range(0, 24).Select(i => i.ToString()).ToImmutableHashSet();
                    var bounded = new BoundedSet { Items = names, View = names };
                    var longer = names.Remove("0").Add("abc");
                    byte[] items = LuminPackSerializer.Serialize(new BoundedSet { Items = longer, View = names });
                    byte[] view = LuminPackSerializer.Serialize(new BoundedSet { Items = names, View = longer });
                    Reject(() => LuminPackSerializer.Deserialize(items, ref bounded), "Accepted an oversized immutable set element.");
                    Reject(() => LuminPackSerializer.Deserialize(view, ref bounded), "Accepted an oversized immutable set interface element.");
                    if (!ReferenceEquals(bounded.Items, names) || !ReferenceEquals(bounded.View, names))
                        throw new Exception("An immutable set was replaced before validation completed.");
                    var frozen = new BoundedFrozen { Items = names.ToFrozenSet(), Pairs = names.ToFrozenDictionary(s => s) };
                    byte[] set = LuminPackSerializer.Serialize(new BoundedFrozen { Items = longer.ToFrozenSet() });
                    byte[] keys = LuminPackSerializer.Serialize(new BoundedFrozen { Pairs = longer.ToFrozenDictionary(s => s, _ => "x") });
                    byte[] values = LuminPackSerializer.Serialize(new BoundedFrozen { Pairs = names.ToFrozenDictionary(s => s, s => s == "0" ? "abc" : s) });
                    Reject(() => LuminPackSerializer.Deserialize(set, ref frozen), "Accepted an oversized frozen set item.");
                    Reject(() => LuminPackSerializer.Deserialize(keys, ref frozen), "Accepted an oversized frozen dictionary key.");
                    Reject(() => LuminPackSerializer.Deserialize(values, ref frozen), "Accepted an oversized frozen dictionary value.");
                    var recursive = new BoundedDepth { Child = new BoundedDepth() };
                    Reject(() => LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(recursive), ref recursive),
                        "The declared depth limit was lost in a trusted scope.");
                }

                private static void CheckNestedSlots()
                {
                    foreach (var row in new[]
                    {
                        new SlotRow { Text = "longer", Items = new List<int> { 1, 2 } },
                        new SlotRow { Text = "\u540D12345", Items = new List<int> { 1, 2 } },
                        new SlotRow { Text = "abcde", Items = new List<int> { 1, 2, 3 } },
                        new SlotRow { Text = "abcde", Items = new List<int> { 1, 2 } }
                    })
                    {
                        Probe(new BoundedSlots { Matrix = new SlotRow[,] { { row } } });
                        Probe(new BoundedSlots { Wrapper = new System.Collections.ObjectModel.ReadOnlyCollection<SlotRow>(new[] { row }) });
                        Probe(new BoundedSlots { List = new List<SlotRow> { row } });
                        Probe(new BoundedSlots { Queue = new Queue<SlotRow>(new[] { row }) });

                        void Probe(BoundedSlots target)
                        {
                            // Even an exact string match in an occupied slot must enforce the parent's limits.
                            byte[] bytes = LuminPackSerializer.Serialize(target);
                            if (row.Text.Length > 5 || row.Items.Count > 2)
                                Reject(() => LuminPackSerializer.Deserialize(bytes, ref target), "Accepted an oversized field in a retained slot.");
                            else if (LuminPackSerializer.Deserialize(bytes, ref target) != bytes.Length)
                                throw new Exception("Failed to consume a retained slot at its exact limits.");
                        }
                    }
                }

                private static void CheckImmutableReads()
                {
                    var stack = new BoundedStack { Values = ImmutableStack.Create(1) };
                    var queue = new BoundedQueue { Values = ImmutableQueue.Create(1) };
                    byte[] items = LuminPackSerializer.Serialize(new BoundedStack { Values = ImmutableStack.Create(1, 2, 3) });
                    byte[] view = LuminPackSerializer.Serialize(new BoundedQueue { Values = ImmutableQueue.Create(1, 2, 3) });
                    Reject(() => LuminPackSerializer.Deserialize(items, ref stack), "Accepted an oversized immutable stack.");
                    Reject(() => LuminPackSerializer.Deserialize(view, ref queue), "Accepted an oversized immutable queue.");
                    var original = ImmutableArray.CreateRange(Enumerable.Repeat("same", 12));
                    var names = new BoundedNames { Names = original };
                    var changed = original.SetItem(0, "next");
                    foreach (string extra in new[] { "abcde", "\u6F22\u5B57abc", new string('x', 24) })
                    {
                        var input = new BoundedNames { Names = changed.SetItem(9, extra) };
                        byte[] data = LuminPackSerializer.Serialize(input);
                        Reject(() => LuminPackSerializer.Deserialize(data, ref names), "Accepted an oversized string after an immutable array edit.");
                        if (names.Names != original)
                            throw new Exception("Published immutable strings before checking the complete suffix.");
                    }
                    byte[] exact = LuminPackSerializer.Serialize(new BoundedNames { Names = changed });
                    LuminPackSerializer.Deserialize(exact, ref names);
                    if (!names.Names.SequenceEqual(changed) || !ReferenceEquals(names.Names[9], original[9]))
                        throw new Exception("Lost immutable string reuse at the declared limit.");
                }

                private static void CheckCollectionReuse()
                {
                    var array = new BoundedArrays { Values = new[] { 1, 2, 3 } };
                    var arrayStorage = array.Values;
                    var arrayBytes = LuminPackSerializer.Serialize(new BoundedArrays { Values = new[] { 4, 5, 6 } });
                    Reject(() => LuminPackSerializer.Deserialize(arrayBytes, ref array), "Accepted an oversized array member.");
                    if (!ReferenceEquals(arrayStorage, array.Values) || arrayStorage[0] != 1)
                        throw new Exception("The array quota was checked after copying into reused storage.");
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new BoundedArrays { Values = new[] { 4, 5 } }), ref array);
                    if (array.Values.Length != 2 || array.Values[0] != 4)
                        throw new Exception("The array member was rejected at its collection limit.");

                    var map = new BoundedMap { Values = new Dictionary<int, long>(3) };
                    var original = map.Values;
                    var incoming = new BoundedMap { Values = new Dictionary<int, long> { [1] = 7, [2] = 8, [3] = 9 } };
                    byte[] mapBytes = LuminPackSerializer.Serialize(incoming);
                    Reject(() => LuminPackSerializer.Deserialize(mapBytes, ref map), "Accepted an oversized raw dictionary.");
                    if (!ReferenceEquals(map.Values, original) || original.Count != 0)
                        throw new Exception("The dictionary quota was checked after filling reused storage.");
                    incoming.Values.Remove(3);
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(incoming), ref map);
                    if (!ReferenceEquals(map.Values, original) || !original.SequenceEqual(incoming.Values))
                        throw new Exception("The dictionary was not refilled at its exact limit.");

                    var list = new BoundedLists { Values = new List<int> { 1 } };
                    var listStorage = list.Values;
                    var listBytes = LuminPackSerializer.Serialize(new BoundedLists { Values = new List<int> { 4, 5, 6 } });
                    Reject(() => LuminPackSerializer.Deserialize(listBytes, ref list), "Accepted an oversized list member.");
                    if (!ReferenceEquals(listStorage, list.Values) || listStorage.Count != 1 || listStorage[0] != 1)
                        throw new Exception("The list quota was checked after resizing or copying into reused storage.");
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new BoundedLists { Values = new List<int> { 4, 5 } }), ref list);
                    if (!ReferenceEquals(listStorage, list.Values) || listStorage.Count != 2 || listStorage[0] != 4)
                        throw new Exception("The list member stopped reusing storage at its collection limit.");

                    var view = new BoundedListView();
                    var oversized = LuminPackSerializer.Serialize(new BoundedListView { Values = new List<int> { 4, 5, 6 } });
                    Reject(() => LuminPackSerializer.Deserialize(oversized, ref view), "Accepted an oversized list through an interface.");
                    if (view.Values != null)
                        throw new Exception("The reader published a new list before checking its collection limit.");
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new BoundedListView { Values = new List<int> { 4, 5 } }), ref view);
                    if (view.Values == null || view.Values.Count != 2 || view.Values[1] != 5)
                        throw new Exception("The reader rejected an interface list at its collection limit.");

                    var wrapper = new BoundedWrapper();
                    byte[] wide = LuminPackSerializer.Serialize(new BoundedWrapper { Values = new System.Collections.ObjectModel.Collection<int> { 1, 2, 3 } });
                    Reject(() => LuminPackSerializer.Deserialize(wide, ref wrapper), "Accepted an oversized fresh collection wrapper.");
                    if (wrapper.Values != null)
                        throw new Exception("The reader published a wrapper before checking the collection limit.");
                    var pair = new BoundedWrapper { Values = new System.Collections.ObjectModel.Collection<int> { 1, 2 } };
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(pair), ref wrapper);
                    if (wrapper.Values == null || wrapper.Values.Count != 2 || wrapper.Values[1] != 2)
                        throw new Exception("The reader rejected a wrapper at its collection limit.");
                }

                private static void Reject(Action read, string message)
                {
                    try { read(); }
                    catch (InvalidDataException) { return; }
                    throw new Exception(message);
                }
            }
            """;
        foreach (string mode in new[] { "Full", "Minimal" })
        {
            var tree = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode), parse, "NextInputLimits.cs");
            var input = TestCompilation.Create("NextInputLimits" + mode, [tree], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            CSharpGeneratorDriver.Create([new NextInputGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            var errors = diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0) throw new InvalidOperationException(string.Join("\n", errors.Select(error => error.ToString())));
            using var image = new MemoryStream();
            var emit = output.Emit(image);
            if (!emit.Success) throw new InvalidOperationException(string.Join("\n", emit.Diagnostics));
            Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
        }
    }
}
