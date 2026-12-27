using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
#if NET8_0_OR_GREATER
    /// <summary>Refills an exact dense default-comparer set from a validated count, keeping equal strings.</summary>
    /// <typeparam name="TOptions">The compiled binary string profile.</typeparam>
    /// <param name="reader">The checked reader immediately after the count.</param>
    /// <param name="set">The original destination, or null.</param>
    /// <param name="count">The validated item count.</param>
    /// <returns>True after consuming the payload, or false before consuming any item.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryRefillStringSet<TOptions>(scoped ref LuminPackReader reader, HashSet<string?>? set, int count)
        where TOptions : struct, ILuminPackOptions
    {
        if (set is null || count < 3 || set.Count != count ||
            !CanReadStringEntries<TOptions>() || !CanRetainStringSet(set, out var view))
            return false;

        ref var first = ref GetNotNullArrayReference(view._entries);
        bool complete = false;
        try
        {
            int index = 0;
            do
            {
                ref var slot = ref Unsafe.Add(ref first, (nint)(uint)index).Value;
                string? decoded = reader.Read<TOptions>(slot);
                index++;
                if (ReferenceEquals(decoded, slot))
                    continue;
                slot = decoded;
                int start = ReadChangedSetItems<TOptions>(ref reader, view, count, index);
                Array.Clear(view._buckets);
                ReadAndLinkStringSet<TOptions>(ref reader, view, count, index - 1, start);
                complete = true;
                return true;
            } while (index < count);
            view._version = unchecked(view._version + count);
            complete = true;
            return true;
        }
        finally
        {
            // A normal binary refill clears before the checked element loop and publishes only after it.
            if (!complete)
                set.Clear();
        }
    }

    /// <summary>Reads a JSON string array into a prepared set or over an existing dense prefix.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The checked reader after the opening bracket.</param>
    /// <param name="set">The original implementation, or null.</param>
    /// <param name="reuse">Whether the destination contract refills the original set.</param>
    /// <returns>The completed result, or null when the ordinary loop must read the whole array.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static HashSet<string?>? TryReadJsonStringSet<TOptions>(scoped ref LuminPackJsonReader reader, HashSet<string?>? set, bool reuse)
        where TOptions : struct, ILuminPackOptions
    {
        if (set is null || set.Count > 4096 || !LuminPackJsonReader.CanStageCollection<TOptions>() ||
            !CanRetainStringSet(set, out var view))
            return null;

        int count = view._count;
        if (count < 3)
        {
            if (reuse && count == 0 && Unsafe.SizeOf<IntPtr>() == 8 && !UsesLegacyHashTableFreeEntryEncoding &&
                view._buckets.Length is >= 8 and <= 8192 && default(TOptions).JsonByteCount(1) == sizeof(char))
                return ReadNewJsonStringSet<TOptions>(ref reader, set, view);
            return null;
        }

        ref var first = ref GetNotNullArrayReference(view._entries);
        HashSet<string?>? target = null;
        int matched = 0;
        try
        {
            while (matched < count)
            {
                string? prior = Unsafe.Add(ref first, matched).Value;
                if (!ReadJsonSetString<TOptions>(ref reader, prior, out var item))
                    return target = PublishStringSetPrefix(set, view, matched, count, reuse);
                if (ReferenceEquals(prior, item))
                {
                    matched++;
                    continue;
                }

                if (!UsesLegacyHashTableFreeEntryEncoding && view._comparer is not null)
                {
                    target = reuse ? set : new HashSet<string?>(count);
                    if (reuse || (CanRetainStringSet(target, out var destination) && destination._entries.Length >= count &&
                        ReferenceEquals(destination._comparer, view._comparer)))
                    {
                        ReadChangedJsonSet<TOptions>(ref reader, target, view, matched, count, item, reuse);
                        return target;
                    }
                }
                target = PublishStringSetPrefix(set, view, matched, count, reuse);
                target.Add(item);
                break;
            }
            target ??= PublishStringSetPrefix(set, view, matched, count, reuse);
            ReadJsonSetTail<TOptions>(ref reader, target);
            return target;
        }
        finally
        {
            if (target is null && reuse)
                PublishStringSetPrefix(set, view, matched, count, true);
        }
    }

    /// <summary>Checks the exact set, default equality, layout and dense slot bounds before any decoding.</summary>
    /// <param name="set">A previously populated or presized set.</param>
    /// <param name="view">The checked modern entry view.</param>
    /// <returns>Whether every slot through Count is live and safe to read.</returns>
    private static bool CanRetainStringSet(HashSet<string?> set, out HashSetView<string?> view) =>
        TryGetHashSetTraversal(set, out view) && view._freeCount == 0 && view._buckets is { Length: > 0 } &&
        ReferenceEquals(set.Comparer, EqualityComparer<string?>.Default);

    /// <summary>Publishes the matched prefix with the same ownership as the ordinary JSON reader.</summary>
    /// <param name="set">The exact dense set.</param>
    /// <param name="view">Its verified entry view.</param>
    /// <param name="matched">The number of decoded elements identical to the old prefix.</param>
    /// <param name="count">The original element count.</param>
    /// <param name="reuse">Whether the original instance must receive the new items.</param>
    /// <returns>The set to receive any additional items.</returns>
    private static HashSet<string?> PublishStringSetPrefix(HashSet<string?> set, HashSetView<string?> view, int matched, int count, bool reuse)
    {
        if (!reuse)
        {
            // JSON set interfaces always publish an independent implementation.
            if (matched == count)
                return new HashSet<string?>(set);
            var copy = new HashSet<string?>(count);
            ref var first = ref GetNotNullArrayReference(view._entries);
            for (int i = 0; i < matched; i++)
                copy.Add(Unsafe.Add(ref first, (nint)(uint)i).Value);
            return copy;
        }
        if (matched == count)
            view._version = unchecked(view._version + matched);
        else if (matched == 0)
            set.Clear();
        else
        {
            Array.Clear(view._buckets);
            Array.Clear(view._entries, matched, count - matched);
            RebuildHashSetBuckets(view, matched);
        }
        return set;
    }
#endif

    /// <summary>Encodes a string set in enumeration order, using one cursor update for each proven output window.</summary>
    /// <typeparam name="TOptions">A built-in UTF-16 length profile selected by the caller.</typeparam>
    /// <param name="writer">The output state before the header.</param>
    /// <param name="set">The set being written.</param>
    /// <returns>Whether the built-in profile's exact framework set was written.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWriteStringSet<TOptions>(ref LuminPackWriter writer, HashSet<string?> set)
        where TOptions : struct, ILuminPackOptions
    {
        if (set.GetType() != typeof(HashSet<string>) || !writer.UsesUtf16LengthRecords<TOptions>())
            return false;
        int count = set.Count;
        if (Unsafe.SizeOf<IntPtr>() != 8 || count < 2 || !TryWriteDenseStringSet<TOptions>(ref writer, set, count))
            WriteEnumeratedStringSet<TOptions>(ref writer, set);
        return true;
    }

    /// <summary>Encodes dense entries without loading hash codes or following the free list.</summary>
    /// <typeparam name="TOptions">The built-in UTF-16 length profile.</typeparam>
    /// <param name="writer">The output state before the header.</param>
    /// <param name="set">The exact framework set.</param>
    /// <param name="count">The captured element count used to validate the entry range.</param>
    /// <returns>Whether the dense layout and entry range were proved and written.</returns>
    [MethodImpl(global::LuminPack.Utility.LuminPackJit.Optimized)]
    private static bool TryWriteDenseStringSet<TOptions>(ref LuminPackWriter writer, HashSet<string?> set, int count)
        where TOptions : struct, ILuminPackOptions
    {
        if ((LuminCollectionLayouts.HashSetLayout.Count | LuminCollectionLayouts.HashSetLayout.FreeCount | LuminCollectionLayouts.HashSetLayout.Version) < 0 ||
            !HashSetView<string?>.Recognized)
            return false;
        var view = new HashSetView<string?>(set);
        var entries = view._entries;
        if (view._count != count || view._freeCount != 0 || entries is null || count > entries.Length)
            return false;

        int version = view._version;
        int header = writer.BeginCollection();
        ref var first = ref GetNotNullArrayReference(entries);
        int index = 0;
        do
        {
            int room = writer.RecordRoom();
            int written = 0;
            ref byte start = ref writer.CurrentReference;
#if NET8_0_OR_GREATER
            // Both records fit in forty bytes when compact. A failed pair leaves the window untouched.
            if (System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated)
            {
                while (index < count - 1 && room - written >= 40)
                {
                    string? left = Unsafe.Add(ref first, (nint)(uint)index).Value;
                    string? right = Unsafe.Add(ref first, (nint)(uint)(index + 1)).Value;
                    ref byte cursor = ref Unsafe.Add(ref start, (nint)(uint)written);
                    int pair;
                    if (left is { Length: >= 8 and <= 16 } && right is { Length: >= 8 and <= 16 })
                        pair = LuminPackWriter.TryWriteShortLatin1Pair(ref cursor, left, right);
                    else if (left is { Length: >= 4 and <= 7 } && right is { Length: >= 4 and <= 7 })
                        pair = LuminPackWriter.TryWriteSmallLatin1Pair(ref cursor, left, right);
                    else
                        break;
                    if (pair == 0)
                        break;
                    written += pair;
                    index += 2;
                }
            }
#endif
            while (index < count)
            {
                // A typed reference load keeps the string tracked by the GC across encoding calls.
                string? item = Unsafe.Add(ref first, (nint)(uint)index).Value;
                if (LuminPackWriter.Utf16RecordBound(item) > (long)room - written)
                    break;
                written += LuminPackWriter.WriteReservedUtf16Record(ref Unsafe.Add(ref start, (nint)(uint)written), item);
                index++;
            }
            writer.CompleteRun(written);
            if (index < count)
                writer.Write<TOptions>(Unsafe.Add(ref first, (nint)(uint)index++).Value);
        } while (index < count);

        if (view._version != version || view._count != count || view._freeCount != 0 || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
        writer.EndCollection(header, count);
        writer.CheckBuffer();
        return true;
    }

    /// <summary>Encodes strings in bounded runs using the original enumerator for sparse or unknown layouts.</summary>
    /// <typeparam name="TOptions">The built-in UTF-16 length profile.</typeparam>
    /// <param name="writer">The output state before the header.</param>
    /// <param name="set">The exact framework set.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteEnumeratedStringSet<TOptions>(ref LuminPackWriter writer, HashSet<string?> set)
        where TOptions : struct, ILuminPackOptions
    {
        int header = writer.BeginCollection();
        int count = 0;
        var items = set.GetEnumerator();
        bool more = items.MoveNext();
        while (more)
        {
            int room = writer.RecordRoom();
            int written = 0;
            ref byte start = ref writer.CurrentReference;
            do
            {
                string? item = items.Current;
                if (LuminPackWriter.Utf16RecordBound(item) > (long)room - written)
                    break;
                written += LuminPackWriter.WriteReservedUtf16Record(ref Unsafe.Add(ref start, (nint)(uint)written), item);
                count++;
                more = items.MoveNext();
            } while (more);
            writer.CompleteRun(written);
            if (more)
            {
                writer.Write<TOptions>(items.Current);
                count++;
                more = items.MoveNext();
            }
        }
        writer.EndCollection(header, count);
        writer.CheckBuffer();
    }
}
