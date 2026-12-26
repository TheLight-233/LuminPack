using System.Collections.Immutable;
using System.Reflection;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that tree builds allocate nodes through the bound accessors and still match the public construction.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed partial class TreeNodeAllocationTest
{
#if NET10_0_OR_GREATER
    /// <summary>Checks both tree medians, incomplete vector tails and every adjacent ordering violation.</summary>
    [Fact]
    public void FrozenTreesRespectTheOrderedPrefix()
    {
        foreach (int count in new[] { 2, 3, 4, 5, 7, 8, 9, 15, 16, 17, 31, 32, 33, 63, 65, 256, 257 })
        {
            int[] items = Enumerable.Range(-count, count + 1).Select(i => i * 2).ToArray();
            items[0] = int.MinValue;
            items[count - 1] = int.MaxValue;
            items[count] = int.MinValue;
            var ordered = LuminTreeStorage.CreateImmutableSortedSet(items, count);
            var list = LuminTreeStorage.CreateImmutableList(items, count);
            Assert.Equal(items[..count], ordered.ToArray());
            Assert.Equal(items[..count], list.ToArray());
            Assert.Equal(count - 1, ordered.Remove(items[count / 2]).Count);
            Assert.Equal(count - 1, list.RemoveAt(count / 2).Count);
            Assert.Equal(items[count / 2], list[count / 2]);
            Assert.True(ordered.Contains(items[count / 2]));
            for (int i = 1; i < count; i++)
            {
                int saved = items[i];
                items[i] = items[i - 1];
                Assert.Null(LuminTreeStorage.CreateOrderedSetIfSupported(items, count));
                Assert.Equal(count - 1, LuminTreeStorage.CreateImmutableSortedSet(items, count).Count);
                items[i] = saved;
                (items[i - 1], items[i]) = (items[i], items[i - 1]);
                Assert.Null(LuminTreeStorage.CreateOrderedSetIfSupported(items, count));
                (items[i - 1], items[i]) = (items[i], items[i - 1]);
            }
        }
    }
#endif

#if NET10_0_OR_GREATER
    /// <summary>Checks reference keys, shared leaves, covariant prefixes and persistent builder edits.</summary>
    [Fact]
    public void FrozenListsRetainOnlyTheRequestedReferences()
    {
        object shared = new();
        foreach (int count in new[] { 1, 7, 8, 9, 13, 14, 15, 16, 17, 30, 31, 32, 33, 255, 256, 257, 4097 })
        {
            var items = new object?[count + 1];
            for (int i = 0; i < count; i++)
                items[i] = i % 5 == 0 ? null : i % 7 == 0 ? shared : new object();
            items[count] = new object();
            var original = items[..count];
            var list = LuminTreeStorage.CreateImmutableList(items, count);
            Array.Clear(items);
            Assert.Equal(count, list.Count);
            var builder = list.ToBuilder();
            for (int i = count - 1; i >= 0; i--)
            {
                Assert.Same(original[i], builder[i]);
                if ((i & 1) == 0)
                    builder.RemoveAt(i);
                else
                    builder[i] = shared;
            }
            Assert.Equal(count / 2, builder.Count);
            Assert.All(builder, item => Assert.Same(shared, item));
            for (int i = 0; i < count; i++)
                Assert.Same(original[i], list[i]);
        }
        object[] strings = Enumerable.Range(0, 17).Select(i => $"item-{i}").ToArray();
        var objects = LuminTreeStorage.CreateImmutableList(strings, 16);
        Assert.Same(strings[15], objects[15]);
        Assert.Same(shared, objects.SetItem(15, shared)[15]);
        Assert.Same(strings[15], objects[15]);
        Assert.ThrowsAny<Exception>(() => LuminTreeStorage.CreateImmutableList(strings, strings.Length + 1));
    }

    /// <summary>Exercises both ancestor bounds, changes of rank and duplicate keys on persistent trees.</summary>
    [Fact]
    public void SortedReplacementsMatchFrameworkRemovalAndInsertion()
    {
        foreach (int length in new[] { 7, 8, 9, 15, 16, 31, 32, 33, 65 })
        {
            var items = Enumerable.Range(0, length).Select(i => 3 * i).ToArray();
            var original = LuminTreeStorage.CreateImmutableSortedSet(items, length);
            var reversed = ImmutableSortedSet.CreateRange(Comparer<int>.Create((a, b) => b.CompareTo(a)), items);
            var uneven = original.Add(-2).Add(-3).Add(-1).Remove(-2);
            foreach (var set in new[] { original, reversed, uneven })
            {
                int[] before = set.ToArray();
                foreach (int old in before.Append(1000))
                {
                    foreach (int replacement in new[] { old, old - 1, old + 1, old - 3, old + 3, old - 4, old + 4, -9, 997 })
                    {
                        var changed = LuminTreeStorage.ReplaceImmutableSetItem(set, old, replacement);
                        var expected = set.Remove(old).Add(replacement);
                        Assert.Same(set.KeyComparer, changed.KeyComparer);
                        Assert.Equal(expected.ToArray(), changed.ToArray());
                        Assert.Equal(expected.Count, changed.Count);
                        Assert.Equal(expected.Add(999).Remove(3).ToArray(), changed.Add(999).Remove(3).ToArray());
                    }
                }
                Assert.Equal(before, set.ToArray());
            }

            var list = LuminTreeStorage.CreateImmutableList<int>(items.AsSpan(1));
            Array.Clear(items);
            Assert.Equal(Enumerable.Range(1, length - 1).Select(i => 3 * i), list);
        }
    }

    /// <summary>Checks the count, height, child direction and persistence of both compact trees.</summary>
    [Fact]
    public void CompactScalarNodesMatchFrameworkUpdates()
    {
        foreach (int count in new[] { 8, 9, 10, 15, 16, 17, 31, 32, 33, 127, 256, 4097 })
        {
            var values = Enumerable.Range(0, count).Select(i => (uint)(i * 3 + 5)).ToArray();
            var list = LuminTreeStorage.CreateImmutableList(values, count);
            var set = LuminTreeStorage.CreateImmutableSortedSet(values, count);
            var listBuilder = list.ToBuilder();
            var setBuilder = set.ToBuilder();
            Array.Clear(values);
            for (int i = count - 1; i >= 0; i--)
            {
                uint item = (uint)(i * 3 + 5);
                Assert.Equal(item, set[i]);
                Assert.Equal(item, list[i]);
                if ((i & 1) != 0)
                {
                    Assert.True(setBuilder.Remove(item));
                    listBuilder.RemoveAt(i);
                }
            }
            listBuilder.Insert(0, 0);
            Assert.True(setBuilder.Add(0));
            Assert.Equal(listBuilder.ToArray(), setBuilder.ToArray());
            Assert.Equal(count, set.Count);
            Assert.Equal(count, list.Count);
            Assert.Equal(list.ToArray(), set.ToArray());
            Assert.Equal(5u, list[0]);
            Assert.Equal(8u, set[1]);
        }
        var floating = new[] { float.NaN, float.NegativeInfinity, -4f, -0f, 1f, 2f, 5f, float.PositiveInfinity };
        Assert.Equal(floating, LuminTreeStorage.CreateImmutableSortedSet(floating, floating.Length).ToArray());
        var flags = Enumerable.Range(0, 83).Select(i => i % 3 == 0).ToArray();
        Assert.Equal(flags, LuminTreeStorage.CreateImmutableList(flags, flags.Length).ToArray());
    }
#endif

    /// <summary>Reads a private static field of a nested layout type.</summary>
    /// <param name="layout">The open layout type name.</param>
    /// <param name="arguments">The closed type arguments.</param>
    /// <param name="field">The static field.</param>
    /// <returns>The field value.</returns>
    private static object Layout(string layout, Type[] arguments, string field)
    {
        var type = typeof(LuminTreeStorage).GetNestedType(layout, BindingFlags.NonPublic)!.MakeGenericType(arguments);
        return type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    }

    /// <summary>Returns whether a node offset set holds a direct allocation delegate.</summary>
    /// <param name="offsets">The boxed offsets.</param>
    /// <returns>Whether a delegate is bound.</returns>
    private static bool Bound(object offsets) => offsets.GetType().GetField("_factory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(offsets) is not null;

    /// <summary>Checks that every tree family binds its node allocator on runtimes with type-name accessors.</summary>
    [Fact]
    public void AccessorsBindForEveryTreeFamily()
    {
        bool expected = Environment.Version.Major >= 10;
        // Sorted families build through the framework's own constructions; hash families allocate their nodes directly.
        foreach (var (builder, arguments) in new[]
        {
            ("SortedSet`1", new[] { typeof(int) }), ("SortedSet`1", new[] { typeof(string) }), ("SortedSet`1", new[] { typeof(KeyValuePair<int, string>) }),
            ("ImmutableSortedSet`1", new[] { typeof(int) }), ("ImmutableSortedSet`1", new[] { typeof(string) }),
            ("ImmutableSortedDictionary`2", new[] { typeof(int), typeof(string) }), ("ImmutableSortedDictionary`2", new[] { typeof(string), typeof(int) }),
        })
        {
            var trees = typeof(LuminTreeStorage).GetNestedType("BclTrees", BindingFlags.NonPublic);
            bool available = trees is not null && (bool)trees.GetNestedType(builder, BindingFlags.NonPublic)!.MakeGenericType(arguments)
                .GetField("Available", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Assert.Equal(expected, available);
        }
        object Part(object hash, string part) => hash.GetType().GetField(part, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hash)!;
        object set = Layout("ImmutableHashSetLayout`1", new[] { typeof(string) }, "Hash");
        Assert.Equal(expected, Bound(Part(set, "Tree")));
        Assert.Equal(expected, Bound(Part(set, "List")));
        object dictionary = Layout("ImmutableDictionaryLayout`2", new[] { typeof(int), typeof(string) }, "Hash");
        Assert.Equal(expected, Bound(Part(dictionary, "Tree")));
        Assert.Equal(expected, Bound(Part(dictionary, "List")));
    }

    /// <summary>Checks that built trees answer lookups, enumeration and mutation as the public construction does.</summary>
    [Fact]
    public void BuiltTreesMatchThePublicConstruction()
    {
        var model = new TreeModel
        {
            Sorted = new SortedSet<int>(Enumerable.Range(0, 300).Select(i => i * 3)),
            Records = new SortedSet<TreeRecord>(Enumerable.Range(0, 100).Select(i => new TreeRecord { Id = i * 2 })),
            Dictionary = new SortedDictionary<int, string>(Enumerable.Range(0, 200).ToDictionary(i => i, i => "v" + i)),
            ImmutableSorted = ImmutableSortedSet.CreateRange(Enumerable.Range(0, 300).Select(i => "s" + i.ToString("D4"))),
            ImmutableDictionary = ImmutableSortedDictionary.CreateRange(Enumerable.Range(0, 200).ToDictionary(i => i, i => "w" + i)),
            Hash = ImmutableHashSet.CreateRange(Enumerable.Range(0, 300).Select(i => "h" + i)),
            HashDictionary = ImmutableDictionary.CreateRange(Enumerable.Range(0, 300).ToDictionary(i => i, i => "x" + i)),
        };
        byte[] bytes = LuminPackSerializer.Serialize(model);
        TreeModel? fresh = null;
        LuminPackSerializer.Deserialize(bytes, ref fresh);
        TreeModel reused = new() { Sorted = new SortedSet<int> { -1 }, Records = new SortedSet<TreeRecord> { new() { Id = -1 } }, Dictionary = new() { [-1] = "" } };
        LuminPackSerializer.Deserialize(bytes, ref reused!);
        foreach (var result in new[] { fresh!, reused })
        {
            Assert.Equal(model.Sorted, result.Sorted);
            Assert.True(result.Sorted.Contains(297) && !result.Sorted.Contains(298));
            Assert.Equal(0, result.Sorted.Min);
            Assert.Equal(897, result.Sorted.Max);
            Assert.True(result.Sorted.Add(1) && result.Sorted.Remove(0) && result.Sorted.Count == 300);
            Assert.Equal(model.Records.Select(r => r.Id), result.Records.Select(r => r.Id));
            Assert.Contains(new TreeRecord { Id = 198 }, result.Records);
            Assert.Equal(model.Dictionary, result.Dictionary);
            Assert.Equal("v150", result.Dictionary[150]);
            Assert.Equal(model.ImmutableSorted, result.ImmutableSorted);
            Assert.Equal(150, result.ImmutableSorted.IndexOf("s0150"));
            Assert.Equal("s0299", result.ImmutableSorted[299]);
            Assert.Equal(model.ImmutableDictionary, result.ImmutableDictionary);
            Assert.Equal("w42", result.ImmutableDictionary[42]);
            Assert.True(result.Hash.SetEquals(model.Hash) && result.Hash.Contains("h299") && result.Hash.Remove("h1").Count == 299);
            Assert.Equal(model.HashDictionary.OrderBy(p => p.Key), result.HashDictionary.OrderBy(p => p.Key));
            Assert.Equal("x7", result.HashDictionary[7]);
        }
    }

    /// <summary>Compares by id through its own comparison.</summary>
    [LuminPackable]
    public sealed partial class TreeRecord : IComparable<TreeRecord>
    {
        /// <summary>Stores the ordering key.</summary>
        public int Id;

        /// <inheritdoc/>
        public int CompareTo(TreeRecord? other) => other is null ? 1 : Id.CompareTo(other.Id);
    }

    /// <summary>Holds every tree-backed family the builders cover.</summary>
    [LuminPackable]
    public sealed partial class TreeModel
    {
        /// <summary>Stores scalar elements.</summary>
        public SortedSet<int> Sorted = new();
        /// <summary>Stores user-comparable elements.</summary>
        public SortedSet<TreeRecord> Records = new();
        /// <summary>Stores pairs.</summary>
        public SortedDictionary<int, string> Dictionary = new();
        /// <summary>Stores immutable sorted strings.</summary>
        public ImmutableSortedSet<string> ImmutableSorted = ImmutableSortedSet<string>.Empty;
        /// <summary>Stores immutable sorted pairs.</summary>
        public ImmutableSortedDictionary<int, string> ImmutableDictionary = ImmutableSortedDictionary<int, string>.Empty;
        /// <summary>Stores immutable hashed strings.</summary>
        public ImmutableHashSet<string> Hash = ImmutableHashSet<string>.Empty;
        /// <summary>Stores immutable hashed pairs.</summary>
        public ImmutableDictionary<int, string> HashDictionary = ImmutableDictionary<int, string>.Empty;
    }
}
