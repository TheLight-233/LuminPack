using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the portable pair layout gate and cursor ownership around the optional ABI slot.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class PaddedPairHookTest : IDisposable
{
    private static int _calls;
    private static bool _accept;

    /// <summary>Clears the process-wide table.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Checks actual field offsets, decline, truncation and overlap before advancing either cursor.</summary>
    /// <param name="version">ABI version.</param><param name="accept">Whether the backend should transfer.</param>
    [Theory]
    [InlineData(9u, true)]
    [InlineData(10u, false)]
    [InlineData(10u, true)]
    public void TransferHonorsWindows(uint version, bool accept)
    {
        _accept = accept;
        _calls = 0;
        LuminPackBurst.Register(new() { Version = version, PaddedPairs = &Transfer });
        const int count = 67;
        var pairs = Enumerable.Range(0, count).Select(i => KeyValuePair.Create((ushort)(i * 801), (byte)(i + 2))).ToArray();
        var array = new byte[3 * count + 2];
        array.AsSpan().Fill(0xCC);
        Span<byte> buffer = array.AsSpan(1, count * 3);
        var writer = new LuminPackWriter(ref buffer);
        bool success = version >= 10 && accept;
        Assert.Equal(success, LuminTreeStorage.TryWritePackedPairs(ref writer, pairs, count));
        Assert.Equal(success ? buffer.Length : 0, writer.Position);
        Assert.Equal(0xCC, array[0]);
        Assert.Equal(0xCC, array[^1]);
        if (!success)
            Assert.All(array, b => Assert.Equal(0xCC, b));

        ReadOnlySpan<byte> alias = MemoryMarshal.AsBytes(pairs.AsSpan());
        var reader = new LuminPackReader(ref alias);
        Assert.False(LuminTreeStorage.TryReadPackedPairs(ref reader, pairs, count));
        Assert.Equal(0, reader.Position);
        var destination = new KeyValuePair<ushort, byte>[count];
        ReadOnlySpan<byte> shortInput = buffer[..^1];
        reader = new LuminPackReader(ref shortInput);
        Assert.False(LuminTreeStorage.TryReadPackedPairs(ref reader, destination, count));
        Assert.Equal(0, reader.Position);
        ReadOnlySpan<byte> input = buffer;
        reader = new LuminPackReader(ref input);
        Assert.Equal(success, LuminTreeStorage.TryReadPackedPairs(ref reader, destination, count));
        Assert.Equal(success ? input.Length : 0, reader.Position);
        Assert.Equal(version >= 10 ? 2 : 0, _calls);
        if (success)
            Assert.Equal(pairs, destination);
        else
            Assert.All(destination, p => Assert.Equal(default, p));
    }

    /// <summary>Copies only the observed key and value bytes when the test backend accepts.</summary>
    /// <param name="source">Input.</param><param name="destination">Output.</param>
    /// <param name="count">Pairs.</param><param name="stride">Pair storage bytes.</param>
    /// <param name="keyOffset">Key offset.</param><param name="keyWidth">Key bytes.</param>
    /// <param name="valueOffset">Value offset.</param><param name="valueWidth">Value bytes.</param>
    /// <param name="expand">Transfer direction.</param><returns>One on success.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Transfer(byte* source, byte* destination, int count, int stride, int keyOffset,
        int keyWidth, int valueOffset, int valueWidth, int expand)
    {
        _calls += count == 67 && stride == 4 && keyOffset == 0 && keyWidth == 2 && valueOffset == 2 && valueWidth == 1 ? 1 : 100;
        if (!_accept)
            return 0;
        for (int i = 0; i < count; i++)
        for (int j = 0; j < 3; j++)
        {
            if (expand == 0)
                destination[3 * i + j] = source[4 * i + j];
            else
                destination[4 * i + j] = source[3 * i + j];
        }
        return 1;
    }
}
