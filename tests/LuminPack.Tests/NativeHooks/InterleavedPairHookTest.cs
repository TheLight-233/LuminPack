using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the optional pair prefix with the real portable reader, writer and scalar tail.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class InterleavedPairHookTest : IDisposable
{
    private static int _calls;
    private static int _prefix;

    /// <summary>Clears the process-wide table.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Checks old tables, declines, impossible counts and exact and partial transfers.</summary>
    /// <param name="version">ABI version.</param><param name="prefix">Backend result in pairs.</param>
    [Theory]
    [InlineData(9u, 67)]
    [InlineData(10u, 0)]
    [InlineData(10u, 68)]
    [InlineData(10u, -1)]
    [InlineData(10u, 64)]
    [InlineData(10u, 67)]
    public void ReaderAndWriterOwnTheTail(uint version, int prefix)
    {
        _calls = 0;
        _prefix = prefix;
        LuminPackBurst.Register(new() { Version = version, InterleavedPairs = &Transfer });
        Verify<byte>();
        Verify<ushort>();
        Verify<uint>();
        Verify<ulong>();
        Assert.Equal(version >= 10 ? 8 : 0, _calls);
    }

    /// <summary>Exercises an unaligned payload and validates every field independently.</summary>
    /// <typeparam name="T">A raw key and value type.</typeparam>
    private static void Verify<T>() where T : unmanaged
    {
        const int count = 67;
        int width = sizeof(T);
        var keys = new T[count];
        var values = new T[count];
        var random = new Random(width + 21);
        var keyBytes = MemoryMarshal.AsBytes(keys.AsSpan());
        var valueBytes = MemoryMarshal.AsBytes(values.AsSpan());
        random.NextBytes(keyBytes);
        random.NextBytes(valueBytes);
        var array = new byte[2 * count * width + 2];
        array.AsSpan().Fill(0xCC);
        Span<byte> buffer = array.AsSpan(1, array.Length - 2);
        var writer = new LuminPackWriter(ref buffer);
        Assert.True(LuminFrozenConstruction.TryWriteInterleavedPairs(ref writer, keys, values, count));
        Assert.Equal(buffer.Length, writer.Position);
        Assert.Equal(0xCC, array[0]);
        Assert.Equal(0xCC, array[^1]);
        for (int i = 0; i < count; i++)
        {
            Assert.True(buffer.Slice(2 * i * width, width).SequenceEqual(keyBytes.Slice(i * width, width)));
            Assert.True(buffer.Slice((2 * i + 1) * width, width).SequenceEqual(valueBytes.Slice(i * width, width)));
        }

        var first = new T[count];
        var second = new T[count];
        ReadOnlySpan<byte> truncated = buffer[..^1];
        var shortReader = new LuminPackReader(ref truncated);
        Assert.False(LuminFrozenConstruction.TryReadInterleavedPairs(ref shortReader, first, second, count));
        Assert.Equal(0, shortReader.Position);
        ReadOnlySpan<byte> input = buffer;
        var reader = new LuminPackReader(ref input);
        Assert.False(LuminFrozenConstruction.TryReadInterleavedPairs(ref reader, first, first, count));
        Assert.Equal(0, reader.Position);
        Assert.True(LuminFrozenConstruction.TryReadInterleavedPairs(ref reader, first, second, count));
        Assert.Equal(input.Length, reader.Position);
        Assert.Equal(keys, first);
        Assert.Equal(values, second);
    }

    /// <summary>Transfers a partial group using independent byte indexing.</summary>
    /// <param name="wire">Wire bytes.</param><param name="keys">Key bytes.</param><param name="values">Value bytes.</param>
    /// <param name="count">Pairs.</param><param name="width">Field size.</param><param name="split">One to read.</param>
    /// <returns>The requested test result.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Transfer(byte* wire, byte* keys, byte* values, int count, int width, int split)
    {
        _calls++;
        if ((uint)_prefix > (uint)count)
            return _prefix;
        for (int i = 0; i < _prefix * width; i++)
        {
            int p = i + i / width * width;
            if (split == 0)
            {
                wire[p] = keys[i];
                wire[p + width] = values[i];
            }
            else
            {
                keys[i] = wire[p];
                values[i] = wire[p + width];
            }
        }
        return _prefix;
    }
}
