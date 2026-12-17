#if LUMINPACK_NEXT_GENERATOR
using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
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
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.BinaryEquals<object>(empty, empty));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.BinaryEquals<BinaryTracked[]>(empty, empty));
    }

    /// <summary>Follows the two strides independently and resumes comparison at the next member.</summary>
    [Fact]
    public void RecordsResumeAfterDifferentTaggedLayouts()
    {
        var value = new BinaryEnvelope { Title = "A", Items = [new BinaryVariant { Kind = 1, Number = 2 }], Tail = 42 };
        byte[] local = LuminPackSerializer.Serialize(value);
        byte[] prefix = [4, .. LuminPackSerializer.Serialize(value.Title), .. LuminPackSerializer.Serialize(value.Value)];
        byte[] wide = [.. prefix, .. Convert.FromHexString("010000000101FFFFFFFFFFFFFF0200000000000000"), 42, 0, 0, 0];
        byte[] narrow = [.. prefix, .. Convert.FromHexString("010000000201EEEEEE0200000000000000"), 42, 0, 0, 0];
        narrow[prefix.Length - 1] ^= 1;
        narrow[prefix.Length - 11] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(wide, narrow));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(narrow, wide));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(narrow, local));
        foreach (int offset in new[] { 0, prefix.Length - 13, prefix.Length - 8, narrow.Length - 1 })
        {
            narrow[offset] ^= 1;
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(wide, narrow));
            narrow[offset] ^= 1;
        }
        for (int i = 0; i < narrow.Length; i++)
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(narrow.AsSpan(0, i), narrow.AsSpan(0, i)));
        byte[] extra = [.. wide, 1];
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(extra, extra));
        narrow[prefix.Length + 4] = 0;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope>(narrow, narrow));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryEnvelope>([255], [255]));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope>([255], local));
    }

    /// <summary>Variable-length members must end exactly at the next field under all built-in string profiles.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Latin-1 \u00e9")]
    [InlineData("A\u4100\u4e2d\u6587\U0001f600")]
    public void TextFraming(string? text)
    {
        byte[] single = LuminPackSerializer.Serialize(text);
        Assert.True(LuminPackSerializer.BinaryEquals<string>(single, single));
        Assert.False(LuminPackSerializer.BinaryEquals<string>(single, LuminPackSerializer.Serialize(text + "x")));
        var record = new BinaryTextRecord
        {
            Utf16 = text, Utf8 = text, Utf16Token = text, Utf8Token = text,
            Utf16Variable = text, Utf8Variable = text, Value = new BinaryPadded { Kind = 1 }
        };
        byte[] left = LuminPackSerializer.Serialize(record);
        byte[] right = left.ToArray();
        right[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(left, right));
        for (int i = 0; i < left.Length; i++)
            Assert.False(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(left.AsSpan(0, i), right.AsSpan(0, i)));
        const int characters = 140;
        record.Utf8Variable = new string('\u754c', characters);
        right = LuminPackSerializer.Serialize(record);
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(right, right));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(left, right));
        right[^13] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(right, LuminPackSerializer.Serialize(record)));
        // Two two-byte varints precede this three-byte-per-character payload and the final padded value.
        right.AsSpan(right.Length - 12 - characters * 3 - 4, 5).Fill(0xff);
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryTextRecord>(right, right));
    }

    /// <summary>Inlined writers inherit the operation profile while formatter calls can use a member profile.</summary>
    [Fact]
    public void InlineAndForwardedMembersUseTheirWriterProfiles()
    {
        var value = new BinaryProfileOwner
        {
            Child = new BinaryLabel { Name = "\u00e9" }, Names = ["\u00e9"], Codes = ["\u00e9"]
        };
        byte[] first = LuminPackSerializer.Serialize(value);
        byte[] second = first.ToArray();
        second[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryProfileOwner>(first, second));
        second[^13] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryProfileOwner>(first, second));
    }

    /// <summary>Checks both dimension lengths and the repeated element count, including nested empty collections.</summary>
    [Fact]
    public void NestedCollectionsKeepTheirShape()
    {
        byte[] matrix = LuminPackSerializer.Serialize(new BinaryPadded[1, 2]);
        byte[] copy = matrix.ToArray();
        copy[14] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPadded[,]>(matrix, copy));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded[,]>(matrix, LuminPackSerializer.Serialize(new BinaryPadded[2, 1])));
        copy[9] = 3;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded[,]>(copy, copy));
        copy.AsSpan(1, 8).Fill(0x7f);
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded[,]>(copy, copy));
        byte[] nested = LuminPackSerializer.Serialize(new BinaryPadded[]?[] { new BinaryPadded[1], null, [] });
        copy = nested.ToArray();
        copy[9] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPadded[][]>(nested, copy));
        Assert.True(LuminPackSerializer.BinaryEquals<List<BinaryPadded[]>>(nested, copy));
        copy[^8] = 0;
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded[][]>(nested, copy));
        byte[] records = LuminPackSerializer.Serialize(new BinaryEnvelope?[] { null, new() { Title = "A" } });
        Assert.True(LuminPackSerializer.BinaryEquals<List<BinaryEnvelope>>(records, records));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryEnvelope[]>(records, records[..^1]));
        byte[] invalid = BitConverter.GetBytes(int.MaxValue);
        Assert.False(LuminPackSerializer.BinaryEquals<List<string>>(invalid, invalid));
    }

    /// <summary>Uses the same field boundaries for contiguous views and standalone nullable values.</summary>
    [Fact]
    public void MemoryAndNullableValues()
    {
        var items = new BinaryPadded[1];
        byte[] data = LuminPackSerializer.Serialize(items);
        data[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<Memory<BinaryPadded>>(data, LuminPackSerializer.Serialize(items.AsMemory())));
        Assert.True(LuminPackSerializer.BinaryEquals<ReadOnlyMemory<BinaryPadded>>(data,
            LuminPackSerializer.Serialize(new ReadOnlyMemory<BinaryPadded>(items))));
        Assert.True(LuminPackSerializer.BinaryEquals<ArraySegment<BinaryPadded>>(data,
            LuminPackSerializer.Serialize(new ArraySegment<BinaryPadded>(items))));
        Assert.True(LuminPackSerializer.BinaryEquals<ImmutableArray<BinaryPadded>>(data,
            LuminPackSerializer.Serialize(items.ToImmutableArray())));
        Assert.True(LuminPackSerializer.BinaryEquals<ReadOnlySequence<BinaryPadded>>(data,
            LuminPackSerializer.Serialize(new ReadOnlySequence<BinaryPadded>(items))));
        byte[] present = LuminPackSerializer.Serialize((BinaryPadded?)items[0]);
        byte[] absent = LuminPackSerializer.Serialize((BinaryPadded?)null);
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPadded?>(absent, absent));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded?>(absent, present));
        Assert.True(LuminPackSerializer.BinaryEquals<BinaryPadded?>(present, [0, .. data.AsSpan(4)]));
        Assert.False(LuminPackSerializer.BinaryEquals<BinaryPadded?>([1], [1]));
    }

    /// <summary>Element loops write portable entries without the array tag. Queue metadata is part of the record.</summary>
    [Fact]
    public void ElementLoopsFollowTheirOwnFraming()
    {
        var items = new[] { new BinaryVariant { Kind = 1, Number = 2 } };
        byte[] entry = [1, 0, 0, 0, .. LuminPackSerializer.Serialize(items[0])];
        Assert.True(LuminPackSerializer.BinaryEquals<Stack<BinaryVariant>>(entry,
            LuminPackSerializer.Serialize(new Stack<BinaryVariant>(items))));
        Assert.True(LuminPackSerializer.BinaryEquals<HashSet<BinaryVariant>>(entry,
            LuminPackSerializer.Serialize(new HashSet<BinaryVariant>(items))));
        Assert.True(LuminPackSerializer.BinaryEquals<LinkedList<BinaryVariant>>(entry,
            LuminPackSerializer.Serialize(new LinkedList<BinaryVariant>(items))));
        Assert.True(LuminPackSerializer.BinaryEquals<ReadOnlySequence<BinaryVariant>>(entry,
            LuminPackSerializer.Serialize(new ReadOnlySequence<BinaryVariant>(items))));
        Assert.False(LuminPackSerializer.BinaryEquals<Stack<BinaryVariant>>(entry, LuminPackSerializer.Serialize(items)));
        byte[] queue = LuminPackSerializer.Serialize(new Queue<BinaryPadded>(new BinaryPadded[1]));
        byte[] copy = queue.ToArray();
        copy[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<Queue<BinaryPadded>>(queue, copy));
        copy[4] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<Queue<BinaryPadded>>(queue, copy));
        copy[12] = 0;
        Assert.False(LuminPackSerializer.BinaryEquals<Queue<BinaryPadded>>(copy, copy));
        Assert.True(LuminPackSerializer.BinaryEquals<Queue<BinaryPadded>>(new byte[4], new byte[4]));
    }

    /// <summary>Compares encoded entry order and all non-padding bytes without constructing a dictionary or tuple.</summary>
    [Fact]
    public void DictionaryEntriesAndProducts()
    {
        var item = new BinaryPadded { Number = 5 };
        byte[] values = LuminPackSerializer.Serialize(new Dictionary<string, BinaryPadded> { ["A"] = item, ["B"] = item });
        byte[] copy = values.ToArray();
        copy[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<Dictionary<string, BinaryPadded>>(values, copy));
        copy[^8] ^= 1;
        Assert.False(LuminPackSerializer.BinaryEquals<Dictionary<string, BinaryPadded>>(values, copy));
        byte[] reversed = LuminPackSerializer.Serialize(new Dictionary<string, BinaryPadded> { ["B"] = item, ["A"] = item });
        Assert.False(LuminPackSerializer.BinaryEquals<Dictionary<string, BinaryPadded>>(values, reversed));
        byte[] pair = LuminPackSerializer.Serialize(new KeyValuePair<string, BinaryPadded>("A", item));
        copy = pair.ToArray();
        copy[^1] ^= 1;
        Assert.True(LuminPackSerializer.BinaryEquals<KeyValuePair<string, BinaryPadded>>(pair, copy));
        Assert.True(LuminPackSerializer.BinaryEquals<(string, BinaryPadded)>(LuminPackSerializer.Serialize(("A", item)), copy));
        Assert.True(LuminPackSerializer.BinaryEquals<Tuple<string, BinaryPadded>>(
            LuminPackSerializer.Serialize(Tuple.Create("A", item)), [2, .. copy]));
        Assert.True(LuminPackSerializer.BinaryEquals<Lazy<BinaryPadded>>(
            LuminPackSerializer.Serialize(new Lazy<BinaryPadded>(() => item)), [0, .. copy.AsSpan(copy.Length - 12)]));
    }
}

/// <summary>Positional contract containing variable width, native and tagged fields.</summary>
[LuminPackable]
public sealed partial class BinaryEnvelope
{
    public string? Title;
    public BinaryPadded Value;
    public BinaryVariant[]? Items;
    public int Tail;
}

/// <summary>Inline child with no declared profile.</summary>
[LuminPackable]
public sealed partial class BinaryLabel
{
    public string? Name;
}

/// <summary>Combines inline members and a separately framed string array in one record.</summary>
[LuminPackable]
public sealed partial class BinaryProfileOwner
{
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.VarInt)]
    public BinaryLabel? Child;
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.VarInt)]
    public List<string>? Names;
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.VarInt)]
    public string[]? Codes;
    public BinaryPadded Value;
}

/// <summary>Managed struct with each built-in string framing choice.</summary>
[LuminPackable]
public partial struct BinaryTextRecord
{
    public string? Utf16;
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)] public string? Utf8;
    [LuminPackOption(StringRecording = LuminPackStringRecording.Token)] public string? Utf16Token;
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.Token)]
    public string? Utf8Token;
    [LuminPackOption(StringRecording = LuminPackStringRecording.VarInt)] public string? Utf16Variable;
    [LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8, StringRecording = LuminPackStringRecording.VarInt)]
    public string? Utf8Variable;
    public BinaryPadded Value;
}

/// <summary>Reference identifiers require a different comparison contract.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
public sealed partial class BinaryTracked
{
    [LuminPackOrder(0)] public int Id;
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
