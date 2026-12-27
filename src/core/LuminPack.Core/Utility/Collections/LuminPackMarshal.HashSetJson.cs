#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Checks the complete next literal against the string at the same input position.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader inside the array.</param>
    /// <param name="prior">The candidate from the old set or a private index.</param>
    /// <param name="item">The checked string, including a possible null.</param>
    /// <returns>False at the end of the array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ReadJsonSetString<TOptions>(scoped ref LuminPackJsonReader reader, string? prior, out string? item)
        where TOptions : struct, ILuminPackOptions
    {
        item = prior;
        if (reader.TryReadNextStringLiteral<TOptions>(out var literal))
        {
            if (prior is null || !literal.SequenceEqual(prior.AsSpan()))
                item = new string(literal);
            return true;
        }
        return ReadJsonSetToken<TOptions>(ref reader, ref item);
    }

    /// <summary>Uses the normal grammar and decoder for escapes, nulls and noncompact input.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader before the token.</param>
    /// <param name="item">The comparison seed and decoded item.</param>
    /// <returns>False at the end of the array.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadJsonSetToken<TOptions>(scoped ref LuminPackJsonReader reader, ref string? item)
        where TOptions : struct, ILuminPackOptions
    {
        while (reader.Read<TOptions>())
        {
            if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ArrayEnd)
                break;
            if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ObjectEnd)
                continue;
            if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.Null)
                item = null;
            else
            {
                if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
                    LuminPackExceptionHelper.ThrowInvalidOperationException("Expected string token");
                reader.Read<TOptions>(ref item!);
            }
            return true;
        }
        return false;
    }

    /// <summary>Consumes the remaining elements through normal insertion after the checked prefix.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader at the last consumed element or the opening bracket.</param>
    /// <param name="set">The destination with all decoded elements linked.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadJsonSetTail<TOptions>(scoped ref LuminPackJsonReader reader, HashSet<string?> set)
        where TOptions : struct, ILuminPackOptions
    {
        while (ReadJsonSetString<TOptions>(ref reader, null, out var next))
            set.Add(next);
    }

    /// <summary>Relinks the verified prefix and checks every later item for duplicates in input order.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader after the first difference.</param>
    /// <param name="target">The set receiving the decoded elements.</param>
    /// <param name="source">The original dense set with the same internal comparer.</param>
    /// <param name="prefix">The number of matching string positions.</param>
    /// <param name="count">The validated original count within both entry arrays.</param>
    /// <param name="item">The first changed string.</param>
    /// <param name="reuse">Whether the original set is being refilled in place.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadChangedJsonSet<TOptions>(scoped ref LuminPackJsonReader reader, HashSet<string?> target,
        HashSetView<string?> source, int prefix, int count, string? item, bool reuse)
        where TOptions : struct, ILuminPackOptions
    {
        var view = new HashSetView<string?>(target);
        var comparer = view._comparer;
        if (reuse)
            Array.Clear(view._buckets);
        else if (prefix != 0)
            Array.Copy(source._entries, view._entries, prefix);

        ref var original = ref GetNotNullArrayReference(source._entries);
        ref var first = ref GetNotNullArrayReference(view._entries);
        ref int buckets = ref GetNotNullArrayReference(view._buckets);
        uint capacity = (uint)view._buckets.Length;
        ulong multiplier = Unsafe.SizeOf<IntPtr>() == 8 ? GetFastModMultiplier(capacity) : 0;
        for (int i = 0; i < prefix; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            ref int bucket = ref Unsafe.Add(ref buckets, (nint)GetBucketIndex(entry.HashCode, capacity, multiplier));
            entry.Next = bucket - 1;
            bucket = i + 1;
        }

        int unique = prefix;
        int index = prefix;
        int misses = 0;
        try
        {
            while (true)
            {
                // Compaction always writes at or before this input position, leaving later seeds intact.
                ref var prior = ref Unsafe.Add(ref original, index);
                bool same = ReferenceEquals(prior.Value, item);
                uint hash = same ? prior.HashCode : item is null ? 0 : GetStringMapHash(comparer, item);
                ref int bucket = ref Unsafe.Add(ref buckets, (nint)GetBucketIndex(hash, capacity, multiplier));
                int previous = bucket - 1;
                int current = previous;
                int collisions = 0;
                while (current >= 0 && collisions < 100)
                {
                    ref var linked = ref Unsafe.Add(ref first, current);
                    if (linked.HashCode == hash && linked.Value == item)
                        break;
                    collisions++;
                    current = linked.Next;
                }
                if (collisions >= 100)
                    break;
                if (current < 0)
                {
                    ref var slot = ref Unsafe.Add(ref first, unique);
                    slot.HashCode = hash;
                    slot.Value = item;
                    slot.Next = previous;
                    bucket = ++unique;
                }
                if (++index == count)
                    break;
                misses = same ? 0 : misses + 1;
                string? seed = misses < 4 ? Unsafe.Add(ref original, index).Value : null;
                if (!ReadJsonSetString<TOptions>(ref reader, seed, out item))
                    return;
            }
        }
        finally
        {
            // A concrete JSON set exposes each successful insertion even when a later token fails.
            if (reuse && unique < count)
                Array.Clear(view._entries, unique, count - unique);
            view._count = unique;
            view._version = unchecked(view._version + unique);
        }

        // Long chains must go through the framework's collision handling, including the pending item.
        if (index < count)
            target.Add(item);
        ReadJsonSetTail<TOptions>(ref reader, target);
    }

    /// <summary>Checks an empty set against a privately linked, weakly held string index.</summary>
    /// <typeparam name="TOptions">The built-in UTF-16 JSON profile.</typeparam>
    /// <param name="reader">The reader after the opening bracket.</param>
    /// <param name="set">The presized default-comparer destination.</param>
    /// <param name="view">Its validated empty storage.</param>
    /// <returns>The same destination after reading the array.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static HashSet<string?> ReadNewJsonStringSet<TOptions>(scoped ref LuminPackJsonReader reader,
        HashSet<string?> set, HashSetView<string?> view) where TOptions : struct, ILuminPackOptions
    {
        int start = reader.Position;
        var weak = Volatile.Read(ref _lastStringIndex);
        if (weak is not null && weak.TryGetTarget(out var index) && index.Buckets.Length == view._buckets.Length &&
            index.Keys.Length <= view._entries.Length && ReferenceEquals(index.Comparer, view._comparer))
        {
            int matched = 0;
            string? item = null;
            try
            {
                while (matched < index.Keys.Length)
                {
                    ref var known = ref index.Keys[matched];
                    if (!ReadJsonSetString<TOptions>(ref reader, known.Key, out item))
                        return set;
                    if (!ReferenceEquals(known.Key, item))
                        break;
                    ref var entry = ref view._entries[matched];
                    entry.HashCode = known.Hash;
                    entry.Value = known.Key;
                    entry.Next = known.Next;
                    matched++;
                }
            }
            finally
            {
                if (matched == index.Keys.Length)
                    index.Buckets.AsSpan().CopyTo(view._buckets);
                else if (matched != 0)
                {
                    // Copied links only point backwards. A shorter prefix needs its own bucket heads.
                    uint capacity = (uint)view._buckets.Length;
                    ulong multiplier = GetFastModMultiplier(capacity);
                    for (int i = 0; i < matched; i++)
                        view._buckets[GetBucketIndex(view._entries[i].HashCode, capacity, multiplier)] = i + 1;
                }
                view._count = matched;
                view._version = unchecked(view._version + matched);
            }

            if (matched == index.Keys.Length)
            {
                ReadJsonSetTail<TOptions>(ref reader, set);
                return set;
            }

            set.Add(item);
            int misses = 1;
            while (++matched < index.Keys.Length && misses < 4)
            {
                string saved = index.Keys[matched].Key;
                if (!ReadJsonSetString<TOptions>(ref reader, saved, out item))
                    return set;
                set.Add(item);
                misses = ReferenceEquals(saved, item) ? 0 : misses + 1;
            }
        }

        ReadJsonSetTail<TOptions>(ref reader, set);
        // Skip admission scans for inputs larger than the key budget plus compact quotes and separators.
        // Whitespace and escapes may suppress admission. The index builder still checks every decoded key.
        if (set.Count is >= 8 and <= 4096 && reader.Position - start <= (65536 + 3 * set.Count) * sizeof(char))
            RememberStringSetIndex(view, set.Count);
        return set;
    }
}
#endif
