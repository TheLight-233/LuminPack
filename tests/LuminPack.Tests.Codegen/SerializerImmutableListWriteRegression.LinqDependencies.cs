extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

internal static partial class SerializerImmutableListWriteRegression
{
    /// <summary>Retains implicit LINQ element sequences for roots and nested objects in every generation tier.</summary>
    /// <param name="references">The actual platform and runtime references.</param>
    internal static void RunLinqDependencies(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            using LuminPack.Utility;
            [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [LuminPackable] public sealed partial class LinqEnvelope
            {
                public IGrouping<string,int> Group;
                public ILookup<string,int> Lookup;
                public int Tail;
            }
            public static class LinqDependencyEntry
            {
                public static void Check()
                {
                    Check<LuminPackUtf8LengthOptions>();Check<LuminPackUtf16LengthOptions>();
                    Check<LuminPackUtf8TokenOptions>();Check<LuminPackUtf16TokenOptions>();
                    ILookup<int,int> onlyLookup=new[]{1,2,3,4}.ToLookup(x=>x%2);
                    byte[] encoded=LuminPackSerializer.Serialize(onlyLookup);
                    ILookup<int,int> decoded=null;
                    LuminPackSerializer.Deserialize(encoded,ref decoded);
                    if(decoded.Count!=2||!decoded[0].SequenceEqual(new[]{2,4})||!decoded[1].SequenceEqual(new[]{1,3}))
                        throw new Exception("Lookup-only grouping capture changed element order.");
                    CheckEmptyLookup();
                }
                private static void CheckEmptyLookup()
                {
                    ILookup<string,int> empty = Array.Empty<string>().ToLookup(static key => key, static key => key.Length);
                    byte[] wire = LuminPackSerializer.Serialize(empty);
                    ILookup<string,int> first = null;
                    ILookup<string,int> second = new[] { "key" }.ToLookup(static key => key, static key => key.Length);
                    if (LuminPackSerializer.Deserialize(wire, ref first) != wire.Length ||
                        LuminPackSerializer.Deserialize(wire, ref second) != wire.Length ||
                        first is not LuminPackLookup<string,int> lookup || second is not LuminPackLookup<string,int> ||
                        ReferenceEquals(first, second) || first.Count != 0 || second.Count != 0 ||
                        first.Contains("key") || first["key"].Any() || first.Any() || lookup.GetEntryEnumerator().MoveNext())
                        throw new Exception("Empty lookups changed their identity, storage contract or cursor.");
                }
                private static void Check<P>()where P:struct,ILuminPackOptions
                {
                    using var output=new LuminBufferWriter(true);
                    int[] items={1,2,3};IGrouping<string,int> group=items.GroupBy(x=>"key").First();
                    ILookup<string,int> lookup=items.ToLookup(x=>"key");
                    foreach(bool json in new[]{false,true})
                    {
                        output.ResetWrittenCount();if(json)LuminPackSerializer.SerializeJson<IGrouping<string, int>, P>(group,output);else LuminPackSerializer.Serialize<IGrouping<string, int>, P>(group,output);
                        IGrouping<string,int> result=null;
                        if(json)LuminPackSerializer.DeserializeJson<IGrouping<string, int>, P>(output.GetSpan(),ref result);else LuminPackSerializer.Deserialize<IGrouping<string, int>, P>(output.GetSpan(),ref result);
                        if(result.Key!="key"||!result.SequenceEqual(items))throw new Exception("Grouping dependencies changed.");
                        output.ResetWrittenCount();if(json)LuminPackSerializer.SerializeJson<ILookup<string, int>, P>(lookup,output);else LuminPackSerializer.Serialize<ILookup<string, int>, P>(lookup,output);
                        ILookup<string,int> table=null;
                        if(json)LuminPackSerializer.DeserializeJson<ILookup<string, int>, P>(output.GetSpan(),ref table);else LuminPackSerializer.Deserialize<ILookup<string, int>, P>(output.GetSpan(),ref table);
                        if(table.Count!=1||!table["key"].SequenceEqual(items))throw new Exception("Lookup dependencies changed.");
                        byte[] expectedLookup=output.GetSpan().ToArray();
                        output.ResetWrittenCount();
                        if(json)LuminPackSerializer.SerializeJson<ILookup<string, int>, P>(table,output);else LuminPackSerializer.Serialize<ILookup<string, int>, P>(table,output);
                        if(!output.GetSpan().SequenceEqual(expectedLookup))throw new Exception("Owned lookup traversal changed the wire.");

                        ILookup<string,int> empty=LuminPackLookup<string,int>.CreateEmpty();
                        for(int i=0;i<24;i++)WriteEmptyLookup<P>(output,empty,json);
                        long start=GC.GetAllocatedBytesForCurrentThread();
                        for(int i=0;i<24;i++)WriteEmptyLookup<P>(output,empty,json);
                        if(GC.GetAllocatedBytesForCurrentThread()!=start)throw new Exception("Owned empty lookup traversal allocated.");

                        var value=new LinqEnvelope{Group=group,Lookup=lookup,Tail=137};
                        output.ResetWrittenCount();if(json)LuminPackSerializer.SerializeJson<LinqEnvelope, P>(value,output);else LuminPackSerializer.Serialize<LinqEnvelope, P>(value,output);
                        LinqEnvelope envelope=null;
                        if(json)LuminPackSerializer.DeserializeJson<LinqEnvelope, P>(output.GetSpan(),ref envelope);else LuminPackSerializer.Deserialize<LinqEnvelope, P>(output.GetSpan(),ref envelope);
                        if(envelope.Tail!=137||!envelope.Group.SequenceEqual(items)||!envelope.Lookup["key"].SequenceEqual(items))throw new Exception("Nested LINQ dependencies changed.");
                    }
                    CheckOwnedGrouping<P>(group,output);
                }
                private static void CheckOwnedGrouping<P>(IGrouping<string,int> source,LuminBufferWriter output)
                    where P:struct,ILuminPackOptions
                {
                    foreach(bool jsonSource in new[]{false,true})
                    {
                        output.ResetWrittenCount();
                        WriteGrouping<P>(source,output,jsonSource);
                        IGrouping<string,int> restored=null;
                        if(jsonSource)LuminPackSerializer.DeserializeJson<IGrouping<string,int>,P>(output.GetSpan(),ref restored);
                        else LuminPackSerializer.Deserialize<IGrouping<string,int>,P>(output.GetSpan(),ref restored);
                        foreach(bool json in new[]{false,true})
                        {
                            output.ResetWrittenCount();
                            WriteGrouping<P>(source,output,json);
                            byte[] wire=output.GetSpan().ToArray();
                            for(int i=0;i<24;i++)
                            {
                                output.ResetWrittenCount();
                                WriteGrouping<P>(restored,output,json);
                            }
                            long start=GC.GetAllocatedBytesForCurrentThread();
                            for(int i=0;i<24;i++)
                            {
                                output.ResetWrittenCount();
                                WriteGrouping<P>(restored,output,json);
                            }
                            if(GC.GetAllocatedBytesForCurrentThread()!=start||!output.GetSpan().SequenceEqual(wire))
                                throw new Exception("Owned grouping traversal allocated or changed the wire.");
                        }
                    }
                }
                private static void WriteGrouping<P>(IGrouping<string,int> group,LuminBufferWriter output,bool json)
                    where P:struct,ILuminPackOptions
                {
                    if(json)LuminPackSerializer.SerializeJson<IGrouping<string,int>,P>(group,output);
                    else LuminPackSerializer.Serialize<IGrouping<string,int>,P>(group,output);
                }
                private static void WriteEmptyLookup<P>(LuminBufferWriter output, ILookup<string,int> empty, bool json)
                    where P:struct,ILuminPackOptions
                {
                    output.ResetWrittenCount();
                    if(json)LuminPackSerializer.SerializeJson<ILookup<string, int>, P>(empty,output);else LuminPackSerializer.Serialize<ILookup<string, int>, P>(empty,output);
                }
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"]).WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        string path = typeof(LuminPack.Core.LuminPackReader).Assembly.Location;
        var original = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var noSpan = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "TryGetFrameworkGroupingSpan"));
        var noLookup = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "TryGetFrameworkLookupEntries"));
        var noNext = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path, "FrameworkLookupEntries`2.Next"));
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var compilation = CSharpCompilation.Create("LinqDependencies" + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Entry.cs")], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
            var generated = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Require(generated.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Any(method => method.ParameterList.Parameters.Any(parameter => parameter.Type?.DescendantNodesAndSelf().OfType<GenericNameSyntax>()
                    .Any(name => name.Identifier.ValueText == "IGrouping" && name.TypeArgumentList.Arguments.Count == 2 &&
                        name.TypeArgumentList.Arguments.All(argument => argument is PredefinedTypeSyntax scalar && scalar.Keyword.IsKind(SyntaxKind.IntKeyword))) == true) &&
                    method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is MemberAccessExpressionSyntax access &&
                        access.Name.Identifier.ValueText == "TryGetFrameworkGroupingSpan")),
                "The implicitly published lookup grouping did not retain its verified span capability.");
            GeneratorDriver driver = generated;
            foreach (var reference in new[] { noSpan, noLookup, noNext, original })
            {
                var modified = reference == original ? compilation : compilation.ReplaceReference(original, reference);
                driver = driver.RunGeneratorsAndUpdateCompilation(modified, out var result, out var changes);
                using var binary = new MemoryStream();
                var build = result.Emit(binary);
                Require(build.Success && !changes.Any(item => item.Severity == DiagnosticSeverity.Error),
                    string.Join(Environment.NewLine, build.Diagnostics.Concat(changes).Where(item => item.Severity == DiagnosticSeverity.Error)));
                var calls = driver.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()).Select(call => (call.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText)
                    .ToHashSet();
                Require(calls.Contains("TryGetFrameworkGroupingSpan") == (reference != noSpan) &&
                    calls.Contains("GetFrameworkGroupingCopySource"), "Missing grouping span fallback in " + mode);
                Require(calls.Contains("TryGetFrameworkLookupEntries") == (reference != noLookup && reference != noNext),
                    "Incorrect framework lookup traversal in " + mode);
            }
            var entryLoops = generated.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>())
                .Where(method => method.Identifier.ValueText == "WriteOwnedEntries").ToArray();
            var writers = entryLoops.Select(method => output.GetSemanticModel(method.SyntaxTree)
                .GetDeclaredSymbol(method)!.Parameters[0].Type).ToHashSet(SymbolEqualityComparer.Default);
            Require(writers.Contains(output.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter")) &&
                writers.Contains(output.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter")) &&
                entryLoops.All(method => method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "GetEntryEnumerator")),
                "Owned lookup writers did not retain both outlined entry loops.");
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
            Assembly.Load(image.ToArray()).GetType("LinqDependencyEntry")!.GetMethod("Check")!.Invoke(null, null);
        }
        Console.WriteLine("Passed implicit LINQ formatter roots and object fields in four generation tiers and four profiles.");
    }
}
