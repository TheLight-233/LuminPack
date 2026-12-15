#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Buffers.Binary;
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Protects concurrent bucket traversal, bounded raw pairs and actual header counts.</summary>
public sealed class ConcurrentRawPairWindowTest
{
    /// <summary>Checks every partial pair and both sentinels on a single collision chain.</summary>
    [Fact]
    public void ShortWindowsStopBetweenMembers()
    {
        var map = new ConcurrentDictionary<int, long>(new OneBucket());
        for (int i = 0; i < 17; i++)
            map.TryAdd(i, (long)i * 1_000_000_007);
        map.TryRemove(5, out _);
        byte[] expected = map.SelectMany(pair => BitConverter.GetBytes(pair.Key).Concat(BitConverter.GetBytes(pair.Value))).ToArray();
        const int width = sizeof(int) + sizeof(long);
        for (int size = 0; size <= expected.Length; size++)
        {
            byte[] bytes = Enumerable.Repeat((byte)0xBD, expected.Length + 10).ToArray();
            int written = size / width * width + (size % width >= sizeof(int) ? sizeof(int) : 0);
            if (size == expected.Length)
                Assert.Equal(map.Count, Write());
            else
                Assert.ThrowsAny<Exception>(() => Write());
            Assert.True(bytes.AsSpan(5, written).SequenceEqual(expected.AsSpan(0, written)));
            Assert.False(bytes.AsSpan(0, 5).ContainsAnyExcept((byte)0xBD));
            Assert.False(bytes.AsSpan(5 + written).ContainsAnyExcept((byte)0xBD));

            int Write()
            {
                var destination = bytes.AsSpan(5, size);
                var writer = new LuminPackWriter(ref destination);
                return LuminPackCollectionAccess.WriteConcurrentRawPairs(ref writer, map);
            }
        }
    }

    /// <summary>Checks that table growth and replacement preserve each observed key and its value.</summary>
    [Fact]
    public async Task ConcurrentGrowthDoesNotReserveFromAnUnstableCount()
    {
        var map = new ConcurrentDictionary<int, int>(1, 1);
        using var signal = new ManualResetEventSlim();
        var mutator = Task.Run(() =>
        {
            signal.Wait();
            for (int i = 0; i < 20_000; i++)
            {
                map.TryAdd(i, ~i);
                if ((i & 3) == 3)
                    map.TryRemove(i - 2, out _);
            }
        });
        signal.Set();
        try
        {
            for (int pass = 0; pass < 12; pass++)
                Verify(LuminPackSerializer.Serialize(map));
        }
        finally
        {
            await mutator;
        }
        using var buffer = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(in map, buffer);
        Verify(buffer.GetSpan());
        Assert.Equal(15_000, BinaryPrimitives.ReadInt32LittleEndian(buffer.GetSpan()));
    }

    /// <summary>Checks every pair independently of mutations after the traversal.</summary>
    /// <param name="wire">One full counted collection.</param>
    private static void Verify(ReadOnlySpan<byte> wire)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(wire);
        Assert.Equal(wire.Length, sizeof(int) + count * 2 * sizeof(int));
        for (int offset = sizeof(int); offset < wire.Length; offset += 2 * sizeof(int))
        {
            int key = BinaryPrimitives.ReadInt32LittleEndian(wire[offset..]);
            int value = BinaryPrimitives.ReadInt32LittleEndian(wire[(offset + sizeof(int))..]);
            Assert.Equal(~key, value);
        }
    }

    private sealed class OneBucket : IEqualityComparer<int>
    {
        /// <inheritdoc/>
        public bool Equals(int x, int y) => x == y;

        /// <inheritdoc/>
        public int GetHashCode(int obj) => 1;
    }
}
#endif
