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
        Dictionary<string, TValue> map, bool rejectDuplicates) where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectStart || !CanReadJsonStringMap<TValue, TOptions>() ||
            map is null || map.GetType() != typeof(Dictionary<string, TValue>) ||
            !TryGetDenseDictionaryView(map, out var view) || view._count != 0 || view._freeCount != 0 ||
            view._buckets is not { Length: >= 8 and <= 8192 } || view._entries is null || view._comparer is null ||
            !ReferenceEquals(map.Comparer, EqualityComparer<string>.Default))
            return false;

        bool admit = true;
        var weak = Volatile.Read(ref _lastStringIndex);
        if (weak is not null && weak.TryGetTarget(out var index) && index.Buckets.Length == view._buckets.Length &&
            index.Keys.Length <= view._entries.Length && ReferenceEquals(index.Comparer, view._comparer) &&
            ReadIndexedJsonMap<TValue, TOptions>(ref reader, map, view, index, rejectDuplicates, out admit))
            return true;

        ReadFreshJsonMapTail<TValue, TOptions>(ref reader, map, view, rejectDuplicates);
        if (admit && map.Count is >= 8 and <= 4096)
            RememberStringMapIndex(view, map.Count, published: true, allowPartialSample: true);
        return true;
    }

    /// <summary>Checks each complete key and decodes its value without looking up a previous value.</summary>
    /// <typeparam name="TValue">The admitted string or primitive type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader before the next property.</param>
    /// <param name="seed">The candidate name in the private key index.</param>
    /// <param name="key">The decoded name on success.</param>
    /// <param name="value">The freshly read value on success.</param>
    /// <returns>False at the end of the object.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ReadFreshJsonPair<TValue, TOptions>(scoped ref LuminPackJsonReader reader, string? seed,
        out string key, out TValue value) where TOptions : struct, ILuminPackOptions
    {
        value = default!;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() &&
            reader.TryReadLiteralPropertyPair<TOptions>(seed, out key, ref Unsafe.As<TValue, string>(ref value)))
            return true;
        if (!ReadJsonMapKey<TOptions>(ref reader, seed, out key, requireValueHead: false))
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
    /// <param name="admit">Whether to consider an unrelated key sequence after completing the object.</param>
    /// <returns>True after consuming the object end, or false to continue with the unindexed tail.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadIndexedJsonMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader, Dictionary<string, TValue> map,
        DictionaryView<string, TValue> view, StringMapIndex index, bool rejectDuplicates, out bool admit)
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
                if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, saved.Key, out key, out value))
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

        if (matched == index.Keys.Length && !ReadFreshJsonPair<TValue, TOptions>(ref reader, null, out key, out value))
            return true;
        InsertJsonPair(map, key, value, rejectDuplicates);
        // Keep a useful index when two key orders differ at a few positions.
        admit = matched == 0;
        int misses = 1;
        while (++matched < index.Keys.Length && misses < 4)
        {
            string seed = index.Keys[matched].Key;
            if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, seed, out key, out value))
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
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadFreshJsonMapTail<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map, DictionaryView<string, TValue> view, bool rejectDuplicates)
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
                if (!ReadFreshJsonPair<TValue, TOptions>(ref reader, null, out key, out value))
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
        while (ReadFreshJsonPair<TValue, TOptions>(ref reader, null, out key, out value))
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
