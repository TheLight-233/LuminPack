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
    /// <summary>Reuses the hash codes of a prior string map after matching every key by identity.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <param name="pairs">Fully decoded input pairs in wire order.</param>
    /// <param name="count">The initialized prefix length.</param>
    /// <param name="candidate">The default-key map that supplied the string seeds, when present.</param>
    /// <returns>A new immutable map with the default comparers.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableDictionary<string, TValue> CreateSeededImmutableDictionary<TValue>(
        KeyValuePair<string, TValue>[] pairs, int count, ImmutableDictionary<string, TValue>? candidate) =>
        BuildSeededImmutableDictionary(pairs, count, candidate, replace: false);

#if NET8_0_OR_GREATER
    /// <summary>Builds a JSON map using verified hashes or the ordinary last-property-wins builder.</summary>
    /// <typeparam name="TValue">The generated intrinsic value type.</typeparam>
    /// <param name="pairs">The completed private input storage.</param>
    /// <param name="count">The number of initialized pairs in input order.</param>
    /// <param name="candidate">The default-key map that supplied the string candidates.</param>
    /// <returns>A newly published map with the default comparers.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableDictionary<string, TValue> CreateSeededJsonImmutableDictionary<TValue>(
        KeyValuePair<string, TValue>[] pairs, int count, ImmutableDictionary<string, TValue>? candidate) =>
        BuildSeededImmutableDictionary(pairs, count, candidate, replace: true);
#endif

    /// <summary>Reuses only hashes proved to belong to the complete ordered input.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <param name="pairs">The initialized key and value prefix.</param>
    /// <param name="count">The checked pair count.</param>
    /// <param name="candidate">The possible source of the exact ordered keys.</param>
    /// <param name="replace">Whether a duplicate replaces the previous value on fallback.</param>
    /// <returns>The default-comparer result with the requested duplicate policy.</returns>
    private static ImmutableDictionary<string, TValue> BuildSeededImmutableDictionary<TValue>(
        KeyValuePair<string, TValue>[] pairs, int count, ImmutableDictionary<string, TValue>? candidate, bool replace)
    {
        if (candidate is not null && count >= 8 && count <= pairs.Length && count == candidate.Count &&
            ReferenceEquals(candidate.KeyComparer, EqualityComparer<string>.Default) && ImmutableDictionaryLayout<string, TValue>.Available)
        {
            long[] hashes = LuminStaging<long>.Rent(count);
            try
            {
                object root = Field<object>(candidate, ImmutableDictionaryLayout<string, TValue>.Root);
                // One entry per tree node proves that none of the keys belong to a collision list.
                if (CopySeedHashes(root, in ImmutableDictionaryLayout<string, TValue>.Hash, pairs, hashes, 0) == count)
                    return BuildDistinctHashDictionary(pairs, count, hashes);
            }
            finally
            {
                LuminStaging<long>.Return(hashes, count);
            }
        }
        return BuildImmutableDictionary(pairs, count, replace);
    }

    /// <summary>Matches the first key in each hash bucket in ascending hash order.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <param name="node">The current hash node.</param>
    /// <param name="offsets">Verified node and bucket field offsets.</param>
    /// <param name="pairs">The decoded pairs.</param>
    /// <param name="hashes">The private hash and input index storage.</param>
    /// <param name="index">The next pair to match.</param>
    /// <returns>The next index after this subtree, or minus one on a changed key.</returns>
    private static int CopySeedHashes<TValue>(object node, in HashOffsets offsets,
        KeyValuePair<string, TValue>[] pairs, long[] hashes, int index)
    {
        int left = offsets.Tree.Left, right = offsets.Tree.Right;
        int first = offsets.Tree.Value + offsets.First, key = offsets.Tree.Key;
        while (Field<object?>(node, left) is { } child)
        {
            if (Field<object?>(child, left) is not null)
            {
                index = CopySeedHashes(child, in offsets, pairs, hashes, index);
                if (index < 0)
                    return -1;
            }
            if (!ReferenceEquals(Field<KeyValuePair<string, TValue>>(node, first).Key, pairs[index].Key))
                return -1;
            hashes[index] = ((long)Field<int>(node, key) << 32) | (uint)index;
            index++;
            node = Field<object>(node, right);
        }
        return index;
    }

    /// <summary>Reads a checked string map and links entries with distinct hashes directly.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <typeparam name="TReader">The generated reader for one fresh value.</typeparam>
    /// <typeparam name="TOptions">The compiled binary options.</typeparam>
    /// <param name="reader">The operation state after a validated collection header.</param>
    /// <param name="count">The validated pair count.</param>
    /// <param name="deferInsertion">Whether duplicate checks must follow all value reads, as on the concrete path.</param>
    /// <returns>A completed immutable map with framework default comparers.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableDictionary<string, TValue> ReadImmutableStringDictionary<TValue, TReader, TOptions>(
        scoped ref LuminPackReader reader, int count, bool deferInsertion)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        if (count < 0)
            LuminPackExceptionHelper.ThrowInvalidCollectionLength(count);
        if (count == 0)
            return ImmutableDictionary<string, TValue>.Empty;
        if (count == 1)
        {
            string? key = reader.Read<TOptions>((string?)null);
            TValue item = default!;
            default(TReader).Read<TOptions>(ref reader, ref item);
            return ImmutableDictionary<string, TValue>.Empty.Add(key!, item);
        }

        // Each entry contributes at least its string marker. Generated callers already checked
        // their full minimum width and the assembly count limit when consuming the header.
        reader.EnsureReadable(count);
        var pairs = LuminStaging<KeyValuePair<string, TValue>>.Rent(count);
        try
        {
            if (!ImmutableDictionaryLayout<string, TValue>.Available)
                return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, 0, deferInsertion);
            long[] hashes = LuminStaging<long>.Rent(count);
            try
            {
                int previous = 0;
                int i = 0;
                do
                {
                    string? key = reader.Read<TOptions>((string?)null);
                    TValue value = default!;
                    default(TReader).Read<TOptions>(ref reader, ref value);
                    pairs[i] = new KeyValuePair<string, TValue>(key!, value);
                    // A strictly increasing prefix rules out duplicate keys. A different process
                    // may use a different hash seed, so a decrease is not by itself a collision.
                    if (key is null)
                        return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, i + 1, deferInsertion);
                    int hash = key.GetHashCode();
                    hashes[i] = ((long)hash << 32) | (uint)i;
                    if (i != 0 && hash <= previous)
                    {
                        if (hash != previous && !deferInsertion && count <= int.MaxValue / 2)
                            return ReadUnorderedStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, hashes, i + 1);
                        return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, i + 1, deferInsertion);
                    }
                    previous = hash;
                } while (++i < count);
                return BuildDistinctHashDictionary(pairs, count, hashes);
            }
            finally
            {
                LuminStaging<long>.Return(hashes, count);
            }
        }
        finally
        {
            LuminStaging<KeyValuePair<string, TValue>>.Return(pairs, count);
        }
    }

    /// <summary>Handles input from a different hash seed or another enumeration order.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <typeparam name="TReader">The generated reader for one fresh value.</typeparam>
    /// <typeparam name="TOptions">The compiled binary options.</typeparam>
    /// <param name="reader">The reader after the first out-of-order pair.</param>
    /// <param name="count">The complete pair count.</param>
    /// <param name="pairs">The private staging array.</param>
    /// <param name="hashes">The packed hash and index of each staged pair.</param>
    /// <param name="filled">The number of complete pairs in the staging buffer.</param>
    /// <returns>The completed default-comparer dictionary.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ImmutableDictionary<string, TValue> ReadUnorderedStringPairs<TValue, TReader, TOptions>(
        scoped ref LuminPackReader reader, int count, KeyValuePair<string, TValue>[] pairs, long[] hashes, int filled)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        // A hash collision may run the value comparer. Prove uniqueness before decoding each next
        // item and hand any ambiguity back to the builder in input order, including the current pair.
        int[] table = LuminStaging<int>.Rent(count * 2);
        try
        {
            System.Array.Clear(table, 0, count);
            for (int i = 0; i < filled; i++)
                if (!RememberHash(table, count, hashes, i))
                    return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, filled, false);
            for (int i = filled; i < count; i++)
            {
                string? key = reader.Read<TOptions>((string?)null);
                TValue value = default!;
                default(TReader).Read<TOptions>(ref reader, ref value);
                pairs[i] = new KeyValuePair<string, TValue>(key!, value);
                if (key is null)
                    return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, i + 1, false);
                hashes[i] = ((long)key.GetHashCode() << 32) | (uint)i;
                if (!RememberHash(table, count, hashes, i))
                    return ReadRemainingStringPairs<TValue, TReader, TOptions>(ref reader, count, pairs, i + 1, false);
            }
        }
        finally
        {
            LuminStaging<int>.Return(table, count * 2);
        }

        // The full hashes are distinct. Sort only the compact hash and index array.
#if NET8_0_OR_GREATER
        OrderHashKeys(hashes, count);
#else
        System.Array.Sort(hashes, 0, count);
#endif
        return BuildDistinctHashDictionary(pairs, count, hashes);
    }

    /// <summary>Checks an input hash against a bounded chain of previously decoded hashes.</summary>
    /// <param name="table">The bucket heads followed by one link per entry, using one-based indices.</param>
    /// <param name="count">The number of buckets and entries.</param>
    /// <param name="hashes">The private hash and index array.</param>
    /// <param name="index">The newly decoded index.</param>
    /// <returns>Whether this hash is known to be distinct from every previous hash.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool RememberHash(int[] table, int count, long[] hashes, int index)
    {
        uint hash = (uint)((ulong)hashes[index] >> 32);
        int bucket = (int)(((ulong)hash * (uint)count) >> 32);
        int head = table[bucket];
        int budget = 16;
        for (int link = head; link != 0; link = table[count + link - 1])
            if (--budget < 0 || (uint)((ulong)hashes[link - 1] >> 32) == hash)
                return false;
        table[count + index] = head;
        table[bucket] = index + 1;
        return true;
    }

    /// <summary>Replays a distinct prefix and its first ambiguous pair, then preserves incremental builder insertion.</summary>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <typeparam name="TReader">The generated reader for one fresh value.</typeparam>
    /// <typeparam name="TOptions">The compiled binary options.</typeparam>
    /// <param name="reader">The reader after the decoded prefix.</param>
    /// <param name="count">The complete pair count.</param>
    /// <param name="pairs">The private staging array.</param>
    /// <param name="filled">The number of complete pairs in the staging buffer.</param>
    /// <param name="deferInsertion">Whether to read the remaining entries before construction.</param>
    /// <returns>The completed default-comparer dictionary.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ImmutableDictionary<string, TValue> ReadRemainingStringPairs<TValue, TReader, TOptions>(
        scoped ref LuminPackReader reader, int count, KeyValuePair<string, TValue>[] pairs, int filled, bool deferInsertion)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        if (deferInsertion)
        {
            for (int i = filled; i < count; i++)
            {
                string? key = reader.Read<TOptions>((string?)null);
                TValue value = default!;
                default(TReader).Read<TOptions>(ref reader, ref value);
                pairs[i] = new KeyValuePair<string, TValue>(key!, value);
            }
            return CreateImmutableDictionary(pairs, count);
        }

        var builder = LuminImmutableBuilders.RentDictionary<string, TValue>();
        try
        {
            for (int i = 0; i < filled; i++)
                builder.Add(pairs[i].Key, pairs[i].Value);
            for (int i = filled; i < count; i++)
            {
                string? key = reader.Read<TOptions>((string?)null);
                TValue value = default!;
                default(TReader).Read<TOptions>(ref reader, ref value);
                builder.Add(key!, value);
            }
            return builder.ToImmutable();
        }
        finally
        {
            LuminImmutableBuilders.ReturnDictionary(builder);
        }
    }
}
