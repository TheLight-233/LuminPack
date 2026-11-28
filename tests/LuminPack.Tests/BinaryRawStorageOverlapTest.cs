using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks overlapping destinations for the public raw collection readers.</summary>
public sealed class BinaryRawStorageOverlapTest
{
    /// <summary>Copies the full payload into the original slice and preserves bytes outside that slice.</summary>
    /// <param name="count">The number of Int32 elements.</param>
    /// <param name="displacement">The byte offset of the destination from the payload.</param>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [InlineData(6, -4)]
    [InlineData(6, 4)]
    [InlineData(8, 1)]
    [InlineData(64, -1)]
    [InlineData(64, 0)]
    [InlineData(64, 4)]
    [InlineData(64, 256)]
    public void TypedSpanReadersKeepAliasedPayload(int count, int displacement)
    {
        const int frameStart = 16;
        const int payloadStart = frameStart + sizeof(int);
        int bytes = count * sizeof(int);
        int destinationStart = payloadStart + displacement;
        var storage = new byte[payloadStart + bytes * 2 + sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(storage.AsSpan(frameStart), count);
        for (int i = 0; i < bytes; i++)
            storage[payloadStart + i] = unchecked((byte)(i + 1 + i / 251));

        var expected = (byte[])storage.Clone();
        expected.AsSpan(payloadStart, bytes).CopyTo(expected.AsSpan(destinationStart, bytes));
        var framedStorage = (byte[])storage.Clone();

        ReadOnlySpan<byte> input = storage.AsSpan(0, payloadStart + bytes);
        var advancing = new LuminPackReader(ref input);
        advancing.Advance(payloadStart);
        advancing.Read(MemoryMarshal.Cast<byte, int>(storage.AsSpan(destinationStart, bytes)));
        Assert.Equal(payloadStart + bytes, advancing.Position);
        Assert.Equal(expected, storage);

        var destination = MemoryMarshal.Cast<byte, int>(framedStorage.AsSpan(destinationStart, bytes));
        int consumed = LuminPackReader.Read(framedStorage.AsSpan(frameStart, sizeof(int) + bytes),
            ref destination, count: 0, header: true, compressed: false);
        Assert.Equal(sizeof(int) + bytes, consumed);
        Assert.Equal(count, destination.Length);
        Assert.True(count == 0 || Unsafe.AreSame(ref MemoryMarshal.GetReference(destination),
            ref Unsafe.As<byte, int>(ref framedStorage[destinationStart])));
        Assert.Equal(expected, framedStorage);
    }

    /// <summary>Reuses an array that is also the exact headerless payload.</summary>
    [Fact]
    public void HeaderlessArrayExactAliasKeepsTheOriginalArray()
    {
        int[] original = [241, 730, 445, 919, 821, 154, 764, 623];
        int[]? target = (int[])original.Clone();
        var sameStorage = target;
        int consumed = LuminPackReader.Read(MemoryMarshal.AsBytes(target.AsSpan()), ref target,
            original.Length, header: false, compressed: false);

        Assert.Equal(original.Length * sizeof(int), consumed);
        Assert.Same(sameStorage, target);
        Assert.Equal(original, target);
    }
}
