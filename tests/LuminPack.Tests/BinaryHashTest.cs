#if LUMINPACK_NEXT_GENERATOR
using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks snapshot hashes independently of gaps, layout tags and user equality implementations.</summary>
public partial class BinaryHashTest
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
        ulong snapshot = LuminPackSerializer.BinaryHash<BinaryPadded>(left);
        Assert.Equal(snapshot, LuminPackSerializer.BinaryHash<BinaryPadded>(right));
        Assert.True(left.AsSpan().SequenceEqual(bytes[..12]));
        Assert.True(right.AsSpan().SequenceEqual(bytes[12..]));
        for (int i = 0; i < left.Length; i++)
        {
            right[i] ^= 1;
            Assert.Equal(i is 1 or 2 or 3 or 9 or 10 or 11, snapshot == LuminPackSerializer.BinaryHash<BinaryPadded>(right));
            right[i] ^= 1;
        }
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded>(right[..^1]));
        byte[] trailing = bytes.ToArray();
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded>(trailing));
    }

    /// <summary>Checks nested native gaps, the declared explicit stride and multiple elements.</summary>
    [Fact]
    public void NativeNestedFieldsAndExplicitOffsets()
    {
        var values = new BinaryOuter[2];
        byte[] left = LuminPackSerializer.Serialize(values);
        byte[] right = LuminPackSerializer.Serialize(values.ToList());
        Assert.Equal(4 + 2 * 24, left.Length);
        ulong array = LuminPackSerializer.BinaryHash<BinaryOuter[]>(left);
        ulong list = LuminPackSerializer.BinaryHash<List<BinaryOuter>>(right);
        for (int i = 4; i < left.Length; i++)
        {
            int offset = (i - 4) % 24;
            bool padding = offset is not (4 or 8 or 9 or 10 or 11 or 12 or 18 or 19);
            right[i] ^= 1;
            Assert.Equal(padding, array == LuminPackSerializer.BinaryHash<BinaryOuter[]>(right));
            Assert.Equal(padding, list == LuminPackSerializer.BinaryHash<List<BinaryOuter>>(right));
            right[i] ^= 1;
        }
        right[4] = 0xF2;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryOuter>(left.AsSpan(4, 24)),
            LuminPackSerializer.BinaryHash<BinaryOuter>(right.AsSpan(4, 24)));
    }

    /// <summary>Hashes both known strides without converting the input.</summary>
    [Fact]
    public void TaggedBlocksHashInFieldOrder()
    {
        var values = new[] { new BinaryVariant { Kind = 1, Number = 2 }, new BinaryVariant { Kind = 3, Number = 4 } };
        byte[] local = LuminPackSerializer.Serialize(values);
        byte[] wide = Convert.FromHexString("0200000001" + "01FFFFFFFFFFFFFF0200000000000000" + "03FFFFFFFFFFFFFF0400000000000000");
        byte[] narrow = Convert.FromHexString("0200000002" + "01EEEEEE0200000000000000" + "03EEEEEE0400000000000000");
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryVariant[]>(local), LuminPackSerializer.BinaryHash<BinaryVariant[]>(wide));
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryVariant[]>(local), LuminPackSerializer.BinaryHash<BinaryVariant[]>(narrow));
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryVariant[]>(wide), LuminPackSerializer.BinaryHash<BinaryVariant[]>(narrow));
        Assert.Equal(LuminPackSerializer.BinaryHash<List<BinaryVariant>>(narrow),
            LuminPackSerializer.BinaryHash<List<BinaryVariant>>(wide));
        narrow[^1] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryVariant[]>(wide), LuminPackSerializer.BinaryHash<BinaryVariant[]>(narrow));
        byte[] single = LuminPackSerializer.Serialize(values[0]);
        Assert.Equal(9, single.Length);
        _ = LuminPackSerializer.BinaryHash<BinaryVariant>(single);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant>(wide.AsSpan(5, 16)));
    }

    /// <summary>Checks packed bytes and the sign bit of floating-point zero.</summary>
    [Fact]
    public void PackedAndScalarBytesAreSignificant()
    {
        byte[] left = LuminPackSerializer.Serialize(new BinaryPacked[2]);
        byte[] right = left.ToArray();
        Assert.Equal(14, left.Length);
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryPacked[]>(left), LuminPackSerializer.BinaryHash<BinaryPacked[]>(right));
        for (int i = 4; i < left.Length; i++)
        {
            right[i] ^= 1;
            Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryPacked[]>(left), LuminPackSerializer.BinaryHash<BinaryPacked[]>(right));
            right[i] ^= 1;
        }
        Assert.NotEqual(LuminPackSerializer.BinaryHash<float>(BitConverter.GetBytes(0f)),
            LuminPackSerializer.BinaryHash<float>(BitConverter.GetBytes(-0f)));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<int>(new byte[3]));
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryPacked>(left.AsSpan(4, 5)),
            LuminPackSerializer.BinaryHash<BinaryPacked>(right.AsSpan(4, 5)));
    }

    /// <summary>Checks nullable storage padding, including the flag and the value of each slot.</summary>
    [Fact]
    public void NullableStorageIncludesPresenceBits()
    {
        byte[] left = LuminPackSerializer.Serialize(new int?[] { null, 2 });
        byte[] right = left.ToArray();
        right[5] ^= 1;
        right[13] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<int?[]>(left), LuminPackSerializer.BinaryHash<int?[]>(right));
        right[12] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<int?[]>(left), LuminPackSerializer.BinaryHash<int?[]>(right));
        right[12] ^= 1;
        right[16] ^= 1;
        byte[] wide = Convert.FromHexString("010000000101FFFFFFFFFFFFFF0200000000000000");
        byte[] narrow = Convert.FromHexString("010000000201EEEEEE0200000000000000");
        Assert.Equal(LuminPackSerializer.BinaryHash<long?[]>(wide), LuminPackSerializer.BinaryHash<long?[]>(narrow));
        narrow[5] = 0;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<long?[]>(wide), LuminPackSerializer.BinaryHash<long?[]>(narrow));
    }

    /// <summary>Checks that a layout change can reorder fields without changing their values.</summary>
    [Fact]
    public void TaggedTupleMatchesByFieldOrder()
    {
        byte[] declared = Convert.FromHexString("010000000107FFFFFF0A000000");
        byte[] reordered = Convert.FromHexString("01000000020A00000007EEEEEE");
        Assert.Equal(LuminPackSerializer.BinaryHash<(byte, int)[]>(declared), LuminPackSerializer.BinaryHash<(byte, int)[]>(reordered));
        reordered[9]++;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<(byte, int)[]>(declared), LuminPackSerializer.BinaryHash<(byte, int)[]>(reordered));
    }

    /// <summary>Requires exact collection shape and rejects invalid framing.</summary>
    [Fact]
    public void RequiresCompleteFraming()
    {
        byte[] missing = BitConverter.GetBytes(-1);
        byte[] empty = new byte[4];
        Assert.Equal(0x7F78E4BDA3ADDF93UL, LuminPackSerializer.BinaryHash<BinaryVariant[]>(missing));
        Assert.Equal(0x3AEFA6FD5CF2DEB4UL, LuminPackSerializer.BinaryHash<BinaryVariant[]>(empty));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryVariant[]>(missing), LuminPackSerializer.BinaryHash<BinaryVariant[]>(empty));
        foreach (byte[] bad in new[] { Array.Empty<byte>(), new byte[3], new byte[5], BitConverter.GetBytes(-2),
                     BitConverter.GetBytes(int.MaxValue), BitConverter.GetBytes(1), new byte[] { 1, 0, 0, 0, 1 } })
        {
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(bad));
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded[]>(bad));
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPacked[]>(bad));
        }
        var record = LuminPackSerializer.Serialize(new BinaryVariant[1]);
        for (int i = 0; i < record.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(record.AsSpan(0, i)));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(record.Append((byte)0).ToArray()));
        record[4] = 0;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(record));
        record[4] = 255;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(record));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.BinaryHash<object>(empty));
        Assert.Equal(0x3AEFA6FD5CF2DEB4UL, LuminPackSerializer.BinaryHash<BinaryTracked[]>(empty));
    }

    /// <summary>Follows each stride independently and resumes hashing at the next member.</summary>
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
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryEnvelope>(wide), LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow));
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow), LuminPackSerializer.BinaryHash<BinaryEnvelope>(local));
        narrow[0]++;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow));
        narrow[0]--;
        foreach (int offset in new[] { prefix.Length - 13, prefix.Length - 8, narrow.Length - 1 })
        {
            narrow[offset] ^= 1;
            Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryEnvelope>(wide), LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow));
            narrow[offset] ^= 1;
        }
        for (int i = 0; i < narrow.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow.AsSpan(0, i)));
        byte[] extra = [.. wide, 1];
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEnvelope>(extra));
        narrow[prefix.Length + 4] = 0;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEnvelope>(narrow));
        Assert.Equal(0x95634172A60B7544UL, LuminPackSerializer.BinaryHash<BinaryEnvelope>([255]));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryEnvelope>([255]), LuminPackSerializer.BinaryHash<BinaryEnvelope>(local));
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
        _ = LuminPackSerializer.BinaryHash<string>(single);
        Assert.NotEqual(LuminPackSerializer.BinaryHash<string>(single),
            LuminPackSerializer.BinaryHash<string>(LuminPackSerializer.Serialize(text + "x")));
        var record = new BinaryTextRecord
        {
            Utf16 = text, Utf8 = text, Utf16Token = text, Utf8Token = text,
            Utf16Variable = text, Utf8Variable = text, Value = new BinaryPadded { Kind = 1 }
        };
        byte[] left = LuminPackSerializer.Serialize(record);
        byte[] right = left.ToArray();
        right[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryTextRecord>(left), LuminPackSerializer.BinaryHash<BinaryTextRecord>(right));
        for (int i = 0; i < left.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryTextRecord>(right.AsSpan(0, i)));
        const int characters = 140;
        record.Utf8Variable = new string('\u754c', characters);
        right = LuminPackSerializer.Serialize(record);
        _ = LuminPackSerializer.BinaryHash<BinaryTextRecord>(right);
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryTextRecord>(left), LuminPackSerializer.BinaryHash<BinaryTextRecord>(right));
        right[^13] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryTextRecord>(right),
            LuminPackSerializer.BinaryHash<BinaryTextRecord>(LuminPackSerializer.Serialize(record)));
        // Two two-byte varints precede this three-byte-per-character payload and the final padded value.
        right.AsSpan(right.Length - 12 - characters * 3 - 4, 5).Fill(0xff);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryTextRecord>(right));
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
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryProfileOwner>(first),
            LuminPackSerializer.BinaryHash<BinaryProfileOwner>(second));
        second[^13] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryProfileOwner>(first),
            LuminPackSerializer.BinaryHash<BinaryProfileOwner>(second));
    }

    /// <summary>Checks both dimension lengths and the repeated element count, including nested empty collections.</summary>
    [Fact]
    public void NestedCollectionsKeepTheirShape()
    {
        byte[] matrix = LuminPackSerializer.Serialize(new BinaryPadded[1, 2]);
        byte[] copy = matrix.ToArray();
        copy[14] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryPadded[,]>(matrix), LuminPackSerializer.BinaryHash<BinaryPadded[,]>(copy));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryPadded[,]>(matrix),
            LuminPackSerializer.BinaryHash<BinaryPadded[,]>(LuminPackSerializer.Serialize(new BinaryPadded[2, 1])));
        copy[9] = 3;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded[,]>(copy));
        copy.AsSpan(1, 8).Fill(0x7f);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded[,]>(copy));
        byte[] nested = LuminPackSerializer.Serialize(new BinaryPadded[]?[] { new BinaryPadded[1], null, [] });
        copy = nested.ToArray();
        copy[9] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryPadded[][]>(nested), LuminPackSerializer.BinaryHash<BinaryPadded[][]>(copy));
        Assert.Equal(LuminPackSerializer.BinaryHash<List<BinaryPadded[]>>(nested),
            LuminPackSerializer.BinaryHash<List<BinaryPadded[]>>(copy));
        copy[^8] = 0;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded[][]>(copy));
        copy.AsSpan(copy.Length - 8, 4).Clear();
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryPadded[][]>(nested), LuminPackSerializer.BinaryHash<BinaryPadded[][]>(copy));
        byte[] records = LuminPackSerializer.Serialize(new BinaryEnvelope?[] { null, new() { Title = "A" } });
        _ = LuminPackSerializer.BinaryHash<List<BinaryEnvelope>>(records);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEnvelope[]>(records[..^1]));
        byte[] invalid = BitConverter.GetBytes(int.MaxValue);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<List<string>>(invalid));
    }

    /// <summary>Uses the same field boundaries for contiguous views and standalone nullable values.</summary>
    [Fact]
    public void MemoryAndNullableValues()
    {
        var items = new BinaryPadded[1];
        byte[] data = LuminPackSerializer.Serialize(items);
        data[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<Memory<BinaryPadded>>(data),
            LuminPackSerializer.BinaryHash<Memory<BinaryPadded>>(LuminPackSerializer.Serialize(items.AsMemory())));
        Assert.Equal(LuminPackSerializer.BinaryHash<ReadOnlyMemory<BinaryPadded>>(data),
            LuminPackSerializer.BinaryHash<ReadOnlyMemory<BinaryPadded>>(LuminPackSerializer.Serialize(new ReadOnlyMemory<BinaryPadded>(items))));
        Assert.Equal(LuminPackSerializer.BinaryHash<ArraySegment<BinaryPadded>>(data),
            LuminPackSerializer.BinaryHash<ArraySegment<BinaryPadded>>(LuminPackSerializer.Serialize(new ArraySegment<BinaryPadded>(items))));
        Assert.Equal(LuminPackSerializer.BinaryHash<ImmutableArray<BinaryPadded>>(data),
            LuminPackSerializer.BinaryHash<ImmutableArray<BinaryPadded>>(LuminPackSerializer.Serialize(items.ToImmutableArray())));
        Assert.Equal(LuminPackSerializer.BinaryHash<ReadOnlySequence<BinaryPadded>>(data),
            LuminPackSerializer.BinaryHash<ReadOnlySequence<BinaryPadded>>(LuminPackSerializer.Serialize(new ReadOnlySequence<BinaryPadded>(items))));
        byte[] present = LuminPackSerializer.Serialize((BinaryPadded?)items[0]);
        byte[] absent = LuminPackSerializer.Serialize((BinaryPadded?)null);
        Assert.Equal(0x95634172A60B7544UL, LuminPackSerializer.BinaryHash<BinaryPadded?>(absent));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryPadded?>(absent), LuminPackSerializer.BinaryHash<BinaryPadded?>(present));
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryPadded?>(present),
            LuminPackSerializer.BinaryHash<BinaryPadded?>([0, .. data.AsSpan(4)]));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryPadded?>([1]));
    }

    /// <summary>Element loops write portable entries without the array tag. Queue metadata is part of the record.</summary>
    [Fact]
    public void ElementLoopsFollowTheirOwnFraming()
    {
        var items = new[] { new BinaryVariant { Kind = 1, Number = 2 } };
        byte[] entry = [1, 0, 0, 0, .. LuminPackSerializer.Serialize(items[0])];
        Assert.Equal(LuminPackSerializer.BinaryHash<Stack<BinaryVariant>>(entry),
            LuminPackSerializer.BinaryHash<Stack<BinaryVariant>>(LuminPackSerializer.Serialize(new Stack<BinaryVariant>(items))));
        Assert.Equal(LuminPackSerializer.BinaryHash<HashSet<BinaryVariant>>(entry),
            LuminPackSerializer.BinaryHash<HashSet<BinaryVariant>>(LuminPackSerializer.Serialize(new HashSet<BinaryVariant>(items))));
        Assert.Equal(LuminPackSerializer.BinaryHash<LinkedList<BinaryVariant>>(entry),
            LuminPackSerializer.BinaryHash<LinkedList<BinaryVariant>>(LuminPackSerializer.Serialize(new LinkedList<BinaryVariant>(items))));
        Assert.Equal(LuminPackSerializer.BinaryHash<ReadOnlySequence<BinaryVariant>>(entry),
            LuminPackSerializer.BinaryHash<ReadOnlySequence<BinaryVariant>>(LuminPackSerializer.Serialize(new ReadOnlySequence<BinaryVariant>(items))));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<Stack<BinaryVariant>>(LuminPackSerializer.Serialize(items)));
        byte[] queue = LuminPackSerializer.Serialize(new Queue<BinaryPadded>(new BinaryPadded[1]));
        byte[] copy = queue.ToArray();
        copy[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(queue),
            LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(copy));
        copy[4] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(queue),
            LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(copy));
        copy[12] = 0;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(copy));
        Assert.Equal(0x3AEFA6FD5CF2DEB4UL, LuminPackSerializer.BinaryHash<Queue<BinaryPadded>>(new byte[4]));
    }

    /// <summary>Hashes encoded entry order and all non-padding bytes without constructing a dictionary or tuple.</summary>
    [Fact]
    public void DictionaryEntriesAndProducts()
    {
        var item = new BinaryPadded { Number = 5 };
        byte[] values = LuminPackSerializer.Serialize(new Dictionary<string, BinaryPadded> { ["A"] = item, ["B"] = item });
        byte[] copy = values.ToArray();
        copy[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(values),
            LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(copy));
        copy[^8] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(values),
            LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(copy));
        byte[] reversed = LuminPackSerializer.Serialize(new Dictionary<string, BinaryPadded> { ["B"] = item, ["A"] = item });
        Assert.NotEqual(LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(values),
            LuminPackSerializer.BinaryHash<Dictionary<string, BinaryPadded>>(reversed));
        byte[] pair = LuminPackSerializer.Serialize(new KeyValuePair<string, BinaryPadded>("A", item));
        copy = pair.ToArray();
        copy[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<KeyValuePair<string, BinaryPadded>>(pair),
            LuminPackSerializer.BinaryHash<KeyValuePair<string, BinaryPadded>>(copy));
        Assert.Equal(LuminPackSerializer.BinaryHash<(string, BinaryPadded)>(LuminPackSerializer.Serialize(("A", item))),
            LuminPackSerializer.BinaryHash<(string, BinaryPadded)>(copy));
        Assert.Equal(LuminPackSerializer.BinaryHash<Tuple<string, BinaryPadded>>(LuminPackSerializer.Serialize(Tuple.Create("A", item))),
            LuminPackSerializer.BinaryHash<Tuple<string, BinaryPadded>>([2, .. copy]));
        Assert.Equal(LuminPackSerializer.BinaryHash<Lazy<BinaryPadded>>(LuminPackSerializer.Serialize(new Lazy<BinaryPadded>(() => item))),
            LuminPackSerializer.BinaryHash<Lazy<BinaryPadded>>([0, .. copy.AsSpan(copy.Length - 12)]));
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
