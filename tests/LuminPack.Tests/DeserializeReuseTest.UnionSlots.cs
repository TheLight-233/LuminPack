using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

public partial class DeserializeReuseTest
{
    /// <summary>Keeps completed array slots visible and stages a replacement until its callback returns.</summary>
    [Fact]
    public void UnionArrayPublishesOnlyCompletedCases()
    {
        SlotUnion?[] source =
        [
            new SlotUnionPoint { Id = 1, X = 2 }, null, new SlotUnionText { Text = "new" },
            new SlotUnionCallback { Id = 4 }, new SlotUnionVector { Id = 5, X = 6, Y = 7 }
        ];
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var first = new SlotUnionVector { Id = -1 };
        var label = new SlotUnionText { Text = "old" };
        var previous = new SlotUnionPoint { Id = -4 };
        var last = new SlotUnionVector { Id = -5 };
        SlotUnion?[] target = [first, new SlotUnionPoint(), label, previous, last];
        var original = target;
        var failure = new InvalidOperationException("Stop before publication.");
        SlotUnionCallback.Reading = () => throw failure;
        try
        {
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Deserialize(bytes, ref target)));
        }
        finally { SlotUnionCallback.Reading = null; }

        Assert.Same(original, target);
        Assert.Equal(1, Assert.IsType<SlotUnionPoint>(target[0]).Id);
        Assert.Equal(-1, first.Id);
        Assert.Null(target[1]);
        Assert.Same(label, target[2]);
        Assert.Equal("new", label.Text);
        Assert.Same(previous, target[3]);
        Assert.Equal(-4, previous.Id);
        Assert.Same(last, target[4]);
        Assert.Equal(-5, last.Id);

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Equal(4, Assert.IsType<SlotUnionCallback>(target[3]).Id);
        Assert.Same(last, target[4]);
        Assert.Equal((5, 6f, 7f), (last.Id, last.X, last.Y));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(target));
    }

    /// <summary>Checks exact fixed Union cases are refilled in place without warmed allocations or enumerator invalidation.</summary>
    [Fact]
    public void UnionSlotsRefillExactCasesWithoutAllocations()
    {
        var first = new SlotUnionPoint();
        var second = new SlotUnionVector();
        var map = new Dictionary<int, SlotUnion> { [1] = first, [2] = second };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion>
        {
            [1] = new SlotUnionPoint { Id = 7, X = 1.5f }, [2] = new SlotUnionVector { Id = 8, X = 2.5f, Y = 3.5f }
        });
        var enumerator = map.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref map));
        Assert.True(enumerator.MoveNext());
        Assert.Same(first, map[1]);
        Assert.Same(second, map[2]);
        Assert.Equal((7, 1.5f), (first.Id, first.X));
        Assert.Equal((8, 2.5f, 3.5f), (second.Id, second.X, second.Y));
        Assert.Equal(bytes, LuminPackSerializer.Serialize(map));
        for (int i = 0; i < 128; i++) LuminPackSerializer.Deserialize(bytes, ref map);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>Checks the approved retained ordering and stale-key removal for refilled Union slots.</summary>
    [Fact]
    public void UnionSlotsRetainOrderAndRemoveStaleKeys()
    {
        var first = new SlotUnionPoint();
        var second = new SlotUnionVector();
        var map = new Dictionary<int, SlotUnion> { [1] = first, [2] = second, [9] = new SlotUnionPoint() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion>
        {
            [2] = new SlotUnionVector { Id = 22 }, [1] = new SlotUnionPoint { Id = 11 }
        });
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Equal(new[] { 1, 2 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Same(second, map[2]);
        Assert.Equal(11, first.Id);
        Assert.Equal(22, second.Id);
    }

    /// <summary>Checks a derived or different case is constructed by the staged continuation, even when construction resizes the map.</summary>
    [Fact]
    public void UnionSlotsStageMismatchedCasesBeforeConstruction()
    {
        var first = new SlotUnionPoint();
        var map = new Dictionary<int, SlotUnion> { [1] = first, [2] = new SlotUnionPoint(), [3] = new SlotUnionVector() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion>
        {
            [1] = new SlotUnionPoint { Id = 11 }, [2] = new SlotUnionVector { Id = 22, Y = 2 }, [3] = new SlotUnionPoint { Id = 33 }
        });
        int constructed = 0;
        SlotUnionVector.Constructed = () =>
        {
            constructed++;
            map.Clear();
            for (int i = 100; i < 2048; i++) map.Add(i, first);
        };
        try { LuminPackSerializer.Deserialize(bytes, ref map); }
        finally { SlotUnionVector.Constructed = null; }
        Assert.Equal(1, constructed);
        Assert.Equal(new[] { 1, 2, 3 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Equal(11, first.Id);
        Assert.Equal((22, 2f), (Assert.IsType<SlotUnionVector>(map[2]).Id, ((SlotUnionVector)map[2]).Y));
        Assert.Equal(33, Assert.IsType<SlotUnionPoint>(map[3]).Id);
    }

    /// <summary>Checks missing keys, null records, string and callback cases keep their original staged semantics.</summary>
    [Fact]
    public void UnionSlotsKeepUncertifiedCasesOnTheStagedPath()
    {
        var text = new SlotUnionText();
        var callback = new SlotUnionCallback();
        var map = new Dictionary<int, SlotUnion?> { [1] = new SlotUnionPoint(), [2] = text, [3] = callback, [9] = null };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion?>
        {
            [1] = null, [2] = new SlotUnionText { Id = 2, Text = "two" }, [3] = new SlotUnionCallback { Id = 3 }, [4] = new SlotUnionPoint { Id = 4 }
        });
        int callbacks = 0;
        SlotUnionCallback.Reading = () => callbacks++;
        try { LuminPackSerializer.Deserialize(bytes, ref map); }
        finally { SlotUnionCallback.Reading = null; }
        Assert.Equal(1, callbacks);
        Assert.Equal(new[] { 1, 2, 3, 4 }, map.Keys);
        Assert.Null(map[1]);
        Assert.Same(text, map[2]);
        Assert.Equal("two", text.Text);
        Assert.Same(callback, map[3]);
        Assert.Equal(3, callback.Id);
        Assert.Equal(4, Assert.IsType<SlotUnionPoint>(map[4]).Id);
    }

    /// <summary>Checks duplicate keys still fail after in-place refills and a valid read recovers.</summary>
    [Fact]
    public void UnionSlotsRejectDuplicateKeysAndRecover()
    {
        var source = new Dictionary<int, SlotUnion> { [1] = new SlotUnionPoint { Id = 11 }, [2] = new SlotUnionPoint { Id = 22 } };
        byte[] valid = LuminPackSerializer.Serialize(source);
        byte[] duplicate = (byte[])valid.Clone();
        int secondKey = sizeof(int) * 2 + LuminPackSerializer.Serialize((SlotUnion)(source[1])).Length;
        Assert.Equal(2, WireBytes.Read<int>(duplicate.AsSpan(secondKey)));
        WireBytes.Write<int>(duplicate.AsSpan(secondKey), 1);
        var map = new Dictionary<int, SlotUnion> { [1] = new SlotUnionPoint(), [2] = new SlotUnionPoint() };
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(duplicate, ref map));
LuminPackSerializer.Deserialize(valid, ref map);
        Assert.Equal(new[] { 1, 2 }, map.Keys);
        Assert.Equal(11, map[1].Id);
        Assert.Equal(22, map[2].Id);
    }

    /// <summary>A short key, discriminator or fixed payload leaves the failing slot intact after a complete prefix.</summary>
    /// <param name="dictionary">Whether to read dictionary entries or list elements.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TruncatedFixedUnionSlotPreservesTheCompletedPrefix(bool dictionary)
    {
        var prefix = new SlotUnionPoint { Id = 10, X = 2 };
        var next = new SlotUnionVector { Id = 11, X = 3, Y = 4 };
        byte[] full = dictionary
            ? LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion> { [1] = prefix, [2] = next })
            : LuminPackSerializer.Serialize(new List<SlotUnion> { prefix, next });
        int firstLength = sizeof(int) + (dictionary ? sizeof(int) : 0) + LuminPackSerializer.Serialize<SlotUnion>(prefix).Length;
        for (int length = firstLength; length < full.Length; length++)
        {
            var first = new SlotUnionPoint();
            var second = new SlotUnionVector { Id = -1, X = -2, Y = -3 };
            var map = new Dictionary<int, SlotUnion> { [1] = first, [2] = second };
            var list = new List<SlotUnion> { first, second };
            Assert.ThrowsAny<Exception>(() =>
            {
                if (dictionary)
                    LuminPackSerializer.Deserialize(full.AsSpan(0, length), ref map);
                else
                    LuminPackSerializer.Deserialize(full.AsSpan(0, length), ref list);
            });
            Assert.Same(first, dictionary ? map[1] : list[0]);
            Assert.Same(second, dictionary ? map[2] : list[1]);
            Assert.Equal((prefix.Id, prefix.X), (first.Id, first.X));
            Assert.Equal((-1, -2f, -3f), (second.Id, second.X, second.Y));
        }
    }

    /// <summary>Checks a custom int comparer keeps the original public Clear/Add reconstruction for Union values.</summary>
    [Fact]
    public void UnionSlotsCustomComparerRetainsStagedOrdering()
    {
        var comparer = new SlotIntComparer();
        var first = new SlotUnionPoint();
        var map = new Dictionary<int, SlotUnion>(comparer) { [1] = first, [2] = new SlotUnionPoint() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotUnion> { [2] = new SlotUnionPoint(), [1] = new SlotUnionPoint { Id = 5 } });
        var enumerator = map.GetEnumerator();
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Same(comparer, map.Comparer);
        Assert.Equal(new[] { 2, 1 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Equal(5, first.Id);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
    }

    /// <summary>Provides a local narrow class Union with fixed, derived, string and callback cases.</summary>
    [LuminPackable, LuminPackUnion(0, typeof(SlotUnionPoint)), LuminPackUnion(1, typeof(SlotUnionVector)),
     LuminPackUnion(2, typeof(SlotUnionText)), LuminPackUnion(3, typeof(SlotUnionCallback))]
    public abstract partial class SlotUnion
    {
        public int Id;
    }

    /// <summary>Provides a fixed case with a derived fixed case.</summary>
    [LuminPackable]
    public partial class SlotUnionPoint : SlotUnion
    {
        public float X;
    }

    /// <summary>Provides a derived fixed case whose parameterless constructor runs only for fresh cases.</summary>
    [LuminPackable]
    public sealed partial class SlotUnionVector : SlotUnionPoint
    {
        public static Action? Constructed;
        public float Y;

        /// <summary>Invokes the test's deliberately dictionary-mutating construction hook.</summary>
        public SlotUnionVector() => Constructed?.Invoke();
    }

    /// <summary>Provides a variable-length case outside the fixed slot certification.</summary>
    [LuminPackable]
    public sealed partial class SlotUnionText : SlotUnion
    {
        public string Text = "";
    }

    /// <summary>Provides a callback case outside the slot certification.</summary>
    [LuminPackable]
    public sealed partial class SlotUnionCallback : SlotUnion
    {
        public static Action? Reading;

        /// <summary>Runs user code at the original formatter callback boundary.</summary>
        [LuminPackOnDeserialized]
        public void AfterRead() => Reading?.Invoke();
    }
}
