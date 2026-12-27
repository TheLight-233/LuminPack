extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that integer array runs follow the actual Core surface through incremental edits.</summary>
internal static class SerializerIntegerArrayReadRegression
{
    /// <summary>Compiles the integer runs with individual reader operations omitted and restored.</summary>
    /// <param name="references">The consumer's framework and runtime metadata.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var reduced = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryRentIntegerArray"));
        var noLocal = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadLocalIntegerRun"));
        var noCommit = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackMarshal.CommitJsonList"));
        var noPrimitive = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryRentPrimitiveArray"));
        var noRows = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.ReadFreshFloatingPointRows"));
        var noFreshNumbers = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadFreshFloatingPointArray"));
        var noFloatingWriter = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.WriteFloatingPointRun"));
        var noFloating = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryRentFloatingPointArray"));
        var noStrict = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.IsBuiltInStrictJson"));
        var noNamed = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadNamedField"));
        var noObjectEnd = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadObjectEnd"));
        var noFollowing = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.TryReadFollowingProperty"));
        var noStringReader = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.ReadFreshStringRun"));
        var noExistingStrings = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.ReadExistingStringRun"));
        var noPrefix = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonReader.CountAndMatchStringArray"));
        var noStringWriter = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackJsonWriter.WriteStringRun"));
        var noAppend = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "LuminPackCollectionAccess.AppendConcurrentQueueValues"));
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var current = CSharpCompilation.Create("IntegerArrayRead" + mode,
                [CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode, StringComparison.Ordinal), parse, "IntegerArrays.cs")],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            GeneratorDriver driver = Create();
            foreach (var metadata in new[] { original, reduced, noLocal, noCommit, noPrimitive, noFloating, noRows, noFreshNumbers, noFloatingWriter, noStrict, noFollowing, noObjectEnd, noNamed,
                noStringReader, noExistingStrings, noPrefix, noStringWriter, noAppend, original })
            {
                bool intact = metadata != reduced;
                var input = metadata == original ? current : current.ReplaceReference(original, metadata);
                driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
                using var image = new MemoryStream();
                var emit = output.Emit(image);
                if (!emit.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
                    throw new InvalidOperationException(string.Join("\n", emit.Diagnostics.Concat(diagnostics)
                        .Where(item => item.Severity == DiagnosticSeverity.Error)));
                string[] generated = Sources(driver);
                if (!generated.SequenceEqual(Sources(Create().RunGenerators(input))))
                    throw new InvalidOperationException("Stale integer run capability in " + mode);
                string all = string.Join("\n", generated);
                int calls = all.Split(".TryRentIntegerArray<", StringSplitOptions.None).Length - 1;
                bool local = intact && metadata != noLocal;
                if (all.Contains(".TryReadLocalIntegerRun<", StringComparison.Ordinal) != local ||
                    all.Contains("stackalloc int[64]", StringComparison.Ordinal) != local ||
                    all.Contains("stackalloc long[32]", StringComparison.Ordinal) != local)
                    throw new InvalidOperationException("Incorrect local integer staging in " + mode);
                if (all.Contains("priorItems = value is null ? null :", StringComparison.Ordinal) != intact ||
                    all.Contains("priorItems = wrapperList;", StringComparison.Ordinal) != intact)
                    throw new InvalidOperationException("Incorrect integer wrapper checks in " + mode);
                if (all.Contains(".AppendConcurrentQueueValues(", StringComparison.Ordinal) != (intact && metadata != noAppend))
                    throw new InvalidOperationException("Incorrect queue publication in " + mode);
                if (all.Contains(".CommitJsonList(", StringComparison.Ordinal) != (metadata != noCommit) ||
                    metadata == noCommit && !all.Contains(".GetListSpan(runList, runCount)", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect JSON list publication in " + mode);
                int primitives = all.Split(".TryRentPrimitiveArray<", StringSplitOptions.None).Length - 1;
                if (metadata == noPrimitive ? primitives != 0 : primitives < 9)
                    throw new InvalidOperationException("Incorrect Boolean or nullable run in " + mode + " with " + primitives + " calls.");
                int floats = all.Split(".TryRentFloatingPointArray<", StringSplitOptions.None).Length - 1;
                if (metadata == noFloating ? floats != 0 : floats < 7)
                    throw new InvalidOperationException("Incorrect floating-point run in " + mode + " with " + floats + " calls.");
                if (all.Contains(".ReadFreshFloatingPointRows<", StringComparison.Ordinal) != (metadata != noRows))
                    throw new InvalidOperationException("Incorrect floating-point row capability in " + mode);
                int freshNumbers = all.Split(".TryReadFreshFloatingPointArray<", StringSplitOptions.None).Length - 1;
                // With no floating writer the two scalar arrays share a generic owner.
                bool sharedNumbers = metadata == noFloatingWriter;
                int expectedNumbers = metadata == noFreshNumbers || metadata == noFloating ? 0 : sharedNumbers ? 1 : 2;
                if (freshNumbers != expectedNumbers ||
                    (sharedNumbers && !all.Contains(".TryReadFreshFloatingPointArray<TLuminProfile, T>", StringComparison.Ordinal)) ||
                    (expectedNumbers > 0 && new[] { "float", "double" }.Any(type => !all.Contains(
                        sharedNumbers ? "ArrayOfUnmanagedFormatter<" + type + "," : ".TryReadFreshFloatingPointArray<TLuminProfile, " + type + ">",
                        StringComparison.Ordinal))))
                    throw new InvalidOperationException("Incorrect fresh number arrays in " + mode + " with " + freshNumbers + " calls.");
                int floatWrites = all.Split(".WriteFloatingPointRun<", StringSplitOptions.None).Length - 1;
                if (metadata == noFloatingWriter ? floatWrites != 0 : floatWrites < 7)
                    throw new InvalidOperationException("Incorrect floating-point writer in " + mode + " with " + floatWrites + " calls.");
                int fresh = all.Split(".IsBuiltInStrictJson<", StringSplitOptions.None).Length - 1;
                bool listRun = metadata != noStrict && metadata != noStringWriter;
                if (fresh != (metadata == noStrict ? 0 : listRun ? 3 : 2))
                    throw new InvalidOperationException("Incorrect strict array eligibility in " + mode + " with " + fresh + " calls.");
                int named = all.Split(".TryReadNamedField<", StringSplitOptions.None).Length - 1;
                if (metadata == noNamed ? named != 0 : named < 10)
                    throw new InvalidOperationException("Incorrect fixed field selection in " + mode + " with " + named + " calls.");
                bool objectEnd = metadata != noObjectEnd && metadata != noFollowing;
                if (all.Contains(".TryReadObjectEnd<", StringComparison.Ordinal) != objectEnd ||
                    all.Contains("goto luminJsonObjectComplete;", StringComparison.Ordinal) != objectEnd)
                    throw new InvalidOperationException("Incorrect closing property selection in " + mode);
                if (all.Contains(".TryReadFollowingProperty<", StringComparison.Ordinal) != (metadata != noFollowing) ||
                    all.Contains(".Utf8Head.StagedCount,", StringComparison.Ordinal) != (metadata != noFollowing) ||
                    all.Contains("propertyIndex == 0 ? reader.TryReadPropertyName<", StringComparison.Ordinal) != (metadata != noFollowing) ||
                    !all.Contains(".TryReadOrderedJsonProperty<", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect adjacent property selection or fallback in " + mode);
                int strings = all.Split(".ReadFreshStringRun<", StringSplitOptions.None).Length - 1;
                if (all.Contains(".CountAndMatchStringArray<", StringComparison.Ordinal) == (metadata == noPrefix))
                    throw new InvalidOperationException("Stale JSON array prefix selection in " + mode);
                int existing = all.Split(".ReadExistingStringRun<", StringSplitOptions.None).Length - 1;
                int stringWrites = all.Split(".WriteStringRun<", StringSplitOptions.None).Length - 1;
                if (strings != (metadata == noStringReader ? 0 : 2) || existing != (metadata == noExistingStrings ? 0 : 3) ||
                    stringWrites != (metadata == noStringWriter ? 0 : listRun ? 2 : 1) ||
                    all.Contains("writer.WriteStringRun<TOptions>(span)", StringComparison.Ordinal) != listRun ||
                    !all.Contains("writer.WriteElement<TOptions>(", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect string array or list run in " + mode + " with " + strings + " fresh and " + existing + " existing readers.");
                int minimum = metadata == noAppend ? 27 : 28;
                int matches = driver.GetRunResult().GeneratedTrees
                    .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
                    // Binary immutable readers pass an explicit fourth argument even without the JSON run operation.
                    .Count(call => call.ArgumentList.Arguments.Count == 3 && call.Expression is MemberAccessExpressionSyntax
                        { Name: GenericNameSyntax { Identifier.ValueText: "TryMatch" } method } &&
                        output.GetSemanticModel(call.SyntaxTree).GetTypeInfo(method.TypeArgumentList.Arguments[0])
                            .Type?.ContainingNamespace?.ToDisplayString() == "System.Collections.Immutable");
                if (intact ? matches < 9 : matches != 0)
                    throw new InvalidOperationException("Incorrect immutable run selection in " + mode + " with " + matches + " matches.");
                if (intact ? calls < minimum : calls != 0)
                    throw new InvalidOperationException("Incorrect integer run selection in " + mode + " for intact=" + intact + " with " + calls + " calls.");
                if (!all.Contains("CountArrayElements<", StringComparison.Ordinal))
                    throw new InvalidOperationException("Missing array fallback in " + mode);
            }
        }
        Console.WriteLine("Verified checked primitive array calls and fallback in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
    }

    private const string Source = """
        using System;
        using System.Buffers;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Option;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        public enum Category : short { Default, Special }
        [LuminPackable, Serializable] public sealed partial class PlainItem
        {
            [System.ComponentModel.Description("Name")] public string Name;
            public Category Kind;
            public int[] Values;
            public static PlainItem Create() => new PlainItem();
        }
        [LuminPackable] public sealed partial class RentedItem
        {
            public int Value;
            [LuminPackPoolRent] public static RentedItem Rent() => new RentedItem();
        }
        [LuminPackable] public sealed partial class StaticHookItem
        {
            public int Value;
            [LuminPackOnDeserializing] public static void Before() { }
        }
        [LuminPackable] public sealed partial class PolicyItem
        {
            public int Value;
            [LuminPackIgnore] public int Other;
        }
        [LuminPackable] public sealed partial class InitializedItem
        {
            public string Name = "default";
            public int StagedCount;
        }
        [LuminPackable] public sealed partial class ObservedItem
        {
            public string Name;
            [LuminPackOnDeserialized] public void Done() { }
        }
        [LuminPackable] public sealed partial class NestedObserver { public ObservedItem[] Children; }
        public static class IntegerEntry
        {
            public static void Components(string json)
            {
                _ = LuminPackSerializer.DeserializeJson<PriorityQueue<int, int>>(json);
                _ = LuminPackSerializer.DeserializeJson<KeyValuePair<int, string>>(json);
                _ = LuminPackSerializer.DeserializeJson<Tuple<int, string, bool>>(json);
                _ = LuminPackSerializer.DeserializeJson<ValueTuple<int, string, bool>>(json);
            }

            public static void Strings(string json, ref string[] items, ref List<string> list)
            {
                _ = LuminPackSerializer.SerializeJson(items);
                _ = LuminPackSerializer.SerializeJson(list);
                LuminPackSerializer.DeserializeJson(json, ref items);
                LuminPackSerializer.DeserializeJson(json, ref list);
            }

            public static void ReadRecords(string json, ref PlainItem[] plain, ref InitializedItem[] initialized,
                ref ObservedItem[] observed, ref NestedObserver[] nested, ref StaticHookItem[] hooks,
                ref RentedItem[] rented, ref PolicyItem[] policies)
            {
                LuminPackSerializer.DeserializeJson(json, ref plain);
                LuminPackSerializer.DeserializeJson(json, ref initialized);
                LuminPackSerializer.DeserializeJson(json, ref observed);
                LuminPackSerializer.DeserializeJson(json, ref nested);
                LuminPackSerializer.DeserializeJson(json, ref hooks);
                LuminPackSerializer.DeserializeJson(json, ref rented);
                LuminPackSerializer.DeserializeJson(json, ref policies);
            }

            public static void ReadRows(string json, ref float[][] singles, ref double[][] doubles)
            {
                LuminPackSerializer.DeserializeJson(json, ref singles);
                LuminPackSerializer.DeserializeJson(json, ref doubles);
            }

            public static void ReadNumbers(string json, ref float[] singles, ref double[] doubles, ref List<float> list,
                ref Memory<double> memory, ref ReadOnlyMemory<float> readOnly, ref ReadOnlySequence<double> sequence,
                ref ArraySegment<float> segment, ref ImmutableArray<double> immutable)
            {
                _ = LuminPackSerializer.SerializeJson(singles);
                _ = LuminPackSerializer.SerializeJson(doubles);
                _ = LuminPackSerializer.SerializeJson(list);
                _ = LuminPackSerializer.SerializeJson(memory);
                _ = LuminPackSerializer.SerializeJson(readOnly);
                _ = LuminPackSerializer.SerializeJson(sequence);
                _ = LuminPackSerializer.SerializeJson(segment);
                _ = LuminPackSerializer.SerializeJson(immutable);
                LuminPackSerializer.DeserializeJson(json, ref singles);
                LuminPackSerializer.DeserializeJson(json, ref doubles);
                LuminPackSerializer.DeserializeJson(json, ref list);
                LuminPackSerializer.DeserializeJson(json, ref memory);
                LuminPackSerializer.DeserializeJson(json, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref sequence);
                LuminPackSerializer.DeserializeJson(json, ref segment);
                LuminPackSerializer.DeserializeJson(json, ref immutable);
            }

            public static void ReadOptional(string json, ref int?[] nullable, ref List<ulong?> large,
                ref bool[] flags, ref List<bool?> optionalFlags, ref Memory<short?> memory,
                ref ReadOnlyMemory<byte?> readOnly, ref ReadOnlySequence<uint?> sequence,
                ref ArraySegment<long?> segment, ref ImmutableArray<sbyte?> immutable)
            {
                LuminPackSerializer.DeserializeJson(json, ref nullable);
                LuminPackSerializer.DeserializeJson(json, ref large);
                LuminPackSerializer.DeserializeJson(json, ref flags);
                LuminPackSerializer.DeserializeJson(json, ref optionalFlags);
                LuminPackSerializer.DeserializeJson(json, ref memory);
                LuminPackSerializer.DeserializeJson(json, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref sequence);
                LuminPackSerializer.DeserializeJson(json, ref segment);
                LuminPackSerializer.DeserializeJson(json, ref immutable);
            }

            public static void ReadWrapped(string json, ref System.Collections.ObjectModel.Collection<int> mutable,
                ref System.Collections.ObjectModel.ObservableCollection<long> observable,
                ref System.Collections.ObjectModel.ReadOnlyCollection<short> readOnly,
                ref System.Collections.ObjectModel.ReadOnlyObservableCollection<sbyte> readOnlyObservable,
                ref System.Runtime.CompilerServices.ReadOnlyCollectionBuilder<ushort> builder)
            {
                LuminPackSerializer.DeserializeJson(json, ref mutable);
                LuminPackSerializer.DeserializeJson(json, ref observable);
                LuminPackSerializer.DeserializeJson(json, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref readOnlyObservable);
                LuminPackSerializer.DeserializeJson(json, ref builder);
            }

            public static void Read(string json, ref int[] numbers, ref long[,] rectangle, ref List<ushort> list,
                ref Memory<short> memory, ref ReadOnlyMemory<uint> readOnly, ref ReadOnlySequence<ulong> sequence,
                ref ArraySegment<byte> segment, ref ImmutableArray<sbyte> immutable, ref short[] other, ref uint[] shared,
                ref IList<long> mutable, ref IReadOnlyList<int> view, ref ISet<int> distinct, ref HashSet<short> set,
                ref Queue<int> queue, ref Stack<int> stack, ref LinkedList<ushort> linked,
                ref ConcurrentBag<int> bag, ref ConcurrentQueue<long> concurrent, ref ConcurrentStack<uint> lifo,
                ref BlockingCollection<ushort> blocking, ref ImmutableList<int> nodes, ref ImmutableStack<ushort> top,
                ref ImmutableQueue<long> fifo, ref ImmutableHashSet<ulong> hashed, ref ImmutableSortedSet<int> sorted,
                ref IImmutableList<uint> nodeView, ref IImmutableQueue<short> fifoView, ref IImmutableSet<int> setView,
                ref IImmutableStack<sbyte> stackView)
            {
                LuminPackSerializer.DeserializeJson(json, ref numbers);
                LuminPackSerializer.DeserializeJson(json, ref rectangle);
                LuminPackSerializer.DeserializeJson(json, ref list);
                LuminPackSerializer.DeserializeJson(json, ref memory);
                LuminPackSerializer.DeserializeJson(json, ref readOnly);
                LuminPackSerializer.DeserializeJson(json, ref sequence);
                LuminPackSerializer.DeserializeJson(json, ref segment);
                LuminPackSerializer.DeserializeJson(json, ref immutable);
                LuminPackSerializer.DeserializeJson(json, ref other);
                LuminPackSerializer.DeserializeJson(json, ref shared);
                LuminPackSerializer.DeserializeJson(json, ref mutable);
                LuminPackSerializer.DeserializeJson(json, ref view);
                LuminPackSerializer.DeserializeJson(json, ref distinct);
                LuminPackSerializer.DeserializeJson(json, ref set);
                LuminPackSerializer.DeserializeJson(json, ref queue);
                LuminPackSerializer.DeserializeJson(json, ref stack);
                LuminPackSerializer.DeserializeJson(json, ref linked);
                LuminPackSerializer.DeserializeJson(json, ref bag);
                LuminPackSerializer.DeserializeJson(json, ref concurrent);
                LuminPackSerializer.DeserializeJson(json, ref lifo);
                LuminPackSerializer.DeserializeJson(json, ref blocking);
                LuminPackSerializer.DeserializeJson(json, ref nodes);
                LuminPackSerializer.DeserializeJson(json, ref top);
                LuminPackSerializer.DeserializeJson(json, ref fifo);
                LuminPackSerializer.DeserializeJson(json, ref hashed);
                LuminPackSerializer.DeserializeJson(json, ref sorted);
                LuminPackSerializer.DeserializeJson(json, ref nodeView);
                LuminPackSerializer.DeserializeJson(json, ref fifoView);
                LuminPackSerializer.DeserializeJson(json, ref setView);
                LuminPackSerializer.DeserializeJson(json, ref stackView);
            }
        }
        """;
}
