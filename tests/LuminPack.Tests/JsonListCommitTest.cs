#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Code;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks complete JSON runs published into new, existing and overlapping list storage.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonListCommitTest
{
    /// <summary>A subtype must never donate or receive direct storage.</summary>
    private sealed class DerivedList : List<int> { }

    /// <summary>Growth retains the exact list and leaves outstanding views of its old array alone.</summary>
    /// <param name="previous">The old count and capacity.</param>
    /// <param name="count">The number of validated values.</param>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 3)]
    [InlineData(4, 8)]
    [InlineData(63, 64)]
    [InlineData(64, 65)]
    [InlineData(128, 256)]
    public void GrowthReplacesOnlyTheBackingArray(int previous, int count)
    {
        var before = Enumerable.Repeat(-7, previous).ToArray();
        var target = new List<int>(before);
        var original = target;
        var enumerator = target.GetEnumerator();
        var old = CollectionsMarshal.AsSpan(target);
        int[] expected = Enumerable.Range(1, count).ToArray();
        byte[] json = Encoding.UTF8.GetBytes("[" + string.Join(",", expected) + "]");
        LuminPackSerializer.DeserializeJson<List<int>, StrictUtf8>(json, ref target);
        Assert.Same(original, target);
        Assert.Equal(count, target.Capacity);
        Assert.Equal(expected, target);
        Assert.Equal(before, old.ToArray());
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        target.Add(-3);
        Assert.Equal(-3, target[^1]);
    }

    /// <summary>Same-size and empty commits invalidate prior enumerators even when values agree.</summary>
    [Fact]
    public void ExistingStoragePublishesOneCompleteRun()
    {
        var list = new List<int>(8) { 1, 2, 3, 4, 5 };
        var storage = CollectionsMarshal.AsSpan(list);
        var enumerator = list.GetEnumerator();
        Assert.Same(list, LuminPackMarshal.CommitJsonList<int>(list, storage));
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        Assert.Same(list, LuminPackMarshal.CommitJsonList<int>(list, storage.Slice(2)));
        Assert.Equal(new[] { 3, 4, 5 }, list);
        Assert.Equal(8, list.Capacity);
        Assert.Same(list, LuminPackMarshal.CommitJsonList<int>(list, storage));
        Assert.Equal(new[] { 3, 4, 5, 4, 5 }, list);
        storage[0] = 9;
        Assert.Equal(9, list[0]);
        list.Clear();
        enumerator = list.GetEnumerator();
        Assert.Same(list, LuminPackMarshal.CommitJsonList<int>(list, []));
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        Assert.Equal(8, list.Capacity);
    }

    /// <summary>Reference storage must preserve an aliased suffix before shrinking clears its slots.</summary>
    [Fact]
    public void OverlappingReferenceFallbackClearsTheTail()
    {
        var list = new List<string> { "a", "b", "c", "d", "e" };
        var old = CollectionsMarshal.AsSpan(list);
        Assert.Same(list, LuminPackMarshal.CommitJsonList<string>(list, old.Slice(3)));
        Assert.Equal(new[] { "d", "e" }, list);
        Assert.Null(old[2]);
        Assert.Null(old[3]);
        Assert.Null(old[4]);
    }

    /// <summary>Interface reads retain exact arrays and lists while replacing a derived instance.</summary>
    [Fact]
    public void InterfacesKeepTheirExistingDestinationRules()
    {
        const string json = "[11,22,33,44,55,66,77,88,99]";
        int[] expected = [11, 22, 33, 44, 55, 66, 77, 88, 99];
        IList<int> array = new int[expected.Length];
        IList<int> previous = array;
        LuminPackSerializer.DeserializeJson(json, ref array);
        Assert.Same(previous, array);
        Assert.Equal(expected, array);
        var list = new List<int> { -1 };
        IReadOnlyList<int> view = list;
        LuminPackSerializer.DeserializeJson(json, ref view);
        Assert.Same(list, view);
        Assert.Equal(expected, list);
        var derived = new DerivedList { -1 };
        List<int> replacement = derived;
        LuminPackSerializer.DeserializeJson(json, ref replacement);
        Assert.IsType<List<int>>(replacement);
        Assert.Equal(expected, replacement);
        Assert.Equal(new[] { -1 }, derived);
        Assert.Empty(LuminPackMarshal.CommitJsonList<int>(null, []));
    }

    /// <summary>Both floating-point and nullable runs use the same complete publication boundary.</summary>
    [Fact]
    public void PrimitiveRunsPublishToExactLists()
    {
        var flags = new List<bool?> { false };
        var flagsOwner = flags;
        LuminPackSerializer.DeserializeJson("[true,null,false,null,true,false]", ref flags);
        Assert.Same(flagsOwner, flags);
        Assert.Equal(new bool?[] { true, null, false, null, true, false }, flags);
        var numbers = new List<float> { 1, 2 };
        var numbersOwner = numbers;
        LuminPackSerializer.DeserializeJson("[0.5,1.25,-2.25,4.75,16.5,32.5]", ref numbers);
        Assert.Same(numbersOwner, numbers);
        Assert.Equal(new[] { 0.5f, 1.25f, -2.25f, 4.75f, 16.5f, 32.5f }, numbers);
    }

    /// <summary>A declined compact run keeps the ordinary reader's visible partial writes on error.</summary>
    [Fact]
    public void InvalidTailKeepsOrdinaryPrefixPublication()
    {
        var target = new List<int> { -1, -2, -3, -4, -5 };
        var owner = target;
        byte[] json = "[1,2,3,broken]"u8.ToArray();
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<int>, StrictUtf8>(json, ref target));
        Assert.Same(owner, target);
        Assert.Equal(new[] { 1, 2, 3 }, target);

        // An overflow is thrown by the element reader before the list can trim its tail.
        target.AddRange([-4, -5]);
        json = "[4,5,6,2147483648]"u8.ToArray();
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<int>, StrictUtf8>(json, ref target));
        Assert.Same(owner, target);
        Assert.Equal(new[] { 4, 5, 6, -4, -5 }, target);
    }
}
#endif
