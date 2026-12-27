extern alias ModelBasedAnalyzer;

using NextGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;
using System.Reflection;
using LuminPack.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Protects fixed-cursor qualification, original fallback boundaries and incremental invalidation.</summary>
internal static class SerializerUnionCursorRegression
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Runtime.InteropServices;
        using LuminPack;
        using LuminPack.Attribute;
        using LuminPack.Utility;
        [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
        [LuminPackable, LuminPackUnion(1, typeof(Fixed)), LuminPackUnion(2, typeof(Text)),
         LuminPackUnion(3, typeof(Private)), LuminPackUnion(4, typeof(Callback)),
         LuminPackUnion(5, typeof(Specialized)), LuminPackUnion(6, typeof(Property)), LuminPackUnion(7, typeof(Guarded))]
        public abstract partial class Root { }
        [LuminPackable] public sealed partial class Text : Root { public string Value; }
        [LuminPackable] public sealed partial class Private : Root { [LuminPackInclude] private int Number = 7; }
        [LuminPackable] public sealed partial class Callback : Root
        {
            public int Number;
            [LuminPackOnSerializing] public static void Before() { }
        }
        [LuminPackable] public sealed partial class Property : Root { public int Number { get; set; } }
        [LuminPackable, LuminPackOption(UntrustedData = true)] public sealed partial class Guarded : Root { public int Number; public string Note = ""; }
        [LuminPackable] public sealed partial class Specialized : Root { public global::System.Collections.Generic.List<int> Values = new(); }
        [LuminPackable, LuminPackWideTag, LuminPackUnion(60000, typeof(WideCase))] public abstract partial class Wide { }
        [LuminPackable] public sealed partial class WideCase : Wide { public int Number; }
        [LuminPackable, LuminPackUnion(1, typeof(GenericCase<int>))] public abstract partial class GenericRoot<T> { }
        [LuminPackable] public sealed partial class GenericCase<T> : GenericRoot<T> { public T Value; }
        [LuminPackable, LuminPackUnion(1, typeof(UnusedCase))] public abstract partial class UnusedRoot { }
        [LuminPackable] public sealed partial class UnusedCase : UnusedRoot { public int Number; }
        [LuminPackable, LuminPackUnion(1, typeof(BigCase))] public abstract partial class BigRoot { }
        [LuminPackable] public sealed partial class BigCase : BigRoot { public BigPayload Value; public int Tail; }
        [LuminPackable, StructLayout(LayoutKind.Sequential, Size = 20000)] public struct BigPayload { public int Marker; }
        [LuminPackable] public sealed class Graph { public Dictionary<int, Root> Values; }
        public static class Entry
        {
            public static void Check()
            {
                var graph = new Graph { Values = new Dictionary<int, Root> { [1] = new Fixed { Number = 11 }, [2] = new Text { Value = "text" }, [3] = new Guarded { Number = 29 } } };
                byte[] bytes = LuminPackSerializer.Serialize(graph);
                var copy = global::LuminPackUnitTest.ConcreteReads.Read<Graph>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Graph concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
                if (((Fixed)copy.Values[1]).Number != 11 || ((Text)copy.Values[2]).Value != "text" || ((Guarded)copy.Values[3]).Number != 29 ||
                    !LuminPackSerializer.Serialize(copy).AsSpan().SequenceEqual(bytes)) throw new Exception("Mixed Union wire or field data changed.");
                _ = LuminPackSerializer.Serialize(new Dictionary<int, Wide> { [1] = new WideCase { Number = 19 } });
                _ = LuminPackSerializer.Serialize(new Dictionary<int, GenericRoot<int>> { [1] = new GenericCase<int> { Value = 23 } });
                var large = new List<BigRoot>
                {
                    new BigCase { Value = new BigPayload { Marker = 31 }, Tail = 32 },
                    new BigCase { Value = new BigPayload { Marker = 41 }, Tail = 42 }
                };
                using var largeDestination = new LuminBufferWriter(true);
                int initialCapacity = largeDestination.TotalLength;
                LuminPackSerializer.Serialize(in large, largeDestination);
                byte[] largeBytes = largeDestination.GetSpan().ToArray();
                var largeCopy = global::LuminPackUnitTest.ConcreteReads.Read<List<BigRoot>>(largeBytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref List<BigRoot> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
                if (largeDestination.TotalLength <= initialCapacity || largeBytes.Length != 40014 ||
                    ((BigCase)largeCopy[0]).Value.Marker != 31 || ((BigCase)largeCopy[0]).Tail != 32 ||
                    ((BigCase)largeCopy[1]).Value.Marker != 41 || ((BigCase)largeCopy[1]).Tail != 42 ||
                    !LuminPackSerializer.Serialize(largeCopy).AsSpan().SequenceEqual(largeBytes))
                    throw new Exception("Large fixed Union payload or buffer growth changed.");
            }
        }
        """;

    /// <summary>Checks automatic retention through each compatibility mode and with unsafe disabled.</summary>
    /// <param name="references">Current platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        VerifyNextCollectionDispatch(references);
        VerifyCollectionDispatch(references);
        var modern = Compilation(references, "Full", allowUnsafe: true, modern: true);
        var modernDriver = Driver(modern: true).RunGeneratorsAndUpdateCompilation(modern, out var modernOutput, out _);
        VerifyCursorGuards(modernDriver, new[] { ("global::Fixed", 1) });
        Execute(modernOutput);

        foreach (string mode in new[] { "Full", "Medium", "Light", "Minimal" })
        {
            var before = Compilation(references, mode, true);
            var driver = Driver().RunGeneratorsAndUpdateCompilation(before, out var output, out var diagnostics);
            Require(!diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            var methods = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
                .SelectMany(source => source.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
            var shared = methods.Single(method => method.Identifier.ValueText == "SerializeUnionAt" &&
                method.ParameterList.Parameters[1].Type!.ToString().TrimEnd('?') == "global::Fixed");
            Require(shared.ReturnType.ToString() == "int" &&
                !shared.GetLeadingTrivia().Any(trivia => trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)),
                "The internal shared cursor body must return an absolute index without caller-facing XML.");
            Require(methods.Where(method => method.Identifier.ValueText == "SerializeUnionAt")
                .All(method => method.AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal)),
                "Fixed cursor kernels must retain caller-driven framing and architecture specialization.");
            Require(!methods.Any(method => method.Identifier.ValueText == "SerializeUnionAt" &&
                method.ParameterList.Parameters[1].Type!.ToString().TrimEnd('?') is "global::Private" or "global::Callback" or "global::Specialized" or "global::Property"),
                "A private, callback, property or collection payload entered the raw cursor body.");
            var cursorSlots = methods.Where(method => method.Identifier.ValueText.StartsWith("LuminPackUnionSerializeCursor_", StringComparison.Ordinal)).ToArray();
            Require(cursorSlots.Any(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "Root" } && method.Modifiers.Any(SyntaxKind.VirtualKeyword)) &&
                cursorSlots.Any(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "Fixed" } && method.Modifiers.Any(SyntaxKind.OverrideKeyword)),
                "The fixed path omitted its virtual root or exact case override.");
            var fixedSlots = methods.Where(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "Fixed" } &&
                method.Identifier.ValueText.StartsWith("LuminPackUnionSerialize_", StringComparison.Ordinal)).ToArray();
            Require(fixedSlots.Length == 6 && fixedSlots.All(method => method.Body!.ToString().Contains("SerializeUnionAt", StringComparison.Ordinal) &&
                method.Body.ToString().Contains("writer.CurrentIndex", StringComparison.Ordinal)),
                "The original virtual slots must publish the shared fixed tag and payload body for each binary profile.");
            var largeSlots = methods.Where(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "BigCase" } &&
                method.Identifier.ValueText.StartsWith("LuminPackUnionSerialize_", StringComparison.Ordinal)).ToArray();
            Require(largeSlots.Length == 6 && largeSlots.All(method => method.Body!.ToString().Contains("SerializeUnionAt", StringComparison.Ordinal)),
                "The large fixed-case fixture did not exercise the original-slot projection.");
            var variableSlots = methods.Where(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "Text" or "Callback" or "Guarded" } &&
                method.Identifier.ValueText.StartsWith("LuminPackUnionSerialize_", StringComparison.Ordinal)).ToArray();
            Require(variableSlots.Length == 18 && variableSlots.All(method => method.Body!.ToString().Contains("WriteUnionHeader", StringComparison.Ordinal) &&
                !method.Body.ToString().Contains("SerializeUnionAt", StringComparison.Ordinal)),
                "Variable and callback cases must retain the original virtual operation path.");
            Require(!cursorSlots.Any(method => method.Parent is ClassDeclarationSyntax parent && parent.Identifier.ValueText is
                "Wide" or "WideCase" or "GenericRoot" or "GenericCase"),
                "A wide/generic root acquired a cursor slot.");
            foreach (var forwarding in cursorSlots.Where(method => method.Parent is ClassDeclarationSyntax parent &&
                parent.Identifier.ValueText is "Private" or "Callback" or "Specialized" or "Property" or "Text" or "Guarded"))
                Require(forwarding.Body!.Statements.Count == 3 && forwarding.Body.Statements[0].ToString().Contains("writer.CurrentIndex = initialIndex", StringComparison.Ordinal) &&
                    forwarding.Body.Statements[1].ToString().Contains("LuminPackUnionSerialize_", StringComparison.Ordinal) &&
                    forwarding.Body.Statements[2].ToString().Contains("writer.Position", StringComparison.Ordinal),
                    "A non-fixed case bypassed publication or its original virtual operation.");
            Require(methods.Any(method => method.Body?.ToString().Contains("LuminPackUnionSerializeCursor_", StringComparison.Ordinal) == true &&
                SerializerExecutionAssertions.IsSerializerRootContainer(method.Parent)), "The retained dictionary did not reach the fixed virtual protocol.");
            Require(methods.SelectMany(method => method.DescendantNodes().OfType<AssignmentExpressionSyntax>()).Any(assignment =>
                assignment.Right is InvocationExpressionSyntax { ArgumentList.Arguments.Count: 1,
                    Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CheckBuffer" } } check &&
                assignment.Left.ToString() == check.ArgumentList.Arguments[0].Expression.ToString()),
                "The dictionary must check and reuse its actual unpublished cursor rather than the stale shared index.");
            VerifyCursorGuards(driver, new[] { ("global::Fixed", 1) });
            Require(cursorSlots.Any(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "UnusedRoot" }),
                "Automatic generation must retain the formatter slots of a declared Union even without a local serializer call.");
            Execute(output);

            var leaf = before.SyntaxTrees.Single(tree => tree.FilePath == "Fixed.cs");
            var after = before.ReplaceSyntaxTree(leaf, CSharpSyntaxTree.ParseText(leaf.ToString().Replace("public int Number", "public volatile int Number"),
                new CSharpParseOptions(LanguageVersion.CSharp13), "Fixed.cs"));
            var retained = driver.RunGeneratorsAndUpdateCompilation(after, out var updated, out diagnostics);
            var fresh = Driver().RunGenerators(after);
            Require(Files(retained).SequenceEqual(Files(fresh)), "A fixed-to-volatile edit retained stale nested Union cursor output.");
            Require(!retained.GetRunResult().Results.SelectMany(result => result.GeneratedSources).Any(source =>
                source.SourceText.ToString().Contains("LuminPackUnionSerializeCursor_", StringComparison.Ordinal) && source.SourceText.ToString().Contains("globalRoot_", StringComparison.Ordinal)),
                "The last fixed case became volatile but its root cursor protocol survived.");
            Execute(updated);

            // Making a second case fixed must reuse its cursor kernel in tag order, retained exactly like fresh generation.
            var root = before.SyntaxTrees.Single(tree => tree.FilePath == "Root.cs");
            var widened = before.ReplaceSyntaxTree(root, CSharpSyntaxTree.ParseText(root.ToString().Replace("[LuminPackInclude] private int Number = 7;", "public int Number = 7;"),
                new CSharpParseOptions(LanguageVersion.CSharp13), "Root.cs"));
            var retainedWide = driver.RunGeneratorsAndUpdateCompilation(widened, out var widenedOutput, out diagnostics);
            Require(Files(retainedWide).SequenceEqual(Files(Driver().RunGenerators(widened))), "A newly fixed case retained a stale cursor call.");
            VerifyCursorGuards(retainedWide, new[] { ("global::Fixed", 1), ("global::Private", 3) });
            Execute(widenedOutput);

            // The dictionary guard depends on the root's declared string profile across retained compilations.
            var changedProfile = before.ReplaceSyntaxTree(root, CSharpSyntaxTree.ParseText(root.ToString().Replace(
                "public abstract partial class Root { }",
                "[LuminPackOption(StringEncoding = LuminPack.Option.LuminPackStringEncoding.UTF8, StringRecording = LuminPack.Option.LuminPackStringRecording.Token)] public abstract partial class Root { }"),
                new CSharpParseOptions(LanguageVersion.CSharp13), "Root.cs"));
            var retainedProfile = driver.RunGeneratorsAndUpdateCompilation(changedProfile, out var profileOutput, out diagnostics);
            Require(Files(retainedProfile).SequenceEqual(Files(Driver().RunGenerators(changedProfile))), "A changed Union root profile retained stale dictionary guard output.");
            Execute(profileOutput);
        }
        var safe = Driver().RunGeneratorsAndUpdateCompilation(Compilation(references, "Minimal", false), out var safeOutput, out _);
        Require(!safe.GetRunResult().Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error), "Unsafe-disabled cursor generation failed.");
        Execute(safeOutput);
        Console.WriteLine("Passed fixed Union cursor signatures, internal XML policy, large fixed growth, exact case dispatch on both targets, wide/generic fallback, automatic retention, unsafe-disabled output and retained/fresh volatility, widening and profile edits.");
    }

    /// <summary>Runs the Next list and dictionary kernels with a reused destination and both output window sizes.</summary>
    /// <param name="references">Platform and runtime compilation references.</param>
    internal static void VerifyNextCollectionDispatch(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Core;
            using LuminPack.Option;
            [LuminPackable, LuminPackUnion(0, typeof(Label)), LuminPackUnion(1, typeof(Note))]
            public abstract partial class TextRoot { public string Text; }
            [LuminPackable] public sealed partial class Label : TextRoot { public int Id; }
            [LuminPackable] public sealed partial class Note : TextRoot { public string Detail; }
            public sealed class Extra : TextRoot { public int Code; }
            // Exercise the larger fixed slot loop with an unsealed case and two different payload widths.
            [LuminPackable, LuminPackUnion(1, typeof(Point)), LuminPackUnion(2, typeof(Vector)),
             LuminPackUnion(3, typeof(Angle)), LuminPackUnion(4, typeof(Diamond)), LuminPackUnion(5, typeof(Disk)),
             LuminPackUnion(6, typeof(Plane)), LuminPackUnion(7, typeof(Ray)), LuminPackUnion(8, typeof(Line))]
            public partial interface IShape { }
            [LuminPackable] public partial class Angle : IShape { public int X, Y; }
            public sealed class DerivedAngle : Angle { }
            // Diamond and Line have the same low hash byte (71) and different field widths.
            [LuminPackable] public sealed partial class Diamond : IShape { public int X, Y; }
            [LuminPackable] public sealed partial class Disk : IShape { public int X, Y; }
            [LuminPackable] public sealed partial class Plane : IShape { public int X, Y; }
            [LuminPackable] public sealed partial class Ray : IShape { public int X, Y; }
            [LuminPackable] public sealed partial class Line : IShape { public long X, Y; }
            [LuminPackable] public sealed partial class Point : IShape { public int X, Y; }
            [LuminPackable] public sealed partial class Vector : IShape { public int X, Y; }
            [LuminPackable, LuminPackUnion(1, typeof(Box)), LuminPackUnion(2, typeof(Size)),
             LuminPackUnion(3, typeof(Shift)), LuminPackUnion(4, typeof(Description))]
            public partial interface IDrawing { }
            [LuminPackable] public sealed partial class Box : IDrawing { public int X, Y; }
            [LuminPackable] public sealed partial class Size : IDrawing { public int Width, Height; }
            [LuminPackable] public sealed partial class Shift : IDrawing { public long X, Y; }
            [LuminPackable] public sealed partial class Description : IDrawing { public string Name; }
            public sealed class Attachment : IDrawing { public int Tag; }
            [LuminPackable, LuminPackOption(MaxStringLength = 4)]
            public sealed class DrawingPage { public IDrawing[] Items; }
            public sealed class CustomShape : IShape { public int Id; }
            [LuminPackable, LuminPackUnion(1, typeof(Offset)), LuminPackUnion(2, typeof(Rotation))]
            public partial interface ITransform { }
            public struct Direction { public float X, Y, Z; }
            [LuminPackable] public sealed partial class Offset : ITransform { public int X; }
            [LuminPackable] public sealed partial class Rotation : ITransform { public int Y; public Direction Normal; }
            public struct SensorKey { public int Zone, Number; }
            [LuminPackable] public struct AnnotatedKey { public int Zone, Number; }
            [LuminPackable] public sealed class Reading { public int Id; public long Time; }
            [LuminPackable] public sealed class Revision { public int Id; public long? Time; }
            [LuminPackable] public sealed class Caption { public byte Flag; public int Number; public string Text; public short End; }
            [LuminPackable] public sealed class Series { public int Id; public float Scale; public long[] Values; }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed partial class Style { [LuminPackOrder(0)] public string Name; }
            [LuminPackable, LuminPackUnion(1, typeof(ApplyStyle)), LuminPackUnion(2, typeof(StyleRange)),
                LuminPackUnion(3, typeof(Insert)), LuminPackUnion(4, typeof(Rename)), LuminPackUnion(5, typeof(Replace))]
            public abstract partial class Change { public int Row; public short Column; }
            [LuminPackable] public sealed partial class ApplyStyle : Change { public Style Style; }
            [LuminPackable] public sealed partial class StyleRange : Change { public Style Style; public int Count; }
            [LuminPackable] public sealed partial class Insert : Change { public string Text; }
            [LuminPackable] public sealed partial class Rename : Change { public string Name; }
            [LuminPackable] public sealed partial class Replace : Change { public string Before, After; }
            [LuminPackable, LuminPackUnion(1, typeof(Cut)), LuminPackUnion(2, typeof(Segment))]
            public abstract partial class Edit { public int Offset; }
            [LuminPackable] public sealed partial class Cut : Edit { public long Count; }
            [LuminPackable] public sealed partial class Segment : Edit
            {
                public string Title;
                public short[] Samples;
                public List<long> Ticks;
                public byte Kind;
            }
            [LuminPackable] public sealed class Observed
            {
                public string Text;
                [LuminPackOnSerializing] public void Before() => Text += "!";
            }
            public static class Entry
            {
                public static void Check()
                {
                    CheckFixedSlots();
                    CheckFixedTags();
                    CheckMixedSlots();
                    CheckDrawingLimits();
                    CheckUnionWindows();
                    CheckDictionaryWindow();
                    CheckRecordDictionaries();
                    CheckTextSlots();
                    CheckVariableRecords();
                    CheckMixedRecords();
                    CheckSharedStyles();
                }

                private static void CheckSharedStyles()
                {
                    var shared = new Style { Name = new string('s', 4096) };
                    Change[] changes = [new ApplyStyle { Row = 7, Column = -3, Style = shared },
                        new StyleRange { Style = shared, Count = 11 }, null, new ApplyStyle(),
                        new Insert { Text = "end" }, new ApplyStyle { Style = shared }];
                    byte[] bytes = LuminPackSerializer.Serialize(changes);
                    var copy = LuminPackSerializer.Deserialize<Change[]>(bytes);
                    if (copy[0] is not ApplyStyle { Row: 7, Column: -3 } first || first.Style.Name != shared.Name ||
                        copy[1] is not StyleRange { Count: 11 } range || !ReferenceEquals(first.Style, range.Style) ||
                        copy[2] != null || copy[3] is not ApplyStyle { Style: null } || copy[4] is not Insert { Text: "end" } ||
                        copy[5] is not ApplyStyle last || !ReferenceEquals(first.Style, last.Style))
                        throw new Exception("A tagged prefix changed a trailing reference or the next case.");
                }

                private static void CheckMixedRecords()
                {
                    var first = new Segment { Offset = -3, Title = "test", Samples = [1, -5], Ticks = [7, long.MinValue], Kind = 4 };
                    var empty = new Segment { Title = "", Samples = [], Ticks = [] };
                    var large = new Segment { Offset = 1, Title = "\u4F60\u597D", Samples = new short[5000], Ticks = [31] };
                    Edit[] edits = [new Cut { Count = -17 }, first, null, new Segment(), empty, large, new Cut { Offset = 9 }];
                    var expected = BitConverter.GetBytes(edits.Length).Concat(edits.SelectMany(edit => LuminPackSerializer.Serialize(edit))).ToArray();
                    using var output = new LuminPack.Utility.LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in edits, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("Mixed fixed and variable Union cases changed across growth.");
                    output.ResetWrittenCount();
                    _ = ((System.Buffers.IBufferWriter<byte>)output).GetSpan(expected.Length * 2);
                    LuminPackSerializer.Serialize(in edits, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("The retained cursor changed a mixed Union tag, payload or element order.");
                    var copy = LuminPackSerializer.Deserialize<Edit[]>(expected);
                    if (copy[0] is not Cut { Count: -17 } || copy[1] is not Segment segment || segment.Ticks[1] != long.MinValue ||
                        copy[2] != null || copy[3] is not Segment { Samples: null, Ticks: null } ||
                        copy[4] is not Segment { Samples.Length: 0, Ticks.Count: 0 } || copy[6] is not Cut { Offset: 9 })
                        throw new Exception("A mixed Union lost a null, empty vector, list or fixed payload.");
                    var items = new List<Segment> { empty, first, null, large };
                    var utf8 = LuminPackSerializer.Serialize<List<Segment>, LuminPackUtf8LengthOptions>(items);
                    if (!utf8.SequenceEqual(BitConverter.GetBytes(items.Count).Concat(items.SelectMany(
                        item => LuminPackSerializer.Serialize<Segment, LuminPackUtf8LengthOptions>(item)))))
                        throw new Exception("Mixed records skipped the selected string profile.");
                }

                private static void CheckRecordDictionaries()
                {
                    var key = new SensorKey { Zone = 3, Number = 7 };
                    var other = new SensorKey { Zone = 4, Number = 8 };
                    var reading = new Reading { Id = 11, Time = 0x123456789 };
                    var records = new Dictionary<SensorKey, Reading> { [key] = reading, [other] = null };
                    var shapes = new Dictionary<SensorKey, IShape> { [key] = new Point { X = 5 }, [other] = null };
                    var header = BitConverter.GetBytes(2).Concat(BitConverter.GetBytes(3)).Concat(BitConverter.GetBytes(7));
                    var tail = BitConverter.GetBytes(4).Concat(BitConverter.GetBytes(8));
                    if (!LuminPackSerializer.Serialize(records).SequenceEqual(
                            header.Concat(LuminPackSerializer.Serialize(reading)).Concat(tail).Append((byte)255)) ||
                        !LuminPackSerializer.Serialize(shapes).SequenceEqual(
                            header.Concat(LuminPackSerializer.Serialize(shapes[key])).Concat(tail).Concat(BitConverter.GetBytes(0))))
                        throw new Exception("A custom key changed native storage or object and Union framing.");

                    var annotated = new AnnotatedKey { Zone = key.Zone, Number = key.Number };
                    var second = new AnnotatedKey { Zone = other.Zone, Number = other.Number };
                    var typedRecords = new Dictionary<AnnotatedKey, Reading> { [annotated] = reading, [second] = null };
                    var typedShapes = new Dictionary<AnnotatedKey, IShape> { [annotated] = shapes[key], [second] = null };
                    if (!LuminPackSerializer.Serialize(typedRecords).SequenceEqual(LuminPackSerializer.Serialize(records)) ||
                        !LuminPackSerializer.Serialize(typedShapes).SequenceEqual(LuminPackSerializer.Serialize(shapes)))
                        throw new Exception("A raw LuminPackable struct key changed the dense dictionary wire.");

                    var revisions = Enumerable.Range(0, 4096).ToDictionary(i => i,
                        i => i % 3 == 0 ? null : new Revision { Id = i, Time = i % 3 == 1 ? null : i * 7L });
                    using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in revisions, buffer);
                    byte[] first = buffer.GetSpan().ToArray();
                    buffer.ResetWrittenCount();
                    _ = ((System.Buffers.IBufferWriter<byte>)buffer).GetSpan(2 * first.Length);
                    LuminPackSerializer.Serialize(in revisions, buffer);
                    var copy = LuminPackSerializer.Deserialize<Dictionary<int, Revision>>(buffer.GetSpan());
                    if (!buffer.GetSpan().SequenceEqual(first) || copy.Count != revisions.Count || copy[0] != null ||
                        copy[1] is not { Id: 1, Time: null } || copy[4094] is not { Id: 4094, Time: 28658 })
                        throw new Exception("A bounded dictionary changed nullable records across buffer growth.");
                    revisions.Remove(2);
                    copy = LuminPackSerializer.Deserialize<Dictionary<int, Revision>>(LuminPackSerializer.Serialize(revisions));
                    if (copy.Count != revisions.Count || copy.ContainsKey(2) || copy[5]?.Time != 35)
                        throw new Exception("A sparse dictionary changed its live records.");
                }

                private static void CheckUnionWindows()
                {
                    ITransform[] choices = { new Offset { X = 7 }, null, new Rotation { Y = 9, Normal = new Direction { Z = 5 } } };
                    var items = Enumerable.Range(0, 4096).Select(i => choices[i % choices.Length]).ToArray();
                    var frames = choices.Select(item => LuminPackSerializer.Serialize(item)).ToArray();
                    var expected = BitConverter.GetBytes(items.Length).Concat(
                        Enumerable.Range(0, items.Length).SelectMany(i => frames[i % frames.Length])).ToArray();
                    using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in items, buffer);
                    if (!buffer.GetSpan().SequenceEqual(expected))
                        throw new Exception("A partial Union batch changed the next element across growth.");
                    buffer.ResetWrittenCount();
                    _ = ((System.Buffers.IBufferWriter<byte>)buffer).GetSpan(2 * expected.Length);
                    var list = items.ToList();
                    LuminPackSerializer.Serialize(in list, buffer);
                    if (!buffer.GetSpan().SequenceEqual(expected))
                        throw new Exception("The reserved Union list disagreed with its individual frames.");

                    LuminPackSerializer.Register<TextRoot, Extra>(101,
                        static (ref LuminPackWriter writer, ref TextRoot item) =>
                        {
                            writer.EnsureAdditionalCapacity(5);
                            writer.WriteUnionHeader(101);
                            writer.Write(((Extra)item).Code);
                        },
                        static (ref LuminPackReader reader, ref TextRoot item) =>
                        {
                            var extra = new Extra();
                            reader.Read(ref extra.Code);
                            item = extra;
                        },
                        static (ref LuminPackJsonWriter writer, ref TextRoot item) => { },
                        static (ref LuminPackJsonReader reader, ref TextRoot item) => { });
                    TextRoot[] text = { new Label { Text = new string('x', 8192), Id = 2 }, null,
                        new Extra { Code = 314 }, new Note { Text = "λ", Detail = "tail" } };
                    byte[] bytes = LuminPackSerializer.Serialize<TextRoot[], LuminPackUtf8LengthOptions>(text);
                    if (!bytes.SequenceEqual(BitConverter.GetBytes(text.Length).Concat(text.SelectMany(
                            item => LuminPackSerializer.Serialize<TextRoot, LuminPackUtf8LengthOptions>(item)))))
                        throw new Exception("The tag reservation changed the profile, registration sentinel or payload.");
                    var copy = LuminPackSerializer.Deserialize<TextRoot[], LuminPackUtf8LengthOptions>(bytes);
                    if (copy[0].Text.Length != 8192 || copy[1] != null || copy[2] is not Extra { Code: 314 } ||
                        copy[3] is not Note { Text: "λ", Detail: "tail" })
                        throw new Exception("A growing variable Union sequence failed to resume after a registered case.");
                    using var output = new LuminPack.Utility.LuminBufferWriter(true);
                    _ = ((System.Buffers.IBufferWriter<byte>)output).GetSpan(65536);
                    LuminPackSerializer.Serialize(in text, output);
                    if (!output.GetSpan().SequenceEqual(BitConverter.GetBytes(text.Length).Concat(
                        text.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray()))
                        throw new Exception("The known prefix was not published before a registered Union writer.");
                }

                private static void CheckVariableRecords()
                {
                    string[] texts = { null, "", "a", "\u00E9\u00FC", "abc", "abcd", "12345", "abcdef", "abcdefg",
                        "\u03C7\u03B1\u03AF\u03C1\u03B5\u03C4\u03B5", new string('\u00E9', 16), new string('x', 17), new string('\u6F22', 33), new string('\u03A9', 40000) };
                    TextRoot[] cases = texts.Select((text, index) => index % 3 == 0
                        ? (TextRoot)new Label { Text = text, Id = index }
                        : new Note { Text = text, Detail = texts[index - 1] }).Append(null).ToArray();
                    byte[] expected = BitConverter.GetBytes(cases.Length).Concat(
                        cases.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray();
                    using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                    int initial = buffer.TotalLength;
                    LuminPackSerializer.Serialize(in cases, buffer);
                    var list = cases.ToList();
                    LuminPackSerializer.Serialize(in list, buffer);
                    if (buffer.TotalLength <= initial || !buffer.GetSpan().SequenceEqual(expected.Concat(expected).ToArray()))
                        throw new Exception("An expanding Union window changed its tag, payload or append position.");

                    var captions = texts.Select((text, i) => new Caption
                        { Flag = (byte)i, Number = i + 17, Text = text, End = (short)-i }).Prepend(null).ToList();
                    var series = new Series[] { new Series(), null, new Series { Id = 7, Values = Array.Empty<long>() },
                        new Series { Id = 8, Scale = 2.5f, Values = new long[] { 4, -5, 6 } },
                        new Series { Id = 9, Values = Enumerable.Range(0, 8192).Select(i => (long)i).ToArray() }, new Series() };
                    buffer.ResetWrittenCount();
                    _ = ((System.Buffers.IBufferWriter<byte>)buffer).GetSpan(262144);
                    LuminPackSerializer.Serialize(in captions, buffer);
                    if (!buffer.GetSpan().SequenceEqual(BitConverter.GetBytes(captions.Count).Concat(
                        captions.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray()))
                        throw new Exception("A positional window changed a split fixed run, string or null marker.");
                    using var raw = new LuminPack.Utility.LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in series, raw);
                    if (!raw.GetSpan().SequenceEqual(BitConverter.GetBytes(series.Length).Concat(
                        series.SelectMany(item => LuminPackSerializer.Serialize(item))).ToArray()))
                        throw new Exception("A vector field lost its null marker, element count or payload across growth.");

                    var prefix = series.Take(4).ToArray();
                    byte[] complete = LuminPackSerializer.Serialize(prefix);
                    int boundary = complete.Length - LuminPackSerializer.Serialize(prefix[^1]).Length;
                    for (int room = boundary; room <= complete.Length; room++)
                    {
                        byte[] guarded = Enumerable.Repeat((byte)0xa5, complete.Length + 16).ToArray();
                        Span<byte> destination = guarded.AsSpan(8, room);
                        var writer = new LuminPackWriter(ref destination);
                        bool failed = false;
                        try { LuminPackSerializer.Serialize(ref writer, in prefix); }
                        catch (Exception ex) when (ex.GetType().Name == "LuminPackException") { failed = true; }
                        if (failed != (room != complete.Length) ||
                            !destination[..(failed ? boundary : complete.Length)].SequenceEqual(complete.AsSpan(0, failed ? boundary : complete.Length)) ||
                            guarded.Take(8).Concat(guarded.Skip(8 + room)).Any(b => b != 0xa5))
                            throw new Exception("A short vector window lost its complete prefix or exceeded the borrowed span.");
                    }

                    var observed = new[] { new Observed { Text = "once" } };
                    _ = LuminPackSerializer.Serialize(observed);
                    if (observed[0].Text != "once!")
                        throw new Exception("A record window skipped or repeated a callback.");
                }

                private static void CheckTextSlots()
                {
                    var label = new Label { Text = "old" };
                    var items = new List<TextRoot> { label, new Label(), new Note() };
                    byte[] bytes = LuminPackSerializer.Serialize(new List<TextRoot>
                    {
                        new Label { Text = "new", Id = 21 }, new Note { Text = "second", Detail = "tail" }, null
                    });
                    LuminPackSerializer.Deserialize(bytes, ref items);
                    if (!ReferenceEquals(items[0], label) || label.Text != "new" || label.Id != 21 ||
                        items[1] is not Note { Text: "second", Detail: "tail" } || items[2] != null)
                        throw new Exception("A variable Union slot lost its seed, replacement or null.");
                }

                private static void CheckDrawingLimits()
                {
                    var label = new Description { Name = "kept" };
                    var page = new DrawingPage { Items = [new Box(), label] };
                    byte[] valid = LuminPackSerializer.Serialize(page);
                    LuminPackSerializer.Deserialize(valid, ref page);
                    if (!ReferenceEquals(page.Items[1], label) || label.Name != "kept")
                        throw new Exception("A checked Union array changed an exact slot at the string limit.");
                    byte[] invalid = LuminPackSerializer.Serialize(new DrawingPage
                    {
                        Items = [new Box { X = 9 }, new Description { Name = "longer" }]
                    });
                    try { LuminPackSerializer.Deserialize(invalid, ref page); }
                    catch (System.IO.InvalidDataException)
                    {
                        if (page.Items[0] is Box { X: 9 } && ReferenceEquals(page.Items[1], label) && label.Name == "kept")
                            return;
                    }
                    throw new Exception("A Union array bypassed the enclosing string limit or lost its completed prefix.");
                }

                private static void CheckMixedSlots()
                {
                    using var state = new LuminPackReaderOptionalState();
                    LuminPackSerializer.Register<IDrawing, Attachment>(73,
                        static (ref LuminPackWriter writer, ref IDrawing value) =>
                        {
                            writer.EnsureAdditionalCapacity(5);
                            writer.WriteUnionHeader(73);
                            writer.Write(((Attachment)value).Tag);
                        },
                        (ref LuminPackReader reader, ref IDrawing value) =>
                        {
                            value = new Attachment { Tag = reader.Read<int>() };
                            reader.InputDepth = 5;
                            reader.Options = state;
                        },
                        static (ref LuminPackJsonWriter writer, ref IDrawing value) => { },
                        static (ref LuminPackJsonReader reader, ref IDrawing value) => { });
                    var drawings = new List<IDrawing> { new Box { X = 19 }, new Attachment { Tag = 43 },
                        new Size { Width = 7 }, null, new Description { Name = "caption" }, new Shift { Y = 23 } };
                    byte[] wire = LuminPackSerializer.Serialize(drawings);
                    int last = wire.Length - LuminPackSerializer.Serialize(drawings[5]).Length;
                    foreach (bool array in new[] { false, true })
                    for (int end = last; end <= wire.Length; end++)
                    {
                        var first = new Box();
                        var retained = new Size();
                        var label = new Description();
                        var tail = new Box();
                        IDrawing[] slots = [first, null, retained, new Shift(), label, tail];
                        var list = new List<IDrawing>(slots);
                        IList<IDrawing> alias = array ? slots : list;
                        ReadOnlySpan<byte> input = wire.AsSpan(0, end);
                        var reader = new LuminPackReader(ref input);
                        bool failed = false;
                        try
                        {
                            if (array) LuminPackSerializer.Deserialize(ref reader, ref slots);
                            else LuminPackSerializer.Deserialize(ref reader, ref list);
                        }
                        catch (Exception error) when (error is System.IO.InvalidDataException || error.GetType().Name == "LuminPackException")
                        {
                            failed = true;
                        }
                        IList<IDrawing> target = array ? slots : list;
                        if (failed != (end < wire.Length) || reader.Position != (failed ? last : end) ||
                            !ReferenceEquals(reader.Options, state) || reader.InputDepth != 5 || !ReferenceEquals(alias, target) ||
                            !ReferenceEquals(target[0], first) || first.X != 19 || target[1] is not Attachment { Tag: 43 } ||
                            !ReferenceEquals(target[2], retained) || retained.Width != 7 || target[3] != null ||
                            !ReferenceEquals(target[4], label) || label.Name != "caption" ||
                            (failed ? !ReferenceEquals(target[5], tail) : target[5] is not Shift { Y: 23 }))
                            throw new Exception("A mixed Union collection lost the completed prefix, reader state or reused slot at " + end);
                    }
                }

                private static void CheckFixedTags()
                {
                    IShape[] values = [new Angle { Y = 7 }, null, new Line { X = 23 }, new Diamond { Y = 13 }];
                    byte[] wire = LuminPackSerializer.Serialize(values);
                    List<IShape> fresh = null;
                    LuminPackSerializer.Deserialize(wire, ref fresh);
                    if (fresh.Count != 4 || fresh[0] is not Angle { Y: 7 } || fresh[1] != null ||
                        fresh[2] is not Line { X: 23 } || fresh[3] is not Diamond { Y: 13 })
                        throw new Exception("A fresh null slot changed fixed Union list order.");

                    var derived = new DerivedAngle();
                    var tail = new Line();
                    var diamond = new Diamond();
                    IShape[] slots = [derived, derived, tail, diamond];
                    LuminPackSerializer.Deserialize(wire, ref slots);
                    if (slots[0]?.GetType() != typeof(Angle) || ((Angle)slots[0]).Y != 7 || derived.Y != 0 ||
                        slots[1] != null || !ReferenceEquals(slots[2], tail) || tail.X != 23 ||
                        !ReferenceEquals(slots[3], diamond) || diamond.Y != 13)
                        throw new Exception("A fixed Union array lost exact case selection, null framing or retained identity.");

                    // Corrupt only the high bits of the hash and leave a complete body in the input.
                    wire[sizeof(int) + 3] ^= 0x80;
                    var retained = new Angle { Y = 42 };
                    slots[0] = retained;
                    ReadOnlySpan<byte> input = wire;
                    var reader = new LuminPackReader(ref input);
                    bool failed = false;
                    try { LuminPackSerializer.Deserialize(ref reader, ref slots); }
                    catch (FormatException) { failed = true; }
                    if (!failed || reader.Position != sizeof(int) || !ReferenceEquals(slots[0], retained) || retained.Y != 42)
                        throw new Exception("A fixed Union array accepted an unknown hash or published a failed slot.");

                    fresh = null;
                    reader = new LuminPackReader(ref input);
                    failed = false;
                    try { LuminPackSerializer.Deserialize(ref reader, ref fresh); }
                    catch (FormatException) { failed = true; }
                    if (!failed || reader.Position != 2 * sizeof(int) || fresh?.Count != 4 || fresh[0] != null)
                        throw new Exception("An unknown fresh Union tag must consume only the length and tag.");
                }

                private static void CheckFixedSlots()
                {
                    var first = new Point();
                    var second = new Point();
                    var items = new List<IShape> { first, second };
                    byte[] bytes = LuminPackSerializer.Serialize(new List<IShape> { new Point { X = 4 }, new Vector { Y = 8 } });
                    bool failed = false;
                    try { LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref items); }
                    catch (Exception) { failed = true; }
                    if (!failed || !ReferenceEquals(items[0], first) || first.X != 4 || !ReferenceEquals(items[1], second))
                        throw new Exception("A truncated Union list lost its successful prefix or published an incomplete replacement.");
                    LuminPackSerializer.Deserialize(bytes, ref items);
                    if (!ReferenceEquals(items[0], first) || items[1] is not Vector { Y: 8 })
                        throw new Exception("The fixed Union list lost its exact case or failed to replace a mismatched slot.");

                    using var state = new LuminPackReaderOptionalState();
                    LuminPackSerializer.Register<IShape, CustomShape>(74,
                        static (ref LuminPackWriter writer, ref IShape value) =>
                        {
                            writer.EnsureAdditionalCapacity(5);
                            writer.WriteUnionHeader(74);
                            writer.Write(((CustomShape)value).Id);
                        },
                        (ref LuminPackReader reader, ref IShape value) =>
                        {
                            reader.InputDepth = 7;
                            reader.Options = state;
                            value = new CustomShape { Id = reader.Read<int>() };
                        },
                        static (ref LuminPackJsonWriter writer, ref IShape value) => { },
                        static (ref LuminPackJsonReader reader, ref IShape value) => { });
                    var shapes = new List<IShape> { new Point { Y = 6 }, new CustomShape { Id = 9 }, new Vector { X = 42 } };
                    byte[] wire = LuminPackSerializer.Serialize(shapes);
                    int boundary = sizeof(int) + LuminPackSerializer.Serialize(shapes[0]).Length;
                    int registeredEnd = boundary + LuminPackSerializer.Serialize(shapes[1]).Length;
                    // Fresh reads expose checked tags immediately and pass the original reader to registrations.
                    // A registered callback sets options and depth before checking its integer payload.
                    for (int end = boundary; end <= wire.Length; end++)
                    {
                        List<IShape> fresh = null;
                        ReadOnlySpan<byte> input = wire.AsSpan(0, end);
                        var reader = new LuminPackReader(ref input);
                        bool incomplete = false;
                        try { LuminPackSerializer.Deserialize(ref reader, ref fresh); }
                        catch (Exception error) when (error is System.IO.InvalidDataException || error.GetType().Name == "LuminPackException")
                        {
                            incomplete = true;
                        }
                        int callback = boundary + sizeof(uint) + 1;
                        int consumed = end < boundary + sizeof(uint) ? boundary : end < callback ? callback - 1 :
                            end < registeredEnd ? callback : end < registeredEnd + sizeof(uint) ? registeredEnd :
                            end < wire.Length ? registeredEnd + sizeof(uint) : wire.Length;
                        if (incomplete != (end < wire.Length) || reader.Position != consumed ||
                            !ReferenceEquals(reader.Options, end < callback ? null : state) || reader.InputDepth != (end < callback ? 0 : 7) ||
                            fresh?.Count != 3 || fresh[0] is not Point { Y: 6 } ||
                            (end < registeredEnd ? fresh[1] != null : fresh[1] is not CustomShape { Id: 9 }) ||
                            (incomplete ? fresh[2] != null : fresh[2] is not Vector { X: 42 }))
                            throw new Exception("A fresh Union list changed the reader or published an incomplete case at " + end);
                    }

                    foreach (bool array in new[] { false, true })
                    foreach (int end in Enumerable.Range(boundary, registeredEnd - boundary).Append(wire.Length))
                    {
                        IShape[] slots = [first, second, second];
                        var list = new List<IShape>(slots);
                        ReadOnlySpan<byte> input = wire.AsSpan(0, end);
                        var reader = new LuminPackReader(ref input);
                        bool incomplete = false;
                        try
                        {
                            if (array) LuminPackSerializer.Deserialize(ref reader, ref slots);
                            else LuminPackSerializer.Deserialize(ref reader, ref list);
                        }
                        catch (Exception error) when (error is System.IO.InvalidDataException || error.GetType().Name == "LuminPackException")
                        {
                            incomplete = true;
                        }
                        IList<IShape> target = array ? slots : list;
                        if (incomplete != (end < registeredEnd) || !ReferenceEquals(target[0], first) || first.Y != 6 ||
                            (incomplete ? reader.Position != boundary || reader.Options != null || reader.InputDepth != 0 ||
                                !ReferenceEquals(target[1], second)
                            : reader.Position != wire.Length || !ReferenceEquals(reader.Options, state) || reader.InputDepth != 7 ||
                                target[1] is not CustomShape { Id: 9 } || target[2] is not Vector { X: 42 }))
                            throw new Exception("Registered dispatch in a fixed Union collection published the wrong state at " + end);
                    }
                }

                private static void CheckDictionaryWindow()
                {
                    IShape first = new Point { X = 7 }, second = new Vector { Y = 11 };
                    Dictionary<long, IShape> missing = null;
                    var sparse = new Dictionary<long, IShape>();
                    if (!LuminPackSerializer.Serialize(missing).SequenceEqual(BitConverter.GetBytes(-1)) ||
                        !LuminPackSerializer.Serialize(sparse).SequenceEqual(BitConverter.GetBytes(0)))
                        throw new Exception("The fixed Union dictionary lost its null or empty header.");
                    sparse.Add(1, first);
                    sparse.Add(2, null);
                    sparse.Add(3, second);
                    sparse.Remove(2);
                    var dense = new Dictionary<long, IShape> { [1] = first, [3] = second };
                    if (!LuminPackSerializer.Serialize(sparse).SequenceEqual(LuminPackSerializer.Serialize(dense)))
                        throw new Exception("The sparse Union dictionary wrote a removed entry or changed traversal order.");
                    var many = Enumerable.Range(0, 4096).ToDictionary(i => (long)i, i => i % 3 == 0 ? null : i % 3 == 1 ? first : second);
                    using var buffer = new LuminPack.Utility.LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(in many, buffer);
                    byte[] growing = buffer.GetSpan().ToArray();
                    buffer.ResetWrittenCount();
                    _ = ((System.Buffers.IBufferWriter<byte>)buffer).GetSpan(2 * growing.Length);
                    LuminPackSerializer.Serialize(in many, buffer);
                    if (!buffer.GetSpan().SequenceEqual(growing))
                        throw new Exception("The reserved dictionary window changed key, null or Union framing.");
                }
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        var input = TestCompilation.Create("NextUnionCollections",
            [CSharpSyntaxTree.ParseText(source, parse, "Entry.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
        var driver = CSharpGeneratorDriver.Create([new NextGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
        string generated = Generated(driver);
        var methods = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .SelectMany(file => file.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .ToArray();
        var unionWriters = methods
            .Where(method => method.Identifier.ValueText == "Write" && method.ParameterList.Parameters.Count == 2 &&
                method.Parent is StructDeclarationSyntax { Identifier.ValueText: "ListOfTextRootFormatter" or "ArrayOfEditFormatter" })
            .ToArray();
        Require(unionWriters.Length == 2 && unionWriters.All(method =>
            method.AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal)),
            "Local Union arrays and lists must allow their enclosing record to inline the binary traversal.");
        var cases = methods.Where(method => method.Identifier.ValueText.StartsWith("WriteCase", StringComparison.Ordinal) &&
            method.Parent is StructDeclarationSyntax { Identifier.ValueText: "ChangeFormatter" }).ToArray();
        Require(cases.Length == 5 &&
            cases.Single(method => method.ToString().Contains("ApplyStyleWriter.WriteWithPrefix", StringComparison.Ordinal))
                .AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal) &&
            cases.Single(method => method.ToString().Contains("StyleRangeWriter.WriteWithPrefix", StringComparison.Ordinal))
                .AttributeLists.ToString().Contains("NoInlining", StringComparison.Ordinal),
            "Only a single trailing reference should share the wide Union dispatcher's frame.");
        Require(generated.Contains("reader.CopyTo(ref freshReader);", StringComparison.Ordinal) &&
            generated.Contains("reader.Cursor = ref freshReader.Cursor;", StringComparison.Ordinal) &&
            generated.Contains("item = ReadRegisteredCase(ref reader);", StringComparison.Ordinal),
            "Fresh fixed Union lists must publish each checked tag and preserve the caller's registered reader.");
        Require(generated.Contains("AreSame(ref slot, ref lastSlot)", StringComparison.Ordinal) &&
            generated.Contains("case 71u when tag == ", StringComparison.Ordinal) &&
            generated.Contains("((object)existing).GetType()", StringComparison.Ordinal),
            "The fixed Union slot loop must use in-bounds references, complete hashes and exact runtime types.");
        Require(generated.Contains("ReadExistingItems(", StringComparison.Ordinal) &&
            generated.Contains("state.Cursor = ref reader.Cursor;", StringComparison.Ordinal),
            "A reused fixed Union list must publish its checked cursor after each successful slot.");
        foreach (string owner in new[] { "ListOfIDrawingFormatter", "IDrawingArrayFormatter" })
        {
            var mixed = methods.Single(method => method.Identifier.ValueText == "Read" &&
                method.Parent is StructDeclarationSyntax parent && parent.Identifier.ValueText == owner &&
                method.ToString().Contains("ReadExistingItems(", StringComparison.Ordinal)).ToString();
            Require(mixed.Contains("goto cursorComplete;", StringComparison.Ordinal) &&
                mixed.Contains("state.Cursor = ref reader.Cursor;", StringComparison.Ordinal) &&
                mixed.Contains("reader.CopyTo(ref state);", StringComparison.Ordinal),
                owner + " must publish the checked cursor for fixed blocks and all reader state for other cases.");
        }
        Require(generated.Contains("room / (int)widest", StringComparison.Ordinal) &&
            generated.Contains("WriteFixed(ref writer, ref cursor, entry)", StringComparison.Ordinal) &&
            generated.Contains("writer.RecordRoom() < 4 || !WriteAvailable(ref writer, current)", StringComparison.Ordinal),
            "Contiguous Unions must bound native-width batches and keep the payload checks of variable cases.");
        Require(generated.Contains("TryWriteRecord(ref writer, ref cursor, room,", StringComparison.Ordinal) &&
            generated.Contains("PayloadBytes(ValuesSnapshot.Elements)", StringComparison.Ordinal) &&
            generated.Contains("SerializeUnionAtCursor_Cut(ref writer, value, ref start,", StringComparison.Ordinal) &&
            generated.Contains("PayloadBytes(samplesSnapshot.Elements) + PayloadBytes(ticksSnapshot.Elements)", StringComparison.Ordinal) &&
            generated.Contains("2L * detailSnapshot.Length", StringComparison.Ordinal) &&
            generated.Contains("2L * TextSnapshot.Length", StringComparison.Ordinal),
            "Variable windows must bound the complete captured record before storing any of it.");
        Require(generated.Contains("writer.RecordRoom() >= 4L + (long)count *", StringComparison.Ordinal) &&
            generated.Contains("WriteRemaining(ref writer, ref cursor, ref entryRef,", StringComparison.Ordinal),
            "A dense fixed Union dictionary must bound the header and all pairs before deferring the remaining entries.");
        Require(generated.Contains("valueCursor = ref LuminPackWriter.WriteReserved<global::SensorKey>", StringComparison.Ordinal) &&
            generated.Contains("cursor = ref LuminPackWriter.WriteReserved<global::SensorKey>", StringComparison.Ordinal) &&
            generated.Contains("valueCursor = ref LuminPackWriter.WriteReserved<global::AnnotatedKey>", StringComparison.Ordinal) &&
            generated.Contains("cursor = ref LuminPackWriter.WriteReserved<global::AnnotatedKey>", StringComparison.Ordinal) &&
            generated.Contains("WriteBoundedNullableRoot(ref cursor, item)", StringComparison.Ordinal),
            "Native custom keys and bounded class values must retain their closed dictionary write loops.");
        Execute(output);
        Console.WriteLine("Passed Next fixed and variable Union array and list reuse, truncated reads and dense dictionary windows.");
    }

    /// <summary>Compiles modern fixed Union collections and verifies ordered per-element wire and round trips.</summary>
    /// <param name="references">Current platform and runtime references.</param>
    private static void VerifyCollectionDispatch(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            [assembly: LuminPackGeneratorOptions(LuminPackGenerationMode.MODE)]
            [LuminPackable, LuminPackUnion(0, typeof(First)), LuminPackUnion(1, typeof(Second))]
            public abstract partial class CollectionRoot { public int Id; }
            [LuminPackable] public sealed partial class First : CollectionRoot { public long Value; }
            [LuminPackable] public sealed partial class Second : CollectionRoot { public int Value; }
            [LuminPackable, LuminPackUnion(1, typeof(reader.NamedFields)), LuminPackUnion(2, typeof(reader.OtherFields))]
            public partial interface INamedStorage { }
            namespace reader
            {
                [LuminPackable]
                public sealed partial class NamedFields : INamedStorage
                {
                    public int value;
                    public int reader;
                    public int instance;
                    public int cursor;
                }
                [LuminPackable]
                public sealed partial class OtherFields : INamedStorage
                {
                    public int cursor2;
                    public int A;
                    public int B;
                    public int C;
                }
            }
            public static class Entry
            {
                public static void Check()
                {
                    CheckNamedStorage();
                    foreach (int count in new[] { 64, 600 })
                    {
                        var random = new Random(197);
                        var values = new CollectionRoot[count];
                        for (int i = 0; i < count; i++) values[i] = random.Next(2) == 0
                            ? (CollectionRoot)new First { Id = i, Value = i * 71L }
                            : new Second { Id = i, Value = -i };
                        values[count - 1] = null;
                        byte[] array = LuminPackSerializer.Serialize(values);
                        byte[] list = LuminPackSerializer.Serialize(new List<CollectionRoot>(values));
                        byte[] immutable = LuminPackSerializer.Serialize(ImmutableArray.CreateRange(values));
                        if (!array.AsSpan().SequenceEqual(list) || !array.AsSpan().SequenceEqual(immutable))
                            throw new Exception("Union collection wire differs by container.");
                        var copies = new[] {
                            global::LuminPackUnitTest.ConcreteReads.Read<CollectionRoot[]>(array, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref CollectionRoot[] concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)),
                            global::LuminPackUnitTest.ConcreteReads.Read<List<CollectionRoot>>(list, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref List<CollectionRoot> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)).ToArray(),
                            global::LuminPackUnitTest.ConcreteReads.Read<ImmutableArray<CollectionRoot>>(immutable, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ImmutableArray<CollectionRoot> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)).ToArray()
                        };
                        foreach (var copy in copies)
                            if (!LuminPackSerializer.Serialize(copy).AsSpan().SequenceEqual(array))
                                throw new Exception("Union collection order or payload changed.");
                    }
                }

                private static void CheckNamedStorage()
                {
                    INamedStorage first = new reader.NamedFields { value = 1, reader = 2, instance = 3, cursor = 4 };
                    INamedStorage second = new reader.OtherFields { cursor2 = 5, A = 6, B = 7, C = 8 };
                    byte[] direct = LuminPackSerializer.Serialize(first);
                    INamedStorage reused = new reader.NamedFields();
                    var original = reused;
                    LuminPackSerializer.Deserialize(direct.AsSpan(), ref reused);
                    if (!ReferenceEquals(reused, original) || reused is not reader.NamedFields { value: 1, reader: 2, instance: 3, cursor: 4 })
                        throw new Exception("The Union root changed a user field name or failed to refill the case.");

                    byte[] list = LuminPackSerializer.Serialize(new List<INamedStorage> { first, second });
                    var listCopy = global::LuminPackUnitTest.ConcreteReads.Read<List<INamedStorage>>(list,
                        static (global::System.ReadOnlySpan<byte> input, ref List<INamedStorage> target) => LuminPackSerializer.Deserialize(input, ref target));
                    if (listCopy[0] is not reader.NamedFields { value: 1, reader: 2, instance: 3, cursor: 4 } ||
                        listCopy[1] is not reader.OtherFields { cursor2: 5, A: 6, B: 7, C: 8 })
                        throw new Exception("The fresh Union list changed a user field name.");

                    byte[] dictionary = LuminPackSerializer.Serialize(new Dictionary<int, INamedStorage> { [1] = first, [2] = second });
                    var dictionaryCopy = global::LuminPackUnitTest.ConcreteReads.Read<Dictionary<int, INamedStorage>>(dictionary,
                        static (global::System.ReadOnlySpan<byte> input, ref Dictionary<int, INamedStorage> target) => LuminPackSerializer.Deserialize(input, ref target));
                    if (dictionaryCopy[1] is not reader.NamedFields { value: 1, reader: 2, instance: 3, cursor: 4 } ||
                        dictionaryCopy[2] is not reader.OtherFields { cursor2: 5, A: 6, B: 7, C: 8 })
                        throw new Exception("The fresh Union dictionary changed a user field or namespace name.");
                }
            }
            """;
        var options = new CSharpParseOptions(LanguageVersion.CSharp13, preprocessorSymbols: new[] { "NET8_0_OR_GREATER" });
        foreach (string mode in new[] { "Full", "Minimal" })
        {
            var compilation = TestCompilation.Create("UnionCollections_" + mode,
                new[] { CSharpSyntaxTree.ParseText(source.Replace("MODE", mode), options) }, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
            var driver = CSharpGeneratorDriver.Create(new[] { new LuminPackSourceGenerator().AsSourceGenerator(), new LuminPackAggregateGenerator().AsSourceGenerator() },
                parseOptions: options).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Require(!diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error), string.Join(Environment.NewLine, diagnostics));
            string generated = Generated(driver);
            Require(!generated.Contains("LuminPackUnionPartition", StringComparison.Ordinal) &&
                !generated.Contains("LuminUnionPartitionMap", StringComparison.Ordinal), "Fixed Union collections must use per-element dispatch.");
            Execute(output);
        }
    }

    /// <summary>Checks that a dictionary applies its root's exact comparisons and uses the fixed kernel only for eligible cases.</summary>
    /// <param name="driver">The completed generation.</param>
    /// <param name="cases">The expected fixed cases and their tags, in tag order.</param>
    private static void VerifyCursorGuards(GeneratorDriver driver, (string Type, int Tag)[] cases)
    {
        var chains = driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
            .SelectMany(file => file.SyntaxTree.GetRoot().DescendantNodes().OfType<IfStatementSyntax>())
            .Where(node => node.Parent is not ElseClauseSyntax &&
                node.Condition.ToString().Contains(" == typeof(global::Fixed)", StringComparison.Ordinal) &&
                node.Statement.ToString().Contains("nextIndex = ", StringComparison.Ordinal)).ToArray();
        Require(chains.Length != 0, "The dictionary lost its exact case chain.");
        foreach (var chain in chains)
        {
            var fixedArms = new List<IfStatementSyntax>();
            int count = 0;
            StatementSyntax? branch = chain;
            while (branch is IfStatementSyntax arm)
            {
                count++;
                if (arm.Statement.ToString().Contains("SerializeUnionAt", StringComparison.Ordinal))
                    fixedArms.Add(arm);
                branch = arm.Else?.Statement;
            }
            Require(count == 7 && branch is BlockSyntax &&
                branch.ToString().Contains("writer.CurrentIndex = nextIndex", StringComparison.Ordinal) &&
                branch.ToString().Contains("LuminPackUnionWriteUnmatched_", StringComparison.Ordinal),
                "The cursor chain must try all seven cases and publish the cursor before registration.");
            Require(fixedArms.Count == cases.Length, "A non-fixed case entered the fixed cursor kernel.");
            for (int index = 0; index < cases.Length; index++)
            {
                var (type, tag) = cases[index];
                Require(fixedArms[index].Condition is BinaryExpressionSyntax { Right: TypeOfExpressionSyntax typeOf } &&
                    typeOf.Type.ToString() == type && fixedArms[index].Statement.ToString().Contains("(byte)" + tag, StringComparison.Ordinal),
                    "The cursor chain lost or reordered " + type + ".");
            }
        }
    }

    /// <summary>Concatenates every generated source for structural checks.</summary>
    /// <param name="driver">The completed generation.</param>
    /// <returns>The generated source text.</returns>
    private static string Generated(GeneratorDriver driver) => string.Join(Environment.NewLine, driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources).Select(source => source.SourceText.ToString()));

    /// <summary>Creates independent root and leaf trees so nested dependency guards must observe edits.</summary>
    /// <param name="references">Platform and runtime references.</param>
    /// <param name="mode">The actual generation mode.</param>
    /// <param name="allowUnsafe">Whether manual registration is available.</param>
    /// <param name="modern">Whether the target enables the .NET 8 dispatch tiers.</param>
    /// <returns>The unchanged mixed Union fixture.</returns>
    private static CSharpCompilation Compilation(MetadataReference[] references, string mode, bool allowUnsafe, bool modern = false)
        => TestCompilation.Create("UnionCursor_" + mode + "_" + Guid.NewGuid().ToString("N"), new[]
        {
            CSharpSyntaxTree.ParseText(Source.Replace("MODE", mode), ParseOptions(modern), "Root.cs"),
            CSharpSyntaxTree.ParseText("[LuminPack.Attribute.LuminPackable] public sealed partial class Fixed : Root { public int Number; }", ParseOptions(modern), "Fixed.cs")
        }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: allowUnsafe, optimizationLevel: OptimizationLevel.Release));

    /// <summary>Creates a fresh pair of incremental generators under the fixture's language version.</summary>
    /// <param name="modern">Whether the target enables the .NET 8 dispatch tiers.</param>
    /// <returns>A driver that can be retained across a leaf edit.</returns>
    private static GeneratorDriver Driver(bool modern = false) => CSharpGeneratorDriver.Create(new[]
    {
        new LuminPackSourceGenerator().AsSourceGenerator(), new LuminPackAggregateGenerator().AsSourceGenerator()
    }, parseOptions: ParseOptions(modern));

    /// <summary>Selects the parse options and target symbols for the test fixture.</summary>
    /// <param name="modern">Whether to select the modern .NET target symbols.</param>
    /// <returns>The options.</returns>
    private static CSharpParseOptions ParseOptions(bool modern)
        => new(LanguageVersion.CSharp13, preprocessorSymbols: modern ? new[] { "NET8_0_OR_GREATER" } : null);

    /// <summary>Orders the exact generated files for retained-versus-fresh comparisons.</summary>
    /// <param name="driver">The completed generation.</param>
    /// <returns>Stable file identities and complete source text.</returns>
    private static string[] Files(GeneratorDriver driver) => driver.GetRunResult().Results.SelectMany(result => result.GeneratedSources)
        .Select(source => source.HintName + "\n" + source.SourceText).OrderBy(value => value, StringComparer.Ordinal).ToArray();

    /// <summary>Compiles and executes the actual generated mixed-case round trip.</summary>
    /// <param name="compilation">The completed consumer output.</param>
    private static void Execute(Compilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        Assembly.Load(image.ToArray()).GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
    }

    /// <summary>Reports a structural, documentation or runtime regression.</summary>
    /// <param name="condition">The required invariant.</param>
    /// <param name="message">The failure explanation.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
