#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    // One weak, shared entry for the whole process. The two hints affect admission only.
    private static WeakReference<StringMapIndex>? _lastStringIndex;
    private static uint _stringMapSample;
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
        if (weak is not null && weak.TryGetTarget(out var index) && index.Keys.Length == count &&
            index.Buckets.Length == view._buckets.Length && ReferenceEquals(index.Comparer, view._comparer))
        {
            input.EnsureReadable(0);
            ref var prior = ref GetNotNullArrayReference(index.Keys);
            do
            {
                string key = prior.Key;
                if (!input.TryPeekUtf16Payload(key.Length, out int bytes, out bool compact))
                    break;
                ref byte payload = ref Unsafe.Add(ref input.Cursor, sizeof(int));
                if (compact ? !StringSerializer.MatchesLatin1(ref payload, key) :
                    !MemoryMarshal.CreateReadOnlySpan(ref payload, bytes).SequenceEqual(MemoryMarshal.AsBytes(key.AsSpan())))
                    break;
                input.Advance(sizeof(int) + bytes);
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
        }

        // Buckets are still empty. Complete the remaining pairs and rebuild every link, including the matched prefix.
        do
        {
            entry.Key = input.ReadUtf16LengthString(null)!;
            entry.Value = ReadMapValue<TValue>(ref input);
            entry = ref Unsafe.Add(ref entry, 1);
        }
        while (++i < count);
        if (TryRebuildFreshDictionaryBuckets(view, count))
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

    /// <summary>Admits repeated key orders after successful linking. Hash hints never qualify a hit.</summary>
    /// <typeparam name="TValue">The decoded value type, which the index does not retain.</typeparam>
    /// <param name="view">The newly linked dictionary.</param>
    /// <param name="count">The validated entry count.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RememberStringMapIndex<TValue>(DictionaryView<string, TValue> view, int count)
    {
        if (view._comparer is null || view._buckets.Length > 8192)
            return;
        ref var first = ref GetNotNullArrayReference(view._entries);
        uint sample = unchecked((uint)count * 397 ^ first.HashCode ^ Unsafe.Add(ref first, count / 2).HashCode ^
            Unsafe.Add(ref first, count - 1).HashCode);
        if (Volatile.Read(ref _stringMapSample) != sample)
        {
            Volatile.Write(ref _stringMapSample, sample);
            return;
        }
        // A sample can coincide for changing maps. Check the complete order before allocating a snapshot.
        int chars = 0;
        uint sequence = (uint)count;
        for (int i = 0; i < count; ++i)
        {
            ref var entry = ref Unsafe.Add(ref first, i);
            sequence = unchecked(sequence * 31 + entry.HashCode);
            int length = entry.Key.Length;
            if (length > 64 || (chars += length) > 65536)
                return;
        }
        if (Volatile.Read(ref _stringMapOrder) != sequence)
        {
            Volatile.Write(ref _stringMapOrder, sequence);
            return;
        }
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
