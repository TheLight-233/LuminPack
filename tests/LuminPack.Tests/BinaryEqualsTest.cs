#if LUMINPACK_NEXT_GENERATOR
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks field-bit equality independently of gaps, layout tags and user equality implementations.</summary>
public class BinaryEqualsTest
{
    /// <summary>Serializes equal fields with distinct source padding and distinguishes every real data byte.</summary>
    [Fact]
    public void SingleModelSkipsOnlyPadding()
    {
        var items = new BinaryPadded[2];
        Span<byte> bytes = MemoryMarshal.AsBytes(items.AsSpan());
        Assert.Equal(24, bytes.Length);
        bytes[..12].Fill(0x42);
        bytes[12..].Fill(0xA5);
        for (int i = 0; i < items.Length; i++)
        {
            items[i].Kind = 1;
            items[i].Number = 2;
            items[i].Flag = 3;
        }
        byte[] left = LuminPackSerializer.Serialize(in items[0]);
        byte[] right = LuminPackSerializer.Serialize(in items[1]);
        Assert.False(left.AsSpan().SequenceEqual(right));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPadded>(left, right));
        Assert.True(left.AsSpan().SequenceEqual(bytes[..12]));
        Assert.True(right.AsSpan().SequenceEqual(bytes[12..]));
        for (int i = 0; i < left.Length; i++)
        {
            right[i] ^= 1;
            Assert.Equal(i is 1 or 2 or 3 or 9 or 10 or 11, LuminPackSerializer.BinaryEquals<BinaryPadded>(left, right));
            right[i] ^= 1;
        }
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded>(left[..^1], right[..^1]));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded>(bytes, bytes));
    }

    /// <summary>Checks nested native gaps, the declared explicit stride and multiple elements.</summary>
    [Fact]
    public void NativeNestedFieldsAndExplicitOffsets()
    {
        var values = new BinaryOuter[2];
        byte[] left = LuminPackSerializer.Serialize(values);
        byte[] right = LuminPackSerializer.Serialize(values.ToList());
        Assert.Equal(4 + 2 * 24, left.Length);
        for (int i = 4; i < left.Length; i++)
        {
            int offset = (i - 4) % 24;
            bool padding = offset is not (4 or 8 or 9 or 10 or 11 or 12 or 18 or 19);
            right[i] ^= 1;
            Assert.Equal(padding, LuminPackSerializer.BinaryEquals<BinaryOuter[]>(left, right));
            Assert.Equal(padding, LuminPackSerializer.BinaryEquals<List<BinaryOuter>>(right, left));
            right[i] ^= 1;
        }
        right[4] = 0xF2;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryOuter>(left.AsSpan(4, 24), right.AsSpan(4, 24)));
    }

    /// <summary>Compares each layout with itself and the other model, without converting the input.</summary>
    [Fact]
    public void TaggedBlocksCompareBothDirections()
    {
        var values = new[] { new BinaryVariant { Kind = 1, Number = 2 }, new BinaryVariant { Kind = 3, Number = 4 } };
        byte[] local = LuminPackSerializer.Serialize(values);
        byte[] wide = Convert.FromHexString("0200000001" + "01FFFFFFFFFFFFFF0200000000000000" + "03FFFFFFFFFFFFFF0400000000000000");
        byte[] narrow = Convert.FromHexString("0200000002" + "01EEEEEE0200000000000000" + "03EEEEEE0400000000000000");
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(local, wide));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(local, narrow));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(wide, narrow));
        Assert.True(LuminPackSerializer.BinaryEquals<List<BinaryVariant>>(narrow, wide));
        narrow[^1] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(wide, narrow));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(narrow, wide));
        byte[] single = LuminPackSerializer.Serialize(values[0]);
        Assert.Equal(9, single.Length);
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant>(single, single));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant>(single, wide.AsSpan(5, 16)));
    }

    /// <summary>Checks packed bytes and bitwise rather than floating-point equality.</summary>
    [Fact]
    public void PackedAndScalarBytesAreSignificant()
    {
        byte[] left = LuminPackSerializer.Serialize(new BinaryPacked[2]);
        byte[] right = left.ToArray();
        Assert.Equal(14, left.Length);
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPacked[]>(left, right));
        for (int i = 4; i < left.Length; i++)
        {
            right[i] ^= 1;
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryPacked[]>(left, right));
            right[i] ^= 1;
        }
        Assert.False(LuminPackSerializer.BinaryEquals<float>(BitConverter.GetBytes(0f), BitConverter.GetBytes(-0f)));
        Assert.False(LuminPackSerializer.BinaryEquals<int>(new byte[3], new byte[3]));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPacked>(left.AsSpan(4, 5), right.AsSpan(4, 5)));
    }

    /// <summary>Checks nullable storage padding, including the flag and the value of each slot.</summary>
    [Fact]
    public void NullableStorageIncludesPresenceBits()
    {
        byte[] left = LuminPackSerializer.Serialize(new int?[] { null, 2 });
        byte[] right = left.ToArray();
        right[5] ^= 1;
        right[13] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<int?[]>(left, right));
        right[12] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<int?[]>(left, right));
        right[12] ^= 1;
        right[16] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<int?[]>(left, right));
        byte[] wide = Convert.FromHexString("010000000101FFFFFFFFFFFFFF0200000000000000");
        byte[] narrow = Convert.FromHexString("010000000201EEEEEE0200000000000000");
        Assert.True(LuminPackSerializer.BinaryEquals<long?[]>(wide, narrow));
        narrow[5] = 0;
        Assert.False(LuminPackSerializer.BinaryEquals<long?[]>(wide, narrow));
    }

    /// <summary>Checks that a layout change can reorder fields without changing their values.</summary>
    [Fact]
    public void TaggedTupleMatchesByFieldOrder()
    {
        byte[] declared = Convert.FromHexString("010000000107FFFFFF0A000000");
        byte[] reordered = Convert.FromHexString("01000000020A00000007EEEEEE");
        Assert.True(LuminPackSerializer.BinaryEquals<(byte, int)[]>(declared, reordered));
        Assert.True(LuminPackSerializer.BinaryEquals<(byte, int)[]>(reordered, declared));
        reordered[9]++;
        Assert.False(LuminPackSerializer.BinaryEquals<(byte, int)[]>(declared, reordered));
    }

    /// <summary>Requires exact collection shape even when both inputs are malformed in the same way.</summary>
    [Fact]
    public void RequiresCompleteFraming()
    {
        byte[] missing = BitConverter.GetBytes(-1);
        byte[] empty = new byte[4];
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(missing, missing));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(empty, empty));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(missing, empty));
        foreach (byte[] bad in new[] { Array.Empty<byte>(), new byte[3], new byte[5], BitConverter.GetBytes(-2),
                     BitConverter.GetBytes(int.MaxValue), BitConverter.GetBytes(1), new byte[] { 1, 0, 0, 0, 1 } })
        {
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(bad, bad));
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded[]>(bad, bad));
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryPacked[]>(bad, bad));
        }
        var record = LuminPackSerializer.Serialize(new BinaryVariant[1]);
        for (int i = 0; i < record.Length; i++)
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(record, record.AsSpan(0, i)));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(record, record.Append((byte)0).ToArray()));
        record[4] = 0;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(record, record));
        record[4] = 255;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryVariant[]>(record, record));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.BinaryEquals<string>(empty, empty));
    }
}

/// <summary>Single-model storage with internal and trailing gaps and a backing field.</summary>
[LuminPackable]
public partial struct BinaryPadded
{
    public byte Kind;
    public int Number { get; set; }
    [LuminPackIgnore] public byte Flag;
}

/// <summary>Explicit nested storage with leading, intermediate and trailing padding.</summary>
[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Native)]
[StructLayout(LayoutKind.Explicit, Size = 24)]
public partial struct BinaryOuter
{
    [FieldOffset(4)] public BinaryPadded Value;
    [FieldOffset(18)] public ushort Code;
}

/// <summary>Multi-model storage with a packed standalone representation.</summary>
[LuminPackable]
public partial struct BinaryVariant
{
    public byte Kind;
    public long Number;
}

/// <summary>Storage that never includes the gap in its wire encoding.</summary>
[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
public partial struct BinaryPacked
{
    public byte Kind;
    public int Number;
}
#endif
