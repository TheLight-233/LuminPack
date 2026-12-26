#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Decodes a string set in wire order, collecting hashes alongside the staged elements.</summary>
    /// <typeparam name="TOptions">The built-in binary string profile selected by the generated reader.</typeparam>
    /// <param name="reader">The reader after the checked collection header.</param>
    /// <param name="items">Exclusive staging storage. The caller clears the full prefix on every exit.</param>
    /// <param name="count">The validated number of complete string records to read.</param>
    /// <param name="candidate">The supplied set or the weak candidate for a fresh read.</param>
    /// <param name="prefixOnly">Whether the first mismatch ends string seeding, as on fresh and interface reads.</param>
    /// <returns>The completed set, or null without consuming input when the regular reader is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableHashSet<string>? TryReadImmutableStringSet<TOptions>(
        scoped ref LuminPackReader reader, string[] items, int count, ImmutableHashSet<string>? candidate, bool prefixOnly)
        where TOptions : struct, ILuminPackOptions
    {
        if (count <= 0 || count > items.Length || !ImmutableHashSetLayout<string>.Available || !GroupedHashLayout.Available)
            return null;

        reader.EnsureReadable(count);
#if NET10_0_OR_GREATER
        if (count == 1 && ImmutableHashSetConstructors<string>.Wrap is { } wrap &&
            ImmutableHashSetConstructorLayout.Available && ImmutableHashSetLayout<string>.Hash.Tree.HasFactory)
        {
            // A singleton has one bucket with no collision list. It needs no key buffer.
            bool seed = candidate is not null && candidate.Count == 1 &&
                ReferenceEquals(candidate.KeyComparer, EqualityComparer<string>.Default);
            ref readonly var offsets = ref ImmutableHashSetLayout<string>.Hash;
            string? prior = null;
            if (seed)
            {
                object root = Field<object>(candidate!, ImmutableHashSetLayout<string>.Root);
                prior = Field<string>(root, offsets.Tree.Value + offsets.First);
            }
            string? decoded = reader.Read<TOptions>(prior);
            items[0] = decoded!;
            if (seed && ReferenceEquals(decoded, prior))
                return candidate;
            object empty = ImmutableHashSetConstructors<string>.EmptyTree!;
            var node = InitializeHashNode(NodeAllocators.ImmutableHashSetNode<string>.New(),
                ImmutableHashSetConstructors<string>.EmptyList!, in offsets, decoded?.GetHashCode() ?? 0,
                decoded!, empty, empty, 1);
            return wrap(node, ImmutableHashSetConstructors<string>.Comparer, 1);
        }
#endif
        var keys = LuminStaging<long>.Rent(count);
        try
        {
            int index = 0;
            if (candidate is not null && candidate.Count == count &&
                ReferenceEquals(candidate.KeyComparer, EqualityComparer<string>.Default))
            {
                object root = Field<object>(candidate, ImmutableHashSetLayout<string>.Root);
                bool same = true;
                var seeds = new StringSetSeeds<TOptions>(items, count, keys, prefixOnly);
                index = seeds.Read(ref reader, root, 0, ref same);
                if (same && index == count)
                    return candidate;
            }

            if (index < count)
                ReadFreshHashes<TOptions>(ref reader, items, count, index, keys);

            // Different processes can enumerate the same strings in different hash orders.
            return SortDistinct(keys, count)
                ? BuildDistinctHashSet(items, count, keys, preserveFirstHashCallback: false)
                : BuildGroupedHashSet(items, count, keys);
        }
        finally
        {
            LuminStaging<long>.Return(keys, count);
        }
    }

    /// <summary>Reads the unseeded suffix and pairs each local hash with the original input position.</summary>
    /// <typeparam name="TOptions">The compiled binary string profile.</typeparam>
    /// <param name="reader">The current operation state.</param>
    /// <param name="items">The leased string buffer.</param>
    /// <param name="count">The required number of elements.</param>
    /// <param name="index">The next position to read.</param>
    /// <param name="keys">The private packed hash and index buffer.</param>
    private static void ReadFreshHashes<TOptions>(scoped ref LuminPackReader reader, string[] items, int count,
        int index, long[] keys) where TOptions : struct, ILuminPackOptions
    {
        for (; index < count; index++)
        {
            string? item = reader.Read<TOptions>((string?)null);
            items[index] = item!;
            keys[index] = ((long)(item?.GetHashCode() ?? 0) << 32) | (uint)index;
        }
    }

    /// <summary>Shares the checked input bounds and both exclusive buffers across the candidate walk.</summary>
    /// <typeparam name="TOptions">The built-in binary string profile.</typeparam>
    private readonly struct StringSetSeeds<TOptions> where TOptions : struct, ILuminPackOptions
    {
        private readonly string[] _items;
        private readonly int _count;
        private readonly long[] _keys;
        private readonly bool _prefixOnly;

        /// <summary>Captures the exclusive buffers and the seed policy for one walk.</summary>
        /// <param name="items">The caller's exclusive staging buffer.</param>
        /// <param name="count">The matching candidate and input size.</param>
        /// <param name="keys">The private packed hash and index buffer.</param>
        /// <param name="prefixOnly">Whether seeding stops at the first mismatch.</param>
        internal StringSetSeeds(string[] items, int count, long[] keys, bool prefixOnly)
        {
            _items = items;
            _count = count;
            _keys = keys;
            _prefixOnly = prefixOnly;
        }

        /// <summary>Visits the supplied candidate in enumeration order, stopping at the requested seed boundary.</summary>
        /// <param name="reader">The current operation state.</param>
        /// <param name="node">The root of this part of the verified candidate tree.</param>
        /// <param name="index">The next position to read.</param>
        /// <param name="same">Whether every decoded string retained its candidate reference.</param>
        /// <returns>The next input position after the visited buckets.</returns>
        internal int Read(scoped ref LuminPackReader reader, object node, int index, ref bool same)
        {
            ref readonly var hash = ref ImmutableHashSetLayout<string>.Hash;
            while (Field<object?>(node, hash.Tree.Left) is object left)
            {
                byte height = Field<byte>(left, hash.Tree.Height);
                if (height == 1)
                    index = ReadBucket(ref reader, left, index, ref same);
                else if (height > 1)
                    index = Read(ref reader, left, index, ref same);
                if (_prefixOnly && !same)
                    break;
                index = ReadBucket(ref reader, node, index, ref same);
                if (_prefixOnly && !same)
                    break;
                node = Field<object>(node, hash.Tree.Right);
            }
            return index;
        }

        /// <summary>Reuses a default-comparer bucket's hash only for an identical decoded string reference.</summary>
        /// <param name="reader">The current operation state.</param>
        /// <param name="node">A nonempty node in the verified tree.</param>
        /// <param name="index">The next position to read.</param>
        /// <param name="same">Whether the complete prefix still matches.</param>
        /// <returns>The next input position after the bucket's visited entries.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadBucket(scoped ref LuminPackReader reader, object node, int index, ref bool same)
        {
            ref readonly var hash = ref ImmutableHashSetLayout<string>.Hash;
            ref byte bucket = ref Field<byte>(node, hash.Tree.Value);
            string prior = Field<string>(ref bucket, hash.First);
            string? selected = reader.Read<TOptions>(prior);
            bool match = ReferenceEquals(prior, selected);
            same &= match;
            int code = match ? Field<int>(node, hash.Tree.Key) : selected?.GetHashCode() ?? 0;
            _keys[index] = ((long)code << 32) | (uint)index;
            _items[index++] = selected!;
            object list = Field<object>(ref bucket, hash.Additional);
            if (Field<object?>(list, hash.List.Left) is not null && (!_prefixOnly || same))
                index = ReadCollisions(ref reader, list, index, ref same);
            return index;
        }

        /// <summary>Consumes the candidate collision list in its original enumeration order.</summary>
        /// <param name="reader">The current operation state.</param>
        /// <param name="list">The nonempty collision list.</param>
        /// <param name="index">The next position to read.</param>
        /// <param name="same">Whether the complete prefix still matches.</param>
        /// <returns>The next position after all visited collisions.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ReadCollisions(scoped ref LuminPackReader reader, object list, int index, ref bool same)
        {
            int end = WalkHashAdditional(list, in ImmutableHashSetLayout<string>.Hash.List, ref _items[0], _count, index);
            while (index < end && (!_prefixOnly || same))
            {
                string prior = _items[index];
                string? selected = reader.Read<TOptions>(prior);
                same &= ReferenceEquals(prior, selected);
                _keys[index] = ((long)(selected?.GetHashCode() ?? 0) << 32) | (uint)index;
                _items[index++] = selected!;
            }
            return index;
        }
    }
}
#endif
