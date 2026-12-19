#if LUMINPACK_NEXT_GENERATOR
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

public partial class BinaryHashTest
{
    /// <summary>Checks independent XXH64 vectors across stripe boundaries, layout batches and scalar tails.</summary>
    /// <param name="count">Number of twelve-byte elements with six significant bytes each.</param>
    /// <param name="expected">Hash of the count and packed field bytes in declaration order.</param>
    [Theory]
    [InlineData(0, 0x3AEFA6FD5CF2DEB4UL)]
    [InlineData(1, 0x800337608E80E9F4UL)]
    [InlineData(4, 0xE1164ACD8613F3C2UL)]
    [InlineData(5, 0x307B9BEB4FD0286EUL)]
    [InlineData(7, 0x862B44BFCB267C3EUL)]
    [InlineData(8, 0x159979944BB3AB7DUL)]
    [InlineData(10, 0x264503AAB01296DBUL)]
    [InlineData(11, 0x1793D3E1BBF8C0A9UL)]
    [InlineData(169, 0xD755FC23FD7C1AEFUL)]
    [InlineData(170, 0x7656D60E210D2233UL)]
    [InlineData(171, 0xA89271C24E9BE306UL)]
    [InlineData(342, 0x045D8C490364C3BAUL)]
    [InlineData(1025, 0x2E46F49700EF4920UL)]
    public void FieldRunsMatchPackedStream(int count, ulong expected)
    {
        var items = new BinaryPadded[count];
        for (int i = 0; i < count; i++)
            items[i] = new BinaryPadded { Kind = unchecked((byte)i), Number = i, Flag = unchecked((byte)~i) };
        byte[] buffer = LuminPackSerializer.Serialize(items);
        ulong previous = LuminPackSerializer.BinaryHash<BinaryPadded[]>(buffer);
        Assert.Equal(expected, previous);
        // Reuse the only record buffer for the next snapshot.
        for (int i = 4; i < buffer.Length; i += 12)
        {
            buffer.AsSpan(i + 1, 3).Fill(0xFF);
            buffer.AsSpan(i + 9, 3).Fill(0xFF);
        }
        Assert.Equal(previous, LuminPackSerializer.BinaryHash<BinaryPadded[]>(buffer));
        if (count > 0)
        {
            buffer[^4] ^= 1;
            Assert.NotEqual(previous, LuminPackSerializer.BinaryHash<BinaryPadded[]>(buffer));
        }
    }

    /// <summary>Checks layout conversion across multiple batches and unaligned final elements.</summary>
    [Fact]
    public void TaggedBatchesShareOneFieldStream()
    {
        const int count = 517;
        var wide = Block(1, 16);
        var narrow = Block(2, 12);
        ulong snapshot = LuminPackSerializer.BinaryHash<BinaryVariant[]>(wide);
        Assert.Equal(snapshot, LuminPackSerializer.BinaryHash<BinaryVariant[]>(narrow));
        narrow[^1] ^= 1;
        Assert.NotEqual(snapshot, LuminPackSerializer.BinaryHash<BinaryVariant[]>(narrow));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryVariant[]>(wide[..^1]));

        static byte[] Block(byte tag, int stride)
        {
            byte[] block = new byte[5 + count * stride];
            BinaryPrimitives.WriteInt32LittleEndian(block, count);
            block[4] = tag;
            for (int i = 0; i < count; i++)
            {
                Span<byte> element = block.AsSpan(5 + i * stride, stride);
                element.Fill(tag);
                element[0] = unchecked((byte)i);
                BinaryPrimitives.WriteInt64LittleEndian(element[^8..], i);
            }
            return block;
        }
    }

    /// <summary>UTC ticks and offset minutes both participate, including inside nullable and aggregate storage.</summary>
    [Fact]
    public void TimestampFieldsIncludeTheOffset()
    {
        var a = DateTimeOffset.UnixEpoch;
        var b = a.ToOffset(TimeSpan.FromMinutes(345));
        Assert.Equal(a, b);
        ulong initial = LuminPackSerializer.BinaryHash<DateTimeOffset>(LuminPackSerializer.Serialize(a));
        Assert.Equal(0xCA70A1F48126FBF9UL, initial);
        Assert.NotEqual(initial, LuminPackSerializer.BinaryHash<DateTimeOffset>(LuminPackSerializer.Serialize(b)));
        Assert.NotEqual(initial, LuminPackSerializer.BinaryHash<DateTimeOffset>(LuminPackSerializer.Serialize(a.AddTicks(1))));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<DateTimeOffset?>(LuminPackSerializer.Serialize((DateTimeOffset?)a)),
            LuminPackSerializer.BinaryHash<DateTimeOffset?>(LuminPackSerializer.Serialize((DateTimeOffset?)null)));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<DateTimeOffset?[]>(LuminPackSerializer.Serialize(new DateTimeOffset?[] { a, null })),
            LuminPackSerializer.BinaryHash<DateTimeOffset?[]>(LuminPackSerializer.Serialize(new DateTimeOffset?[] { b, null })));
        var entry = new TimestampField { Tag = 1, Value = a };
        ulong field = LuminPackSerializer.BinaryHash<TimestampField>(LuminPackSerializer.Serialize(entry));
        Assert.Equal(field, LuminPackSerializer.BinaryHash<PackedTimestampField>(
            LuminPackSerializer.Serialize(new PackedTimestampField { Inner = entry })));
        entry.Value = b;
        Assert.NotEqual(field, LuminPackSerializer.BinaryHash<TimestampField>(LuminPackSerializer.Serialize(entry)));
        var record = new TimestampRecord { Value = a };
        ulong hash = LuminPackSerializer.BinaryHash<TimestampRecord>(LuminPackSerializer.Serialize(record));
        record.Value = b;
        Assert.NotEqual(hash, LuminPackSerializer.BinaryHash<TimestampRecord>(LuminPackSerializer.Serialize(record)));
        var versioned = new VersionedTimestamp { Value = a };
        ulong version = LuminPackSerializer.BinaryHash<VersionedTimestamp>(LuminPackSerializer.Serialize(versioned));
        versioned.Value = b;
        Assert.NotEqual(version, LuminPackSerializer.BinaryHash<VersionedTimestamp>(LuminPackSerializer.Serialize(versioned)));
    }

    /// <summary>Checks fixed-width framework values whose reference assemblies hide their fields.</summary>
    [Fact]
    public void FrameworkScalarsHashAllTheirBits()
    {
        Check(LuminPackSerializer.Serialize((Half)1), LuminPackSerializer.BinaryHash<Half>);
        Check(LuminPackSerializer.Serialize((Int128)1), LuminPackSerializer.BinaryHash<Int128>);
        Check(LuminPackSerializer.Serialize((UInt128)1), LuminPackSerializer.BinaryHash<UInt128>);
        Check(LuminPackSerializer.Serialize(new Rune('A')), LuminPackSerializer.BinaryHash<Rune>);
        Check(LuminPackSerializer.Serialize(new Complex(1, 2)), LuminPackSerializer.BinaryHash<Complex>);
        Check(LuminPackSerializer.Serialize(Matrix3x2.Identity), LuminPackSerializer.BinaryHash<Matrix3x2>);
        Check(LuminPackSerializer.Serialize(Matrix4x4.Identity), LuminPackSerializer.BinaryHash<Matrix4x4>);

        static void Check(byte[] bytes, SnapshotHash hash)
        {
            ulong first = hash(bytes);
            bytes[^1] ^= 1;
            Assert.NotEqual(first, hash(bytes));
            Assert.Throws<InvalidDataException>(() => hash(bytes[..^1]));
        }
    }

    private delegate ulong SnapshotHash(ReadOnlySpan<byte> record);

    /// <summary>Checks that declared collection and dictionary shapes agree with their writers.</summary>
    [Fact]
    public void CollectionContractsUseTheDeclaredElementFormat()
    {
        var item = new BinaryVariant { Kind = 2, Number = 4 };
        var list = new List<BinaryVariant> { item };
        var set = new HashSet<BinaryVariant> { item };
        var observable = new ObservableCollection<BinaryVariant>(list);
        byte[] entry = [1, 0, 0, 0, .. LuminPackSerializer.Serialize(item)];
        ulong expected = LuminPackSerializer.BinaryHash<Stack<BinaryVariant>>(entry);
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IEnumerable<BinaryVariant>>(
            LuminPackSerializer.Serialize<IEnumerable<BinaryVariant>>(list)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IList<BinaryVariant>>(
            LuminPackSerializer.Serialize<IList<BinaryVariant>>(list)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IReadOnlyList<BinaryVariant>>(
            LuminPackSerializer.Serialize<IReadOnlyList<BinaryVariant>>(list)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ICollection<BinaryVariant>>(
            LuminPackSerializer.Serialize<ICollection<BinaryVariant>>(list)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IReadOnlyCollection<BinaryVariant>>(
            LuminPackSerializer.Serialize<IReadOnlyCollection<BinaryVariant>>(list)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ISet<BinaryVariant>>(
            LuminPackSerializer.Serialize<ISet<BinaryVariant>>(set)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IReadOnlySet<BinaryVariant>>(
            LuminPackSerializer.Serialize<IReadOnlySet<BinaryVariant>>(set)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<Collection<BinaryVariant>>(
            LuminPackSerializer.Serialize<Collection<BinaryVariant>>(new Collection<BinaryVariant>(list))));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ReadOnlyCollection<BinaryVariant>>(
            LuminPackSerializer.Serialize<ReadOnlyCollection<BinaryVariant>>(list.AsReadOnly())));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ObservableCollection<BinaryVariant>>(
            LuminPackSerializer.Serialize<ObservableCollection<BinaryVariant>>(observable)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ReadOnlyObservableCollection<BinaryVariant>>(
            LuminPackSerializer.Serialize<ReadOnlyObservableCollection<BinaryVariant>>(new ReadOnlyObservableCollection<BinaryVariant>(observable))));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<SortedSet<BinaryVariant>>(
            LuminPackSerializer.Serialize<SortedSet<BinaryVariant>>(new SortedSet<BinaryVariant>(list, Comparer<BinaryVariant>.Create((x, y) => x.Kind.CompareTo(y.Kind))))));

        var map = new Dictionary<int, BinaryVariant> { [3] = item };
        expected = LuminPackSerializer.BinaryHash<Dictionary<int, BinaryVariant>>(LuminPackSerializer.Serialize(map));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IDictionary<int, BinaryVariant>>(
            LuminPackSerializer.Serialize<IDictionary<int, BinaryVariant>>(map)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<IReadOnlyDictionary<int, BinaryVariant>>(
            LuminPackSerializer.Serialize<IReadOnlyDictionary<int, BinaryVariant>>(map)));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<ReadOnlyDictionary<int, BinaryVariant>>(
            LuminPackSerializer.Serialize<ReadOnlyDictionary<int, BinaryVariant>>(new ReadOnlyDictionary<int, BinaryVariant>(map))));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<SortedDictionary<int, BinaryVariant>>(
            LuminPackSerializer.Serialize<SortedDictionary<int, BinaryVariant>>(new SortedDictionary<int, BinaryVariant>(map))));
        Assert.Equal(expected, LuminPackSerializer.BinaryHash<SortedList<int, BinaryVariant>>(
            LuminPackSerializer.Serialize<SortedList<int, BinaryVariant>>(new SortedList<int, BinaryVariant>(map))));
    }
}
#endif
