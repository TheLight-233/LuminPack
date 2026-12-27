using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Stages a raw-value record once and retains dense key storage when every decoded key matches in wire order.</summary>
    /// <typeparam name="TValue">The caller-certified raw unmanaged value contract.</typeparam>
    /// <typeparam name="TOptions">A supported constant framework string profile.</typeparam>
    /// <param name="reader">The original operation state after its validated dictionary count.</param>
    /// <param name="destination">The existing dictionary selected by the original reader.</param>
    /// <param name="count">The already validated positive pair count.</param>
    /// <returns>True after complete successful publication, including an ordinary staged rebuild on changed keys,
    /// or false before parsing an excluded destination.</returns>
    /// <remarks>This kernel retains the original pair rental and Clear/Add fallback. Stable keys additionally
    /// permit a value-only commit after a complete storage proof. A cold version-policy probe can allocate.
    /// No entry-value reference survives a decoder call.</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadStableStringKeys<TValue, TOptions>(ref LuminPackReader reader,
        Dictionary<string, TValue> destination, int count)
        where TValue : unmanaged where TOptions : struct, ILuminPackOptions
    {
#if NET8_0_OR_GREATER
        return Unsafe.SizeOf<IntPtr>() == 8 && !UsesLegacyHashTableFreeEntryEncoding && ConstantStringProfile<TOptions>() &&
            ReadStableStringKeys<TValue, TOptions>(ref reader, destination, count);
#else
        return false;
#endif
    }

    /// <summary>Stages and commits a certified constant-profile raw-value dictionary record.</summary>
    /// <typeparam name="TValue">The caller-certified raw framework scalar.</typeparam>
    /// <typeparam name="TOptions">The original constant compiled string profile.</typeparam>
    /// <param name="reader">The caller state, published only after complete successful cleanup.</param>
    /// <param name="destination">The original existing dictionary.</param>
    /// <param name="count">The positive previously validated pair count.</param>
    /// <returns>Whether the complete staged operation handled the selected destination.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadStableStringKeys<TValue, TOptions>(ref LuminPackReader reader,
        Dictionary<string, TValue> destination, int count)
        where TValue : unmanaged where TOptions : struct, ILuminPackOptions
    {
#if NET8_0_OR_GREATER
        if (count <= 0 || destination is null || destination.Count != count ||
            !ReferenceEquals(destination.Comparer, EqualityComparer<string>.Default) ||
            !DictionaryView<string, TValue>.Recognized)
            return false;

        var initialView = GetDictionaryView(destination);
        if (initialView._count != count || initialView._freeCount != 0 || initialView._entries is null ||
            initialView._entries.Length < count)
            return false;

        LuminPackReader probe = default;
        reader.CopyTo(ref probe);
        var items = ArrayPool<KeyValuePair<string, TValue>>.Shared.Rent(count);
        try
        {
            // Rent can report diagnostic events. Traverse the actual post-rental destination exactly once.
            var view = GetDictionaryView(destination);
            var entries = view._entries;
            bool stable = destination.Count == count && view._count == count && view._freeCount == 0 &&
                entries is not null && entries.Length >= count &&
                ReferenceEquals(destination.Comparer, EqualityComparer<string>.Default);
            int version = view._version;
            var previous = destination.GetEnumerator();
            for (int index = 0; index < count; index++)
            {
                string? candidate = previous.MoveNext() ? previous.Current.Key : null;
                string? key = candidate;
                probe.Read<TOptions>(ref key);
                // Identity is accepted only after the original complete profile decoder compared the whole key.
                stable &= candidate is not null && ReferenceEquals(key, candidate);
                TValue value = default;
                // The certified raw read overwrites the complete old scalar; default string lookup has no observers.
                probe.Read(ref value);
                items[index] = new KeyValuePair<string, TValue>(key!, value);
            }

            // The policy probe can allocate on its first use; finish it before the final mutation proof.
            long policy = stable ? StableStringKeyVersion<TValue>.Policy : 0;
            stable &= view._version == version && view._count == count && view._freeCount == 0 &&
                ReferenceEquals(view._entries, entries) &&
                ReferenceEquals(destination.Comparer, EqualityComparer<string>.Default);
            // Capacity-only rehashing can create a chain that the original Clear/Add would randomize.
            // Keep that existing collision fallback instead of retaining such a bucket chain.
            if (stable && count > 101 && !StableStringKeyChains<TValue>(entries!, count))
                stable = false;
            if (stable)
            {
                ref var first = ref GetNotNullArrayReference(entries!);
                for (int index = 0; index < count; index++)
                {
                    ref TValue target = ref Unsafe.Add(ref first, (nint)(uint)index).Value;
                    TValue staged = items[index].Value;
                    CopyBlockUnaligned(ref Unsafe.As<TValue, byte>(ref target),
                        ref Unsafe.As<TValue, byte>(ref staged), (uint)Unsafe.SizeOf<TValue>());
                }
                int clearDelta = (int)(policy >> 32), addDelta = (int)policy;
                view._freeList = -1;
                view._version = unchecked(version + clearDelta + count * addDelta);
            }
            else
            {
                destination.Clear();
                for (int index = 0; index < count; index++)
                    destination.Add(items[index].Key, items[index].Value);
            }
        }
        finally
        {
            ArrayPool<KeyValuePair<string, TValue>>.Shared.Return(items, clearArray: true);
        }
        probe.CopyTo(ref reader);
        return true;
#else
        return false;
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Stages only raw values after matching each checked key against a dense dictionary in wire order.</summary>
    /// <typeparam name="TValue">The direct unmanaged value with no domain-specific decoder.</typeparam>
    /// <typeparam name="TOptions">The operation's compiled binary profile.</typeparam>
    /// <param name="reader">The reader just after the validated collection header.</param>
    /// <param name="destination">The existing dictionary selected for reuse.</param>
    /// <param name="count">The positive number of entries to decode.</param>
    /// <returns>True on complete publication, or false with the original cursor and dictionary unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryReadOrderedDictionaryValues<TValue, TOptions>(ref LuminPackReader reader,
        Dictionary<string, TValue> destination, int count)
        where TValue : unmanaged where TOptions : struct, ILuminPackOptions
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || UsesLegacyHashTableFreeEntryEncoding ||
            (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) && typeof(TOptions) != typeof(LuminPackDefaultOptions) &&
             typeof(TOptions) != typeof(LuminPackFixedOptions<LuminPackUtf16LengthOptions>) &&
             typeof(TOptions) != typeof(LuminPackFixedOptions<LuminPackDefaultOptions>)) ||
            count <= 0 || count > 4096 || Unsafe.SizeOf<TValue>() > 16 ||
            destination is null || destination.GetType() != typeof(Dictionary<string, TValue>) ||
            !ReferenceEquals(destination.Comparer, EqualityComparer<string>.Default) ||
            !TryGetDenseDictionaryView(destination, out var view) || view._count != count || view._freeCount != 0 ||
            view._entries is not { } entries || entries.Length < count)
            return false;

        reader.EnsureReadable(0);
        int room = reader.Buffer.Length - reader.Position;
        if (room < count * (sizeof(int) + Unsafe.SizeOf<TValue>()))
            return false;

        long policy = StableStringKeyVersion<TValue>.Policy;
        int version = view._version;
        TValue[] values = LuminStaging<TValue>.Rent(count);
        try
        {
            ref byte cursor = ref reader.Cursor;
            ref var entry = ref GetNotNullArrayReference(entries);
            ref var firstValue = ref GetNotNullArrayReference(values);
            int remaining = room;
            int lastEnd = 0, chainBound = 0;
            int changed = count;
            int index = 0;
            do
            {
                int next = entry.Next;
                string key = entry.Key;
                if (key is null || unchecked((uint)(next + 1)) > (uint)index || remaining < sizeof(int))
                    return false;
                bool disjoint = next >= lastEnd;
                chainBound += disjoint ? 1 : 0;
                lastEnd = disjoint ? index : lastEnd;

                int header = LuminPackReader.Read<int>(ref cursor);
                int length = header >> 1;
                remaining -= sizeof(int) + Unsafe.SizeOf<TValue>();
                if (length != key.Length || length > remaining || (header & 1) == 0 || length == 0)
                    return false;
                ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                if (!MatchOrderedKey(ref payload, key))
                    return false;

                ref byte value = ref Unsafe.Add(ref payload, (nint)(uint)length);
                TValue decoded = LuminPackReader.Read<TValue>(ref value);
                if (changed == count && !SameScalarBits(ref entry.Value, ref decoded))
                    changed = index;
                Unsafe.Add(ref firstValue, (nint)(uint)index) = decoded;
                cursor = ref Unsafe.Add(ref value, Unsafe.SizeOf<TValue>());
                remaining -= length;
                entry = ref Unsafe.Add(ref entry, 1);
            } while (++index < count);

            if (view._version != version || view._count != count || view._freeCount != 0 ||
                !ReferenceEquals(view._entries, entries) || chainBound > 100 && !StableStringKeyChains(entries, count))
                return false;
            reader.Advance(room - remaining);
            for (int i = changed; i < count; i++)
                entries[i].Value = Unsafe.Add(ref firstValue, (nint)(uint)i);
            view._freeList = -1;
            view._version = unchecked(version + (int)(policy >> 32) + count * (int)policy);
            return true;
        }
        finally
        {
            LuminStaging<TValue>.Return(values, count);
        }
    }

    /// <summary>Checks the full bytes of a compact key, keeping longer comparisons outside the loop.</summary>
    /// <param name="source">The first byte in the checked key.</param>
    /// <param name="key">The prior key whose exact length was already matched.</param>
    /// <returns>Whether the incoming bytes represent the complete prior key.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchOrderedKey(ref byte source, string key)
    {
        if (System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated && (uint)(key.Length - 4) <= 12)
            return StringSerializer.MatchesShortLatin1(ref source, key, key.Length);
        return MatchOtherOrderedKey(ref source, key);
    }

    /// <summary>Checks all other compact key widths, including the scalar fallback.</summary>
    /// <param name="source">The first byte of the checked, nonempty key.</param>
    /// <param name="key">The equal-length string.</param>
    /// <returns>Whether every byte matches.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool MatchOtherOrderedKey(ref byte source, string key) => StringSerializer.MatchesLatin1(ref source, key);

    /// <summary>Checks common scalar widths bit-for-bit without invoking value equality.</summary>
    /// <typeparam name="T">The raw value type.</typeparam>
    /// <param name="left">The current stored value.</param>
    /// <param name="right">The checked input value.</param>
    /// <returns>Whether the old storage already represents every incoming bit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SameScalarBits<T>(ref T left, ref T right) where T : unmanaged => Unsafe.SizeOf<T>() switch
    {
        1 => Unsafe.As<T, byte>(ref left) == Unsafe.As<T, byte>(ref right),
        2 => Unsafe.As<T, ushort>(ref left) == Unsafe.As<T, ushort>(ref right),
        4 => Unsafe.As<T, uint>(ref left) == Unsafe.As<T, uint>(ref right),
        8 => Unsafe.As<T, ulong>(ref left) == Unsafe.As<T, ulong>(ref right),
        _ => false
    };

    /// <summary>Publishes an already decoded dictionary record when the same keys occupy the same dense slots.</summary>
    /// <typeparam name="TValue">The complete staged value type, including any managed references.</typeparam>
    /// <param name="destination">The current destination after all key and value callbacks have returned.</param>
    /// <param name="items">The exclusive lease of fully decoded pairs in input order.</param>
    /// <param name="count">The validated positive pair count.</param>
    /// <returns>True after publishing all values, or false before mutation to retain the original Clear/Add path.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryCommitStableStringKeys<TValue>(Dictionary<string, TValue> destination,
        KeyValuePair<string, TValue>[] items, int count)
    {
        if (destination is null || items is null || count <= 0 || count > items.Length ||
            UsesLegacyHashTableFreeEntryEncoding ||
            destination.GetType() != typeof(Dictionary<string, TValue>) ||
            !TryGetDenseDictionaryView(destination, out var view))
            return false;

        var comparer = destination.Comparer;
        if (!ReferenceEquals(comparer, EqualityComparer<string>.Default) && !ReferenceEquals(comparer, StringComparer.Ordinal))
            return false;

        // Finish the cold version probe before inspecting any live slots. A decoder may have resized,
        // cleared or repopulated the dictionary after the original key snapshot.
        long policy = StableStringKeyVersion<TValue>.Policy;
        var entries = view._entries;
        if (view._count != count || view._freeCount != 0 || entries is null || entries.Length < count)
            return false;

        // The reader may already have updated every object in place. Only reference identity
        // can prove that no assignment remains. Struct values always need their complete storage.
        bool changed = typeof(TValue).IsValueType;
        int lastEnd = 0, chainBound = 0;
        for (int index = 0; index < count; index++)
        {
            ref var entry = ref entries[index];
            // Clear and Add produce backward-only links. A reused hole can have a different bucket order.
            int next = entry.Next;
            if (entry.Key is null || !ReferenceEquals(entry.Key, items[index].Key) ||
                unchecked((uint)(next + 1)) > (uint)index)
                return false;

            // Links in any one chain span disjoint intervals (next, index]. In increasing end
            // order, accepting each disjoint interval maximizes their count across all buckets.
            // This bounds every chain without chasing links in the common case.
            if (next >= lastEnd)
            {
                lastEnd = index;
                chainBound++;
            }
            if (!typeof(TValue).IsValueType)
                changed |= !ReferenceEquals(entry.Value, items[index].Value);
        }
        if (chainBound > 100 && !StableStringKeyChains(entries, count))
            return false;

        if (changed)
        {
            for (int index = 0; index < count; index++)
                entries[index].Value = items[index].Value;
        }
        // An enumerator obtained before a successful refill must still be invalidated.
        view._freeList = -1;
        view._version = unchecked(view._version + (int)(policy >> 32) + count * (int)policy);
        return true;
    }
#endif

    /// <summary>Declines bucket chains that must revisit the original public Add collision policy.</summary>
    /// <typeparam name="TValue">The value stored beside each immutable key.</typeparam>
    /// <param name="entries">The validated dense entry array.</param>
    /// <param name="count">The validated occupied entry count.</param>
    /// <returns>Whether every chain stays within the existing bucket-rebuild collision bound.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool StableStringKeyChains<TValue>(DictionaryView<string, TValue>.Entry[] entries, int count)
    {
        for (int index = 0; index < count; index++)
        {
            int previous = entries[index].Next;
            int collisions = 0;
            while (previous != -1)
            {
                if ((uint)previous >= (uint)count || ++collisions > 100)
                    return false;
                previous = entries[previous].Next;
            }
        }
        return true;
    }

    /// <summary>Excludes profile property getters that can execute consumer code during the storage proof.</summary>
    /// <typeparam name="TOptions">The caller's original compiled string profile.</typeparam>
    /// <returns>Whether the profile is a known constant framework profile or its fixed wrapper.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool ConstantStringProfile<TOptions>() where TOptions : struct, ILuminPackOptions =>
        typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) || typeof(TOptions) == typeof(LuminPackUtf8LengthOptions) ||
        typeof(TOptions) == typeof(LuminPackUtf16TokenOptions) || typeof(TOptions) == typeof(LuminPackUtf8TokenOptions) ||
        typeof(TOptions) == typeof(LuminPackDefaultOptions) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf16LengthOptions>) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf8LengthOptions>) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf16TokenOptions>) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf8TokenOptions>) ||
        typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackDefaultOptions>);

    /// <summary>Observes the actual public Clear/Add version deltas once, without retaining the probe dictionary.</summary>
    /// <typeparam name="TValue">The closed value type in the probe dictionary.</typeparam>
    private static class StableStringKeyVersion<TValue>
    {
        /// <summary>The measured increments; no probe dictionary or user data is retained.</summary>
        internal static readonly long Policy = MeasureDictionaryVersion<string, TValue>(string.Empty, "x");
    }

    /// <summary>Measures the public version changes for the exact closed dictionary on this runtime.</summary>
    /// <typeparam name="TKey">A built-in key type with callback-free equality.</typeparam>
    /// <typeparam name="TValue">The destination value type.</typeparam>
    /// <param name="first">The first probe key.</param>
    /// <param name="second">A distinct second probe key.</param>
    /// <returns>The Clear delta in the high word and the Add delta in the low word.</returns>
    private static long MeasureDictionaryVersion<TKey, TValue>(TKey first, TKey second) where TKey : notnull
    {
        var dictionary = new Dictionary<TKey, TValue>(3);
        var view = new DictionaryView<TKey, TValue>(dictionary);
        dictionary.Add(first, default!);
        int before = view._version;
        dictionary.Add(second, default!);
        int addDelta = unchecked(view._version - before);
        before = view._version;
        dictionary.Clear();
        int clearDelta = unchecked(view._version - before);
        return ((long)clearDelta << 32) | (uint)addDelta;
    }
}
