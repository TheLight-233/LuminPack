#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Publishes staged values when rebuilding an integer dictionary would preserve every dense key and link.</summary>
    /// <typeparam name="TKey">The declared fixed-width integer key type.</typeparam>
    /// <typeparam name="TValue">The selected value type.</typeparam>
    /// <param name="destination">The existing dictionary after the complete input has been staged.</param>
    /// <param name="items">The private staged pairs in input order.</param>
    /// <param name="count">The number of initialized pairs.</param>
    /// <returns>True after publication, or false before any change for ordinary replay.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryCommitStableIntegerKeys<TKey, TValue>(Dictionary<TKey, TValue> destination,
        KeyValuePair<TKey, TValue>[] items, int count) where TKey : unmanaged
    {
        if (!IsFixedInteger<TKey>() || destination is null || items is null || count <= 0 || count > items.Length ||
            UsesLegacyHashTableFreeEntryEncoding || destination.GetType() != typeof(Dictionary<TKey, TValue>) ||
            !ReferenceEquals(destination.Comparer, EqualityComparer<TKey>.Default) ||
            !TryGetDenseDictionaryView(destination, out var view))
            return false;

        long policy = StableIntegerKeyVersion<TKey, TValue>.Policy;
        var entries = view._entries;
        if (view._count != count || view._freeCount != 0 || entries is null || entries.Length < count)
            return false;

        // An insertion into a reused hole can point forward. Clear and insertion in entry order cannot.
        // Check the entire run before assigning a value so a late mismatch still replays the original pairs.
        for (int i = 0; i < count; i++)
        {
            ref var entry = ref entries[i];
            if (!EqualityComparer<TKey>.Default.Equals(entry.Key, items[i].Key) ||
                unchecked((uint)(entry.Next + 1)) > (uint)i)
                return false;
        }
        for (int i = 0; i < count; i++)
            entries[i].Value = items[i].Value;
        view._freeList = -1;
        view._version = unchecked(view._version + (int)(policy >> 32) + count * (int)policy);
        return true;
    }

    /// <summary>Captures the public version changes once per verified integer dictionary type.</summary>
    /// <typeparam name="TKey">The exact built-in integer key.</typeparam>
    /// <typeparam name="TValue">The dictionary value.</typeparam>
    private static class StableIntegerKeyVersion<TKey, TValue> where TKey : unmanaged
    {
        /// <summary>The measured changes for Clear and Add.</summary>
        internal static readonly long Policy = Probe();

        /// <summary>Uses two distinct bit patterns for all signed and unsigned key widths.</summary>
        /// <returns>The packed changes without retaining any probe entries.</returns>
        private static long Probe()
        {
            TKey distinct = default;
            Unsafe.As<TKey, byte>(ref distinct) = 1;
            return MeasureDictionaryVersion<TKey, TValue>(default, distinct);
        }
    }
}
#endif
