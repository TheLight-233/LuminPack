extern alias ModelBasedAnalyzer;

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks raw immutable interfaces, payload comparisons and optional construction helpers in Next.</summary>
internal static class SerializerImmutablePayloadRegression
{
    /// <summary>Runs the same binary and JSON fixture after changing only the Core API surface.</summary>
    /// <param name="references">The consumer's actual references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string StringMap = "ReadImmutableStringDictionary";
        const string StringSet = "TryReadImmutableStringSet";
        const string IdentitySet = "TryCreateIdentityImmutableHashSet";
        const string List = "CreateImmutableList";
        const string HashFactory = "CreateFrameworkImmutableHashSet";
        const string OrderedJsonSet = "CreateOrderedSetIfSupported";
        const string OrderedSet = "CreateImmutableSortedSet";
        const string Dictionary = "CreateImmutableDictionary";
        const string Queue = "CreateImmutableQueue";
        const string Stack = "CreateImmutableStack";
        const string Rewrap = "RewrapImmutableQueue";
        const string Traversal = "TryGetImmutableQueueTraversal";
        const string Reversal = "RentImmutableQueueReversal";
        const string StackWriter = "WriteImmutableRawStack";
        const string RecordWriter = "TryAllocateImmutableRecord";
        const string Borrow = "TryReadSmallNativeSpan";
        const string ChangedStrings = "ReadChangedUtf16LengthStrings";
        const string JsonArray = "CountAndMatchStringArray";
        const string JsonSpan = "ReadMatchingStringRun";
        const string StackItem = "TryTakeImmutableStackItem";
        const string JsonChain = "ReadMatchingStackRun";
        const string TextQueue = "CreateImmutableTextQueue";
        const string JsonHash = "CreateJsonImmutableDictionary";
        const string JsonSeed = "CreateSeededJsonImmutableDictionary";
        const string JsonSorted = "CreateJsonImmutableSortedDictionary";
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        string[][] omissions = [[], [StringMap], [StringSet], [IdentitySet], [List], [Dictionary], [Queue], [Stack], [Rewrap],
            [Traversal], [Reversal], [StackWriter], [StackItem], [RecordWriter], [Borrow],
            [ChangedStrings], [JsonArray], [JsonSpan], [JsonChain], [TextQueue], [OrderedSet], [HashFactory], [OrderedJsonSet], [JsonHash], [JsonSeed], [JsonSorted], [StringMap, StringSet, IdentitySet, List, Dictionary, Queue, Stack, Rewrap, Traversal, Reversal,
                StackWriter, StackItem, RecordWriter, Borrow, ChangedStrings, OrderedSet, HashFactory, OrderedJsonSet, JsonHash, JsonSeed, JsonSorted, JsonArray, JsonSpan, JsonChain, TextQueue], []];
        bool checkCandidate = true;
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("ImmutablePayload" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Payloads.cs")],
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
                    throw new InvalidOperationException("Stale immutable capability in " + mode);
                string all = string.Join("\n", generated);
                foreach (string helper in new[] { IdentitySet, List, Dictionary, Queue, ChangedStrings, JsonHash, JsonSorted, StackItem })
                    if (all.Contains("." + helper + "(", StringComparison.Ordinal) ==
                        missing.Contains(helper))
                        throw new InvalidOperationException("Incorrect selection of " + helper + " in " + mode);
                if (all.Contains(".TryTakeImmutableStackItem(ref value, out var item)", StringComparison.Ordinal) == missing.Contains(StackItem))
                    throw new InvalidOperationException("Stale concrete JSON stack selection in " + mode);
                if (all.Contains("." + JsonSeed + "(", StringComparison.Ordinal) !=
                    (!missing.Contains(JsonSeed) && !missing.Contains(JsonHash)))
                    throw new InvalidOperationException("Stale seeded JSON dictionary selection in " + mode);
                if (all.Contains("." + OrderedSet + "(items)", StringComparison.Ordinal) == missing.Contains(OrderedSet))
                    throw new InvalidOperationException("Stale ordered set span construction in " + mode);
                if (all.Contains("." + StringMap + "<", StringComparison.Ordinal) == missing.Contains(StringMap))
                    throw new InvalidOperationException("Stale string-key map reader in " + mode);
                if (all.Contains("." + StringSet + "<", StringComparison.Ordinal) != (!missing.Contains(StringSet) && !missing.Contains(HashFactory)) ||
                    all.Contains("." + HashFactory + "(", StringComparison.Ordinal) == missing.Contains(HashFactory) ||
                    all.Contains("." + OrderedJsonSet + "<string>", StringComparison.Ordinal) == missing.Contains(OrderedJsonSet))
                    throw new InvalidOperationException("Stale immutable string set reader in " + mode);
                if (all.Contains("." + Queue + "<int>(", StringComparison.Ordinal) == missing.Contains(Queue) ||
                    all.Contains("." + Stack + "(", StringComparison.Ordinal) == missing.Contains(Stack) ||
                    all.Contains("." + Rewrap + "(", StringComparison.Ordinal) != (!missing.Contains(Queue) && !missing.Contains(Rewrap)))
                    throw new InvalidOperationException("Stale scalar queue or stack construction in " + mode);
                bool traversal = !missing.Contains(Traversal) && !missing.Contains(Reversal);
                if (all.Contains("." + JsonArray + "<", StringComparison.Ordinal) == missing.Contains(JsonArray) ||
                    all.Contains("." + JsonSpan + "<", StringComparison.Ordinal) == missing.Contains(JsonSpan) ||
                    all.Contains("." + JsonChain + "<", StringComparison.Ordinal) == missing.Contains(JsonChain) ||
                    all.Contains("." + TextQueue + "(", StringComparison.Ordinal) != (traversal && !missing.Contains(TextQueue)))
                    throw new InvalidOperationException("Stale immutable JSON text selection in " + mode);
                if (all.Contains(".WriteImmutableRawStack(ref operationState, forwards!", StringComparison.Ordinal) !=
                    (traversal && !missing.Contains(StackWriter)) ||
                    missing.Contains(StackWriter) && all.Contains("." + StackWriter + "(", StringComparison.Ordinal))
                    throw new InvalidOperationException("Stale immutable stack writer in " + mode);
                if (all.Contains("." + RecordWriter + "(", StringComparison.Ordinal) !=
                    (!missing.Contains(RecordWriter) && !missing.Contains(StackWriter)))
                    throw new InvalidOperationException("Stale allocating immutable record writer in " + mode);
                if (all.Contains("." + Traversal + "(", StringComparison.Ordinal) != traversal ||
                    all.Contains("." + Reversal + "(", StringComparison.Ordinal) != traversal ||
                    all.Contains("." + Borrow + "<", StringComparison.Ordinal) != (traversal && !missing.Contains(Borrow)))
                    throw new InvalidOperationException("Stale queue traversal or borrowing capability in " + mode);
                // Generated owners may abbreviate the immutable namespace through a using alias.
                var listType = output.GetTypeByMetadataName("System.Collections.Immutable.ImmutableList`1");
                bool readsIntegers = false;
                foreach (var tree in driver.GetRunResult().GeneratedTrees)
                {
                    foreach (var call in tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    {
                        if (call.Expression is not IdentifierNameSyntax { Identifier.ValueText: "LuminImmutablePayload" } ||
                            call.Name is not GenericNameSyntax { Identifier.ValueText: "TryRead" } read ||
                            output.GetSemanticModel(tree).GetTypeInfo(read.TypeArgumentList.Arguments.Single()).Type
                                is not INamedTypeSymbol result ||
                            !SymbolEqualityComparer.Default.Equals(result.OriginalDefinition, listType))
                            continue;
                        var scalar = result.TypeArguments.Single().SpecialType;
                        if (scalar == SpecialType.System_Boolean)
                            throw new InvalidOperationException("Unchecked Boolean list payload in " + mode);
                        readsIntegers |= scalar == SpecialType.System_Int32;
                    }
                }
                if (!readsIntegers)
                    throw new InvalidOperationException("Missing integer list payload in " + mode);
                if (checkCandidate)
                {
                    CheckCandidateLifetime(image);
                    checkCandidate = false;
                }
                Assembly.Load(image.ToArray()).GetType("PayloadCases")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified scalar immutable payloads and staged interface fallbacks in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    /// <summary>Verifies that the weak slot and the generated assembly can both be collected.</summary>
    /// <param name="image">The emitted consumer assembly.</param>
    private static void CheckCandidateLifetime(MemoryStream image)
    {
        var (context, owner) = ExerciseCandidate(image);
        for (int attempt = 0; attempt < 8 && (context.IsAlive || owner.IsAlive); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        if (context.IsAlive || owner.IsAlive)
            throw new InvalidOperationException("A weak candidate kept its generated assembly or handle owner alive.");
    }

    /// <summary>Publishes a candidate without keeping its loader or reflected types on the caller's stack.</summary>
    /// <param name="image">The emitted consumer assembly.</param>
    /// <returns>Weak observations of the loader and the finalizable handle owner.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Context, WeakReference Owner) ExerciseCandidate(MemoryStream image)
    {
        var context = new AssemblyLoadContext("ImmutableCandidate", isCollectible: true);
        try
        {
            image.Position = 0;
            Assembly assembly = context.LoadFromStream(image);
            Type cache = assembly.GetType("LuminPack.LuminPackSerializer+LuminImmutableCandidate`1", throwOnError: true)!
                .MakeGenericType(typeof(ImmutableSortedSet<int>));
            object slot = cache.GetField("Last", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            const BindingFlags members = BindingFlags.NonPublic | BindingFlags.Instance;
            if (slot.GetType().GetFields(members).Single().FieldType != typeof(WeakGCHandle<ImmutableSortedSet<int>>))
                throw new InvalidOperationException("Expected one weak handle for the closed candidate type.");
            var value = ImmutableSortedSet.Create(3, 7, 9);
            slot.GetType().GetMethod("SetTarget", members)!.Invoke(slot, [value]);
            object?[] result = [null];
            if (slot.GetType().GetMethod("TryGetTarget", members)!.Invoke(slot, result) is not true ||
                !ReferenceEquals(value, result[0]))
                throw new InvalidOperationException("The weak candidate lost its live target.");
            return (new WeakReference(context), new WeakReference(slot, trackResurrection: true));
        }
        finally
        {
            context.Unload();
        }
    }

    private const string Source = """
        using System;
        using System.Collections.Immutable;
        using System.Linq;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]

        [LuminPackable]
        public sealed partial class Stamp
        {
            public IImmutableList<int> Items;
            public IImmutableStack<long> Reversed;
            public ImmutableQueue<bool> Queue;
            public int After;
        }

        [LuminPackable]
        public sealed partial class Envelope
        {
            public ImmutableQueue<int> Numbers;
        }

        [LuminPackable]
        public sealed partial class IdentityItem
        {
            public int Number;
        }

        public static class PayloadCases
        {
            private static void CheckChangedStrings()
            {
                var prior = ImmutableArray.CreateRange(Enumerable.Range(0, 17).Select(i => new string((char)('a' + i), 8)));
                var source = prior.SetItem(1, "changed!");
                byte[] bytes = LuminPackSerializer.Serialize(source);
                var value = prior;
                if (LuminPackSerializer.Deserialize(bytes, ref value) != bytes.Length || !value.SequenceEqual(source) ||
                    value == prior || !ReferenceEquals(value[10], prior[10]) || prior[1] == source[1])
                    throw new Exception("Incorrect immutable string replacement.");
                value = prior;
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref value);
                if (value == prior || !value.SequenceEqual(source) || !ReferenceEquals(value[10], prior[10]))
                    throw new Exception("Incorrect immutable JSON string replacement.");
            }

            public static void Check()
            {
                CheckChangedStrings();
                var ordered = ImmutableSortedSet.CreateRange(Enumerable.Range(1, 16));
                var orderedBytes = LuminPackSerializer.Serialize(ordered);
                ImmutableSortedSet<int> sorted = null;
                if (LuminPackSerializer.Deserialize(orderedBytes, ref sorted) != orderedBytes.Length ||
                    !ordered.SequenceEqual(sorted) || sorted[7] != 8 || !sorted.Add(0).Remove(0).SetEquals(ordered))
                    throw new Exception("Incorrect ordered set construction.");
                var objects = new IdentityItem[] { new() { Number = 7 }, null, new() { Number = 7 } };
                byte[] members = LuminPackSerializer.Serialize(objects);
                IImmutableSet<IdentityItem> set = null;
                LuminPackSerializer.Deserialize(members, ref set);
                if (set.Count != 3 || !set.Contains(null) || set.Count(item => item?.Number == 7) != 2)
                    throw new Exception("Identity set lost distinct elements.");
                IImmutableDictionary<string, IdentityItem> objectMap = objects.Select((item, i) => (item, i))
                    .ToImmutableDictionary(entry => "key-" + entry.i, entry => entry.item);
                byte[] objectPairs = LuminPackSerializer.Serialize(objectMap);
                IImmutableDictionary<string, IdentityItem> objectView = null;
                ImmutableDictionary<string, IdentityItem> objectCopy = null;
                LuminPackSerializer.Deserialize(objectPairs, ref objectView);
                LuminPackSerializer.Deserialize(objectPairs, ref objectCopy);
                if (objectView.Count != 3 || objectCopy.Count != 3 || objectCopy["key-1"] != null ||
                    objectView["key-0"].Number != 7 || objectCopy["key-2"].Number != 7)
                    throw new Exception("String-key immutable object map changed.");
                var previousSet = Enumerable.Range(0, 33).Select(i => "item-" + i).ToImmutableHashSet();
                var setValues = previousSet.ToArray();
                setValues[9] = setValues[15];
                ImmutableHashSet<string> concreteSet = previousSet;
                IImmutableSet<string> setView = previousSet;
                byte[] setBytes = LuminPackSerializer.Serialize(setValues);
                LuminPackSerializer.Deserialize(setBytes, ref concreteSet);
                LuminPackSerializer.Deserialize(setBytes, ref setView);
                if (concreteSet.Count != 32 || !concreteSet.SetEquals(setValues) || !concreteSet.SequenceEqual(setView) || previousSet.Count != 33)
                    throw new Exception("Immutable string set candidate or duplicate handling changed.");
                var jsonSet = LuminPackSerializer.SerializeJson(setValues);
                LuminPackSerializer.DeserializeJson(jsonSet, ref concreteSet);
                LuminPackSerializer.DeserializeJson(jsonSet, ref setView);
                ImmutableSortedSet<string> sortedSet = null;
                LuminPackSerializer.DeserializeJson(jsonSet, ref sortedSet);
                if (concreteSet.Count != 32 || !concreteSet.SetEquals(setValues) || !concreteSet.SequenceEqual(setView) ||
                    !sortedSet.SequenceEqual(setValues.ToImmutableSortedSet()))
                    throw new Exception("Immutable JSON set construction changed.");
                var prior = set;
                bool truncated = false;
                try { LuminPackSerializer.Deserialize(members.AsSpan(0, members.Length - 1), ref set); }
                catch { truncated = true; }
                if (!truncated || !ReferenceEquals(prior, set))
                    throw new Exception("Partial identity set published.");

                IImmutableDictionary<int, long> map = Enumerable.Range(0, 96).ToImmutableDictionary(i => i, i => (long)~i);
                var wire = LuminPackSerializer.Serialize(map);
                IImmutableDictionary<int, long> copy = null;
                LuminPackSerializer.Deserialize(wire, ref copy);
                if (copy is not ImmutableDictionary<int, long> || !map.SequenceEqual(copy))
                    throw new Exception("Incorrect hash map.");
                var stamp = new Stamp { Items = ImmutableList.CreateRange(Enumerable.Range(0, 72)), After = 123 };
                var binary = LuminPackSerializer.Serialize(stamp);
                Stamp first = null;
                Stamp second = null;
                LuminPackSerializer.Deserialize(binary, ref first);
                LuminPackSerializer.Deserialize(binary, ref second);
                if (!first.Items.SequenceEqual(stamp.Items) || !ReferenceEquals(first.Items, second.Items) || second.After != 123)
                    throw new Exception("The repeated member did not consume its complete payload.");
                var json = LuminPackSerializer.SerializeJson(stamp);
                Stamp fromJson = null;
                LuminPackSerializer.DeserializeJson(json, ref fromJson);
                if (!fromJson.Items.SequenceEqual(stamp.Items) || fromJson.After != 123)
                    throw new Exception("JSON list staging changed.");
                var values = Enumerable.Range(0, 151).Select(i => (long)i).ToArray();
                stamp.Items = null;
                stamp.Reversed = ImmutableStack.CreateRange(values);
                binary = LuminPackSerializer.Serialize(stamp);
                LuminPackSerializer.Deserialize(binary, ref first);
                LuminPackSerializer.Deserialize(binary, ref second);
                if (!first.Reversed.SequenceEqual(values.Reverse()) || !ReferenceEquals(first.Reversed, second.Reversed) || second.After != 123)
                    throw new Exception("Immutable stack member or following cursor changed.");
                ImmutableStack<long> concrete = null;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(stamp.Reversed), ref concrete);
                if (!ReferenceEquals(first.Reversed, concrete))
                    throw new Exception("Stack entries did not share a verified payload.");
                stamp.Queue = ImmutableQueue.CreateRange(Enumerable.Repeat(true, 36)).Enqueue(false);
                binary = LuminPackSerializer.Serialize(stamp);
                LuminPackSerializer.Deserialize(binary, ref first);
                if (!stamp.Queue.SequenceEqual(first.Queue) || first.After != 123)
                    throw new Exception("Boolean queue member or following cursor changed.");
                var rawJson = LuminPackSerializer.SerializeJson(stamp.Queue);
                LuminPackSerializer.DeserializeJson(rawJson, ref first.Queue);
                if (!stamp.Queue.SequenceEqual(first.Queue))
                    throw new Exception("Boolean queue changed.");
                var envelope = new Envelope { Numbers = ImmutableQueue.CreateRange(Enumerable.Range(0, 7)) };
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(envelope), ref envelope);
                var numbers = LuminPackSerializer.Serialize(envelope.Numbers);
                ImmutableQueue<int> small = null;
                LuminPackSerializer.Deserialize(numbers, ref small);
                if (!small.SequenceEqual(Enumerable.Range(0, 7)))
                    throw new Exception("Short queue changed.");
                var names = Enumerable.Range(0, 40).Select(i => "name" + i).ToArray();
                IImmutableDictionary<string, string> byName = names.ToImmutableDictionary(key => key, key => key + "!");
                var pairs = LuminPackSerializer.Serialize(byName);
                IImmutableDictionary<string, string> readMap = null;
                LuminPackSerializer.Deserialize(pairs, ref readMap);
                if (!byName.SequenceEqual(readMap))
                    throw new Exception("Incorrect interface text map.");
                var objectJson = LuminPackSerializer.SerializeJson(byName);
                LuminPackSerializer.DeserializeJson(objectJson, ref readMap);
                if (!byName.SequenceEqual(readMap))
                    throw new Exception("Incorrect JSON interface map.");
                IImmutableDictionary<string, string> changedMap = byName.ToImmutableDictionary(pair => pair.Key, pair => pair.Value + "?");
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(changedMap), ref readMap);
                if (!changedMap.SequenceEqual(readMap))
                    throw new Exception("Incorrect JSON interface map after changing the values.");
                IImmutableSet<string> nameSet = names.ToImmutableHashSet();
                var setWire = LuminPackSerializer.Serialize(nameSet);
                LuminPackSerializer.Deserialize(setWire, ref nameSet);
                if (!nameSet.SetEquals(names))
                    throw new Exception("Incorrect interface text set.");
                var offsets = Enumerable.Range(0, 49).ToImmutableSortedDictionary(i => (nint)i, i => "name" + i);
                var ticks = Enumerable.Range(0, 49).ToImmutableSortedDictionary(i => (long)i << 35, i => "name" + i);
                var oldOffsets = offsets;
                var oldTicks = ticks;
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(offsets), ref offsets);
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(ticks), ref ticks);
                if (!ReferenceEquals(oldOffsets, offsets) || !ReferenceEquals(oldTicks, ticks))
                    throw new Exception("Shared immutable key type lost its checked comparison.");
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(ticks), ref ticks);
                LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(offsets), ref offsets);
                if (!ticks.SequenceEqual(oldTicks) || !offsets.SequenceEqual(oldOffsets))
                    throw new Exception("JSON pair decoding changed.");
                var queue = ImmutableQueue.CreateRange(names);
                var queueWire = LuminPackSerializer.Serialize(queue);
                IImmutableQueue<string> view = null;
                LuminPackSerializer.Deserialize(queueWire, ref view);
                if (!view.SequenceEqual(names))
                    throw new Exception("Incorrect queue order.");
                var queueJson = LuminPackSerializer.SerializeJson(view);
                LuminPackSerializer.DeserializeJson(queueJson, ref queue);
                if (!queue.SequenceEqual(names))
                    throw new Exception("Incorrect JSON queue order.");
                IImmutableList<string> textList = ImmutableList.CreateRange(names);
                var concreteTextStack = ImmutableStack.CreateRange(names.Reverse());
                IImmutableStack<string> textStack = concreteTextStack;
                if (LuminPackSerializer.SerializeJson(concreteTextStack) != queueJson || LuminPackSerializer.SerializeJson(textStack) != queueJson)
                    throw new Exception("Incorrect JSON stack order.");
                var strings = LuminPackSerializer.Serialize(names);
                LuminPackSerializer.Deserialize(strings, ref textList);
                LuminPackSerializer.Deserialize(strings, ref textStack);
                LuminPackSerializer.DeserializeJson(queueJson, ref textList);
                LuminPackSerializer.DeserializeJson(queueJson, ref textStack);
                if (!textList.SequenceEqual(names) || !textStack.SequenceEqual(names))
                    throw new Exception("Immutable text sequence changed.");
                var flags = ImmutableList.CreateRange(Enumerable.Repeat(true, 32));
                var encoded = LuminPackSerializer.Serialize(flags);
                ImmutableList<bool> result = null;
                LuminPackSerializer.Deserialize(encoded, ref result);
                if (!flags.SequenceEqual(result))
                    throw new Exception("Boolean list changed.");
            }
        }
        """;
}
