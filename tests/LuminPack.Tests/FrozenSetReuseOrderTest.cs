#if NET10_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks identity and byte order when reusing an immutable binary frozen set.</summary>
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
            Assert.Equal(LuminPackSerializer.Serialize(fresh), LuminPackSerializer.Serialize(target));
        }
    }
}
#endif
