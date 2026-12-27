#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Reads a compact prefix into an empty, presized integer dictionary and leaves the next separator to the owner.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="TKey">The fixed-width integer key type.</typeparam>
    /// <typeparam name="TValue">The selected scalar or string type.</typeparam>
    /// <param name="reader">The reader at the opening object token.</param>
    /// <param name="map">The private builder or newly assigned dictionary.</param>
    /// <param name="rejectDuplicates">Whether the owner uses Add instead of the indexer.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ReadJsonIntegerPrefix<TOptions, TKey, TValue>(scoped ref LuminPackJsonReader reader,
        Dictionary<TKey, TValue> map, bool rejectDuplicates)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectStart ||
            !IsFixedInteger<TKey>() || !CanReadJsonScalarMap<TValue, TOptions>() ||
            map is null || map.GetType() != typeof(Dictionary<TKey, TValue>) ||
            !ReferenceEquals(map.Comparer, EqualityComparer<TKey>.Default) ||
            !TryGetDenseDictionaryView(map, out var view) || view._count != 0 || view._freeCount != 0 ||
            view._entries is not { Length: >= 4 } entries || view._buckets is not { } buckets ||
            buckets.Length != entries.Length)
            return;
        // Generated callers have just allocated the dictionary. Reject a manually supplied
        // input span into either backing array before installing the first link.
        ref byte input = ref MemoryMarshal.GetReference(reader.Buffer);
        ref var first = ref GetNotNullArrayReference(entries);
        long entryOffset = Unsafe.ByteOffset(ref input, ref Unsafe.As<DictionaryView<TKey, TValue>.Entry, byte>(ref first));
        long bucketOffset = Unsafe.ByteOffset(ref input, ref Unsafe.As<int, byte>(ref GetNotNullArrayReference(buckets)));
        if (entryOffset < reader.Buffer.Length && entryOffset > -(long)entries.Length * Unsafe.SizeOf<DictionaryView<TKey, TValue>.Entry>() ||
            bucketOffset < reader.Buffer.Length && bucketOffset > -(long)buckets.Length * sizeof(int))
            return;

        int count = 0;
        long policy = StableIntegerKeyVersion<TKey, TValue>.Policy;
        uint width = (uint)buckets.Length;
        ulong multiplier = GetFastModMultiplier(width);
        while (count < entries.Length)
        {
            if (!reader.TryReadIntegerProperty<TOptions, TKey>(false, out var key))
                return;
            TValue value = ReadJsonMapValue<TValue, TOptions>(ref reader, default!);
            uint hash = unchecked((uint)key.GetHashCode());
            ref int head = ref buckets[FastMod(hash, width, multiplier)];
            if (!UniqueIntegerKey(ref first, count, head, key))
            {
                if (rejectDuplicates)
                    map.Add(key, value);
                else
                    map[key] = value;
                return;
            }
            ref var entry = ref Unsafe.Add(ref first, count);
            entry.Key = key;
            entry.Value = value;
            entry.Next = head - 1;
            entry.HashCode = hash;
            // Publish every complete pair before parsing the next value. An exception filter
            // can inspect the dictionary before any surrounding finally block runs.
            head = ++count;
            view._count = count;
            view._version = unchecked(view._version + (int)policy);
        }
    }

    /// <summary>Links staged JSON pairs in an empty integer dictionary without assuming a packed pair layout.</summary>
    /// <typeparam name="TKey">The fixed-width integer key.</typeparam>
    /// <typeparam name="TValue">The declared value type.</typeparam>
    /// <param name="map">The exact dictionary after the original clear operation.</param>
    /// <param name="items">The private pairs in input order.</param>
    /// <param name="count">The number of initialized pairs.</param>
    /// <returns>True after publishing the complete run, or false with an empty map for ordinary replay.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryPopulateJsonIntegerKeys<TKey, TValue>(Dictionary<TKey, TValue> map,
        KeyValuePair<TKey, TValue>[] items, int count) where TKey : unmanaged
    {
        if (!IsFixedInteger<TKey>() || map is null || items is null || count < 8 || count > items.Length ||
            UsesLegacyHashTableFreeEntryEncoding || map.GetType() != typeof(Dictionary<TKey, TValue>) ||
            !ReferenceEquals(map.Comparer, EqualityComparer<TKey>.Default) ||
            !TryGetDenseDictionaryView(map, out var view) || view._count != 0 || view._freeCount != 0 ||
            view._entries is not { } entries || entries.Length < count ||
            view._buckets is not { } buckets || buckets.Length != entries.Length ||
            ReferenceEquals(items, entries) || ReferenceEquals(items, buckets))
            return false;

        long policy = StableIntegerKeyVersion<TKey, TValue>.Policy;
        uint width = (uint)buckets.Length;
        ulong multiplier = GetFastModMultiplier(width);
        ref int heads = ref GetNotNullArrayReference(buckets);
        ref var first = ref GetNotNullArrayReference(entries);
        ref var pairs = ref GetNotNullArrayReference(items);
        int i = 0;
        // Read typed fields even for padded pairs and references. Compute the four bucket addresses
        // independently, then install links in input order in case two keys share the same bucket.
        while (i <= count - 4)
        {
            ref var group = ref Unsafe.Add(ref pairs, i);
            TKey a = group.Key;
            TKey b = Unsafe.Add(ref group, 1).Key;
            TKey c = Unsafe.Add(ref group, 2).Key;
            TKey d = Unsafe.Add(ref group, 3).Key;
            uint ha = unchecked((uint)a.GetHashCode());
            uint hb = unchecked((uint)b.GetHashCode());
            uint hc = unchecked((uint)c.GetHashCode());
            uint hd = unchecked((uint)d.GetHashCode());
            ref int one = ref Unsafe.Add(ref heads, (nint)FastMod(ha, width, multiplier));
            ref int two = ref Unsafe.Add(ref heads, (nint)FastMod(hb, width, multiplier));
            ref int three = ref Unsafe.Add(ref heads, (nint)FastMod(hc, width, multiplier));
            ref int four = ref Unsafe.Add(ref heads, (nint)FastMod(hd, width, multiplier));

            int headA = one;
            one = i + 1;
            int headB = two;
            two = i + 2;
            int headC = three;
            three = i + 3;
            int headD = four;
            four = i + 4;
            ref var entry = ref Unsafe.Add(ref first, i);
            Store(ref entry, a, ha, headA, group.Value);
            Store(ref Unsafe.Add(ref entry, 1), b, hb, headB, Unsafe.Add(ref group, 1).Value);
            Store(ref Unsafe.Add(ref entry, 2), c, hc, headC, Unsafe.Add(ref group, 2).Value);
            Store(ref Unsafe.Add(ref entry, 3), d, hd, headD, Unsafe.Add(ref group, 3).Value);
            if ((headA | headB | headC | headD) != 0 &&
                (!UniqueIntegerKey(ref first, i, headA, a) || !UniqueIntegerKey(ref first, i + 1, headB, b) ||
                 !UniqueIntegerKey(ref first, i + 2, headC, c) || !UniqueIntegerKey(ref first, i + 3, headD, d)))
                goto rejected;
            i += 4;
        }
        while (i < count)
        {
            ref readonly var pair = ref Unsafe.Add(ref pairs, i);
            TKey key = pair.Key;
            uint hash = unchecked((uint)key.GetHashCode());
            ref int head = ref Unsafe.Add(ref heads, (nint)FastMod(hash, width, multiplier));
            if (!UniqueIntegerKey(ref first, i, head, key))
                goto rejected;
            Store(ref Unsafe.Add(ref first, i), key, hash, head, pair.Value);
            head = ++i;
        }
        view._freeList = -1;
        view._count = count;
        view._version = unchecked(view._version + count * (int)policy);
        return true;
    rejected:
        // No count or version has been published. Replay through the owner's indexer or Add
        // to preserve its duplicate policy. Release any references held by the rejected prefix.
        buckets.AsSpan().Clear();
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
            entries.AsSpan(0, count).Clear();
        return false;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Store(ref DictionaryView<TKey, TValue>.Entry entry, TKey key, uint hash, int head, TValue value)
        {
            entry.HashCode = hash;
            entry.Next = head - 1;
            entry.Key = key;
            entry.Value = value;
        }
    }

    /// <summary>Checks a one-based bucket head and the strictly earlier entries of its chain.</summary>
    /// <typeparam name="TKey">The fixed-width integer key.</typeparam>
    /// <typeparam name="TValue">The declared value type.</typeparam>
    /// <param name="start">The first validated entry.</param>
    /// <param name="index">The index being inserted.</param>
    /// <param name="head">The previous bucket head.</param>
    /// <param name="key">The candidate key.</param>
    /// <returns>Whether the chain terminates within the collision limit without a duplicate key.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool UniqueIntegerKey<TKey, TValue>(ref DictionaryView<TKey, TValue>.Entry start, int index, int head, TKey key)
        where TKey : unmanaged
    {
        if (head == 0)
            return true;
        int prior = head - 1;
        int collisions = 0;
        do
        {
            if ((uint)prior >= (uint)index || ++collisions > 100)
                return false;
            ref var candidate = ref Unsafe.Add(ref start, (nint)(uint)prior);
            if (EqualityComparer<TKey>.Default.Equals(key, candidate.Key))
                return false;
            prior = candidate.Next;
        }
        while (prior >= 0);
        return prior == -1;
    }
}
#endif
