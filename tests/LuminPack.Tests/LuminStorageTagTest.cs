using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the one-byte storage layout tag and the conversion between layout models.</summary>
public class LuminStorageTagTest
{
    /// <summary>Rejects a model whose field extends beyond one element, before any raw transfer.</summary>
    [Fact]
    public void InvalidModelIsNeverPublished()
    {
        var failure = Assert.Throws<TypeInitializationException>(() => LuminStorageTag<byte, InvalidLayout>.WidthOf(1));
        Assert.IsType<System.IO.InvalidDataException>(failure.InnerException);
    }

    private readonly struct InvalidLayout : ILuminStorageLayout
    {
        public int WireSize => 1;
        public int ModelCount => 1;
        /// <inheritdoc/>
        public int ModelSize(int tag) => 1;
        /// <inheritdoc/>
        public void Describe(Span<int> storageOffsets) => storageOffsets[0] = 0;
        /// <inheritdoc/>
        public void DescribeModel(int tag, Span<int> storageOffsets) => storageOffsets[0] = 1;
    }

    /// <summary>Checks that a layout equal to a model is written as one native block under that model's tag.</summary>
    [Fact]
    public void NativeLayoutIsWrittenAsABlock()
    {
        var source = Elements(5);
        int stride = Unsafe.SizeOf<TagSample>();
        int secondOffset = (int)Unsafe.ByteOffset(ref source[0].A, ref Unsafe.As<long, byte>(ref source[0].B));
        Span<byte> native = MemoryMarshal.AsBytes(source.AsSpan());
        for (int index = 0; index < source.Length; index++)
            native.Slice(index * stride + 1, secondOffset - 1).Fill(0xA5);

        byte[] wire = new byte[5 * LuminStorageTag<TagSample, TagSampleLayout>.MaxWidth];
        LuminStorageTag<TagSample, TagSampleLayout>.Pack(ref source[0], source.Length, ref wire[0]);
        int width = LuminStorageTag<TagSample, TagSampleLayout>.Width;
        Assert.Equal(stride, width);
        Assert.True(LuminStorageTag<TagSample, TagSampleLayout>.Tag is 1 or 2);
        Assert.True(native.SequenceEqual(wire.AsSpan(0, native.Length)));
        var restored = new TagSample[5];
        LuminStorageTag<TagSample, TagSampleLayout>.Unpack(LuminStorageTag<TagSample, TagSampleLayout>.Tag, ref wire[0], 5, ref restored[0]);
        Assert.Equal(source, restored);
        Assert.True(native.SequenceEqual(MemoryMarshal.AsBytes(restored.AsSpan())));
    }

    /// <summary>Checks reading elements written by a process with the other model's alignment.</summary>
    [Fact]
    public void ForeignModelIsConvertedToTheLocalLayout()
    {
        var source = Elements(4);
        foreach (byte tag in new byte[] { 1, 2 })
        {
            int width = LuminStorageTag<TagSample, TagSampleLayout>.WidthOf(tag);
            Assert.Equal(tag == 1 ? 16 : 12, width);
            byte[] wire = new byte[4 * width];
            for (int index = 0; index < source.Length; index++)
            {
                wire[index * width] = source[index].A;
                BitConverter.TryWriteBytes(wire.AsSpan(index * width + (tag == 1 ? 8 : 4), 8), source[index].B);
            }
            var restored = new TagSample[4];
            LuminStorageTag<TagSample, TagSampleLayout>.Unpack(tag, ref wire[0], 4, ref restored[0]);
            Assert.Equal(source, restored);
        }
    }

    /// <summary>Checks that a reused destination receives complete values from a shared storage range.</summary>
    /// <param name="foreign">Whether the source uses the other modeled layout.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingReadsRetainAllElements(bool foreign)
    {
        var expected = Elements(17);
        byte localTag = LuminStorageTag<TagSample, TagSampleLayout>.Tag;
        byte tag = foreign ? (byte)(3 - localTag) : localTag;
        int wireWidth = LuminStorageTag<TagSample, TagSampleLayout>.WidthOf(tag);
        int nativeWidth = Unsafe.SizeOf<TagSample>();
        var buffer = new byte[Math.Max(expected.Length * nativeWidth, 1 + expected.Length * wireWidth)];
        for (int index = 0; index < expected.Length; index++)
        {
            int offset = 1 + index * wireWidth;
            buffer[offset] = expected[index].A;
            BitConverter.TryWriteBytes(buffer.AsSpan(offset + (tag == 1 ? 8 : 4), 8), expected[index].B);
        }

        var destination = MemoryMarshal.Cast<byte, TagSample>(buffer.AsSpan(0, expected.Length * nativeWidth));
        LuminStorageTag<TagSample, TagSampleLayout>.Unpack(tag, ref buffer[1], expected.Length, ref destination[0]);
        Assert.Equal(expected, destination.ToArray());
    }

    /// <summary>Uses the first matching tag for direct copies and keeps later matching tags readable.</summary>
    /// <param name="overlap">Whether the source shares the destination storage.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateMatchingModelsKeepTheirTags(bool overlap)
    {
        var expected = Elements(17);
        var restored = new TagSample[expected.Length];
        var wire = MemoryMarshal.AsBytes(expected.AsSpan());
        Assert.Equal((byte)2, LuminStorageTag<TagSample, DuplicateNativeLayout>.Tag);
        foreach (byte tag in new byte[] { 2, 3 })
        {
            Span<byte> source = wire;
            if (overlap)
            {
                source = MemoryMarshal.AsBytes(restored.AsSpan());
                wire.CopyTo(source);
            }
            LuminStorageTag<TagSample, DuplicateNativeLayout>.Unpack(tag, ref source[0], expected.Length, ref restored[0]);
            Assert.Equal(expected, restored);
            Array.Clear(restored);
        }
    }

    /// <summary>Checks that a layout matching no model is converted to the canonical model on write and back on read.</summary>
    [Fact]
    public void UnknownLocalLayoutUsesTheCanonicalModel()
    {
        var source = Elements(3);
        Assert.Equal(1, LuminStorageTag<TagSample, ShiftedLayout>.Tag);
        int width = LuminStorageTag<TagSample, ShiftedLayout>.Width;
        Assert.Equal(16, width);
        // Fill the destination with noise: the converted form must not depend on it.
        byte[] wire = new byte[3 * width];
        wire.AsSpan().Fill(0xAB);
        LuminStorageTag<TagSample, ShiftedLayout>.Pack(ref source[0], 3, ref wire[0]);
        for (int index = 0; index < 3; index++)
        {
            Assert.Equal(source[index].A, wire[index * width + 8]);
            Assert.Equal(source[index].B, BitConverter.ToInt64(wire, index * width));
            Assert.All(wire.AsSpan(index * width + 9, 7).ToArray(), padding => Assert.Equal(0, padding));
        }
        var restored = new TagSample[3];
        LuminStorageTag<TagSample, ShiftedLayout>.Unpack(1, ref wire[0], 3, ref restored[0]);
        Assert.Equal(source, restored);
    }

    /// <summary>Checks that an unknown tag from untrusted input is rejected.</summary>
    [Fact]
    public void UnknownTagIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => LuminStorageTag<TagSample, TagSampleLayout>.WidthOf(0));
        Assert.Throws<InvalidDataException>(() => LuminStorageTag<TagSample, TagSampleLayout>.WidthOf(3));
        Assert.Throws<InvalidDataException>(() => LuminStorageTag<TagSample, TagSampleLayout>.WidthOf(255));
    }

    /// <summary>Creates distinct elements.</summary>
    /// <param name="count">The element count.</param>
    /// <returns>The elements.</returns>
    private static TagSample[] Elements(int count)
    {
        var elements = new TagSample[count];
        for (int index = 0; index < count; index++)
            elements[index] = new TagSample { A = (byte)(index + 1), B = 0x0102030405060708L * (index + 1) };
        return elements;
    }

    /// <summary>Supplies a foreign model followed by two matching models with distinct tags.</summary>
    private struct DuplicateNativeLayout : ILuminStorageLayout
    {
        private int _lastDescribed;

        /// <inheritdoc/>
        public int WireSize => 9;

        /// <inheritdoc/>
        public int ModelCount => 3;

        /// <inheritdoc/>
        public int ModelSize(int tag)
        {
            Assert.Equal(_lastDescribed, tag);
            return Unsafe.SizeOf<TagSample>();
        }

        /// <inheritdoc/>
        public void Describe(Span<int> storageOffsets) => default(TagSampleLayout).Describe(storageOffsets);

        /// <inheritdoc/>
        public void DescribeModel(int tag, Span<int> storageOffsets)
        {
            Assert.Equal(_lastDescribed + 1, tag);
            foreach (int offset in storageOffsets)
                Assert.Equal(0, offset);
            default(TagSampleLayout).Describe(storageOffsets);
            if (tag == 1)
                (storageOffsets[0], storageOffsets[1]) = (storageOffsets[1], storageOffsets[0]);
            _lastDescribed = tag;
        }
    }
}

/// <summary>A padded struct whose alignment differs between 32-bit and 64-bit processes.</summary>
public struct TagSample : IEquatable<TagSample>
{
    /// <summary>The narrow member preceding padding.</summary>
    public byte A;

    /// <summary>The wide member.</summary>
    public long B;

    /// <summary>Compares the data members.</summary>
    /// <param name="other">The other value.</param>
    /// <returns>Whether both members are equal.</returns>
    public bool Equals(TagSample other) => A == other.A && B == other.B;
}

/// <summary>Models <see cref="TagSample"/> with 8-byte and 4-byte alignment of the wide member.</summary>
public readonly struct TagSampleLayout : ILuminStorageLayout
{
    /// <summary>Gets the packed data width.</summary>
    public int WireSize => 9;

    /// <summary>Gets the model count.</summary>
    public int ModelCount => 2;

    /// <summary>Gets the element width of a model.</summary>
    /// <param name="tag">The model tag.</param>
    /// <returns>The width including padding.</returns>
    public int ModelSize(int tag) => tag == 1 ? 16 : 12;

    /// <summary>Probes the running layout from actual field addresses.</summary>
    /// <param name="storageOffsets">One entry per packed data byte.</param>
    public void Describe(Span<int> storageOffsets)
    {
        TagSample probe = default;
        ref byte origin = ref Unsafe.As<TagSample, byte>(ref probe);
        int a = (int)Unsafe.ByteOffset(ref origin, ref Unsafe.As<byte, byte>(ref probe.A));
        int b = (int)Unsafe.ByteOffset(ref origin, ref Unsafe.As<long, byte>(ref probe.B));
        storageOffsets[0] = a;
        for (int index = 0; index < 8; index++) storageOffsets[1 + index] = b + index;
    }

    /// <summary>Lists the generated offsets of a model.</summary>
    /// <param name="tag">The model tag.</param>
    /// <param name="storageOffsets">One entry per packed data byte.</param>
    public void DescribeModel(int tag, Span<int> storageOffsets)
    {
        storageOffsets[0] = 0;
        int b = tag == 1 ? 8 : 4;
        for (int index = 0; index < 8; index++) storageOffsets[1 + index] = b + index;
    }
}

/// <summary>A layout whose only model places the members in the opposite order, so the running layout never matches it.</summary>
public readonly struct ShiftedLayout : ILuminStorageLayout
{
    /// <summary>Gets the packed data width.</summary>
    public int WireSize => 9;

    /// <summary>Gets the model count.</summary>
    public int ModelCount => 1;

    /// <summary>Gets the element width of the model.</summary>
    /// <param name="tag">The model tag.</param>
    /// <returns>The width including padding.</returns>
    public int ModelSize(int tag) => 16;

    /// <summary>Probes the running layout from actual field addresses.</summary>
    /// <param name="storageOffsets">One entry per packed data byte.</param>
    public void Describe(Span<int> storageOffsets) => default(TagSampleLayout).Describe(storageOffsets);

    /// <summary>Lists the generated offsets of the model: the wide member first, the narrow member last.</summary>
    /// <param name="tag">The model tag.</param>
    /// <param name="storageOffsets">One entry per packed data byte.</param>
    public void DescribeModel(int tag, Span<int> storageOffsets)
    {
        storageOffsets[0] = 8;
        for (int index = 0; index < 8; index++) storageOffsets[1 + index] = index;
    }
}
