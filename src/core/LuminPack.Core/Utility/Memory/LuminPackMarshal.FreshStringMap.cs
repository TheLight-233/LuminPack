#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    // One weak, shared entry for the whole process. The two hints affect admission only.
    private static WeakReference<StringMapIndex>? _lastStringIndex;
    private static ulong _stringMapSample;
    private static uint _stringMapOrder;

    /// <summary>Private copies of the ordered immutable keys, links and bucket heads, never a returned dictionary.</summary>
    private sealed class StringMapIndex
    {
        internal readonly IEqualityComparer<string> Comparer;
        internal readonly (string Key, uint Hash, int Next)[] Keys;
        internal readonly int[] Buckets;

        /// <summary>Allocates independent storage for an already linked dictionary.</summary>
        /// <param name="comparer">The runtime comparer that produced the stored hashes.</param>
        /// <param name="count">The number of keys.</param>
        /// <param name="buckets">The original bucket heads.</param>
        internal StringMapIndex(IEqualityComparer<string> comparer, int count, int[] buckets)
        {
            Comparer = comparer;
            Keys = new (string, uint, int)[count];
            Buckets = (int[])buckets.Clone();
        }
    }

    /// <summary>Decodes a fresh string-key dictionary, checking each key before reusing immutable index data.</summary>
    /// <typeparam name="TValue">The certified string or raw scalar value.</typeparam>
    /// <typeparam name="TOptions">The binary profile.</typeparam>
    /// <param name="reader">The input positioned after the validated count.</param>
    /// <param name="count">The number of pairs to decode.</param>
    /// <returns>The new dictionary, or null without consuming an unsupported record.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Dictionary<string, TValue>? ReadFreshStringMap<TValue, TOptions>(ref LuminPackReader reader, int count)
        where TOptions : struct, ILuminPackOptions
    {
        if ((typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) && typeof(TOptions) != typeof(LuminPackDefaultOptions)) ||
            count is < 8 or > 4096 ||
            (typeof(TValue) != typeof(string) && (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() || Unsafe.SizeOf<TValue>() > 16)) ||
            !CanPopulateDictionaryEntries<string, TValue>() || UsesLegacyHashTableFreeEntryEncoding)
            return null;
        return ReadFreshStringMapCore<TValue>(ref reader, count);
    }

    /// <summary>Reads an ordinary object dictionary with per-entry publication and verified string keys.</summary>
    /// <typeparam name="TValue">The object value type.</typeparam>
    /// <typeparam name="TReader">The generated value reader.</typeparam>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="reader">The checked input after the dictionary count.</param>
    /// <param name="count">The validated entry count.</param>
    /// <param name="value">The empty destination, published before reading the first entry.</param>
    /// <returns>True after decoding the dictionary, or false before consuming any input.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadFreshPayloadMap<TValue, TReader, TOptions>(scoped ref LuminPackReader reader, int count,
        scoped ref Dictionary<string, TValue> value)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        if ((typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) && typeof(TOptions) != typeof(LuminPackDefaultOptions)) ||
            count is < 8 or > 4096 || value is not null ||
            !CanPopulateDictionaryEntries<string, TValue>() || UsesLegacyHashTableFreeEntryEncoding)
            return false;
        ReadFreshPayloadMapCore<TValue, TReader, TOptions>(ref reader, count, ref value!);
        return true;
    }

    /// <summary>Links a verified prefix in insertion order, publishing each pair only after its value succeeds.</summary>
    /// <typeparam name="TValue">The generated payload type.</typeparam>
    /// <typeparam name="TReader">The payload's reader strategy.</typeparam>
    /// <typeparam name="TOptions">The compiled input profile.</typeparam>
    /// <param name="reader">The live input at the first key.</param>
    /// <param name="count">The validated entry count.</param>
    /// <param name="value">The caller's destination.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadFreshPayloadMapCore<TValue, TReader, TOptions>(scoped ref LuminPackReader reader, int count,
        scoped ref Dictionary<string, TValue> value)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        var result = value = new Dictionary<string, TValue>(count);
        var view = GetDictionaryView<string, TValue>(result!);
        bool direct = true;
        int i = ReadPayloadMapPrefix<TValue, TReader, TOptions>(ref reader, count, ref value, result, view, 0, ref direct);
        if (i == count)
            return;
        ReadPayloadMapTail<TValue, TReader, TOptions>(ref reader, count, i, ref value, result, direct);
    }

    /// <summary>Consumes matching keys from the private index while the destination retains the verified prefix.</summary>
    /// <typeparam name="TValue">The generated payload type.</typeparam>
    /// <typeparam name="TReader">The payload's reader strategy.</typeparam>
    /// <typeparam name="TOptions">The compiled input profile.</typeparam>
    /// <param name="reader">The live input at the first key.</param>
    /// <param name="count">The validated entry count.</param>
    /// <param name="value">The live destination reference.</param>
    /// <param name="result">The original empty destination.</param>
    /// <param name="view">The verified view of the original dictionary.</param>
    /// <param name="initialVersion">The version before the first insertion.</param>
    /// <param name="direct">Cleared if callbacks invalidate the insertion proof.</param>
    /// <returns>The number of key and value pairs consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadPayloadMapPrefix<TValue, TReader, TOptions>(scoped ref LuminPackReader reader, int count,
        scoped ref Dictionary<string, TValue> value, Dictionary<string, TValue> result, DictionaryView<string, TValue?> view,
        int initialVersion, ref bool direct)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        var weak = Volatile.Read(ref _lastStringIndex);
        int i = 0;
        if (weak is not null && weak.TryGetTarget(out var index) && index.Keys.Length == count &&
            index.Buckets.Length == view._buckets.Length && ReferenceEquals(index.Comparer, view._comparer))
        {
            reader.EnsureReadable(0);
            var entries = view._entries;
            int[] heads = view._buckets;
            ulong multiplier = view._fastModMultiplier;
            ref int version = ref view._version;
            ref int used = ref view._count;
            ref int free = ref view._freeCount;
            do
            {
                ref var prior = ref index.Keys[i];
                string key = prior.Key;
                if (!reader.TryConsumeStringKey(key))
                    break;
                TValue item = default!;
                default(TReader).Read<TOptions>(ref reader, ref item);
                // Constructors and callbacks see the dictionary. A resize, removal, clear or replacement
                // discards the prefix proof. Insert this pair normally without replaying its value.
                if (!ReferenceEquals(value, result) || version != unchecked(initialVersion + i) || used != i || free != 0 ||
                    !ReferenceEquals(entries, view._entries) || !ReferenceEquals(heads, view._buckets) ||
                    !ReferenceEquals(index.Comparer, view._comparer))
                {
                    value.Add(key, item);
                    direct = false;
                    ++i;
                    break;
                }
                ref var entry = ref entries[i];
                entry.Key = key;
                entry.Value = item;
                entry.HashCode = prior.Hash;
                entry.Next = prior.Next;
                heads[FastMod(prior.Hash, (uint)heads.Length, multiplier)] = i + 1;
                used = i + 1;
                version = unchecked(initialVersion + used);
            }
            while (++i < count);
        }
        return i;
    }

    /// <summary>Links new keys in order while the original dictionary remains dense and unchanged.</summary>
    /// <typeparam name="TValue">The generated payload type.</typeparam>
    /// <typeparam name="TReader">The payload's reader strategy.</typeparam>
    /// <typeparam name="TOptions">The compiled input profile.</typeparam>
    /// <param name="reader">The live input at the first unconsumed key.</param>
    /// <param name="count">The total entry count.</param>
    /// <param name="i">The length of the consumed prefix.</param>
    /// <param name="value">The caller's possibly replaced dictionary.</param>
    /// <param name="result">The initially allocated dictionary.</param>
    /// <param name="direct">Whether callbacks left the matched prefix and its storage intact.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadPayloadMapTail<TValue, TReader, TOptions>(scoped ref LuminPackReader reader, int count, int i,
        scoped ref Dictionary<string, TValue> value, Dictionary<string, TValue> result, bool direct)
        where TReader : struct, ILuminPackReader<TValue>
        where TOptions : struct, ILuminPackOptions
    {
        var view = GetDictionaryView<string, TValue>(result!);
        var entries = view._entries;
        var heads = view._buckets;
        var comparer = view._comparer;
        ulong multiplier = view._fastModMultiplier;
        direct = direct && entries is not null && entries.Length >= count && heads is { Length: > 0 } && comparer is not null;
        do
        {
            string key = reader.ReadUtf16LengthString(null)!;
            // This is the framework comparer of the default dictionary we just allocated.
            uint hash = direct && key is not null ? GetStringMapHash(comparer!, key) : 0;
            TValue item = default!;
            default(TReader).Read<TOptions>(ref reader, ref item);
            if (direct && key is not null && ReferenceEquals(result, value) && view._count == i && view._version == i &&
                view._freeCount == 0 && ReferenceEquals(view._entries, entries) && ReferenceEquals(view._buckets, heads) &&
                ReferenceEquals(view._comparer, comparer))
            {
                ref int head = ref heads![FastMod(hash, (uint)heads.Length, multiplier)];
                if (!CanLinkStringKey(ref GetNotNullArrayReference(entries!), head - 1, i, hash, key, comparer!))
                    goto insert;
                ref var entry = ref entries![i];
                entry.Key = key;
                entry.Value = item;
                entry.HashCode = hash;
                entry.Next = head - 1;
                head = i + 1;
                view._count = view._version = i + 1;
                continue;
            }

        insert:
            // Let Add own null keys, duplicates and collision randomization. A changed
            // destination or a rehash rules out direct linking for the rest of this read.
            direct = false;
            value.Add(key!, item);
        }
        while (++i < count);
        if (direct)
            RememberStringMapIndex(view, count, published: true);
    }

    /// <summary>Reads values in order and links a complete unpublished table before committing the input.</summary>
    /// <typeparam name="TValue">The value type verified at entry.</typeparam>
    /// <param name="reader">The checked reader at the first key.</param>
    /// <param name="count">The validated pair count.</param>
    /// <returns>A newly allocated dictionary with independent entry and bucket arrays.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Dictionary<string, TValue> ReadFreshStringMapCore<TValue>(ref LuminPackReader reader, int count)
    {
        var result = new Dictionary<string, TValue>(count);
        var view = GetDictionaryView<string, TValue>(result!);
        ref var first = ref GetNotNullArrayReference(view._entries);
        ref var entry = ref first;
        var input = reader;
        var weak = Volatile.Read(ref _lastStringIndex);
        int i = 0;
        int matched = 0;
        if (weak is not null && weak.TryGetTarget(out var index) && index.Keys.Length == count &&
            index.Buckets.Length == view._buckets.Length && ReferenceEquals(index.Comparer, view._comparer))
        {
            input.EnsureReadable(0);
            ref var prior = ref GetNotNullArrayReference(index.Keys);
            do
            {
                string key = prior.Key;
                if (!input.TryConsumeStringKey(key))
                    break;
                entry.Key = key;
                entry.Value = ReadMapValue<TValue>(ref input);
                entry.HashCode = prior.Hash;
                entry.Next = prior.Next;
                entry = ref Unsafe.Add(ref entry, 1);
                prior = ref Unsafe.Add(ref prior, 1);
            }
            while (++i < count);
            if (i == count)
            {
                index.Buckets.AsSpan().CopyTo(view._buckets);
                view._count = view._version = count;
                input.CopyTo(ref reader);
                return result;
            }
            matched = i;
            i = ReadChangedStringKeys(ref input, ref first, index, i, count);
            entry = ref Unsafe.Add(ref first, i);
        }

        int hashed = i;
        while (i < count)
        {
            entry.Key = input.ReadUtf16LengthString(null)!;
            entry.Value = ReadMapValue<TValue>(ref input);
            entry = ref Unsafe.Add(ref entry, 1);
            ++i;
        }
        if (LinkFreshStringMap(view, count, matched, hashed))
            RememberStringMapIndex(view, count);
        else
        {
            // Decode errors take precedence over null, duplicate and excessive-collision insertion failures.
            result = new Dictionary<string, TValue>(count);
            for (i = 0; i < count; ++i)
            {
                ref var item = ref Unsafe.Add(ref first, (nint)(uint)i);
                result.Add(item.Key, item.Value!);
            }
        }
        input.CopyTo(ref reader);
        return result;
    }

    /// <summary>Checks the rest of a near match until four consecutive misses make further comparisons unlikely to help.</summary>
    /// <typeparam name="TValue">The independent scalar or string value.</typeparam>
    /// <param name="input">The private reader at the first key that differed.</param>
    /// <param name="first">The start of the new dictionary's entry array.</param>
    /// <param name="index">An index with the same count, comparer and capacity.</param>
    /// <param name="matched">The number of identical keys preceding this run.</param>
    /// <param name="count">The validated entry count.</param>
    /// <returns>The number of entries decoded so far, including the matching prefix.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadChangedStringKeys<TValue>(scoped ref LuminPackReader input,
        ref DictionaryView<string, TValue>.Entry first, StringMapIndex index, int matched, int count)
    {
        int i = matched;
        ref var entry = ref Unsafe.Add(ref first, i);
        ref var prior = ref Unsafe.Add(ref GetNotNullArrayReference(index.Keys), i);
        int skipped = 0;
        do
        {
            // A matching key can retain its hash. A changed predecessor invalidates the old chain.
            if (i != matched && input.TryConsumeStringKey(prior.Key))
            {
                entry.Key = prior.Key;
                entry.HashCode = prior.Hash;
                skipped = 0;
            }
            else
            {
                if (++skipped == 4)
                    break;
                entry.Key = input.ReadUtf16LengthString(null)!;
                if (entry.Key is not null)
                    entry.HashCode = GetStringMapHash(index.Comparer, entry.Key);
            }
            entry.Value = ReadMapValue<TValue>(ref input);
            prior = ref Unsafe.Add(ref prior, 1);
            entry = ref Unsafe.Add(ref entry, 1);
        }
        while (++i < count);
        return i;
    }

    /// <summary>Reads an independent string or fixed-width scalar from a validated profile.</summary>
    /// <typeparam name="TValue">The string or raw scalar type checked by the caller.</typeparam>
    /// <param name="input">The cursor after the key.</param>
    /// <returns>The newly decoded value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TValue ReadMapValue<TValue>(scoped ref LuminPackReader input)
    {
        if (typeof(TValue) == typeof(string))
        {
            string? text = input.ReadUtf16LengthString(null);
            return Unsafe.As<string?, TValue>(ref text);
        }
        ref byte source = ref input.Cursor;
        input.Advance(Unsafe.SizeOf<TValue>());
        return LuminPackReader.Read<TValue>(ref source);
    }

    /// <summary>Uses two independent samples to decide whether to examine the complete key order.</summary>
    /// <param name="count">The validated key count.</param>
    /// <param name="first">The first hash.</param>
    /// <param name="quarter">The hash one quarter into the sequence.</param>
    /// <param name="middle">The first hash in the second half.</param>
    /// <param name="last">The last hash.</param>
    /// <param name="requireBoth">Whether to require a match in both halves.</param>
    /// <returns>Whether to check the key order and storage budget.</returns>
    private static bool ObserveStringKeySample(int count, uint first, uint quarter, uint middle, uint last, bool requireBoth)
    {
        uint front = unchecked(((uint)count * 397 ^ first) * 31 + quarter);
        uint back = unchecked(((uint)count * 397 ^ middle) * 31 + last);
        ulong sample = ((ulong)front << 32) | back;
        ulong previous = Volatile.Read(ref _stringMapSample);
        if (previous == sample)
            return true;
        Volatile.Write(ref _stringMapSample, sample);
        return !requireBoth && ((uint)(previous >> 32) == front || unchecked((uint)previous) == back);
    }

    /// <summary>A repeated order can replace a compatible live index. A sample alone never proves a hit.</summary>
    /// <param name="sequence">The complete order signature.</param>
    /// <param name="count">The number of checked keys.</param>
    /// <param name="capacity">The number of bucket heads.</param>
    /// <param name="comparer">The internal framework string comparer.</param>
    /// <param name="requireRepeat">Whether a new index always requires a repeated order.</param>
    /// <returns>Whether to build a private index from the checked keys.</returns>
    private static bool ObserveStringKeyOrder(uint sequence, int count, int capacity, IEqualityComparer<string> comparer, bool requireRepeat)
    {
        if (Volatile.Read(ref _stringMapOrder) == sequence)
            return true;
        Volatile.Write(ref _stringMapOrder, sequence);
        var existing = Volatile.Read(ref _lastStringIndex);
        return !requireRepeat && (existing is null || !existing.TryGetTarget(out var live) ||
            live.Keys.Length != count || live.Buckets.Length != capacity || !ReferenceEquals(live.Comparer, comparer));
    }

    /// <summary>Admits repeated key orders after successful linking. Hash hints never qualify a hit.</summary>
    /// <typeparam name="TValue">The decoded value type, which the index does not retain.</typeparam>
    /// <param name="view">The newly linked dictionary.</param>
    /// <param name="count">The validated entry count.</param>
    /// <param name="published">Whether the entries are already visible to the caller.</param>
    /// <param name="allowPartialSample">Whether a shared half can admit an initial index after a full private rebuild.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RememberStringMapIndex<TValue>(DictionaryView<string, TValue> view, int count, bool published = false,
        bool allowPartialSample = false)
    {
        if (view._comparer is null || view._buckets is not { Length: > 0 and <= 8192 } ||
            view._entries is not { } entries || entries.Length < count)
            return;
        ref var first = ref GetNotNullArrayReference(entries);
        bool requireRepeat = published && !allowPartialSample;
        // Independent samples let one half change without discarding matches in the other half.
        if (!ObserveStringKeySample(count, first.HashCode, Unsafe.Add(ref first, count / 4).HashCode,
            Unsafe.Add(ref first, count / 2).HashCode, Unsafe.Add(ref first, count - 1).HashCode, requireRepeat))
            return;
        // A repeated order can replace a compatible live index. A recurring sample can
        // seed an empty or incompatible weak slot from a fully checked private dictionary.
        int chars = 0;
        uint sequence = (uint)count;
        for (int i = 0; i < count; ++i)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            sequence = unchecked(sequence * 31 + entry.HashCode);
            int length = entry.Key?.Length ?? int.MaxValue;
            if (length > 64 || (chars += length) > 65536)
                return;
        }
        if (!ObserveStringKeyOrder(sequence, count, view._buckets.Length, view._comparer, requireRepeat))
            return;
        if (published)
        {
            // Never trust links from a caller-visible dictionary. Rebuild a private key-only table
            // on admission, validating uniqueness and allowing the runtime's collision fallback.
            if (!CanPopulateDictionaryEntries<string, byte>())
                return;
            // A rented builder can have spare capacity. Preserve its bucket width when deriving links.
            var copy = new Dictionary<string, byte>(view._buckets.Length);
            for (int i = 0; i < count; ++i)
            {
                var key = Unsafe.Add(ref first, i).Key;
                if (key is null || !copy.TryAdd(key, 0))
                    return;
            }
            var safe = GetDictionaryView<string, byte>(copy);
            if (safe._buckets.Length == view._buckets.Length && ReferenceEquals(view._comparer, safe._comparer))
                PublishStringMapIndex(safe, count);
            return;
        }
        PublishStringMapIndex(view, count);
    }

    /// <summary>Copies keys and links only from a private, completely populated dictionary.</summary>
    /// <typeparam name="TValue">The discarded value type.</typeparam>
    /// <param name="view">The verified dictionary layout.</param>
    /// <param name="count">The number of live pairs.</param>
    private static void PublishStringMapIndex<TValue>(DictionaryView<string, TValue> view, int count)
    {
        ref var first = ref GetNotNullArrayReference(view._entries);
        var candidate = new StringMapIndex(view._comparer, count, view._buckets);
        for (int i = 0; i < count; ++i)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            candidate.Keys[i] = (entry.Key, entry.HashCode, entry.Next);
        }
        Volatile.Write(ref _lastStringIndex, new WeakReference<StringMapIndex>(candidate));
    }
}
#endif
