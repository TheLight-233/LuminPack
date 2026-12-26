#if LUMINPACK_NEXT_GENERATOR && NET8_0_OR_GREATER
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises immutable storage reuse through generated binary and JSON entries.</summary>
public sealed class ImmutableArrayStorageReuseTest
{
    /// <summary>Checks unaligned records and every possible single-byte difference in short immutable storage.</summary>
    [Fact]
    public void RawImmutableArrayComparesTheCompletePayload()
    {
        foreach (int length in Enumerable.Range(1, 139).Concat(new[] { 255, 256, 257, 511, 512, 513 }))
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

    /// <summary>Rejects truncated raw records and forged widths without publishing storage or moving the cursor.</summary>
    [Fact]
    public void RawImmutableArrayRejectsInvalidWidthsBeforeReading()
    {
        var current = ImmutableArray.CreateRange(Enumerable.Range(0, 33));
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
