#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Concurrent;
using System.Text;
using LuminPack;
using LuminPack.Code;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks JSON string stack publication, including captured links that must remain immutable.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ConcurrentStackJsonTextTest
{
    /// <summary>Reused and changed stacks preserve the verified string prefix and the original traversal.</summary>
    /// <param name="utf8">Whether to select the UTF-8 token profile instead of UTF-16.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnExactMatchCanPublishTheWholeChain(bool utf8)
    {
        foreach (int length in new[] { 0, 1, 2, 8, 15, 16, 17, 32, 257 })
        {
            string[] old = Enumerable.Range(0, length).Select(i => i % 17 == 3 ? null! : "item-\u4E2D-" + i).ToArray();
            foreach (int change in new[] { -1, 0, length / 2, length - 1, length, length + 1 })
            {
                if (change < 0 && length == 0)
                    continue;
                var incoming = old.ToList();
                if (change >= 0 && change < length)
                    incoming[change] = "changed";
                if (change == length)
                    incoming.Add("extra");
                if (change > length && length != 0)
                    incoming.RemoveAt(length - 1);

                var stack = new ConcurrentStack<string>(Enumerable.Reverse(old));
                var destination = stack;
                using var prior = stack.GetEnumerator();
                string text = LuminPackSerializer.SerializeJson(incoming.ToArray());
                if (utf8)
                {
                    var bytes = Encoding.UTF8.GetBytes(text);
                    Assert.Equal(bytes.Length, LuminPackSerializer.DeserializeJson<ConcurrentStack<string>, LuminPackUtf8TokenOptions>(bytes, ref stack));
                }
                else
                    LuminPackSerializer.DeserializeJson(text, ref stack);

                Assert.Same(destination, stack);
                Assert.Equal(incoming, stack!);
                for (int i = 0; i < old.Length; i++)
                {
                    Assert.True(prior.MoveNext());
                    Assert.Same(old[i], prior.Current);
                }
                Assert.False(prior.MoveNext());
                for (int i = 0; i < incoming.Count; i++)
                {
                    Assert.True(stack!.TryPop(out var item));
                    Assert.Equal(incoming[i], item);
                    if (i < length && (change < 0 || i < change))
                        Assert.Same(old[i], item);
                }
                Assert.Empty(stack!);
            }
        }
    }

    /// <summary>A failing token exposes completed values in push order, even after a long literal match.</summary>
    [Fact]
    public void FailedReadPublishesTheVerifiedPrefixInReverse()
    {
        foreach (int count in new[] { 0, 1, 2, 15, 16, 17, 33, 257 })
        {
            var items = Enumerable.Range(0, count).Select(i => i % 11 == 5 ? null! : "x" + i).ToArray();
            string json = LuminPackSerializer.SerializeJson(items);
            string bad = json.Substring(0, json.Length - 1) + (count == 0 ? "" : ",") + "\"broken\\u0Z11\"]";
            foreach (bool reuse in new[] { false, true })
            {
                var stack = new ConcurrentStack<string>(reuse ? Enumerable.Reverse(items) : Array.Empty<string>());
                var destination = stack;
                Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(bad, ref stack));
                Assert.Same(destination, stack);
                Assert.Equal(Enumerable.Reverse(items), stack!);
                stack!.Push("again");
                Assert.True(stack.TryPop(out var top));
                Assert.Equal("again", top);
            }
        }
    }

#if NET10_0_OR_GREATER
    /// <summary>A writer winning the empty head must remain below the restored items without changing old links.</summary>
    [Fact]
    public void ACompetingPushAfterTheSecondClearSurvivesPublication()
    {
        string[] items = ["a", null!, "last"];
        var stack = new ConcurrentStack<string>(Enumerable.Reverse(items));
        using var retained = stack.GetEnumerator();
        using var snapshot = LuminPackCollectionAccess.EnumerateConcurrentStack(stack);
        if (snapshot.CapturedHead is null)
            return;
        stack.Clear();
        stack.Push("between clears");
        stack.Clear();
        stack.Push("racing");
        LuminPackCollectionAccess.PublishMatchingStack(stack, in snapshot, items.Length);
        Assert.Equal(items.Append("racing"), stack);
        foreach (var item in items)
        {
            Assert.True(retained.MoveNext());
            Assert.Same(item, retained.Current);
        }
        Assert.False(retained.MoveNext());
    }
#endif
}
#endif
