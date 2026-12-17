using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks publication boundaries of externally registered Union operations.</summary>
public sealed class UnionRegistrationBoundaryTest
{
#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Switches from fixed cases to a growing registered formatter at a committed boundary.</summary>
    [Fact]
    public void RegisteredCaseResumesAfterFixedAndNullElements()
    {
        LuminPackSerializer.Register<RegistrationAuditRoot, ExternalCase>(101, WriteExternal, ReadExternal, WriteJson, ReadJson);
        var first = new RegistrationAuditCase { Number = 73 };
        var last = new RegistrationAuditCase { Number = 91 };
        var external = new ExternalCase { Number = 314 };
        RegistrationAuditRoot?[] items = [first, null, external, last, null];
        var list = items.ToList();
        byte[] payload = LuminPackSerializer.Serialize(items);
        Assert.Equal(LuminPackSerializer.Serialize(list), payload);
        Assert.Equal(sizeof(int) + 8 + 4 + 9 + 8 + 4, payload.Length);
        RegistrationAuditRoot?[]? restored = null;
        LuminPackSerializer.Deserialize(payload, ref restored);
        Assert.Collection(restored!,
            item => Assert.Equal(73, Assert.IsType<RegistrationAuditCase>(item).Number),
            item => Assert.Null(item),
            item => Assert.Equal(314, Assert.IsType<ExternalCase>(item).Number),
            item => Assert.Equal(91, Assert.IsType<RegistrationAuditCase>(item).Number),
            item => Assert.Null(item));
        LuminPackSerializer.Deserialize(payload, ref list);
        Assert.Equal(314, Assert.IsType<ExternalCase>(list[2]).Number);
        Assert.Equal(91, Assert.IsType<RegistrationAuditCase>(list[3]).Number);

        var map = new Dictionary<int, RegistrationAuditRoot?>
        {
            [11] = first, [12] = null, [13] = external, [14] = last
        };
        byte[] mapBytes = LuminPackSerializer.Serialize(map);
        Assert.Equal(sizeof(int) + 4 * sizeof(int) + 8 + 4 + 9 + 8, mapBytes.Length);
        Dictionary<int, RegistrationAuditRoot?>? copy = null;
        LuminPackSerializer.Deserialize(mapBytes, ref copy);
        Assert.Equal(73, Assert.IsType<RegistrationAuditCase>(copy![11]).Number);
        Assert.Null(copy[12]);
        Assert.Equal(314, Assert.IsType<ExternalCase>(copy[13]).Number);
        Assert.Equal(91, Assert.IsType<RegistrationAuditCase>(copy[14]).Number);
        Assert.Equal(mapBytes, LuminPackSerializer.Serialize(copy));

        var externalFirst = new Dictionary<int, RegistrationAuditRoot?> { [1] = external, [2] = last };
        byte[] firstBytes = LuminPackSerializer.Serialize(externalFirst);
        Assert.Equal(sizeof(int) + 2 * sizeof(int) + 9 + 8, firstBytes.Length);
        LuminPackSerializer.Deserialize(firstBytes, ref copy);
        Assert.Equal(314, Assert.IsType<ExternalCase>(copy![1]).Number);
        Assert.Equal(91, Assert.IsType<RegistrationAuditCase>(copy[2]).Number);

        // Removing an already written key leaves a hole without necessarily incrementing the dictionary version.
        external.OnWrite = () => map.Remove(11);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Serialize(map));
        external.OnWrite = null;

        // A pre-existing hole forces enumeration even on runtimes that support the dense dictionary view.
        var sparse = new Dictionary<int, RegistrationAuditRoot?>
        {
            [0] = null, [11] = first, [12] = null, [13] = external, [14] = last
        };
        Assert.True(sparse.Remove(0));
        Assert.Equal(mapBytes, LuminPackSerializer.Serialize(sparse));
        external.OnWrite = () => sparse.Remove(11);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Serialize(sparse));
        external.OnWrite = () => sparse.Remove(14);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Serialize(sparse));
        external.OnWrite = null;

        RegistrationAuditRoot value = external;
        byte[] single = LuminPackSerializer.Serialize(value);
        value = first;
        Assert.NotNull(Record.Exception(() => LuminPackSerializer.Deserialize(single.AsSpan(0, single.Length - 1), ref value)));
        Assert.Same(first, value);
    }

    private sealed class ExternalCase : RegistrationAuditRoot
    {
        internal int Number;
        internal Action? OnWrite;
    }

    /// <summary>Writes the narrow registration tag and a fixed payload after the registration sentinel.</summary>
    /// <param name="writer">The writer positioned after the sentinel.</param>
    /// <param name="value">The registered case.</param>
    private static void WriteExternal(ref LuminPackWriter writer, ref RegistrationAuditRoot value)
    {
        ((ExternalCase)value).OnWrite?.Invoke();
        writer.EnsureAdditionalCapacity(1 + sizeof(int));
        writer.WriteUnionHeader(101);
        writer.Write(((ExternalCase)value).Number);
    }

    /// <summary>Assigns the new case before a possibly failing read to test delayed publication.</summary>
    /// <param name="reader">The reader positioned after the narrow tag.</param>
    /// <param name="value">The local case receiving the payload.</param>
    private static void ReadExternal(ref LuminPackReader reader, ref RegistrationAuditRoot value)
    {
        var item = new ExternalCase();
        value = item;
        reader.Read(ref item.Number);
    }
#endif

    /// <summary>Checks that a conflict in a reservation batch leaves all earlier tags available.</summary>
    [Fact]
    public void ConflictingReservationDoesNotKeepAnEarlierTag()
    {
        LuminPackUnionFormatter<RegistrationAuditRoot>.Register<ReservationCase<int>>(500, Write, Read, WriteJson, ReadJson);
        Assert.True(LuminPackUnionFormatter<RegistrationAuditRoot>.ReserveTags([501]));
        Assert.Throws<ArgumentException>(() => LuminPackUnionFormatter<RegistrationAuditRoot>.ReserveTags([501, 502, 502, 500]));
        LuminPackUnionFormatter<RegistrationAuditRoot>.Register<ReservationCase<long>>(502, Write, Read, WriteJson, ReadJson);
        Assert.True(LuminPackUnionFormatter<RegistrationAuditRoot>.TryGetFormatter(500, out var original));
        Assert.Equal(500, original.Tag);
        Assert.True(LuminPackUnionFormatter<RegistrationAuditRoot>.TryGetFormatter(502, out var retried));
        Assert.Equal(502, retried.Tag);
        Assert.Throws<ArgumentException>(() =>
            LuminPackUnionFormatter<RegistrationAuditRoot>.Register<ReservationCase<byte>>(501, Write, Read, WriteJson, ReadJson));
    }

    private sealed class ReservationCase<T> : RegistrationAuditRoot { }

    /// <summary>Rejects invalid registration metadata and preserves the first complete valid entry.</summary>
    [Fact]
    public void InvalidRegistrationsDoNotPublishEntries()
    {
        // Root the concrete Union operation independently of its external registrations.
        RegistrationAuditRoot? root = null;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(root), ref root);
        Assert.Null(root);
        Assert.Throws<ArgumentException>(() => Register(-1));
        Assert.Throws<ArgumentException>(() => Register(65536));
        Assert.Throws<ArgumentException>(() => Register(1));
#if LUMINPACK_NEXT_GENERATOR
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Register<RegistrationAuditRoot, string>(78, Write, Read, WriteJson, ReadJson));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Register<RegistrationAuditRoot, RegistrationAuditCase>(78, null!, Read, WriteJson, ReadJson));
        Assert.False(global::LuminPack.Code.LuminPackUnionFormatter<RegistrationAuditRoot>.TryGetFormatter(78, out _));
        Register(77);
        Assert.Throws<ArgumentException>(() => Register(77));
        Assert.True(global::LuminPack.Code.LuminPackUnionFormatter<RegistrationAuditRoot>.TryGetFormatter(77, out LuminPackFormatter entry));
#else
        Assert.Throws<ArgumentException>(() => RegistrationAuditRoot.Register<string>(78, Write, Read, WriteJson, ReadJson));
        Assert.Throws<ArgumentException>(() => RegistrationAuditRoot.Register<RegistrationAuditCase>(78, null, Read, WriteJson, ReadJson));
        Assert.False(RegistrationAuditRoot.TryGetRegisteredFormatter(78, out _));
        Register(77);
        Assert.Throws<ArgumentException>(() => Register(77));
        Assert.True(RegistrationAuditRoot.TryGetRegisteredFormatter(77, out LuminPackFormatter entry));
#endif
        Assert.Equal(77, entry.Tag);
        Assert.NotNull(entry.WriteValue);
        Assert.NotNull(entry.ReadValue);
        Assert.NotNull(entry.WriteValueJson);
        Assert.NotNull(entry.ReadValueJson);
    }

    /// <summary>Submits one complete delegate registration for a compatible member.</summary>
    /// <param name="tag">The proposed wire tag.</param>
#if LUMINPACK_NEXT_GENERATOR
    private static void Register(int tag) => LuminPackSerializer.Register<RegistrationAuditRoot, RegistrationAuditCase>(tag, Write, Read, WriteJson, ReadJson);
#else
    private static void Register(int tag) => RegistrationAuditRoot.Register<RegistrationAuditCase>(tag, Write, Read, WriteJson, ReadJson);
#endif

    /// <summary>Provides the binary write signature without invoking the callback.</summary>
    /// <param name="writer">The supplied writer.</param>
    /// <param name="value">The supplied root.</param>
    private static void Write(ref LuminPackWriter writer, ref RegistrationAuditRoot value) { }
    /// <summary>Provides the binary read signature without invoking the callback.</summary>
    /// <param name="reader">The supplied reader.</param>
    /// <param name="value">The supplied root storage.</param>
    private static void Read(ref LuminPackReader reader, ref RegistrationAuditRoot value) { }
    /// <summary>Provides the JSON write signature without invoking the callback.</summary>
    /// <param name="writer">The supplied writer.</param>
    /// <param name="value">The supplied root.</param>
    private static void WriteJson(ref LuminPackJsonWriter writer, ref RegistrationAuditRoot value) { }
    /// <summary>Provides the JSON read signature without invoking the callback.</summary>
    /// <param name="reader">The supplied reader.</param>
    /// <param name="value">The supplied root storage.</param>
    private static void ReadJson(ref LuminPackJsonReader reader, ref RegistrationAuditRoot value) { }
}

/// <summary>Supplies a root with one statically reserved tag.</summary>
[LuminPackable]
[LuminPackUnion(1, typeof(RegistrationAuditCase))]
public abstract partial class RegistrationAuditRoot { }

/// <summary>Supplies a compatible statically generated member.</summary>
[LuminPackable]
public sealed partial class RegistrationAuditCase : RegistrationAuditRoot
{
    /// <summary>Stores a fixed binary field.</summary>
    public int Number;
}
