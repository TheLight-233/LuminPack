extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks concurrent collection order and optional Core helpers on the shipped generator.</summary>
internal static class SerializerBagOrderRegression
{
    /// <summary>Runs the same binary and JSON fixture after changing only the Core API surface.</summary>
    /// <param name="references">The consumer's actual references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string Raw = "TryWriteConcurrentBagRawInAddOrder";
        const string Lease = "RentConcurrentBagInAddOrder";
        const string Capture = "CaptureConcurrentBagInAddOrder";
        const string Strings = "WriteStringRun";
        const string StringElement = "WriteEnumerationString";
        const string Root = "TryWriteRetainedBag";
        const string Record = "TryAllocateBagRecord";
        const string Fresh = "TryReadRawConcurrentBag";
        const string Append = "TryAppendStagedBag";
        const string ReadRange = "TryReadConcurrentStackRange";
        const string Top = "WriteConcurrentStackTopFirst";
        const string StackRecord = "TryAllocateStackRecord";
        const string Traverse = "EnumerateConcurrentStack";
        const string MatchTail = "TryReadConcurrentStackTail";
        const string FreshRun = "ReadFreshStringRun";
        const string StackJson = "TryWriteConcurrentStackJson";
        const string MapFactory = "CreateJsonConcurrentDictionary";
        const string Prefix = "StageJsonPrefix";
        const string MapJson = "TryWriteConcurrentDictionaryJson";
        const string MapTraversal = "EnumerateConcurrentDictionary";
        const string Property = "LuminPackJsonWriter.TryWriteStringKeyProperty";
        const string Push = "PushConcurrentStackRange";
        const string Seed = "SeedConcurrentStack";
        const string Restore = "RestoreStackFromTop";
        const string Stage = "LuminStaging`1.Rent";
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        const string Publish = "PublishConcurrentStack";
        string[] helpers = [Raw, Lease, Capture, Root, Append, Top, Traverse, Push, ReadRange, Seed, Publish, Record, Fresh, StackRecord];
        string[] scalar = ["TryBeginConcurrentDictionaryKeyRefill", "ReadScalarKey", "ReadJsonKey", "StageScalar", "RestorePrefix"];
        string[] queue = ["DrainConcurrentQueueStrings", "AppendConcurrentQueueStrings"];
        string[][] omissions = [[], [Raw, Top, scalar[0], queue[0], Restore, StackJson, MatchTail], [Lease, Traverse, scalar[1], queue[1], Stage, MapTraversal], [Root, Push, scalar[2], Strings, MapJson, FreshRun],
            [Append, Seed, ReadRange, scalar[3], StringElement, Property], [Publish, scalar[4], Record, MapFactory], [Fresh, StackRecord, Capture, Prefix], [.. helpers, .. scalar, .. queue, Restore, Stage, StringElement, StackJson, MapTraversal, MapJson, Property, MatchTail, FreshRun, Prefix, MapFactory], []];
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("BagOrder" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Bags.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = Create();
            foreach (var missing in omissions)
            {
                var input = missing.Length == 0 ? current : current.ReplaceReference(original,
                    MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, missing)));
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));

                string[] generated = Sources(driver);
                if (!generated.SequenceEqual(Sources(Create().RunGenerators(input))))
                    throw new InvalidOperationException("Stale concurrent order capability in " + mode);
                string all = string.Join("\n", generated);
                bool snapshots = !missing.Contains(Lease) && !missing.Contains(Capture);
                bool stackReader = !missing.Contains(Traverse) && !missing.Contains(Publish) && !missing.Contains(MatchTail);
                if (all.Contains("." + MatchTail + "<TLuminProfile>(", StringComparison.Ordinal) != stackReader)
                    throw new InvalidOperationException("Incorrect concurrent stack JSON reader in " + mode);
                bool freshStrings = !missing.Contains(Publish) && !missing.Contains(FreshRun);
                if (all.Contains(".ReadFreshStringRun<TLuminProfile>(new Bcl.Span<string>(items, count, items.Length - count))",
                        StringComparison.Ordinal) != freshStrings)
                    throw new InvalidOperationException("Incorrect concurrent stack string staging in " + mode);
                bool stackWriter = !missing.Contains(Traverse) && !missing.Contains(StackJson);
                bool mapWriter = !missing.Contains(MapTraversal) && !missing.Contains(MapJson) && !missing.Contains(Property);
                if (all.Contains("." + StackJson + "<TLuminProfile, int>", StringComparison.Ordinal) != stackWriter ||
                    all.Contains("." + StackJson + "<TLuminProfile, string>", StringComparison.Ordinal) != (stackWriter && !missing.Contains(StringElement)) ||
                    all.Contains("." + MapJson + "<TLuminProfile, int>", StringComparison.Ordinal) != mapWriter)
                    throw new InvalidOperationException("Incorrect concurrent JSON writer in " + mode + " without " + string.Join(", ", missing));
                if (all.Contains(".WriteEnumerationString<TLuminProfile>(", StringComparison.Ordinal) == missing.Contains(StringElement))
                    throw new InvalidOperationException("Incorrect JSON string enumeration in " + mode);
                if (all.Contains(".WriteStringRun<TLuminProfile>(snapshot)", StringComparison.Ordinal) != (snapshots && !missing.Contains(Strings)))
                    throw new InvalidOperationException("Incorrect JSON reference bag snapshot in " + mode);
                if (all.Contains(".RestoreStackFromTop(", StringComparison.Ordinal) == missing.Contains(Restore) ||
                    all.Contains("LuminStaging<string>.Return(buffer, count)", StringComparison.Ordinal) == missing.Contains(Stage))
                    throw new InvalidOperationException("Incorrect stack staging or restoration in " + mode + " without " + string.Join(", ", missing));
                foreach (string helper in helpers)
                    if (all.Contains("." + helper + (helper == Fresh ? "<int>(" : "("), StringComparison.Ordinal) ==
                        (missing.Contains(helper) || helper == Root && missing.Contains(Raw) ||
                            helper == Capture && missing.Contains(Lease) ||
                            helper == StackRecord && missing.Contains(Top) ||
                            helper == Record && (missing.Contains(Raw) || missing.Contains(Root))))
                        throw new InvalidOperationException("Incorrect selection of " + helper + " in " + mode);
                foreach (string helper in queue)
                    if (all.Contains("." + helper + "(", StringComparison.Ordinal) == missing.Any(queue.Contains))
                        throw new InvalidOperationException("Incomplete string queue transfer in " + mode);
                if (all.Contains("." + MapFactory + "<", StringComparison.Ordinal) == missing.Contains(MapFactory))
                    throw new InvalidOperationException("Incorrect fresh concurrent JSON dictionary factory in " + mode);
                if (all.Contains(".StageJsonPrefix<TLuminProfile>(ref reader)", StringComparison.Ordinal) ==
                    (missing.Contains(Prefix) || missing.Any(scalar.Contains)))
                    throw new InvalidOperationException("Incorrect concurrent property prefix selection in " + mode);
                foreach (string helper in scalar)
                    if (all.Contains("." + helper + (helper == "ReadJsonKey" ? "<" : "("), StringComparison.Ordinal) ==
                        missing.Any(scalar.Contains))
                        throw new InvalidOperationException("Incorrect selection of " + helper + " in " + mode);
                Assembly.Load(image.ToArray()).GetType("BagCases")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified bag and stack order, string queue transfer and scalar map reuse with and without each helper in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System;
        using System.Collections.Concurrent;
        using System.Linq;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]

        [LuminPackable]
        public sealed partial class Bags
        {
            public ConcurrentBag<int> Raw;
            public ConcurrentBag<string> Text;
            public ConcurrentBag<Item> Items;
            public int Tail;
        }

        [LuminPackable]
        public sealed partial class Item
        {
            public int Id;
            public static Action<int> OnWrite;

            [LuminPackOnSerializing]
            public void BeforeWrite() => OnWrite?.Invoke(Id);
        }

        [LuminPackable]
        public sealed partial class TextItem
        {
            public string Name;
        }

        public sealed class SnapshotSink : System.Buffers.IBufferWriter<byte>
        {
            public readonly System.Buffers.ArrayBufferWriter<byte> Output = new(8);
            public Action OnAdvance;
            public Span<byte> GetSpan(int sizeHint = 0) => Output.GetSpan(sizeHint);
            public Memory<byte> GetMemory(int sizeHint = 0) => Output.GetMemory(sizeHint);
            public void Advance(int count)
            {
                Output.Advance(count);
                OnAdvance?.Invoke();
                OnAdvance = null;
            }
        }

        [LuminPackable]
        public sealed partial class Stacks
        {
            public ConcurrentStack<int> Raw;
            public ConcurrentStack<int?> Nullable;
            public ConcurrentStack<string> Text;
            public ConcurrentStack<Item> Items;
            public int Tail;

            public static void Check()
            {
                int[] values = { 5, -1, 3, 3, 99 };
                string[] names = { "one", null, "", "three" };
                int?[] nullable = { 7, null, -11, 0 };
                foreach (bool json in new[] { false, true })
                {
                    var source = new Stacks
                    {
                        Raw = new ConcurrentStack<int>(values),
                        Text = new ConcurrentStack<string>(names),
                        Nullable = new ConcurrentStack<int?>(nullable),
                        Items = new ConcurrentStack<Item>(values.Select(id => new Item { Id = id })),
                        Tail = 723
                    };
                    if (!LuminPackSerializer.Serialize(source.Raw).SequenceEqual(LuminPackSerializer.Serialize(source.Raw.ToArray())) ||
                        !LuminPackSerializer.Serialize(source.Text).SequenceEqual(LuminPackSerializer.Serialize(source.Text.ToArray())) ||
                        LuminPackSerializer.SerializeJson(source.Raw) != "[99,3,3,-1,5]" ||
                        LuminPackSerializer.SerializeJson(source.Text) != LuminPackSerializer.SerializeJson(source.Text.ToArray()))
                        throw new Exception("Concurrent stack root order changed.");

                    int index = values.Length;
                    Item.OnWrite = id =>
                    {
                        if (id != values[--index]) throw new Exception("Stack callback order changed.");
                        source.Items.Clear();
                        source.Items.Push(new Item { Id = 123 });
                    };
                    Stacks copy = null;
                    if (json)
                        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref copy);
                    else
                        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref copy);
                    Item.OnWrite = null;
                    if (copy.Tail != 723 || !copy.Raw.SequenceEqual(Enumerable.Reverse(values)) || !copy.Text.SequenceEqual(Enumerable.Reverse(names)) ||
                        !copy.Nullable.SequenceEqual(Enumerable.Reverse(nullable)) || !copy.Items.Select(item => item.Id).SequenceEqual(Enumerable.Reverse(values)) ||
                        index != (json ? values.Length : 0))
                        throw new Exception("Concurrent stack snapshot changed, JSON " + json + ", remaining " + index);
                }

                int[] data = Enumerable.Range(0, 4097).ToArray();
                var large = new ConcurrentStack<int>(data);
                if (!LuminPackSerializer.Serialize(large).SequenceEqual(LuminPackSerializer.Serialize(large.ToArray())))
                    throw new Exception("Stack allocating continuation changed.");
                var buffer = new System.Buffers.ArrayBufferWriter<byte>(5);
                LuminPackSerializer.Serialize(large, buffer);
                if (!buffer.WrittenSpan.SequenceEqual(LuminPackSerializer.Serialize(large.ToArray())))
                    throw new Exception("Stack window fallback changed.");
                var existing = new ConcurrentStack<int>(values);
                var retained = existing;
                LuminPackSerializer.Deserialize(buffer.WrittenSpan, ref existing);
                if (!ReferenceEquals(retained, existing) || !large.SequenceEqual(existing))
                    throw new Exception("Stack range publication changed.");
            }
        }

        public static class BagCases
        {
            public static void Check()
            {
                Stacks.Check();
                var textStack = new System.Collections.Generic.Stack<string>(Enumerable.Range(0, 65).Select(i => "entry-" + i));
                var restored = LuminPackSerializer.DeserializeJson<System.Collections.Generic.Stack<string>>(
                    LuminPackSerializer.SerializeJson(textStack));
                if (!textStack.SequenceEqual(restored))
                    throw new Exception("Top-first JSON restoration changed stack order.");
                var queueItems = Enumerable.Range(0, 129).Select(i => "item-" + i).ToArray();
                var sourceQueue = new ConcurrentQueue<string>(queueItems);
                var targetQueue = new ConcurrentQueue<string>(queueItems.Reverse());
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(sourceQueue), ref targetQueue);
                if (!targetQueue.SequenceEqual(queueItems))
                    throw new Exception("Binary string queue transfer changed order.");
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(sourceQueue), ref targetQueue);
                if (!targetQueue.SequenceEqual(queueItems))
                    throw new Exception("JSON string queue transfer changed order.");
                var entries = Enumerable.Range(0, 80).ToDictionary(i => "k" + i, i => i);
                var sourceMap = new ConcurrentDictionary<string, int>(entries);
                var targetMap = new ConcurrentDictionary<string, int>(entries.Reverse());
                var retainedMap = targetMap;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(sourceMap), ref targetMap);
                sourceMap["k37"] = -1;
                string mapJson = LuminPackSerializer.SerializeJson(sourceMap);
                ConcurrentDictionary<string, int> freshMap = null!;
                LuminPackSerializer.DeserializeJson(mapJson, ref freshMap);
                if (freshMap.Count != sourceMap.Count || !ReferenceEquals(sourceMap.Comparer, freshMap.Comparer) ||
                    sourceMap.Any(pair => freshMap[pair.Key] != pair.Value))
                    throw new Exception("Fresh concurrent JSON dictionary changed.");
                LuminPackSerializer.DeserializeJson(mapJson, ref targetMap);
                if (!ReferenceEquals(retainedMap, targetMap) || targetMap.Count != 80 || targetMap["k37"] != -1)
                    throw new Exception("Concurrent scalar refill changed.");

                using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                foreach (int size in new[] { 0, 7, 8, 16, 31, 32, 64, 1024, 4097 })
                {
                    int[] numbers = Enumerable.Range(0, size).ToArray();
                    var bag = new ConcurrentBag<int>(numbers);
                    byte[] expected = LuminPackSerializer.Serialize(numbers);
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize(bag, buffer);
                    LuminPackSerializer.Serialize(bag, buffer);
                    if (!buffer.GetSpan().SequenceEqual(expected.Concat(expected).ToArray()))
                        throw new Exception("Bag retained root or append changed.");
                    ConcurrentBag<int> target = null;
                    LuminPackSerializer.Deserialize(expected, ref target);
                    var retained = target;
                    if (!bag.SequenceEqual(target)) throw new Exception("Bag staged read changed.");
                    target.Add(-71);
                    LuminPackSerializer.Deserialize(expected, ref target);
                    if (!ReferenceEquals(retained, target) || !bag.SequenceEqual(target)) throw new Exception("Bag reuse changed.");
                    target.Add(101);
                    if (!target.TryTake(out int last) || last != 101) throw new Exception("Lost owner state.");
                    string jsonNumbers = LuminPackSerializer.SerializeJson(numbers);
                    var jsonTarget = LuminPackSerializer.DeserializeJson<ConcurrentBag<int>>(jsonNumbers);
                    if (!bag.SequenceEqual(jsonTarget)) throw new Exception("Fresh JSON bag changed order.");
                    target.Add(-1);
                    LuminPackSerializer.DeserializeJson(jsonNumbers, ref target);
                    if (!ReferenceEquals(retained, target) || !bag.SequenceEqual(target)) throw new Exception("JSON bag reuse changed.");
                    target.Add(102);
                    if (!target.TryTake(out last) || last != 102) throw new Exception("Lost owner state after JSON refill.");
                }
                int[] values = { 5, -1, 3, 3, 99 };
                string[] names = { "one", null, "", "three" };
                foreach (int size in new[] { 1, 32, 33, 97 })
                {
                    var items = Enumerable.Range(0, size).Select(i => new Item { Id = i }).ToArray();
                    var original = new ConcurrentBag<Item>(items);
                    int visited = 0;
                    Item.OnWrite = id =>
                    {
                        if (id != visited++) throw new Exception("Bag root callback order changed.");
                        original.Clear();
                        original.Add(new Item { Id = -1 });
                    };
                    byte[] payload = LuminPackSerializer.Serialize(original);
                    Item.OnWrite = null;
                    if (visited != size || !payload.SequenceEqual(LuminPackSerializer.Serialize(items)))
                        throw new Exception("Bag root did not retain its snapshot across a callback.");
                    var texts = items.Select(item => new TextItem { Name = "name-" + item.Id }).ToArray();
                    var jsonBag = new ConcurrentBag<TextItem>(texts);
                    var sink = new SnapshotSink { OnAdvance = () => jsonBag.Clear() };
                    using var state = new LuminPackWriterOptionalState();
                    var writer = new LuminPack.Core.LuminPackJsonWriter(sink, state, 8);
                    try
                    {
                        LuminPackSerializer.SerializeJson<ConcurrentBag<TextItem>, LuminPackUtf16LengthOptions>(ref writer, in jsonBag);
                        if (!jsonBag.IsEmpty) throw new Exception("JSON output did not trigger a mutation during formatting.");
                        writer.FlushToBufferWriter();
                    }
                    finally { writer.Dispose(); }
                    if (System.Text.Encoding.Unicode.GetString(sink.Output.WrittenSpan) != LuminPackSerializer.SerializeJson(texts))
                        throw new Exception("JSON bag lost its snapshot during output growth.");
                }

                foreach (bool json in new[] { false, true })
                {
                    var source = new Bags
                    {
                        Raw = new ConcurrentBag<int>(values),
                        Text = new ConcurrentBag<string>(names),
                        Items = new ConcurrentBag<Item>(values.Select(id => new Item { Id = id })),
                        Tail = 719
                    };
                    if (!LuminPackSerializer.Serialize(source.Raw).SequenceEqual(LuminPackSerializer.Serialize(values)) ||
                        !LuminPackSerializer.Serialize(source.Text).SequenceEqual(LuminPackSerializer.Serialize(names)) ||
                        LuminPackSerializer.SerializeJson(source.Raw) != "[5,-1,3,3,99]" ||
                        LuminPackSerializer.SerializeJson(source.Text) != LuminPackSerializer.SerializeJson(names))
                        throw new Exception("Bag root order changed.");

                    int index = 0;
                    Item.OnWrite = id =>
                    {
                        if (id != values[index++]) throw new Exception("Bag callback order changed.");
                        source.Items.Clear();
                    };
                    Bags copy = null;
                    if (json)
                        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref copy);
                    else
                        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref copy);
                    Item.OnWrite = null;
                    if (copy.Tail != 719 || !copy.Raw.SequenceEqual(values.Reverse()) || !copy.Text.SequenceEqual(names.Reverse()) ||
                        !copy.Items.Select(item => item.Id).SequenceEqual(values.Reverse()) || index != (json ? 0 : values.Length))
                        throw new Exception("Bag member or snapshot callback order changed, JSON " + json + ", visited " + index);
                }
            }
        }
        """;
}
