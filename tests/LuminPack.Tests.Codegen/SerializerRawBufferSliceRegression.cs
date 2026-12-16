extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks exact writer slice writes and arbitrary writer callback behavior.</summary>
internal static class SerializerRawBufferSliceRegression
{
    /// <summary>Verifies compiler interception and the observable behavior of aliased and custom destinations.</summary>
    /// <param name="references">The framework and Core metadata references.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Runtime.InteropServices;
            using LuminPack;

            public static class RawBufferSliceCases
            {
                public static void Run()
                {
                    foreach (bool grow in new[] { false, true })
                    {
                        var writer = new ArrayBufferWriter<byte>(32);
                        writer.GetSpan(3).Slice(0, 3).Fill(0xA5);
                        writer.Advance(3);
                        var remaining = writer.GetMemory();
                        for (int index = 0; index < remaining.Length; index++)
                            remaining.Span[index] = (byte)(37 * index);
                        ReadOnlyMemory<byte> input = grow ? remaining : remaining.Slice(1, 6);
                        byte[] expected = LuminPackSerializer.Serialize(input);
                        LuminPackSerializer.Serialize(bufferWriter: writer, value: in input);
                        if (!writer.WrittenSpan.Slice(0, 3).SequenceEqual(new byte[] { 0xA5, 0xA5, 0xA5 }) ||
                            !writer.WrittenSpan.Slice(3).SequenceEqual(expected))
                            throw new Exception("Aliased slice append changed the prefix or payload.");
                    }

                    var words = new[] { -1, 131072, 5, 11 };
                    var segment = new ArraySegment<int>(words, 1, 2);
                    var exact = new ArrayBufferWriter<byte>();
                    LuminPackSerializer.Serialize(segment, exact);
                    if (!exact.WrittenSpan.SequenceEqual(LuminPackSerializer.Serialize(segment)))
                        throw new Exception("The sliced integer record changed.");
                    exact.Clear();
                    LuminPackSerializer.Serialize(default(ArraySegment<int>), exact);
                    if (exact.WrittenCount != sizeof(int) || MemoryMarshal.Read<int>(exact.WrittenSpan) != -1)
                        throw new Exception("The default segment lost its null marker.");

                    var bytes = new byte[] { 1, 2, 3, 4 };
                    ReadOnlyMemory<byte> ordinary = bytes;
                    var observer = new ObservedWriter(bytes);
                    WriteOrdinary(ordinary, observer);
                    if (observer.Calls != 1 || observer.Output.WrittenCount != 8 ||
                        !observer.Output.WrittenSpan.Slice(sizeof(int)).SequenceEqual(new byte[] { 1, 2, 3, 4 }))
                        throw new Exception("The general writer did not snapshot before its callback.");
                    observer.Fail = true;
                    try
                    {
                        WriteOrdinary(ordinary, observer);
                        throw new Exception("The output callback exception did not propagate.");
                    }
                    catch (InvalidOperationException error) when (ReferenceEquals(error, observer.Failure)) { }
                    if (observer.Output.WrittenCount != 8)
                        throw new Exception("A failing writer callback published an append.");

                    var unavailable = new UnavailableMemory();
                    ReadOnlyMemory<byte> inputWithoutSpan = unavailable.Memory;
                    try
                    {
                        LuminPackSerializer.Serialize(inputWithoutSpan, exact);
                        throw new Exception("The input memory exception did not propagate.");
                    }
                    catch (InvalidOperationException error) when (ReferenceEquals(error, unavailable.Failure)) { }
                    if (exact.WrittenCount != sizeof(int) || MemoryMarshal.Read<int>(exact.WrittenSpan) != -1)
                        throw new Exception("A failing input memory manager published an append.");
                }

                private static void WriteOrdinary(ReadOnlyMemory<byte> input, IBufferWriter<byte> output) =>
                    LuminPackSerializer.Serialize(in input, output);

                private sealed class ObservedWriter(byte[] input) : IBufferWriter<byte>
                {
                    internal readonly ArrayBufferWriter<byte> Output = new();
                    internal readonly InvalidOperationException Failure = new();
                    internal int Calls;
                    internal bool Fail;
                    public Span<byte> GetSpan(int sizeHint = 0)
                    {
                        Calls++;
                        if (Fail) throw Failure;
                        Array.Clear(input);
                        return Output.GetSpan(sizeHint);
                    }
                    public Memory<byte> GetMemory(int sizeHint = 0) => throw new Exception("Used GetMemory in a synchronous write.");
                    public void Advance(int count) => Output.Advance(count);
                }

                private sealed class UnavailableMemory : MemoryManager<byte>
                {
                    internal readonly InvalidOperationException Failure = new();
                    public override Memory<byte> Memory => CreateMemory(4);
                    public override Span<byte> GetSpan() => throw Failure;
                    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
                    public override void Unpin() => throw new NotSupportedException();
                    protected override void Dispose(bool disposing) { }
                }
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        var compilation = CSharpCompilation.Create("RawBufferSliceCases",
            [CSharpSyntaxTree.ParseText(source, parse, "RawBufferSliceCases.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var writerType = output.GetTypeByMetadataName("System.Buffers.IBufferWriter`1")!
            .Construct(output.GetSpecialType(SpecialType.System_Byte));
        var interceptors = driver.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method.Identifier.ValueText.StartsWith("LuminIntercept_", StringComparison.Ordinal) &&
                output.GetSemanticModel(method.SyntaxTree).GetDeclaredSymbol(method)!.Parameters.Any(parameter =>
                    SymbolEqualityComparer.Default.Equals(parameter.Type, writerType)))
            .ToArray();
        if (interceptors.Count(method => method.ToString().Contains("WriteRawBufferSlice<", StringComparison.Ordinal)) != 2 ||
            interceptors.Count(method => method.ToString().Contains("ReadOnlyMemoryOfByte", StringComparison.Ordinal) &&
                !method.ToString().Contains("WriteRawBufferSlice<", StringComparison.Ordinal)) != 1)
            throw new InvalidOperationException("Raw slice writes did not distinguish exact and arbitrary writer call sites.");

        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        if (!emitted.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, emitted.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)));
        Assembly.Load(image.ToArray()).GetType("RawBufferSliceCases")!.GetMethod("Run")!.Invoke(null, null);
        Console.WriteLine("Passed raw buffer slice output, overlap, growth and arbitrary writer callbacks.");
    }
}
