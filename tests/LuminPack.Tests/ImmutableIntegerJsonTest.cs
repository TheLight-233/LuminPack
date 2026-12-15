#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Immutable;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies immutable construction from complete integer runs and exact weak payload matches.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableIntegerJsonTest
{
    /// <summary>Checks the shared size budget, UTF-8 and UTF-16 inputs and binary storage order.</summary>
    /// <param name="count">The number of decoded integers.</param>
    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(8192)]
    [InlineData(8193)]
    public void MatchesOnlyWithinTheRetentionBudget(int count)
    {
        var items = Enumerable.Range(-11, count).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(items);
        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        ImmutableList<int> list = null!;
        IImmutableList<int> listView = null!;
        LuminPackSerializer.DeserializeJson(json, ref list);
        Assert.Equal(utf8.Length, LuminPackSerializer.DeserializeJson<IImmutableList<int>, LuminPackUtf8LengthOptions>(utf8, ref listView));
        Assert.Equal(items, listView);
        Assert.Equal(count is >= 16 and <= 8192, ReferenceEquals(list, listView));

        ImmutableStack<int> stack = null!;
        IImmutableStack<int> stackView = null!;
        LuminPackSerializer.DeserializeJson(json, ref stack);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref stackView);
        Assert.Equal(count is >= 128 and <= 8192, ReferenceEquals(stack, stackView));
        Assert.Equal(items, stack);
        Assert.Equal(items, stackView);
        Assert.Equal(items, list);
    }

    /// <summary>Verifies a changed value or a failed read cannot publish a stale candidate.</summary>
    [Fact]
    public void QueueChangesAndInvalidSuffixesRespectPriorResults()
    {
        long[] items = Enumerable.Range(0, 180).Select(i => long.MinValue + i).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(items);
        IImmutableQueue<long> first = null!;
        ImmutableQueue<long> current = null!;
        LuminPackSerializer.DeserializeJson(json, ref first);
        LuminPackSerializer.DeserializeJson(json, ref current);
        Assert.Same(first, current);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json[..^1] + ",9223372036854775808]", ref current));
        Assert.Same(first, current);
        var changed = items.ToArray();
        changed[^1] = long.MaxValue;
        LuminPackSerializer.DeserializeJson(System.Text.Json.JsonSerializer.Serialize(changed), ref current);
        Assert.NotSame(first, current);
        Assert.Equal(changed, current);
        Assert.Equal(items, first);
        var other = ImmutableQueue.Create(-1L);
        LuminPackSerializer.DeserializeJson(System.Text.Json.JsonSerializer.Serialize(changed), ref other);
        Assert.NotSame(current, other);
        Assert.Equal(changed, other);
    }

    /// <summary>Checks duplicate, hash collision and out-of-order inputs under the default comparers.</summary>
    [Fact]
    public void SetFactoriesKeepConcreteResultsAndDuplicateSemantics()
    {
        long[] items = Enumerable.Range(0, 41).Reverse().Select(i => ((long)i << 32) | (uint)i).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(items.Concat(items));
        IImmutableSet<long> first = null!;
        ImmutableHashSet<long> hash = null!;
        ImmutableSortedSet<long> sorted = null!;
        LuminPackSerializer.DeserializeJson(json, ref first);
        LuminPackSerializer.DeserializeJson(json, ref hash);
        Assert.Same(first, hash);
        Assert.Equal(items.Length, hash.Count);
        Assert.True(hash.SetEquals(items));
        LuminPackSerializer.DeserializeJson(json, ref sorted);
        var prior = sorted;
        LuminPackSerializer.DeserializeJson(json, ref sorted);
        Assert.Same(prior, sorted);
        Assert.Equal(Enumerable.Reverse(items), sorted);
        LuminPackSerializer.DeserializeJson(json, ref first);
        Assert.IsType<ImmutableHashSet<long>>(first);
        Assert.True(first.SetEquals(items));
    }
}
#endif
