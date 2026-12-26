#if NET10_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks identity and byte order when reusing an immutable binary frozen set.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FrozenSetReuseOrderTest
{
    /// <summary>Requires a prior verified result and preserves it when a later record is truncated.</summary>
    [Fact]
    public void StableRawInputKeepsTheVerifiedSet()
    {
        var external = Enumerable.Range(0, 4096).Select(i => i * 17).ToFrozenSet();
        byte[] bytes = LuminPackSerializer.Serialize(external);
        FrozenSet<int>? target = external;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.NotSame(external, target);

        var prior = target;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        bool supported = RuntimeFeature.IsDynamicCodeCompiled && Environment.Version is { Major: 10 or 11, Minor: 0 } &&
            typeof(FrozenSet<int>).Assembly.GetName().Version?.Major == Environment.Version.Major;
        Assert.Equal(supported, ReferenceEquals(prior, target));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(target));

        prior = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
        Assert.Same(prior, target);
    }

    /// <summary>Preserves the first occurrence and public insertion fallback for nonempty builders.</summary>
    /// <summary>Verifies the complete payload before retaining or switching between recorded results.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(256)]
    public void RecurringRawSetsVerifyTheFullInputAndDestination(int count)
    {
        var external = Enumerable.Range(0, count).Select(i => i * 17).ToFrozenSet();
        var other = Enumerable.Range(0, count).Select(i => i * 17 + 1).ToFrozenSet();
        byte[] first = LuminPackSerializer.Serialize(external);
        byte[] second = LuminPackSerializer.Serialize(other);
        FrozenSet<int>? target = external;
        var a = Read(first);
        Assert.NotSame(external, a);
        var b = Read(second);
        Assert.True(a.SetEquals(external));
        Assert.True(b.SetEquals(other));
        bool supported = RuntimeFeature.IsDynamicCodeCompiled && Environment.Version is { Major: 10 or 11, Minor: 0 } &&
            typeof(FrozenSet<int>).Assembly.GetName().Version?.Major == Environment.Version.Major;
        Assert.Equal(supported, ReferenceEquals(a, Read(first)));
        Assert.Equal(supported, ReferenceEquals(b, Read(second)));

        target = null;
        for (int i = 0; i < 3; i++)
        {
            target = null;
            a = Read(first);
            target = null;
            b = Read(second);
        }
        target = null;
        Assert.Equal(supported, ReferenceEquals(a, Read(first)));
        target = null;
        Assert.Equal(supported, ReferenceEquals(b, Read(second)));

        var prior = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(first.AsSpan(0, first.Length - 1), ref target));
        Assert.Same(prior, target);
        var changed = (byte[])first.Clone();
        changed[2 * sizeof(int)] ^= 1;
        var result = Read(changed);
        var expected = external.ToArray();
        expected[1] ^= 1;
        Assert.True(result.SetEquals(expected));
        Assert.True(a.SetEquals(external));
        Assert.True(b.SetEquals(other));

        target = external;
        var supplied = Read(first);
        Assert.NotSame(external, supplied);
        target = external;
        var replacement = Read(first);
        Assert.NotSame(supplied, replacement);
        Assert.Equal(supported, ReferenceEquals(replacement, Read(first)));
        target = supplied;
        Assert.Equal(supported, ReferenceEquals(supplied, Read(first)));

        FrozenSet<int> Read(byte[] bytes)
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            return target!;
        }
    }

    /// <summary>Both recorded results must remain collectable while the decoding thread is alive.</summary>
    [Fact]
    public void RawResultsAreWeak()
    {
        var (first, second) = CreateResults();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(first.TryGetTarget(out _));
        Assert.False(second.TryGetTarget(out _));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference<FrozenSet<int>>, WeakReference<FrozenSet<int>>) CreateResults()
        {
            FrozenSet<int> result = FrozenSet<int>.Empty;
            var first = LuminPackSerializer.Serialize(Enumerable.Range(0, 256).ToFrozenSet());
            var second = LuminPackSerializer.Serialize(Enumerable.Range(4096, 256).ToFrozenSet());
            LuminPackSerializer.Deserialize(first, ref result);
            var left = new WeakReference<FrozenSet<int>>(result);
            LuminPackSerializer.Deserialize(second, ref result);
            return (left, new WeakReference<FrozenSet<int>>(result));
        }
    }

    [Fact]
    public void IntegerBuilderUsesStockOrderAndPreflightsItsWindow()
    {
        var items = new[] { 0U, uint.MaxValue, 17U, 34U, 51U, 0U, 17U, 68U, 34U, uint.MaxValue };
        var expected = new HashSet<uint>(items);
        var wire = LuminPackSerializer.Serialize(items);
        var builder = new HashSet<uint>(items.Length);
        Assert.ThrowsAny<Exception>(() => Fill(wire[..^1]));
        Assert.Empty(builder);
        Fill(wire);
        Assert.Equal(expected.ToArray(), builder.ToArray());
        builder.Clear();
        builder.Add(123);
        Fill(wire);
        Assert.Equal(new[] { 123U }.Concat(expected), builder.ToArray());

        void Fill(byte[] bytes)
        {
            ReadOnlySpan<byte> payload = bytes.AsSpan(sizeof(int));
            var reader = new LuminPackReader(ref payload);
            LuminFrozenConstruction.AddRawSetItems(ref reader, builder, items.Length);
            Assert.Equal(payload.Length, reader.Position);
        }
    }

    /// <summary>Retains the stock reordering of colliding values even when input matches the previous set's item order.</summary>
    [Fact]
    public void CollisionOrderMatchesAStockRead()
    {
        var random = new Random(1729);
        FrozenSet<int>? target = Enumerable.Range(0, 64).Select(_ => random.Next()).ToFrozenSet();
        for (int read = 0; read < 4; read++)
        {
            byte[] bytes = LuminPackSerializer.Serialize(target);
            FrozenSet<int>? fresh = null;
            LuminPackSerializer.Deserialize(bytes, ref fresh);
            LuminPackSerializer.Deserialize(bytes, ref target);
            var entries = LuminPackSerializer.Deserialize<int[]>(bytes);
            var expected = entries.ToHashSet().ToFrozenSet();
            Assert.Equal(expected.ToArray(), fresh!.ToArray());
            Assert.Equal(expected.ToArray(), target!.ToArray());
            Assert.Equal(LuminPackSerializer.Serialize(fresh), LuminPackSerializer.Serialize(target));
        }
    }
}
#endif
