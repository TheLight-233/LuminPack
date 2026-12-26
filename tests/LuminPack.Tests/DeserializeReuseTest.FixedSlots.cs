using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

public partial class DeserializeReuseTest
{
    /// <summary>Checks scalar fallback for padded fields, shared destinations and a short final null marker.</summary>
    [Fact]
    public void FixedSlotsRespectFieldOffsetsAndTheInputWindow()
    {
        var first = new PaddedSlot { Kind = -8, Number = 23, Code = 17 };
        var second = new PaddedSlot { Kind = 35, Number = long.MinValue, Code = -71 };
        Assert.NotEqual((nint)sizeof(short), Unsafe.ByteOffset(ref Unsafe.As<short, byte>(ref first.Kind),
            ref Unsafe.As<long, byte>(ref first.Number)));
        PaddedSlot?[] items = [first, null, second, first, null];
        byte[] bytes = LuminPackSerializer.Serialize(items);
        Assert.Equal(sizeof(int) + items.Length + 3 * (sizeof(short) + sizeof(long) + sizeof(int)), bytes.Length);
        var envelope = new byte[3 + bytes.Length + 1];
        bytes.CopyTo(envelope, 3);
        envelope[^1] = 0x5A;
        ReadOnlySpan<byte> input = envelope;
        var reader = new LuminPackReader(ref input);
        reader.Advance(3);
        var shared = new PaddedSlot();
        PaddedSlot?[] slots = [shared, new(), shared, null, new()];
        var original = slots;
        LuminPackSerializer.Deserialize(ref reader, ref slots);
        Assert.Same(original, slots);
        Assert.Same(shared, slots[0]);
        Assert.Same(shared, slots[2]);
        Assert.Equal((second.Kind, second.Number, second.Code), (shared.Kind, shared.Number, shared.Code));
        Assert.Null(slots[1]);
        var created = Assert.IsType<PaddedSlot>(slots[3]);
        Assert.Equal((first.Kind, first.Number, first.Code), (created.Kind, created.Number, created.Code));
        Assert.Null(slots[4]);
        Assert.Equal(3 + bytes.Length, reader.Position);
        Assert.Equal((byte)0x5A, reader.Read<byte>());
    }

    /// <summary>Checks the last complete record and the shorter null suffix at every input alignment.</summary>
    [Fact]
    public void FixedSlotsLeaveTrailingInputUntouched()
    {
        var entry = new FlagSlot { Index = 42, Value = -7, Valid = true };
        int width = LuminPackSerializer.Serialize(entry).Length;
        for (int tail = 0; tail <= width; ++tail)
        {
            var values = new FlagSlot?[tail + 3];
            values[0] = values[2] = entry;
            byte[] bytes = LuminPackSerializer.Serialize(values);
            for (int offset = 0; offset < 8; ++offset)
            {
                byte[] storage = new byte[offset + bytes.Length + 1];
                bytes.CopyTo(storage, offset);
                storage[^1] = 0x6E;
                ReadOnlySpan<byte> input = storage;
                var reader = new LuminPackReader(ref input);
                reader.Advance(offset);
                var first = new FlagSlot();
                var slots = Enumerable.Repeat<FlagSlot?>(first, values.Length).ToArray();
                slots[2] = null;
                LuminPackSerializer.Deserialize(ref reader, ref slots);
                Assert.Same(first, slots[0]);
                Assert.Equal(42, first.Index);
                Assert.Equal(-7, slots[2]?.Value);
                Assert.True(slots[2]?.Valid);
                Assert.Null(slots[1]);
                for (int i = 3; i < slots.Length; ++i)
                    Assert.Null(slots[i]);
                Assert.Equal(offset + bytes.Length, reader.Position);
                Assert.Equal((byte)0x6E, reader.Read<byte>());
            }
        }
    }

    /// <summary>Replays every incomplete record and both invalid marker kinds at the first unfinished list slot.</summary>
    [Fact]
    public void FixedSlotsLeaveAnInvalidSuffixToTheCheckedReader()
    {
        var first = new FlagSlot { Index = 71, Value = 23, Valid = true };
        var last = new FlagSlot { Index = 19, Value = 97 };
        byte[] bytes = LuminPackSerializer.Serialize(new List<FlagSlot?> { first, null, last });
        int marker = sizeof(int) + LuminPackSerializer.Serialize(first).Length + 1;
        for (int length = marker; length < bytes.Length; length++)
        {
            var seed = new FlagSlot();
            var tail = new FlagSlot { Index = -5, Value = -7, Valid = true };
            var slots = new List<FlagSlot?> { seed, new(), tail };
            Exception? error = Record.Exception(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref slots));
            Assert.Equal("LuminPackException", error?.GetType().Name);
            Assert.Same(seed, slots[0]);
            Assert.Equal((71, 23, true), (seed.Index, seed.Value, seed.Valid));
            Assert.Null(slots[1]);
            Assert.Same(tail, slots[2]);
            Assert.Equal((-5, -7, true), (tail.Index, tail.Value, tail.Valid));
        }

        foreach (int index in new[] { marker, bytes.Length - 1 })
        {
            var corrupt = (byte[])bytes.Clone();
            corrupt[index] = 254;
            var slots = new List<FlagSlot?> { null, new(), null };
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(corrupt, ref slots));
            Assert.Equal(71, slots[0]?.Index);
            Assert.Null(slots[1]);
            if (index == marker)
                Assert.Null(slots[2]);
            else
                Assert.Equal(19, slots[2]?.Index);
        }
    }

    [LuminPackable, StructLayout(LayoutKind.Explicit, Size = 32)]
    public sealed class PaddedSlot
    {
        [FieldOffset(0)] public short Kind;
        [FieldOffset(8)] public long Number;
        [FieldOffset(24)] public int Code;
    }

    [LuminPackable]
    public sealed class FlagSlot
    {
        public int Index;
        public int Value;
        public bool Valid;
    }
}
