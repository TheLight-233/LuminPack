#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Links checked pairs in a prepared default dictionary without delaying insertion failures.</summary>
    /// <typeparam name="TValue">The certified string or raw scalar value.</typeparam>
    /// <typeparam name="TOptions">The binary input profile.</typeparam>
    /// <param name="reader">The input after the validated collection header.</param>
    /// <param name="count">The number of pairs to read.</param>
    /// <param name="builder">The exclusive, empty dictionary reserved for those pairs.</param>
    /// <returns>True after decoding all pairs, or false without any input or builder changes.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryReadPreparedStringMap<TValue, TOptions>(scoped ref LuminPackReader reader, int count,
        Dictionary<string, TValue> builder) where TOptions : struct, ILuminPackOptions
    {
        if ((typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) && typeof(TOptions) != typeof(LuminPackDefaultOptions)) ||
            count < 8 || (typeof(TValue) != typeof(string) &&
                (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() || Unsafe.SizeOf<TValue>() > 16)) ||
            !CanPopulateDictionaryEntries<string, TValue>() || UsesLegacyHashTableFreeEntryEncoding ||
            builder is null || builder.GetType() != typeof(Dictionary<string, TValue>) ||
            !ReferenceEquals(builder.Comparer, EqualityComparer<string>.Default))
            return false;

        var view = GetDictionaryView<string, TValue>(builder!);
        var heads = view._buckets;
        var entries = view._entries;
        var comparer = view._comparer;
        if (view._count != 0 || view._freeCount != 0 || heads is null || heads.Length < count ||
            entries is null || entries.Length < count || comparer is null)
            return false;

        ref var first = ref GetNotNullArrayReference(entries);
        ulong multiplier = view._fastModMultiplier;
        int version = view._version;
        int i = 0;
        // The index owns its keys and links. Commit only the checked prefix so a later
        // malformed value leaves a valid builder that the caller can clear.
        if (count <= 4096 && Volatile.Read(ref _lastStringIndex) is { } weak &&
            weak.TryGetTarget(out var index) && index.Keys.Length == count &&
            index.Buckets.Length == heads.Length && ReferenceEquals(index.Comparer, comparer))
        {
            i = ReadPreparedPrefix<TValue>(ref reader, view, index);
            if (i == count)
                return true;
        }

        // A changed key invalidates all later links, including those for keys that still match.
        do
        {
            string key = reader.ReadUtf16LengthString(null)!;
            uint hash = key is null ? 0 : GetStringMapHash(comparer, key);
            TValue item = ReadMapValue<TValue>(ref reader);
            ref int head = ref heads[FastMod(hash, (uint)heads.Length, multiplier)];
            if (key is null || head != 0 && !CanLinkStringKey(ref first, head - 1, i, hash, key, comparer))
            {
                FinishPreparedStringMap(ref reader, builder, count - i, key, item);
                return true;
            }

            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)i);
            entry.Key = key;
            entry.Value = item;
            entry.HashCode = hash;
            entry.Next = head - 1;
            head = ++i;
            view._count = i;
            view._version = unchecked(version + i);
        }
        while (i < count);
        if (count <= 4096)
            RememberStringMapIndex(view, count, published: true);
        return true;
    }

    /// <summary>Commits exact key matches with independently decoded values in insertion order.</summary>
    /// <typeparam name="TValue">The certified string or raw scalar value.</typeparam>
    /// <param name="reader">The checked input positioned at the first key.</param>
    /// <param name="view">The verified empty builder.</param>
    /// <param name="index">The matching private key and link arrays.</param>
    /// <returns>The number of fully checked pairs preceding the first different key.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadPreparedPrefix<TValue>(scoped ref LuminPackReader reader, DictionaryView<string, TValue?> view,
        StringMapIndex index)
    {
        ref var first = ref GetNotNullArrayReference(view._entries);
        var heads = view._buckets;
        int version = view._version;
        ulong multiplier = view._fastModMultiplier;
        int count = index.Keys.Length;
        int i = 0;
        do
        {
            ref var prior = ref index.Keys[i];
            if (!reader.TryConsumeStringKey(prior.Key))
                break;
            TValue item = ReadMapValue<TValue>(ref reader);
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)i);
            entry.Key = prior.Key;
            entry.Value = item;
            entry.HashCode = prior.Hash;
            entry.Next = prior.Next;
            heads[FastMod(prior.Hash, (uint)heads.Length, multiplier)] = ++i;
            view._count = i;
            view._version = unchecked(version + i);
        }
        while (i < count);
        return i;
    }

    /// <summary>Lets framework insertion handle null keys, duplicates and collision randomization.</summary>
    /// <typeparam name="TValue">The certified string or raw scalar value.</typeparam>
    /// <param name="reader">The checked input immediately following the current pair.</param>
    /// <param name="builder">The destination with all previous pairs committed.</param>
    /// <param name="remaining">The number of pairs including the one already decoded.</param>
    /// <param name="key">The first key to insert normally.</param>
    /// <param name="item">The corresponding value.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FinishPreparedStringMap<TValue>(scoped ref LuminPackReader reader, Dictionary<string, TValue> builder,
        int remaining, string? key, TValue item)
    {
        builder.Add(key!, item);
        while (--remaining > 0)
            builder.Add(reader.ReadUtf16LengthString(null)!, ReadMapValue<TValue>(ref reader));
    }
}
#endif
