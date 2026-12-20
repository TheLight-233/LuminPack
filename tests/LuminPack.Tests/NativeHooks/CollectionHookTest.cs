using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies that only validated storage reaches the optional collection entry.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class CollectionHookTest : IDisposable
{
    private static int _calls;

    /// <summary>Restores ordinary Core dispatch.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Declining a complete expansion must preserve the same metadata and raw bytes on each ABI.</summary>
    /// <param name="version">Registered ABI.</param><param name="calls">Expected calls after a valid transfer.</param>
    [Theory]
    [InlineData(8, 0)]
    [InlineData(9, 1)]
    public void DensePairsKeepEntryProofsAndPortableFallback(int version, int calls)
    {
        _calls = 0;
        LuminPackBurst.Register(new() { Version = (uint)version, TransferCollection = &Decline });
        const int count = 35;
        var dictionary = new Dictionary<int, int>(count);
        Assert.True(LuminPackMarshal.TryGetDictionaryView(dictionary, out var view));
        var input = new byte[1 + count * 8];
        new Random(328).NextBytes(input);
        Assert.False(LuminPackMarshal.TryExpandDenseRawPairs(input.AsSpan(2), view, count));
        Assert.False(LuminPackMarshal.TryExpandDenseRawPairs(MemoryMarshal.AsBytes(view._entries.AsSpan()), view, count));
        Assert.Equal(0, _calls);
        Assert.True(LuminPackMarshal.TryExpandDenseRawPairs(input.AsSpan(1), view, count));
        Assert.Equal(calls, _calls);
        var words = MemoryMarshal.Cast<byte, int>(input.AsSpan(1));
        for (int i = 0; i < count; i++)
        {
            var entry = view._entries[i];
            Assert.Equal(0u, entry.HashCode);
            Assert.Equal(0, entry.Next);
            Assert.Equal(words[2 * i], entry.Key);
            Assert.Equal(words[2 * i + 1], entry.Value);
        }
    }

    /// <summary>Records the valid expansion and leaves the output untouched.</summary>
    /// <param name="input">Packed bytes.</param><param name="output">Fresh entries.</param>
    /// <param name="count">Complete pairs.</param><param name="operation">Transfer direction.</param>
    /// <returns>Zero to use Core.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Decline(byte* input, byte* output, int count, int operation)
    {
        _calls += operation == 1 && count == 35 && input != output ? 1 : 100;
        return 0;
    }
}
