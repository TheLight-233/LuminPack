#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks complete and incremental binary reads of nullable primitive roots.</summary>
public sealed class NativeNullableRootTest
{
    /// <summary>Exercises narrow, unaligned, native-width and floating-point representations.</summary>
    [Fact]
    public void PrimitiveRootsPreserveThePayloadBits()
    {
        Assert.Equal(byte.MaxValue, LuminPackSerializer.Deserialize<byte?>(LuminPackSerializer.Serialize<byte?>(byte.MaxValue)));
        Assert.Equal(short.MinValue, LuminPackSerializer.Deserialize<short?>(LuminPackSerializer.Serialize<short?>(short.MinValue)));
        Assert.Equal(char.MaxValue, LuminPackSerializer.Deserialize<char?>(LuminPackSerializer.Serialize<char?>(char.MaxValue)));
        Assert.Equal(long.MinValue, LuminPackSerializer.Deserialize<long?>(LuminPackSerializer.Serialize<long?>(long.MinValue)));
        Assert.Equal(nuint.MaxValue, LuminPackSerializer.Deserialize<nuint?>(LuminPackSerializer.Serialize<nuint?>(nuint.MaxValue)));

        const int singleBits = 0x7fc01337;
        float? single = BitConverter.Int32BitsToSingle(singleBits);
        Assert.Equal(singleBits, BitConverter.SingleToInt32Bits(LuminPackSerializer.Deserialize<float?>(
            LuminPackSerializer.Serialize(single))!.Value));
        const long doubleBits = 0x7ff8000000001234L;
        double? wide = BitConverter.Int64BitsToDouble(doubleBits);
        Assert.Equal(doubleBits, BitConverter.DoubleToInt64Bits(LuminPackSerializer.Deserialize<double?>(
            LuminPackSerializer.Serialize(wide))!.Value));
        Assert.Null(LuminPackSerializer.Deserialize<long?>(new byte[] { byte.MaxValue }));
    }

    /// <summary>Reads exactly one marker and its optional payload, even when the input aliases the destination.</summary>
    [Fact]
    public void IncrementalReadConsumesOneRecordAndPublishesAfterLoading()
    {
        int? target = 83;
        const int expected = int.MinValue + 0x1234;
        byte[] record = LuminPackSerializer.Serialize<int?>(expected);
        Assert.Equal(1 + sizeof(int), record.Length);
        var input = new byte[record.Length + 2];
        record.CopyTo(input, 1);
        input[^1] = byte.MaxValue;
        Assert.Equal(record.Length, LuminPackSerializer.Deserialize(input.AsSpan(1), ref target));
        Assert.Equal(expected, target);
        Assert.Equal(1, LuminPackSerializer.Deserialize(input.AsSpan(input.Length - 1), ref target));
        Assert.Null(target);

        Span<byte> storage = MemoryMarshal.CreateSpan(ref Unsafe.As<int?, byte>(ref target), Unsafe.SizeOf<int?>());
        record.CopyTo(storage);
        Assert.Equal(record.Length, LuminPackSerializer.Deserialize<int?, LuminPackUtf8LengthOptions>(storage, ref target));
        Assert.Equal(expected, target);
    }

    /// <summary>Rejects every incomplete present record and invalid marker before changing the target.</summary>
    [Fact]
    public void MalformedInputLeavesExistingValueIntact()
    {
        long? target = 37;
        var bytes = LuminPackSerializer.Serialize<long?>(long.MaxValue);
        for (int i = 0; i < bytes.Length; i++)
        {
            var error = Record.Exception(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, i), ref target));
            Assert.Equal("LuminPackException", error?.GetType().Name);
            Assert.Equal(37L, target);
        }
        for (int marker = 1; marker < byte.MaxValue; marker++)
        {
            bytes[0] = (byte)marker;
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Equal(37L, target);
        }
    }
}
#endif
