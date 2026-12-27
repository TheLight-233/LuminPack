#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks binary stack reuse and top-first JSON replacement.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class StackRefillReuseTest
{
    /// <summary>Checks order, replacement and the failure boundary on both sides of the initial JSON lease.</summary>
    [Fact]
    public void JsonStackPublishesOnlyAfterTheClosingToken()
    {
        foreach (int count in new[] { 0, 1, 15, 16, 17, 31, 32, 33, 65, 4097 })
        {
            var input = new Stack<string>(Enumerable.Range(0, count).Select(i => i % 7 == 0 ? null! : $"entry-{i}-\n\"\u4E2D"));
            var text = LuminPackSerializer.SerializeJson(input);
            var target = new Stack<string>(["retained"]);
            var prior = target;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(text[..^1], ref target));
            Assert.Same(prior, target);
            Assert.Equal("retained", target.Single());
            LuminPackSerializer.DeserializeJson(text, ref target);
            Assert.NotSame(prior, target);
            Assert.Equal(input.ToArray(), target.ToArray());
            var utf8 = System.Text.Encoding.UTF8.GetBytes(text);
            var decoded = LuminPackSerializer.DeserializeJson<Stack<string>, LuminPackUtf8LengthOptions>(utf8);
            Assert.Equal(input.ToArray(), decoded.ToArray());
        }
    }

    /// <summary>Nested stacks restore their independent top-first ranges after a failed inner read.</summary>
    [Fact]
    public void JsonNestedStacksKeepIndependentLeases()
    {
        var stacks = new Stack<Stack<string>>(Enumerable.Range(0, 18).Select(index =>
            new Stack<string>(Enumerable.Range(0, index + 1).Select(i => $"{index}-{i}"))));
        string text = LuminPackSerializer.SerializeJson(stacks);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<Stack<Stack<string>>>(text[..^3]));
        var copy = LuminPackSerializer.DeserializeJson<Stack<Stack<string>>>(text);
        Assert.Equal(text, LuminPackSerializer.SerializeJson(copy));
    }

    /// <summary>A failed element cannot expose the staged objects or leave them in the next lease.</summary>
    [Fact]
    public void JsonStackReturnsOnlyClearedReferencesAfterFailure()
    {
        var input = new Stack<StackListItem>(Enumerable.Range(0, 43).Select(i => new StackListItem { Id = i, Values = [i, -i] }));
        string text = LuminPackSerializer.SerializeJson(input);
        var target = new Stack<StackListItem>();
        var prior = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(text[..^1] + ",{", ref target));
        Assert.Same(prior, target);
        Assert.Empty(target);
        var lease = LuminStaging<StackListItem>.Rent(43);
        try
        {
            for (int i = 0; i < 43; i++)
                Assert.Null(lease[i]);
            LuminPackSerializer.DeserializeJson(text, ref target);
            Assert.Equal(text, LuminPackSerializer.SerializeJson(target));
        }
        finally
        {
            LuminStaging<StackListItem>.Return(lease, 43);
        }
    }

    /// <summary>Keeps the stack and string references and allocates nothing for repeated identical input.</summary>
    [Fact]
    public void RepeatedStringReuseKeepsIdentityWithoutAllocation()
    {
        var source = new Stack<string>(Enumerable.Range(0, 300).Select(index => "item-" + index));
        byte[] wire = LuminPackSerializer.Serialize(source);
        var target = new Stack<string>();
        var alias = target;
        LuminPackSerializer.Deserialize(wire, ref target);
        string top = target.Peek();
        LuminPackSerializer.Deserialize(wire, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        LuminPackSerializer.Deserialize(wire, ref target);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Same(alias, target);
        Assert.Same(top, target.Peek());
        Assert.Equal(source, target);
        Assert.Equal(0, allocated);
    }

    /// <summary>Grows and shrinks the backing array, invalidates enumerators and leaves a usable stack.</summary>
    [Fact]
    public void GrowingAndShrinkingTargetsKeepStackOrder()
    {
        foreach (int existing in new[] { 0, 2, 8 })
        {
            foreach (int incoming in new[] { 1, 3, 8, 20 })
            {
                var target = new Stack<string>(Enumerable.Range(0, existing).Select(index => "old-" + index));
                var enumerator = target.GetEnumerator();
                var source = new Stack<string>(Enumerable.Range(0, incoming).Select(index => "new-" + index));
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
                Assert.Equal(source, target);
                if (existing != 0)
                    Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
                target.Push("top");
                Assert.Equal("top", target.Pop());
                Assert.Equal("new-" + (incoming - 1), target.Pop());
                Assert.Equal(incoming - 1, target.Count);
            }
        }
    }

    /// <summary>Checks fresh bottom-first reads, null slots and a failure after a complete prefix.</summary>
    [Fact]
    public void FreshObjectStackOnlyPublishesCompletedSlots()
    {
        var source = new Stack<StackListItem>();
        source.Push(new StackListItem { Id = 1, Values = [2, 3] });
        source.Push(null!);
        source.Push(new StackListItem { Id = 4, Values = [5, 6, 7] });
        byte[] wire = LuminPackSerializer.Serialize(source);
        var result = LuminPackSerializer.Deserialize<Stack<StackListItem>>(wire)!;
        Assert.Equal(wire, LuminPackSerializer.Serialize(result));
        Assert.Equal(new[] { 5, 6, 7 }, result.Pop().Values);
        Assert.Null(result.Pop());
        Assert.Equal(1, result.Pop().Id);

        Stack<StackListItem> target = null!;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        Assert.Empty(target);
        var slots = LuminPack.Code.LuminPackCollectionAccess.PrepareStackRefill(target, source.Count);
        foreach (var slot in slots)
            Assert.Null(slot);
        target.Push(new StackListItem { Id = 8 });
        Assert.Equal(8, target.Single().Id);
    }

    /// <summary>Reuses existing object elements and leaves a reused stack empty when the record is truncated.</summary>
    [Fact]
    public void ObjectElementsAreReusedAndTruncationLeavesAnEmptyStack()
    {
        var source = new Stack<StackRefillItem>(Enumerable.Range(0, 4).Select(index => new StackRefillItem { Id = index }));
        byte[] wire = LuminPackSerializer.Serialize(source);
        var target = new Stack<StackRefillItem>(Enumerable.Range(0, 4).Select(index => new StackRefillItem { Id = -index }));
        var items = target.ToArray();
        LuminPackSerializer.Deserialize(wire, ref target);
        Assert.Equal(new[] { 3, 2, 1, 0 }, target.Select(item => item.Id));
        Assert.Equal(items, target.ToArray());

        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        Assert.Empty(target);
        target.Push(new StackRefillItem { Id = 9 });
        Assert.Equal(9, target.Single().Id);
    }
}

/// <summary>An ordinary element reused in place.</summary>
[LuminPackable]
public partial class StackRefillItem
{
    /// <summary>The identifier.</summary>
    public int Id;
}

/// <summary>An ordinary variable-width record in a bottom-first stack.</summary>
[LuminPackable]
public partial class StackListItem
{
    /// <summary>The element identifier.</summary>
    public int Id;

    /// <summary>The variable-width payload.</summary>
    public List<int> Values = new();
}
#endif
