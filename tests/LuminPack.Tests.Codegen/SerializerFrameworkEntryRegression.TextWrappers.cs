extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

internal static partial class SerializerFrameworkEntryRegression
{
    /// <summary>Checks compact names together with text identifiers and lazy payloads in both formats.</summary>
    /// <param name="references">The actual target metadata references.</param>
    internal static void RunTextWrappers(MetadataReference[] references)
    {
        VerifyTypeNamePattern();
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"]).WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var compilation = CSharpCompilation.Create("TextWrappers" + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(TextWrapperSource.Replace("MODE", mode, StringComparison.Ordinal), parse, "TextWrappers.cs")], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
            var driver = Create(parse).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Execute(output);
            VerifyNextCulture(compilation, parse, mode);
            VerifyNextStringSequence(compilation, parse, mode);
            if (mode == "Minimal") VerifyTypeNameCapability(compilation, references, parse, driver);
        }
        Console.WriteLine("Passed type-name wire forms and allocations, culture/URI/lazy graph round trips, failure publication and runtime capability edits in four tiers.");
    }

    /// <summary>Checks Next member readers with and without the compact runtime operation.</summary>
    /// <param name="compilation">The existing consumer, including its generation tier.</param>
    /// <param name="parse">The target parser configuration.</param>
    /// <param name="mode">The consumer generation tier.</param>
    private static void VerifyNextCulture(CSharpCompilation compilation, CSharpParseOptions parse, string mode)
    {
        const string source = """
            using System;
            using System.Globalization;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [LuminPackable]
            public sealed class Locale { public CultureInfo Culture; }
            public static class FrameworkEntry
            {
                public static void Check()
                {
                    var bytes = LuminPackSerializer.Serialize(new Locale { Culture = CultureInfo.GetCultureInfo("fr-FR") });
                    for (int i = 0; i < 5; i++)
                    {
                        if (i == 3) CultureInfo.InvariantCulture.ClearCachedData();
                        var result = LuminPackSerializer.Deserialize<Locale>(bytes.AsSpan());
                        if (!ReferenceEquals(result.Culture, CultureInfo.GetCultureInfo("fr-FR")))
                            throw new InvalidOperationException("Stale culture in a generated payload.");
                    }
                }
            }
            """;
        var tree = compilation.SyntaxTrees.Single();
        bool edit = mode == "Minimal";
        compilation = compilation.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "Locale.cs"));
        var original = compilation.References.OfType<PortableExecutableReference>().Single(reference => Path.GetFileName(reference.FilePath) == "LuminPack.Core.dll");
        GeneratorDriver CreateNext() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        var driver = CreateNext();
        foreach (string? missing in edit ? new string?[] { null, "TryReadCachedCulture", "LuminPackCultureInfoCache.ResolveCulture", null } : [null])
        {
            var current = missing == null ? compilation : compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
                FrameworkRuntimeMetadata.WithoutMethods(original.FilePath!, missing)));
            driver = driver.RunGeneratorsAndUpdateCompilation(current, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Require(Trees(driver).Any(text => text.Contains("TryReadCachedCulture<TLuminProfile>", StringComparison.Ordinal)) == (missing == null),
                "Stale Next compact culture reader capability in " + compilation.AssemblyName + " after hiding " + missing);
            if (edit)
                Require(Trees(driver).SequenceEqual(Trees(CreateNext().RunGenerators(current))), "Stale Next reader after culture metadata edits.");
            Execute(output);
        }
    }

    /// <summary>Executes Next string entries across runtime writer capability changes and explicit profiles.</summary>
    /// <param name="compilation">The consumer with the original runtime metadata.</param>
    /// <param name="parse">The target parser configuration.</param>
    /// <param name="mode">The consumer generation tier.</param>
    private static void VerifyNextStringSequence(CSharpCompilation compilation, CSharpParseOptions parse, string mode)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Collections.ObjectModel;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            using LuminPack.Utility;
            [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            public static class FrameworkEntry
            {
                public static void Check()
                {
                    string[] items = ["record", "é", "", null, new string('\u754C', 1030), "tail"];
                    var list = new List<string>(items);
                    var immutable = ImmutableArray.CreateRange(items);
                    var stack = ImmutableStack.CreateRange(System.Linq.Enumerable.Reverse(items));
                    var wrapper = new Collection<string>(list);
                    var bag = new System.Collections.Concurrent.ConcurrentBag<string>(items);
                    var queue = new System.Collections.Concurrent.ConcurrentQueue<string>(items);
                    using var blocking = new System.Collections.Concurrent.BlockingCollection<string>(queue);
                    using var buffer = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(items, buffer);
                    var expected = buffer.GetSpan();
                    if (!expected.SequenceEqual(LuminPackSerializer.Serialize(items)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(list)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(bag)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(queue)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(blocking)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(immutable)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(stack)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize<IImmutableStack<string>>(stack)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(wrapper)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize<IEnumerable<string>>(wrapper)))
                        throw new InvalidOperationException("Inconsistent string sequence record.");
                    var sorted = new SortedSet<string>(items, StringComparer.Ordinal);
                    using var sortedBuffer = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(sorted, sortedBuffer);
                    if (!sortedBuffer.GetSpan().SequenceEqual(LuminPackSerializer.Serialize(sorted)))
                        throw new InvalidOperationException("Inconsistent sorted string record.");
                    var utf8 = LuminPackSerializer.Serialize<Collection<string>, LuminPackUtf8LengthOptions>(wrapper);
                    if (expected.SequenceEqual(utf8) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<System.Collections.Concurrent.ConcurrentBag<string>, LuminPackUtf8LengthOptions>(bag)) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<System.Collections.Concurrent.ConcurrentQueue<string>, LuminPackUtf8LengthOptions>(queue)) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<System.Collections.Concurrent.BlockingCollection<string>, LuminPackUtf8LengthOptions>(blocking)) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<ImmutableArray<string>, LuminPackUtf8LengthOptions>(immutable)) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<ImmutableStack<string>, LuminPackUtf8LengthOptions>(stack)) ||
                        !utf8.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<string[], LuminPackUtf8LengthOptions>(items)))
                        throw new InvalidOperationException("Unexpected string sequence profile.");
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "StringSequence.cs");
        compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), tree);
        var original = compilation.References.OfType<PortableExecutableReference>().Single(reference => Path.GetFileName(reference.FilePath) == "LuminPack.Core.dll");
        GeneratorDriver CreateNext() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        var driver = CreateNext();
        VerifyReadOnlyStringSlots(compilation, parse, mode, original);
        VerifyJsonStringSequences(compilation, parse, mode, original);
        const string operation = "TryAllocateStringSequenceRecord";
        const string stackWriter = "WriteImmutableStringStack";
        const string bagWriter = "TryAllocateStringBagRecord";
        const string queueWriter = "TryAllocateStringQueueRecord";
        const string blockingWriter = "TryAllocateStringBlockingRecord";
        foreach (string? hidden in mode == "Minimal" ? new string?[]
            { null, operation, stackWriter, bagWriter, queueWriter, blockingWriter, null } : [null])
        {
            bool available = hidden != operation;
            var current = hidden is null ? compilation : compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
                FrameworkRuntimeMetadata.WithoutMethods(original.FilePath!, hidden)));
            driver = driver.RunGeneratorsAndUpdateCompilation(current, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            int entries = Trees(driver).Sum(text => text.Split(operation + "(", StringSplitOptions.None).Length - 1);
            int arrays = Trees(driver).Sum(text => text.Split("ImmutableCollectionsMarshal.AsArray(value)", StringSplitOptions.None).Length - 1);
            int stacks = Trees(driver).Sum(text => text.Split(stackWriter + "(", StringSplitOptions.None).Length - 1);
            int bags = Trees(driver).Sum(text => text.Split(bagWriter + "(", StringSplitOptions.None).Length - 1);
            int queues = Trees(driver).Sum(text => text.Split(queueWriter + "(", StringSplitOptions.None).Length - 1);
            int blocking = Trees(driver).Sum(text => text.Split(blockingWriter + "(", StringSplitOptions.None).Length - 1);
            Require(queues == (hidden == queueWriter ? 0 : 1), $"Unexpected string queue writer count {queues} in {mode}.");
            Require(blocking == (hidden == blockingWriter ? 0 : 1), $"Unexpected blocking string writer count {blocking} in {mode}.");
            Require(bags == (hidden == bagWriter ? 0 : 1), $"Unexpected concurrent string bag writer count {bags} in {mode}.");
            Require(stacks == (hidden == stackWriter ? 0 : 2), $"Unexpected immutable string stack writer count {stacks} in {mode}.");
            Require(arrays == (available ? 1 : 0), $"Unexpected immutable string array entry count {arrays} in {mode}.");
            Require(entries == (available ? 6 : 0), $"Unexpected string sequence entry count {entries} in {mode}.");
            if (mode == "Minimal")
                Require(Trees(driver).SequenceEqual(Trees(CreateNext().RunGenerators(current))), "Stale string sequence capability.");
            Execute(output);
        }
    }

    /// <summary>Checks independent JSON string operations against the runtime used by the Next consumer.</summary>
    /// <param name="compilation">The existing consumer references.</param>
    /// <param name="parse">The target parser configuration.</param>
    /// <param name="mode">The current generation tier.</param>
    /// <param name="original">The complete runtime metadata.</param>
    private static void VerifyJsonStringSequences(CSharpCompilation compilation, CSharpParseOptions parse, string mode,
        PortableExecutableReference original)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.ObjectModel;
            using System.Collections.Concurrent;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            public static class FrameworkEntry
            {
                public static void Check()
                {
                    const string json = "[\"abc\",\"d\",null,\"e\\nf\", \"tail\"]";
                    string[] expected = ["abc", "d", null, "e\nf", "tail"];
                    IList<string> values = new List<string> { "abc", "other" };
                    var stored = new string[expected.Length];
                    IList<string> slots = stored;
                    var observed = new ObservableCollection<string>();
                    int events = 0;
                    observed.CollectionChanged += (_, _) => events++;
                    var queue = new Queue<string>(expected);
                    var concurrent = new ConcurrentQueue<string>(Enumerable.Repeat("old", 16));
                    LuminPackSerializer.DeserializeJson(json, ref observed);
                    LuminPackSerializer.DeserializeJson(json, ref values);
                    LuminPackSerializer.DeserializeJson(json, ref slots);
                    LuminPackSerializer.DeserializeJson(json, ref queue);
                    LuminPackSerializer.DeserializeJson(json, ref concurrent);
                    if (events != 6 || !ReferenceEquals(stored, slots) || !expected.SequenceEqual(slots) ||
                        !expected.SequenceEqual(values) || !expected.SequenceEqual(observed) ||
                        !expected.SequenceEqual(queue) || !expected.SequenceEqual(concurrent))
                        throw new InvalidOperationException("Unexpected JSON string sequence publication.");
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "StringSequences.cs");
        compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), tree);
        GeneratorDriver CreateNext() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        var driver = CreateNext();
        string[] operations = ["TryReadNextStringLiteral", "ReadExistingStringRun", "ReadFreshStringRun"];
        foreach (string? missing in new string?[] { null, operations[0], operations[1], operations[2], null })
        {
            var current = missing == null ? compilation : compilation.ReplaceReference(original,
                MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(original.FilePath!, "LuminPackJsonReader." + missing)));
            driver = driver.RunGeneratorsAndUpdateCompilation(current, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            var sources = Trees(driver);
            foreach (string operation in operations)
                Require(sources.Any(text => text.Contains("." + operation + "<", StringComparison.Ordinal)) == (missing != operation),
                    $"Incorrect Next JSON string operation {operation} in {mode} after hiding {missing}.");
            if (mode == "Minimal")
                Require(sources.SequenceEqual(Trees(CreateNext().RunGenerators(current))), "Stale Next string sequence reader.");
            Execute(output);
        }
    }

    /// <summary>Exercises the Next read-only wrapper owners with and without the runtime span reader.</summary>
    /// <param name="compilation">The existing consumer references.</param>
    /// <param name="parse">The target parser configuration.</param>
    /// <param name="mode">The current generation tier.</param>
    /// <param name="original">The complete runtime metadata.</param>
    private static void VerifyReadOnlyStringSlots(CSharpCompilation compilation, CSharpParseOptions parse, string mode,
        PortableExecutableReference original)
    {
        const string source = """
            using System;
            using System.Collections.ObjectModel;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            public static class FrameworkEntry
            {
                public static void Check()
                {
                    string[] items = ["record", "\u00E9", "", null, new string('\u96EA', 23), "tail"];
                    var readOnly = new ReadOnlyCollection<string>(new string[items.Length]);
                    var observed = new ReadOnlyObservableCollection<string>(new ObservableCollection<string>(items));
                    var previous = observed;
                    var input = LuminPackSerializer.Serialize(observed);
                    if (LuminPackSerializer.Deserialize(input, ref readOnly) != input.Length ||
                        LuminPackSerializer.Deserialize(input, ref observed) != input.Length ||
                        ReferenceEquals(observed, previous) || !System.Linq.Enumerable.SequenceEqual(items, observed) ||
                        !System.Linq.Enumerable.SequenceEqual(items, readOnly))
                        throw new InvalidOperationException("A read-only wrapper lost a string.");
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source.Replace("MODE", mode, StringComparison.Ordinal), parse, "ReadOnlySlots.cs");
        compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees.Single(), tree);
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        foreach (bool available in mode == "Minimal" ? new[] { true, false, true } : [true])
        {
            var current = available ? compilation : compilation.ReplaceReference(original, MetadataReference.CreateFromImage(
                FrameworkRuntimeMetadata.WithoutMethods(original.FilePath!, "ReadStrings")));
            driver = driver.RunGeneratorsAndUpdateCompilation(current, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            foreach (string name in new[] { "ReadOnlyCollection", "ReadOnlyObservableCollection" })
            {
                bool bulk = Trees(driver).Any(text => text.Contains("struct " + name + "OfStringFormatter", StringComparison.Ordinal) &&
                    text.Contains(".ReadStrings<TLuminProfile>", StringComparison.Ordinal));
                Require(bulk == available, "Stale string slot reader in " + name + " for " + mode);
            }
            Execute(output);
        }
    }

    /// <summary>Replaces the optional writer capability and compares retained generation and execution with a fresh driver.</summary>
    /// <param name="compilation">The complete consumer.</param>
    /// <param name="references">The original references.</param>
    /// <param name="parse">The target parser configuration.</param>
    /// <param name="driver">The populated driver.</param>
    private static void VerifyTypeNameCapability(CSharpCompilation compilation, MetadataReference[] references, CSharpParseOptions parse, GeneratorDriver driver)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter")!.ContainingAssembly;
        var original = references.OfType<PortableExecutableReference>().Single(reference => SymbolEqualityComparer.Default.Equals(compilation.GetAssemblyOrModuleSymbol(reference), owner));
        var changed = compilation.ReplaceReference(original, MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(original.FilePath!, "WriteTypeName", "ResolveCulture")));
        string? expected = null;
        foreach (var current in new[] { compilation, changed, compilation })
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(current, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            Require(Trees(driver).Any(text => text.Contains("writer.WriteTypeName", StringComparison.Ordinal)) == ReferenceEquals(current, compilation), "Stale type-name writer capability.");
            Require(Trees(driver).Any(text => text.Contains("LuminPackCultureInfoCache.ResolveCulture", StringComparison.Ordinal)) == ReferenceEquals(current, compilation), "Stale culture cache capability.");
            Require(Trees(driver).SequenceEqual(Trees(Create(parse).RunGenerators(current))), "Runtime metadata edits retained stale type-name operations.");
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            Require(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
            string result = (string)Assembly.Load(image.ToArray()).GetType("FrameworkEntry")!.GetMethod("Evidence")!.Invoke(null, null)!;
            expected ??= result;
            if (result != expected)
                throw new InvalidOperationException("Text wrapper capability changed wire, exception or cursor observations: " +
                    expected.Split('\n').Zip(result.Split('\n')).First(lines => lines.First != lines.Second));
        }
    }

    private const string TextWrapperSource = """
        using TextStrict16 = global::LuminPack.Option.LuminPackOptions<global::LuminPack.Option.LuminPackUtf16LengthStrings, global::LuminPack.Option.LuminPackGeneralFormat, global::LuminPack.Option.LuminPackDefaultDepth, global::LuminPack.Option.LuminPackStrictJson>;
        using TextStrict8 = global::LuminPack.Option.LuminPackOptions<global::LuminPack.Option.LuminPackUtf8LengthStrings, global::LuminPack.Option.LuminPackGeneralFormat, global::LuminPack.Option.LuminPackDefaultDepth, global::LuminPack.Option.LuminPackStrictJson>;
        using System;
        using System.Linq;
        using System.Reflection;
        using System.Globalization;
        using System.Collections.Generic;
        using System.Buffers;
        using System.Text;
        using System.Text.RegularExpressions;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Core;
        using LuminPack.Option;
        using LuminPack.Utility;
        [assembly:LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]

        public sealed class NameType:TypeDelegator
        {
            readonly string name;public static int Gets;public NameType(string name):base(typeof(int)){this.name=name;}
            public override string AssemblyQualifiedName {get{Gets++;return name;}}
        }
        [LuminPackable] public sealed class TextEnvelope
        {
            public Type First;public Type Second;public Type[] Types;public CultureInfo Culture;public Uri Uri;
            public Lazy<int> Number;public Lazy<string> Text;public Lazy<Type> Nested;public int Tail;
        }
        public static class FrameworkEntry
        {
            static readonly Regex Qualifiers=new(@", Version=\d+.\d+.\d+.\d+, Culture=[\w-]+, PublicKeyToken=(?:null|[a-f0-9]{16})");
            public static void Check()
            {
                Profile<LuminPackUtf8LengthOptions>();Profile<LuminPackUtf16LengthOptions>();Profile<LuminPackUtf8TokenOptions>();Profile<LuminPackUtf16TokenOptions>();
                Profile<LuminPackUtf8VarIntOptions>();Profile<LuminPackUtf16VarIntOptions>();Profile<TextStrict8>();Profile<TextStrict16>();
                foreach (string name in new[] { "en-US", "fr-FR", "en-us", "", "zh-Hans" })
                {
                    CultureInfo current=CultureInfo.GetCultureInfo(name);
                    byte[] bytes=LuminPackSerializer.Serialize(current);
                    for(int round=0;round<4;round++)
                    {
                        if(round==2) CultureInfo.InvariantCulture.ClearCachedData();
                        LuminPackSerializer.Deserialize(bytes,ref current);
                        Require(ReferenceEquals(current,CultureInfo.GetCultureInfo(current.Name)),"Stale binary culture after cache invalidation");
                        LuminPackSerializer.DeserializeJson("\""+name+"\"",ref current);
                        Require(ReferenceEquals(current,CultureInfo.GetCultureInfo(name)),"Stale JSON culture after cache invalidation");
                    }
                }
            }
            static void Profile<P>()where P:struct,ILuminPackOptions
            {
                using var output=new LuminBufferWriter(true);using var reference=new LuminBufferWriter(true);
                var names=new List<string>{typeof(int).AssemblyQualifiedName,typeof(Dictionary<string,List<int[]>>).AssemblyQualifiedName,"Plain","A\"B, Version=1a2b3c4, Culture=neutral, PublicKeyToken=null",", Version=1234567, Culture=-, PublicKeyToken=null", "\u4E2D, Version=\u0661.\u0662.\u0663.\u0664, Culture=\u0301, PublicKeyToken=0123456789abcdef",new string('x',600)+", Version=1.2.3.4, Culture=neutral, PublicKeyToken=null"};
                foreach(string name in names)
                {
                    Type item=new NameType(name);string compact=Qualifiers.Replace(name,"");
                    reference.ResetWrittenCount();var binary=new LuminPackWriter(reference);binary.WriteObjectHeader(0);binary.Write<P>(compact);byte[] expected=binary.GetSpan().ToArray();
                    output.ResetWrittenCount();NameType.Gets=0;LuminPackSerializer.Serialize<Type, P>(item,output);Require(NameType.Gets==1&&output.GetSpan().SequenceEqual(expected),"Binary type-name wire/getter");
                    reference.ResetWrittenCount();var json=new LuminPackJsonWriter(reference);json.Write<P>(compact);expected=json.GetSpan().ToArray();
                    output.ResetWrittenCount();NameType.Gets=0;LuminPackSerializer.SerializeJson<Type, P>(item,output);Require(NameType.Gets==1&&output.GetSpan().SequenceEqual(expected),"JSON type-name wire/getter");
                    for(int i=0;i<64;i++){output.ResetWrittenCount();LuminPackSerializer.Serialize<Type, P>(item,output);output.ResetWrittenCount();LuminPackSerializer.SerializeJson<Type, P>(item,output);}
                    long start=GC.GetAllocatedBytesForCurrentThread();
                    for(int i=0;i<32;i++){output.ResetWrittenCount();LuminPackSerializer.Serialize<Type, P>(item,output);output.ResetWrittenCount();LuminPackSerializer.SerializeJson<Type, P>(item,output);}
                    Require(GC.GetAllocatedBytesForCurrentThread()==start,"Type writes allocated temporary heap storage");
                }
                foreach(var culture in new[]{CultureInfo.InvariantCulture,CultureInfo.GetCultureInfo("en-US"),new CultureInfo("fr-FR")})
                foreach(string uri in new[]{"relative/path?x=1","https://example.com/a%20b?x=1#t","mailto:a@example.com"})
                {
                    var value=new TextEnvelope{First=typeof(int),Second=typeof(List<>),Types=new[]{typeof(Dictionary<string,int[]>),typeof(int[,])},Culture=culture,Uri=new Uri(uri,UriKind.RelativeOrAbsolute),Number=new Lazy<int>(17),Text=new Lazy<string>("value"),Nested=new Lazy<Type>(typeof(string)),Tail=731};
                    output.ResetWrittenCount();LuminPackSerializer.Serialize<TextEnvelope, P>(value,output);byte[] bytes=output.GetSpan().ToArray();TextEnvelope result=null;
                    LuminPackSerializer.Deserialize<TextEnvelope, P>(bytes,ref result);Verify(result,value);LuminPackSerializer.Deserialize<TextEnvelope, P>(bytes,ref result);Verify(result,value);
                    output.ResetWrittenCount();LuminPackSerializer.SerializeJson<TextEnvelope, P>(value,output);bytes=output.GetSpan().ToArray();result=null;
                    LuminPackSerializer.DeserializeJson<TextEnvelope, P>(bytes,ref result);Verify(result,value);LuminPackSerializer.DeserializeJson<TextEnvelope, P>(bytes,ref result);Verify(result,value);
                }
            }
            static void Verify(TextEnvelope value,TextEnvelope original)
            {
                Require(value.First==original.First&&value.Second==original.Second&&value.Types.SequenceEqual(original.Types)&&value.Culture.Name==original.Culture.Name&&value.Uri.OriginalString==original.Uri.OriginalString&&value.Number.Value==17&&value.Text.Value=="value"&&value.Nested.Value==typeof(string)&&value.Tail==731,"Text wrapper graph");
            }
            public static string Evidence()
            {
                var result=new StringBuilder();Evidence<LuminPackUtf8LengthOptions>(result);Evidence<LuminPackUtf16LengthOptions>(result);Evidence<LuminPackUtf8TokenOptions>(result);Evidence<LuminPackUtf16TokenOptions>(result);Evidence<LuminPackUtf8VarIntOptions>(result);Evidence<LuminPackUtf16VarIntOptions>(result);Evidence<TextStrict8>(result);Evidence<TextStrict16>(result);return result.ToString();
            }
            static void Evidence<P>(StringBuilder result)where P:struct,ILuminPackOptions
            {
                foreach(string name in new[]{null,"",typeof(int).AssemblyQualifiedName,"A\0B, Version=1.2.3.4, Culture=neutral, PublicKeyToken=null","\uD800, Version=1.2.3.4, Culture=neutral, PublicKeyToken=null","\u00E9\u4E2D, Version=1.2.3.4, Culture=neutral, PublicKeyToken=null",new string('x',600)+", Version=1.2.3.4, Culture=neutral, PublicKeyToken=null"})
                foreach(int width in new[]{0,1,2,4,8,16,32,64,128,1024,4096})foreach(bool json in new[]{false,true})result.AppendLine(Observe<P>(new NameType(name),width,json));
                ReadEvidence<P>(result);
                foreach(bool json in new[]{false,true})
                {
                    Lazy<int> lazy=new(()=>throw new FormatException("Factory failure"));using var output=new LuminBufferWriter(true);string error="none";
                    if(json){var writer=new LuminPackJsonWriter(output);try{LuminPackSerializer.SerializeJson<Lazy<int>, P>(ref writer,in lazy);}catch(Exception e){error=e.GetType().Name;}result.AppendLine("factory:"+json+":"+error+":"+writer.Position+":"+Convert.ToBase64String(writer.GetSpan()));}
                    else{var writer=new LuminPackWriter(output);try{LuminPackSerializer.Serialize<Lazy<int>, P>(ref writer,in lazy);}catch(Exception e){error=e.GetType().Name;}result.AppendLine("factory:"+json+":"+error+":"+writer.Position+":"+Convert.ToBase64String(writer.GetSpan()));}
                }
            }
            static void ReadEvidence<P>(StringBuilder result)where P:struct,ILuminPackOptions
            {
                using var output=new LuminBufferWriter(true);
                Type type=typeof(int);CultureInfo culture=CultureInfo.GetCultureInfo("en-US");Uri uri=new Uri("relative/path",UriKind.Relative);Lazy<int> lazy=new(17);
                for(int kind=0;kind<4;kind++)
                {
                    output.ResetWrittenCount();
                    if(kind==0)LuminPackSerializer.Serialize<Type, P>(type,output);else if(kind==1)LuminPackSerializer.Serialize<CultureInfo, P>(culture,output);else if(kind==2)LuminPackSerializer.Serialize<Uri, P>(uri,output);else LuminPackSerializer.Serialize<Lazy<int>, P>(lazy,output);
                    byte[] bytes=output.GetSpan().ToArray();
                    for(int length=0;length<=bytes.Length;length++)ReadOne<P>(result,kind,bytes.AsSpan(0,length).ToArray(),false);
                    string[] texts=kind switch
                    {
                        0=>new[]{"null","\"\"","\"System.Int32, System.Private.CoreLib\"","\"missing type\"","{}","1"},
                        1=>new[]{"null","\"\"","\"en-US\"","\"not a culture name!\"","{}","1"},
                        2=>new[]{"null","\"\"","\"relative/path\"","\"http://[\"","{}","1"},
                        _=>new[]{"null","{}","{\"Value\":1}","{\"extra\":true,\"Value\":2,\"Value\":3}","{\"Value\":\"x\"}","{\"Value\":}","{\"Value\":1"}
                    };
                    foreach(string text in texts)ReadOne<P>(result,kind,(default(P).StringEncoding==LuminPackStringEncoding.UTF8?Encoding.UTF8:Encoding.Unicode).GetBytes(text),true);
                }
            }
            static void ReadOne<P>(StringBuilder result,int kind,byte[] bytes,bool json)where P:struct,ILuminPackOptions
            {
                Type type=typeof(string);CultureInfo culture=CultureInfo.GetCultureInfo("fr-FR");Uri uri=new Uri("original",UriKind.Relative);Lazy<int> lazy=new(91);object original=kind==0?(object)type:kind==1?culture:kind==2?uri:lazy;string error="none";int consumed=-1;
                try
                {
                    if(kind==0)consumed=json?LuminPackSerializer.DeserializeJson<Type, P>(bytes,ref type):LuminPackSerializer.Deserialize<Type, P>(bytes,ref type);
                    else if(kind==1)consumed=json?LuminPackSerializer.DeserializeJson<CultureInfo, P>(bytes,ref culture):LuminPackSerializer.Deserialize<CultureInfo, P>(bytes,ref culture);
                    else if(kind==2)consumed=json?LuminPackSerializer.DeserializeJson<Uri, P>(bytes,ref uri):LuminPackSerializer.Deserialize<Uri, P>(bytes,ref uri);
                    else consumed=json?LuminPackSerializer.DeserializeJson<Lazy<int>, P>(bytes,ref lazy):LuminPackSerializer.Deserialize<Lazy<int>, P>(bytes,ref lazy);
                }
                catch(Exception e){error=e.GetType().Name;}
                object current=kind==0?(object)type:kind==1?culture:kind==2?uri:lazy;string state=kind==0?type?.AssemblyQualifiedName:kind==1?culture?.Name:kind==2?uri?.OriginalString:lazy?.Value.ToString();
                result.AppendLine("read:"+typeof(P).Name+":"+kind+":"+json+":"+Convert.ToBase64String(bytes)+":"+error+":"+consumed+":"+ReferenceEquals(original,current)+":"+state);
            }
            static string Observe<P>(Type value,int width,bool json)where P:struct,ILuminPackOptions
            {
                byte[] bytes=Enumerable.Repeat((byte)0xCC,width+16).ToArray();string error="none";int cursor;NameType.Gets=0;
                using (bytes.AsMemory().Pin())
                {
                    Span<byte> span=bytes.AsSpan(0, width);
                    if(json){var writer=new LuminPackJsonWriter(ref span,new());try{LuminPackSerializer.SerializeJson<Type, P>(ref writer,in value);}catch(Exception e){error=e.GetType().Name;}cursor=writer.Position;}
                    else{var writer=new LuminPackWriter(ref span);try{LuminPackSerializer.Serialize<Type, P>(ref writer,in value);}catch(Exception e){error=e.GetType().Name;}cursor=writer.Position;}
                }
                return typeof(P).Name+":"+json+":"+width+":"+error+":"+cursor+":"+NameType.Gets+":"+Convert.ToBase64String(bytes,0,cursor)+":"+Convert.ToBase64String(bytes,width,16);
            }
            static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
        }
        """;
}
