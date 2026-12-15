extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks raw immutable interfaces, payload comparisons and optional construction helpers in Next.</summary>
internal static class SerializerImmutablePayloadRegression
{
    /// <summary>Runs the same binary and JSON fixture after changing only the Core API surface.</summary>
    /// <param name="references">The consumer's actual references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string List = "CreateImmutableList";
        const string Dictionary = "CreateImmutableDictionary";
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
            .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        string[][] omissions = [[], [List], [Dictionary], [List, Dictionary], []];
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
                foreach (string helper in new[] { List, Dictionary })
                    if (all.Contains("." + helper + "(", StringComparison.Ordinal) ==
                        missing.Contains(helper))
                        throw new InvalidOperationException("Incorrect selection of " + helper + " in " + mode);
                if (!all.Contains("LuminImmutablePayload.TryRead<global::System.Collections.Immutable.ImmutableList<int>>", StringComparison.Ordinal) ||
                    all.Contains("LuminImmutablePayload.TryRead<global::System.Collections.Immutable.ImmutableList<bool>>", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect checked scalar gate in " + mode);
                Assembly.Load(image.ToArray()).GetType("PayloadCases")!.GetMethod("Check")!.Invoke(null, null);
            }
        }
        Console.WriteLine("Verified scalar immutable payloads and staged interface fallbacks in four tiers.");

        GeneratorDriver Create() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);

        static string[] Sources(GeneratorDriver driver) =>
            driver.GetRunResult().GeneratedTrees.Select(tree => tree.GetText().ToString()).ToArray();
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
            public int After;
        }

        public static class PayloadCases
        {
            public static void Check()
            {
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
