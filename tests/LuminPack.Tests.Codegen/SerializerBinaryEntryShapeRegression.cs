extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks that binary entries shortcut only the storage and operation state their formatter graph permits.</summary>
internal static class SerializerBinaryEntryShapeRegression
{
    /// <summary>Compiles a Next consumer and checks the root routes and their wire behavior.</summary>
    /// <param name="references">The framework and runtime metadata.</param>
    internal static void Run(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;
            using System.Reflection;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Core;
            using LuminPack.Option;
            using LuminPack.Utility;

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Native)]
            public struct NativeCell { public long X; public int Y; }

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
            public struct PackedCell { public byte X; public long Y; }

            [LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
            public struct PackedNullableCell { public int Id; public long? Total; }

            [LuminPackable]
            public sealed class BoundedNullableCell { public ushort Id; public long? Total; public bool? Flag; }

            [LuminPackable]
            public sealed class ObservedNullableCell { public long? Total { get; set; } }

            [LuminPackable] public class TextBase { public string Name; }
            [LuminPackable] public sealed class TextLeaf : TextBase { public int Rank; public string Detail; }
            [LuminPackable] public sealed class TextSlot { public int X, Y, Z; public string Name; public bool Valid; }
            [LuminPackable] public sealed class KeywordText { public int @class, @event; public string @string; public long cursor; public string value; }
            [LuminPackable] public sealed class ScopedTextLeaf : TextBase
            {
                [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)] public string Detail;
            }
            [LuminPackable] public sealed class ScopedText
            {
                [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)] public string Detail;
                public int Rank;
            }

            [LuminPackable] public struct ManagedCell { public int Id; public string Name; public double Score; }
            [LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 3)]
            public sealed class BoundedManagedGraph { public ManagedCell? Value; }
            [LuminPackable, LuminPackOption(UntrustedData = false)]
            public struct TrustedManagedCell { public bool Flag; public string Name; }
            [LuminPackable, LuminPackOption(UntrustedData = true)]
            public sealed class CheckedManagedGraph { public TrustedManagedCell? Value; }

            [LuminPackable] public sealed class PlainGraph { public List<string> Text; public PackedCell? Cell; }
            [LuminPackable] public sealed class ReadBoundaryCell { public int Number; }
            [LuminPackable, LuminPackOption(TrackReferences = true)] public sealed class SequenceNode { public int Number; public SequenceNode Next; }
            [LuminPackable, LuminPackOption(UntrustedData = true, MaxInputBytes = 5)]
            public sealed class LimitedReadCell { public int Number; }
            [LuminPackable] public sealed class NestedRecord { public ReadBoundaryCell Child; }
            [LuminPackable] public sealed class FixedChild { public int X, Y; public bool Valid; }
            [LuminPackable] public sealed class NestedFields { public FixedChild Point; public TextSlot Label; }
            [LuminPackable] public sealed class FixedBranch { public FixedChild Point; public int Left, Right; }
            [LuminPackable] public sealed class BoundedTree { public FixedBranch Branch; public FixedChild Tail; }
            [LuminPackable] public sealed class PropertyTree { public FixedBranch Branch { get; set; } }
            [LuminPackable] public sealed class TextReadRoot { public string Text; }
            [LuminPackable] public sealed class WideReadRecord
            {
                public int A; public int B; public int C; public int D;
                public int E; public int F; public int G; public int H;
            }
            [LuminPackable] public sealed class SplitReadRecord
            {
                public int A; public int B; public int C; public string D;
                public int E; public int F; public int G; public int H;
            }
            [LuminPackable, LuminPackUnion(1, typeof(ReadCase))] public abstract partial class ReadUnion { }
            [LuminPackable] public sealed partial class ReadCase : ReadUnion { public int Number; }
            [LuminPackable] public sealed class UnionReadGraph { public ReadUnion Value; }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class VersionCell { public int Value; }
            [LuminPackable] public sealed class VersionGraph { public List<VersionCell> Cells; }
            public sealed class ObservedCulture : global::System.Globalization.CultureInfo
            {
                public int Observations;
                public ObservedCulture() : base("en-US") { }
                public override string Name { get { Observations++; return base.Name; } }
            }
            [LuminPackable] public sealed class CapturedRecord
            {
                public int Id;
                public string Name;
                public List<int> Items;
                public uint[] Values;
            }
            [LuminPackable] public abstract partial class Update { public int Id; }
            [LuminPackable] public struct Sample { public int X; public int Y; }
            [LuminPackable] public sealed partial class Batch : Update { public short Code; public List<Sample> Items; }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Custom)] public struct CustomCell
            {
                public int Value;
                public static void Serialize(ref LuminPackWriter writer, in CustomCell value) => writer.Write(value.Value);
                public static void Deserialize(ref LuminPackReader reader, ref CustomCell value)
                {
                    if (reader.Options == null) throw new Exception("Custom read lost its explicit operation state.");
                    value.Value = reader.Read<int>();
                }
            }
            [LuminPackable] public sealed class CustomGraph { public CustomCell Cell; }

            public static class Cases
            {
                public static int ReadList(ReadOnlySpan<byte> data, ref IList<int> value) => LuminPackSerializer.Deserialize(data, ref value);
                public static int ReadCollection(ReadOnlySpan<byte> data, ref ICollection<int> value) => LuminPackSerializer.Deserialize(data, ref value);
                public static int ReadOnlyList(ReadOnlySpan<byte> data, ref IReadOnlyList<int> value) => LuminPackSerializer.Deserialize(data, ref value);
                public static int ReadRecords(ReadOnlySpan<byte> data, ref List<ReadBoundaryCell> value) => LuminPackSerializer.Deserialize(data, ref value);
                public static int ReadCompact(ReadOnlySpan<byte> data, ref List<int> value) => LuminPackSerializer.Deserialize(data, ref value);

                private static void CheckCapturedRecord()
                {
                    foreach (var items in new List<Sample>[] { null, new(), new() { new Sample { X = 7, Y = -9 } },
                        Enumerable.Range(0, 5000).Select(i => new Sample { X = i, Y = -i }).ToList() })
                    {
                        Update update = new Batch { Id = 41, Code = -2, Items = items };
                        var payload = LuminPackSerializer.Serialize(update);
                        if (BitConverter.ToInt32(payload, 4) != 41 || BitConverter.ToInt16(payload, 8) != -2 ||
                            BitConverter.ToInt32(payload, 10) != (items?.Count ?? -1) ||
                            !payload.AsSpan(14).SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(items))))
                            throw new Exception("The Union prefix or trailing list changed its wire bytes.");
                        using var target = new LuminBufferWriter(true);
                        LuminPackSerializer.Serialize(update, target);
                        LuminPackSerializer.Serialize(update, target);
                        if (!target.GetSpan().Slice(0, payload.Length).SequenceEqual(payload) ||
                            !target.GetSpan().Slice(payload.Length).SequenceEqual(payload))
                            throw new Exception("The trailing list did not publish its complete append.");
                    }
                    var record = new CapturedRecord { Id = 31, Name = "wire", Items = new List<int> { 2, -7, 19 }, Values = new uint[] { 13, 17 } };
                    Span<byte> scratch = new byte[256];
                    var sequential = new LuminPackWriter(ref scratch);
                    sequential.WriteObjectHeader(4);
                    sequential.Write(record.Id);
                    sequential.Write(record.Name);
                    sequential.Write<int>(record.Items.ToArray(), record.Items.Count);
                    sequential.Write<uint>(record.Values, record.Values.Length);
                    var bytes = LuminPackSerializer.Serialize(record);
                    if (!bytes.AsSpan().SequenceEqual(sequential.GetSpan())) throw new Exception("Captured fields changed binary framing.");

                    using var buffer = new LuminBufferWriter(true);
                    ((global::System.Buffers.IBufferWriter<byte>)buffer).GetSpan(1)[0] = 0xA5;
                    buffer.Advance(1);
                    LuminPackSerializer.Serialize(record, buffer);
                    if (buffer.GetSpan()[0] != 0xA5 || !buffer.GetSpan().Slice(1).SequenceEqual(bytes))
                        throw new Exception("Captured fields changed the buffer's appended record.");

                    var retained = new List<int>(record.Items.Count);
                    var reused = new CapturedRecord { Items = retained };
                    if (LuminPackSerializer.Deserialize(bytes, ref reused) != bytes.Length || !ReferenceEquals(retained, reused.Items) ||
                        reused.Items[1] != -7 || reused.Values[1] != 17)
                        throw new Exception("Captured fields lost the normal scalar collection read or reuse contract.");
                    var json = LuminPackSerializer.SerializeJson(record);
                    var jsonCopy = LuminPackSerializer.DeserializeJson<CapturedRecord>(json);
                    if (jsonCopy.Items[2] != 19 || jsonCopy.Values[0] != 13)
                        throw new Exception("Captured fields lost their published JSON formatters.");
                }

                public static void Run()
                {
                    CheckCapturedRecord();
                    var nested = new NestedRecord { Child = new ReadBoundaryCell { Number = 143 } };
                    if (LuminPackSerializer.Deserialize<NestedRecord>(LuminPackSerializer.Serialize(nested))?.Child.Number != 143)
                        throw new Exception("Nested binary record changed its payload.");
                    using var buffer = new LuminBufferWriter(true);
                    CheckInheritedText();
                    CheckTextSlots();
                    CheckFixedSlots();
                    CheckNestedFields();
                    CheckTextRoots(buffer);
                    CheckFixedArray(buffer);
                    CheckBoundedNullableRoots(buffer);
                    CheckBoundedTrees(buffer);
                    var raw = new NativeCell { X = -321, Y = 412 };
                    var rawBytes = LuminPackSerializer.Serialize(raw);
                    LuminPackSerializer.Serialize(raw, buffer);
                    if (!buffer.GetSpan().SequenceEqual(rawBytes)) throw new Exception("Raw root bytes changed.");
                    var result = LuminPackSerializer.Deserialize<NativeCell>(rawBytes);
                    if (result.X != raw.X || result.Y != raw.Y) throw new Exception("Raw read changed fields.");
                    bool failed = false;
                    try { LuminPackSerializer.Deserialize(rawBytes.AsSpan(1), ref result); }
                    catch { failed = true; }
                    if (!failed || result.X != raw.X || result.Y != raw.Y) throw new Exception("Raw read published a truncated value.");

                    Span<byte> scratch = new byte[128];
                    var direct = new LuminPackWriter(ref scratch);
                    var rawArray = new[] { raw, raw };
                    LuminPackSerializer.Serialize(ref direct, in rawArray);
                    if (!LuminPackSerializer.Serialize(rawArray).AsSpan().SequenceEqual(direct.GetSpan()))
                        throw new Exception("Raw array allocation changed its native binary framing.");

                    NativeCell? nullable = raw;
                    foreach (var cell in new NativeCell?[] { nullable, null })
                    {
                        var nullableWriter = new LuminPackWriter(ref scratch);
                        LuminPackSerializer.Serialize(ref nullableWriter, in cell);
                        buffer.ResetWrittenCount();
                        LuminPackSerializer.Serialize(cell, buffer);
                        if (!LuminPackSerializer.Serialize(cell).AsSpan().SequenceEqual(nullableWriter.GetSpan()) ||
                            !buffer.GetSpan().SequenceEqual(nullableWriter.GetSpan()) ||
                            LuminPackSerializer.Deserialize<NativeCell?>(buffer.GetSpan())?.Y != cell?.Y)
                            throw new Exception("Native nullable write or read changed its payload or marker.");
                    }

                    buffer.ResetWrittenCount();
                    ref byte start = ref buffer.TryBeginFixedRoot(64);
                    MemoryMarshal.CreateSpan(ref start, Unsafe.SizeOf<NativeCell?>()).Fill(0xA5);
                    Unsafe.WriteUnaligned(ref start, nullable);
                    ref NativeCell? inputAlias = ref Unsafe.As<byte, NativeCell?>(ref start);
                    // The JIT can store only X and Y into the retained window. Native serialization includes
                    // its actual padding, which can differ from the padding of the original stack value.
                    byte[] expectedAlias = new byte[1 + Unsafe.SizeOf<NativeCell>()];
                    ref readonly NativeCell payload = ref Nullable.GetValueRefOrDefaultRef(in inputAlias);
                    MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in payload, 1)).CopyTo(expectedAlias.AsSpan(1));
                    LuminPackSerializer.Serialize(in inputAlias, buffer);
                    if (!buffer.GetSpan().SequenceEqual(expectedAlias))
                        throw new Exception("A native nullable root corrupted an input in its retained output window.");

                    PackedCell? packed = new PackedCell { X = 23, Y = -4096 };
                    byte[] packedBytes = LuminPackSerializer.Serialize(packed.Value);
                    byte[] nullableBytes = LuminPackSerializer.Serialize(packed);
                    buffer.Reset();
                    LuminPackSerializer.Serialize(packed, buffer);
                    if (packedBytes.Length != 9 || nullableBytes.Length != 10 ||
                        !nullableBytes.AsSpan(1).SequenceEqual(packedBytes) || !nullableBytes.AsSpan().SequenceEqual(buffer.GetSpan()))
                        throw new Exception("Packed nullable width or marker changed.");
                    var received = LuminPackSerializer.Deserialize<PackedCell?>(nullableBytes);
                    if (received?.X != 23 || received?.Y != -4096) throw new Exception("Packed nullable read changed fields.");

                    ManagedCell? managed = new ManagedCell { Id = 19, Name = "cell", Score = -3.25 };
                    byte[] managedBytes = LuminPackSerializer.Serialize(managed);
                    ManagedCell? managedCopy = null;
                    if (LuminPackSerializer.Deserialize(managedBytes, ref managedCopy) != managedBytes.Length ||
                        managedCopy is not { Id: 19, Name: "cell", Score: -3.25 })
                        throw new Exception("Managed nullable read changed fields or consumed width.");
                    managedCopy = new ManagedCell { Id = 41, Name = "previous", Score = 7.5 };
                    failed = false;
                    try { LuminPackSerializer.Deserialize(managedBytes.AsSpan(0, managedBytes.Length - 1), ref managedCopy); }
                    catch { failed = true; }
                    if (!failed || managedCopy is not { Id: 41, Name: "previous", Score: 7.5 })
                        throw new Exception("A truncated managed nullable changed the existing value.");
                    CheckManagedNullablePolicies(managed.Value);
                    CheckManagedNullableArrayFailure<LuminPackUtf16LengthOptions>(managed.Value);
                    CheckManagedNullableArrayFailure<LuminPackUtf8TokenOptions>(managed.Value);

                    var plain = new PlainGraph { Text = new List<string> { "abc" }, Cell = packed };
                    byte[] plainBytes = LuminPackSerializer.Serialize<PlainGraph, LuminPackUtf8TokenOptions>(plain);
                    PlainGraph reused = new PlainGraph { Text = new List<string>(), Cell = null };
                    if (LuminPackSerializer.Deserialize<PlainGraph, LuminPackUtf8TokenOptions>(plainBytes, ref reused) != plainBytes.Length ||
                        reused.Text.Count != 1 || reused.Text[0] != "abc" || reused.Cell?.Y != -4096)
                        throw new Exception("Explicit-profile read changed data or consumed width.");
                    byte[] nullObject = LuminPackSerializer.Serialize((ReadBoundaryCell)null);
                    var cellAlias = new ReadBoundaryCell { Number = 23 };
                    var existingCell = cellAlias;
                    if (LuminPackSerializer.Deserialize(nullObject, ref existingCell) != 1 ||
                        !ReferenceEquals(existingCell, cellAlias) ||
                        LuminPackSerializer.Deserialize<ReadBoundaryCell>(nullObject) is not null)
                        throw new Exception("The ordinary root null marker changed target publication.");
                    CheckNullReadOutlining(nullObject);
                    CheckFixedReadCursor();
                    int? optional = 3;
                    byte[] numberRecord = LuminPackSerializer.Serialize<int?>(-123);
                    if (LuminPackSerializer.Deserialize(numberRecord, ref optional) != numberRecord.Length ||
                        optional != -123 || LuminPackSerializer.Deserialize<int?>(numberRecord) != -123 ||
                        LuminPackSerializer.Deserialize<bool?>(LuminPackSerializer.Serialize<bool?>(true)) != true)
                        throw new Exception("A nullable span root did not preserve its marker or payload.");
                    CheckSequenceLease();
                    CheckRawScalarRoots();
                    CheckAliasedBinarySlices();
                    CheckAliasedBinaryScalarList();
                    CheckDocumentInputLimit();
                    var version = new VersionGraph { Cells = new List<VersionCell> { new VersionCell { Value = 17 }, new VersionCell { Value = 31 } } };
                    var versionBytes = LuminPackSerializer.Serialize(version);
                    if (LuminPackSerializer.Deserialize<VersionGraph>(versionBytes).Cells[1].Value != 31)
                        throw new Exception("Nested version read changed data.");
                    var customBytes = LuminPackSerializer.Serialize(new CustomGraph { Cell = new CustomCell { Value = 71 } });
                    if (LuminPackSerializer.Deserialize<CustomGraph>(customBytes).Cell.Value != 71)
                        throw new Exception("Nested Custom read changed data.");
                }

                private static void CheckBoundedTrees(LuminBufferWriter buffer)
                {
                    var child = new FixedChild { X = 4, Y = -9, Valid = true };
                    var bytes = LuminPackSerializer.Serialize(child);
                    byte[] missing = { 255 };
                    var trees = new BoundedTree[9];
                    var expectedArray = new List<byte>(BitConverter.GetBytes(trees.Length));
                    for (int mask = 0; mask < 8; mask++)
                    {
                        var branch = new FixedBranch { Point = (mask & 1) == 0 ? null : child, Left = 5, Right = -7 };
                        var tree = trees[mask] = new BoundedTree
                        {
                            Branch = (mask & 2) == 0 ? null : branch,
                            Tail = (mask & 4) == 0 ? null : child,
                        };
                        var expected = new List<byte> { 2 };
                        if (tree.Branch == null)
                            expected.Add(255);
                        else
                        {
                            expected.Add(3);
                            expected.AddRange(branch.Point == null ? missing : bytes);
                            expected.AddRange(BitConverter.GetBytes(branch.Left));
                            expected.AddRange(BitConverter.GetBytes(branch.Right));
                        }
                        expected.AddRange(tree.Tail == null ? missing : bytes);
                        expectedArray.AddRange(expected);
                        buffer.ResetWrittenCount();
                        LuminPackSerializer.Serialize(tree, buffer);
                        LuminPackSerializer.Serialize(tree, buffer);
                        if (!buffer.GetSpan().SequenceEqual(expected.Concat(expected).ToArray()))
                            throw new Exception("A nested record committed the wrong bytes at mask " + mask);
                    }
                    expectedArray.Add(255);
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize(trees, buffer);
                    if (!buffer.GetSpan().SequenceEqual(expectedArray.ToArray()))
                        throw new Exception("A nested array did not preserve element framing.");
                    var array = Enumerable.Range(0, trees.Length).Select(_ => new BoundedTree()).ToArray();
                    var retained = array[7];
                    if (LuminPackSerializer.Deserialize(buffer.GetSpan(), ref array) != expectedArray.Count ||
                        array[7] != retained || retained.Branch?.Point?.Y != -9 || array[8] != null)
                        throw new Exception("A nested array lost the slot identity or null marker.");
                    var full = LuminPackSerializer.Serialize(trees[7]);
                    var held = new FixedChild();
                    var saved = new FixedBranch { Point = held };
                    var reused = new BoundedTree { Branch = saved };
                    if (LuminPackSerializer.Deserialize(full, ref reused) != full.Length ||
                        reused.Branch != saved || saved.Point != held || held.X != 4 || saved.Right != -7)
                        throw new Exception("A nested record replaced a reusable branch.");
                    var empty = LuminPackSerializer.Serialize(trees[0]);
                    if (LuminPackSerializer.Deserialize(empty, ref reused) != empty.Length ||
                        reused.Branch != null || reused.Tail != null)
                        throw new Exception("A null nested record did not clear its field.");
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(full.AsSpan(0, 2 + bytes.Length), ref reused); }
                    catch (Exception error) when (error.GetType().Name == "LuminPackException") { rejected = true; }
                    if (!rejected || reused.Branch != null)
                        throw new Exception("A truncated nested record published an unfinished branch.");
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize(new PropertyTree { Branch = trees[7].Branch }, buffer);
                    buffer.ResetWrittenCount();
                }

                private static void CheckBoundedNullableRoots(LuminBufferWriter buffer)
                {
                    Span<byte> scratch = new byte[32];
                    for (int mask = 0; mask < 4; mask++)
                    {
                        var record = new BoundedNullableCell
                        {
                            Id = 0x2175,
                            Total = (mask & 1) == 0 ? null : 0x1122334455667788L,
                            Flag = (mask & 2) == 0 ? null : true,
                        };
                        var expected = new LuminPackWriter(ref scratch);
                        expected.WriteObjectHeader(3);
                        expected.Write(record.Id);
                        expected.WriteNullable(record.Total);
                        expected.WriteNullable(record.Flag);
                        buffer.ResetWrittenCount();
                        LuminPackSerializer.Serialize(record, buffer);
                        if (!buffer.GetSpan().SequenceEqual(expected.GetSpan()))
                            throw new Exception("A bounded nullable root changed its markers or field payload.");
                        LuminPackSerializer.Serialize(record, buffer);
                        if (buffer.CurrentIndex != 2 * expected.CurrentIndex ||
                            !buffer.GetSpan().Slice(expected.CurrentIndex).SequenceEqual(expected.GetSpan()))
                            throw new Exception("A bounded nullable root changed append or committed its upper bound.");
                    }
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize((BoundedNullableCell)null, buffer);
                    if (!buffer.GetSpan().SequenceEqual(new byte[] { 255 }))
                        throw new Exception("A bounded nullable root changed its object null marker.");

                    var packed = new PackedNullableCell { Id = -21 };
                    Unsafe.AsRef(in Nullable.GetValueRefOrDefaultRef(in packed.Total)) = 0x1122334455667788L;
                    var packedWriter = new LuminPackWriter(ref scratch);
                    packedWriter.Write(packed.Id);
                    packedWriter.Write(false);
                    packedWriter.Write(0x1122334455667788L);
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize(packed, buffer);
                    if (!buffer.GetSpan().SequenceEqual(packedWriter.GetSpan()))
                        throw new Exception("A packed retained root dropped the stored payload of an absent nullable.");
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize(new ObservedNullableCell { Total = 37L }, buffer);
                    buffer.ResetWrittenCount();
                    CheckBoundedNullableLists();
                }

                private static void CheckInheritedText()
                {
                    using var output = new LuminBufferWriter(true);
                    var leaf = new TextLeaf { Name = "first", Rank = 13, Detail = null };
                    LuminPackSerializer.Serialize(in leaf, output);
                    var expected = new byte[] { 3 }.Concat(LuminPackSerializer.Serialize(leaf.Name))
                        .Concat(BitConverter.GetBytes(13)).Concat(BitConverter.GetBytes(-1)).ToArray();
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A derived record changed base field order or null text framing.");

                    var scoped = new ScopedTextLeaf { Name = leaf.Name, Detail = new string('\u4E2D', 8192) };
                    byte[] utf8 = LuminPackSerializer.Serialize<string, LuminPackUtf8LengthOptions>(scoped.Detail);
                    output.ResetWrittenCount();
                    LuminPackSerializer.Serialize(in scoped, output);
                    if (!output.GetSpan().SequenceEqual(new byte[] { 2 }.Concat(LuminPackSerializer.Serialize(scoped.Name))
                            .Concat(utf8).ToArray()) ||
                        LuminPackSerializer.Deserialize<ScopedTextLeaf>(output.GetSpan()).Detail != scoped.Detail)
                        throw new Exception("The derived text reservation lost a field's UTF-8 override.");
                    var ordinary = new ScopedText { Detail = scoped.Detail, Rank = 17 };
                    byte[] bytes = LuminPackSerializer.Serialize(ordinary);
                    if (!bytes.SequenceEqual(new byte[] { 2 }.Concat(utf8).Concat(BitConverter.GetBytes(17))))
                        throw new Exception("A scoped codec was bounded by its containing record's profile.");
                }

                private static void CheckTextSlots()
                {
                    var first = new TextSlot { X = 7, Name = "one", Valid = true };
                    var last = new TextSlot { Z = 9, Name = "two", Valid = true };
                    byte[] bytes = LuminPackSerializer.Serialize(new TextSlot[] { first, null, last });
                    var seed = new TextSlot { Name = new string("one".ToCharArray()) };
                    var tail = new TextSlot();
                    string original = seed.Name;
                    var slots = new[] { seed, new TextSlot(), tail };
                    LuminPackSerializer.Deserialize(bytes, ref slots);
                    if (!ReferenceEquals(seed, slots[0]) || !ReferenceEquals(original, seed.Name) || seed.X != 7 ||
                        slots[1] != null || !ReferenceEquals(tail, slots[2]) || tail.Z != 9 || !tail.Valid)
                        throw new Exception("A text record slot lost its seed, string identity or null replacement.");

                    var list = new List<TextSlot> { seed, new TextSlot(), tail };
                    LuminPackSerializer.Deserialize(bytes, ref list);
                    if (list[1] != null || !ReferenceEquals(list[0], seed) || !ReferenceEquals(list[2], tail))
                        throw new Exception("A list did not apply the object marker to the current slot.");

                    var map = new Dictionary<int, TextSlot> { [1] = seed, [2] = new(), [3] = tail };
                    var records = LuminPackSerializer.Serialize(new Dictionary<int, TextSlot>
                        { [1] = first, [2] = null, [3] = last });
                    if (LuminPackSerializer.Deserialize(records, ref map) != records.Length ||
                        map[1] != seed || map[2] != null || map[3] != tail || !ReferenceEquals(seed.Name, original))
                        throw new Exception("A dense leaf refill lost a retained slot or string.");

                    int marker = sizeof(int) + LuminPackSerializer.Serialize(first).Length;
                    foreach (int length in new[] { marker, marker + 1, bytes.Length - 1, bytes.Length })
                    {
                        var corrupt = bytes.AsSpan(0, length).ToArray();
                        if (length == marker + 1) corrupt[marker] = 254;
                        if (length == bytes.Length) corrupt[^1] = 2;
                        var middle = new TextSlot();
                        slots[1] = middle;
                        seed.X = -1;
                        tail.Valid = false;
                        bool failed = false;
                        try { LuminPackSerializer.Deserialize(corrupt, ref slots); }
                        catch (Exception) { failed = true; }
                        if (!failed || seed.X != 7 || !ReferenceEquals(slots[1], length <= marker + 1 ? middle : null) ||
                            !ReferenceEquals(tail, slots[2]) || tail.Valid)
                            throw new Exception("A failed text record read published the wrong prefix at " + length);
                    }
                }

                private static void CheckFixedSlots()
                {
                    var seed = new ReadBoundaryCell { Number = -1 };
                    var root = seed;
                    if (LuminPackSerializer.Deserialize(new byte[] { 255 }, ref root) != 1 || root != seed)
                        throw new Exception("A fixed collection strategy cleared the document root.");

                    var first = new ReadBoundaryCell { Number = 19 };
                    var last = new ReadBoundaryCell { Number = 31 };
                    byte[] bytes = LuminPackSerializer.Serialize(new[] { first, null, last });
                    var slots = new[] { seed, new ReadBoundaryCell(), seed };
                    if (LuminPackSerializer.Deserialize(bytes, ref slots) != bytes.Length ||
                        slots[0] != seed || slots[1] != null || slots[2] != seed || seed.Number != 31)
                        throw new Exception("A fixed slot did not preserve aliases or clear the null element.");
                    var list = new List<ReadBoundaryCell> { seed, new(), null };
                    if (LuminPackSerializer.Deserialize(bytes, ref list) != bytes.Length ||
                        list[0] != seed || seed.Number != 19 || list[1] != null || list[2]?.Number != 31)
                        throw new Exception("A list lost fixed slot reuse or new object publication.");

                    var points = new FixedChild[1];
                    byte[] invalid = LuminPackSerializer.Serialize(new[] { new FixedChild { X = 7, Valid = true } });
                    invalid[^1] = 2;
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize(invalid, ref points); }
                    catch (System.IO.InvalidDataException) { rejected = true; }
                    if (!rejected || points[0]?.X != 7)
                        throw new Exception("A fixed slot bypassed Boolean checks or staged its new instance.");

                    int marker = bytes.Length - LuminPackSerializer.Serialize(last).Length;
                    foreach (int length in new[] { marker, marker + 1, bytes.Length - 1, bytes.Length })
                    {
                        var corrupt = bytes.AsSpan(0, length).ToArray();
                        bool badMarker = length == bytes.Length;
                        if (badMarker) corrupt[marker] = 254;
                        foreach (var tail in new[] { null, new ReadBoundaryCell { Number = 47 } })
                        {
                            seed.Number = -1;
                            slots = new[] { seed, new ReadBoundaryCell(), tail };
                            bool failed = false;
                            try { LuminPackSerializer.Deserialize(corrupt, ref slots); }
                            catch (System.IO.InvalidDataException) when (badMarker) { failed = true; }
                            catch (Exception error) when (!badMarker && error.GetType().Name == "LuminPackException") { failed = true; }
                            // A new element is published after a valid marker, before its checked field read.
                            bool created = tail == null && length > marker && !badMarker;
                            if (!failed || slots[0] != seed || seed.Number != 19 || slots[1] != null ||
                                (created ? slots[2]?.Number != 0 : slots[2] != tail) || (tail != null && tail.Number != 47))
                                throw new Exception("A failed fixed read published the wrong prefix at " + length);
                        }
                    }
                }

                private static void CheckNestedFields()
                {
                    var point = new FixedChild { X = 7, Y = -3, Valid = true };
                    var label = new TextSlot { X = 18, Name = "nested", Valid = true };
                    var bytes = LuminPackSerializer.Serialize(new NestedFields { Point = point, Label = label });
                    var priorPoint = new FixedChild();
                    var priorLabel = new TextSlot();
                    var target = new NestedFields { Point = priorPoint, Label = priorLabel };
                    if (LuminPackSerializer.Deserialize(bytes, ref target) != bytes.Length ||
                        !ReferenceEquals(target.Point, priorPoint) || priorPoint.Y != -3 || !priorPoint.Valid ||
                        !ReferenceEquals(target.Label, priorLabel) || priorLabel.Name != "nested")
                        throw new Exception("A reused member lost its reference or its payload.");

                    var empty = LuminPackSerializer.Serialize(new NestedFields());
                    if (LuminPackSerializer.Deserialize(empty, ref target) != empty.Length ||
                        target.Point != null || target.Label != null)
                        throw new Exception("A nested null marker did not clear the field.");
                    int next = 1 + LuminPackSerializer.Serialize(point).Length;
                    foreach (int size in new[] { 1, 2, next - 1, next, bytes.Length - 1 })
                    {
                        target = new NestedFields();
                        bool failed = false;
                        try { LuminPackSerializer.Deserialize(bytes.AsSpan(0, size), ref target); }
                        catch (Exception) { failed = true; }
                        if (!failed || (size < next ? target.Point != null : target.Point?.X != 7) || target.Label != null)
                            throw new Exception("A truncated member published the wrong prefix at " + size);
                    }
                    foreach (int index in new[] { 1, next - 1, next, bytes.Length - 1 })
                    {
                        var invalid = bytes.ToArray();
                        invalid[index] = 254;
                        target = new NestedFields();
                        bool failed = false;
                        try { LuminPackSerializer.Deserialize(invalid, ref target); }
                        catch (Exception) { failed = true; }
                        if (!failed || (index < next ? target.Point != null : target.Point?.X != 7) || target.Label != null)
                            throw new Exception("An invalid marker or Boolean published an incomplete member at " + index);
                    }
                }

                private static void CheckBoundedNullableLists()
                {
                    foreach (int count in new[] { 7, 9_000 })
                    {
                        using var output = new LuminBufferWriter(true);
                        Span<byte> storage = new byte[sizeof(int) + count * 14];
                        var expected = new LuminPackWriter(ref storage);
                        expected.WriteCollectionHeader(count);
                        var values = new List<BoundedNullableCell>(count);
                        for (int index = 0; index < count; index++)
                        {
                            if (index % 5 == 0)
                            {
                                values.Add(null);
                                expected.WriteNullObjectHeader();
                                continue;
                            }
                            var value = new BoundedNullableCell
                            {
                                Id = (ushort)index,
                                Total = index % 2 == 0 ? null : 0x1122334455667788L - index,
                                Flag = index % 3 == 0 ? null : index % 2 == 0,
                            };
                            values.Add(value);
                            expected.WriteObjectHeader(3);
                            expected.Write(value.Id);
                            expected.WriteNullable(value.Total);
                            expected.WriteNullable(value.Flag);
                        }

                        LuminPackSerializer.Serialize(values, output);
                        if (!output.GetSpan().SequenceEqual(expected.GetSpan()))
                            throw new Exception("The nullable list changed its checked or reserved record bytes.");
                    }
                }

                private static void CheckManagedNullablePolicies(ManagedCell value)
                {
                    byte[] ordinaryBytes = LuminPackSerializer.Serialize(value);
                    var ordinary = LuminPackSerializer.Deserialize<ManagedCell>(ordinaryBytes);
                    if (ordinary.Id != value.Id || ordinary.Name != value.Name || ordinary.Score != value.Score)
                        throw new Exception("The ordinary struct fresh entry changed its payload.");
                    string existingName = ordinary.Name;
                    LuminPackSerializer.Deserialize(ordinaryBytes, ref ordinary);
                    if (!ReferenceEquals(existingName, ordinary.Name))
                        throw new Exception("The ordinary struct read lost string reuse.");

                    byte[] boundedBytes = LuminPackSerializer.Serialize(new BoundedManagedGraph { Value = value });
                    Reject(() => LuminPackSerializer.Deserialize<BoundedManagedGraph>(boundedBytes));

                    byte[] checkedBytes = LuminPackSerializer.Serialize(new CheckedManagedGraph
                    {
                        Value = new TrustedManagedCell { Flag = true, Name = "ok" },
                    });
                    if (checkedBytes[3] != 1 ||
                        LuminPackSerializer.Deserialize<CheckedManagedGraph>(checkedBytes).Value is not { Flag: true, Name: "ok" })
                        throw new Exception("The checked nullable fixture changed its Boolean position or payload.");
                    checkedBytes[3] = 2;
                    Reject(() => LuminPackSerializer.Deserialize<CheckedManagedGraph>(checkedBytes));

                    static void Reject(Action action)
                    {
                        try { action(); }
                        catch (Exception error) when (error is global::System.IO.InvalidDataException ||
                            error.GetType().Name == "LuminPackException") { return; }
                        throw new Exception("An enclosing input policy accepted an invalid nullable payload.");
                    }
                }

                private static void CheckManagedNullableArrayFailure<TProfile>(ManagedCell first)
                    where TProfile : struct, ILuminPackOptions
                {
                    var second = new ManagedCell { Id = 54, Name = "second", Score = 7.25 };
                    var previous = new ManagedCell { Id = -9, Name = "previous", Score = 19.75 };
                    ManagedCell?[] source = { first, second };
                    byte[] wire = LuminPackSerializer.Serialize<ManagedCell?[], TProfile>(source);
                    byte[] firstRecord = LuminPackSerializer.Serialize<ManagedCell?, TProfile>(first);
                    if (!wire.AsSpan(4, firstRecord.Length).SequenceEqual(firstRecord))
                        throw new Exception("The array changed the framing of its nullable elements.");

                    ReadOnlySpan<byte> shortInput = wire.AsSpan(0, wire.Length - 1);
                    var reader = new LuminPackReader(ref shortInput);
                    ManagedCell?[] target = { previous, previous };
                    var alias = target;
                    bool rejected = false;
                    try { LuminPackSerializer.Deserialize<ManagedCell?[], TProfile>(ref reader, ref target); }
                    catch (Exception error) when (error is global::System.IO.InvalidDataException ||
                        error.GetType().Name == "LuminPackException") { rejected = true; }
                    if (!rejected || reader.Position != 4 + firstRecord.Length + 1 || !ReferenceEquals(target, alias) ||
                        target[0] is not { Id: 19, Name: "cell", Score: -3.25 } ||
                        target[1] is not { Id: -9, Name: "previous", Score: 19.75 })
                        throw new Exception("A truncated nullable array element changed its reuse, output prefix or cursor publication.");
                }

                private static void CheckNullReadOutlining(byte[] nullObject)
                {
                    var text = LuminPackSerializer.Serialize(new TextReadRoot { Text = "value" });
                    var textCopy = LuminPackSerializer.Deserialize<TextReadRoot>(text);
                    if (textCopy.Text != "value")
                        throw new Exception("The compact string root changed its payload.");
                    bool failed = false;
                    try { LuminPackSerializer.Deserialize(text.AsSpan(0, 1), ref textCopy); }
                    catch { failed = true; }
                    if (!failed || textCopy.Text != "value")
                        throw new Exception("The compact string root accepted a truncated record or changed its target.");

                    var wide = LuminPackSerializer.Serialize(new WideReadRecord { A = -17, H = 39 });
                    var wideCopy = LuminPackSerializer.Deserialize<WideReadRecord>(wide);
                    if (wideCopy.A != -17 || wideCopy.H != 39)
                        throw new Exception("The scalar record root changed its payload.");
                    failed = false;
                    try { LuminPackSerializer.Deserialize(wide.AsSpan(0, 2), ref wideCopy); }
                    catch { failed = true; }
                    if (!failed || wideCopy.A != -17 || wideCopy.H != 39)
                        throw new Exception("The scalar record root accepted a truncated record or changed its target.");

                    var split = LuminPackSerializer.Serialize(new SplitReadRecord { A = 21, D = "split", H = -7 });
                    var splitCopy = LuminPackSerializer.Deserialize<SplitReadRecord>(split);
                    if (splitCopy.A != 21 || splitCopy.D != "split" || splitCopy.H != -7)
                        throw new Exception("The outlined record root changed its payload.");

                    var graph = new UnionReadGraph { Value = new ReadCase { Number = 31 } };
                    var copy = LuminPackSerializer.Deserialize<UnionReadGraph>(LuminPackSerializer.Serialize(graph));
                    if (copy.Value is not ReadCase { Number: 31 })
                        throw new Exception("The outlined root changed Union dispatch.");

                    var existing = new PlainGraph();
                    var target = existing;
                    if (LuminPackSerializer.Deserialize<PlainGraph, LuminPackUtf8TokenOptions>(nullObject, ref target) != 1 ||
                        !ReferenceEquals(existing, target) ||
                        LuminPackSerializer.Deserialize<PlainGraph, LuminPackUtf8TokenOptions>(nullObject) is not null)
                        throw new Exception("The outlined root null marker changed target publication.");

                    failed = false;
                    try { LuminPackSerializer.Deserialize<PlainGraph, LuminPackUtf8TokenOptions>(ReadOnlySpan<byte>.Empty, ref target); }
                    catch { failed = true; }
                    if (!failed || !ReferenceEquals(existing, target))
                        throw new Exception("The outlined root accepted an empty input or changed its target.");
                }

                private static void CheckRawScalarRoots()
                {
                    byte[] missing = BitConverter.GetBytes(-1);
                    byte[] empty = BitConverter.GetBytes(0);
                    if (!LuminPackSerializer.Serialize(default(ArraySegment<int>)).AsSpan().SequenceEqual(missing) ||
                        !LuminPackSerializer.Serialize(default(ImmutableArray<int>)).AsSpan().SequenceEqual(missing) ||
                        !LuminPackSerializer.Serialize(ArraySegment<int>.Empty).AsSpan().SequenceEqual(empty) ||
                        !LuminPackSerializer.Serialize(ImmutableArray<int>.Empty).AsSpan().SequenceEqual(empty) ||
                        !LuminPackSerializer.Serialize(default(Memory<int>)).AsSpan().SequenceEqual(empty) ||
                        !LuminPackSerializer.Serialize(default(ReadOnlyMemory<int>)).AsSpan().SequenceEqual(empty))
                        throw new Exception("Default and empty scalar roots lost their distinct headers.");

                    foreach (int count in new[] { 0, 1, 7, 8, 9, 31, 256, 4096 })
                    {
                        int[] data = Enumerable.Range(0, count + 4).Select(i => ~i).ToArray();
                        var span = data.AsSpan(2, count);
                        byte[] wire = BitConverter.GetBytes(count).Concat(MemoryMarshal.AsBytes(span).ToArray()).ToArray();
                        var segment = new ArraySegment<int>(data, 2, count);
                        var memory = data.AsMemory(2, count);
                        ReadOnlyMemory<int> readOnly = memory;
                        var immutable = ImmutableArray.Create(data, 2, count);
                        if (!LuminPackSerializer.Serialize(segment).AsSpan().SequenceEqual(wire) ||
                            !LuminPackSerializer.Serialize(memory).AsSpan().SequenceEqual(wire) ||
                            !LuminPackSerializer.Serialize(readOnly).AsSpan().SequenceEqual(wire) ||
                            !LuminPackSerializer.Serialize(immutable).AsSpan().SequenceEqual(wire) ||
                            !LuminPackSerializer.Serialize<Memory<int>, LuminPackUtf8TokenOptions>(memory).AsSpan().SequenceEqual(wire))
                            throw new Exception("A scalar root wrote bytes outside its captured slice.");
                    }

                    using var owner = new FaultingInput(new byte[] { 17, 43, 9, 255 });
                    var view = owner.View.Slice(1, 2);
                    byte[] expected = BitConverter.GetBytes(2).Concat(new byte[] { 43, 9 }).ToArray();
                    if (!LuminPackSerializer.Serialize(view).AsSpan().SequenceEqual(expected) || owner.Reads != 1)
                        throw new Exception("A custom memory manager was consulted more than once.");
                    owner.Fail = true;
                    try
                    {
                        _ = LuminPackSerializer.Serialize(view);
                        throw new Exception("The custom memory access failure was swallowed.");
                    }
                    catch (InvalidOperationException error) when (ReferenceEquals(error, owner.Failure)) { }
                    if (owner.Reads != 2) throw new Exception("A failed custom memory read was retried.");
                }

                private static void CheckAliasedBinarySlices()
                {
                    foreach (int count in new[] { 0, 8, 17, 24, 32, 81, 256 })
                    {
                        byte[] expected = Enumerable.Range(1, count).Select(i => (byte)i).ToArray();
                        byte[] memoryWire = LuminPackSerializer.Serialize(new Memory<byte>(expected));
                        byte[] segmentWire = LuminPackSerializer.Serialize(new ArraySegment<byte>(expected));
                        int inputStart = count + 17;
                        byte[] carrier = new byte[inputStart + sizeof(int) + count * 2 + 8];
                        foreach (int displacement in new[] { -count, -4, 0, 4, count })
                        {
                            int outputStart = inputStart + sizeof(int) + displacement;
                            segmentWire.AsSpan().CopyTo(carrier.AsSpan(inputStart));
                            ReadOnlySpan<byte> input = carrier.AsSpan(inputStart, segmentWire.Length);
                            var segment = new ArraySegment<byte>(carrier, outputStart, count);
                            if (LuminPackSerializer.Deserialize(input, ref segment) != segmentWire.Length ||
                                !segment.Equals(new ArraySegment<byte>(carrier, outputStart, count)) || !segment.AsSpan().SequenceEqual(expected))
                                throw new Exception("The aliased binary array segment lost its bytes or slice.");
                            memoryWire.AsSpan().CopyTo(carrier.AsSpan(inputStart));
                            input = carrier.AsSpan(inputStart, memoryWire.Length);
                            var memory = carrier.AsMemory(outputStart, count);
                            if (LuminPackSerializer.Deserialize(input, ref memory) != memoryWire.Length ||
                                !memory.Equals(carrier.AsMemory(outputStart, count)) || !memory.Span.SequenceEqual(expected))
                                throw new Exception("The aliased binary memory lost its bytes or slice.");
                        }
                    }
                }

                private static void CheckAliasedBinaryScalarList()
                {
                    const int inputStart = 16;
                    foreach (int count in new[] { 0, 6, 64, 2048 })
                    {
                        var expected = new List<int>(count);
                        for (int i = 0; i < count; i++) expected.Add(unchecked(i * -1640531527 + 21));
                        byte[] wire = LuminPackSerializer.Serialize(expected);
                        var target = new List<int>(count + 32);
                        for (int i = 0; i < count + 32; i++) target.Add(-1);
                        var original = target;
                        var storage = global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(
                            global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan(target));
                        wire.AsSpan().CopyTo(storage.Slice(inputStart));
                        ReadOnlySpan<byte> input = storage.Slice(inputStart, wire.Length);
                        if (LuminPackSerializer.Deserialize(input, ref target) != wire.Length ||
                            !ReferenceEquals(target, original) || target.Count != count)
                            throw new Exception("The aliased scalar list was not reused or consumed the wrong number of bytes.");
                        for (int i = 0; i < count; i++)
                            if (target[i] != expected[i])
                                throw new Exception("The aliased scalar list lost its payload.");
                    }
                }

                private static void CheckSequenceLease()
                {
                    var node = new SequenceNode { Number = 37 };
                    node.Next = node;
                    byte[] bytes = LuminPackSerializer.Serialize(node);
                    var cache = typeof(LuminPackSerializer).GetField("_threadStaticReaderOptionalState", BindingFlags.Static | BindingFlags.NonPublic);
                    var leased = typeof(LuminPackReaderOptionalState).GetField("_leased", BindingFlags.Instance | BindingFlags.NonPublic);
                    Verify(static input => CheckNode(LuminPackSerializer.Deserialize<SequenceNode>(in input)));
                    Verify(input =>
                    {
                        SequenceNode value = null;
                        if (LuminPackSerializer.Deserialize(input, ref value) != bytes.Length)
                            throw new Exception("The sequence ref read consumed the wrong length.");
                        CheckNode(value);
                    });
                    LuminPackSerializer.Register<SequenceNode>(
                        static (ref LuminPackWriter writer, in SequenceNode value) => LuminPackSerializer.Serialize(ref writer, in value),
                        static (ref LuminPackReader reader, ref SequenceNode value) => LuminPackSerializer.Deserialize(ref reader, ref value));
                    ISequenceReader fallback = new SequenceReader();
                    Verify(input => CheckNode(fallback.Read<SequenceNode>(in input)));
                    Verify(input =>
                    {
                        SequenceNode value = null;
                        if (fallback.Read(input, ref value) != bytes.Length)
                            throw new Exception("The generic sequence read consumed the wrong length.");
                        CheckNode(value);
                    });

                    void Verify(Action<ReadOnlySequence<byte>> read)
                    {
                        using var source = new FaultingInput(bytes);
                        var input = new ReadOnlySequence<byte>(source.View);
                        read(input);
                        var state = cache.GetValue(null);
                        if (state == null || (bool)leased.GetValue(state)) throw new Exception("The primed reader cache was active.");
                        source.Fail = true;
                        try
                        {
                            read(input);
                            throw new Exception("The memory access failure was swallowed.");
                        }
                        catch (InvalidOperationException error) when (ReferenceEquals(error, source.Failure))
                        {
                        }
                        if (!ReferenceEquals(state, cache.GetValue(null)) || (bool)leased.GetValue(state))
                            throw new Exception("The sequence input exception left the cached reader state leased.");
                        source.Fail = false;
                        read(input);
                        if (!ReferenceEquals(state, cache.GetValue(null)) || (bool)leased.GetValue(state))
                            throw new Exception("The successful sequence retry did not reuse the released state.");
                    }

                    static void CheckNode(SequenceNode value)
                    {
                        if (value.Number != 37 || !ReferenceEquals(value, value.Next))
                            throw new Exception("The sequence reader lost the tracked object.");
                    }
                }

                private interface ISequenceReader
                {
                    T Read<T>(in ReadOnlySequence<byte> input);
                    int Read<T>(ReadOnlySequence<byte> input, ref T value);
                }

                private sealed class SequenceReader : ISequenceReader
                {
                    public T Read<T>(in ReadOnlySequence<byte> input) => LuminPackSerializer.Deserialize<T>(in input);
                    public int Read<T>(ReadOnlySequence<byte> input, ref T value) => LuminPackSerializer.Deserialize(input, ref value);
                }

                private sealed class FaultingInput : MemoryManager<byte>
                {
                    private readonly byte[] _bytes;
                    public readonly InvalidOperationException Failure = new("The input span is unavailable.");
                    public bool Fail;
                    public FaultingInput(byte[] bytes) => _bytes = bytes;
                    public ReadOnlyMemory<byte> View => CreateMemory(_bytes.Length);
                    public int Reads;
                    public override Span<byte> GetSpan()
                    {
                        Reads++;
                        return Fail ? throw Failure : _bytes;
                    }
                    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
                    public override void Unpin() { }
                    protected override void Dispose(bool disposing) { }
                }

                private static void CheckFixedReadCursor()
                {
                    byte[] record = LuminPackSerializer.Serialize(new ReadBoundaryCell { Number = 149 });
                    byte[] framed = new byte[1 + record.Length];
                    record.CopyTo(framed.AsSpan(1));
                    for (int length = 0; length < record.Length; length++)
                    {
                        ReadOnlySpan<byte> truncated = framed.AsSpan(0, 1 + length);
                        var reader = new LuminPackReader(ref truncated);
                        reader.Advance(1);
                        var original = new ReadBoundaryCell { Number = 37 };
                        var target = original;
                        bool rejected = false;
                        try { LuminPackSerializer.Deserialize(ref reader, ref target); }
                        catch (Exception error) when (error.GetType().Name == "LuminPackException") { rejected = true; }
                        // A checked, complete object marker may be consumed before the fixed payload check.
                        if (!rejected || reader.Position < 1 || reader.Position > (length == 0 ? 1 : 2) ||
                            !ReferenceEquals(target, original) || target.Number != 37)
                            throw new Exception("A truncated fixed read advanced past the checked prefix or changed its target.");
                    }
                }

                private static void CheckDocumentInputLimit()
                {
                    byte[] record = LuminPackSerializer.Serialize(new LimitedReadCell { Number = 149 });
                    var original = new LimitedReadCell { Number = 37 };
                    var target = original;
                    if (record.Length != 5 || LuminPackSerializer.Deserialize<LimitedReadCell>(record).Number != 149)
                        throw new Exception("The document limit rejected a complete record of exactly its maximum size.");
                    byte[] padded = new byte[record.Length + 1];
                    record.CopyTo(padded.AsSpan());
                    RejectOversize(padded);
                    padded[0] = LuminPackSerializer.Serialize((LimitedReadCell)null)[0];
                    RejectOversize(padded);

                    void RejectOversize(byte[] input)
                    {
                        bool rejected = false;
                        try { LuminPackSerializer.Deserialize(input, ref target); }
                        catch (System.IO.InvalidDataException error) when (error.Message.Contains("encoded input limit")) { rejected = true; }
                        if (!rejected || !ReferenceEquals(target, original) || target.Number != 37)
                            throw new Exception("The span limit did not precede decoding or null handling.");
                        rejected = false;
                        try { LuminPackSerializer.Deserialize<LimitedReadCell>(input); }
                        catch (System.IO.InvalidDataException error) when (error.Message.Contains("encoded input limit")) { rejected = true; }
                        if (!rejected)
                            throw new Exception("The return-value span read bypassed the document limit.");
                    }
                }

                private static void CheckFixedArray(LuminBufferWriter buffer)
                {
                    foreach (var items in new[] {
                        new[] { new ReadBoundaryCell { Number = 21 }, new ReadBoundaryCell { Number = -37 } },
                        new[] { null, new ReadBoundaryCell { Number = 19 }, null },
                        null })
                    {
                        buffer.ResetWrittenCount();
                        LuminPackSerializer.Serialize(items, buffer);
                        var bytes = LuminPackSerializer.Serialize(items);
                        if (!buffer.GetSpan().SequenceEqual(bytes))
                            throw new Exception("The allocating fixed collection changed null markers or field bytes.");
                        var copy = LuminPackSerializer.Deserialize<ReadBoundaryCell[]>(bytes);
                        if (items is null ? copy is not null : copy.Length != items.Length)
                            throw new Exception("The allocating fixed collection changed its length.");
                        if (items is not null)
                            for (int i = 0; i < items.Length; i++)
                                if (copy[i]?.Number != items[i]?.Number)
                                    throw new Exception("The allocating fixed collection changed an element.");
                    }
                    buffer.ResetWrittenCount();
                }

                private static void CheckTextRoots(LuminBufferWriter buffer)
                {
                    Span<byte> scratch = new byte[256];
                    foreach (string text in new[] { null, "", "small", "\u6F22\u5B57", new string('q', 16384) })
                    {
                        var row = new KeywordText { @class = 4, @event = -9, @string = text, cursor = 17, value = "last" };
                        var expected = LuminPackSerializer.Serialize(row);
                        LuminPackSerializer.Serialize(row, buffer);
                        LuminPackSerializer.Serialize(row, buffer);
                        if (!buffer.GetSpan().SequenceEqual(expected.Concat(expected).ToArray()))
                            throw new Exception("Retained text fields changed bytes during an initial write or append.");
                        buffer.ResetWrittenCount();
                        var encoded = LuminPackSerializer.Serialize<KeywordText, LuminPackUtf8TokenOptions>(row);
                        LuminPackSerializer.Serialize<KeywordText, LuminPackUtf8TokenOptions>(row, buffer);
                        if (!buffer.GetSpan().SequenceEqual(encoded))
                            throw new Exception("Retained text fields ignored an explicit encoding.");
                        buffer.ResetWrittenCount();
                    }
                    LuminPackSerializer.Serialize((KeywordText)null, buffer);
                    if (!buffer.GetSpan().SequenceEqual(new byte[] { 255 }))
                        throw new Exception("A null text record did not preserve the object marker.");
                    buffer.ResetWrittenCount();
                    foreach (var text in new string[] { null, "", "short-\u00E9", new string('s', 32), new string('\u5B57', 32) })
                    {
                        var sequential = new LuminPackWriter(ref scratch);
                        sequential.Write(text);
                        LuminPackSerializer.Serialize(text, buffer);
                        if (!buffer.GetSpan().SequenceEqual(sequential.GetSpan()))
                            throw new Exception("A retained text root changed bytes.");
                        LuminPackSerializer.Serialize(text, buffer);
                        if (buffer.CurrentIndex != sequential.CurrentIndex * 2 ||
                            !buffer.GetSpan().Slice(sequential.CurrentIndex).SequenceEqual(sequential.GetSpan()))
                            throw new Exception("A retained text root changed its append behavior.");
                        buffer.ResetWrittenCount();
                    }
                    var uri = new Uri("https://example.com/\u77ED/absolute");
                    var uriWriter = new LuminPackWriter(ref scratch);
                    uriWriter.WriteObjectHeader(0);
                    uriWriter.Write(uri.OriginalString);
                    LuminPackSerializer.Serialize(uri, buffer);
                    if (!buffer.GetSpan().SequenceEqual(uriWriter.GetSpan()))
                        throw new Exception("The retained URI root changed bytes.");
                    buffer.ResetWrittenCount();
                    var culture = new ObservedCulture();
                    LuminPackSerializer.Serialize<global::System.Globalization.CultureInfo>(culture, buffer);
                    if (culture.Observations != 1)
                        throw new Exception("The retained culture root repeated the Name observation.");
                    buffer.ResetWrittenCount();
                    LuminPackSerializer.Serialize<string, LuminPackUtf8TokenOptions>("hé", buffer);
                    if (!buffer.GetSpan().SequenceEqual(new byte[] { 104, 195, 169, 0 }))
                        throw new Exception("An alternate text profile changed wire.");
                    buffer.ResetWrittenCount();
                }
            }
            """;
        var parse = new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER"])
            .WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        var compilation = CSharpCompilation.Create("BinaryEntryShapeCases",
            [CSharpSyntaxTree.ParseText(source, parse, "BinaryEntryShapeCases.cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var ordinary = driver.GetRunResult().GeneratedTrees.Where(tree =>
            tree.FilePath.EndsWith(".PackedCell.g.cs", StringComparison.Ordinal) ||
            tree.FilePath.EndsWith(".ReadBoundaryCell.g.cs", StringComparison.Ordinal) ||
            tree.FilePath.EndsWith(".PlainGraph.g.cs", StringComparison.Ordinal)).ToArray();
        if (ordinary.Length == 0)
            throw new InvalidOperationException("Missing ordinary record platform coverage.");
        foreach (var tree in ordinary)
        {
            string body = tree.GetText().ToString();
            if (body.Contains("SizeOf<global::System.IntPtr>()", StringComparison.Ordinal) ||
                body.Contains("SizeOf<nint>() == 8", StringComparison.Ordinal) ||
                body.Contains("Unsafe.SizeOf<IntPtr>()", StringComparison.Ordinal) ||
                body.Contains("Supports64BitStorage", StringComparison.Ordinal))
                throw new InvalidOperationException("Generated platform dispatch in " + tree.FilePath);
        }
        var declarations = driver.GetRunResult().GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
        foreach (string type in new[] { "TextLeaf", "ScopedTextLeaf", "ScopedText" })
        {
            string code = string.Join("\n", driver.GetRunResult().GeneratedTrees
                .Where(tree => tree.FilePath.EndsWith("." + type + ".g.cs", StringComparison.Ordinal))
                .Select(tree => tree.GetText().ToString()));
            if (code.Length == 0 || code.Contains("objectRecordBound", StringComparison.Ordinal) != (type == "TextLeaf"))
                throw new InvalidOperationException("The text record bound did not follow the field profiles of " + type + ".");
        }
        VerifyCollectionReadBoundaries(output, declarations);
        if (!driver.GetRunResult().GeneratedTrees.Any(tree =>
                tree.GetText().ToString().Contains("if (entry.Value is null) break;", StringComparison.Ordinal) &&
                tree.GetText().ToString().Contains("ref reader, true, ref entry.Value", StringComparison.Ordinal)))
            throw new InvalidOperationException("Missing non-null guard or checked marker in the dense leaf reader.");
        foreach (var (root, shared, state) in new[] { ("RootWrite", "Write", "LuminPackWriter"), ("RootRead", "Read", "LuminPackReader") })
        {
            var bodies = declarations.Where(method => (method.Identifier.ValueText == root || method.Identifier.ValueText == shared) &&
                method.Body != null && (method.ParameterList.Parameters.Count == 2 ||
                    shared == "Read" && method.ParameterList.Parameters.Count == 3 &&
                    method.ParameterList.Parameters[1].Identifier.ValueText == "clearSlot") &&
                method.ParameterList.Parameters[0].Type?.ToString().EndsWith(state, StringComparison.Ordinal) == true &&
                method.ParameterList.Parameters.Last().Type?.ToString().TrimEnd('?') == "global::NestedRecord").ToArray();
            if (bodies.Length != 1)
                throw new InvalidOperationException($"Expected one binary body for NestedRecord.{root}, found {bodies.Length}.");
            if (bodies[0].AttributeLists.ToString().Contains("NoInlining", StringComparison.Ordinal))
                throw new InvalidOperationException($"A nested object forced a non-inlining boundary on NestedRecord.{root}.");
        }
        var managedNullableReader = declarations.Single(method => (method.Identifier.ValueText is "Read" or "RootRead") &&
            method.ParameterList.Parameters.Count == 2 &&
            method.ParameterList.Parameters[1].Type?.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                .Any(name => name.Identifier.ValueText == "ManagedCell") == true &&
            method.Body?.ToString().Contains("Invalid nullable element marker.", StringComparison.Ordinal) == true);
        string managedReadBody = managedNullableReader.Body!.ToString();
        if (managedReadBody.Contains("GetValueRefOrDefaultRef", StringComparison.Ordinal) ||
            managedReadBody.Contains("ReadNativeNullablePayload", StringComparison.Ordinal))
            throw new InvalidOperationException("A managed nullable reader populated nullable storage in place.");
        if (!managedReadBody.Contains("reader.Cursor = ref isolated.Cursor", StringComparison.Ordinal) ||
            managedReadBody.Contains("isolated.CopyTo", StringComparison.Ordinal))
            throw new InvalidOperationException("A compact managed nullable reader did not commit only the isolated cursor.");
        var managedFreshReader = declarations.Single(method => (method.Identifier.ValueText is "ReadFresh" or "RootReadFresh") &&
            method.ReturnType.ToString() is "ManagedCell" or "global::ManagedCell");
        var managedStructReader = declarations.Single(method => (method.Identifier.ValueText is "Read" or "RootRead") &&
            method.ParameterList.Parameters.Count == 2 &&
            method.ParameterList.Parameters[1].Type?.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                .Any(name => name.Identifier.ValueText == "ManagedCell") == true &&
            method.Body?.ToString().Contains("ReadExisting", StringComparison.Ordinal) == true);
        string freshCall = managedFreshReader.Identifier.ValueText + "<";
        if (!managedReadBody.Contains(freshCall, StringComparison.Ordinal) ||
            !managedStructReader.Body!.ToString().Contains(freshCall, StringComparison.Ordinal))
            throw new InvalidOperationException("The ordinary and nullable struct roots did not share the fresh reader.");
        var capturedRoot = declarations.FirstOrDefault(method => method.Body != null &&
            method.ParameterList.Parameters.Any(parameter => parameter.Type?.ToString().Contains("CapturedRecord", StringComparison.Ordinal) == true) &&
            method.Body.ToString().Contains(".ReserveRecord(", StringComparison.Ordinal));
        var capturedCalls = capturedRoot?.DescendantNodes(node => node is not LocalFunctionStatementSyntax)
            .OfType<InvocationExpressionSyntax>().ToArray() ?? [];
        var reservations = capturedCalls.Where(call => Operation(call) == "ReserveRecord").ToArray();
        // Object and Union payload framing differ in their header byte but share both snapshots and span stores.
        if (reservations.Length is < 1 or > 2 || capturedCalls.Count(call => Operation(call) == "Capture") != 2 ||
            capturedCalls.Count(call => Operation(call) == "WriteReservedSpanInline") != 2 ||
            reservations.Any(call => !call.ToString().Contains("ItemsSnapshot.Bound + ValuesSnapshot.Bound", StringComparison.Ordinal)))
            throw new InvalidOperationException("The positional root did not reserve its captured vector and list together.\n" + capturedRoot);
        static string? Operation(InvocationExpressionSyntax call) => (call.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText;
        var batchType = output.GetTypeByMetadataName("Batch")!;
        var batch = declarations.Single(method => method.Identifier.ValueText == "Write" && method.Body != null &&
            method.ParameterList.Parameters.Count == 2 && SymbolEqualityComparer.Default.Equals(batchType,
                output.GetSemanticModel(method.SyntaxTree).GetDeclaredSymbol(method)!.Parameters[1].Type));
        var batchCalls = batch.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(Operation).ToArray();
        if (batchCalls.Count(name => name == "Capture") != 1 || batchCalls.Count(name => name == "WriteReservedSpanInline") != 1 ||
            batchCalls.Contains("WriteReservedSpanRecord"))
            throw new InvalidOperationException("The trailing list must use the captured span in the reserved Union payload.\n" + batch);
        var methods = declarations.Where(method => method.Identifier.ValueText.StartsWith("LuminIntercept_", StringComparison.Ordinal)).ToArray();
        VerifyNullReadBoundaries(output, methods);
        var nullableReaders = methods.Where(method => method.ParameterList.Parameters.FirstOrDefault()?.Type?.ToString() == "ReadOnlySpan<byte>" &&
            method.Identifier.ValueText.StartsWith("LuminIntercept_NullableOf", StringComparison.Ordinal)).ToArray();
        var integerReaders = nullableReaders.Where(method =>
            method.Identifier.ValueText.StartsWith("LuminIntercept_NullableOfInt_", StringComparison.Ordinal)).ToArray();
        if (integerReaders.Length != 2 || integerReaders.Any(method =>
            !method.ToString().Contains("ReadNullableSlow", StringComparison.Ordinal) ||
            !method.ToString().Contains("LuminPackReader.Read<int>", StringComparison.Ordinal)) ||
            nullableReaders.Except(integerReaders).Any(method => method.ToString().Contains("ReadNullableSlow", StringComparison.Ordinal)))
            throw new InvalidOperationException("Nullable span roots lost the primitive read or bypassed a checked payload.");
        foreach (string container in new[] { "Memory", "ReadOnlyMemory", "ArraySegment", "ImmutableArray" })
        {
            var entries = methods.Where(method => method.ReturnType.ToString() == "byte[]" &&
                method.ParameterList.Parameters[0].Type?.DescendantNodesAndSelf().OfType<GenericNameSyntax>()
                    .Any(type => type.ToString() == container + "<int>") == true).ToArray();
            if (entries.Length == 0 || entries.Any(method =>
                method.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(call => Operation(call) == "WriteReservedSpan") != 1 ||
                method.ToString().Contains("Rent(", StringComparison.Ordinal)))
                throw new InvalidOperationException("Missing direct scalar write for " + container);
        }
        var native = methods.Where(method => method.Identifier.ValueText.StartsWith("LuminIntercept_NativeCell_", StringComparison.Ordinal)).ToArray();
        var nativeNullable = methods.Single(method => method.Identifier.ValueText.StartsWith("LuminIntercept_NullableOfNativeCell_", StringComparison.Ordinal) &&
            method.ParameterList.Parameters.Any(parameter => parameter.Type?.ToString() == "LuminBufferWriter") &&
            method.ReturnType.ToString() == "void");
        var fixedArray = methods.Single(method => method.ReturnType.ToString() == "byte[]" &&
            method.ParameterList.Parameters[0].Type!.ToString().EndsWith("ReadBoundaryCell[]", StringComparison.Ordinal));
        var plain = methods.Single(method => method.Identifier.ValueText.StartsWith("LuminIntercept_PlainGraph_", StringComparison.Ordinal) &&
            method.ParameterList.Parameters.Count == 2 && method.ParameterList.Parameters[0].Type!.ToString() == "ReadOnlySpan<byte>");
        if (!native.Any(method => method.ToString().Contains("LuminPackReader.ReadComplete", StringComparison.Ordinal)) ||
            !native.Any(method => method.ToString().Contains("AllocateUninitializedArray<byte>", StringComparison.Ordinal)) ||
            !native.Any(method => method.ToString().Contains("TryBeginFixedRoot", StringComparison.Ordinal)) ||
            !fixedArray.ToString().Contains("WriteFixedRoot(ref destination", StringComparison.Ordinal) ||
            !SpanReadBody(output, plain).ToString().Contains("new LuminPackReader(ref buffer)", StringComparison.Ordinal))
            throw new InvalidOperationException("A proven binary root did not select its direct entry.");
        if (!nativeNullable.ToString().Contains("Nullable.GetValueRefOrDefaultRef(in value)", StringComparison.Ordinal) ||
            nativeNullable.ToString().Contains("var record = value", StringComparison.Ordinal))
            throw new InvalidOperationException("A native nullable root copied the wrapper before writing its payload.");
        var packedNullable = Retained("PackedNullableCell");
        var boundedNullable = Retained("BoundedNullableCell");
        if (!Retained("TextLeaf").Contains("TryWriteText", StringComparison.Ordinal) ||
            Retained("ScopedTextLeaf").Contains("TryWriteText", StringComparison.Ordinal))
            throw new InvalidOperationException("Retained text selection did not respect the field profile.");
        if (!Retained("BoundedTree").Contains("WriteBoundedNullableRoot", StringComparison.Ordinal) ||
            Retained("PropertyTree").Contains("WriteBoundedNullableRoot", StringComparison.Ordinal))
            throw new InvalidOperationException("The nested record window did not respect the field boundary.");
        if (!packedNullable.Contains("TryBeginFixedRoot(13)", StringComparison.Ordinal) ||
            !packedNullable.Contains("WriteFixedStorage", StringComparison.Ordinal) ||
            !boundedNullable.Contains("WriteBoundedNullableRoot", StringComparison.Ordinal) ||
            !boundedNullable.Contains("CompleteWrite(written)", StringComparison.Ordinal) ||
            Retained("ObservedNullableCell").Contains("WriteBoundedNullableRoot", StringComparison.Ordinal))
            throw new InvalidOperationException("Nullable retained roots did not select the expected bounded or fallback operation.");

        string Retained(string type) => methods.Single(method =>
            method.Identifier.ValueText.StartsWith("LuminIntercept_" + type + "_", StringComparison.Ordinal) &&
            method.ReturnType.ToString() == "void" &&
            method.ParameterList.Parameters.Any(parameter => parameter.Type?.ToString() == "LuminBufferWriter")).ToString();
        foreach (string type in new[] { "VersionGraph", "CustomGraph" })
        {
            var stateful = methods.Single(method => method.Identifier.ValueText.StartsWith("LuminIntercept_" + type + "_", StringComparison.Ordinal) &&
                method.ParameterList.Parameters[0].Type!.ToString() == "ReadOnlySpan<byte>");
            if (!SpanReadBody(output, stateful).ToString().Contains("LuminPackReaderOptionalState.Lease", StringComparison.Ordinal))
                throw new InvalidOperationException(type + " lost its binary operation state.");
        }

        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        if (diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error) || !emitted.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(emitted.Diagnostics)
                .Where(item => item.Severity == DiagnosticSeverity.Error)));
        Assembly.Load(image.ToArray()).GetType("Cases")!.GetMethod("Run")!.Invoke(null, null);
        Console.WriteLine("Passed binary root entry shapes and collection read inlining boundaries.");
    }

    /// <summary>Checks where ordinary binary span roots separate the null marker from the main reader.</summary>
    /// <param name="compilation">The generated compilation, including shared document bodies.</param>
    /// <param name="interceptors">The generated interceptor method declarations.</param>
    private static void VerifyNullReadBoundaries(Compilation compilation, MethodDeclarationSyntax[] interceptors)
    {
        foreach (var (type, outlined) in new[]
        {
            ("ReadBoundaryCell", false), ("TextReadRoot", false), ("WideReadRecord", false), ("SplitReadRecord", true),
            ("PlainGraph", true), ("UnionReadGraph", true), ("LimitedReadCell", false),
        })
        {
            var reads = interceptors.Where(method => method.Identifier.ValueText.StartsWith("LuminIntercept_" + type + "_", StringComparison.Ordinal) &&
                method.ParameterList.Parameters[0].Type?.ToString() == "ReadOnlySpan<byte>").ToArray();
            if (reads.Length == 0)
                throw new InvalidOperationException(type + " did not emit a binary span read.");
            foreach (var entry in reads)
            {
                var read = SpanReadBody(compilation, entry);
                if (read.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
                    .Any(local => local.Identifier.ValueText == "ReadNonNull") != outlined)
                    throw new InvalidOperationException(type + " has the wrong binary null read boundary.");

                var model = compilation.GetSemanticModel(read.SyntaxTree);
                var checks = read.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                    call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "CheckInput" &&
                    model.GetSymbolInfo(call).Symbol?.ContainingType.ToDisplayString() == "LuminPack.Security.LuminPackInputPolicy").ToArray();
                var body = read.ParameterList.Parameters.Count == 1 ? read.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
                    .Single(local => local.Identifier.ValueText == "ReadValue").Body : read.Body;
                if (checks.Length != 1 || body?.Statements.FirstOrDefault() is not ExpressionStatementSyntax first ||
                    first.Expression != checks[0])
                    throw new InvalidOperationException(type + " did not check the span input limit once before reading.");
            }
        }
    }

    /// <summary>Follows the compiler-bound shared document call when the interceptor forwards its span reader.</summary>
    /// <param name="compilation">The generated compilation.</param>
    /// <param name="entry">The closed span interceptor.</param>
    /// <returns>The declaration that implements the document boundary.</returns>
    private static MethodDeclarationSyntax SpanReadBody(Compilation compilation, MethodDeclarationSyntax entry) =>
        entry.ExpressionBody?.Expression is InvocationExpressionSyntax forwarding &&
        compilation.GetSemanticModel(entry.SyntaxTree).GetSymbolInfo(forwarding).Symbol is IMethodSymbol target &&
        target.Name.StartsWith("DocumentDeserializeSpan", StringComparison.Ordinal) &&
        target.OriginalDefinition.DeclaringSyntaxReferences.Single().GetSyntax() is MethodDeclarationSyntax document
            ? document : entry;

    /// <summary>Checks the inlining flags on the published binary collection bodies themselves.</summary>
    /// <param name="compilation">The generated compilation for resolving shared owners.</param>
    /// <param name="declarations">The generated Next method declarations.</param>
    private static void VerifyCollectionReadBoundaries(Compilation compilation, MethodDeclarationSyntax[] declarations)
    {
        foreach (string expectedType in new[] { "IList<int>", "ICollection<int>", "IReadOnlyList<int>", "List<ReadBoundaryCell>", "List<int>" })
        {
            // A closed write can leave the read on a shared generic owner. Resolve the actual target
            // of the typed forwarding method so a different List<T> reader cannot satisfy this check.
            var roots = declarations.Where(method => (method.Identifier.ValueText is "Read" or "RootRead") &&
                method.ParameterList.Parameters.Count == 2 &&
                method.ParameterList.Parameters[0].Type?.ToString().EndsWith("LuminPackReader", StringComparison.Ordinal) == true &&
                method.ParameterList.Parameters[1].Type?.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any(name =>
                    name.ToString().Replace("global::", "", StringComparison.Ordinal) == expectedType) == true)
                .Select(method => method.ExpressionBody?.Expression is InvocationExpressionSyntax invocation &&
                    compilation.GetSemanticModel(method.SyntaxTree).GetSymbolInfo(invocation).Symbol is IMethodSymbol target &&
                    target.OriginalDefinition.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is MethodDeclarationSyntax body
                        ? body : method)
                .Where(method => method.Identifier.ValueText is "Read" or "RootRead" &&
                    (expectedType == "List<int>"
                        ? method.TypeParameterList is null && method.ExpressionBody?.Expression is InvocationExpressionSyntax direct &&
                            compilation.GetSemanticModel(method.SyntaxTree).GetSymbolInfo(direct).Symbol is IMethodSymbol
                            {
                                Name: "ReadRawList", TypeArguments: [{ SpecialType: SpecialType.System_Int32 }]
                            } helper && helper.ContainingType.ToDisplayString() == "LuminPack.Core.LuminPackReader"
                        : method.Body?.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                            call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "ReadLength") == true))
                .DistinctBy(method => (method.SyntaxTree, method.Span))
                .ToArray();
            if (roots.Length != 1)
                throw new InvalidOperationException("Expected one binary read body for " + expectedType + ", found " + roots.Length + ".");
            string attributes = roots[0].AttributeLists.ToString();
            // Scalar interfaces inline the checked run. The class reader keeps its independent window and fallback.
            string expectedHint = expectedType == "List<ReadBoundaryCell>" ? "NoInlining" : "AggressiveInlining";
            if (!attributes.Contains(expectedHint, StringComparison.Ordinal) || attributes.Contains("AggressiveOptimization", StringComparison.Ordinal))
                throw new InvalidOperationException(expectedType + " did not retain the expected binary read JIT boundary.");
            if (expectedType == "List<int>")
            {
                var reader = typeof(LuminPack.Core.LuminPackReader).GetMethod(nameof(LuminPack.Core.LuminPackReader.ReadRawList))!;
                if ((reader.MethodImplementationFlags & (MethodImplAttributes.AggressiveInlining | MethodImplAttributes.NoInlining)) !=
                    MethodImplAttributes.AggressiveInlining)
                    throw new InvalidOperationException("The native list reader lost its inlining boundary.");
            }
            if (expectedType == "List<ReadBoundaryCell>")
            {
                string body = roots[0].Body!.ToString();
                int check = body.IndexOf("reader.EnsureReadable(remaining)", StringComparison.Ordinal);
                int access = body.IndexOf("ref reader.Cursor", StringComparison.Ordinal);
                int limit = body.IndexOf("ref byte lastStart", StringComparison.Ordinal);
                int stop = body.IndexOf("IsAddressGreaterThan(ref start, ref lastStart)", StringComparison.Ordinal);
                int count = body.IndexOf("ByteOffset(ref source, ref start)", StringComparison.Ordinal);
                int complete = body.IndexOf("reader.Advance(consumed)", StringComparison.Ordinal);
                int suffix = body.IndexOf("static void ReadSuffix(", StringComparison.Ordinal);
                int local = body.IndexOf("var loopReader = reader", StringComparison.Ordinal);
                int advance = body.IndexOf("loopReader.Advance(consumed)", StringComparison.Ordinal);
                int fallback = body.IndexOf("ReadBoundaryCellReader.ReadElement(", StringComparison.Ordinal);
                if (check < 0 || access <= check || limit <= access || stop <= limit || count <= stop || complete <= count ||
                    suffix <= complete || local <= suffix ||
                    advance <= local || fallback <= advance)
                    throw new InvalidOperationException("A fixed list lost its checked record window or single-marker fallback.");
            }
        }
    }
}
