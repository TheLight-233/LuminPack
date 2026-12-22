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
                [LuminPackOrder(2)] public string Name = "";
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

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class ScalarRun
            {
                [LuminPackOrder(1)] public int Id { get; set; }
                [LuminPackOrder(2)] public bool? Flag;
                [LuminPackOrder(3)] public uint Mask;
                [LuminPackOrder(15)] public Mode Mode;
                [LuminPackOrder(16, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public uint Code;
                [LuminPackOrder(2047, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Delta;
                [LuminPackOrder(2048)] public double X;
                [LuminPackOrder(262144)] public float Y { get; set; }
                [LuminPackOrder(33554432, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public long Z;
                [LuminPackOrder(536870911)] public ulong Last;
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
                [LuminPackOrder(5)] public Dictionary<int, int> Map;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf, MaxCollectionLength = 4)]
            public sealed class Segments
            {
                [LuminPackOrder(1)] public long[] Numbers;
                [LuminPackOrder(2)] public bool[] Bits;
                [LuminPackOrder(3)] public List<bool> Flags;
                [LuminPackOrder(4)] public List<string> Names;
                [LuminPackOrder(5)] public string[] Labels;
                [LuminPackOrder(6)] public Mode[] Modes;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class IntegerMap
            {
                [LuminPackOrder(1)] public Dictionary<int, int> Entries;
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

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class FixedRuns
            {
                [LuminPackOrder(1)] public float Scalar;
                [LuminPackOrder(2)] public double? Present;
                [LuminPackOrder(3, ProtobufPacked = false)] public float[] Values;
                [LuminPackOrder(15, ProtobufPacked = false, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public List<long> Times;
                [LuminPackOrder(16, ProtobufPacked = false)] public double[] Weights;
                [LuminPackOrder(2047, ProtobufPacked = false, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)] public List<uint> Ids;
                [LuminPackOrder(2048, ProtobufPacked = false)] public float[] Tail;
                [LuminPackOrder(262144, ProtobufPacked = false)] public double[] Wide;
                [LuminPackOrder(536870911, ProtobufPacked = false)] public float[] Last;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Snapshot
            {
                [LuminPackOrder(1)] public long Tick;
                [LuminPackOrder(2)] public Entity Single;
                [LuminPackOrder(3)] public List<Entity> Items { get; set; }
                [LuminPackOrder(4)] public Entity[] Array;
                [LuminPackOrder(5)] public Dictionary<int, double> Weights;
                [LuminPackOrder(16)] public Dictionary<string, Child> Owners;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Entity
            {
                [LuminPackOrder(1)] public int Id { get; set; }
                [LuminPackOrder(2)] public List<int> Values = new();
                [LuminPackOrder(3)] public Child Detail;
                [LuminPackOrder(4)] public Dictionary<string, string> Labels = new();
                [LuminPackOrder(5)] public List<string> Names = [];
                [LuminPackOrder(6)] public byte[][] Data = Array.Empty<byte[]>();
                [LuminPackOrder(7)] public Detail[] Records;
                [LuminPackOrder(8)] public float? Ratio;
                [LuminPackOrder(16)] public string[] Tags;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf,
                MaxCollectionLength = 2, MaxStringLength = 2, MaxDepth = 2)]
            public sealed class Restricted
            {
                [LuminPackOrder(1)] public List<Entity> Items;
                [LuminPackOrder(2)] public Dictionary<int, int> Map;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Observed
            {
                public static int Calls;
                [LuminPackOrder(1)] public int Value;
                [LuminPackOnDeserialized] public void Complete() => Calls++;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Constructed
            {
                public static int Calls;
                [LuminPackOrder(1)] public int Value = ++Calls;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Observers
            {
                [LuminPackOrder(1)] public Observed Hook;
                [LuminPackOrder(2)] public List<Constructed> Items;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public interface ICommand { }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            [LuminPackUnion(16, typeof(Halt))]
            public abstract class ActionBase { }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Move : ActionBase, ICommand
            {
                [LuminPackOrder(1)] public int X;
                [LuminPackOrder(2)] public int Y;
                [LuminPackOrder(3)] public List<int> Steps = new();
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Halt : ActionBase, ICommand
            {
                [LuminPackOrder(1)] public string Reason = "";
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Commands
            {
                [LuminPackOrder(5)] public List<ICommand> Batch;
                public ICommand Active { get; set; }
                [LuminPackOrder(4)] public ActionBase Next;
                [LuminPackOrder(3)] public int Tick;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf, MaxDepth = 2)]
            public sealed class LimitedChoice
            {
                public ICommand Current;
                [LuminPackOrder(3)] public ICommand Wrapped;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Choice
            {
                [LuminPackOrder(1, ProtobufOneOf = "body")] public int? Count;
                [LuminPackOrder(2, ProtobufOneOf = "body")] public Mode? State;
                [LuminPackOrder(3, ProtobufOneOf = "body")] public string Text { get; set; }
                [LuminPackOrder(4, ProtobufOneOf = "body")] public byte[] Data;
                [LuminPackOrder(5, ProtobufOneOf = "body")] public Child Nested;
                [LuminPackOrder(6, ProtobufOneOf = "body")] public Detail? Value;
                [LuminPackOrder(7, ProtobufOneOf = "flag")] public bool? Enabled;
                [LuminPackOrder(8, ProtobufOneOf = "flag")] public float? Weight;
                [LuminPackOrder(536870911, ProtobufOneOf = "flag")] public double? Max;
                public LuminPackProtobufUnknownFields Extra { get; set; }
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public struct Relay
            {
                [LuminPackOrder(1)] public Choice Message;
                public LuminPackProtobufUnknownFields Extra;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Archive
            {
                public ICommand Active;
                [LuminPackOrder(3)] public int[] Numbers;
                [LuminPackOrder(4)] public Dictionary<int, int> Map;
                public LuminPackProtobufUnknownFields Extra;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public struct Opaque
            {
                public LuminPackProtobufUnknownFields Extra;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public struct UnknownSegments
            {
                [LuminPackOrder(1)] public Opaque? Payload;
                [LuminPackOrder(2)] public int End;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class KeyEncodings
            {
                [LuminPackOrder(1, ProtobufKeyEncoding = LuminPackProtobufEncoding.ZigZag, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)]
                public Dictionary<int, long> Signed;
                [LuminPackOrder(2, ProtobufKeyEncoding = LuminPackProtobufEncoding.Fixed, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)]
                public Dictionary<uint, long> Fixed;
                [LuminPackOrder(3, ProtobufKeyEncoding = LuminPackProtobufEncoding.Fixed, ProtobufEncoding = LuminPackProtobufEncoding.Fixed)]
                public Dictionary<long, uint> Wide;
            }

            [LuminPackable] public sealed class DefaultRecord { [LuminPackOrder(0)] public int Id; }

            public static class Entry
            {
                public static void Check()
                {
                    CheckOneOf();
                    CheckProto3();
                    CheckVarints();
                    CheckScalarRuns();
                    CheckPacked();
                    CheckIntegerRuns();
                    CheckFixedRuns();
                    CheckText();
                    CheckWindows();
                    CheckSegments();
                    CheckMaps();
                    CheckAllocations();
                    CheckPackedReuse();
                    CheckMessageReuse();
                    CheckValueReuse();
                    CheckRetentionGuards();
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
                    if (LuminPackSerializer.Deserialize<Message>(Convert.FromHexString("8880808000818080808000")).Id != 1)
                        throw new Exception("a five-byte tag or a longer scalar varint was rejected");
                    foreach (string hex in new[] { "00", "07", "0C", "0B14", "80", "0880", "08FFFFFFFFFFFFFFFFFF02",
                        "88808080800001", "888080808080808000D209", "0B8C8080808000",
                        "0A0180", "0A03010203", "08010A020203", "1A03616263", "2203010203", "220400", "12021200",
                        "12FFFFFFFFFFFFFFFFFF01", "1A01FF", new string('0', 66) })
                    {
                        try { LuminPackSerializer.Deserialize<Limited>(Convert.FromHexString(hex)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("accepted invalid payload " + hex);
                    }
                }

                private static void CheckScalarRuns()
                {
                    Same(LuminPackSerializer.Serialize(new ScalarRun()), Array.Empty<byte>());
                    foreach (int id in new[] { 1, 127, 128, 16383, 16384, 2097151, 2097152, int.MaxValue, int.MinValue })
                    {
                        var message = new ScalarRun
                        {
                            Id = id, Flag = false, Mask = uint.MaxValue, Mode = (Mode)(-1), Code = 0x12345678,
                            Delta = int.MinValue, X = BitConverter.Int64BitsToDouble(0x7ff8000000000002),
                            Y = -0f, Z = long.MinValue, Last = ulong.MaxValue
                        };
                        // Independent keys of all five widths, including an explicitly present false and a negative enum.
                        var bytes = new List<byte> { 8 };
                        AppendInteger(bytes, unchecked((ulong)id));
                        bytes.AddRange(new byte[] { 16, 0, 24 });
                        AppendInteger(bytes, uint.MaxValue);
                        bytes.Add(120);
                        AppendInteger(bytes, ulong.MaxValue);
                        bytes.AddRange(Convert.FromHexString("850178563412F87F"));
                        AppendInteger(bytes, uint.MaxValue);
                        bytes.AddRange(Convert.FromHexString("818001020000000000F87F85808001000000808080808001"));
                        AppendInteger(bytes, ulong.MaxValue);
                        bytes.AddRange(Convert.FromHexString("F8FFFFFF0F"));
                        AppendInteger(bytes, ulong.MaxValue);
                        byte[] expected = bytes.ToArray();
                        Same(LuminPackSerializer.Serialize(message), expected);
                        Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<ScalarRun>(expected)), expected);

                        const int start = 3;
                        byte[] storage = new byte[128];
                        foreach (int length in new[] { expected.Length - 1, expected.Length, 92, 120 })
                        {
                            storage.AsSpan().Fill(0x55);
                            Span<byte> window = storage.AsSpan(0, start + length);
                            var writer = new LuminPack.Core.LuminPackWriter(ref window) { Position = start };
                            try
                            {
                                LuminPackSerializer.Serialize(ref writer, in message);
                                if (writer.Position != start + expected.Length || length < expected.Length)
                                    throw new Exception("scalar run cursor");
                                Same(window.Slice(start, expected.Length), expected);
                            }
                            catch (Exception e) when (length < expected.Length && e.GetType().Name == "LuminPackException") { }
                            if (storage.AsSpan(0, start).ContainsAnyExcept((byte)0x55) ||
                                storage.AsSpan(start + Math.Min(length, expected.Length)).ContainsAnyExcept((byte)0x55))
                                throw new Exception("scalar run wrote beyond the record");
                        }
                        if (Allocated(() =>
                        {
                            Span<byte> window = storage;
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            LuminPackSerializer.Serialize(ref writer, in message);
                        }) != 0) throw new Exception("scalar run allocated");
                    }
                }

                private static void CheckVarints()
                {
                    for (int bit = 0; bit < 64; bit++)
                    foreach (ulong value in new[] { (1UL << bit) - 1, 1UL << bit, ulong.MaxValue << bit })
                    {
                        var expected = new List<byte>();
                        AppendInteger(expected, value);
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
                        expected.Insert(0, 120);
                        var keyed = new byte[expected.Count + 2];
                        keyed[0] = keyed[^1] = 0x55;
                        Span<byte> exact = keyed.AsSpan(1, expected.Count);
                        var tagged = new LuminPack.Core.LuminPackWriter(ref exact);
                        tagged.WriteProtobufField(120, value);
                        Same(exact, expected.ToArray());
                        if (keyed[0] != 0x55 || keyed[^1] != 0x55 || tagged.Position != expected.Count)
                            throw new Exception("tagged varint bounds");
                    }
                    for (int width = 1; width <= 10; width++)
                    {
                        // Protobuf also accepts longer encodings of small positive lengths.
                        var data = new byte[width + 2];
                        data.AsSpan(0, width).Fill(0x80);
                        data[0] = 0x81;
                        data[width - 1] &= 0x7f;
                        data[width] = 42;
                        data[width + 1] = 55;
                        var blocks = new LuminPack.Core.LuminPackProtobufReader(data, 1, 1, 2);
                        var inner = blocks.ReadBlock();
                        if (inner.ReadVarint() != 42 || !inner.End || blocks.ReadVarint() != 55 || !blocks.End)
                            throw new Exception("bounded length prefix " + width);
                        var shortBlock = new LuminPack.Core.LuminPackProtobufReader(data.AsSpan(0, width), 1, 1, 2);
                        try { shortBlock.ReadBlock(); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("missing block payload " + width);
                    }
                    foreach (byte last in new byte[] { 2, 127, 128, 255 })
                    {
                        byte[] invalid = { 0x81, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, last, 0 };
                        var overflow = new LuminPack.Core.LuminPackProtobufReader(invalid, 1, 1, 2);
                        try { overflow.ReadVarint(); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("overflowing final group " + last);
                    }
                    Same(LuminPackSerializer.Serialize(new Message { Id = 0x1abcde, Text = "" }), Convert.FromHexString("08DEF96A"));
                }

                private static void AppendInteger(List<byte> bytes, ulong value)
                {
                    while (value >= 128)
                    {
                        bytes.Add((byte)(128 | (value & 127)));
                        value >>= 7;
                    }
                    bytes.Add((byte)value);
                }

                private static void CheckIntegerRuns()
                {
                    int[] mixed = { 0, 128, 127, 16383, 16384, 1 << 21, 1 << 28, int.MaxValue, -1, int.MinValue };
                    foreach (int count in new[] { 15, 16, 17, 23, 31, 32, 33, 63, 64, 65, 127, 128 })
                    for (int mode = 0; mode < 5; mode++)
                    {
                        var value = new Packed { Counts = new uint[count], Deltas = new int[count], Ids = new() };
                        var wire = new List<byte>();
                        for (int field = 1; field <= 3; field++)
                        {
                            var body = new List<byte>();
                            for (int i = 0; i < count; i++)
                            {
                                int word = mode == 3 ? mixed[i % mixed.Length] : (i & 1) == 0 ? 128 : 16383;
                                if (mode == 2 && i == count - 2) word = 1;
                                if (mode == 2 && i == count - 1) word = 16384;
                                if (field == 1)
                                    AppendInteger(body, value.Counts[i] = unchecked((uint)word));
                                else if (field == 2)
                                {
                                    int n = mode switch
                                    {
                                        0 => word / 2,
                                        1 => -1 - word / 2,
                                        4 => (i & 1) == 0 ? -8192 : 64,
                                        _ => word
                                    };
                                    value.Deltas[i] = n;
                                    AppendInteger(body, n < 0 ? (ulong)(-2L * n - 1) : (ulong)(2L * n));
                                }
                                else
                                {
                                    value.Ids.Add(word);
                                    AppendInteger(body, unchecked((ulong)word));
                                }
                            }
                            wire.Add((byte)(field * 8 + 2));
                            AppendInteger(wire, (uint)body.Count);
                            wire.AddRange(body);
                        }
                        var expected = wire.ToArray();
                        Same(LuminPackSerializer.Serialize(value), expected);
                        var copy = LuminPackSerializer.Deserialize<Packed>(expected);
                        if (!value.Counts.AsSpan().SequenceEqual(copy.Counts) || !value.Deltas.AsSpan().SequenceEqual(copy.Deltas) ||
                            !value.Ids.ToArray().AsSpan().SequenceEqual(copy.Ids.ToArray()))
                            throw new Exception("packed integer widening");
                        byte[] storage = new byte[32 * count + 32];
                        foreach (int size in new[] { expected.Length - 1, expected.Length, storage.Length - 2 })
                        {
                            storage.AsSpan().Fill(0x55);
                            Span<byte> window = storage.AsSpan(1, size);
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            try
                            {
                                LuminPackSerializer.Serialize(ref writer, in value);
                                if (size < expected.Length || writer.Position != expected.Length)
                                    throw new Exception("packed integer cursor");
                                Same(window.Slice(0, writer.Position), expected);
                            }
                            catch (Exception e) when (size < expected.Length && e.GetType().Name == "LuminPackException") { }
                            if (storage[0] != 0x55 || storage.AsSpan(Math.Min(size, expected.Length) + 1).ContainsAnyExcept((byte)0x55))
                                throw new Exception("packed integer write outside the record");
                        }
                        if (count == 65 && Allocated(() =>
                        {
                            Span<byte> window = storage;
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            LuminPackSerializer.Serialize(ref writer, in value);
                            LuminPackSerializer.Deserialize(expected, ref copy);
                        }) != 0) throw new Exception("packed integer reuse allocated");
                    }

                    Span<byte> overlap = new byte[192];
                    var output = new LuminPack.Core.LuminPackWriter(ref overlap);
                    var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(overlap.Slice(0, 64));
                    foreach (int sample in new[] { 0, 128, -1 })
                    {
                        words.Fill(sample);
                        if (output.TryWriteProtobufPacked32<int>(words, false) || output.Position != 0 || words.ContainsAnyExcept(sample))
                            throw new Exception("overlapping packed storage was modified");
                    }

                    // The average is two bytes per element, but a run after the first vector overflows.
                    var bad = new byte[54];
                    bad[0] = 10;
                    bad[1] = 52;
                    for (int i = 2; i < 34; i += 2) bad[i] = 128;
                    bad.AsSpan(34, 10).Fill(0xff);
                    var previous = new Packed { Counts = new uint[26] };
                    var counts = previous.Counts;
                    try { LuminPackSerializer.Deserialize(bad, ref previous); }
                    catch (InvalidDataException) { if (previous.Counts == counts) return; }
                    throw new Exception("malformed mixed-width run retained or published");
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
                    // Exercise empty, full and partial vector runs around the few wider values.
                    var sparse = new Packed { Counts = new uint[128], Deltas = new int[128] };
                    foreach (int index in new[] { 0, 1, 17, 50, 115, 127 })
                    {
                        sparse.Counts[index] = (uint)(128 + index);
                        sparse.Deltas[index] = -200 - index;
                    }
                    var expanded = LuminPackSerializer.Deserialize<Packed>(LuminPackSerializer.Serialize(sparse));
                    if (!expanded.Counts.AsSpan().SequenceEqual(sparse.Counts) ||
                        !expanded.Deltas.AsSpan().SequenceEqual(sparse.Deltas))
                        throw new Exception("packed runs separated by wider values");
                    foreach (string invalid in new[] { "2203000000", "2A0700000000000000", "0A10" + new string('0', 30) + "80",
                        "1A10FFFFFFFFFFFFFFFFFF02000000000000", "0A8101" + new string('0', 258),
                        "0A7200FFFFFFFFFFFFFFFFFF02" + new string('0', 206),
                        "128001" + new string('0', 256) + "1000", "228404" + new string('0', 1032) })
                    {
                        try { LuminPackSerializer.Deserialize<Packed>(Convert.FromHexString(invalid)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("invalid packed segment " + invalid);
                    }
                }

                private static void CheckFixedRuns()
                {
                    Same(LuminPackSerializer.Serialize(new FixedRuns()), Array.Empty<byte>());
                    for (int n = 0; n <= 33; n++)
                    {
                        var value = new FixedRuns
                        {
                            Scalar = -0f, Present = 0d, Values = new float[n], Times = new(), Weights = new double[n],
                            Ids = new(), Tail = new[] { -0f, 0f }, Wide = new[] { -0d, 0d }, Last = new[] { 0f, -0f }
                        };
                        // Independent little-endian records for all five key widths, including NaN payloads.
                        using var bytes = new MemoryStream();
                        using var wire = new BinaryWriter(bytes);
                        wire.Write(Convert.FromHexString("0D00000080110000000000000000"));
                        var ends = new List<int> { 5, 14 };
                        for (int i = 0; i < n; i++)
                        {
                            int bits = 0x7fc01234 + i;
                            value.Values[i] = BitConverter.Int32BitsToSingle(bits);
                            wire.Write((byte)0x1d);
                            wire.Write(bits);
                        }
                        ends.Add((int)bytes.Length);
                        for (int i = 0; i < n; i++)
                        {
                            value.Times.Add(long.MinValue + i);
                            wire.Write((byte)0x79);
                            wire.Write(value.Times[i]);
                        }
                        ends.Add((int)bytes.Length);
                        for (int i = 0; i < n; i++)
                        {
                            value.Weights[i] = i * -1.125;
                            wire.Write((ushort)0x0181);
                            wire.Write(value.Weights[i]);
                        }
                        ends.Add((int)bytes.Length);
                        for (int i = 0; i < n; i++)
                        {
                            value.Ids.Add(0xfedcba98u - (uint)i);
                            wire.Write((ushort)0x7ffd);
                            wire.Write(value.Ids[i]);
                        }
                        ends.Add((int)bytes.Length);
                        wire.Write(Convert.FromHexString("8580010000008085800100000000"));
                        ends.Add((int)bytes.Length);
                        wire.Write(Convert.FromHexString("818080010000000000000080818080010000000000000000"));
                        ends.Add((int)bytes.Length);
                        wire.Write(Convert.FromHexString("FDFFFFFF0F00000000FDFFFFFF0F00000080"));
                        ends.Add((int)bytes.Length);
                        var expected = bytes.ToArray();
                        Same(LuminPackSerializer.Serialize(value), expected);
                        var copy = LuminPackSerializer.Deserialize<FixedRuns>(expected);
                        Same(LuminPackSerializer.Serialize(copy), expected);
                        if (n == 17)
                        {
                            var values = copy.Values;
                            var times = copy.Times;
                            if (Allocated(() => LuminPackSerializer.Deserialize(expected, ref copy)) != 0 ||
                                copy.Values != values || copy.Times != times)
                                throw new Exception("matching expanded fixed fields allocated");
                            value.Values[16] = BitConverter.Int32BitsToSingle(0x7fc01987);
                            value.Times[12]++;
                            value.Tail[0] = 0f;
                            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(value), ref copy);
                            if (copy.Values == values || copy.Times == times || times[12] != long.MinValue + 12 ||
                                BitConverter.SingleToInt32Bits(copy.Values[16]) != 0x7fc01987 ||
                                copy.Times[12] != value.Times[12] || BitConverter.SingleToInt32Bits(copy.Tail[0]) != 0)
                                throw new Exception("expanded values lost NaN payload, signed zero or old storage");
                            value.Values[16] = values[16];
                            value.Times[12]--;
                            value.Tail[0] = -0f;
                        }
                        var storage = new byte[expected.Length + 2];
                        foreach (int end in ends)
                        {
                            storage.AsSpan().Fill(0x55);
                            Span<byte> window = storage.AsSpan(1, end - 1);
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            try
                            {
                                LuminPackSerializer.Serialize(ref writer, in value);
                                throw new Exception("accepted short fixed-width window");
                            }
                            catch (Exception ex) when (ex.GetType().Name == "LuminPackException") { }
                            if (storage[0] != 0x55 || storage.AsSpan(end).ContainsAnyExcept((byte)0x55))
                                throw new Exception("fixed-width write outside the window");
                        }
                        if (Allocated(() =>
                        {
                            Span<byte> window = storage.AsSpan(1, expected.Length);
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            LuminPackSerializer.Serialize(ref writer, in value);
                            if (writer.Position != expected.Length) throw new Exception("fixed-width cursor");
                        }) != 0) throw new Exception("fixed-width writes allocated");
                        if (storage[0] != 0x55 || storage[^1] != 0x55) throw new Exception("exact fixed-width window");
                        Same(storage.AsSpan(1, expected.Length), expected);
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

                private static void CheckWindows()
                {
                    foreach (string text in new[] { "abc", "abcd", "abcé", new string('x', 32), new string('x', 33),
                        new string('x', 127), new string('x', 128), new string('\u5B57', 42) + "a",
                        new string('\u5B57', 43), new string('\u5B57', 5461), new string('\u5B57', 5461) + "a", new string('x', 16384),
                        new string('é', 128), "a\uD800b", "\uDC00", new string('x', 63) + "\uD800🚀", new string('\uD800', 8192),
                        "A📦-text-\u5B57-emoji" + new string('b', 103), "A📦" + new string('\u5B57', 103),
                        "text\uD800with more letters" + new string('a', 53) })
                    {
                        // Use an independent replacement encoder for both valid and malformed UTF-16.
                        byte[] encoded = System.Text.Encoding.UTF8.GetBytes(text);
                        var wire = new List<byte> { 18 };
                        int length = encoded.Length;
                        while (length >= 128)
                        {
                            wire.Add((byte)((length & 127) | 128));
                            length >>= 7;
                        }
                        wire.Add((byte)length);
                        wire.AddRange(encoded);
                        var value = new Child { Name = text };
                        var expected = wire.ToArray();
                        Same(LuminPackSerializer.Serialize(value), expected);
                        var copy = LuminPackSerializer.Deserialize<Child>(expected);
                        if (copy.Name != System.Text.Encoding.UTF8.GetString(encoded))
                            throw new Exception("UTF-8 replacement or prefix expansion");
                        for (int cut = 0; cut <= 1; cut++)
                        {
                            var storage = new byte[expected.Length + 2];
                            int size = expected.Length - cut;
                            storage[0] = storage[size + 1] = 0x55;
                            Span<byte> window = storage.AsSpan(1, size);
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            bool rejected = false;
                            try { LuminPackSerializer.Serialize(ref writer, in value); }
                            catch (Exception ex) when (cut != 0 && ex.GetType().Name == "LuminPackException") { rejected = true; }
                            if (rejected != (cut != 0) || storage[0] != 0x55 || storage[size + 1] != 0x55)
                                throw new Exception("UTF-8 window bounds");
                            if (!rejected)
                            {
                                if (writer.Position != size) throw new Exception("UTF-8 cursor");
                                Same(window, expected);
                            }
                        }
                    }
                    foreach (int size in new[] { 0, 1, 8, 15, 31, 32, 64, 127, 128, 512 })
                    {
                        var storage = new byte[size + 8];
                        for (int i = 0; i < storage.Length; i++) storage[i] = (byte)i;
                        Span<byte> window = storage.AsSpan(1);
                        byte[] expected = window.Slice(0, size).ToArray();
                        var writer = new LuminPack.Core.LuminPackWriter(ref window);
                        writer.WriteProtobufBytes(window.Slice(0, size));
                        var reader = new LuminPack.Core.LuminPackProtobufReader(window.Slice(0, writer.Position), size, 0, 1);
                        Same(reader.ReadBytes(), expected);
                        if (!reader.End) throw new Exception("overlapping bytes field");
                        expected.CopyTo(window);
                        writer = new LuminPack.Core.LuminPackWriter(ref window);
                        writer.WriteProtobufBytes(10, window.Slice(0, size));
                        if (window[0] != 10) throw new Exception("short bytes key");
                        reader = new LuminPack.Core.LuminPackProtobufReader(window.Slice(1, writer.Position - 1), size, 0, 1);
                        Same(reader.ReadBytes(), expected);
                        if (!reader.End) throw new Exception("overlapping tagged bytes field");
                    }
                    using var owner = new LuminBufferWriter(true);
                    var growing = new LuminPack.Core.LuminPackWriter(owner);
                    growing.EnsureAdditionalCapacity(512);
                    int count = growing.Buffer.Length * 3 / 4;
                    for (int i = 0; i < count; i++) growing.Buffer[i] = (byte)i;
                    byte[] original = growing.Buffer.Slice(0, count).ToArray();
                    growing.Advance(count);
                    growing.WriteProtobufBytes(growing.Buffer.Slice(0, count));
                    var moved = new LuminPack.Core.LuminPackProtobufReader(
                        growing.Buffer.Slice(count, growing.Position - count), count, 0, 1);
                    Same(moved.ReadBytes(), original);
                    if (!moved.End) throw new Exception("relocated bytes field");
                }

                private static void CheckSegments()
                {
                    var mixed = Convert.FromHexString("0A0301960112030002011A0300800108032201612A016130010A000A0104" +
                        "2201622A0010002A016232020001");
                    var result = LuminPackSerializer.Deserialize<Segments>(mixed);
                    if (!result.Numbers.AsSpan().SequenceEqual(new long[] { 1, 150, 3, 4 }) ||
                        !result.Bits.AsSpan().SequenceEqual(new[] { false, true, true, false }) ||
                        result.Flags.Count != 2 || result.Flags[0] || !result.Flags[1] ||
                        result.Names.Count != 2 || result.Names[1] != "b" ||
                        !result.Labels.AsSpan().SequenceEqual(new[] { "a", "", "b" }) ||
                        !result.Modes.AsSpan().SequenceEqual(new[] { Mode.Active, Mode.Zero, Mode.Active }))
                        throw new Exception("expanded, packed and interleaved fields");
                    Same(LuminPackSerializer.Serialize(result), Convert.FromHexString(
                        "0A0501960103041204000101001A0200012201612201622A01612A002A01623203010001"));
                    foreach (string hex in new[] { "0A050101010101", "08010A000A0401010101", "100110011203010101",
                        "12050001000001", "1A050001000001", "2A0022002A002A0022002A002A00", "320180", "0A01010A0180",
                        "2A", "2A002A", "2A002A81", "2A002A0201", "2A002A002A002A002A00" })
                    {
                        try { LuminPackSerializer.Deserialize<Segments>(Convert.FromHexString(hex)); }
                        catch (InvalidDataException) { continue; }
                        throw new Exception("accepted invalid repeated field " + hex);
                    }
                    const string map = "2A04080110012A04080210022A0408011003";
                    var limited = LuminPackSerializer.Deserialize<Limited>(Convert.FromHexString(map));
                    if (limited.Map.Count != 2 || limited.Map[1] != 3) throw new Exception("duplicate map key at limit");
                    try { LuminPackSerializer.Deserialize<Limited>(Convert.FromHexString(map + "2A020803")); }
                    catch (InvalidDataException) { return; }
                    throw new Exception("map limit");
                }

                private static void CheckMaps()
                {
                    var unique = Convert.FromHexString("4A050A016110014A050A016210024A050A016310034A050A01641004");
                    var repeated = Convert.FromHexString("4A050A016110014A050A016110024A050A016310034A050A01611004");
                    var map = LuminPackSerializer.Deserialize<Message>(repeated).Scores;
                    if (map.Count != 2 || map["a"] != 4 || map["c"] != 3)
                        throw new Exception("map replay overwrote a later key");
                    if (Allocated(() => GC.KeepAlive(LuminPackSerializer.Deserialize<Message>(repeated))) !=
                        Allocated(() => GC.KeepAlive(LuminPackSerializer.Deserialize<Message>(unique))))
                        throw new Exception("duplicate map entries rebuilt a second dictionary");
                    var defaults = LuminPackSerializer.Deserialize<Message>(Convert.FromHexString("4A004A02100508014A030A0161"));
                    if (defaults.Id != 1 || defaults.Scores.Count != 2 || defaults.Scores[""] != 5 || defaults.Scores["a"] != 0)
                        throw new Exception("omitted or interleaved map fields");

                    // Build a chain long enough to make the native bucket builder decline.
                    var source = new IntegerMap { Entries = new() };
                    int stride = source.Entries.EnsureCapacity(128);
                    for (int i = 0; i < 128; i++) source.Entries.Add(i * stride, i);
                    var copy = LuminPackSerializer.Deserialize<IntegerMap>(LuminPackSerializer.Serialize(source));
                    if (copy.Entries.Count != 128) throw new Exception("collision fallback count");
                    for (int i = 0; i < 128; i++)
                        if (copy.Entries[i * stride] != i) throw new Exception("collision fallback value");
                }

                private static void CheckAllocations()
                {
                    var value = new Message
                    {
                        Id = -1, Text = "a\uD800b", Data = new byte[145], Note = new string('\u5B57', 63),
                        Child = new Child { Name = "🔋" }, Children = new[] { new Child { Name = "item" },
                            new Child { Name = new string('a', 512) }, new Child { Name = "A📦-text-emoji" + new string('b', 64) } },
                        Expanded = new[] { 1, 128, -1, int.MinValue }, Scores = new() { ["x"] = 1, ["y"] = -1, ["z"] = 2 }
                    };
                    for (int i = 0; i < 65; i++) value.Values.Add((uint)i);
                    using var buffer = new LuminBufferWriter(true);
                    using var stream = new MemoryStream();
                    var output = new ArrayBufferWriter<byte>();
                    IBufferWriter<byte> sink = output;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        if (pass == 1)
                        {
                            value.Scores.Remove("y");
                            value.Values.Add(uint.MaxValue);
                            value.Text = new string('\uD800', 128);
                        }
                        byte[] expected = LuminPackSerializer.Serialize(value);
                        var storage = new byte[expected.Length];
                        long allocation = Allocated(() => GC.KeepAlive(AllocateResult(expected.Length)));
                        long returned = Allocated(() => GC.KeepAlive(LuminPackSerializer.Serialize(value)));
                        if (allocation <= 0 || returned != allocation)
                            throw new Exception("additional byte[] serialization allocation " + (returned - allocation));
                        long reused = Allocated(() =>
                        {
                            buffer.ResetWrittenCount();
                            LuminPackSerializer.Serialize(value, buffer);
                            output.ResetWrittenCount();
                            LuminPackSerializer.Serialize(value, sink);
                            Span<byte> window = storage;
                            var writer = new LuminPack.Core.LuminPackWriter(ref window);
                            LuminPackSerializer.Serialize(ref writer, in value);
                            buffer.Reset();
                            LuminPackSerializer.Serialize<Message, LuminPackUtf16LengthOptions>(value, buffer);
                            stream.Position = 0;
                            LuminPackSerializer.SerializeAsync(stream, value).GetAwaiter().GetResult();
                        });
                        if (reused != 0) throw new Exception("reused Protobuf writes allocated " + reused);
                        Same(buffer.GetSpan(), expected);
                        Same(output.WrittenSpan, expected);
                        Same(storage, expected);
                        Same(stream.GetBuffer().AsSpan(0, (int)stream.Position), expected);
                        var map = LuminPackSerializer.Deserialize<Message>(expected).Scores;
                        if (map.Count != value.Scores.Count || map["z"] != 2 || map.ContainsKey("y") != (pass == 0))
                            throw new Exception("dense or sparse dictionary traversal");
                    }

                    var bytes = LuminPackSerializer.Serialize(new Message { Text = "shared \u5B57\u7B26\u4E32", Data = new byte[] { 1, 2 } });
                    var current = LuminPackSerializer.Deserialize<Message>(bytes);
                    var previous = current.Text;
                    var data = current.Data;
                    if (Allocated(() => LuminPackSerializer.Deserialize(bytes, ref current)) != 0 ||
                        !ReferenceEquals(previous, current.Text) || !ReferenceEquals(data, current.Data))
                        throw new Exception("unchanged string, bytes and empty containers were rebuilt");
                    var changed = Convert.FromHexString("12017832020304");
                    LuminPackSerializer.Deserialize(changed, ref current);
                    if (current.Text != "x" || current.Data[1] != 4 || data[1] != 2)
                        throw new Exception("replacement changed previously published storage");
                }

                private static Entity NewEntity(int id) => new()
                {
                    Id = id, Values = new() { 42, -1 }, Detail = new Child { Count = 4, Name = "é" },
                    Labels = new() { [""] = "", ["k"] = "v" }, Names = new() { "a", "🦊" },
                    Data = new[] { new byte[] { 4, 5 }, Array.Empty<byte>() }, Ratio = -0f,
                    Records = new[] { new Detail { Key = "s", Content = new byte[] { 2 }, Value = 12 } },
                    Tags = new[] { "alpha", "beta" }
                };

                private static void CheckMessageReuse()
                {
                    var source = new Snapshot
                    {
                        Tick = 1, Single = NewEntity(1), Items = new() { NewEntity(2), NewEntity(3), NewEntity(4) },
                        Array = new[] { NewEntity(5), NewEntity(6) },
                        Weights = new() { [0] = -0d, [2] = BitConverter.Int64BitsToDouble(0x7FF8000000000002) },
                        Owners = new() { ["a"] = new Child { Count = 2, Name = "A" } }
                    };
                    byte[] first = LuminPackSerializer.Serialize(source);
                    var current = LuminPackSerializer.Deserialize<Snapshot>(first);
                    var old = current.Single;
                    var list = current.Items;
                    var array = current.Array;
                    var weights = current.Weights;
                    var owners = current.Owners;
                    source.Tick++;
                    byte[] second = LuminPackSerializer.Serialize(source);
                    if (Allocated(() =>
                    {
                        LuminPackSerializer.Deserialize(first, ref current);
                        LuminPackSerializer.Deserialize(second, ref current);
                    }) != 0 || current.Tick != 2 || current.Single != old || current.Items != list || current.Array != array ||
                        current.Weights != weights || current.Owners != owners)
                        throw new Exception("matching message, map or repeated field allocated");

                    // A tag with no length must not be mistaken for an empty run, even with a nonempty previous value.
                    foreach (string hex in new[] { "1A", "22", "1A80", "220100", "12032A01FF", "1203088180" })
                    {
                        var truncated = Convert.FromHexString(hex);
                        try { LuminPackSerializer.Deserialize(truncated, ref current); }
                        catch (InvalidDataException) { Same(LuminPackSerializer.Serialize(current), second); continue; }
                        throw new Exception("retained a malformed field " + hex);
                    }

                    source.Single.Id++;
                    source.Items[1].Id++;
                    source.Array[1].Ratio = 0f;
                    source.Weights[0] = 0d;
                    source.Weights[2] = BitConverter.Int64BitsToDouble(0x7FF8000000000003);
                    byte[] changed = LuminPackSerializer.Serialize(source);
                    LuminPackSerializer.Deserialize(changed, ref current);
                    Same(LuminPackSerializer.Serialize(current), changed);
                    if (old.Id != 1 || current.Single == old || current.Single.Data != old.Data ||
                        current.Single.Names != old.Names || current.Single.Records != old.Records ||
                        list[1].Id != 3 || current.Items == list || current.Items[1] == list[1] ||
                        current.Items[0] != list[0] || current.Items[2] != list[2] || current.Items[1].Detail != list[1].Detail ||
                        current.Array == array || current.Array[0] != array[0] || current.Array[1] == array[1] ||
                        BitConverter.SingleToInt32Bits(array[1].Ratio.Value) != int.MinValue || current.Weights == weights ||
                        BitConverter.DoubleToInt64Bits(weights[0]) != long.MinValue ||
                        BitConverter.DoubleToInt64Bits(weights[2]) != 0x7FF8000000000002)
                        throw new Exception("changed messages, prior aliases or floating-point bits");

                    CheckRetainedMerges(current, changed);
                }

                private static void CheckRetainedMerges(Snapshot current, byte[] first)
                {
                    var single = current.Single;
                    var items = current.Items;
                    var oldArray = current.Array;
                    var weights = current.Weights;
                    var extra = new Snapshot
                    {
                        Single = new Entity
                        {
                            Values = new() { 9 }, Labels = new() { ["k"] = "last" }, Names = new() { "more" },
                            Detail = new Child { Count = 9 }, Data = new[] { new byte[] { 1 } }
                        },
                        Items = new() { new Entity { Id = 7 } }, Array = new[] { new Entity { Id = 8 } },
                        Weights = new() { [0] = 12 }
                    };
                    var wire = new List<byte>(first);
                    wire.AddRange(LuminPackSerializer.Serialize(extra));
                    wire.Add(0);
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(wire.ToArray(), ref current); }
                    catch (InvalidDataException) { rejected = true; }
                    if (!rejected || single != current.Single || items != current.Items || oldArray != current.Array || weights != current.Weights)
                        throw new Exception("partial merge publication");
                    Same(LuminPackSerializer.Serialize(current), first);
                    wire.RemoveAt(wire.Count - 1);
                    LuminPackSerializer.Deserialize(wire.ToArray(), ref current);
                    if (current.Single.Values.Count != 3 || current.Single.Values[2] != 9 || current.Single.Detail.Name != "é" ||
                        current.Single.Detail.Count != 9 || current.Single.Names.Count != 3 || current.Single.Labels["k"] != "last" ||
                        current.Single.Data.Length != 3 || current.Items.Count != 4 || current.Array.Length != 3 || current.Weights[0] != 12 ||
                        single.Values.Count != 2 || single.Names.Count != 2 || single.Detail.Count != 4 || single.Labels["k"] != "v" ||
                        single.Data.Length != 2 || items.Count != 3 || oldArray.Length != 2 || weights[0] != 0)
                        throw new Exception("merged into previously published storage");
                }

                private static void CheckRetentionGuards()
                {
                    var hooks = Convert.FromHexString("0A02080112020802");
                    var observed = LuminPackSerializer.Deserialize<Observers>(hooks);
                    Observed.Calls = Constructed.Calls = 0;
                    LuminPackSerializer.Deserialize(hooks, ref observed);
                    if (Observed.Calls != 1 || Constructed.Calls != 1)
                        throw new Exception("retention skipped callback or initializer");

                    var limited = new Restricted { Map = new() { [1] = 0, [2] = 0, [3] = 0 } };
                    LuminPackSerializer.Deserialize(Convert.FromHexString("1202080112020802120408021009"), ref limited);
                    if (limited.Map.Count != 2 || limited.Map[2] != 9)
                        throw new Exception("duplicate key rejected at limit");
                    var previous = limited.Map;
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(Convert.FromHexString("1202080112040802100912020803"), ref limited); }
                    catch (InvalidDataException) { rejected = true; }
                    if (!rejected || limited.Map != previous || previous.Count != 2)
                        throw new Exception("map limit or publication");

                    foreach (var items in new List<Entity>[]
                    {
                        new() { new Entity(), new Entity(), new Entity() },
                        new() { new Entity { Names = new() { "abc" } } },
                        new() { new Entity { Detail = new Child { Count = 2 } } },
                    })
                    {
                        for (int i = 0; i < items.Count; i++)
                            items[i] = LuminPackSerializer.Deserialize<Entity>(LuminPackSerializer.Serialize(items[i]));
                        var unrestricted = new Restricted { Items = items };
                        var bytes = LuminPackSerializer.Serialize(unrestricted);
                        try { LuminPackSerializer.Deserialize(bytes, ref unrestricted); }
                        catch (InvalidDataException) { if (items == unrestricted.Items) continue; }
                        throw new Exception("matching field bypassed a limit");
                    }
                }

                private static void CheckValueReuse()
                {
                    var source = new Record
                    {
                        Detail = new Detail { Key = "\u96ea", Content = new byte[] { 2 }, Value = 99 },
                        Optional = new Detail { Key = "label", Content = new byte[] { 3 }, Value = 122 }
                    };
                    byte[] wire = LuminPackSerializer.Serialize(source);
                    var record = LuminPackSerializer.Deserialize<Record>(wire);
                    var detail = record.Detail;
                    var optional = record.Optional.Value;
                    if (Allocated(() => LuminPackSerializer.Deserialize(wire, ref record)) != 0 ||
                        !ReferenceEquals(record.Detail.Key, detail.Key) || record.Detail.Content != detail.Content ||
                        !ReferenceEquals(record.Optional.Value.Key, optional.Key) || record.Optional.Value.Content != optional.Content)
                        throw new Exception("managed value fields were rebuilt");
                    var segments = new List<byte>(wire);
                    segments.AddRange(Convert.FromHexString("0A02780512027806"));
                    LuminPackSerializer.Deserialize(segments.ToArray(), ref record);
                    if (record.Detail.Value != 5 || record.Optional.Value.Value != 6 ||
                        record.Detail.Content != detail.Content || record.Optional.Value.Content != optional.Content)
                        throw new Exception("managed value merge lost a previous fragment");
                    LuminPackSerializer.Deserialize(Convert.FromHexString("0A001200"), ref record);
                    if (record.Detail.Key != "" || record.Detail.Content.Length != 0 || record.Detail.Value != 0 ||
                        record.Optional.Value.Content.Length != 0 || record.Optional.Value.Value != 0)
                        throw new Exception("managed value retained missing fields");

                    var message = new Message { Expanded = new[] { 0, -1, 128, int.MinValue } };
                    byte[] expanded = LuminPackSerializer.Serialize(message);
                    var current = LuminPackSerializer.Deserialize<Message>(expanded);
                    var numbers = current.Expanded;
                    if (Allocated(() => LuminPackSerializer.Deserialize(expanded, ref current)) != 0 || current.Expanded != numbers)
                        throw new Exception("matching expanded integers allocated");
                    var joined = new List<byte>(expanded);
                    joined.AddRange(Convert.FromHexString("08035A010958"));
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(joined.ToArray(), ref current); }
                    catch (InvalidDataException) { rejected = true; }
                    if (!rejected || current.Expanded != numbers || current.Id != 0)
                        throw new Exception("malformed expanded integer updated published storage");
                    joined.Add(10);
                    LuminPackSerializer.Deserialize(joined.ToArray(), ref current);
                    if (current.Id != 3 || numbers.Length != 4 || current.Expanded.Length != 6 ||
                        current.Expanded[4] != 9 || current.Expanded[5] != 10)
                        throw new Exception("mixed expanded and packed segments after retention");
                }

                private static void CheckPackedReuse()
                {
                    var value = new Packed
                    {
                        Counts = new uint[65], Deltas = new int[65], Ids = new(),
                        Points = new() { -0f, BitConverter.Int32BitsToSingle(0x7FC00002) }, Times = new() { long.MinValue }
                    };
                    for (int i = 0; i < 65; i++)
                    {
                        value.Counts[i] = (uint)i;
                        value.Deltas[i] = i - 32;
                        value.Ids.Add(-1 - i);
                    }
                    byte[] wire = LuminPackSerializer.Serialize(value);
                    var current = LuminPackSerializer.Deserialize<Packed>(wire);
                    var counts = current.Counts;
                    var ids = current.Ids;
                    var points = current.Points;
                    if (Allocated(() => LuminPackSerializer.Deserialize(wire, ref current)) != 0 ||
                        current.Counts != counts || current.Ids != ids || current.Points != points)
                        throw new Exception("matching packed storage allocated");
                    var joined = new List<byte>(wire);
                    joined.AddRange(Convert.FromHexString("182A1A011700"));
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(joined.ToArray(), ref current); }
                    catch (InvalidDataException) { rejected = true; }
                    if (!rejected || current.Ids != ids || ids.Count != 65)
                        throw new Exception("malformed fragment changed published storage");
                    joined.RemoveAt(joined.Count - 1);
                    joined.AddRange(Convert.FromHexString("080B0A010C"));
                    LuminPackSerializer.Deserialize(joined.ToArray(), ref current);
                    if (ids.Count != 65 || current.Ids.Count != 67 || current.Ids[65] != 42 || current.Ids[66] != 23 ||
                        current.Counts.Length != 67 || current.Counts[66] != 12 || current.Counts == counts)
                        throw new Exception("appending to retained segments");
                    value.Points[0] = 0f;
                    value.Points[1] = BitConverter.Int32BitsToSingle(0x7FC00003);
                    value.Deltas[63]++;
                    value.Counts[64]++;
                    LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(value), ref current);
                    if (current.Points == points || BitConverter.SingleToInt32Bits(current.Points[0]) != 0 ||
                        BitConverter.SingleToInt32Bits(current.Points[1]) != 0x7FC00003 ||
                        current.Deltas[63] != value.Deltas[63] || current.Counts[64] != value.Counts[64])
                        throw new Exception("packed SIMD mismatch, signed zero or NaN payload");
                }

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                private static byte[] AllocateResult(int length) => new byte[length];

                private static void CheckProto3()
                {
                    foreach (string vector in new[]
                    {
                        "08003800", "10004500000000", "1A004500000080", "2200", "2A00", "3200", "10FFFFFFFFFFFFFFFFFF01",
                        "F9FFFFFF0F0000000000000000", "10B960", "0800F9FFFFFF0F0000000000000080",
                    })
                    {
                        byte[] bytes = Convert.FromHexString(vector);
                        Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Choice>(bytes)), bytes);
                    }
                    var input = LuminPackSerializer.Deserialize<Choice>(new byte[] { 8, 0, 24, 9, 26, 0, 56, 0 });
                    if (input.Count != null || input.Text != "" || input.Enabled != false || input.Extra.Length != 2)
                        throw new Exception("default oneof case or wrong wire type");
                    Same(input.Extra.Bytes, [24, 9]);
                    var conflict = new Choice { Count = 0, State = Mode.Active };
                    try
                    {
                        LuminPackSerializer.Serialize(conflict);
                        throw new Exception("conflicting oneof fields accepted");
                    }
                    catch (ArgumentException) { }
                    byte[] merged = [42, 2, 8, 3, 42, 3, 18, 1, 65];
                    var choice = LuminPackSerializer.Deserialize<Choice>(merged);
                    if (choice.Nested is not { Count: 3, Name: "A" }) throw new Exception("mixed oneof merge");
                    byte[] switched = [42, 2, 8, 3, 8, 0, 42, 3, 18, 1, 65];
                    LuminPackSerializer.Deserialize(switched, ref choice);
                    if (choice.Nested is not { Count: 0, Name: "A" } || choice.Count != null)
                        throw new Exception("mixed oneof switch");
                    byte[] segments = [10, 4, 42, 2, 8, 3, 10, 5, 42, 3, 18, 1, 65];
                    if (LuminPackSerializer.Deserialize<Relay>(segments).Message.Nested is not { Count: 3, Name: "A" })
                        throw new Exception("oneof merge across message segments");
                    var reset = LuminPackSerializer.Deserialize<Choice>(new byte[] { 50, 3, 10, 1, 65, 34, 0, 50, 0 });
                    if (reset.Value?.Key != "" || reset.Data != null) throw new Exception("nullable struct oneof reset");

                    var maps = new KeyEncodings
                    {
                        Signed = new() { [-2] = -3 },
                        Fixed = new() { [0x12345678] = -1 },
                        Wide = new() { [-1] = 42 },
                    };
                    byte[] keys = Convert.FromHexString("0A0B080311FDFFFFFFFFFFFFFF12070D7856341210011A0E09FFFFFFFFFFFFFFFF152A000000");
                    Same(LuminPackSerializer.Serialize(maps), keys);
                    var parsed = LuminPackSerializer.Deserialize<KeyEncodings>(keys);
                    var previous = parsed.Signed;
                    LuminPackSerializer.Deserialize(keys, ref parsed);
                    if (parsed.Signed != previous || parsed.Signed[-2] != -3 || parsed.Fixed[0x12345678] != -1 || parsed.Wide[-1] != 42)
                        throw new Exception("map key and value encodings");
                    CheckUnknownFields();
                }

                private static void CheckUnknownFields()
                {
                    // Nonminimal key and varint, fixed64, bytes, a group containing another group and fixed32.
                    byte[] unknown = Convert.FromHexString("A086008100A1060102030405060708A206026162A3060B10010CA406A50601020304");
                    byte[] bytes = [.. unknown.AsSpan(0, 5), 8, 42, .. unknown.AsSpan(5)];
                    var choice = LuminPackSerializer.Deserialize<Choice>(bytes);
                    Array.Clear(bytes);
                    Same(choice.Extra.Bytes, unknown);
                    choice.Count = 43;
                    byte[] expected = [8, 43, .. unknown];
                    Same(LuminPackSerializer.Serialize(choice), expected);
                    string json = LuminPackSerializer.SerializeJson(choice);
                    if (json.Contains("Extra") || LuminPackSerializer.DeserializeJson<Choice>(json).Extra.Length != 0)
                        throw new Exception("unknown wire storage leaked into JSON");
                    var saved = choice.Extra;
                    LuminPackSerializer.Deserialize(new byte[] { 8, 1, 80, 2 }, ref choice);
                    Same(saved.Bytes, unknown);
                    Same(choice.Extra.Bytes, [80, 2]);
                    foreach (string bad in new[] { "A00680", "A10600", "A2060401", "A306AC06", "A406", "A50600", "A606" })
                    {
                        try
                        {
                            LuminPackSerializer.Deserialize(Convert.FromHexString("08025801" + bad), ref choice);
                            throw new Exception("malformed unknown field accepted");
                        }
                        catch (InvalidDataException) { }
                        if (choice.Count != 1) throw new Exception("partial publication");
                        Same(choice.Extra.Bytes, [80, 2]);
                    }
                    LuminPackSerializer.Deserialize(Array.Empty<byte>(), ref choice);
                    if (choice.Count != null || choice.Extra.Length != 0) throw new Exception("stale unknown fields");
                    byte[] parts = [10, 4, 8, 2, 80, 1, 88, 3, 10, 2, 80, 2, 88, 4];
                    var relay = LuminPackSerializer.Deserialize<Relay>(parts);
                    Same(relay.Extra.Bytes, [88, 3, 88, 4]);
                    Same(relay.Message.Extra.Bytes, [80, 1, 80, 2]);
                    Same(LuminPackSerializer.Serialize(relay), [10, 6, 8, 2, 80, 1, 80, 2, 88, 3, 88, 4]);
                    using var output = new LuminBufferWriter(true);
                    foreach (byte[] vector in new[] { new byte[] { 8, 0 }, expected })
                    {
                        LuminPackSerializer.Deserialize(vector, ref choice);
                        if (Allocated(() =>
                        {
                            output.ResetWrittenCount();
                            LuminPackSerializer.Serialize(choice, output);
                            LuminPackSerializer.Deserialize(vector, ref choice);
                        }) != 0) throw new Exception("oneof or unknown field storage allocated on unchanged input");
                        Same(output.GetSpan(), vector);
                    }
                    choice.Extra = default;
                    Same(LuminPackSerializer.Serialize(choice), [8, 43]);
                    Same(LuminPackSerializer.Serialize(LuminPackSerializer.Deserialize<Child>(unknown)), []);

                    byte[] interleaved = [80, 1, 18, 0, 88, 2, 24, 7, 96, 3, 26, 1, 8, 104, 4, 34, 4, 8, 1, 16, 2, 112, 5];
                    var archive = LuminPackSerializer.Deserialize<Archive>(interleaved);
                    if (archive.Active is not Move || archive.Numbers is not [7, 8] || archive.Map[1] != 2)
                        throw new Exception("unknown field sizing changed known fields");
                    Same(archive.Extra.Bytes, [80, 1, 88, 2, 96, 3, 104, 4, 112, 5]);
                    Opaque opaque = default;
                    if (Allocated(() =>
                    {
                        opaque.Extra = default;
                        LuminPackSerializer.Deserialize(unknown, ref opaque);
                    }) != Allocated(() => GC.KeepAlive(AllocateResult(unknown.Length))))
                        throw new Exception("unknown fields allocated more than their final storage");
                    Same(LuminPackSerializer.Serialize(opaque), unknown);
                    var snapshot = opaque;
                    byte[] changed = [.. unknown, 80, 2];
                    LuminPackSerializer.Deserialize(changed, ref opaque);
                    Same(opaque.Extra.Bytes, changed);
                    Same(snapshot.Extra.Bytes, unknown);
                    LuminPackSerializer.Deserialize(unknown, ref opaque);
                    Same(opaque.Extra.Bytes, unknown);

                    // Empty occurrences participate in a merge. The next field belongs to the parent.
                    var sequence = new List<byte> { 10, 0 };
                    var fields = new List<byte>();
                    for (byte i = 0; i < 64; i++)
                    {
                        sequence.AddRange(new byte[] { 10, 2, 80, i, 10, 0 });
                        fields.AddRange(new byte[] { 80, i });
                    }
                    sequence.AddRange(new byte[] { 16, 42 });
                    byte[] split = sequence.ToArray();
                    UnknownSegments segments = default;
                    if (Allocated(() =>
                    {
                        segments = default;
                        LuminPackSerializer.Deserialize(split, ref segments);
                    }) != Allocated(() => GC.KeepAlive(AllocateResult(fields.Count))))
                        throw new Exception("adjacent message segments allocated intermediate unknown storage");
                    if (segments.End != 42 || !segments.Payload.HasValue) throw new Exception("child consumed a parent field");
                    Same(segments.Payload.Value.Extra.Bytes, fields.ToArray());
                    try
                    {
                        LuminPackSerializer.Deserialize(new byte[] { 10, 2, 80, 128, 10, 1, 1 }, ref segments);
                        throw new Exception("varint crossed a child message boundary");
                    }
                    catch (InvalidDataException) { }
                    Same(segments.Payload.Value.Extra.Bytes, fields.ToArray());
                    byte[] single = [10, 4, 8, 2, 80, 3];
                    LuminPackSerializer.Deserialize(single, ref relay);
                    if (Allocated(() => LuminPackSerializer.Deserialize(single, ref relay)) != 0)
                        throw new Exception("an unchanged child with unknown fields was replaced");
                    LuminPackSerializer.Deserialize(new byte[] { 10, 2, 8, 2 }, ref relay);
                    if (relay.Message.Extra.Length != 0) throw new Exception("child retained missing unknown fields");
                }

                private static void CheckOneOf()
                {
                    // ICommand discovers Halt then Move in ordinal name order. ActionBase pins Halt at 16.
                    Same(LuminPackSerializer.Serialize<ICommand>(new Halt()), [10, 0]);
                    Same(LuminPackSerializer.Serialize<ActionBase>(new Halt()), [130, 1, 0]);
                    Same(LuminPackSerializer.Serialize<ActionBase>(new Move()), [10, 0]);
                    Same(LuminPackSerializer.Serialize(new Commands()), []);
                    var input = new Commands
                    {
                        Active = new Move { X = 1, Steps = [3] }, Tick = 7, Next = new Halt(),
                        Batch = [new Move(), new Halt(), null],
                    };
                    byte[] bytes = [18, 5, 8, 1, 26, 1, 3, 24, 7, 34, 3, 130, 1, 0, 42, 2, 18, 0, 42, 2, 10, 0, 42, 0];
                    Same(LuminPackSerializer.Serialize(input), bytes);
                    var current = LuminPackSerializer.Deserialize<Commands>(bytes);
                    if (current.Active is not Move { X: 1, Steps: [3] } || current.Tick != 7 ||
                        current.Next is not Halt || current.Batch is not [Move, Halt, null])
                        throw new Exception("inline, wrapped or repeated oneof mismatch");
                    using var output = new LuminBufferWriter(true);
                    if (Allocated(() =>
                    {
                        output.ResetWrittenCount();
                        LuminPackSerializer.Serialize(input, output);
                        LuminPackSerializer.Deserialize(bytes, ref current);
                    }) != 0) throw new Exception("oneof reused storage allocated");
                    Same(output.GetSpan(), bytes);
                    foreach (int length in new[] { 0, 123, 124, 125, 126, 127, 128, 16383, 16384 })
                    {
                        string text = new string('x', length);
                        byte[] wrapped = LuminPackSerializer.Serialize(new Commands { Batch = [new Halt { Reason = text }] });
                        if (LuminPackSerializer.Deserialize<Commands>(wrapped).Batch[0] is not Halt halt || halt.Reason != text)
                            throw new Exception("combined oneof header did not expand its nested lengths");
                    }
                    var previous = (Move)current.Active;
                    byte[] duplicate = [.. bytes, 120, 1, 18, 5, 16, 2, 26, 1, 4];
                    LuminPackSerializer.Deserialize(duplicate, ref current);
                    if (current.Active is not Move { X: 1, Y: 2, Steps: [3, 4] } || previous.Y != 0 || previous.Steps.Count != 1)
                        throw new Exception("oneof duplicate did not merge privately");
                    var saved = current.Active;
                    try
                    {
                        LuminPackSerializer.Deserialize(new byte[] { 18, 2, 8, 9, 10, 1, 10 }, ref current);
                        throw new Exception("truncated oneof accepted");
                    }
                    catch (InvalidDataException) { }
                    if (current.Active != saved || saved is not Move { X: 1, Y: 2 })
                        throw new Exception("failed oneof read mutated the published case");
                    byte[] switched = [18, 2, 8, 1, 10, 0, 18, 2, 16, 2];
                    if (LuminPackSerializer.Deserialize<ICommand>(switched) is not Move { X: 0, Y: 2 } ||
                        LuminPackSerializer.Deserialize<Commands>(switched).Active is not Move { X: 0, Y: 2 } ||
                        LuminPackSerializer.Deserialize<ICommand>(new byte[] { 18, 2, 8, 1, 8, 9, 18, 2, 16, 2 }) is not Move { X: 1, Y: 2 })
                        throw new Exception("oneof switch, wrong wire type or merge");
                    LuminPackSerializer.Deserialize(Array.Empty<byte>(), ref current);
                    if (current.Active != null || current.Next != null || current.Batch.Count != 0)
                        throw new Exception("oneof retained an absent case");
                    if (LuminPackSerializer.Deserialize<LimitedChoice>(new byte[] { 18, 0 }).Current is not Move)
                        throw new Exception("inline oneof added depth");
                    try
                    {
                        LuminPackSerializer.Deserialize<LimitedChoice>(new byte[] { 26, 2, 18, 0 });
                        throw new Exception("wrapped oneof skipped the depth check");
                    }
                    catch (InvalidDataException) { }
                }

                private static long Allocated(Action action)
                {
                    for (int i = 0; i < 256; i++) action();
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 128; i++) action();
                    return GC.GetAllocatedBytesForCurrentThread() - before;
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
        Console.WriteLine("Passed Protobuf wire vectors, generated entries, allocation budgets, merge, limits and diagnostics.");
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
        const string run = """
            using LuminPack.Attribute;
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Sequence
            {
                [LuminPackOrder(1)] public int A;
                [LuminPackOrder(2)] public uint B { get; set; }
                [LuminPackOrder(3)] public string Text;
                [LuminPackOrder(4)] public float X;
                [LuminPackOrder(5)] public double Y;
            }
            public static class Api
            {
                public static byte[] Encode(Sequence input) => LuminPack.LuminPackSerializer.Serialize(input);
            }
            """;
        var two = Driver().RunGenerators(Create(run));
        static int Occurrences(GeneratorDriver driver, string code) =>
            Files(driver).Sum(file => file.Split(code, StringSplitOptions.None).Length - 1);
        if (Occurrences(two, "writer.RecordRoom()") != 2 || Occurrences(two, "writer.CommitRecords(ref cursor)") != 2 ||
            Occurrences(two, ".StoreProtobufField(ref cursor") != 2)
            throw new InvalidOperationException("Adjacent numeric fields did not share one checked window per run.");
        var single = Create(run.Replace("public int A;", "public volatile int A;"));
        var split = two.RunGenerators(single);
        if (Occurrences(split, "writer.RecordRoom()") != 1 || !Files(split).SequenceEqual(Files(Driver().RunGenerators(single))))
            throw new InvalidOperationException("A volatile member did not stop the Protobuf scalar run.");
        const string graph = declaration + """
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Envelope { [LuminPackOrder(1)] public Packet[] Items; }
            public static class Api
            {
                public static Envelope Decode(byte[] input) => LuminPack.LuminPackSerializer.Deserialize<Envelope>(input);
            }
            """;
        var plain = Driver().RunGenerators(Create(graph));
        var observed = Create(graph.Replace("int Id;", "int Id = System.Environment.TickCount;"));
        var refreshed = plain.RunGenerators(observed);
        if (!Files(plain).Any(file => file.Contains("ReadRun(")) || Files(refreshed).Any(file => file.Contains("ReadRun(")) ||
            !Files(refreshed).SequenceEqual(Files(Driver().RunGenerators(observed))))
            throw new InvalidOperationException("The parent retained a child with an observable initializer after an edit.");
        var mixed = retained.RunGenerators(Create(declaration + """
            [LuminPackable] public sealed class Mixed { public Packet Payload; }
            public static class Usage
            {
                public static byte[] Encode(Packet[] values) => LuminPack.LuminPackSerializer.Serialize(values);
            }
            """)).GetRunResult().Diagnostics;
        if (mixed.Count(d => d.Id == "LuminPack126") != 2)
            throw new InvalidOperationException("Missing message boundary diagnostics.");
        foreach (int count in new[] { 32, 33 })
        {
            string many = """
                using LuminPack.Attribute;
                [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
                public partial interface IWide { }
                public static class Api
                {
                    public static byte[] Encode(IWide value) => LuminPack.LuminPackSerializer.Serialize(value);
                    public static IWide Decode(byte[] bytes) => LuminPack.LuminPackSerializer.Deserialize<IWide>(bytes);
                }
                """ + string.Concat(Enumerable.Range(0, count).Select(i =>
                    $"[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)] public sealed partial class C{i:D2} : IWide {{ }}"));
            var generated = Driver().RunGenerators(Create(many));
            var union = Files(generated).Single(file => file.Contains("ReadCase32("));
            if (!union.Contains("switch (tag)") || union.Contains("value.GetType() == typeof(global::C31)") != (count == 32) ||
                union.Contains("global::IWide.Write_") != (count == 33))
                throw new InvalidOperationException("Protobuf dispatch did not follow the Union threshold.");
        }
        const string choices = """
            using LuminPack.Attribute;
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public interface IChoice { }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Branch : IChoice { [LuminPackOrder(1)] public int Id; }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Parent { public IChoice Choice; [LuminPackOrder(5)] public int Tick; }
            public static class Api
            {
                public static Parent Decode(byte[] input) => LuminPack.LuminPackSerializer.Deserialize<Parent>(input);
            }
            """;
        var initial = Driver().RunGenerators(Create(choices));
        var extended = Create(choices + """

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Added : IChoice { }
            """);
        var added = initial.RunGenerators(extended);
        if (Files(initial).Any(file => file.Contains("ReadCase2(")) ||
            !Files(added).Any(file => file.Contains("ReadCase2(") && file.Contains("Tick")) ||
            !Files(added).SequenceEqual(Files(Driver().RunGenerators(extended))))
            throw new InvalidOperationException("A new oneof case did not refresh its enclosing reader.");
        foreach (string invalidChoice in new[]
        {
            choices.Replace("Order(5)", "Order(1)"),
            choices.Replace("public interface", "[LuminPackUnion(0, typeof(Branch))] public interface"),
            choices.Replace("public interface", "[LuminPackUnion(19000, typeof(Branch))] public interface"),
            choices.Replace("public interface", "[LuminPackUnion(2, typeof(Branch)), LuminPackUnion(3, typeof(Branch))] public interface"),
            choices.Replace("public sealed class Branch", "public struct Branch"),
            choices.ReplaceLineEndings("\n").Replace("Protobuf)]\npublic sealed class Branch", "Default)]\npublic sealed class Branch"),
        })
            if (!Driver().RunGenerators(Create(invalidChoice)).GetRunResult().Diagnostics.Any(d => d.Id == "LuminPack126"))
                throw new InvalidOperationException("An invalid Protobuf oneof compiled: " + invalidChoice);

        const string schema = """
            using LuminPack;
            using LuminPack.Attribute;
            using System.Collections.Generic;
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Item
            {
                [LuminPackOrder(1, ProtobufOneOf = "body")] public int? A;
                [LuminPackOrder(2, ProtobufOneOf = "body")] public string B;
                [LuminPackOrder(3, ProtobufKeyEncoding = LuminPackProtobufEncoding.Fixed)] public Dictionary<int, long> Map;
                public LuminPackProtobufUnknownFields Extra;
            }
            public static class Use
            {
                public static Item Decode(byte[] input) => LuminPackSerializer.Deserialize<Item>(input);
            }
            """;
        var baseline = Driver().RunGenerators(Create(schema));
        string container = schema + """

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
            public sealed class Container { [LuminPackOrder(1)] public Item Child; }
            public static class UseContainer
            {
                public static Container Decode(byte[] input) => LuminPackSerializer.Deserialize<Container>(input);
            }
            """;
        var segments = Driver().RunGenerators(Create(container));
        var withoutStorage = Create(container.Replace("public LuminPackProtobufUnknownFields Extra;", ""));
        var singleBlock = segments.RunGenerators(withoutStorage);
        if (Occurrences(segments, "ref message, tag,") == 0 || Occurrences(singleBlock, "ref message, tag,") != 0 ||
            !Files(singleBlock).SequenceEqual(Files(Driver().RunGenerators(withoutStorage))))
            throw new InvalidOperationException("A parent reader retained an obsolete child segment call.");
        foreach (var edit in new[]
        {
            schema.Replace("Order(2, ProtobufOneOf = \"body\")", "Order(2, ProtobufOneOf = \"other\")"),
            schema.Replace("Encoding.Fixed", "Encoding.ZigZag"),
            schema.Replace("Extra;", "Other;"),
            schema.Replace("public LuminPackProtobufUnknownFields Extra;", ""),
        })
        {
            var input = Create(edit);
            var current = baseline.RunGenerators(input);
            if (Files(baseline).SequenceEqual(Files(current)) || !Files(current).SequenceEqual(Files(Driver().RunGenerators(input))))
                throw new InvalidOperationException("A Protobuf schema edit produced stale code: " + edit);
        }
        foreach (var invalidSchema in new[]
        {
            schema.Replace("int? A", "int A"),
            schema.Replace("int? A", "List<int> A"),
            schema.Replace("\"body\"", "\" \""),
            schema.Replace("Order(2,", "Order(2, ProtobufOptional = true,"),
            schema.Replace("Order(1,", "Order(1, ProtobufKeyEncoding = LuminPackProtobufEncoding.Fixed,"),
            schema.Replace("Encoding.Fixed", "Encoding.ZigZag").Replace("Dictionary<int,", "Dictionary<uint,"),
            schema.Replace("Extra;", "Extra, More;"),
            schema.Replace("public LuminPackProtobufUnknownFields", "[LuminPackOrder(4)] public LuminPackProtobufUnknownFields"),
            schema.Replace("Extra;", "Extra { get; init; }"),
        })
            if (!baseline.RunGenerators(Create(invalidSchema)).GetRunResult().Diagnostics.Any(d => d.Id == "LuminPack126"))
                throw new InvalidOperationException("An invalid Protobuf schema compiled: " + invalidSchema);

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
