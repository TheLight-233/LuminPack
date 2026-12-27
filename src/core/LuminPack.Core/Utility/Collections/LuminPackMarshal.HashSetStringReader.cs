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
    /// <summary>Reads a binary string set into a cleared or newly allocated framework destination.</summary>
    /// <typeparam name="TOptions">The generated binary string profile.</typeparam>
    /// <param name="reader">The input after the checked collection header.</param>
    /// <param name="set">An exact default-comparer set prepared for refill.</param>
    /// <param name="count">The validated input count.</param>
    /// <returns>True on completion, or false without consuming an element.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadPreparedStringSet<TOptions>(scoped ref LuminPackReader reader, HashSet<string?>? set, int count)
        where TOptions : struct, ILuminPackOptions
    {
        if (count <= 0 || !CanReadStringEntries<TOptions>() || set is null || set.Count != 0 ||
            !CanRetainStringSet(set, out var view) || view._entries.Length < count)
            return false;

        bool useIndex = typeof(TOptions) != typeof(LuminPackUtf8LengthOptions) && Unsafe.SizeOf<IntPtr>() == 8 &&
            count is >= 8 and <= 4096 && !UsesLegacyHashTableFreeEntryEncoding;
        try
        {
            int prefix = 0, start = 0;
            if (useIndex)
            {
                start = ReadIndexedSet(ref reader, view, count, out prefix);
                if (prefix == count)
                    return true;
            }

            ReadAndLinkStringSet<TOptions>(ref reader, view, count, prefix, start);
            if (useIndex)
                RememberStringSetIndex(view, count);
            return true;
        }
        catch (Exception error)
        {
            // Before publication Count is zero, so Clear alone cannot release partially read strings.
            Array.Clear(view._buckets);
            Array.Clear(view._entries, 0, count);
            view._count = 0;
            LuminPackExceptionHelper.Rethrow(error);
            return false;
        }
    }

    /// <summary>Limits direct entry reads to the callback-free length profiles.</summary>
    /// <typeparam name="TOptions">The generated binary profile.</typeparam>
    /// <returns>Whether the default string set may be filled directly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanReadStringEntries<TOptions>() where TOptions : struct, ILuminPackOptions =>
        typeof(TOptions) == typeof(LuminPackDefaultOptions) || typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) ||
        typeof(TOptions) == typeof(LuminPackUtf8LengthOptions);

    /// <summary>Retains nearby matching strings and their hashes after the first different element.</summary>
    /// <typeparam name="TOptions">The selected built-in profile.</typeparam>
    /// <param name="reader">The input after the first changed item.</param>
    /// <param name="view">The dense set, including the decoded first difference.</param>
    /// <param name="count">The equal old and new counts.</param>
    /// <param name="index">The position immediately after the first difference.</param>
    /// <returns>The end of the fully decoded and hashed prefix.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadChangedSetItems<TOptions>(scoped ref LuminPackReader reader, HashSetView<string?> view,
        int count, int index) where TOptions : struct, ILuminPackOptions
    {
        ref var first = ref GetNotNullArrayReference(view._entries);
        var comparer = view._comparer ?? EqualityComparer<string?>.Default;
        ref var changed = ref Unsafe.Add(ref first, index - 1);
        changed.HashCode = changed.Value is { } key ? GetStringMapHash(comparer, key) : 0;
        int misses = 1;
        while (index < count && misses < 4)
        {
            ref var entry = ref Unsafe.Add(ref first, index++);
            string? item = reader.Read<TOptions>(entry.Value);
            if (ReferenceEquals(item, entry.Value))
            {
                misses = 0;
                continue;
            }
            misses++;
            entry.Value = item;
            entry.HashCode = item is null ? 0 : GetStringMapHash(comparer, item);
        }
        return index;
    }

    /// <summary>Finishes the decode before linking any buckets and committing the unique count.</summary>
    /// <typeparam name="TOptions">The compiled built-in profile.</typeparam>
    /// <param name="reader">The current operation state.</param>
    /// <param name="view">The verified destination with cleared buckets.</param>
    /// <param name="count">The validated input count.</param>
    /// <param name="prefix">The unchanged, known distinct prefix.</param>
    /// <param name="start">The next unread element after any precomputed hashes.</param>
    private static void ReadAndLinkStringSet<TOptions>(scoped ref LuminPackReader reader, HashSetView<string?> view,
        int count, int prefix, int start) where TOptions : struct, ILuminPackOptions
    {
        var entries = view._entries;
        ref var first = ref GetNotNullArrayReference(entries);
        var buckets = view._buckets;
        ref int firstBucket = ref GetNotNullArrayReference(buckets);
        uint capacity = (uint)buckets.Length;
        ulong multiplier = Unsafe.SizeOf<IntPtr>() == 8 ? GetFastModMultiplier(capacity) : 0;
        var comparer = view._comparer ?? EqualityComparer<string?>.Default;
        for (int i = start; i < count; i++)
        {
            string? item = reader.Read<TOptions>((string?)null);
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)i);
            entry.Value = item;
            entry.HashCode = item is null ? 0 : GetStringMapHash(comparer, item);
        }

        // The original set and a private index both prove uniqueness only up to the first difference.
        for (int i = 0; i < prefix; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)i);
            uint position = GetBucketIndex(entry.HashCode, capacity, multiplier);
            ref int bucket = ref Unsafe.Add(ref firstBucket, (nint)position);
            entry.Next = bucket - 1;
            bucket = i + 1;
        }

        int unique = prefix;
        for (int i = prefix; i < count; i++)
        {
            ref var slot = ref Unsafe.Add(ref first, (nint)(uint)i);
            uint code = slot.HashCode;
            uint position = Unsafe.SizeOf<IntPtr>() == 8 ? FastMod(code, capacity, multiplier) : code % capacity;
            ref int bucket = ref Unsafe.Add(ref firstBucket, (nint)position);
            int previous = bucket - 1;
            if (previous >= 0 && ContainsHashSetEntry(ref first, previous, code, slot.Value, comparer))
                continue;
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)unique);
            if (i != unique)
            {
                entry.Value = slot.Value;
                entry.HashCode = code;
            }
            entry.Next = previous;
            bucket = ++unique;
        }
        if (unique < count)
            Array.Clear(entries, unique, count - unique);
        view._count = unique;
        view._version = unchecked(view._version + unique);
    }

    /// <summary>Checks complete UTF-16 length records against the private string index shared with dictionaries.</summary>
    /// <param name="reader">The checked record input.</param>
    /// <param name="view">The empty, validated set destination.</param>
    /// <param name="count">The number of checked input strings.</param>
    /// <param name="prefix">The number of identical initial keys.</param>
    /// <returns>The number of fully decoded items with a known hash.</returns>
    private static int ReadIndexedSet(scoped ref LuminPackReader reader, HashSetView<string?> view, int count, out int prefix)
    {
        prefix = 0;
        var weak = Volatile.Read(ref _lastStringIndex);
        if (weak is null || !weak.TryGetTarget(out var index) || index.Keys.Length != count ||
            index.Buckets.Length != view._buckets.Length || !ReferenceEquals(index.Comparer, view._comparer))
            return 0;
        ref var prior = ref GetNotNullArrayReference(index.Keys);
        ref var first = ref GetNotNullArrayReference(view._entries);
        for (int i = 0; i < count; ++i)
        {
            ref var known = ref Unsafe.Add(ref prior, i);
            if (!reader.TryConsumeStringKey(known.Key))
            {
                prefix = i;
                return ReadIndexedSetTail(ref reader, view, index, i, count);
            }
            ref var entry = ref Unsafe.Add(ref first, i);
            entry.Value = known.Key;
            entry.HashCode = known.Hash;
            entry.Next = known.Next;
        }
        index.Buckets.AsSpan().CopyTo(view._buckets);
        view._count = count;
        prefix = count;
        view._version = unchecked(view._version + count);
        return count;
    }

    /// <summary>Checks for later positional matches until four consecutive misses.</summary>
    /// <param name="reader">The input at the first unmatched key.</param>
    /// <param name="view">The verified set under construction.</param>
    /// <param name="index">The matching private index, held strongly for this read.</param>
    /// <param name="prefix">The number of unchanged initial keys.</param>
    /// <param name="count">The checked input count.</param>
    /// <returns>The next unread position.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadIndexedSetTail(scoped ref LuminPackReader reader, HashSetView<string?> view, StringMapIndex index,
        int prefix, int count)
    {
        ref var first = ref GetNotNullArrayReference(view._entries);
        int i = prefix, misses = 0;
        for (; i < count; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            ref var known = ref index.Keys[i];
            if (i != prefix && reader.TryConsumeStringKey(known.Key))
            {
                entry.Value = known.Key;
                entry.HashCode = known.Hash;
                misses = 0;
            }
            else
            {
                if (++misses == 4)
                    break;
                string? item = reader.ReadUtf16LengthString(null);
                entry.Value = item;
                entry.HashCode = item is null ? 0 : GetStringMapHash(index.Comparer, item);
            }
        }
        return i;
    }

    /// <summary>Admits a complete key sequence only after checking every key and rebuilding a private default table.</summary>
    /// <param name="view">The complete set, never retained by the index.</param>
    /// <param name="count">The checked number of input elements.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RememberStringSetIndex(HashSetView<string?> view, int count)
    {
        if (view._comparer is null || view._buckets.Length > 8192 || view._count != count ||
            !CanPopulateDictionaryEntries<string, byte>())
            return;
        ref var first = ref GetNotNullArrayReference(view._entries);
        if (!ObserveStringKeySample(count, first.HashCode, Unsafe.Add(ref first, count / 4).HashCode,
            Unsafe.Add(ref first, count / 2).HashCode, Unsafe.Add(ref first, count - 1).HashCode, requireBoth: false))
            return;
        int chars = 0;
        uint sequence = (uint)count;
        for (int i = 0; i < count; ++i)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            sequence = unchecked(sequence * 31 + entry.HashCode);
            int length = entry.Value?.Length ?? int.MaxValue;
            if (length > 64 || (chars += length) > 65536)
                return;
        }
        if (!ObserveStringKeyOrder(sequence, count, view._buckets.Length, view._comparer, requireRepeat: false))
            return;

        // A concrete set is already visible to its caller. Copy only keys and derive every link independently.
        var copy = new Dictionary<string, byte>(view._buckets.Length);
        for (int i = 0; i < count; ++i)
        {
            var key = Unsafe.Add(ref first, i).Value;
            if (key is null || !copy.TryAdd(key, 0))
                return;
        }
        var safe = GetDictionaryView<string, byte>(copy);
        if (ReferenceEquals(view._comparer, safe._comparer) && view._buckets.Length == safe._buckets.Length)
            PublishStringMapIndex(safe, count);
    }
}
#endif
