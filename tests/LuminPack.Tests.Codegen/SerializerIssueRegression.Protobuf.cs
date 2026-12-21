extern alias ModelBasedAnalyzer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

internal static partial class SerializerIssueRegression
{
    /// <summary>Verifies direct generated Protobuf messages against independent proto3 wire vectors.</summary>
    /// <param name="references">Framework and runtime metadata references.</param>
    internal static void RunProtobuf(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Collections.Generic;
            using System.IO;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            using LuminPack.Utility;

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Message
            {
                [LuminPackOrder(16)] public bool Flag;
                [LuminPackOrder(1)] public int Id { get; set; }
                [LuminPackOrder(2)] public string Text = "initial";
                [LuminPackOrder(3, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Delta;
                [LuminPackOrder(4)] public int? Optional;
                [LuminPackOrder(5)] public List<uint> Values = new();
                [LuminPackOrder(6)] public byte[] Data;
                [LuminPackOrder(7)] public Child Child;
                [LuminPackOrder(8)] public Child[] Children;
                [LuminPackOrder(9)] public Dictionary<string, int> Scores;
                [LuminPackOrder(10, ProtobufOptional = true)] public string Note;
                [LuminPackOrder(11, ProtobufPacked = false)] public int[] Expanded;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Child
            {
                [LuminPackOrder(1)] public int Count;
                [LuminPackOrder(2)] public string Name;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public struct Detail
            {
                [LuminPackOrder(1)] public string Key;
                [LuminPackOrder(2)] public byte[] Content;
                [LuminPackOrder(15)] public ulong Value;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Record
            {
                [LuminPackOrder(1)] public Detail Detail;
                [LuminPackOrder(2)] public Detail? Optional;
            }

            public enum Mode { Zero, Active }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public struct Scalars
            {
                [LuminPackOrder(1, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public uint Bits;
                [LuminPackOrder(2, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public long Signed;
                [LuminPackOrder(3)] public float X;
                [LuminPackOrder(4)] public double Y;
                [LuminPackOrder(5)] public Mode Mode;
                [LuminPackOrder(6, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public long Delta;
                [LuminPackOrder(536870911)] public ulong Max;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf, MaxStringLength = 2,
                MaxInputBytes = 32, MaxCollectionLength = 2, MaxDepth = 2)]
            public sealed class Limited
            {
                [LuminPackOrder(1)] public List<int> Items;
                [LuminPackOrder(2)] public Limited Next;
                [LuminPackOrder(3)] public string Name;
                [LuminPackOrder(4)] public byte[] Data;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Empty { }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf, MaxCollectionLength = 4)]
            public sealed class Samples
            {
                [LuminPackOrder(1)] public float[] Values;
                [LuminPackOrder(2, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public long[] Offsets;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf, MaxCollectionLength = 128)]
            public sealed class Packed
            {
                [LuminPackOrder(1)] public uint[] Counts;
                [LuminPackOrder(2, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int[] Deltas;
                [LuminPackOrder(3)] public List<int> Ids;
                [LuminPackOrder(4)] public List<float> Points;
                [LuminPackOrder(5, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public List<long> Times;
            }

            [LuminPackable] public sealed class DefaultRecord { [LuminPackOrder(0)] public int Id; }

            public static class Entry
            {
                public static void Check()
                {
                    CheckVarints();
                    CheckPacked();
                    CheckText();
                    var value = new Message
                    {
                        Id = 150, Text = "é", Delta = -2, Optional = 0, Values = new() { 0, 127, 128, 300 },
                        Data = new byte[] { 0, 255 }, Child = new Child { Count = 1 },
                        Children = new[] { new Child(), new Child { Name = "a" } },
                        Scores = new() { ["x"] = 7 }, Note = "", Expanded = new[] { 0, 3 }, Flag = true
                    };
                    var expected = Convert.FromHexString("0896011202C3A9180320002A06007F8001AC02320200FF3A020801" +
                        "420042031201614A050A01781007520058005803800101");
                    Same(LuminPackSerializer.Serialize(value), expected);
                    Same(LuminPackSerializer.Serialize<Message, LuminPackUtf16LengthOptions>(value), expected);
                    Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Message>(expected)), expected);
                    using var buffer = new LuminBufferWriter(true);
                    LuminPackSerializer.Serialize(value, buffer);
                    Same(buffer.GetSpan(), expected);
                    var output = new ArrayBufferWriter<byte>();
                    LuminPackSerializer.Serialize(value, output);
                    Same(output.WrittenSpan, expected);
                    var json = LuminPackSerializer.SerializeJson(value);
                    if (LuminPackSerializer.DeserializeJson<Message>(json).Id != 150) throw new Exception(json);
                    Same(LuminPackSerializer.Serialize(new DefaultRecord { Id = 150 }), Convert.FromHexString("0196000000"));
                    Same(LuminPackSerializer.Serialize(new Empty()), Array.Empty<byte>());
                    bool nullRejected = false;
                    try { LuminPackSerializer.Serialize<Message>(null); }
                    catch (ArgumentNullException) { nullRejected = true; }
                    if (!nullRejected) throw new Exception("null message");
                    nullRejected = false;
                    try { LuminPackSerializer.Serialize(new Message { Children = new Child[] { null } }); }
                    catch (ArgumentException) { nullRejected = true; }
                    if (!nullRejected) throw new Exception("null repeated element");
                    if (LuminPackSerializer.Deserialize<Empty>(Array.Empty<byte>()) == null) throw new Exception("empty");
                    var samples = new Samples { Values = new[] { 1f, 0f, 2f }, Offsets = new[] { -1L } };
                    var packed = Convert.FromHexString("0A0C0000803F00000000000000401208FFFFFFFFFFFFFFFF");
                    Same(LuminPackSerializer.Serialize(samples), packed);
                    Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Samples>(packed)), packed);
                    Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Samples>(
                        Convert.FromHexString("0A040000803F0D000000000A04000000401208FFFFFFFFFFFFFFFF"))), packed);
                    foreach (string invalid in new[] { "0A0100", "120400000000", "0A10000000000000000000000000000000000D00000000" })
                    {
                        try { LuminPackSerializer.Deserialize<Samples>(Convert.FromHexString(invalid)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("invalid fixed segment " + invalid);
                    }
                    var old = value;
                    var bytes = Convert.FromHexString("280108072A02020328042A010508093A0208063A031201784A050A01781001" +
                        "4A050A017810025A02000360016900000000000000007201007B08017C850100000000");
                    if (LuminPackSerializer.Deserialize(bytes, ref value) != bytes.Length || !ReferenceEquals(old, value) ||
                        value.Id != 9 || value.Text != "" || value.Optional.HasValue || value.Note != null ||
                        value.Flag || value.Child.Count != 6 || value.Child.Name != "x" || value.Scores["x"] != 2 ||
                        value.Expanded.Length != 2 || !value.Values.ToArray().AsSpan().SequenceEqual(new uint[] { 1, 2, 3, 4, 5 }))
                        throw new Exception("merge, packed segments or reuse");
                    var scalar = new Scalars { Bits = 0x12345678, Signed = -2, X = 1, Y = -2, Mode = (Mode)7,
                        Delta = long.MinValue, Max = ulong.MaxValue };
                    var fixedBytes = Convert.FromHexString("0D7856341211FEFFFFFFFFFFFFFF1D0000803F2100000000000000C02807" +
                        "30FFFFFFFFFFFFFFFFFF01F8FFFFFF0FFFFFFFFFFFFFFFFFFF01");
                    Same(LuminPackSerializer.Serialize(scalar), fixedBytes);
                    Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Scalars>(fixedBytes)), fixedBytes);
                    Same(LuminPackSerializer.Serialize(new Child { Count = -1 }), Convert.FromHexString("08FFFFFFFFFFFFFFFFFF01"));
                    var record = LuminPackSerializer.Deserialize<Record>(Convert.FromHexString("0A037880010A001200"));
                    if (record.Detail.Key != "" || record.Detail.Content.Length != 0 || record.Detail.Value != 128 ||
                        record.Optional?.Key != "" || record.Optional.Value.Content.Length != 0)
                        throw new Exception("embedded struct defaults or merge");
                    Same(LuminPackSerializer.Serialize(record), Convert.FromHexString("0A037880011200"));
                    var large = new Message { Child = new Child { Name = new string('a', 20000) } };
                    if (LuminPackSerializer.Deserialize<Message>(LuminPackSerializer.Serialize(large)).Child.Name.Length != 20000)
                        throw new Exception("nested length backpatch");
                    var nested = LuminPackSerializer.Deserialize<Limited>(Convert.FromHexString("120408010802"));
                    if (nested.Next.Items.Count != 2) throw new Exception("valid depth");
                    foreach (string hex in new[] { "00", "07", "0C", "0B14", "80", "0880", "08FFFFFFFFFFFFFFFFFF02",
                        "0A0180", "0A03010203", "08010A020203", "1A03616263", "2203010203", "220400", "12021200",
                        "12FFFFFFFFFFFFFFFFFF01", "1A01FF", new string('0', 66) })
                    {
                        try { LuminPackSerializer.Deserialize<Limited>(Convert.FromHexString(hex)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("accepted invalid payload " + hex);
                    }
                }

                private static void CheckVarints()
                {
                    for (int bit = 0; bit < 64; bit++)
                    foreach (ulong value in new[] { (1UL << bit) - 1, 1UL << bit, ulong.MaxValue << bit })
                    {
                        var expected = new List<byte>();
                        ulong rest = value;
                        while (rest >= 128)
                        {
                            expected.Add((byte)(128 | (rest & 127)));
                            rest >>= 7;
                        }
                        expected.Add((byte)rest);
                        var storage = new byte[expected.Count + 2];
                        storage[0] = storage[storage.Length - 1] = 0x55;
                        Span<byte> destination = storage.AsSpan(1, expected.Count);
                        var writer = new LuminPack.Core.LuminPackWriter(ref destination);
                        writer.WriteProtobufVarint(value);
                        if (storage[0] != 0x55 || storage[storage.Length - 1] != 0x55 || writer.Position != expected.Count)
                            throw new Exception("varint bounds");
                        Same(destination, expected.ToArray());
                        var reader = new LuminPack.Core.LuminPackProtobufReader(storage.AsSpan(1), 0, 0, 1);
                        if (reader.ReadVarint() != value || reader.ReadVarint() != 0x55 || !reader.End)
                            throw new Exception("varint width " + bit);
                        for (int cut = 0; cut < expected.Count; cut++)
                        {
                            var shortReader = new LuminPack.Core.LuminPackProtobufReader(destination.Slice(0, cut), 0, 0, 1);
                            try { shortReader.ReadVarint(); }
                            catch (InvalidDataException) { continue; }
                            throw new Exception("truncated varint");
                        }
                    }
                }

                private static void CheckPacked()
                {
                    for (int length = 0; length <= 128; length++)
                    {
                        var value = new Packed { Counts = new uint[length], Deltas = new int[length], Ids = new() };
                        var wire = new List<byte>();
                        for (int field = 1; field <= 3 && length != 0; field++)
                        {
                            wire.Add((byte)(field * 8 + 2));
                            wire.Add((byte)length);
                            if (length == 128) wire.Add(1);
                            for (int i = 0; i < length; i++)
                            {
                                int bits = (i * 73 + 127) & 127;
                                wire.Add((byte)bits);
                                if (field == 1) value.Counts[i] = (uint)bits;
                                if (field == 2) value.Deltas[i] = (bits & 1) == 0 ? bits / 2 : -1 - bits / 2;
                                if (field == 3) value.Ids.Add(bits);
                            }
                        }
                        Same(LuminPackSerializer.Serialize(value), wire.ToArray());
                        var copy = LuminPackSerializer.Deserialize<Packed>(wire.ToArray());
                        if (!copy.Counts.AsSpan().SequenceEqual(value.Counts) || !copy.Deltas.AsSpan().SequenceEqual(value.Deltas) ||
                            !copy.Ids.ToArray().AsSpan().SequenceEqual(value.Ids.ToArray()))
                            throw new Exception("integer segment length " + length);
                    }

                    var fixedBytes = Convert.FromHexString("2208000000800100C07F2A10FFFFFFFFFFFFFFFF0000000000000080");
                    var fixedCopy = LuminPackSerializer.Deserialize<Packed>(fixedBytes);
                    if (fixedCopy.Points.Count != 2 || fixedCopy.Times[1] != long.MinValue)
                        throw new Exception("fixed lists");
                    Same(LuminPackSerializer.Serialize(fixedCopy), fixedBytes);
                    var split = LuminPackSerializer.Deserialize<Packed>(Convert.FromHexString(
                        "0A10000102030405060708090A0B0C0D0E0F0880010A02000122040000803F2500000040220400004040"));
                    if (split.Counts.Length != 19 || split.Counts[15] != 15 || split.Counts[16] != 128 ||
                        split.Counts[18] != 1 || !split.Points.ToArray().AsSpan().SequenceEqual(new[] { 1f, 2f, 3f }))
                        throw new Exception("packed and expanded segments");
                    var mixed = new Packed { Counts = new uint[128], Deltas = new int[128], Ids = new() };
                    for (int i = 0; i < 128; i++)
                    {
                        mixed.Counts[i] = i == 127 ? uint.MaxValue : (uint)i;
                        mixed.Deltas[i] = i == 32 ? int.MinValue : i - 63;
                        mixed.Ids.Add(i % 7 == 0 ? -1 : i);
                    }
                    var result = LuminPackSerializer.Deserialize<Packed>(LuminPackSerializer.Serialize(mixed));
                    if (!result.Counts.AsSpan().SequenceEqual(mixed.Counts) || !result.Deltas.AsSpan().SequenceEqual(mixed.Deltas) ||
                        !result.Ids.ToArray().AsSpan().SequenceEqual(mixed.Ids.ToArray()))
                        throw new Exception("mixed integer widths");
                    foreach (string invalid in new[] { "2203000000", "2A0700000000000000", "0A10" + new string('0', 30) + "80",
                        "1A10FFFFFFFFFFFFFFFFFF02000000000000", "0A8101" + new string('0', 258),
                        "128001" + new string('0', 256) + "1000", "228404" + new string('0', 1032) })
                    {
                        try { LuminPackSerializer.Deserialize<Packed>(Convert.FromHexString(invalid)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("invalid packed segment " + invalid);
                    }
                }

                private static void CheckText()
                {
                    for (int size = 1; size <= 34; size++)
                    foreach (string suffix in new[] { "a", "\0", "é", "🌠" })
                    {
                        string text = new string('x', size - 1) + suffix;
                        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
                        var wire = new List<byte> { 18, (byte)bytes.Length };
                        wire.AddRange(bytes);
                        Same(LuminPackSerializer.Serialize(new Child { Name = text }), wire.ToArray());
                        if (LuminPackSerializer.Deserialize<Child>(wire.ToArray()).Name != text)
                            throw new Exception("UTF-8 length " + size);
                        wire[wire.Count - 1] = 255;
                        try { LuminPackSerializer.Deserialize<Child>(wire.ToArray()); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("invalid UTF-8 suffix");
                    }
                }

                private static void Same(ReadOnlySpan<byte> actual, byte[] expected)
                {
                    if (!actual.SequenceEqual(expected))
                        throw new Exception(Convert.ToHexString(actual) + " != " + Convert.ToHexString(expected));
                }
            }
            """;
        foreach (bool intercept in new[] { false, true })
        {
            var assembly = CompileConsumer(references, source, "Protobuf" + intercept, intercept: intercept);
            assembly.GetType("Entry")!.GetMethod("Check")!.Invoke(null, null);
        }
        VerifyProtobufDiagnostics(references);
        Console.WriteLine("Passed Protobuf wire vectors, generated entries, merge, limits and diagnostics.");
    }

    /// <summary>Rejects ambiguous field contracts and compares edited output with a fresh driver.</summary>
    /// <param name="references">Framework and runtime metadata references.</param>
    private static void VerifyProtobufDiagnostics(MetadataReference[] references)
    {
        const string declaration = """
            using LuminPack.Attribute;
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Packet { [LuminPackOrder(1)] public int Id; }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["NET8_0_OR_GREATER"]);
        CSharpCompilation Create(string text) => TestCompilation.Create("ProtobufEdit",
            [CSharpSyntaxTree.ParseText(text, parse, "Models.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        GeneratorDriver Driver() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        static IEnumerable<string> Files(GeneratorDriver driver) => driver.GetRunResult().GeneratedTrees.Select(tree => tree.ToString()).Order();
        var retained = Driver().RunGenerators(Create(declaration));
        foreach (string edit in new[] { "2", "2, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag" })
        {
            var input = Create(declaration.Replace("Order(1)", "Order(" + edit + ")"));
            var updated = retained.RunGenerators(input);
            if (Files(retained).SequenceEqual(Files(updated)) || !Files(updated).SequenceEqual(Files(Driver().RunGenerators(input))))
                throw new InvalidOperationException("Protobuf edits did not invalidate the generated schema.");
            retained = updated;
        }
        var mixed = retained.RunGenerators(Create(declaration + """
            [LuminPackable] public sealed class Mixed { public Packet Payload; }
            public static class Usage
            {
                public static byte[] Encode(Packet[] values) => LuminPack.LuminPackSerializer.Serialize(values);
            }
            """)).GetRunResult().Diagnostics;
        if (mixed.Count(d => d.Id == "LuminPack126") != 2)
            throw new InvalidOperationException("Missing message boundary diagnostics.");
        const string invalid = """
            public int Missing;
            [LuminPackOrder(0)] public int Zero;
            [LuminPackOrder(1)] public int Duplicate;
            [LuminPackOrder(19000)] public int Reserved;
            [LuminPackOrder(536870912)] public int Large;
            [LuminPackOrder(2)] public decimal Amount;
            [LuminPackOrder(3, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public uint Unsigned;
            [LuminPackOrder(4, ProtobufPacked = false)] public string Text;
            """;
        var diagnostics = retained.RunGenerators(Create(declaration.Replace("int Id;", "int Id; " + invalid))).GetRunResult().Diagnostics;
        if (diagnostics.Count(d => d.Id == "LuminPack126" && d.Location.IsInSource) != 8)
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics));
    }
}
