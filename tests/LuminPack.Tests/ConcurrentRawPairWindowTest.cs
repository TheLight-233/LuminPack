#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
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

    /// <summary>Checks a collision chain with a removed node, mixed encodings and a key larger than the initial window.</summary>
    [Fact]
    public void StringKeysRespectTheObservedChainAndWriterWindow()
    {
        var map = new ConcurrentDictionary<string, long>(new OneStringBucket());
        foreach (int size in new[] { 0, 1, 7, 8, 16, 17, 31, 64, 65, 4096, 32768 })
        {
            map.TryAdd(new string('é', size), long.MinValue + size);
            map.TryAdd(new string('\u96EA', size), long.MaxValue - size);
        }
        map.TryRemove(new string('\u96EA', 16), out _);
        using var storage = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(storage);
        int header = writer.BeginCollection();
        foreach (var pair in map)
        {
            writer.Write<LuminPackUtf16LengthOptions>(pair.Key);
            writer.CheckBuffer();
            writer.EnsureAdditionalCapacity(sizeof(long));
            writer.Write(pair.Value);
        }
        writer.EndCollection(header, map.Count);
        Assert.True(LuminPackSerializer.Serialize(map).AsSpan().SequenceEqual(writer.GetSpan()));

        // Neither a caller-owned short buffer nor a different profile may publish a partial entry.
        Span<byte> window = stackalloc byte[37];
        window.Fill(0xCD);
        var bounded = new LuminPackWriter(ref window);
        Assert.False(LuminPackCollectionAccess.TryWriteConcurrentStringKeys<LuminPackUtf16LengthOptions, long>(ref bounded, map, out int count));
        Assert.Equal(0, count);
        Assert.Equal(0, bounded.Position);
        Assert.False(window.ContainsAnyExcept((byte)0xCD));
        int position = writer.Position;
        Assert.False(LuminPackCollectionAccess.TryWriteConcurrentStringKeys<LuminPackUtf8LengthOptions, long>(ref writer, map, out count));
        Assert.Equal(0, count);
        Assert.Equal(position, writer.Position);
    }

    /// <summary>Checks the backpatched count and each observed string-key pair while the table resizes.</summary>
    [Fact]
    public async Task StringKeyGrowthCountsOnlyWrittenPairs()
    {
        var map = new ConcurrentDictionary<string, int>(1, 1);
        using var signal = new ManualResetEventSlim();
        var mutator = Task.Run(() =>
        {
            signal.Wait();
            for (int i = 0; i < 4096; i++)
            {
                map.TryAdd(Key(i), ~i);
                if ((i & 3) == 3)
                    map.TryRemove(Key(i - 2), out _);
            }
        });
        signal.Set();
        try
        {
            for (int pass = 0; pass < 12; pass++)
                VerifyKeys(LuminPackSerializer.Serialize(map));
        }
        finally
        {
            await mutator;
        }
        Assert.Equal(3072, VerifyKeys(LuminPackSerializer.Serialize(map)));

        static string Key(int index) => index.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

        static int VerifyKeys(ReadOnlySpan<byte> wire)
        {
            var reader = new LuminPackReader(ref wire);
            int count = reader.Read<int>();
            for (int i = 0; i < count; i++)
            {
                string? key = reader.Read<LuminPackUtf16LengthOptions>((string?)null);
                Assert.Equal(Key(~reader.Read<int>()), key);
            }
            Assert.Equal(wire.Length, reader.Position);
            return count;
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
        Assert.Equal(15_000, WireBytes.Read<int>(buffer.GetSpan()));
    }

    /// <summary>Checks every pair independently of mutations after the traversal.</summary>
    /// <param name="wire">One full counted collection.</param>
    private static void Verify(ReadOnlySpan<byte> wire)
    {
        int count = WireBytes.Read<int>(wire);
        Assert.Equal(wire.Length, sizeof(int) + count * 2 * sizeof(int));
        for (int offset = sizeof(int); offset < wire.Length; offset += 2 * sizeof(int))
        {
            int key = WireBytes.Read<int>(wire[offset..]);
            int value = WireBytes.Read<int>(wire[(offset + sizeof(int))..]);
            Assert.Equal(~key, value);
        }
    }

    private sealed class OneStringBucket : IEqualityComparer<string>
    {
        /// <inheritdoc/>
        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.Ordinal);

        /// <inheritdoc/>
        public int GetHashCode(string obj) => 1;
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
