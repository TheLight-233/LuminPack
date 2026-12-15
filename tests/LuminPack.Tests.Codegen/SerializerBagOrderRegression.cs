extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks Add order on the shipped generator's root, member and fallback paths.</summary>
internal static class SerializerBagOrderRegression
{
    /// <summary>Runs the same binary and JSON fixture after changing only the Core API surface.</summary>
    /// <param name="references">The consumer's actual references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string Raw = "TryWriteConcurrentBagRawInAddOrder";
        const string Lease = "RentConcurrentBagInAddOrder";
        const string Root = "TryWriteRetainedBag";
        const string Append = "TryAppendStagedBag";
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        string[][] omissions = [[], [Raw], [Lease], [Root], [Append], [Raw, Lease, Root, Append], []];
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
                    throw new InvalidOperationException("Stale bag order capability in " + mode);
                string all = string.Join("\n", generated);
                foreach (string helper in new[] { Raw, Lease, Root, Append })
                    if (all.Contains("." + helper + "(", StringComparison.Ordinal) ==
                        (missing.Contains(helper) || helper == Root && missing.Contains(Raw)))
                        throw new InvalidOperationException("Incorrect selection of " + helper + " in " + mode);
                Assembly.Load(image.ToArray()).GetType("BagCases")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified raw, string and object bag wire order with and without each helper in four tiers.");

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

        public static class BagCases
        {
            public static void Check()
            {
                using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                foreach (int size in new[] { 0, 7, 8, 31, 32, 64, 1024, 4097 })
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
                }
                int[] values = { 5, -1, 3, 3, 99 };
                string[] names = { "one", null, "", "three" };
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
