#if LUMINPACK_NEXT_GENERATOR && NET8_0_OR_GREATER
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises immutable storage reuse through generated binary and JSON entries.</summary>
public sealed class ImmutableArrayStorageReuseTest
{
    /// <summary>Checks unaligned records and every possible single-byte difference in short immutable storage.</summary>
    [Fact]
    public void RawImmutableArrayComparesTheCompletePayload()
    {
        // Cover both sides of every 128-byte step as well as the transition to the general reader.
        var steps = Enumerable.Range(5, 4).SelectMany(i => new[] { i * 128 - 1, i * 128, i * 128 + 1 });
        foreach (int length in Enumerable.Range(1, 513).Concat(steps))
        {
            var original = Enumerable.Range(0, length).Select(i => unchecked((byte)(i * 17))).ToImmutableArray();
            var backing = ImmutableCollectionsMarshal.AsArray(original);
            var storage = new byte[sizeof(int) + length + 2];
            Span<byte> record = storage.AsSpan(1, sizeof(int) + length);
            BitConverter.TryWriteBytes(record, length);
            var bytes = record.Slice(sizeof(int));
            original.AsSpan().CopyTo(bytes);
            for (int index = -1; index < length; index++)
            {
                if (index >= 0)
                    bytes[index] ^= 0x80;
                var reader = new LuminPack.Core.LuminPackReader(ref record);
                var value = reader.ReadRawImmutableArray(original);
                Assert.Equal(record.Length, reader.Position);
                Assert.True(value.AsSpan().SequenceEqual(bytes));
                if (index < 0)
                    Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(value));
                else
                {
                    Assert.NotSame(backing, ImmutableCollectionsMarshal.AsArray(value));
                    bytes[index] ^= 0x80;
                    Assert.True(original.AsSpan().SequenceEqual(bytes));
                }
            }
        }
    }

    /// <summary>Checks wide elements across short block boundaries, including equal values with distinct bits.</summary>
    [Fact]
    public void RawImmutableArrayPreservesSignedZeroAndTheFollowingRecord()
    {
        for (int count = 1; count <= 129; count++)
        {
            var original = ImmutableArray.CreateRange(new double[count]);
            var backing = ImmutableCollectionsMarshal.AsArray(original);
            int bytes = count * sizeof(double);
            var buffer = new byte[1 + sizeof(int) + bytes + 1];
            Span<byte> record = buffer.AsSpan(1);
            BitConverter.TryWriteBytes(record, count);
            record[^1] = 42;
            var bits = MemoryMarshal.Cast<byte, long>(record.Slice(sizeof(int), bytes));
            for (int index = 0; index < count; index++)
            {
                bits[index] = long.MinValue;
                var reader = new LuminPack.Core.LuminPackReader(ref record);
                var changed = reader.ReadRawImmutableArray(original);
                Assert.Equal(record.Length - 1, reader.Position);
                Assert.NotSame(backing, ImmutableCollectionsMarshal.AsArray(changed));
                Assert.True(MemoryMarshal.Cast<double, long>(changed.AsSpan()).SequenceEqual(bits));

                var repeat = new LuminPack.Core.LuminPackReader(ref record);
                var same = repeat.ReadRawImmutableArray(changed);
                Assert.Same(ImmutableCollectionsMarshal.AsArray(changed), ImmutableCollectionsMarshal.AsArray(same));
                Assert.Equal(record.Length - 1, repeat.Position);
                Assert.Equal(42, record[^1]);
                bits[index] = 0;
                Assert.True(MemoryMarshal.Cast<double, long>(original.AsSpan()).SequenceEqual(bits));
            }
        }
    }

    /// <summary>Rejects truncated raw records and forged widths without publishing storage or moving the cursor.</summary>
    /// <param name="size">A record in the short or extended comparison range.</param>
    [Theory]
    [InlineData(33)]
    [InlineData(193)]
    public void RawImmutableArrayRejectsInvalidWidthsBeforeReading(int size)
    {
        var current = ImmutableArray.CreateRange(Enumerable.Range(0, size));
        var backing = ImmutableCollectionsMarshal.AsArray(current);
        byte[] data = LuminPackSerializer.Serialize(current);
        for (int length = 0; length < data.Length; length++)
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(data.AsSpan(0, length), ref current));
            Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(current));
        }

        foreach (int count in new[] { -2, int.MinValue, 1, int.MaxValue / sizeof(int), int.MaxValue })
        {
            ReadOnlySpan<byte> header = BitConverter.GetBytes(count);
            var reader = new LuminPack.Core.LuminPackReader(ref header);
            Exception? error = null;
            try
            {
                current = reader.ReadRawImmutableArray(current);
            }
            catch (Exception exception)
            {
                error = exception;
            }
            Assert.NotNull(error);
            if (count >= int.MaxValue / sizeof(int))
                Assert.IsType<OverflowException>(error);
            Assert.Equal(0, reader.Position);
            Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(current));
        }
    }

    /// <summary>Retains the exact backing array only when every incoming byte matches.</summary>
    [Fact]
    public void RawImmutableArrayReusesIdenticalStorage()
    {
        var target = ImmutableArray.Create(1, 2, 3);
        var original = ImmutableCollectionsMarshal.AsArray(target);
        byte[] equal = LuminPackSerializer.Serialize(ImmutableArray.Create(1, 2, 3));
        Assert.Equal(equal.Length, LuminPackSerializer.Deserialize(equal, ref target));
        Assert.Same(original, ImmutableCollectionsMarshal.AsArray(target));

        byte[] changed = LuminPackSerializer.Serialize(ImmutableArray.Create(1, 2, 4));
        Assert.Equal(changed.Length, LuminPackSerializer.Deserialize(changed, ref target));
        Assert.NotSame(original, ImmutableCollectionsMarshal.AsArray(target));
        Assert.Equal(new[] { 1, 2, 4 }, target.AsSpan().ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, original);

        byte[] empty = LuminPackSerializer.Serialize(ImmutableArray<int>.Empty);
        Assert.Equal(empty.Length, LuminPackSerializer.Deserialize(empty, ref target));
        Assert.True(target.IsEmpty);
        byte[] missing = LuminPackSerializer.Serialize(default(ImmutableArray<int>));
        Assert.Equal(missing.Length, LuminPackSerializer.Deserialize(missing, ref target));
        Assert.True(target.IsDefault);
    }

    /// <summary>Checks equal and changing strings without exposing a partially replaced backing array.</summary>
    /// <param name="json">Whether to read a JSON document instead of a binary record.</param>
    /// <param name="index">The slot to replace in the second document.</param>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(false, 5)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    [InlineData(true, 5)]
    public void ImmutableStringsDetachOnTheFirstDifference(bool json, int index)
    {
        var target = ImmutableArray.Create<string?>(new string('x', 9), "", null, new string('\u00e9', 4), new string('\u4e2d', 17), "last");
        var original = target;
        var storage = ImmutableCollectionsMarshal.AsArray(target);
        Read(target);
        Assert.Same(storage, ImmutableCollectionsMarshal.AsArray(target));

        var source = target.SetItem(index, "changed");
        Read(source);
        Assert.NotSame(storage, ImmutableCollectionsMarshal.AsArray(target));
        Assert.Equal(source.AsSpan().ToArray(), target.AsSpan().ToArray());
        Assert.NotEqual("changed", original[index]);
        for (int i = 0; i < target.Length; i++)
        {
            if (i != index)
                Assert.Same(original[i], target[i]);
        }

        var replacement = ImmutableCollectionsMarshal.AsArray(target);
        Read(source);
        Assert.Same(replacement, ImmutableCollectionsMarshal.AsArray(target));
        Read(source.Add(null));
        Assert.Equal(7, target.Length);
        Read(ImmutableArray<string?>.Empty);
        Assert.True(target.IsEmpty);
        Read(default);
        Assert.True(target.IsDefault);

        void Read(ImmutableArray<string?> input)
        {
            if (json)
            {
                string text = LuminPackSerializer.SerializeJson(input);
                LuminPackSerializer.DeserializeJson(text, ref target);
                return;
            }
            byte[] bytes = LuminPackSerializer.Serialize(input);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        }
    }

    /// <summary>Verifies private replacement and string identity on both sides of the short binary path.</summary>
    [Fact]
    public void ShortStringReplacementsKeepUnchangedReferences()
    {
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8VarIntOptions>();
        Check<LuminPackUtf16VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            foreach (int count in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 17 })
            {
                var source = Enumerable.Range(0, count)
                    .Select(i => new string((char)('a' + i), i + 5)).ToImmutableArray();
                var backing = ImmutableCollectionsMarshal.AsArray(source);
                foreach (int index in new[] { 0, count / 2, count - 1 })
                {
                    var target = source;
                    var next = source.SetItem(index, index == 0 && count == 7
                        ? new string('z', 49) : "\u4e2d\ud83d\ude03");
                    byte[] data = LuminPackSerializer.Serialize<ImmutableArray<string>, TOptions>(next);
                    Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<ImmutableArray<string>, TOptions>(
                        data.AsSpan(0, data.Length - 1), ref target));
                    Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(target));
                    Assert.Equal(data.Length, LuminPackSerializer.Deserialize<ImmutableArray<string>, TOptions>(data, ref target));
                    Assert.NotSame(backing, ImmutableCollectionsMarshal.AsArray(target));
                    Assert.Equal(next[index], target[index]);
                    Assert.NotEqual(next[index], source[index]);
                    for (int i = 0; i < count; i++)
                    {
                        if (i != index)
                            Assert.Same(source[i], target[i]);
                    }
                }
            }
        }
    }

    /// <summary>Checks changes, reuse and failure at every byte of a mixed-width immutable suffix.</summary>
    [Fact]
    public void MixedStringSuffixChecksEachRecordBeforePublishing()
    {
        var prior = ImmutableArray.Create<string?>(new string('a', 5), "old", new string('\u00e9', 4),
            new string('\u4e2d', 4), null, "", new string('b', 8), new string('\u4e00', 16),
            new string('c', 16), "d", "ef", new string('g', 17), new string('\u4e2d', 65), "last");
        var source = prior.SetItem(1, "replacement").SetItem(6, new string('\u4e00', 8)).SetItem(13, null);
        var target = prior;
        var original = ImmutableCollectionsMarshal.AsArray(prior);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        for (int cut = 0; cut < bytes.Length; cut++)
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, cut), ref target));
            Assert.Same(original, ImmutableCollectionsMarshal.AsArray(target));
        }

        int offset = sizeof(int) + LuminPackSerializer.Serialize(source[0]).Length + LuminPackSerializer.Serialize(source[1]).Length;
        foreach (int header in new[] { -2, int.MinValue, int.MaxValue, int.MaxValue - 1 })
        {
            byte[] malformed = (byte[])bytes.Clone();
            BitConverter.GetBytes(header).CopyTo(malformed, offset);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(malformed, ref target));
            Assert.Same(original, ImmutableCollectionsMarshal.AsArray(target));
        }

        byte[] shifted = new byte[bytes.Length + 5];
        bytes.CopyTo(shifted, 1);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(shifted.AsSpan(1), ref target));
        Assert.NotSame(original, ImmutableCollectionsMarshal.AsArray(target));
        Assert.Equal(source.ToArray(), target.ToArray());
        Assert.Equal("old", prior[1]);
        Assert.Equal("last", prior[13]);
        for (int i = 0; i < target.Length; i++)
        {
            if (i is not (1 or 6 or 13))
                Assert.Same(prior[i], target[i]);
        }
    }

    /// <summary>Verifies that previous lengths guide dispatch only and each new payload is independently checked.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedStringWidthsUseTheIncomingRecords(bool compact)
    {
        var lengths = new[] { 8, 2, 65, 3, 33, 48, 63, 64, 127, 128, 17, 1, 0 };
        char fill = compact ? '\u00f1' : '\u4e2d';
        var previous = lengths.Select(length => new string(fill, length)).ToImmutableArray();
        var backing = ImmutableCollectionsMarshal.AsArray(previous);
        var incoming = previous.SetItem(0, "changed").SetItem(1, new string(fill, 65))
            .SetItem(2, new string(fill, 2)).SetItem(5, new string(fill, 47) + "!")
            .SetItem(7, new string('a', 64)).SetItem(8, new string(fill, 128));
        byte[] record = LuminPackSerializer.Serialize(incoming);
        var target = previous;
        int offset = sizeof(int);
        foreach (string item in incoming)
        {
            int size = LuminPackSerializer.Serialize(item).Length;
            foreach (int cut in new[] { offset, offset + 3, offset + size - 1 })
            {
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(record.AsSpan(0, cut), ref target));
                Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(target));
            }
            byte[] invalid = (byte[])record.Clone();
            foreach (int header in new[] { -2, int.MinValue, int.MaxValue, int.MaxValue - 1 })
            {
                BitConverter.GetBytes(header).CopyTo(invalid, offset);
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(invalid, ref target));
                Assert.Same(backing, ImmutableCollectionsMarshal.AsArray(target));
            }
            offset += size;
        }
        Assert.Equal(record.Length, offset);
        byte[] shifted = new byte[record.Length + 6];
        record.CopyTo(shifted, 3);
        Assert.Equal(record.Length, LuminPackSerializer.Deserialize(shifted.AsSpan(3), ref target));
        Assert.NotSame(backing, ImmutableCollectionsMarshal.AsArray(target));
        for (int i = 0; i < incoming.Length; i++)
        {
            Assert.Equal(incoming[i], target[i]);
            Assert.Equal(lengths[i], previous[i].Length);
            if (previous[i] == incoming[i])
                Assert.Same(previous[i], target[i]);
        }
    }

    /// <summary>A truncated final record cannot replace the caller's original immutable array.</summary>
    [Fact]
    public void IncompleteStringSuffixNeverPublishesTheChangedPrefix()
    {
        var source = ImmutableArray.Create("new", "same", "last");
        var target = source.SetItem(0, "old");
        var original = ImmutableCollectionsMarshal.AsArray(target);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        for (int length = 0; length < bytes.Length; length++)
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref target));
            Assert.Same(original, ImmutableCollectionsMarshal.AsArray(target));
        }
        string text = LuminPackSerializer.SerializeJson(source);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(text[..^1], ref target));
        Assert.Same(original, ImmutableCollectionsMarshal.AsArray(target));
        Assert.Equal("old", target[0]);
    }
}
#endif
