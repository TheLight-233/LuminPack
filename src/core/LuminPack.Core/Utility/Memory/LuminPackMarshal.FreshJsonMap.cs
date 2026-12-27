#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Reads a JSON object into a newly allocated, presized string dictionary.</summary>
    /// <typeparam name="TValue">The generated string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening delimiter.</param>
    /// <param name="map">The empty dictionary created by the generated owner.</param>
    /// <param name="rejectDuplicates">Whether the original owner inserts with Add instead of the indexer.</param>
    /// <returns>True on completion, or false before reading any property.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadPreparedJsonStringMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map, bool rejectDuplicates) where TOptions : struct, ILuminPackOptions =>
        TryBuildJsonStringMap<TValue, TOptions>(ref reader, map, rejectDuplicates, requireValueHead: false);

    /// <summary>Builds a frozen dictionary's temporary map with its original property token checks.</summary>
    /// <typeparam name="TValue">The generated string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening delimiter.</param>
    /// <param name="map">The exclusive mutable builder.</param>
    /// <returns>True on completion, or false before reading any property.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadPreparedFrozenJsonMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map) where TOptions : struct, ILuminPackOptions =>
        TryBuildJsonStringMap<TValue, TOptions>(ref reader, map, rejectDuplicates: true, requireValueHead: true);

    /// <summary>Populates a prepared map using its owner's duplicate and property selection rules.</summary>
    /// <typeparam name="TValue">The generated string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening delimiter.</param>
    /// <param name="map">The empty dictionary created by the generated owner.</param>
    /// <param name="rejectDuplicates">Whether the owner uses Add instead of the indexer.</param>
    /// <param name="requireValueHead">Whether an unrecognized value must leave the colon for tokenization.</param>
    /// <returns>True on completion, or false before reading any property.</returns>
    private static bool TryBuildJsonStringMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map, bool rejectDuplicates, bool requireValueHead) where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectStart || !CanReadJsonScalarMap<TValue, TOptions>() ||
            map is null || map.GetType() != typeof(Dictionary<string, TValue>) ||
            !TryGetDenseDictionaryView(map, out var view) || view._count != 0 || view._freeCount != 0 ||
            view._buckets is not { Length: >= 8 and <= 8192 } || view._entries is null || view._comparer is null ||
            !ReferenceEquals(map.Comparer, EqualityComparer<string>.Default))
            return false;

        bool admit = true;
        var weak = Volatile.Read(ref _lastStringIndex);
        if (weak is not null && weak.TryGetTarget(out var index) && index.Buckets.Length == view._buckets.Length &&
            index.Keys.Length <= view._entries.Length && ReferenceEquals(index.Comparer, view._comparer) &&
            ReadIndexedJsonMap<TValue, TOptions>(ref reader, map, view, index, rejectDuplicates, requireValueHead, out admit))
            return true;

        ReadFreshJsonMapTail<TValue, TOptions>(ref reader, map, view, rejectDuplicates, requireValueHead);
        if (admit && map.Count is >= 8 and <= 4096)
            RememberStringMapIndex(view, map.Count, published: true, allowPartialSample: true);
        return true;
    }

    /// <summary>Reads an object dictionary in property order, publishing each completed value through the indexer.</summary>
    /// <typeparam name="TValue">The ordinary generated object type.</typeparam>
    /// <typeparam name="TReader">The stateless generated value reader.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening delimiter.</param>
    /// <param name="value">The caller's destination, visible to value callbacks.</param>
    /// <returns>True on completion, or false before allocating or consuming input.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadFreshJsonPayloadMap<TValue, TReader, TOptions>(scoped ref LuminPackJsonReader reader,
        scoped ref Dictionary<string, TValue> value)
        where TReader : struct, ILuminPackJsonReader<TValue> where TOptions : struct, ILuminPackOptions
    {
        if (value is not null || !CanPopulateDictionaryEntries<string, TValue>() || UsesLegacyHashTableFreeEntryEncoding)
            return false;
        int capacity = reader.GetObjectRecordCapacityHint<TOptions>();
        if (capacity == 0)
            return false;

        var map = new Dictionary<string, TValue>(capacity);
        value = map;
        var view = new DictionaryView<string, TValue>(map);
        var buckets = view._buckets;
        var comparer = view._comparer;
        var weak = Volatile.Read(ref _lastStringIndex);
        var index = weak is not null && weak.TryGetTarget(out var candidate) && candidate.Buckets.Length == buckets.Length &&
            ReferenceEquals(candidate.Comparer, comparer) ? candidate : null;
        int count = 0;
        int misses = 0;
        while (true)
        {
            string? seed = index is not null && count < index.Keys.Length ? index.Keys[count].Key : null;
            if (!ReadJsonMapKey<TOptions>(ref reader, seed, out var key, requireValueHead: false))
                break;
            TValue item = default!;
            default(TReader).Read<TOptions>(ref reader, ref item);
            // A callback can resize, clear or replace the published map. Never carry an entry
            // reference or a bucket link across it, even when the private name matched exactly.
            value[key] = item;
            ++count;
            if (index is not null)
            {
                misses = ReferenceEquals(key, seed) ? 0 : misses + 1;
                if (misses == 4 || !ReferenceEquals(value, map))
                    index = null;
            }
        }
        if (index is null && count is >= 8 and <= 4096 && ReferenceEquals(value, map) &&
            view._count == count && view._freeCount == 0 && ReferenceEquals(buckets, view._buckets) &&
            ReferenceEquals(comparer, view._comparer))
            RememberStringMapIndex(view, count, published: true, allowPartialSample: true);
        return true;
    }

    /// <summary>Checks names against the weak key index while filling an exclusive frozen dictionary builder.</summary>
    /// <typeparam name="TValue">The ordinary generated object type.</typeparam>
    /// <typeparam name="TReader">The stateless generated value reader.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The cursor at the opening object token.</param>
    /// <param name="builder">An empty default dictionary, exclusively leased until the final freeze.</param>
    /// <returns>True on completion, or false without consuming any property.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadPreparedJsonPayloadMap<TValue, TReader, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> builder)
        where TReader : struct, ILuminPackJsonReader<TValue> where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectStart ||
            (!LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true) && !LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) ||
            !CanPopulateDictionaryEntries<string, TValue>() || UsesLegacyHashTableFreeEntryEncoding ||
            builder is null || builder.GetType() != typeof(Dictionary<string, TValue>) ||
            !ReferenceEquals(builder.Comparer, EqualityComparer<string>.Default) || (int)StableStringKeyVersion<TValue>.Policy != 1)
            return false;

        var view = new DictionaryView<string, TValue>(builder);
        if (view._count != 0 || view._freeCount != 0 || view._comparer is null)
            return false;
        if (view._buckets is not { Length: >= 8 })
        {
            int capacity = reader.GetObjectRecordCapacityHint<TOptions>();
            if (capacity == 0)
                return false;
            builder.EnsureCapacity(capacity);
        }

        var entries = view._entries;
        var buckets = view._buckets;
        var comparer = view._comparer;
        if (entries is null || buckets is not { Length: >= 8 and <= 8192 })
            return false;

        int version = view._version;
        int count = 0;
        var weak = Volatile.Read(ref _lastStringIndex);
        var index = weak is not null && weak.TryGetTarget(out var candidate) && candidate.Buckets.Length == buckets.Length &&
            candidate.Keys.Length <= entries.Length && ReferenceEquals(candidate.Comparer, comparer) ? candidate : null;
        if (index is not null)
        {
            ulong multiplier = view._fastModMultiplier;
            while (count < index.Keys.Length)
            {
                string prior = index.Keys[count].Key;
                if (!ReadJsonMapKey<TOptions>(ref reader, prior, out var key))
                    return true;
                TValue item = default!;
                default(TReader).Read<TOptions>(ref reader, ref item);
                // An object reader can run arbitrary code. Check the entire prefix proof again before taking an entry reference.
                if (!ReferenceEquals(prior, key) || view._count != count || view._freeCount != 0 ||
                    view._version != unchecked(version + count) || !ReferenceEquals(entries, view._entries) ||
                    !ReferenceEquals(buckets, view._buckets) || !ReferenceEquals(comparer, view._comparer))
                {
                    builder.Add(key, item);
                    count++;
                    break;
                }
                ref var saved = ref index.Keys[count];
                ref var entry = ref entries[count];
                entry.Key = key;
                entry.Value = item;
                entry.HashCode = saved.Hash;
                entry.Next = saved.Next;
                buckets[FastMod(saved.Hash, (uint)buckets.Length, multiplier)] = ++count;
                view._count = count;
                view._version = unchecked(version + count);
            }
        }

        // The first changed key invalidates all later links. Independent names can still match.
        int misses = 0;
        while (true)
        {
            string? seed = index is not null && count < index.Keys.Length ? index.Keys[count].Key : null;
            if (!ReadJsonMapKey<TOptions>(ref reader, seed, out var key))
                break;
            TValue item = default!;
            default(TReader).Read<TOptions>(ref reader, ref item);
            builder.Add(key, item);
            count++;
            if (index is not null)
            {
                misses = ReferenceEquals(key, seed) ? 0 : misses + 1;
                if (misses == 4)
                    index = null;
            }
        }
        if (index is null && count is >= 8 and <= 4096 && view._count == count && view._freeCount == 0 &&
            view._version == unchecked(version + count) && ReferenceEquals(entries, view._entries) &&
            ReferenceEquals(buckets, view._buckets) && ReferenceEquals(comparer, view._comparer))
            RememberStringMapIndex(view, count, published: true, allowPartialSample: true);
        return true;
    }

    /// <summary>Checks each complete key and decodes its value without looking up a previous value.</summary>
    /// <typeparam name="TValue">The admitted string or primitive type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader before the next property.</param>
    /// <param name="seed">The candidate name in the private key index.</param>
    /// <param name="requireValueHead">Whether an unrecognized value must leave the colon for tokenization.</param>
    /// <param name="key">The decoded name on success.</param>
    /// <param name="value">The freshly read value on success.</param>
    /// <returns>False at the end of the object.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ReadFreshJsonPair<TValue, TOptions>(scoped ref LuminPackJsonReader reader, string? seed,
        bool requireValueHead, out string key, out TValue value) where TOptions : struct, ILuminPackOptions
    {
        value = default!;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() &&
            reader.TryReadLiteralPropertyPair<TOptions>(seed, out key, ref Unsafe.As<TValue, string>(ref value)))
            return true;
        if (!ReadJsonMapKey<TOptions>(ref reader, seed, out key, requireValueHead))
            return false;
        value = ReadJsonMapValue<TValue, TOptions>(ref reader, default!);
        return true;
    }

    /// <summary>Copies links only for the checked prefix and uses ordinary insertion across small changes.</summary>
    /// <typeparam name="TValue">The admitted string or primitive type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader inside the object.</param>
    /// <param name="map">The new dictionary.</param>
    /// <param name="view">The checked empty storage.</param>
    /// <param name="index">The immutable key and bucket snapshot with matching capacity and comparer.</param>
    /// <param name="rejectDuplicates">Whether the generated insertion uses Add.</param>
    /// <param name="requireValueHead">Whether an unrecognized value must leave the colon for tokenization.</param>
    /// <param name="admit">Whether to consider an unrelated key sequence after completing the object.</param>
    /// <returns>True after consuming the object end, or false to continue with the unindexed tail.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadIndexedJsonMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader, Dictionary<string, TValue> map,
        DictionaryView<string, TValue> view, StringMapIndex index, bool rejectDuplicates, bool requireValueHead, out bool admit)
        where TOptions : struct, ILuminPackOptions
    {
        admit = false;
        int matched = 0;
        long policy = StableStringKeyVersion<TValue>.Policy;
        var entries = view._entries;
        string key = null!;
        TValue value = default!;
        try
        {
            while (matched < index.Keys.Length)
            {
                ref var saved = ref index.Keys[matched];
                if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, saved.Key, requireValueHead, out key, out value))
                    return true;
                if (!ReferenceEquals(saved.Key, key))
                    break;
                ref var entry = ref entries[matched];
                entry.Key = key;
                entry.Value = value;
                entry.Next = saved.Next;
                entry.HashCode = saved.Hash;
                matched++;
            }
        }
        finally
        {
            // A fresh concrete dictionary exposes every complete pair, including on a failed value read.
            if (matched == index.Keys.Length)
                index.Buckets.AsSpan().CopyTo(view._buckets);
            else if (matched != 0)
            {
                // The private links point backwards, so only the heads change for a shorter prefix.
                uint width = (uint)view._buckets.Length;
                ulong multiplier = GetFastModMultiplier(width);
                for (int i = 0; i < matched; i++)
                    view._buckets[FastMod(entries[i].HashCode, width, multiplier)] = i + 1;
            }
            view._count = matched;
            view._version = unchecked(view._version + matched * (int)policy);
        }

        if (matched == index.Keys.Length && !ReadFreshJsonPair<TValue, TOptions>(ref reader, null, requireValueHead, out key, out value))
            return true;
        InsertJsonPair(map, key, value, rejectDuplicates);
        // Keep a useful index when two key orders differ at a few positions.
        admit = matched == 0;
        int misses = 1;
        while (++matched < index.Keys.Length && misses < 4)
        {
            string seed = index.Keys[matched].Key;
            if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, seed, requireValueHead, out key, out value))
                return true;
            InsertJsonPair(map, key, value, rejectDuplicates);
            misses = ReferenceEquals(key, seed) ? 0 : misses + 1;
            if (misses == 0)
                admit = false;
        }
        return false;
    }

    /// <summary>Links new keys as their values finish, retaining the generated fallback for growth and duplicates.</summary>
    /// <typeparam name="TValue">The admitted string or primitive type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader before the remaining properties.</param>
    /// <param name="map">The new dictionary with a possibly populated prefix.</param>
    /// <param name="view">The checked dense storage.</param>
    /// <param name="rejectDuplicates">Whether the generated insertion uses Add.</param>
    /// <param name="requireValueHead">Whether an unrecognized value must leave the colon for tokenization.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadFreshJsonMapTail<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map, DictionaryView<string, TValue> view, bool rejectDuplicates, bool requireValueHead)
        where TOptions : struct, ILuminPackOptions
    {
        int start = view._count;
        int count = start;
        long policy = StableStringKeyVersion<TValue>.Policy;
        uint width = (uint)view._buckets.Length;
        ulong multiplier = GetFastModMultiplier(width);
        var entries = view._entries;
        ref var first = ref GetNotNullArrayReference(entries);
        var comparer = view._comparer;
        string key = null!;
        TValue value = default!;
        try
        {
            while (count < entries.Length)
            {
                if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, null, requireValueHead, out key, out value))
                    return;
                uint hash = GetStringMapHash(comparer, key);
                ref int head = ref view._buckets[FastMod(hash, width, multiplier)];
                if (!CanLinkStringKey(ref first, head - 1, count, hash, key, comparer))
                    break;
                ref var entry = ref Unsafe.Add(ref first, count);
                entry.Key = key;
                entry.Value = value;
                entry.Next = head - 1;
                entry.HashCode = hash;
                head = ++count;
            }
        }
        finally
        {
            view._count = count;
            view._version = unchecked(view._version + (count - start) * (int)policy);
        }

        if (count < entries.Length)
            InsertJsonPair(map, key, value, rejectDuplicates);
        while (ReadFreshJsonPair<TValue, TOptions>(ref reader, null, requireValueHead, out key, out value))
            InsertJsonPair(map, key, value, rejectDuplicates);
    }

    /// <summary>Preserves the original duplicate-key policy at a public insertion boundary.</summary>
    /// <typeparam name="TValue">The property value type.</typeparam>
    /// <param name="map">The new dictionary.</param>
    /// <param name="key">The checked property name.</param>
    /// <param name="value">The decoded property value.</param>
    /// <param name="rejectDuplicates">Whether to reject a duplicate instead of replacing its value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void InsertJsonPair<TValue>(Dictionary<string, TValue> map, string key, TValue value, bool rejectDuplicates)
    {
        if (rejectDuplicates)
            map.Add(key, value);
        else
            map[key] = value;
    }
}
#endif
