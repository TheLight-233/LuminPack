#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks binary concurrent stack reuse that reads object elements over the existing items before pushing them back.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentStackSeedReuseTest
{
    /// <summary>Existing objects line up from the bottom across count changes and keep their identity.</summary>
    [Fact]
    public void ObjectsAreReusedFromTheBottom()
    {
        foreach (int existing in new[] { 0, 2, 5 })
        {
            foreach (int incoming in new[] { 1, 3, 5, 9 })
            {
                var source = new ConcurrentStack<ConcurrentStackSeedItem>(
                    Enumerable.Range(0, incoming).Select(index => new ConcurrentStackSeedItem { Id = index }));
                var target = new ConcurrentStack<ConcurrentStackSeedItem>(
                    Enumerable.Range(0, existing).Select(index => new ConcurrentStackSeedItem { Id = -index - 1 }));
                var oldBottomFirst = target.Reverse().ToArray();
                LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(source), ref target);
                Assert.Equal(source.Select(item => item.Id), target!.Select(item => item.Id));
                var newBottomFirst = target.Reverse().ToArray();
                for (int index = 0; index < Math.Min(existing, incoming); index++)
                    Assert.Same(oldBottomFirst[index], newBottomFirst[index]);
                target.Push(new ConcurrentStackSeedItem { Id = 99 });
                Assert.True(target.TryPop(out var pushed) && pushed.Id == 99);
            }
        }
    }

    /// <summary>A wrapped capture retains only the bottom values and never touches unused lease slots.</summary>
    [Fact]
    public void CapturedSeedsStayWithinTheValidatedWindow()
    {
        var sentinel = new object();
        foreach (int existing in new[] { 0, 1, 2, 9, 17, 34, 71, 1025 })
        {
            object[] source = Enumerable.Range(0, existing).Select(_ => new object()).ToArray();
            var stack = new ConcurrentStack<object>(source);
            for (int length = 0; length <= 36; length++)
            {
                var target = Enumerable.Repeat(sentinel, length + 2).ToArray();
                LuminPack.Code.LuminPackCollectionAccess.SeedConcurrentStack(stack, target, length);
                for (int i = 0; i < length; i++)
                    Assert.Same(i < existing ? source[i] : null, target[i]);
                Assert.Same(sentinel, target[length]);
                Assert.Same(sentinel, target[length + 1]);
            }
            Assert.Equal(Enumerable.Reverse(source), stack);
        }
    }

    /// <summary>Unchanged strings precede a fresh tail without losing the old stack snapshot.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedTextSurvivesClearAndStopsAtTheFirstChange(bool json)
    {
        string[] incoming = Enumerable.Range(0, 45).Select(i => "value-" + i).ToArray();
        incoming[2] = "";
        var source = new ConcurrentStack<string>(incoming);
        byte[] bytes = LuminPackSerializer.Serialize(source);
        string text = LuminPackSerializer.SerializeJson(source);
        Assert.Equal(LuminPackSerializer.Serialize(source.ToArray()), bytes);
        Assert.Equal(LuminPackSerializer.SerializeJson(source.ToArray()), text);
        foreach (int changed in new[] { -1, 0, 17, 44 })
        {
            var old = incoming.Select(value => new string(value.AsSpan())).ToArray();
            if (changed >= 0)
                old[changed] = "different";
            var target = new ConcurrentStack<string>(old);
            var retained = target;
            using var snapshot = target.GetEnumerator();
            if (json)
                LuminPackSerializer.DeserializeJson(text, ref target);
            else
                LuminPackSerializer.Deserialize(bytes, ref target);
            Assert.Same(retained, target);
            for (int i = old.Length - 1; i >= 0; i--)
            {
                Assert.True(snapshot.MoveNext());
                Assert.Same(old[i], snapshot.Current);
                Assert.True(target!.TryPop(out var item));
                Assert.Equal(incoming[i], item);
                if (i > changed)
                    Assert.Same(old[i], item);
            }
            Assert.False(snapshot.MoveNext());
        }
    }

    /// <summary>A truncated record leaves an empty usable stack.</summary>
    [Fact]
    public void TruncatedRecordLeavesAnEmptyStack()
    {
        var source = new ConcurrentStack<ConcurrentStackSeedItem>(Enumerable.Range(0, 3).Select(index => new ConcurrentStackSeedItem { Id = index }));
        byte[] wire = LuminPackSerializer.Serialize(source);
        var target = new ConcurrentStack<ConcurrentStackSeedItem>(new[] { new ConcurrentStackSeedItem(), new ConcurrentStackSeedItem() });
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
        Assert.Empty(target);
        target.Push(new ConcurrentStackSeedItem { Id = 7 });
        Assert.Equal(7, Assert.Single(target).Id);
    }
}

/// <summary>An ordinary element reused in place.</summary>
[LuminPackable]
public partial class ConcurrentStackSeedItem
{
    /// <summary>The identifier.</summary>
    public int Id;
}
#endif
