using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the binary timestamp contract independently of private CLR field order and padding.</summary>
public sealed class DateTimeOffsetWireTest
{
    private static readonly DateTimeOffset[] Values =
    {
        DateTimeOffset.MinValue, DateTimeOffset.MaxValue,
        DateTimeOffset.MinValue.ToOffset(TimeSpan.FromHours(14)),
        DateTimeOffset.MaxValue.ToOffset(TimeSpan.FromHours(-14)),
        new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.FromMinutes(-210)).AddTicks(1234567),
        new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.FromMinutes(345)).AddTicks(7654321)
    };

    /// <summary>Builds the count and timestamp pairs without calling the serializer.</summary>
    /// <param name="values">The expected enumeration order.</param>
    /// <returns>The exact little-endian collection bytes.</returns>
    internal static byte[] CollectionBytes(DateTimeOffset[] values)
    {
        byte[] bytes = new byte[4 + 10 * values.Length];
        WireBytes.WriteInt32LittleEndian(bytes, values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            WireBytes.WriteInt64LittleEndian(bytes.AsSpan(4 + 10 * i), values[i].UtcTicks);
            WireBytes.WriteInt16LittleEndian(bytes.AsSpan(12 + 10 * i), (short)values[i].Offset.TotalMinutes);
        }
        return bytes;
    }

    /// <summary>Exercises concrete and registered roots, framed values and both ends of the valid clock range.</summary>
    [Fact]
    public void ScalarAndNullablePreserveExactOffset()
    {
        foreach (var value in Values)
        {
            var bytes = CollectionBytes([value])[4..];
            Assert.Equal(bytes, LuminPackSerializer.Serialize(value));
            Assert.Equal(bytes, Write(value));
            Assert.True(value.EqualsExact(Read<DateTimeOffset>(bytes)));
            DateTimeOffset result = default;
            Assert.Equal(10, LuminPackSerializer.Deserialize(bytes, ref result));
            Assert.True(value.EqualsExact(result));
            var nullable = LuminPackSerializer.Serialize((DateTimeOffset?)value);
            Assert.Equal(11, nullable.Length);
            Assert.Equal(bytes, nullable[1..]);
            DateTimeOffset? copy = null;
            Assert.Equal(11, LuminPackSerializer.Deserialize(nullable, ref copy));
            Assert.True(copy.HasValue && value.EqualsExact(copy.Value));
        }

        static byte[] Write<T>(T value) => LuminPackSerializer.Serialize(value);
        static T Read<T>(byte[] bytes) => LuminPackSerializer.Deserialize<T>(bytes);
    }

    /// <summary>Checks complete block validation and overlapping in-place expansion into a retained array.</summary>
    [Fact]
    public void ContiguousRecordsPreserveSlots()
    {
        var values = Enumerable.Range(0, 97).Select(i => Values[i % Values.Length]).ToArray();
        var bytes = CollectionBytes(values);
        Assert.Equal(bytes, LuminPackSerializer.Serialize(values));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(values.ToList()));
        Assert.Equal(LuminPackSerializer.BinaryHash<DateTimeOffset[]>(bytes),
            LuminPackSerializer.BinaryHash<List<DateTimeOffset>>(LuminPackSerializer.Serialize(values.ToList())));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<DateTimeOffset[]>(bytes[..^1]));
        var destination = new DateTimeOffset[values.Length];
        var original = destination;
        var window = MemoryMarshal.AsBytes(destination.AsSpan())[..bytes.Length];
        bytes.CopyTo(window);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(window, ref destination));
        Assert.Same(original, destination);
        for (int i = 0; i < values.Length; i++)
            Assert.True(values[i].EqualsExact(destination[i]));
        var truncated = bytes[..^1];
        Array.Fill(original, Values[4]);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(truncated, ref destination));
        Assert.All(original, item => Assert.True(item.EqualsExact(Values[4])));
    }

    /// <summary>Round-trips every offset in the fast interval and at the nearest legal clock boundaries.</summary>
    [Fact]
    public void AllOffsetMinutesPreserveBothClocks()
    {
        const long margin = 840 * TimeSpan.TicksPerMinute;
        long max = DateTime.MaxValue.Ticks;
        for (short minutes = -840; minutes <= 840; minutes++)
        {
            var offset = TimeSpan.FromMinutes(minutes);
            foreach (long utc in new[] { Math.Max(0, -offset.Ticks), margin, max - margin, Math.Min(max, max - offset.Ticks) })
            {
                var value = new DateTimeOffset(utc + offset.Ticks, offset);
                var record = new byte[11];
                WireBytes.WriteInt64LittleEndian(record, utc);
                WireBytes.WriteInt16LittleEndian(record.AsSpan(8), minutes);
                DateTimeOffset decoded = default;
                Assert.Equal(10, LuminPackSerializer.Deserialize(record.AsSpan(), ref decoded));
                Assert.True(value.EqualsExact(decoded));
                Assert.Equal(record[..10], LuminPackSerializer.Serialize(decoded));
                Assert.True(value.EqualsExact(LuminPackSerializer.Deserialize<DateTimeOffset>(record.AsSpan(0, 10))));
            }
        }
    }

    /// <summary>Rejects impossible clocks and offsets before assigning a timestamp or advancing past a short record.</summary>
    [Fact]
    public void InvalidTimestampsAreRejected()
    {
        long max = DateTime.MaxValue.Ticks;
        DateTimeOffset result = Values[4];
        foreach (var (ticks, minutes) in new (long, short)[] { (-1, 0), (max + 1, 0), (0, -1), (max, 1),
                     (long.MaxValue, 840), (TimeSpan.TicksPerDay, -841), (TimeSpan.TicksPerDay, 841) })
        {
            var bytes = new byte[10];
            WireBytes.WriteInt64LittleEndian(bytes, ticks);
            WireBytes.WriteInt16LittleEndian(bytes.AsSpan(8), minutes);
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref result));
            Assert.True(result.EqualsExact(Values[4]));
            var array = CollectionBytes([Values[0]]);
            bytes.CopyTo(array, 4);
            DateTimeOffset[] target = [];
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(array, ref target));
        }
        for (int n = 0; n < 10; n++)
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(new byte[n], ref result));
        Assert.True(result.EqualsExact(Values[4]));
    }

    /// <summary>Verifies that version descriptors and rectangular payloads use the converted width.</summary>
    [Fact]
    public void VersionAndMatrixUseThePortableWidth()
    {
        var value = Values[4];
        var record = new VersionedTimestamp { Value = value, Tag = 42 };
        byte[] bytes = LuminPackSerializer.Serialize(record);
        var result = new VersionedTimestamp();
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref result));
        Assert.True(value.EqualsExact(result.Value));
        Assert.Equal(record.Tag, result.Tag);
        var matrix = new DateTimeOffset[,] { { value, Values[5] } };
        byte[] wire = LuminPackSerializer.Serialize(matrix);
        Assert.Equal(CollectionBytes([value, Values[5]]), wire[9..]);
        var copy = new DateTimeOffset[1, 2];
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref copy));
        Assert.True(value.EqualsExact(copy[0, 0]));
        Assert.True(Values[5].EqualsExact(copy[0, 1]));
    }

    /// <summary>Verifies the same leaf in class records, packed and tagged aggregates, pairs and tuples.</summary>
    [Fact]
    public void EnclosingStorageUsesTheTimestampCodec()
    {
        var value = Values[4];
        var bytes = CollectionBytes([value])[4..];
        byte[] expected = [42, .. bytes];
        var inner = new TimestampField { Tag = 42, Value = value };
        Assert.Equal(expected, LuminPackSerializer.Serialize(inner));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new PackedTimestampField { Inner = inner }));
        Assert.Equal(expected, LuminPackSerializer.Serialize(((byte)42, value)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(KeyValuePair.Create((byte)42, value)));
        Assert.Equal(expected, LuminPackSerializer.Serialize(new TimestampRecord { Tag = 42, Value = value })[1..]);
        byte[] block = [1, 0, 0, 0, .. expected];
        Assert.Equal(block, LuminPackSerializer.Serialize(new[] { inner }));
        Assert.Equal(block, LuminPackSerializer.Serialize(new[] { ((byte)42, value) }));
        Assert.Equal(block, LuminPackSerializer.Serialize(new[] { KeyValuePair.Create((byte)42, value) }));
        Assert.Equal(block, LuminPackSerializer.Serialize(new Dictionary<byte, DateTimeOffset> { [42] = value }));
        var copy = default(PackedTimestampField);
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(expected, ref copy));
        Assert.True(value.EqualsExact(copy.Inner.Value));
        var native = new NativeTimestampField { Value = value };
        Assert.Equal(MemoryMarshal.AsBytes(new[] { native }.AsSpan()).ToArray(), LuminPackSerializer.Serialize(native));
    }
}

[LuminPackable]
public partial struct TimestampField
{
    public byte Tag;
    public DateTimeOffset Value;
}

[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
public partial struct PackedTimestampField
{
    public TimestampField Inner;
}

[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Native)]
public partial struct NativeTimestampField
{
    public DateTimeOffset Value;
}

[LuminPackable]
public partial class TimestampRecord
{
    public byte Tag;
    public DateTimeOffset Value;
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public partial class VersionedTimestamp
{
    public DateTimeOffset Value;
    public int Tag;
}
