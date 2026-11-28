extern alias ModelBasedAnalyzer;

using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NextGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks C# intrinsic keyword members without changing serialized names.</summary>
internal static class SerializerIntrinsicIdentifierRegression
{
    /// <summary>Runs the same records through compiler interception and the portable IL rewriter.</summary>
    /// <param name="modernReferences">The modern framework and Core references.</param>
    internal static void Run(MetadataReference[] modernReferences)
    {
        const string source = """
            using System;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;

            [LuminPackable]
            public sealed class Order
            {
                [LuminPackOrder(0)] public int @__arglist;
                [LuminPackOrder(1)] public string @__refvalue = "";
                [LuminPackOrder(2)] public int @__makeref;
                [LuminPackOrder(3)] public string @__reftype = "";
                [LuminPackOrder(4)] public int _ordinary;
                [LuminPackOrder(5)] public int __arglistExtra;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
            public sealed class Versioned
            {
                [LuminPackOldName("historical.__arglist")] public int @__arglist;
            }

            public static class Entry
            {
                public static string Check()
                {
                    var input = new Order { @__arglist = 13, @__refvalue = "leaf", @__makeref = 42, @__reftype = "key", _ordinary = 71, __arglistExtra = 17 };
                    var bytes = LuminPackSerializer.Serialize(input);
                    string hex = BitConverter.ToString(bytes);
                    string json = LuminPackSerializer.SerializeJson(input);
                    string utf8 = LuminPackSerializer.SerializeJson<Order, LuminPackUtf8LengthOptions>(input);
                    if (hex != "06-0D-00-00-00-09-00-00-00-6C-65-61-66-2A-00-00-00-07-00-00-00-6B-65-79-47-00-00-00-11-00-00-00" ||
                        json != "{\"__arglist\":13,\"__refvalue\":\"leaf\",\"__makeref\":42,\"__reftype\":\"key\",\"_ordinary\":71,\"__arglistExtra\":17}" ||
                        json != utf8)
                        throw new InvalidOperationException("An intrinsic member changed the wire.");
                    Verify(LuminPackSerializer.Deserialize<Order>(bytes));
                    Verify(LuminPackSerializer.DeserializeJson<Order>(json));
                    Verify(LuminPackSerializer.DeserializeJson<Order, LuminPackUtf8LengthOptions>(utf8));
                    var versioned = new Versioned { @__arglist = 89 };
                    byte[] version = LuminPackSerializer.Serialize(versioned);
                    const string former = "{\"historical.__arglist\":89}";
                    if (LuminPackSerializer.Deserialize<Versioned>(version).@__arglist != 89 ||
                        LuminPackSerializer.SerializeJson(versioned) != "{\"__arglist\":89}" ||
                        LuminPackSerializer.DeserializeJson<Versioned>(former).@__arglist != 89 ||
                        LuminPackSerializer.DeserializeJson<Versioned, LuminPackUtf8LengthOptions>(former).@__arglist != 89 ||
                        LuminPackSerializer.DeserializeJson<Versioned>("{\"historical.@__arglist\":89}").@__arglist != 0)
                        throw new InvalidOperationException("A literal former name changed.");
                    return hex + json + BitConverter.ToString(version);
                }

                private static void Verify(Order value)
                {
                    if (value.@__arglist != 13 || value.@__refvalue != "leaf" || value.@__makeref != 42 ||
                        value.@__reftype != "key" || value._ordinary != 71 || value.__arglistExtra != 17)
                        throw new InvalidOperationException("An intrinsic member failed to round trip.");
                }
            }
            """;

        string modern = Compile(source, modernReferences, portable: false);
        string portable = Compile(source, CompatibilityCompilationReferences.Create(), portable: true);
        if (modern != portable)
            throw new InvalidOperationException("Intrinsic member contracts differ across C# 9 and C# 13.");
        Console.WriteLine("Intrinsic keyword members and exact former names round trip on C# 9 and C# 13.");
    }

    /// <summary>Generates and runs one consumer with its matching Core asset.</summary>
    /// <param name="source">The annotated record and call sites.</param>
    /// <param name="references">The exact compiler references for the selected target.</param>
    /// <param name="portable">Whether to use C# 9 and apply the IL rewriter.</param>
    /// <returns>The consumer's wire transcript.</returns>
    private static string Compile(string source, MetadataReference[] references, bool portable)
    {
        var parse = portable
            ? new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: ["NETSTANDARD2_1", "LUMINPACK_IL_REWRITE"])
            : new CSharpParseOptions(LanguageVersion.CSharp13,
                preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER", "NET11_0_OR_GREATER"])
                .WithFeatures([new("InterceptorsNamespaces", "LuminPack")]);
        var input = CSharpCompilation.Create("IntrinsicKeywords" + parse.LanguageVersion,
            [CSharpSyntaxTree.ParseText(source, parse, "IntrinsicKeywords.cs")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        CSharpGeneratorDriver.Create([new NextGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        if (!emitted.Success || diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(emitted.Diagnostics)
                .Where(item => item.Severity == DiagnosticSeverity.Error)));

        var context = new AssemblyLoadContext(input.AssemblyName!, isCollectible: true);
        try
        {
            if (portable)
            {
                string[] paths = references.OfType<PortableExecutableReference>().Select(reference => reference.FilePath!).ToArray();
                var rewritten = LuminPack.Build.StaticCallAssembly.Rewrite(image.ToArray(), [], paths);
                if (rewritten is not { Calls: > 0 })
                    throw new InvalidOperationException("Intrinsic keyword calls did not reach IL rewriting.");
                context.LoadFromAssemblyPath(paths.Single(path => Path.GetFileName(path) == "LuminPack.Core.dll"));
                image.SetLength(0);
                image.Write(rewritten.Pe);
            }
            image.Position = 0;
            return (string)context.LoadFromStream(image).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }
}
