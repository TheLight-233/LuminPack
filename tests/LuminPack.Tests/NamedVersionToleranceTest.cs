#if LUMINPACK_NEXT_GENERATOR
using System.Buffers.Binary;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies named binary evolution, malformed framing and warmed graph reuse.</summary>
[Collection(nameof(RuntimeStateCollection))]
public class NamedVersionToleranceTest
{
    /// <summary>Compares reserved and growing field runs around a framed member and maps a reordered receiver.</summary>
    [Fact]
    public void TextAndNullableRunsPreserveDescriptorWidthsAndFraming()
    {
        CheckMixedRecord<LuminPackDefaultOptions>();
        CheckMixedRecord<LuminPackUtf16LengthOptions>();
        CheckMixedRecord<LuminPackUtf8LengthOptions>();
        CheckMixedRecord<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Exercises a full descriptor followed by direct, omitted and framed fields.</summary>
    /// <typeparam name="TOptions">The binary profile under test.</typeparam>
    private static void CheckMixedRecord<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        foreach (long? optional in new long?[] { null, long.MinValue })
        {
            var source = new MixedRecord
            {
                Name = new string('a', 63), Sequence = 11, Note = "b", Stamp = optional,
                Alias = null, Region = "east", Code = "\u4e2d", Values = [4, 9], Active = true,
                Kind = "final", Description = new string('\u03bb', 17)
            };
            byte[] bytes = LuminPackSerializer.Serialize<MixedRecord, TOptions>(source);
            if (typeof(TOptions) == typeof(LuminPackDefaultOptions) || typeof(TOptions) == typeof(LuminPackUtf16LengthOptions))
            {
                byte[] guarded = Enumerable.Repeat((byte)0xCC, bytes.Length + 2).ToArray();
                Span<byte> window = guarded.AsSpan(1, bytes.Length);
                var writer = new LuminPackWriter(ref window);
                LuminPackSerializer.Serialize<MixedRecord, TOptions>(ref writer, in source);
                Assert.Equal(bytes.Length, writer.Position);
                Assert.Equal(bytes, window.ToArray());
                Assert.Equal(0xCC, guarded[0]);
                Assert.Equal(0xCC, guarded[^1]);
            }

            var copy = new MixedRecord { Alias = "reset", Stamp = 42 };
            LuminPackSerializer.Deserialize<MixedRecord, TOptions>(bytes, ref copy);
            Assert.Equal(source.Stamp, copy.Stamp);
            Assert.Null(copy.Alias);
            Assert.Equal(source.Note, copy.Note);
            Assert.Equal(source.Region, copy.Region);
            Assert.Equal(source.Kind, copy.Kind);
            Assert.Equal(source.Description, copy.Description);
            var target = new MixedReordered { Sequence = 22, Stamp = 17 };
            LuminPackSerializer.Deserialize<MixedReordered, TOptions>(bytes, ref target);
            Assert.Equal(source.Sequence, target.Sequence);
            Assert.Equal(source.Stamp, target.Stamp);
            Assert.Equal(source.Name, target.Name);
            Assert.Equal(source.Code, target.Code);
            Assert.Equal(source.Values, target.Values);
            Assert.True(target.Active);
            Assert.Equal(source.Description, target.Description);
        }
    }

    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
    public sealed class MixedRecord
    {
        public string? Name;
        public int Sequence;
        public string? Note;
        public long? Stamp;
        public string? Alias;
        public string? Region;
        public string? Code;
        public List<int>? Values;
        public bool Active;
        public string? Kind;
        public string? Description;
    }

    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
    public sealed class MixedReordered
    {
        public string? Description;
        public long? Stamp;
        public List<int>? Values;
        public string? Name;
        public string? Code;
        public int Sequence;
        public bool Active;
    }

    /// <summary>Checks one completed receiver is retained when the caller's ref slot is also a serialized field.</summary>
    [Fact]
    public void AliasedCallerSlotKeepsOneCommitReceiver()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new CallerSlot { Number = 83 });
        var target = new CallerSlot { Number = 1 };
        target.Next = target;
        CallerSlot.Completed = null;
LuminPackSerializer.Deserialize(bytes, ref target.Next);
        Assert.Null(target.Next);
        Assert.Equal(83, target.Number);
        Assert.Same(target, CallerSlot.Completed);
    }

    /// <summary>Checks constant primitive length tables under every compiled profile and reordered schemas.</summary>
    [Fact]
    public void FixedTablesPreserveProfilesAndEvolution()
    {
        CheckFixedTable<LuminPackDefaultOptions>();
        CheckFixedTable<LuminPackUtf8TokenOptions>();
        CheckFixedTable<LuminPackUtf16LengthOptions>();
        CheckFixedTable<LuminPackUtf16TokenOptions>();
        CheckFixedTable<LuminPackUtf8VarIntOptions>();
        CheckFixedTable<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Exercises the constant-length prefix and the mapped fallback for one profile.</summary>
    /// <typeparam name="TOptions">The compiled binary profile.</typeparam>
    private static void CheckFixedTable<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        var source = new FixedRecord { Number = 7, Stamp = 11, Flag = FixedFlag.Enabled };
        byte[] bytes = LuminPackSerializer.Serialize<FixedRecord, TOptions>((FixedRecord)(source));
        var target = global::LuminPackUnitTest.ConcreteReads.Read<FixedRecord>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref FixedRecord concreteReadTarget) => LuminPackSerializer.Deserialize<FixedRecord, TOptions>(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(source.Number, target.Number);
        Assert.Equal(source.Stamp, target.Stamp);
        Assert.Equal(source.Flag, target.Flag);
        var original = target;
LuminPackSerializer.Deserialize<FixedRecord, TOptions>(bytes, ref target);
        Assert.Same(original, target);
        var evolved = global::LuminPackUnitTest.ConcreteReads.Read<FixedReordered>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref FixedReordered concreteReadTarget) => LuminPackSerializer.Deserialize<FixedReordered, TOptions>(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(source.Stamp, evolved.Stamp);
        Assert.Equal(source.Flag, evolved.Flag);
        Assert.Equal(0, evolved.Added);
        var restored = global::LuminPackUnitTest.ConcreteReads.Read<FixedRecord>(LuminPackSerializer.Serialize<FixedReordered, TOptions>((FixedReordered)(evolved)), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref FixedRecord concreteReadTarget) => LuminPackSerializer.Deserialize<FixedRecord, TOptions>(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(source.Stamp, restored.Stamp);
        Assert.Equal(0, restored.Number);
    }

    /// <summary>Checks nullable presence and both BCL values fit their declared fixed-width descriptors.</summary>
    [Fact]
    public void NullableFixedFieldsRetainTheirWidth()
    {
        var source = new NullableRecord { Amount = 2.5m };
        byte[] absent = LuminPackSerializer.Serialize(source);
        var value = new DateTime(638990000000000000, DateTimeKind.Utc);
        source.Timestamp = value;
        byte[] present = LuminPackSerializer.Serialize(source);
        Assert.Equal(9, absent[18]);
        Assert.Equal(16, absent[26]);
        Assert.Equal(absent.Length, present.Length);

        NullableRecord? target = null;
        Assert.Equal(present.Length, LuminPackSerializer.Deserialize(present, ref target));
        Assert.Equal(value.ToBinary(), target!.Timestamp!.Value.ToBinary());
        Assert.Equal(source.Amount, target.Amount);
        var reused = target;
        Assert.Equal(absent.Length, LuminPackSerializer.Deserialize(absent, ref target));
        Assert.Same(reused, target);
        Assert.Null(target!.Timestamp);
    }

    /// <summary>Checks arbitrary insertion, deletion, reordering and renaming in both directions.</summary>
    [Fact]
    public void FieldsEvolveWithoutOrderSlots()
    {
        var original = new Original { Id = 42, Removed = "skip", Name = "retained", Tail = 91 };
        byte[] bytes = LuminPackSerializer.Serialize(original);
        var current = global::LuminPackUnitTest.ConcreteReads.Read<Current>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Current concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(42, current.Id);
        Assert.Equal("retained", current.DisplayName);
        Assert.Equal(91, current.Tail);
        Assert.Null(current.Added);
        current.Added = [1, 2, 3];
        bytes = LuminPackSerializer.Serialize(current);
        var restored = global::LuminPackUnitTest.ConcreteReads.Read<Original>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Original concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(original.Id, restored.Id);
        Assert.Equal(original.Name, restored.Name);
        Assert.Equal(original.Tail, restored.Tail);
        Assert.Null(restored.Removed);
        Assert.Equal(251, bytes[0]);
        Assert.Equal(0x42, bytes[1]);
    }

    /// <summary>Checks aliases from multiple intermediate names and stable oldest-name writes.</summary>
    [Fact]
    public void RenameHistoryIsBidirectional()
    {
        var latest = global::LuminPackUnitTest.ConcreteReads.Read<Latest>(LuminPackSerializer.Serialize(new Intermediate { B = 17 }), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Latest concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(17, latest.C);
        Assert.Equal(17, global::LuminPackUnitTest.ConcreteReads.Read<Earliest>(LuminPackSerializer.Serialize(latest), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Earliest concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)).A);
        Assert.Equal(19, global::LuminPackUnitTest.ConcreteReads.Read<Latest>(LuminPackSerializer.Serialize(new Earliest { A = 19 }), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Latest concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)).C);
        var unicode = global::LuminPackUnitTest.ConcreteReads.Read<UnicodeCurrent>(LuminPackSerializer.Serialize(new UnicodeOriginal { @class = 23 }), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref UnicodeCurrent concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(23, unicode.Value);
    }

    /// <summary>Checks old names remain accepted by both JSON encodings while writes use the current name.</summary>
    [Fact]
    public void JsonAcceptsFormerNames()
    {
        Assert.Equal(41, global::LuminPackUnitTest.ConcreteReads.ReadJson<Latest>("{\"A\":41}", static (string concreteReadInput, ref Latest concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)).C);
        Assert.Equal(43, global::LuminPackUnitTest.ConcreteReads.ReadJson<Latest>("{\"B\":43}", static (string concreteReadInput, ref Latest concreteReadTarget) => LuminPackSerializer.DeserializeJson<Latest, LuminPackUtf16LengthOptions>(concreteReadInput, ref concreteReadTarget)).C);
        Assert.Equal("{\"C\":47}", LuminPackSerializer.SerializeJson(new Latest { C = 47 }));
    }

    /// <summary>Checks known nested fields, strings and collection elements retain their storage.</summary>
    [Fact]
    public void ExistingGraphRemainsAllocationFree()
    {
        CheckReuse<LuminPackDefaultOptions>();
        CheckReuse<LuminPackUtf8TokenOptions>();
        CheckReuse<LuminPackUtf16LengthOptions>();
        CheckReuse<LuminPackUtf16TokenOptions>();
    }

    /// <summary>Checks evolved metadata maps fields without allocating or replacing reusable children.</summary>
    [Fact]
    public void EvolvedGraphRemainsAllocationFree()
    {
        CheckEvolvedReuse<LuminPackDefaultOptions>();
        CheckEvolvedReuse<LuminPackUtf8TokenOptions>();
        CheckEvolvedReuse<LuminPackUtf16LengthOptions>();
        CheckEvolvedReuse<LuminPackUtf16TokenOptions>();
    }

    /// <summary>Checks the uncommon mapped path under one compiled profile.</summary>
    /// <typeparam name="TOptions">The binary string profile.</typeparam>
    private static void CheckEvolvedReuse<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        var source = new GraphBefore { Child = new() { Text = "child", Number = 29 }, Items = [new() { Text = "item", Number = 31 }], Removed = "skip" };
        var target = new GraphAfter { Child = new() { Text = new string("child".ToCharArray()) }, Items = [new() { Text = new string("item".ToCharArray()) }], Added = [1] };
        var child = target.Child;
        var items = target.Items;
        var item = items[0];
        var text = child.Text;
        byte[] bytes = LuminPackSerializer.Serialize<GraphBefore, TOptions>((GraphBefore)(source));
        for (int i = 0; i < 256; i++) LuminPackSerializer.Deserialize<GraphAfter, TOptions>(bytes, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) LuminPackSerializer.Deserialize<GraphAfter, TOptions>(bytes, ref target);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Same(child, target.Child);
        Assert.Same(items, target.Items);
        Assert.Same(item, target.Items[0]);
        Assert.Same(text, target.Child.Text);
        Assert.Equal(29, child.Number);
        Assert.Equal(31, item.Number);
        Assert.Null(target.Added);
    }

    /// <summary>Measures actual allocations and identities under one complete binary profile.</summary>
    /// <typeparam name="TOptions">The binary profile.</typeparam>
    private static void CheckReuse<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        var source = new Graph { Child = new() { Text = new string('c', 300), Number = 7 }, Items = [new() { Text = new string('i', 512), Number = 8 }] };
        var target = new Graph { Child = new() { Text = new string(source.Child.Text.ToCharArray()) }, Items = [new() { Text = new string(source.Items[0].Text.ToCharArray()) }] };
        byte[] bytes = LuminPackSerializer.Serialize<Graph, TOptions>((Graph)(source));
        var root = target;
        var child = target.Child;
        var list = target.Items;
        var item = list[0];
        var text = child.Text;
        for (int i = 0; i < 256; i++) LuminPackSerializer.Deserialize<Graph, TOptions>(bytes, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) LuminPackSerializer.Deserialize<Graph, TOptions>(bytes, ref target);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Same(root, target);
        Assert.Same(child, target.Child);
        Assert.Same(list, target.Items);
        Assert.Same(item, target.Items[0]);
        Assert.Same(text, target.Child.Text);
        Assert.Equal(7, child.Number);
        Assert.Equal(8, item.Number);
    }

    /// <summary>Checks absent fields clear reused values and unknown fields consume exactly their payload.</summary>
    [Fact]
    public void MissingMembersResetAndUnknownMembersAreSkipped()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Original { Id = 3, Name = "a", Removed = "unknown", Tail = 4 });
        var target = new Current { Added = [9] };
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Null(target.Added);
        byte[] joined = [.. bytes, .. LuminPackSerializer.Serialize(new Empty())];
        Empty? empty = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(joined, ref empty));
        Assert.NotNull(empty);
    }

    /// <summary>Checks matched fields reject incompatible types even when their widths are equal.</summary>
    [Fact]
    public void TypeChangesAreRejected()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Earliest { A = 123 });
        Assert.Throws<FormatException>(() => global::LuminPackUnitTest.ConcreteReads.Read<ChangedType>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref ChangedType concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)));
        // The default profile is the UTF-16 length profile, so a UTF-8 reader sees a different member contract.
        Assert.Throws<FormatException>(() => global::LuminPackUnitTest.ConcreteReads.Read<Earliest>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Earliest concreteReadTarget) => LuminPackSerializer.Deserialize<Earliest, LuminPackUtf8LengthOptions>(concreteReadInput, ref concreteReadTarget)));
        Assert.Throws<FormatException>(() => global::LuminPackUnitTest.ConcreteReads.Read<Latest>(LuminPackSerializer.Serialize(new TwoInts { A = 1, B = 2 }), static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Latest concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Checks private and public volatile members retain storage access semantics and aliases.</summary>
    [Fact]
    public void VolatileMembersUseTheirOriginalStorage()
    {
        var source = new VolatileMembers { Number = 59 };
        source.SetSecret(61);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var target = new VolatileMembers();
        var original = target;
LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(original, target);
        Assert.Equal(59, target.Number);
        Assert.Equal(61, target.ReadSecret());
        var fresh = global::LuminPackUnitTest.ConcreteReads.Read<VolatileMembers>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref VolatileMembers concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(61, fresh.ReadSecret());
    }

    /// <summary>Checks named reads preserve selected constructors, pool rent and callback timing during reuse.</summary>
    [Fact]
    public void ConstructionPoolingAndCallbacksArePreserved()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Earliest { A = 67 });
        Constructed.Calls = 0;
        Constructed.Completions = 0;
        var constructed = global::LuminPackUnitTest.ConcreteReads.Read<Constructed>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Constructed concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(67, constructed.Value);
        Assert.Equal(1, Constructed.Calls);
LuminPackSerializer.Deserialize(bytes, ref constructed);
        Assert.Equal(1, Constructed.Calls);
        Assert.Equal(2, Constructed.Completions);

        Pooled.Instance = new Pooled();
        Pooled.Rents = 0;
        var pooled = global::LuminPackUnitTest.ConcreteReads.Read<Pooled>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Pooled concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Same(Pooled.Instance, pooled);
        Assert.Equal(67, pooled.Value);
        Assert.Equal(1, Pooled.Rents);
LuminPackSerializer.Deserialize(bytes, ref pooled);
        Assert.Equal(1, Pooled.Rents);
LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(new Empty()), ref pooled);
        Assert.Equal(0, pooled.Value);
        Pooled.Instance = null!;
    }

    /// <summary>Checks instance callbacks on version-tolerant structs compile and run at each lifecycle boundary.</summary>
    [Fact]
    public void ValueTypeCallbacksArePreserved()
    {
        CallbackValue.Writes = 0;
        CallbackValue.Reads = 0;
        byte[] bytes = LuminPackSerializer.Serialize(new CallbackValue { Number = 71, Text = "callback" });
        var value = global::LuminPackUnitTest.ConcreteReads.Read<CallbackValue>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref CallbackValue concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(71, value.Number);
        Assert.Equal(2, CallbackValue.Writes);
        Assert.Equal(2, CallbackValue.Reads);
    }

    /// <summary>Checks generic field contracts use closed arguments and retain nested reusable storage.</summary>
    [Fact]
    public void GenericMembersKeepTheirCanonicalRepresentation()
    {
        var source = new Generic<Node> { Value = new() { Number = 31, Text = "generic" } };
        var target = new Generic<Node> { Value = new() };
        var child = target.Value;
        byte[] bytes = LuminPackSerializer.Serialize(source);
LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(child, target.Value);
        Assert.Equal(31, child.Number);
        Assert.Throws<FormatException>(() => global::LuminPackUnitTest.ConcreteReads.Read<Generic<string>>(bytes, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Generic<string> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Resolves repeated short headers against their active receiving model and scope.</summary>
    [Fact]
    public void ShortRecordsUseTheActiveReceivingMap()
    {
        byte[] full = LuminPackSerializer.Serialize(new Earliest { A = 5 });
        byte[] header = [251, (byte)(0x50 | default(LuminPackDefaultOptions).BinaryProfile), 0];
        byte[] bytes = [.. full, .. header, .. header, .. header, .. header];
        ReadOnlySpan<byte> input = bytes;
        using var state = new LuminPackReaderOptionalState();
        var reader = new LuminPackReader(ref input, state);
        var owner = new LuminPackVersionMapCache(UnknownSlot);
        var other = new LuminPackVersionMapCache(UnknownSlot);
        var emptySchema = LuminPackVersionRecord.ComputeSchema(default);
        var incoming = full.AsSpan(11, sizeof(ulong));
        var schema = LuminPackVersionRecord.ComputeSchema(incoming);
        var map = reader.ReadVersionRecord<LuminPackDefaultOptions>(emptySchema, default, owner).Map;
        Assert.NotNull(map);
        Assert.Equal(-1, map!.GetSlot(0));
        reader.Advance(sizeof(int));
        Assert.Same(map, reader.ReadVersionRecord<LuminPackDefaultOptions>(emptySchema, default, owner).Map);
        Assert.Null(reader.ReadVersionRecord<LuminPackDefaultOptions>(schema, incoming, other).Map);
        var otherMap = reader.ReadVersionRecord<LuminPackDefaultOptions>(emptySchema, default, other).Map;
        Assert.NotNull(otherMap);
        Assert.NotSame(map, otherMap);

        reader.RollbackVersionScope(0);
        int start = reader.Position;
        try
        {
            reader.ReadVersionRecord<LuminPackDefaultOptions>(emptySchema, default, owner);
            Assert.Fail("A discarded registration was still visible.");
        }
        catch (FormatException)
        {
            Assert.Equal(start, reader.Position);
        }

        static int UnknownSlot(uint nameKey, out ulong descriptor)
        {
            descriptor = 0;
            return -1;
        }
    }

    /// <summary>Rejects invalid forms, ordinals, widths and duplicate keys before publishing a fresh root.</summary>
    [Fact]
    public void MalformedRecordsAreRejected()
    {
        byte[] bytes = LuminPackSerializer.Serialize(new Earliest { A = 5 });
        foreach (byte form in new byte[] { 0x02, 0x03, 0x46, 0x4A, 0x62 })
        {
            var invalid = bytes.ToArray();
            invalid[1] = form;
            Earliest? target = null;
            Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(invalid, ref target));
            Assert.Null(target);
        }

        Earliest? missingSchema = null;
        Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(new byte[] { 251, 0x52, 0, 5, 0, 0, 0 }, ref missingSchema));
        Assert.Null(missingSchema);

        for (int length = 0; length < bytes.Length; length++)
        {
            byte[] truncated = bytes.AsSpan(0, length).ToArray();
            Earliest? target = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(truncated, ref target));
            Assert.Null(target);
        }

        const int tableStart = 11;
        foreach (byte width in new byte[] { 3, 5, 251, 252, 253 })
        {
            var invalid = bytes.ToArray();
            invalid[tableStart + 7] = width;
            ulong schema = LuminPackVersionRecord.ComputeSchema(invalid.AsSpan(tableStart, 8));
            BinaryPrimitives.WriteUInt64LittleEndian(invalid.AsSpan(3), schema);
            Earliest? target = null;
            Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(invalid, ref target));
            Assert.Null(target);
        }

        byte[] duplicate = LuminPackSerializer.Serialize(new TwoInts { A = 11, B = 13 });
        Array.Copy(duplicate, tableStart, duplicate, tableStart + 8, 4);
        ulong duplicateSchema = LuminPackVersionRecord.ComputeSchema(duplicate.AsSpan(tableStart, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(duplicate.AsSpan(3), duplicateSchema);
        TwoInts? duplicateTarget = null;
        Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(duplicate, ref duplicateTarget));
        Assert.Null(duplicateTarget);
    }

    /// <summary>Skips a string with each compiled codec and validates its full payload before publishing.</summary>
    [Fact]
    public void UnknownStringsUseTheirCompiledProfile()
    {
        CheckUnknownString<LuminPackUtf8LengthOptions>();
        CheckUnknownString<LuminPackUtf8TokenOptions>();
        CheckUnknownString<LuminPackUtf16LengthOptions>();
        CheckUnknownString<LuminPackUtf16TokenOptions>();
        CheckUnknownString<LuminPackUtf8VarIntOptions>();
        CheckUnknownString<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Reads a following fixed-width member after skipping the string record.</summary>
    /// <typeparam name="TOptions">The compiled binary string profile.</typeparam>
    private static void CheckUnknownString<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        foreach (string? text in new[] { null, "", "\u00E9\u4E2D\U0001F680" })
        {
            byte[] bytes = LuminPackSerializer.Serialize<RemovedString, TOptions>(new RemovedString { Text = text, A = 17 });
            Earliest? target = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<Earliest, TOptions>(bytes, ref target));
            Assert.Equal(17, target!.A);
        }

        byte[] malicious = LuminPackSerializer.Serialize<RemovedString, TOptions>(new RemovedString { Text = new string('x', 17) });
        Earliest? failed = null;
        byte[] truncated = malicious[..^5];
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<Earliest, TOptions>(truncated, ref failed));
        Assert.Null(failed);
    }

    /// <summary>Checks null and empty schemas have exact sizes and reset supplied reference storage.</summary>
    [Fact]
    public void EmptyAndNullRecordsRemainDistinct()
    {
        Assert.Equal(11, LuminPackSerializer.Serialize(new Empty()).Length);
        Empty? target = new();
        byte[] bytes = LuminPackSerializer.Serialize((Empty)null);
        Assert.Equal(new byte[] { 255 }, bytes);
        Assert.Equal(1, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Null(target);
    }

    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Original
    {
        public int Id;
        public string? Removed;
        public string? Name;
        public long Tail;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Current
    {
        public long Tail;
        public List<int>? Added;
        [LuminPackOldName("Name")] public string? DisplayName;
        public int Id;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Earliest { public int A; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class NullableRecord { public DateTime? Timestamp; public decimal Amount; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class RemovedString { public string? Text; public int A; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Intermediate { public int B; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Latest
    {
        [LuminPackOldName("A"), LuminPackOldName("B")] public int C;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class UnicodeOriginal
    {
        [LuminPackOldName("\u540D\u524D")] public int @class;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class UnicodeCurrent
    {
        [LuminPackOldName("\u540D\u524D"), LuminPackOldName("class")] public int Value;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class ChangedType { public float A; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class TwoInts { public int A; public int B; }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class VolatileMembers
    {
        public volatile int Number;
        [LuminPackInclude, LuminPackOldName("Secret")] private volatile int _secret;

        /// <summary>Sets the private volatile member used by the storage fixture.</summary>
        /// <param name="value">The stored number.</param>
        public void SetSecret(int value) => _secret = value;

        /// <summary>Reads the private volatile member through its original declaration.</summary>
        /// <returns>The stored number.</returns>
        public int ReadSecret() => _secret;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Empty { }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Constructed
    {
        public static int Calls;
        public static int Completions;
        [LuminPackOldName("A")] public int Value { get; }

        /// <summary>Records constructor selection and initializes the readonly property.</summary>
        /// <param name="value">The supplied property value.</param>
        [LuminPackConstructor]
        public Constructed(int value) { Value = value; Calls++; }

        /// <summary>Records completed reads on constructed and reused instances.</summary>
        [LuminPackOnDeserialized]
        public void Complete() => Completions++;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Pooled
    {
        public static Pooled Instance = null!;
        public static int Rents;
        [LuminPackOldName("A")] public int Value;

        /// <summary>Returns the shared fixture instance.</summary>
        /// <returns>The selected pooled instance.</returns>
        [LuminPackPoolRent]
        public static Pooled Rent() { Rents++; return Instance; }
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public struct CallbackValue
    {
        public static int Writes;
        public static int Reads;
        public int Number;
        public string? Text;

        /// <summary>Records entry to the struct write.</summary>
        [LuminPackOnSerializing]
        public void BeforeWrite() => Writes++;

        /// <summary>Records completion of the struct write.</summary>
        [LuminPackOnSerialized]
        public void AfterWrite() => Writes++;

        /// <summary>Records entry to the struct read.</summary>
        [LuminPackOnDeserializing]
        public void BeforeRead() => Reads++;

        /// <summary>Records completion of the struct read.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => Reads++;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Graph
    {
        public Node Child = new();
        public List<Node> Items = [];
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class GraphBefore
    {
        public Node Child = new();
        public List<Node> Items = [];
        public string? Removed;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class GraphAfter
    {
        public List<Node> Items = [];
        public List<int>? Added;
        public Node Child = new();
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Node
    {
        public string? Text;
        public int Number;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class CallerSlot
    {
        public static CallerSlot? Completed;
        public CallerSlot? Next;
        public int Number;

        /// <summary>Records the actual instance that completed the member commit.</summary>
        [LuminPackOnDeserialized]
        public void Complete() => Completed = this;
    }
    public enum FixedFlag : short { Disabled, Enabled }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class FixedRecord
    {
        public int Number;
        public long Stamp;
        public FixedFlag Flag;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class FixedReordered
    {
        public FixedFlag Flag;
        public int Added;
        public long Stamp;
    }
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed class Generic<T> { public T Value = default!; }
}
#endif
