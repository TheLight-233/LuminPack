#if NET8_0_OR_GREATER
using LuminPack;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks allocating and retained records with fixed fields around one nullable string.</summary>
public sealed class CompoundTextAllocationTest
{
    /// <summary>Verifies each field independently at both ends and in the middle of a record.</summary>
    [Fact]
    public void CompleteRecordsMatchIndependentFields()
    {
        const int prefix = -1103;
        const long suffix = -987654321012345678;
        var id = new Guid("22be44c5-af1b-4aa4-936b-0209cb30d95a");
        var stamp = new DateTime(638490012345678901, DateTimeKind.Utc);
        var first = BitConverter.GetBytes(prefix).Concat(id.ToByteArray());
        var last = BitConverter.GetBytes(suffix).Concat(LuminPackSerializer.Serialize(stamp));
        foreach (string? text in new[] { null, "", "a", "t\u00e9st", new string('z', 17), new string('\u00ff', 65),
                     "x\ud800", "\u6c34\u58f0", new string('a', 70_000), new string('\u0100', 40_000) })
        {
            byte[] record = LuminPackSerializer.Serialize(text);
            byte[] fields = first.Concat(record).Concat(last).ToArray();
            var value = (prefix, id, text, suffix, stamp);
            Assert.Equal(fields, LuminPackSerializer.Serialize(value));
            Assert.Equal(fields.Prepend((byte)5).ToArray(), LuminPackSerializer.Serialize(Tuple.Create(prefix, id, text, suffix, stamp)));
            Assert.Equal(record.Concat(BitConverter.GetBytes(suffix)).ToArray(), LuminPackSerializer.Serialize(KeyValuePair.Create(text, suffix)));
            Assert.Equal(BitConverter.GetBytes(prefix).Concat(record).ToArray(), LuminPackSerializer.Serialize(KeyValuePair.Create(prefix, text)));
            Assert.Equal(record, LuminPackSerializer.Serialize(ValueTuple.Create(text)));
        }
        Assert.Equal(new byte[] { 255 }, LuminPackSerializer.Serialize((Tuple<int, string, bool>?)null));
    }

    /// <summary>Compares grown windows and the independent root serializer across compact and raw records.</summary>
    [Fact]
    public void WriterResumesAfterCrossingTheWindow()
    {
        var values = Enumerable.Range(0, 2_100).Select(i => (i, (i % 7) switch
        {
            0 => null,
            1 => "",
            2 => new string('\u00e9', 31),
            3 => new string('\u4e2d', 257),
            4 when i == 4 => new string('w', 100_000),
            _ => "item-" + i
        }, (i & 1) == 0)).ToArray();
        byte[] expected = BitConverter.GetBytes(values.Length).Concat(values.SelectMany(item =>
            BitConverter.GetBytes(item.i).Concat(LuminPackSerializer.Serialize(item.Item2)).Append(item.Item3 ? (byte)1 : (byte)0))).ToArray();
        using var writer = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(values, writer);
        Assert.True(writer.GetSpan().SequenceEqual(expected));
        Assert.Equal(expected, LuminPackSerializer.Serialize(values));
        (int, string?, bool)[]? decoded = null;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(expected, ref decoded));
        Assert.Equal(values, decoded);
    }

    /// <summary>Ensures the public generator helper validates its ranges before publishing an array.</summary>
    [Fact]
    public void InvalidWidthsAreRejectedAndReservedBytesAreClear()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminPackWriter.AllocateUtf16Field("x", -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LuminPackWriter.AllocateUtf16Field(null, 0, -1));
        Assert.Throws<OverflowException>(() => LuminPackWriter.AllocateUtf16Field("", int.MaxValue, 0));
        Assert.Throws<OverflowException>(() => LuminPackWriter.AllocateUtf16Field("a", 0, int.MaxValue - 4));
        Assert.Throws<OverflowException>(() => LuminPackWriter.AllocateUtf16Field("\u4e2d", int.MaxValue - 5, 0));
        Assert.Equal(new byte[5].Concat(LuminPackSerializer.Serialize("abc")).Concat(new byte[7]).ToArray(),
            LuminPackWriter.AllocateUtf16Field("abc", 5, 7));
    }
}
#endif
