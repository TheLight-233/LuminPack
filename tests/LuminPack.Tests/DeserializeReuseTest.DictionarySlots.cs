using System.Buffers.Binary;
using System.Collections.ObjectModel;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

public partial class DeserializeReuseTest
{
    /// <summary>Checks ordinary and named leaf maps reuse nodes and strings without warmed allocations.</summary>
    [Fact]
    public void DictionarySlotsReuseOrdinaryAndVersionedLeaves()
    {
        CheckDictionarySlots<LuminPackDefaultOptions>();
        CheckDictionarySlots<LuminPackUtf8TokenOptions>();
        CheckDictionarySlots<LuminPackUtf16LengthOptions>();
        CheckDictionarySlots<LuminPackUtf16TokenOptions>();
    }

    /// <summary>Checks identities, complete consumption and warmed allocation under one string profile.</summary>
    /// <typeparam name="TOptions">The compiled string representation.</typeparam>
    private static void CheckDictionarySlots<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        var node = new ReuseNode { Text = new("leaf".ToCharArray()) };
        var map = new Dictionary<int, ReuseNode> { [1] = node };
        var versionedNode = new SlotVersionedLeaf { Text = new("named".ToCharArray()) };
        var versionedMap = new Dictionary<int, SlotVersionedLeaf> { [1] = versionedNode };
        var text = node.Text;
        var versionedText = versionedNode.Text;
        byte[] bytes = LuminPackSerializer.Serialize<Dictionary<int, ReuseNode>, TOptions>(
(Dictionary<int, ReuseNode>)            new() { [1] = new() { Number = 17, Text = "leaf" } });
        byte[] versionedBytes = LuminPackSerializer.Serialize<Dictionary<int, SlotVersionedLeaf>, TOptions>(
(Dictionary<int, SlotVersionedLeaf>)            new() { [1] = new() { Number = 19, Text = "named" } });
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<Dictionary<int, ReuseNode>, TOptions>(bytes, ref map));
        Assert.Equal(versionedBytes.Length, LuminPackSerializer.Deserialize<Dictionary<int, SlotVersionedLeaf>, TOptions>(versionedBytes, ref versionedMap));
        Assert.Same(node, map[1]);
        Assert.Same(versionedNode, versionedMap[1]);
        Assert.Same(text, node.Text);
        Assert.Same(versionedText, versionedNode.Text);
        Assert.Equal(17, node.Number);
        Assert.Equal(19, versionedNode.Number);
        for (int i = 0; i < 128; i++)
        {
LuminPackSerializer.Deserialize<Dictionary<int, ReuseNode>, TOptions>(bytes, ref map);
LuminPackSerializer.Deserialize<Dictionary<int, SlotVersionedLeaf>, TOptions>(versionedBytes, ref versionedMap);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++)
        {
LuminPackSerializer.Deserialize<Dictionary<int, ReuseNode>, TOptions>(bytes, ref map);
LuminPackSerializer.Deserialize<Dictionary<int, SlotVersionedLeaf>, TOptions>(versionedBytes, ref versionedMap);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>Checks the approved retained ordering and stale-key removal for populated slots.</summary>
    [Fact]
    public void DictionarySlotsRetainOrderAndRemoveStaleKeys()
    {
        var first = new ReuseNode();
        var second = new ReuseNode();
        var map = new Dictionary<int, ReuseNode> { [1] = first, [2] = second, [9] = new() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, ReuseNode>
        {
            [2] = new() { Number = 22 }, [1] = new() { Number = 11 }
        });
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Equal(new[] { 1, 2 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Same(second, map[2]);
        Assert.Equal(11, first.Number);
        Assert.Equal(22, second.Number);
        var enumerator = map.GetEnumerator();
        Assert.True(enumerator.MoveNext());
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.True(enumerator.MoveNext());
    }

    /// <summary>Checks a dense prefix hands the first reordered or incomplete key to the normal slot reader.</summary>
    [Fact]
    public void DictionarySlotsResumeAfterMatchingLeafPrefix()
    {
        var first = new ReuseNode { Text = "one" };
        var third = new ReuseNode { Text = "old" };
        var map = new Dictionary<int, ReuseNode?>
        {
            [1] = first, [2] = new(), [3] = third, [4] = new()
        };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, ReuseNode?>
        {
            [1] = new() { Number = 11, Text = "one" }, [2] = null,
            [4] = new() { Number = 44 }, [3] = new() { Number = 33, Text = "three" }
        });
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref map));
        Assert.Equal(new[] { 1, 2, 3, 4 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Equal(11, first.Number);
        Assert.Null(map[2]);
        Assert.Same(third, map[3]);
        Assert.Equal("three", third.Text);
        Assert.Equal(44, map[4]!.Number);

        int partialKey = sizeof(int) * 2 + LuminPackSerializer.Serialize(first).Length + 1;
        var error = Record.Exception(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, partialKey), ref map));
        Assert.Equal("LuminPackException", error?.GetType().Name);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref map));
        Assert.Same(first, map[1]);
        Assert.Null(map[2]);
    }

    /// <summary>Checks duplicate input still fails and a subsequent valid refill recovers.</summary>
    [Fact]
    public void DictionarySlotsRejectDuplicateKeysAndRecover()
    {
        var first = new ReuseNode { Number = 11 };
        var source = new Dictionary<int, ReuseNode> { [1] = first, [2] = new() { Number = 22 } };
        byte[] valid = LuminPackSerializer.Serialize(source);
        byte[] duplicate = (byte[])valid.Clone();
        int secondKey = sizeof(int) * 2 + LuminPackSerializer.Serialize(first).Length;
        BinaryPrimitives.WriteInt32LittleEndian(duplicate.AsSpan(secondKey), 1);
        var map = new Dictionary<int, ReuseNode> { [1] = new(), [9] = new() };
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(duplicate, ref map));
        Assert.Equal(2, map.Count);
LuminPackSerializer.Deserialize(valid, ref map);
        Assert.Equal(new[] { 1, 2 }, map.Keys);
        Assert.Equal(11, map[1].Number);
        Assert.Equal(22, map[2].Number);
    }

    /// <summary>Checks a cold constructor can clear and resize the dictionary without losing its parsed prefix.</summary>
    [Fact]
    public void DictionaryColdConstructionStagesTheParsedPrefix()
    {
        var first = new SlotConstructorLeaf();
        var map = new Dictionary<int, SlotConstructorLeaf?> { [1] = first, [2] = null, [9] = new() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotConstructorLeaf?>
        {
            [1] = new() { Number = 11 }, [2] = new() { Number = 22 }, [3] = null
        });
        SlotConstructorLeaf.Constructed = () =>
        {
            SlotConstructorLeaf.Constructed = null;
            map.Clear();
            for (int i = 100; i < 2048; i++) map.Add(i, first);
        };
        try { LuminPackSerializer.Deserialize(bytes, ref map); }
        finally { SlotConstructorLeaf.Constructed = null; }
        Assert.Equal(new[] { 1, 2, 3 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Equal(11, first.Number);
        Assert.Equal(22, map[2]!.Number);
        Assert.Null(map[3]);
    }

    /// <summary>Checks a missing key takes the staged cold branch and null records clear existing slots.</summary>
    [Fact]
    public void DictionarySlotsHandleMissingKeysAndIncomingNulls()
    {
        var map = new Dictionary<int, ReuseNode?> { [1] = new(), [9] = new() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, ReuseNode?>
        {
            [1] = null, [2] = new() { Number = 12 }
        });
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Equal(new[] { 1, 2 }, map.Keys);
        Assert.Null(map[1]);
        Assert.Equal(12, map[2]!.Number);
    }

    /// <summary>Checks a pool rent uses cold staging and is skipped when every leaf is already present.</summary>
    [Fact]
    public void DictionarySlotsPreservePoolRentBoundaries()
    {
        var first = new SlotPooledLeaf();
        var map = new Dictionary<int, SlotPooledLeaf> { [1] = first };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotPooledLeaf>
        {
            [1] = new() { Number = 11 }, [2] = new() { Number = 22 }
        });
        SlotPooledLeaf.Rents = 0;
        SlotPooledLeaf.Renting = () => { map.Clear(); map.EnsureCapacity(2048); };
        try { LuminPackSerializer.Deserialize(bytes, ref map); }
        finally { SlotPooledLeaf.Renting = null; }
        Assert.Equal(1, SlotPooledLeaf.Rents);
        Assert.Same(first, map[1]);
        Assert.Equal(11, first.Number);
        Assert.Equal(22, map[2].Number);
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Equal(1, SlotPooledLeaf.Rents);
    }

    /// <summary>Checks a custom int comparer keeps the original public Clear/Add reconstruction.</summary>
    [Fact]
    public void DictionaryCustomIntComparerRetainsStagedOrdering()
    {
        var comparer = new SlotIntComparer();
        var map = new Dictionary<int, ReuseNode>(comparer) { [1] = new(), [2] = new() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, ReuseNode> { [2] = new(), [1] = new() });
        var enumerator = map.GetEnumerator();
LuminPackSerializer.Deserialize(bytes, ref map);
        Assert.Same(comparer, map.Comparer);
        Assert.Equal(new[] { 2, 1 }, map.Keys);
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
    }

    /// <summary>Checks an observable value callback retains staging and may resize its dictionary safely.</summary>
    [Fact]
    public void DictionaryCallbacksKeepTheOriginalStagedPath()
    {
        var first = new SlotCallbackLeaf();
        var map = new Dictionary<int, SlotCallbackLeaf> { [1] = first, [2] = new() };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<int, SlotCallbackLeaf>
        {
            [2] = new() { Number = 22 }, [1] = new() { Number = 11 }
        });
        int callbacks = 0;
        SlotCallbackLeaf.Reading = () => { callbacks++; map.EnsureCapacity(2048); };
        try { LuminPackSerializer.Deserialize(bytes, ref map); }
        finally { SlotCallbackLeaf.Reading = null; }
        Assert.Equal(2, callbacks);
        Assert.Equal(new[] { 2, 1 }, map.Keys);
        Assert.Same(first, map[1]);
        Assert.Equal(11, first.Number);
    }

#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Checks that a culture-aware refill keeps equivalent key instances in wire order.</summary>
    [Fact]
    public void StringKeyDictionaryCultureComparerRetainsStoredKeys()
    {
        string firstKey = new("FIRST".AsSpan());
        string secondKey = new("SECOND".AsSpan());
        var comparer = StringComparer.InvariantCultureIgnoreCase;
        var backing = new Dictionary<string, int>(comparer) { [firstKey] = -1, [secondKey] = -2, ["removed"] = -3 };
        var target = backing;
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<string, int> { ["second"] = 22, ["first"] = 11, ["added"] = 33 });

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));

        Assert.Same(backing, target);
        Assert.Same(comparer, backing.Comparer);
        Assert.Equal(new[] { secondKey, firstKey, "added" }, backing.Keys);
        Assert.Same(secondKey, backing.Keys.ElementAt(0));
        Assert.Same(firstKey, backing.Keys.ElementAt(1));
        Assert.Equal(new[] { 22, 11, 33 }, backing.Values);
    }

    /// <summary>Checks that an existing string key remains reusable when a comparer resizes the backing map during lookup.</summary>
    /// <param name="wrapped">Whether the destination is reached through its read-only wrapper.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StringKeyDictionaryComparerCanResizeDuringLookup(bool wrapped)
    {
        string firstKey = new("first".AsSpan());
        string secondKey = new("second".AsSpan());
        var comparer = new SlotResizingStringComparer();
        var backing = new Dictionary<string, int>(comparer) { [firstKey] = -1, [secondKey] = -2 };
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<string, int> { ["first"] = 11, ["second"] = 22 });
        int calls = 0;
        comparer.BeforeHash = () =>
        {
            ++calls;
            backing.EnsureCapacity(2048);
        };

        if (wrapped)
        {
            var original = new ReadOnlyDictionary<string, int>(backing);
            var target = original;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
            Assert.Same(original, target);
        }
        else
        {
            var target = backing;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
            Assert.Same(backing, target);
        }

        Assert.Equal(1, calls);
        Assert.Same(firstKey, backing.Keys.First());
        Assert.Same(secondKey, backing.Keys.Last());
        Assert.Equal(new[] { 11, 22 }, backing.Values);
    }

    /// <summary>Checks that retained-key comparisons can resize the dictionary after value staging.</summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    [InlineData(3, 2)]
    public void StringKeyRetentionAllowsComparerToGrowDestination(int oldCount, int incomingCount)
    {
        string first = new("FIRST".AsSpan());
        string second = new("SECOND".AsSpan());
        var comparer = new SlotRetainedKeyComparer();
        var target = new Dictionary<string, int>(comparer) { [first] = -1 };
        if (oldCount > 1)
            target.Add(second, -2);
        if (oldCount > 2)
            target.Add("retired", -3);
        var original = target;
        var source = incomingCount == 1 ? new Dictionary<string, int> { ["second"] = 22 } :
            new Dictionary<string, int> { ["first"] = 11, [oldCount == 1 ? "new" : "second"] = 22 };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        int resizes = 0;
        if (oldCount == 3)
            comparer.Hashing = key => { if (key == "retired") Resize(); };
        else
            comparer.Comparing = (left, right) =>
            {
                if (left == "FIRST" && right == (incomingCount == 1 ? "second" : "new"))
                    Resize();
            };

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(original, target);
        Assert.Equal(1, resizes);
        Assert.Same(incomingCount == 1 ? second : first, target.Keys.First());
        Assert.Equal(source.Values.ToArray(), target.Values.ToArray());

        void Resize()
        {
            resizes++;
            comparer.Hashing = null;
            comparer.Comparing = null;
            original.EnsureCapacity(2048);
        }
    }

    /// <summary>Checks that a string-key refill sees destination changes made by an element callback.</summary>
    /// <param name="wrapped">Whether the destination is reached through its read-only wrapper.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StringKeyDictionaryCallbacksCanReplaceLaterValue(bool wrapped)
    {
        string firstKey = new("FIRST".AsSpan());
        string secondKey = new("SECOND".AsSpan());
        var first = new SlotCallbackLeaf { Number = -1 };
        var originalSecond = new SlotCallbackLeaf { Number = -2 };
        var replacement = new SlotCallbackLeaf { Number = -3 };
        var backing = new Dictionary<string, SlotCallbackLeaf>(StringComparer.OrdinalIgnoreCase)
        {
            [firstKey] = first,
            [secondKey] = originalSecond
        };
        var wrapper = new ReadOnlyDictionary<string, SlotCallbackLeaf>(backing);
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<string, SlotCallbackLeaf>
        {
            ["first"] = new() { Number = 11 },
            ["second"] = new() { Number = 22 }
        });
        int callbacks = 0;
        SlotCallbackLeaf.Reading = () =>
        {
            if (++callbacks == 1)
            {
                backing.EnsureCapacity(2048);
                backing[secondKey] = replacement;
            }
            else
            {
                Assert.Same(replacement, backing[secondKey]);
                Assert.Equal(-3, replacement.Number);
            }
        };
        try
        {
            if (wrapped)
            {
                var target = wrapper;
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
                Assert.Same(wrapper, target);
            }
            else
            {
                var target = backing;
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
                Assert.Same(backing, target);
            }
        }
        finally
        {
            SlotCallbackLeaf.Reading = null;
        }

        Assert.Equal(2, callbacks);
        Assert.Equal(2, backing.Count);
        Assert.Same(firstKey, backing.Keys.First());
        Assert.Same(secondKey, backing.Keys.Last());
        Assert.Same(first, backing[firstKey]);
        Assert.Same(replacement, backing[secondKey]);
        Assert.Equal(11, first.Number);
        Assert.Equal(22, replacement.Number);
        Assert.Equal(-2, originalSecond.Number);
    }

    /// <summary>Checks that a list element read callback can resize the enclosing dictionary and replace a later value.</summary>
    [Fact]
    public void StringKeyDictionaryNestedCallbackCanReplaceLaterValue()
    {
        var first = new SlotNestedCallbackLeaf { Items = [new() { Number = -1 }] };
        var second = new SlotNestedCallbackLeaf { Items = [new() { Number = -2 }] };
        var replacement = new SlotNestedCallbackLeaf { Items = [new() { Number = -3 }] };
        var backing = new Dictionary<string, SlotNestedCallbackLeaf> { ["first"] = first, ["second"] = second };
        var original = new ReadOnlyDictionary<string, SlotNestedCallbackLeaf>(backing);
        var target = original;
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<string, SlotNestedCallbackLeaf>
        {
            ["first"] = new() { Items = [new() { Number = 11 }] },
            ["second"] = new() { Items = [new() { Number = 22 }] }
        });
        int callbacks = 0;
        SlotCallbackLeaf.Reading = () =>
        {
            if (++callbacks != 1)
                return;
            backing.EnsureCapacity(2048);
            backing["second"] = replacement;
        };
        try
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        }
        finally
        {
            SlotCallbackLeaf.Reading = null;
        }
        Assert.Equal(2, callbacks);
        Assert.Same(original, target);
        Assert.Same(first, backing["first"]);
        Assert.Same(replacement, backing["second"]);
        Assert.Equal(11, Assert.Single(first.Items!).Number);
        Assert.Equal(22, Assert.Single(replacement.Items!).Number);
        Assert.Equal(-2, Assert.Single(second.Items!).Number);
    }

    /// <summary>Checks a fresh value constructor can resize the target and replace a later existing value.</summary>
    [Fact]
    public void StringKeyDictionaryValueConstructionCanReplaceLaterValue()
    {
        var old = new SlotConstructorLeaf { Number = -2 };
        var replacement = new SlotConstructorLeaf { Number = -3 };
        var backing = new Dictionary<string, SlotConstructorLeaf?> { ["first"] = null, ["second"] = old };
        var target = backing;
        byte[] bytes = LuminPackSerializer.Serialize(new Dictionary<string, SlotConstructorLeaf?>
        {
            ["first"] = new() { Number = 11 },
            ["second"] = new() { Number = 22 }
        });
        int constructors = 0;
        SlotConstructorLeaf.Constructed = () =>
        {
            constructors++;
            backing.EnsureCapacity(2048);
            backing["second"] = replacement;
        };
        try
        {
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        }
        finally
        {
            SlotConstructorLeaf.Constructed = null;
        }
        Assert.Equal(1, constructors);
        Assert.Same(backing, target);
        Assert.Equal(11, backing["first"]!.Number);
        Assert.Same(replacement, backing["second"]);
        Assert.Equal(22, replacement.Number);
        Assert.Equal(-2, old.Number);
    }

    /// <summary>Provides a record with a read callback reachable only through a list member.</summary>
    [LuminPackable]
    public sealed class SlotNestedCallbackLeaf
    {
        public List<SlotCallbackLeaf>? Items;
    }

    /// <summary>Observes selected calls without changing ordinal case-insensitive equality.</summary>
    private sealed class SlotRetainedKeyComparer : IEqualityComparer<string>
    {
        internal Action<string>? Hashing;
        internal Action<string?, string?>? Comparing;

        /// <inheritdoc />
        public bool Equals(string? left, string? right)
        {
            Comparing?.Invoke(left, right);
            return StringComparer.OrdinalIgnoreCase.Equals(left, right);
        }

        /// <inheritdoc />
        public int GetHashCode(string key)
        {
            Hashing?.Invoke(key);
            return StringComparer.OrdinalIgnoreCase.GetHashCode(key);
        }
    }

    /// <summary>Observes the first lookup while retaining ordinal string semantics.</summary>
    private sealed class SlotResizingStringComparer : IEqualityComparer<string>
    {
        internal Action? BeforeHash;

        /// <inheritdoc />
        public bool Equals(string? left, string? right) => StringComparer.Ordinal.Equals(left, right);

        /// <inheritdoc />
        public int GetHashCode(string key)
        {
            var beforeHash = BeforeHash;
            BeforeHash = null;
            beforeHash?.Invoke();
            return StringComparer.Ordinal.GetHashCode(key);
        }
    }
#endif

    /// <summary>Provides a flat named contract for the approved slot path.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
    public sealed class SlotVersionedLeaf
    {
        public int Number;
        public string Text = "";
    }

    /// <summary>Provides user construction without read callbacks on an existing instance.</summary>
    [LuminPackable]
    public sealed class SlotConstructorLeaf
    {
        public static Action? Constructed;
        public int Number;

        /// <summary>Invokes the test's deliberately dictionary-mutating constructor hook.</summary>
        public SlotConstructorLeaf() => Constructed?.Invoke();
    }

    /// <summary>Provides an observable callback that excludes the slot path.</summary>
    [LuminPackable]
    public sealed class SlotCallbackLeaf
    {
        public static Action? Reading;
        public int Number;

        /// <summary>Runs user code at the original formatter callback boundary.</summary>
        [LuminPackOnDeserializing]
        public void BeforeRead() => Reading?.Invoke();
    }

    /// <summary>Provides a user-owned rent operation that can mutate its containing dictionary.</summary>
    [LuminPackable]
    public sealed class SlotPooledLeaf
    {
        public static int Rents;
        public static Action? Renting;
        public int Number;

        /// <summary>Runs the test's pool hook before returning the requested new leaf.</summary>
        /// <returns>A leaf supplied by the test pool.</returns>
        [LuminPackPoolRent]
        public static SlotPooledLeaf Rent()
        {
            Rents++;
            Renting?.Invoke();
            return new();
        }
    }

    /// <summary>Provides a non-default comparer with ordinary integer equality.</summary>
    private sealed class SlotIntComparer : IEqualityComparer<int>
    {
        /// <summary>Compares the original integer keys.</summary>
        /// <param name="x">The first key.</param>
        /// <param name="y">The second key.</param>
        /// <returns>Whether the keys are equal.</returns>
        public bool Equals(int x, int y) => x == y;

        /// <summary>Returns the original integer hash.</summary>
        /// <param name="obj">The key being hashed.</param>
        /// <returns>The integer hash.</returns>
        public int GetHashCode(int obj) => obj;
    }
}
