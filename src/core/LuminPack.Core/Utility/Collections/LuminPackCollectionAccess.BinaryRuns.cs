using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Core;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
#if NET6_0_OR_GREATER
    /// <summary>Reads a complete raw pair window through the existing fresh or ordered reuse dictionary path.</summary>
    /// <typeparam name="TKey">The raw key storage.</typeparam>
    /// <typeparam name="TValue">The raw value storage.</typeparam>
    /// <param name="reader">The state after the positive collection count.</param>
    /// <param name="value">The existing dictionary or the freshly completed result.</param>
    /// <param name="count">The declared number of pairs.</param>
    /// <returns>Whether a complete window was available and read.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryReadConcurrentRawPairs<TKey, TValue>(scoped ref LuminPackReader reader,
        scoped ref ConcurrentDictionary<TKey, TValue>? value, int count) where TKey : unmanaged where TValue : unmanaged
    {
        if (count < 16)
            return false;

        int keyWidth = Unsafe.SizeOf<TKey>();
        int pairWidth = keyWidth + Unsafe.SizeOf<TValue>();
        ref byte source = ref reader.CurrentReference;
        if (!reader.TryAdvanceFixedPayload(count, pairWidth))
            return false;

        if (value is null)
        {
            var builder = BeginConcurrentDictionary<TKey, TValue>(count);
            do
            {
                TKey key = LuminPackReader.Read<TKey>(ref source);
                TValue item = LuminPackReader.Read<TValue>(ref Unsafe.Add(ref source, keyWidth));
                builder.Add(key, item);
                source = ref Unsafe.Add(ref source, pairWidth);
            } while (--count != 0);
            value = builder.Complete();
            return true;
        }

        var refill = BeginConcurrentDictionaryRefill(value, count, reuseValues: false);
        bool ordered = refill.Ordered;
        do
        {
            if (ordered)
                refill.NextKey();
            TKey key = LuminPackReader.Read<TKey>(ref source);
            TValue previous = default;
            ordered = ordered && refill.Find(key, out previous);
            // The comparer can observe the key before the corresponding value is loaded.
            TValue item = LuminPackReader.Read<TValue>(ref Unsafe.Add(ref source, keyWidth));
            if (ordered)
                refill.Store(key, item, found: true, previous);
            else
                value.TryAdd(key, item);
            source = ref Unsafe.Add(ref source, pairWidth);
        } while (--count != 0);
        refill.Complete();
        return true;
    }
#endif

    /// <summary>Writes pairs from the established weakly consistent traversal into bounded raw runs.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The output state after the counted header.</param>
    /// <param name="dictionary">The source dictionary.</param>
    /// <returns>The number of entries actually observed.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int WriteConcurrentRawPairs<TKey, TValue>(ref LuminPackWriter writer, ConcurrentDictionary<TKey, TValue> dictionary)
        where TKey : unmanaged where TValue : unmanaged
    {
#if NET8_0_OR_GREATER
        if (ConcurrentDictionaryStorage<TKey, TValue>.Available && ConcurrentDictionaryTiming.Available)
            return WritePublishedPairs(ref writer, dictionary);
#endif
        int keyWidth = Unsafe.SizeOf<TKey>(), width = keyWidth + Unsafe.SizeOf<TValue>();
        var items = EnumerateConcurrentDictionary(dictionary);
        int count = 0;
        try
        {
            bool more = items.MoveNext();
            while (more)
            {
                int capacity = writer.RecordRoom() / width;
                if (capacity <= 0)
                {
                    var pair = items.Current;
                    WritePairAcrossLimit(ref writer, pair.Key, pair.Value);
                    count++;
                    more = items.MoveNext();
                    continue;
                }

                ref byte cursor = ref writer.CurrentReference;
                int written = 0;
                do
                {
                    var pair = items.Current;
                    LuminPackWriter.Write(ref cursor, pair.Key);
                    LuminPackWriter.Write(ref Unsafe.Add(ref cursor, keyWidth), pair.Value);
                    cursor = ref Unsafe.Add(ref cursor, width);
                    written++;
                    more = items.MoveNext();
                } while (more && written < capacity);
                writer.CompleteRun(written * width);
                count += written;
            }
        }
        finally
        {
            items.Dispose();
        }
        return count;
    }

#if NET8_0_OR_GREATER
    /// <summary>Consumes validated buckets once, holding only one pair across a capacity check.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The state after the counted header.</param>
    /// <param name="dictionary">The dictionary whose published buckets are acquired on entry.</param>
    /// <returns>The number of pairs observed in the weakly consistent traversal.</returns>
    private static int WritePublishedPairs<TKey, TValue>(ref LuminPackWriter writer, ConcurrentDictionary<TKey, TValue> dictionary)
        where TKey : unmanaged where TValue : unmanaged
    {
        object tables = Volatile.Read(ref LuminFieldLayout.Field<object>(dictionary, ConcurrentBucketStorage<TKey, TValue>.Tables));
        var buckets = LuminFieldLayout.Field<System.Array>(tables, ConcurrentBucketStorage<TKey, TValue>.Buckets);
        ref byte first = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buckets);
        int keyWidth = Unsafe.SizeOf<TKey>(), width = keyWidth + Unsafe.SizeOf<TValue>();
        int room = writer.RecordRoom();
        ref byte cursor = ref writer.Cursor;
        int count = 0;
        for (int index = 0; index < buckets.Length; index++)
        {
            ref byte slot = ref Unsafe.AddByteOffset(ref first, (nint)index * Unsafe.SizeOf<IntPtr>());
            object? node = Volatile.Read(ref Unsafe.As<byte, object?>(ref slot));
            while (node is not null)
            {
                TKey key = LuminFieldLayout.Field<TKey>(node, ConcurrentDictionaryStorage<TKey, TValue>.Key);
                TValue value = LuminFieldLayout.Field<TValue>(node, ConcurrentDictionaryStorage<TKey, TValue>.Value);
                object? next = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<TKey, TValue>.Next)) : null;
                if (room >= width)
                {
                    LuminPackWriter.Write(ref cursor, key);
                    LuminPackWriter.Write(ref Unsafe.Add(ref cursor, keyWidth), value);
                    cursor = ref Unsafe.Add(ref cursor, width);
                    room -= width;
                }
                else
                {
                    writer.Cursor = ref cursor;
                    WritePairAcrossLimit(ref writer, key, value);
                    cursor = ref writer.Cursor;
                    room = writer.RecordRoom();
                }
                count++;
                node = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? next : Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<TKey, TValue>.Next));
            }
        }
        writer.Cursor = ref cursor;
        return count;
    }

    /// <summary>Writes the observed text keys and native values directly from a verified concurrent table.</summary>
    /// <typeparam name="TOptions">The selected string profile.</typeparam>
    /// <typeparam name="TValue">The native scalar stored after each key.</typeparam>
    /// <param name="writer">The writer immediately after the counted header.</param>
    /// <param name="dictionary">The dictionary to enumerate once.</param>
    /// <param name="count">The number of entries written.</param>
    /// <returns>True after a complete traversal, or false before any writes for an unsupported profile or layout.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWriteConcurrentStringKeys<TOptions, TValue>(ref LuminPackWriter writer,
        ConcurrentDictionary<string, TValue> dictionary, out int count)
        where TOptions : struct, global::LuminPack.Option.ILuminPackOptions
        where TValue : unmanaged
    {
        count = 0;
        if (!LuminPackMarshal.ConstantStringProfile<TOptions>() || !writer.UsesUtf16LengthRecords<TOptions>() ||
            writer.Owner is null || Unsafe.SizeOf<IntPtr>() != 8 || Unsafe.SizeOf<TValue>() > sizeof(long) ||
            !ConcurrentDictionaryStorage<string, TValue>.Available || !ConcurrentDictionaryTiming.Available)
            return false;

        // Observe a single table. Its count can change during the traversal, so only
        // completed pairs contribute to the caller's count patch.
        int observed = 0;
        object tables = Volatile.Read(ref LuminFieldLayout.Field<object>(dictionary, ConcurrentBucketStorage<string, TValue>.Tables));
        var buckets = LuminFieldLayout.Field<System.Array>(tables, ConcurrentBucketStorage<string, TValue>.Buckets);
        ref byte first = ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buckets);
        int width = Unsafe.SizeOf<TValue>();
        int room = writer.RecordRoom();
        ref byte cursor = ref writer.Cursor;
        int length = buckets.Length;
        for (int index = 0; index < length; index++)
        {
            ref byte slot = ref Unsafe.AddByteOffset(ref first, (nint)index * Unsafe.SizeOf<IntPtr>());
            object? node = Volatile.Read(ref Unsafe.As<byte, object?>(ref slot));
            while (node is not null)
            {
                string key = LuminFieldLayout.Field<string>(node, ConcurrentDictionaryStorage<string, TValue>.Key);
                TValue value = LuminFieldLayout.Field<TValue>(node, ConcurrentDictionaryStorage<string, TValue>.Value);
                object? next = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<string, TValue>.Next)) : null;
                // Bound the full UTF-16 key and value. Only the actual record widths consume room.
                if (room >= sizeof(int) + width + 2L * key.Length)
                {
                    int written = LuminPackWriter.WriteReservedUtf16Record(ref cursor, key);
                    LuminPackWriter.Write(ref Unsafe.Add(ref cursor, written), in value);
                    cursor = ref Unsafe.Add(ref cursor, written + width);
                    room -= written + width;
                }
                else
                {
                    writer.Cursor = ref cursor;
                    WriteStringEntryAcrossLimit<TOptions, TValue>(ref writer, key, value);
                    cursor = ref writer.Cursor;
                    room = writer.RecordRoom();
                }
                observed++;
                node = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? next : Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<string, TValue>.Next));
            }
        }
        writer.Cursor = ref cursor;
        count = observed;
        return true;
    }

    /// <summary>Writes the captured key and scalar with their original capacity checks across a window boundary.</summary>
    /// <typeparam name="TOptions">The selected string profile.</typeparam>
    /// <typeparam name="TValue">The native scalar type.</typeparam>
    /// <param name="writer">The writer with the complete prefix published.</param>
    /// <param name="key">The captured key.</param>
    /// <param name="value">The corresponding value from the same node.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteStringEntryAcrossLimit<TOptions, TValue>(ref LuminPackWriter writer, string key, TValue value)
        where TOptions : struct, global::LuminPack.Option.ILuminPackOptions
        where TValue : unmanaged
    {
        writer.Write<TOptions>(key);
        writer.CheckBuffer();
        writer.EnsureAdditionalCapacity(Unsafe.SizeOf<TValue>());
        writer.Advance(LuminPackWriter.Write(ref writer.Cursor, in value));
    }
#endif

    /// <summary>Preserves the individual key and value capacity checks on a split pair.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The current output state.</param>
    /// <param name="key">The captured key.</param>
    /// <param name="value">The value captured with the key.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WritePairAcrossLimit<TKey, TValue>(ref LuminPackWriter writer, TKey key, TValue value)
        where TKey : unmanaged where TValue : unmanaged
    {
        writer.CheckBuffer();
        writer.EnsureAdditionalCapacity(Unsafe.SizeOf<TKey>());
        writer.Write(in key);
        writer.CheckBuffer();
        writer.EnsureAdditionalCapacity(Unsafe.SizeOf<TValue>());
        writer.Write(in value);
    }

#if NET10_0_OR_GREATER
    /// <summary>Writes an immutable stack as checked UTF-16 length records in its enumeration order.</summary>
    /// <param name="writer">The binary writer after the collection header.</param>
    /// <param name="stack">The stack to traverse without exposing its nodes.</param>
    /// <returns>The total number of records written.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining | global::LuminPack.Utility.LuminPackJit.Optimized)]
    public static int WriteImmutableStringStack(ref LuminPackWriter writer, ImmutableStack<string> stack)
    {
        int count = 0;
        if (!ImmutableStackStorage<string>.Available || Unsafe.SizeOf<IntPtr>() != 8 ||
            !System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated)
        {
            foreach (var item in stack)
            {
                writer.CheckBuffer();
                writer.Write<global::LuminPack.Option.LuminPackUtf16LengthOptions>(item);
                count++;
            }
            return count;
        }

        ref byte cursor = ref writer.CurrentReference;
        int room = writer.RecordRoom(ref cursor);
        while (ImmutableStackStorage<string>.Tail(stack) is { } next)
        {
            string? text = ImmutableStackStorage<string>.Head(stack);
            if (text is { Length: >= 8 and <= 16 } && room >= 40 &&
                ImmutableStackStorage<string>.Tail(next) is { } rest &&
                ImmutableStackStorage<string>.Head(next) is { Length: >= 8 and <= 16 } second)
            {
                int pair = LuminPackWriter.TryWriteShortLatin1Pair(ref cursor, text, second);
                if (pair != 0)
                {
                    cursor = ref Unsafe.Add(ref cursor, (nint)(uint)pair);
                    room -= pair;
                    stack = rest;
                    count += 2;
                    continue;
                }
            }
            if (room >= sizeof(int) + 2L * (text?.Length ?? 0))
            {
                int width = LuminPackWriter.WriteReservedUtf16Record(ref cursor, text);
                cursor = ref Unsafe.Add(ref cursor, (nint)(uint)width);
                room -= width;
            }
            else
            {
                writer.CommitRecords(ref cursor);
                writer.CheckBuffer();
                writer.Write<global::LuminPack.Option.LuminPackUtf16LengthOptions>(text);
                cursor = ref writer.CurrentReference;
                room = writer.RecordRoom(ref cursor);
            }
            stack = next;
            count++;
        }
        writer.CommitRecords(ref cursor);
        return count;
    }

    /// <summary>Validates typed access to the closed framework stack before walking any payload.</summary>
    /// <typeparam name="T">The original stack element type.</typeparam>
    private static class ImmutableStackStorage<T>
    {
        internal static readonly bool Available;

        /// <summary>Checks the empty sentinel, two distinct links and the exact public head address.</summary>
        static ImmutableStackStorage()
        {
            if (!RuntimeFeature.IsDynamicCodeCompiled)
                return;
            try
            {
                var empty = ImmutableStack<T>.Empty;
                var first = empty.Push(default!);
                var second = first.Push(default!);
                Available = Tail(empty) is null && ReferenceEquals(Tail(first), empty) &&
                    ReferenceEquals(Tail(second), first) &&
                    Unsafe.AreSame(ref Head(first), ref Unsafe.AsRef(in first.PeekRef())) &&
                    Unsafe.AreSame(ref Head(second), ref Unsafe.AsRef(in second.PeekRef()));
            }
            catch { }
        }

        /// <summary>Locates the item stored in a nonempty node.</summary>
        /// <param name="node">A verified nonempty stack.</param>
        /// <returns>A tracked reference to the item.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_head")]
        internal static extern ref T Head(ImmutableStack<T> node);

        /// <summary>Locates the link to the next node.</summary>
        /// <param name="node">The verified stack node.</param>
        /// <returns>The next stack or a null link in the empty sentinel.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_tail")]
        internal static extern ref ImmutableStack<T>? Tail(ImmutableStack<T> node);
    }
#endif

    /// <summary>Writes the immutable stack in enumeration order with a local cursor within each proven output window.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="writer">The output state after the counted header.</param>
    /// <param name="stack">The exact framework stack.</param>
    /// <param name="checkCapacity">Whether the original element formatter checks the full scalar capacity.</param>
    /// <returns>The number of elements written.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int WriteImmutableRawStack<T>(ref LuminPackWriter writer, ImmutableStack<T> stack, bool checkCapacity) where T : unmanaged =>
        stack.IsEmpty ? 0 : WriteNonEmptyImmutableStack(ref writer, stack, checkCapacity);

    /// <summary>Copies a nonempty stack in bounded windows, growing only at an element boundary.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="writer">The writer after the collection header.</param>
    /// <param name="stack">The exact framework stack.</param>
    /// <param name="checkCapacity">Whether to check capacity for every scalar at the end of a window.</param>
    /// <returns>The number of elements written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteNonEmptyImmutableStack<T>(ref LuminPackWriter writer, ImmutableStack<T> stack, bool checkCapacity) where T : unmanaged
    {
        int width = Unsafe.SizeOf<T>();
        int count = 0;
        int room = writer.RecordRoom();
        ref byte cursor = ref writer.CurrentReference;
#if NET10_0_OR_GREATER
        bool direct = ImmutableStackStorage<T>.Available;
#endif
        while (!stack.IsEmpty)
        {
#if NET10_0_OR_GREATER
            if (direct)
            {
                // Only copy complete items. At a short window resume through the normal growth checks.
                while (room >= width && ImmutableStackStorage<T>.Tail(stack) is { } next)
                {
                    LuminPackWriter.Write(ref cursor, in ImmutableStackStorage<T>.Head(stack));
                    cursor = ref Unsafe.Add(ref cursor, width);
                    room -= width;
                    stack = next;
                    count++;
                }
                if (stack.IsEmpty)
                    break;
            }
#endif
            stack = stack.Pop(out T item);
            if (room >= width)
            {
                LuminPackWriter.Write(ref cursor, in item);
                cursor = ref Unsafe.Add(ref cursor, width);
                room -= width;
            }
            else
            {
                writer.CommitRecords(ref cursor);
                writer.CheckBuffer();
                // CheckBuffer can grow owned storage, but a caller span has no spare headroom.
                if (checkCapacity || writer.Owner is null)
                    writer.EnsureAdditionalCapacity(width);
                writer.Write(in item);
                cursor = ref writer.CurrentReference;
                room = writer.RecordRoom();
            }
            count++;
        }
        writer.CommitRecords(ref cursor);
        return count;
    }
}
