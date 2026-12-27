#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Token = LuminPack.Core.LuminPackJsonReader.JsonTokenType;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Reads a complete JSON object before publishing a replacement in a dense string dictionary.</summary>
    /// <typeparam name="TValue">The generated string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening delimiter.</param>
    /// <param name="map">The original dictionary to refill.</param>
    /// <returns>True after publication, or false without consuming any input.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryRefillJsonStringMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map) where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType != Token.ObjectStart || !CanReadJsonStringMap<TValue, TOptions>() ||
            map is null || map.GetType() != typeof(Dictionary<string, TValue>) ||
            !TryGetDenseDictionaryView(map, out var view) || view._count <= 0 || view._freeCount != 0 ||
            view._entries is not { } entries || entries.Length < view._count || view._buckets is not { Length: > 0 } ||
            view._comparer is null || (!ReferenceEquals(map.Comparer, EqualityComparer<string>.Default) &&
            !ReferenceEquals(map.Comparer, StringComparer.Ordinal)))
            return false;

        ReadExistingJsonMap<TValue, TOptions>(ref reader, map, view);
        return true;
    }

    /// <summary>Restricts direct entry reads to the exact built-in value operations with no consumer callbacks.</summary>
    /// <typeparam name="TValue">The generated value type.</typeparam>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <returns>Whether the reader can use the existing token and scalar operations directly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanReadJsonStringMap<TValue, TOptions>() where TOptions : struct, ILuminPackOptions =>
        !UsesLegacyHashTableFreeEntryEncoding &&
        (LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true) || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) &&
        (typeof(TValue) == typeof(string) || typeof(TValue) == typeof(int) || typeof(TValue) == typeof(long) ||
        typeof(TValue) == typeof(uint) || typeof(TValue) == typeof(ulong) || typeof(TValue) == typeof(short) ||
        typeof(TValue) == typeof(ushort) || typeof(TValue) == typeof(byte) || typeof(TValue) == typeof(sbyte) ||
        typeof(TValue) == typeof(char) || typeof(TValue) == typeof(float) || typeof(TValue) == typeof(double));

    /// <summary>Reads the next dictionary name and selects its value, keeping an equal candidate string.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The operation cursor inside the object.</param>
    /// <param name="seed">The prior key at this ordinal, if any.</param>
    /// <param name="selected">Whether the first property token has already been selected.</param>
    /// <param name="key">The decoded key when a value is selected.</param>
    /// <returns>False after the end of the object, or true with the value token selected.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool ReadJsonDictionaryKey<TOptions>(scoped ref LuminPackJsonReader reader, string? seed,
        bool selected, out string key) where TOptions : struct, ILuminPackOptions
    {
        if (!selected)
            return ReadJsonMapKey<TOptions>(ref reader, seed, out key);
        key = seed!;
        return ReadJsonMapTokens<TOptions>(ref reader, ref key, selected: true);
    }

    /// <summary>Decodes a complete string property when the value candidate is independent of the decoded key.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The operation cursor inside the object.</param>
    /// <param name="seed">The prior name or null.</param>
    /// <param name="selected">Whether the first property token is already current.</param>
    /// <param name="prior">The previous value at this ordinal or null.</param>
    /// <param name="key">The decoded name on success.</param>
    /// <param name="value">The decoded string on success, including null values.</param>
    /// <returns>False after the end of the object, or true after one complete property.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ReadJsonTextProperty<TOptions>(scoped ref LuminPackJsonReader reader, string? seed, bool selected,
        string? prior, out string key, out string value) where TOptions : struct, ILuminPackOptions
    {
        value = prior!;
        if (!selected && reader.TryReadLiteralPropertyPair<TOptions>(seed, out key, ref value))
            return true;
        if (!ReadJsonDictionaryKey<TOptions>(ref reader, seed, selected, out key))
            return false;
        value = ReadJsonMapValue<string, TOptions>(ref reader, value);
        return true;
    }

    /// <summary>Decodes an object property with the candidate key from the same ordinal position.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader before the next name or object end.</param>
    /// <param name="seed">The candidate key, or null.</param>
    /// <param name="key">The checked property name on success.</param>
    /// <param name="requireValueHead">Whether a truncated property must use the original colon diagnostic.</param>
    /// <returns>False at the end of the object.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ReadJsonMapKey<TOptions>(scoped ref LuminPackJsonReader reader, string? seed, out string key,
        bool requireValueHead = true) where TOptions : struct, ILuminPackOptions
    {
        if (reader.TryReadSeededProperty<TOptions>(seed, out key, requireValueHead))
            return true;
        key = seed!;
        return ReadJsonMapTokens<TOptions>(ref reader, ref key);
    }

    /// <summary>Runs the generated dictionary grammar on a property that needs ordinary tokenization.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The original cursor before the unmatched property.</param>
    /// <param name="key">The prior name and decoded key.</param>
    /// <param name="selected">Whether the first property token is already current.</param>
    /// <returns>Whether a property value token was selected.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadJsonMapTokens<TOptions>(scoped ref LuminPackJsonReader reader, ref string key, bool selected = false)
        where TOptions : struct, ILuminPackOptions
    {
        if (!selected && !reader.Read<TOptions>())
            LuminPackExceptionHelper.ThrowFormatException("Expected the end of the JSON dictionary object.");
        if (reader.CurrentTokenType == Token.ObjectEnd)
            return false;
        if (reader.CurrentTokenType != Token.String)
            LuminPackExceptionHelper.ThrowFormatException("Expected a JSON dictionary property name.");
        reader.Read<TOptions>(ref key);
        if (!reader.Read<TOptions>() || reader.CurrentTokenType is Token.ObjectEnd or Token.ArrayEnd)
            LuminPackExceptionHelper.ThrowFormatException("Expected a value for the JSON dictionary property.");
        return true;
    }

    /// <summary>Uses the selected primitive reader or the string owner's null and token checks.</summary>
    /// <typeparam name="TValue">The admitted string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader on the selected value token.</param>
    /// <param name="prior">The previous value at this key for a string read.</param>
    /// <returns>The complete property value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TValue ReadJsonMapValue<TValue, TOptions>(scoped ref LuminPackJsonReader reader, TValue prior)
        where TOptions : struct, ILuminPackOptions
    {
        // String is the only reference admitted by CanReadJsonStringMap.
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
            return reader.Read<TValue, TOptions>();
        if (reader.CurrentTokenType == Token.Null)
        {
            reader.CompleteValue();
            return default!;
        }
        if (reader.CurrentTokenType != Token.String)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected string token");
        reader.Read<TOptions>(ref Unsafe.As<TValue, string>(ref prior));
        return prior;
    }

    /// <summary>Requires reference identity for strings and distinguishes both signs of floating-point zero.</summary>
    /// <typeparam name="TValue">The admitted value type.</typeparam>
    /// <param name="prior">The existing slot.</param>
    /// <param name="value">The decoded value.</param>
    /// <returns>Whether leaving the slot untouched preserves the complete result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SameJsonMapValue<TValue>(ref TValue prior, ref TValue value)
    {
        if (typeof(TValue) == typeof(string))
            return ReferenceEquals(prior, value);
        if (typeof(TValue) == typeof(float))
            return Unsafe.As<TValue, int>(ref prior) == Unsafe.As<TValue, int>(ref value);
        if (typeof(TValue) == typeof(double))
            return Unsafe.As<TValue, long>(ref prior) == Unsafe.As<TValue, long>(ref value);
        return EqualityComparer<TValue>.Default.Equals(prior, value);
    }

    /// <summary>Keeps the unchanged prefix in place and stages the remaining pairs until the object closes.</summary>
    /// <typeparam name="TValue">The admitted string or primitive value type.</typeparam>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader on the opening brace.</param>
    /// <param name="map">The original dictionary.</param>
    /// <param name="view">The checked dense storage with a framework comparer.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadExistingJsonMap<TValue, TOptions>(scoped ref LuminPackJsonReader reader,
        Dictionary<string, TValue> map, DictionaryView<string, TValue> view) where TOptions : struct, ILuminPackOptions
    {
        int oldCount = view._count;
        var entries = view._entries;
        long policy = StableStringKeyVersion<TValue>.Policy;
        int prefix = 0, used = 0;
        int lastEnd = 0, chainBound = 0;
        bool stable = true;
        KeyValuePair<string, TValue>[]? pairs = null;
        try
        {
            while (true)
            {
                int index = prefix + used;
                string? seed = index < oldCount ? entries[index].Key : null;
                if (!ReadJsonMapKey<TOptions>(ref reader, seed, out var key))
                    break;
                bool same = ReferenceEquals(seed, key);
                TValue prior = default!;
                if (typeof(TValue) == typeof(string))
                {
                    if (same)
                        prior = entries[index].Value;
                    else
                        map.TryGetValue(key, out prior!);
                }
                TValue value = ReadJsonMapValue<TValue, TOptions>(ref reader, prior);
                if (same && stable)
                {
                    // The same disjoint-link bound as TryCommitStableStringKeys proves that a retained
                    // prefix needs no framework collision fallback when rebuilding a changed suffix.
                    int next = entries[index].Next;
                    if (unchecked((uint)(next + 1)) > (uint)index)
                        stable = false;
                    else
                    {
                        if (next >= lastEnd)
                        {
                            lastEnd = index;
                            chainBound++;
                        }
                        if (pairs is null && chainBound <= 100 && SameJsonMapValue(ref entries[index].Value, ref value))
                        {
                            prefix++;
                            continue;
                        }
                    }
                }
                else
                    stable = false;

                pairs ??= LuminStaging<KeyValuePair<string, TValue>>.Rent(Math.Max(1, oldCount - prefix));
                if (used == pairs.Length)
                    GrowJsonMapPairs(ref pairs, used);
                pairs[used++] = new KeyValuePair<string, TValue>(key, value);
            }

            int count = prefix + used;
            if (stable && count == oldCount && (chainBound <= 100 || StableStringKeyChains(entries, count)))
            {
                for (int i = 0; i < used; i++)
                    entries[prefix + i].Value = pairs![i].Value;
                view._freeList = -1;
                view._version = unchecked(view._version + (int)(policy >> 32) + count * (int)policy);
            }
            else if (count == 0)
                map.Clear();
            else
                RelinkJsonMap(map, view, count, prefix, pairs, policy);
        }
        finally
        {
            if (pairs is not null)
                LuminStaging<KeyValuePair<string, TValue>>.Return(pairs, used);
        }
    }

    /// <summary>Grows the exclusive suffix lease and clears the released references.</summary>
    /// <typeparam name="TValue">The property value type.</typeparam>
    /// <param name="pairs">The full lease, replaced by the larger one.</param>
    /// <param name="count">The number of initialized pairs.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void GrowJsonMapPairs<TValue>(ref KeyValuePair<string, TValue>[] pairs, int count)
    {
        var larger = LuminStaging<KeyValuePair<string, TValue>>.Rent(checked(count * 2));
        Array.Copy(pairs, larger, count);
        LuminStaging<KeyValuePair<string, TValue>>.Return(pairs, count);
        pairs = larger;
    }

    /// <summary>Commits fully decoded entries, reusing a hash only for an identical key at its old position.</summary>
    /// <typeparam name="TValue">The property value type.</typeparam>
    /// <param name="map">The dictionary to refill.</param>
    /// <param name="view">Its verified dense view.</param>
    /// <param name="count">The decoded property count including duplicate keys.</param>
    /// <param name="prefix">The unchanged prefix with bounded backward links.</param>
    /// <param name="pairs">The staged suffix, or null for a shorter matching prefix.</param>
    /// <param name="policy">The measured version increments on clear and insertion.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RelinkJsonMap<TValue>(Dictionary<string, TValue> map, DictionaryView<string, TValue> view,
        int count, int prefix, KeyValuePair<string, TValue>[]? pairs, long policy)
    {
        int oldCount = view._count;
        var entries = view._entries;
        var heads = view._buckets;
        uint width = (uint)heads.Length;
        ulong multiplier = GetFastModMultiplier(width);
        var comparer = view._comparer;
        Array.Clear(heads);
        ref var first = ref GetNotNullArrayReference(entries);
        ref int start = ref GetNotNullArrayReference(heads);
        int i = 0;
        for (; i < prefix; i++)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            ref int head = ref Unsafe.Add(ref start, (nint)FastMod(entry.HashCode, width, multiplier));
            entry.Next = head - 1;
            head = i + 1;
        }

        int limit = Math.Min(entries.Length, count);
        for (; i < limit; i++)
        {
            var pair = pairs![i - prefix];
            ref var entry = ref Unsafe.Add(ref first, i);
            uint hash = i < oldCount && ReferenceEquals(entry.Key, pair.Key) ? entry.HashCode : GetStringMapHash(comparer, pair.Key);
            ref int head = ref Unsafe.Add(ref start, (nint)FastMod(hash, width, multiplier));
            if (!CanLinkStringKey(ref first, head - 1, i, hash, pair.Key, comparer))
                break;
            entry.HashCode = hash;
            entry.Next = head - 1;
            entry.Key = pair.Key;
            entry.Value = pair.Value;
            head = i + 1;
        }

        if (i < oldCount)
            Array.Clear(entries, i, oldCount - i);
        view._count = i;
        view._freeList = -1;
        view._version = unchecked(view._version + (int)(policy >> 32) + i * (int)policy);

        // A duplicate, long chain or resize resumes at the pending pair with ordinary indexer semantics.
        for (; i < count; i++)
        {
            var pair = pairs![i - prefix];
            map[pair.Key] = pair.Value;
        }
    }
}
#endif
