using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Tries direct binary construction for verified identity-only class elements.</summary>
    /// <typeparam name="T">The exact deserialized element contract.</typeparam>
    /// <param name="items">The privately rented decoded staging array.</param>
    /// <param name="count">The number of decoded items in the input prefix.</param>
    /// <param name="result">The completed default-comparer set, available only when this method returns true.</param>
    /// <returns>Whether validated default identity and hash-tree storage were available.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static bool TryCreateIdentityImmutableHashSet<T>(T[] items, int count, [NotNullWhen(true)] out ImmutableHashSet<T>? result)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        result = null;
#if NET10_0_OR_GREATER
        if (count >= 2 && IdentityHashSet<T>.Available)
        {
            result = count == 2 ? BuildFrameworkHashPair(items[0], items[1]) : BuildFrameworkHash(items, count);
            return true;
        }
#endif
        return false;
    }

#if NET10_0_OR_GREATER
    private static class IdentityHashSet<T>
    {
        internal static readonly bool Available =
            (RuntimeInformation.ProcessArchitecture == Architecture.X64 && Environment.Version.Major == 10 ||
             RuntimeInformation.ProcessArchitecture == Architecture.Arm64 && Environment.Version.Major is 10 or 11) &&
            Check(Probe);

        /// <summary>Returns the probe for <c>IdentityHashSet</c>.</summary>
        /// <returns>Whether the input satisfies the probe check.</returns>
        private static bool Probe()
        {
            Type type = typeof(T);
            // A generator cannot see declarations from other generators, nor final rewritten IL.
            if (!type.IsClass || !type.IsSealed || type.IsGenericType || type.BaseType != typeof(object) ||
                typeof(IEquatable<T>).IsAssignableFrom(type))
                return false;
            const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo method in type.GetMethods(declared))
            {
                if (method.Name is nameof(object.Equals) or nameof(object.GetHashCode))
                    return false;
            }
            return ReferenceEquals(ImmutableHashSet<T>.Empty.KeyComparer, EqualityComparer<T>.Default) &&
                ImmutableHashSetLayout<T>.Available && GroupedHashLayout.Available;
        }
    }
#endif

    /// <summary>Builds a framework-element hash set including collision buckets from a completed element buffer.</summary>
    /// <typeparam name="T">An element whose default hashing and equality have no user callbacks.</typeparam>
    /// <param name="items">The original element order; its storage is never modified or retained.</param>
    /// <param name="count">The number of complete elements.</param>
    /// <returns>The completed default-comparer set.</returns>
    /// <remarks>Generated callers select only framework scalar or string elements. User callbacks retain their original interleaved construction.</remarks>
    public static ImmutableHashSet<T> CreateFrameworkImmutableHashSet<T>(T[] items, int count)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count == 0)
            return ImmutableHashSet<T>.Empty;
#if NET10_0_OR_GREATER
        // Int32 is its own default hash. A strictly increasing prefix already is a
        // collision-free traversal in signed hash order, including Int32.MinValue.
        if (typeof(T) == typeof(int) && ImmutableHashSetLayout<int>.Available && GroupedHashLayout.Available &&
            ImmutableHashSetLayout<int>.Hash.Tree.HasFactory && IsStrictlyAscending(items, count) &&
            ImmutableHashSetConstructors<int>.Wrap is { } wrap && ImmutableHashSetConstructorLayout.Available)
        {
            object root = LinkOrderedIntegers((int[])(object)items, 0, count,
                ImmutableHashSetConstructors<int>.EmptyTree!, ImmutableHashSetConstructors<int>.EmptyList!);
            var result = ImmutableHashSetConstructorLayout.CanCopyEmpty
                ? ImmutableHashSetConstructorLayout.AttachIntegers(root, count)
                : wrap(root, ImmutableHashSetConstructors<int>.Comparer, count);
            return (ImmutableHashSet<T>)(object)result;
        }
#endif
        if (count == 1)
        {
#if NET10_0_OR_GREATER
            if (typeof(T) == typeof(string) && ImmutableHashSetLayout<string>.Available && GroupedHashLayout.Available &&
                ImmutableHashSetConstructors<string>.Wrap is { } single && ImmutableHashSetConstructorLayout.Available &&
                ImmutableHashSetLayout<string>.Hash.Tree.HasFactory)
                return (ImmutableHashSet<T>)(object)BuildStringSingleton((string?)(object?)items[0], single);
#endif
            return ImmutableHashSet.Create(items[0]);
        }
        if (ImmutableHashSetLayout<T>.Available && GroupedHashLayout.Available)
            return count == 2 ? BuildFrameworkHashPair(items[0], items[1]) : BuildFrameworkHash(items, count);
        return CreateImmutableHashSet(items, count);
    }

#if NET10_0_OR_GREATER
    /// <summary>Builds one string bucket with the validated frozen tree and its ordinary comparer.</summary>
    /// <param name="value">The checked string or null element.</param>
    /// <param name="wrap">The probed framework constructor for a completed tree.</param>
    /// <returns>A singleton with no collision list entries.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ImmutableHashSet<string> BuildStringSingleton(string? value, ImmutableHashSetConstructors<string>.WrapTree wrap)
    {
        object empty = ImmutableHashSetConstructors<string>.EmptyTree!;
        var node = InitializeHashNode(NodeAllocators.ImmutableHashSetNode<string>.New(),
            ImmutableHashSetConstructors<string>.EmptyList!, in ImmutableHashSetLayout<string>.Hash,
            value?.GetHashCode() ?? 0, value!, empty, empty, 1);
        return wrap(node, ImmutableHashSetConstructors<string>.Comparer, 1);
    }
#endif

    /// <summary>Builds a framework-element pair without pooled element or ordering storage.</summary>
    /// <typeparam name="T">An element whose default hashing and equality have no user callbacks.</typeparam>
    /// <param name="first">The first decoded element, retained when both elements compare equal.</param>
    /// <param name="second">The second decoded element.</param>
    /// <returns>The completed default-comparer set.</returns>
    public static ImmutableHashSet<T> CreateFrameworkImmutableHashSet<T>(T first, T second)
    {
        if (ImmutableHashSetLayout<T>.Available && GroupedHashLayout.Available)
            return BuildFrameworkHashPair(first, second);
        var builder = LuminImmutableBuilders.RentHashSet<T>();
        try
        {
            builder.Add(first);
            builder.Add(second);
            return builder.ToImmutable();
        }
        finally
        {
            LuminImmutableBuilders.ReturnHashSet(builder); }
    }

    /// <summary>Links a nonempty set whose sorted hashes are distinct, with the singleton fallback for unavailable constructors.</summary>
    /// <typeparam name="T">The set element type.</typeparam>
    /// <param name="items">The decoded items in their original order.</param>
    /// <param name="count">The positive number of items.</param>
    /// <param name="keys">The sorted packed hashes and original item indices.</param>
    /// <param name="preserveFirstHashCallback">Whether the original singleton construction could run user code.</param>
    /// <returns>The complete default-comparer set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ImmutableHashSet<T> BuildDistinctHashSet<T>(T[] items, int count, long[] keys, bool preserveFirstHashCallback)
    {
#if NET10_0_OR_GREATER
        if (!typeof(T).IsValueType && ImmutableHashSetConstructors<T>.Wrap is { } wrap && ImmutableHashSetConstructorLayout.Available)
        {
            var comparer = ImmutableHashSetConstructors<T>.Comparer;
            if (preserveFirstHashCallback && items[0] is { } first)
                _ = comparer.GetHashCode(first);
            if (typeof(T) == typeof(string) && count >= 3 && ImmutableHashSetLayout<string>.Hash.Tree.HasFactory)
            {
                object stringRoot = LinkStringHash((string[])(object)items, keys, 0, count,
                    ImmutableHashSetConstructors<T>.EmptyTree!, ImmutableHashSetConstructors<T>.EmptyList!);
                return wrap(stringRoot, comparer, count);
            }
            object root = LinkHash(ImmutableHashSetConstructors<T>.EmptyTree!, ImmutableHashSetConstructors<T>.EmptyList!,
                in ImmutableHashSetLayout<T>.Hash, items, keys, 0, count - 1);
            return wrap(root, comparer, count);
        }
#endif
        var result = ImmutableHashSet.Create(items[0]);
        BuildHash<T>(Field<object>(result, ImmutableHashSetLayout<T>.Root), in ImmutableHashSetLayout<T>.Hash, items, keys, count);
        Field<int>(result, ImmutableHashSetLayout<T>.Count) = count;
        return result;
    }

    /// <summary>Builds a set with at most two hash nodes or one additional collision node.</summary>
    /// <typeparam name="T">The validated framework element type.</typeparam>
    /// <param name="first">The first decoded element, retained when both elements compare equal.</param>
    /// <param name="second">The element to add when distinct.</param>
    /// <returns>The completed result without modifying any published collection or empty node.</returns>
    private static ImmutableHashSet<T> BuildFrameworkHashPair<T>(T first, T second)
    {
        var offsets = ImmutableHashSetLayout<T>.Hash;
        var comparer = EqualityComparer<T>.Default;
#if NET10_0_OR_GREATER
        if (!typeof(T).IsValueType && ImmutableHashSetConstructors<T>.Wrap is { } wrap && ImmutableHashSetConstructorLayout.Available)
        {
            object emptyTree = ImmutableHashSetConstructors<T>.EmptyTree!;
            object emptyList = ImmutableHashSetConstructors<T>.EmptyList!;
            object firstNode = offsets.Tree.New(emptyTree);
            int hash = first is null ? 0 : comparer.GetHashCode(first);
            Field<int>(firstNode, offsets.Tree.Key) = hash;
            ref byte bucket = ref Field<byte>(firstNode, offsets.Tree.Value);
            Field<T>(ref bucket, offsets.First) = first;
            Field<object>(ref bucket, offsets.Additional) = emptyList;
            Seal(firstNode, emptyTree, emptyTree, in offsets.Tree);
            int count = CompleteHashPair(firstNode, in offsets, comparer, first, second);
            return wrap(firstNode, ImmutableHashSetConstructors<T>.Comparer, count);
        }
#endif
        var result = ImmutableHashSet.Create(first);
        object root = Field<object>(result, ImmutableHashSetLayout<T>.Root);
        Field<int>(result, ImmutableHashSetLayout<T>.Count) = CompleteHashPair(root, in offsets, comparer, first, second);
        return result;
    }

    /// <summary>Completes the second element of an exclusively owned singleton tree.</summary>
    /// <typeparam name="T">The validated framework element type.</typeparam>
    /// <param name="root">The unpublished first element's tree node.</param>
    /// <param name="offsets">The validated hash node and collision list offsets.</param>
    /// <param name="comparer">The set's default element comparer.</param>
    /// <param name="first">The first decoded element.</param>
    /// <param name="second">The second decoded element.</param>
    /// <returns>The resulting set's element count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CompleteHashPair<T>(object root, in HashOffsets offsets, EqualityComparer<T> comparer, T first, T second)
    {
        int firstHash = Field<int>(root, offsets.Tree.Key);
        int secondHash = second is null ? 0 : comparer.GetHashCode(second);
        ref byte rootBucket = ref Field<byte>(root, offsets.Tree.Value);
        object emptyList = Field<object>(ref rootBucket, offsets.Additional);
        if (firstHash == secondHash)
        {
            if (comparer.Equals(first, second))
                return 1;
            object tail = offsets.List.New(emptyList);
            Field<T>(tail, offsets.List.Key) = second;
            Seal(tail, emptyList, emptyList, in offsets.List);
            Field<object>(ref rootBucket, offsets.Additional) = tail;
        }
        else
        {
            object empty = Field<object>(root, offsets.Tree.Left);
            object child = offsets.Tree.New(empty);
            Field<int>(child, offsets.Tree.Key) = secondHash;
            ref byte childBucket = ref Field<byte>(child, offsets.Tree.Value);
            Field<T>(ref childBucket, offsets.First) = second;
            Field<object>(ref childBucket, offsets.Additional) = emptyList;
            Seal(child, empty, empty, in offsets.Tree);
            Seal(root, secondHash < firstHash ? child : empty, secondHash < firstHash ? empty : child, in offsets.Tree);
        }
        return 2;
    }

#if NET10_0_OR_GREATER
    /// <summary>Links signed integers in verified hash order without a separate index array.</summary>
    /// <param name="items">The strictly increasing prefix of decoded values.</param>
    /// <param name="start">First index in this subtree.</param>
    /// <param name="count">Number of items in this subtree, at least one.</param>
    /// <param name="empty">The framework's empty tree node.</param>
    /// <param name="emptyList">The framework's empty collision list.</param>
    /// <returns>The frozen root in the same lower-median shape as the indexed builder.</returns>
    private static object LinkOrderedIntegers(int[] items, int start, int count, object empty, object emptyList)
    {
        int before = (count - 1) >> 1;
        int middle = start + before;
        int after = count - before - 1;
        object left = before == 0 ? empty : before == 1
            ? Node(items[start], empty, empty, emptyList, 1)
            : LinkOrderedIntegers(items, start, before, empty, emptyList);
        object right = after == 0 ? empty : after == 1
            ? Node(items[middle + 1], empty, empty, emptyList, 1)
            : LinkOrderedIntegers(items, middle + 1, after, empty, emptyList);
        return Node(items[middle], left, right, emptyList, count);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static object Node(int value, object left, object right, object emptyList, int count)
        {
            return InitializeHashNode(NodeAllocators.ImmutableHashSetNode<int>.New(), emptyList,
                in ImmutableHashSetLayout<int>.Hash, value, value, left, right, count);
        }
    }

    /// <summary>Links distinct string buckets through the verified closed node constructor.</summary>
    /// <param name="items">The decoded elements in input order.</param>
    /// <param name="keys">Strictly ordered hashes and their original element indices.</param>
    /// <param name="start">The first sorted index in this subtree.</param>
    /// <param name="count">The number of elements in this subtree, at least two.</param>
    /// <param name="empty">The shared empty tree.</param>
    /// <param name="emptyList">The shared empty collision list.</param>
    /// <returns>The root of the frozen lower-median subtree.</returns>
    private static object LinkStringHash(string[] items, long[] keys, int start, int count, object empty, object emptyList)
    {
        int before = (count - 1) >> 1;
        int middle = start + before;
        int after = count - before - 1;
        object left = before == 0 ? empty : before == 1
            ? Node(items, keys[start], empty, empty, emptyList, 1)
            : LinkStringHash(items, keys, start, before, empty, emptyList);
        object right = after == 1 ? Node(items, keys[middle + 1], empty, empty, emptyList, 1)
            : LinkStringHash(items, keys, middle + 1, after, empty, emptyList);
        return Node(items, keys[middle], left, right, emptyList, count);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static object Node(string[] items, long key, object left, object right, object emptyList, int count)
        {
            return InitializeHashNode(NodeAllocators.ImmutableHashSetNode<string>.New(), emptyList,
                in ImmutableHashSetLayout<string>.Hash, (int)(key >> 32), items[(int)(uint)key], left, right, count);
        }
    }
#endif

    /// <summary>Orders hashes and constructs only the final nodes, preserving the first element of each equality class.</summary>
    /// <typeparam name="T">The validated framework element type.</typeparam>
    /// <param name="items">The original decoded element storage, never modified or retained.</param>
    /// <param name="count">The positive valid element count.</param>
    /// <returns>The completed immutable hash set.</returns>
    private static ImmutableHashSet<T> BuildFrameworkHash<T>(T[] items, int count)
    {
        long[] keys = ArrayPool<long>.Shared.Rent(count);
        try
        {
            bool distinct = typeof(T) == typeof(string)
                ? TrySortStringHashes((string[])(object)items, count, keys)
                : TrySortHashes(items, count, keys);
            if (distinct)
                return BuildDistinctHashSet(items, count, keys, preserveFirstHashCallback: false);

            return BuildGroupedHashSet(items, count, keys);
        }
        finally
        {
            ArrayPool<long>.Shared.Return(keys);
        }
    }

    /// <summary>Orders string elements by their default hash and original position.</summary>
    /// <param name="items">The privately staged elements in input order.</param>
    /// <param name="count">The number of completed elements.</param>
    /// <param name="keys">An exclusive lease for indexed hashes.</param>
    /// <returns>Whether all hashes were distinct.</returns>
    private static bool TrySortStringHashes(string[] items, int count, long[] keys)
    {
        for (int i = 0; i < count; i++)
            keys[i] = ((long)(items[i]?.GetHashCode() ?? 0) << 32) | (uint)i;
        return SortDistinct(keys, count);
    }

    /// <summary>Compacts ordered collision groups while preserving the first value of each equality class.</summary>
    /// <typeparam name="T">The framework element type.</typeparam>
    /// <param name="items">The decoded elements in input order.</param>
    /// <param name="count">The complete checked element count.</param>
    /// <param name="keys">Ordered packed hashes and original indices, compacted in place.</param>
    /// <returns>The completed default-comparer set.</returns>
    private static ImmutableHashSet<T> BuildGroupedHashSet<T>(T[] items, int count, long[] keys)
    {
        int[] groups = ArrayPool<int>.Shared.Rent(count);
        try
        {
            int unique = 0, groupCount = 0;
            var comparer = EqualityComparer<T>.Default;
            for (int start = 0; start < count;)
            {
                int hash = (int)(keys[start] >> 32);
                int end = start + 1;
                while (end < count && (int)(keys[end] >> 32) == hash)
                    end++;
                int first = unique;
                groups[groupCount++] = first;
                for (int index = start; index < end; index++)
                {
                    long key = keys[index];
                    T item = items[(int)(uint)key];
                    int prior = first;
                    while (prior < unique && !comparer.Equals(items[(int)(uint)keys[prior]], item))
                        prior++;
                    if (prior == unique)
                        keys[unique++] = key;
                }
                start = end;
            }
            var result = ImmutableHashSet.Create(items[0]);
            object root = Field<object>(result, ImmutableHashSetLayout<T>.Root);
            var offsets = ImmutableHashSetLayout<T>.Hash;
            object empty = Field<object>(root, offsets.Tree.Left);
            object emptyList = Field<object>(ref Field<byte>(root, offsets.Tree.Value), offsets.Additional);
            FillGroupedHash(root, empty, emptyList, in offsets, items, keys, groups, groupCount, unique, 0, groupCount - 1);
            Field<int>(result, ImmutableHashSetLayout<T>.Count) = unique;
            return result;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(groups);
        }
    }

    /// <summary>Completes one unpublished hash node and its balanced child subtrees.</summary>
    /// <typeparam name="T">The framework element type.</typeparam>
    /// <param name="node">The hash node to fill, including the retained singleton root.</param>
    /// <param name="empty">The hash-tree empty sentinel.</param>
    /// <param name="emptyList">The collision-list empty sentinel.</param>
    /// <param name="offsets">The validated hash and list node offsets.</param>
    /// <param name="items">The decoded elements.</param>
    /// <param name="keys">The compacted unique packed hashes and original indices.</param>
    /// <param name="groups">The starting key index of each hash bucket.</param>
    /// <param name="groupCount">The number of distinct hash buckets.</param>
    /// <param name="unique">The number of unique elements.</param>
    /// <param name="start">The inclusive first bucket index.</param>
    /// <param name="end">The inclusive last bucket index.</param>
    private static void FillGroupedHash<T>(object node, object empty, object emptyList, in HashOffsets offsets,
        T[] items, long[] keys, int[] groups, int groupCount, int unique, int start, int end)
    {
        int middle = start + ((end - start) >> 1);
        int first = groups[middle];
        int last = middle + 1 < groupCount ? groups[middle + 1] : unique;
        long key = keys[first];
        Field<int>(node, offsets.Tree.Key) = (int)(key >> 32);
        ref byte bucket = ref Field<byte>(node, offsets.Tree.Value);
        Field<T>(ref bucket, offsets.First) = items[(int)(uint)key];
        Field<object>(ref bucket, offsets.Additional) = LinkHashValues(emptyList, in offsets.List, items, keys, first + 1, last - 1);
        object left = LinkGroupedHash(empty, emptyList, in offsets, items, keys, groups, groupCount, unique, start, middle - 1);
        object right = LinkGroupedHash(empty, emptyList, in offsets, items, keys, groups, groupCount, unique, middle + 1, end);
        Seal(node, left, right, in offsets.Tree);
    }

    /// <summary>Returns the empty sentinel or a fresh completed hash subtree.</summary>
    /// <typeparam name="T">The framework element type.</typeparam>
    /// <param name="empty">The hash-tree empty sentinel.</param>
    /// <param name="emptyList">The collision-list empty sentinel.</param>
    /// <param name="offsets">The validated hash and list node offsets.</param>
    /// <param name="items">The decoded elements.</param>
    /// <param name="keys">The compacted unique packed hashes and original indices.</param>
    /// <param name="groups">The starting key index of each hash bucket.</param>
    /// <param name="groupCount">The number of distinct hash buckets.</param>
    /// <param name="unique">The number of unique elements.</param>
    /// <param name="start">The inclusive first bucket index.</param>
    /// <param name="end">The inclusive last bucket index.</param>
    /// <returns>The immutable subtree root.</returns>
    private static object LinkGroupedHash<T>(object empty, object emptyList, in HashOffsets offsets,
        T[] items, long[] keys, int[] groups, int groupCount, int unique, int start, int end)
    {
        if (start > end)
            return empty;
        object node = offsets.Tree.New(empty);
        FillGroupedHash(node, empty, emptyList, in offsets, items, keys, groups, groupCount, unique, start, end);
        return node;
    }

    /// <summary>Builds the collision list with the topology of sequential AVL appends.</summary>
    /// <typeparam name="T">The framework element type.</typeparam>
    /// <param name="empty">The collision-list empty sentinel.</param>
    /// <param name="offsets">The validated list node offsets.</param>
    /// <param name="items">The decoded elements.</param>
    /// <param name="keys">The compacted unique elements in original bucket order.</param>
    /// <param name="start">The inclusive first key index.</param>
    /// <param name="end">The inclusive last key index.</param>
    /// <returns>The immutable list root, retaining the BCL's root-promotion behavior after removal.</returns>
    private static object LinkHashValues<T>(object empty, in NodeOffsets offsets, T[] items, long[] keys, int start, int end)
    {
        if (start > end)
            return empty;
        // Sequential AVL appends leave a complete left subtree. Its size changes
        // at 3, 6, 12, ... nodes, when the root rotates. Preserve that topology:
        // HashBucket.Remove promotes this list's root into the first-value slot.
        int width = 1;
        int limit = (end - start + 1) / 3;
        while (width <= limit)
            width <<= 1;
        int middle = start + width - 1;
        object node = offsets.New(empty);
        Field<T>(node, offsets.Key) = items[(int)(uint)keys[middle]];
        object left = LinkHashValues(empty, in offsets, items, keys, start, middle - 1);
        object right = LinkHashValues(empty, in offsets, items, keys, middle + 1, end);
        Seal(node, left, right, in offsets);
        return node;
    }

    /// <summary>Validates collision construction and mutation once, in addition to each closed element layout.</summary>
    private static class GroupedHashLayout
    {
        internal static readonly bool Available = Check(Probe);

        /// <summary>Compares collision lists, pairs and persistent mutations with public factory results.</summary>
        /// <returns>Whether the direct construction preserves the framework's observable behavior.</returns>
        private static bool Probe()
        {
            if (!ImmutableHashSetLayout<long>.Available)
                return false;
            long[] items = Enumerable.Range(0, 65).Select(i => ((long)i << 32) | (uint)i).Concat(new long[] { -1, 0, 7, 11, 23, 7 }).ToArray();
            var reference = ImmutableHashSet.CreateRange(items);
            var result = BuildFrameworkHash(items, items.Length);
            if (result.Count != reference.Count || !result.SequenceEqual(reference))
                return false;
            foreach (long item in items)
            {
                if (!result.Contains(item) || !result.Remove(item).SequenceEqual(reference.Remove(item)))
                    return false;
            }
            foreach (var pair in new[] { new long[] { 0, 0 }, new long[] { 0, 0x100000001 }, new long[] { 3, 7 }, new long[] { 7, 3 }, new long[] { -1, 0 } })
            {
                var expected = ImmutableHashSet.CreateRange(pair);
                var actual = BuildFrameworkHashPair(pair[0], pair[1]);
                if (!actual.SequenceEqual(expected) || !actual.Remove(pair[0]).SequenceEqual(expected.Remove(pair[0])))
                    return false;
            }
            var changed = result.Add(17).Remove(0).Add(0);
            return changed.SequenceEqual(reference.Add(17).Remove(0).Add(0)) && result.SequenceEqual(reference);
        }
    }
}
