using System.Collections.Immutable;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the cutoff and input ownership of the direct immutable queue read.</summary>
public sealed class ImmutableQueueWindowTest
{
#if NET10_0_OR_GREATER
    /// <summary>Only a complete immutable front chain may be shared by a replacement root.</summary>
    [Fact]
    public void RewrappingRequiresAnEmptyBackStack()
    {
        int[] values = [7, 2, -5, 0, 13];
        var original = LuminPackCollectionAccess.CreateImmutableQueue<int>(values);
        var replacement = LuminPackCollectionAccess.RewrapImmutableQueue(original);
        if (replacement is not null)
        {
            Assert.NotSame(original, replacement);
            Assert.Equal(values, replacement.ToArray());
            Assert.True(LuminPackCollectionAccess.TryGetImmutableQueueStacks(original, out var front, out _));
            Assert.True(LuminPackCollectionAccess.TryGetImmutableQueueStacks(replacement, out var reused, out _));
            Assert.Same(front, reused);
        }

        var split = original.Enqueue(99);
        Assert.Null(LuminPackCollectionAccess.RewrapImmutableQueue(split));
        Assert.Equal(values.Append(99), split);
        Assert.Null(LuminPackCollectionAccess.RewrapImmutableQueue(split));
        Assert.Equal(values, original.ToArray());
        Assert.Null(LuminPackCollectionAccess.RewrapImmutableQueue(ImmutableQueue<int>.Empty));
        Assert.Same(ImmutableQueue<int>.Empty, LuminPackCollectionAccess.CreateImmutableQueue<int>(ReadOnlySpan<int>.Empty));
        Assert.Same(ImmutableStack<int>.Empty, LuminPackCollectionAccess.CreateImmutableStack<int>(ReadOnlySpan<int>.Empty));
    }
#endif

    /// <summary>Checks a truncated and a complete unaligned payload across the direct-read cutoff.</summary>
    /// <param name="count">The number of queued elements.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    public void UnalignedInputIsValidatedAndNeverRetained(int count)
    {
        var expected = ImmutableQueue.CreateRange(Enumerable.Range(-4, count));
        byte[] payload = LuminPackSerializer.Serialize(expected);
        byte[] unaligned = new byte[1 + payload.Length];
        payload.CopyTo(unaligned, 1);
        var target = ImmutableQueue.Create(71);
        var original = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(unaligned.AsSpan(1, payload.Length - 1), ref target));
        Assert.Same(original, target);
        Assert.Equal(payload.Length, LuminPackSerializer.Deserialize(unaligned.AsSpan(1), ref target));
        Array.Clear(unaligned);
        Assert.Equal(expected.ToArray(), target.ToArray());
    }
}
