using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif
using LuminPack.Core;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    private const int ConcurrentBagSegmentCopyMinimumCount = 16;

    /// <summary>Copies one frozen bag snapshot into a native shared-pool lease before invoking any formatter.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="bag">The source bag.</param>
    /// <param name="count">The exact snapshot count.</param>
    /// <param name="pooled">Whether the caller returns the array to the shared pool.</param>
    /// <returns>The complete snapshot in public ToArray order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T[] RentConcurrentBagSnapshot<T>(ConcurrentBag<T> bag, out int count, out bool pooled) =>
        RentBag(bag, out count, out pooled, addOrder: false);

    /// <summary>Copies one frozen bag snapshot into a native shared-pool lease before invoking any formatter.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="bag">The source bag.</param>
    /// <param name="count">The exact snapshot count.</param>
    /// <param name="pooled">Whether the caller returns the array to the shared pool.</param>
    /// <returns>The complete snapshot in reverse ToArray order for sequential Add calls.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T[] RentConcurrentBagInAddOrder<T>(ConcurrentBag<T> bag, out int count, out bool pooled) =>
        RentBag(bag, out count, out pooled, addOrder: true);

    /// <summary>Captures either public enumeration order or the reverse order used to rebuild a bag.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="bag">The source bag.</param>
    /// <param name="count">The size of the valid snapshot prefix.</param>
    /// <param name="pooled">Whether the caller returns the snapshot to the shared pool.</param>
    /// <param name="addOrder">Whether to arrange items for a sequence of Add calls.</param>
    /// <returns>The completed snapshot.</returns>
    private static T[] RentBag<T>(ConcurrentBag<T> bag, out int count, out bool pooled, bool addOrder)
    {
        pooled = false;
        if (!ConcurrentBagStorage<T>.Available)
        {
            T[] fallback = bag.ToArray();
            if (addOrder)
                Array.Reverse(fallback);
            count = fallback.Length;
            return fallback;
        }
        using var frozen = new FrozenBag<T>(bag);
        count = frozen.Count;
        if (count == 0)
            return Array.Empty<T>();
        T[] result = ArrayPool<T>.Shared.Rent(count);
        try
        {
            CopyBagSnapshot(in frozen, result.AsSpan(0, count), addOrder);
            pooled = true;
            return result;
        }
        catch (Exception error)
        {
            ArrayPool<T>.Shared.Return(result, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            LuminPackExceptionHelper.Rethrow(error);
            return null!;
        }
    }

    /// <summary>Copies exactly the active slots of all queues under the snapshot freeze.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="frozen">The queues with their locks held.</param>
    /// <param name="result">A destination sized to the complete frozen count.</param>
    /// <param name="addOrder">Whether to reverse enumeration order for sequential Add calls.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyBagSnapshot<T>(in FrozenBag<T> frozen, Span<T> result, bool addOrder)
    {
        int count = result.Length;
        // Queue links run newest to oldest. Fill from the end to invert both the
        // queue order and the order within each queue without reversing elements.
        int written = 0;
        for (object? queue = frozen.Head; queue is not null; queue = LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next))
        {
            T[] items = LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
            int size = QueueCount<T>(queue), mask = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
            int head = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex);
            int index = addOrder ? count - written - size : written;
            written += size;
            if ((addOrder || size >= ConcurrentBagSegmentCopyMinimumCount) &&
                TryGetBagSegments(items, size, mask, head, out var first, out var second))
            {
                Span<T> target = result.Slice(index, size);
                if (addOrder)
                {
                    first.CopyTo(target);
                    if (!second.IsEmpty)
                        second.CopyTo(target.Slice(first.Length));
                }
                else
                {
                    CopyBagSegmentReverse(second, target);
                    CopyBagSegmentReverse(first, target.Slice(second.Length));
                }
                continue;
            }
            for (int offset = 0; offset < size; offset++)
                result[addOrder ? index + offset : index + size - 1 - offset] = items[unchecked(head + offset) & mask];
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Provides GC-tracked local storage for a small snapshot of references.</summary>
    /// <typeparam name="T">The reference type stored in the bag.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [InlineArray(32)]
    public struct BagSnapshotBuffer<T> where T : class?
    {
        private T _first;
    }

    /// <summary>Captures a concrete bag of references in add order before any element callbacks.</summary>
    /// <typeparam name="T">The reference type stored in the bag.</typeparam>
    /// <param name="bag">The source bag.</param>
    /// <param name="buffer">Private local storage which must outlive use of the snapshot.</param>
    /// <param name="rented">An optional shared pool lease to clear and return after consuming the snapshot.</param>
    /// <returns>Exactly the captured elements. All freeze locks have been released.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ReadOnlySpan<T> CaptureConcurrentBagInAddOrder<T>(ConcurrentBag<T> bag,
        ref BagSnapshotBuffer<T> buffer, out T[]? rented) where T : class?
    {
        rented = null;
        if (!ConcurrentBagStorage<T>.Available)
        {
            var copy = bag.ToArray();
            Array.Reverse(copy);
            return copy;
        }

        try
        {
            using var frozen = new FrozenBag<T>(bag);
            return CopyBagReferences(in frozen, buffer, out rented);
        }
        catch (Exception error)
        {
            if (rented is not null)
            {
                ArrayPool<T>.Shared.Return(rented, clearArray: true);
                rented = null;
            }
            LuminPackExceptionHelper.Rethrow(error);
            return default;
        }
    }

    /// <summary>Copies a frozen bag into local storage or a private pool lease in add order.</summary>
    /// <typeparam name="T">The reference type stored in the bag.</typeparam>
    /// <param name="frozen">The complete set of locked queues.</param>
    /// <param name="items">The caller's local snapshot buffer.</param>
    /// <param name="rented">The lease to clear and return even if the copy fails.</param>
    /// <returns>The captured elements without unused capacity.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<T> CopyBagReferences<T>(scoped in FrozenBag<T> frozen, Span<T> items, out T[]? rented)
        where T : class?
    {
        rented = null;
        int count = frozen.Count;
        if (count > items.Length)
            items = rented = ArrayPool<T>.Shared.Rent(count);
        items = items.Slice(0, count);
        CopyBagSnapshot(in frozen, items, addOrder: true);
        return items;
    }

    /// <summary>Captures a concrete bag in add order before writing a UTF-16 length record.</summary>
    /// <param name="bag">The input bag.</param>
    /// <returns>The complete record, or null for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocateStringBagRecord(ConcurrentBag<string?>? bag)
    {
        if (bag is null || bag.GetType() != typeof(ConcurrentBag<string?>) || !ConcurrentBagStorage<string?>.Available)
            return null;

        BagSnapshotBuffer<string?> buffer = default;
        string?[]? rented = null;
        try
        {
            scoped ReadOnlySpan<string?> items;
            using (var frozen = new FrozenBag<string?>(bag))
                items = CopyBagReferences(in frozen, buffer, out rented);
            // Encoding and any writer growth happen only after all queue locks have been released.
            if (items.Length > StringSequenceLimit)
                return LuminPackWriter.ContinueStringRun(items, 0, default);
            return items.IsEmpty ? new byte[sizeof(int)] : LuminPackWriter.AllocateStringRun(items);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<string?>.Shared.Return(rented, clearArray: true);
        }
    }
#endif

    /// <summary>Writes callback-free raw bag elements directly into reserved output while holding the original snapshot freeze.</summary>
    /// <typeparam name="T">The raw unmanaged storage contract selected by the generator.</typeparam>
    /// <param name="writer">The destination state.</param>
    /// <param name="bag">The non-null source bag.</param>
    /// <returns>Whether the validated layout completed the original binary representation.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryWriteConcurrentBagRaw<T>(ref LuminPackWriter writer, ConcurrentBag<T> bag) where T : unmanaged
    {
        if (!ConcurrentBagStorage<T>.Available)
            return false;
        WriteFrozenBag(ref writer, bag, addOrder: false);
        return true;
    }

    /// <summary>Writes callback-free raw bag elements directly into reserved output while holding the original snapshot freeze.</summary>
    /// <typeparam name="T">The raw unmanaged storage contract selected by the generator.</typeparam>
    /// <param name="writer">The destination state.</param>
    /// <param name="bag">The non-null source bag.</param>
    /// <returns>Whether the validated layout wrote the entire bag in sequential Add order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteConcurrentBagRawInAddOrder<T>(ref LuminPackWriter writer, ConcurrentBag<T> bag) where T : unmanaged
    {
        if (!ConcurrentBagStorage<T>.Available)
            return false;
#if NET10_0_OR_GREATER
        if (ConcurrentBagSizing<T>.Available && bag.GetType() == typeof(ConcurrentBag<T>) &&
            writer.RecordRoom() >= sizeof(int) && writer.Position >= 0)
        {
            int bytes = TryWriteSingleBag(ref writer.Cursor, writer.RecordRoom(), bag);
            if (bytes != 0)
            {
                writer.Advance(bytes);
                writer.CheckBuffer();
                return true;
            }
        }
#endif
        WriteFrozenBag(ref writer, bag, addOrder: true);
        return true;
    }

    /// <summary>Writes a complete snapshot of any number of frozen, possibly wrapped queues.</summary>
    /// <typeparam name="T">The callback-free raw element type.</typeparam>
    /// <param name="writer">The destination state.</param>
    /// <param name="bag">The source with a recognized queue layout.</param>
    /// <param name="addOrder">Whether to arrange items for a sequence of Add calls.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteFrozenBag<T>(ref LuminPackWriter writer, ConcurrentBag<T> bag, bool addOrder) where T : unmanaged
    {
        using var frozen = new FrozenBag<T>(bag);
        int width = Unsafe.SizeOf<T>(), bytes = checked(frozen.Count * width);
        writer.EnsureAdditionalCapacity(checked(bytes + 4));
        writer.WriteCollectionHeader(frozen.Count);
        Span<byte> payload = writer.Buffer.Slice(writer.Position, bytes);
        CopyFrozenBag(in frozen, payload, addOrder);
        writer.Advance(bytes);
        writer.CheckBuffer();
    }

    /// <summary>Copies a validated snapshot into an exact payload, preserving the requested queue order.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="frozen">The snapshot held for the entire copy.</param>
    /// <param name="payload">The output without the count header.</param>
    /// <param name="addOrder">Whether to reverse the public snapshot order.</param>
    private static void CopyFrozenBag<T>(in FrozenBag<T> frozen, Span<byte> payload, bool addOrder) where T : unmanaged
    {
        int width = Unsafe.SizeOf<T>(), bytes = payload.Length;
        // Assign each queue its final slice from the end. Each ring contributes at most two forward copies.
        int written = 0;
        for (object? queue = frozen.Head; queue is not null; queue = LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next))
        {
            T[] items = LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
            int size = QueueCount<T>(queue), mask = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
            int head = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex);
            int length = size * width;
            Span<byte> target = payload.Slice(addOrder ? bytes - written - length : written, length);
            written += length;
            if ((addOrder || size >= ConcurrentBagSegmentCopyMinimumCount) &&
                TryGetBagSegments(items, size, mask, head, out var first, out var second))
            {
                if (addOrder)
                {
                    MemoryMarshal.AsBytes(first).CopyTo(target);
                    if (!second.IsEmpty)
                        MemoryMarshal.AsBytes(second).CopyTo(target.Slice(first.Length * width));
                }
                else
                {
                    ref byte destination = ref MemoryMarshal.GetReference(target);
                    if (!second.IsEmpty)
                        WriteBagSegmentReverse(second, ref destination);
                    WriteBagSegmentReverse(first, ref Unsafe.Add(ref destination, second.Length * width));
                }
                continue;
            }
            for (int offset = 0; offset < size; offset++)
            {
                ref T item = ref items[unchecked(head + offset) & mask];
                LuminPackMarshal.CopyBlockUnaligned(ref target[(addOrder ? offset : size - 1 - offset) * width], ref Unsafe.As<T, byte>(ref item), (uint)width);
            }
        }
    }

#if NET10_0_OR_GREATER
    /// <summary>Allocates a complete scalar bag record from a single frozen snapshot in add order.</summary>
    /// <typeparam name="T">The callback-free raw element type.</typeparam>
    /// <param name="bag">The source bag.</param>
    /// <returns>The complete record, or null when the formatter must use its ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocateBagRecord<T>(ConcurrentBag<T> bag) where T : unmanaged
    {
        if (bag is null || !ConcurrentBagStorage<T>.Available || bag.GetType() != typeof(ConcurrentBag<T>))
            return null;
        using var frozen = new FrozenBag<T>(bag);
        int length = LuminPackWriter.SpanRecordBound<T>(false, frozen.Count);
        var record = LuminPackMarshal.AllocateUninitializedArray<byte>(length);
        Span<byte> payload = record.AsSpan(sizeof(int));
        Unsafe.WriteUnaligned(ref MemoryMarshal.GetArrayDataReference(record), frozen.Count);
        CopyFrozenBag(in frozen, payload, addOrder: true);
        return record;
    }

    /// <summary>Writes a complete raw bag root when the retained writer has an empty, sufficient window.</summary>
    /// <typeparam name="T">The callback-free raw scalar.</typeparam>
    /// <param name="writer">The retained destination, unchanged on failure.</param>
    /// <param name="bag">The bag to snapshot.</param>
    /// <returns>Whether the root has already been published.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteRetainedBag<T>(global::LuminPack.Utility.LuminBufferWriter writer, ConcurrentBag<T> bag) where T : unmanaged
    {
        if (writer is null || bag is null || !ConcurrentBagSizing<T>.Available || bag.GetType() != typeof(ConcurrentBag<T>))
            return false;
        ref byte destination = ref writer.TryBeginFixedRoot(sizeof(int));
        if (Unsafe.IsNullRef(ref destination))
            return false;
        int bytes = TryWriteSingleBag(ref destination, writer.BufferCheckLimit, bag);
        if (bytes == 0)
            return false;
        writer.CompleteWrite(bytes);
        return true;
    }

    /// <summary>Writes a single contiguous local queue under the same global and queue freeze.</summary>
    /// <typeparam name="T">The callback-free raw element type.</typeparam>
    /// <param name="destination">The start of a validated output window.</param>
    /// <param name="room">The number of bytes available without growth.</param>
    /// <param name="bag">The exact bag on a verified runtime.</param>
    /// <returns>The complete byte count, or zero without writing on a declined window or layout.</returns>
    private static int TryWriteSingleBag<T>(ref byte destination, int room, ConcurrentBag<T> bag) where T : unmanaged
    {
        object gate = LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Gate);
        lock (gate)
        {
            object? queue = LuminFieldLayout.Field<object?>(bag, ConcurrentBagStorage<T>.Queues);
            if (queue is null)
            {
                Unsafe.WriteUnaligned(ref destination, 0);
                return sizeof(int);
            }
            if (LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next) is not null)
                return 0;

            ref bool frozen = ref LuminFieldLayout.Field<bool>(queue, ConcurrentBagStorage<T>.Frozen);
            if (Volatile.Read(ref frozen))
                return 0;
            Monitor.Enter(queue);
            try
            {
                Volatile.Write(ref frozen, true);
                // Keep the general freeze fence on ARM64. Only the verified x64 owner can omit it.
                if (RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.OwnerThread) != Environment.CurrentManagedThreadId)
                    Interlocked.MemoryBarrier();
                if (Volatile.Read(ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Operation)) != 0)
                    return 0;

                T[] items = LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
                int mask = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
                int head = LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex) & mask;
                int count = QueueCount<T>(queue);
                if (mask != items.Length - 1 || (items.Length & mask) != 0 || (uint)count > (uint)(items.Length - head))
                    return 0;

                int bytes = checked(count * Unsafe.SizeOf<T>() + sizeof(int));
                if (room < bytes)
                    return 0;
                Unsafe.WriteUnaligned(ref destination, count);
                if (count != 0)
                {
                    ref byte source = ref Unsafe.As<T, byte>(ref items[head]);
                    LuminPackMarshal.CopyCollectionPayload(ref Unsafe.Add(ref destination, sizeof(int)), ref source, (uint)(bytes - sizeof(int)));
                }
                return bytes;
            }
            finally
            {
                Volatile.Write(ref frozen, false);
                Monitor.Exit(queue);
            }
        }
    }
#endif

    /// <summary>Proves the frozen ring's active elements occupy at most two contiguous spans.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="items">The frozen queue's backing array.</param>
    /// <param name="size">The stable number of elements.</param>
    /// <param name="mask">The queue's index mask.</param>
    /// <param name="head">The logical index of the first element.</param>
    /// <param name="first">Receives the active span starting at the head.</param>
    /// <param name="second">Receives the active span that wraps to the start of the array.</param>
    /// <returns>Whether the range and mask prove both spans.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetBagSegments<T>(T[] items, int size, int mask, int head, out ReadOnlySpan<T> first, out ReadOnlySpan<T> second)
    {
        int length = items.Length;
        if ((uint)size > (uint)length || mask != length - 1 || (length & mask) != 0)
        {
            first = second = default;
            return false;
        }

        int start = head & mask;
        int contiguous = Math.Min(length - start, size);
        first = items.AsSpan(start, contiguous);
        second = items.AsSpan(0, size - contiguous);
        return true;
    }

    /// <summary>Copies one frozen source span into the pooled snapshot in reverse order.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="source">One validated active span.</param>
    /// <param name="target">A snapshot region at least as long as the source.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyBagSegmentReverse<T>(ReadOnlySpan<T> source, Span<T> target)
    {
        ref T from = ref MemoryMarshal.GetReference(source);
        ref T to = ref MemoryMarshal.GetReference(target);
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() && Unsafe.SizeOf<T>() is 1 or 2 or 4 or 8 or 16 &&
            source.Length >= ConcurrentBagSegmentCopyMinimumCount)
        {
            WriteBagSegmentReverse(source, ref Unsafe.As<T, byte>(ref to));
            return;
        }
        for (int remaining = source.Length; remaining > 0; remaining--)
        {
            to = Unsafe.Add(ref from, (nint)(uint)(remaining - 1));
            to = ref Unsafe.Add(ref to, 1);
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks the storage width and the minimum instruction set for at least one group.</summary>
    /// <param name="width">The element width.</param>
    /// <returns>Whether this target can reverse groups of complete elements.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanReverseBagVectors(int width) =>
        Vector128.IsHardwareAccelerated && width switch
        {
            1 or 2 => Internal.Simd128.CanShuffle,
            4 or 8 => Sse2.IsSupported || Internal.Simd128.CanShuffle,
            16 => Vector256.IsHardwareAccelerated && Avx2.IsSupported,
            _ => false
        };
#endif

    /// <summary>Writes complete groups from the end of a validated ring segment, then copies its leading elements individually.</summary>
    /// <typeparam name="T">The reference-free storage type.</typeparam>
    /// <param name="source">One active span of the frozen ring.</param>
    /// <param name="target">The first byte in a disjoint reserved destination of the same size.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteBagSegmentReverse<T>(ReadOnlySpan<T> source, ref byte target)
    {
        int width = Unsafe.SizeOf<T>();
        int remaining = source.Length;
        ref byte start = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(source));
#if NETSTANDARD2_1
        if (width is 1 or 2 or 4 or 8 or 16 && LuminPackBurst.TryTransferCollection(ref start, ref target, remaining, -width))
            return;
#endif
        ReverseElements(ref start, ref target, remaining, width);
    }

    /// <summary>Reverses complete vector groups, then native words, then individual elements.</summary>
    /// <param name="start">First active element.</param><param name="target">Disjoint output of equal size.</param>
    /// <param name="remaining">Element count.</param><param name="width">Bytes per element.</param>
    private static void ReverseElements(ref byte start, ref byte target, int remaining, int width)
    {
#if NET8_0_OR_GREATER
        if (CanReverseBagVectors(width))
        {
            nuint bytes = (nuint)(uint)remaining * (uint)width;
            // Byte shuffles operate within each 128-bit lane. Reverse the lane order as well.
            Vector128<byte> narrow = width == 1
                ? Vector128.Create((byte)15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0)
                : Vector128.Create((byte)14, 15, 12, 13, 10, 11, 8, 9, 6, 7, 4, 5, 2, 3, 0, 1);
            if (Vector512.IsHardwareAccelerated && Avx512F.IsSupported && (width >= 4 || Avx512BW.IsSupported))
            {
                var half = Vector256.Create(narrow, narrow);
                while (bytes >= 64)
                {
                    bytes -= 64;
                    var block = Vector512.LoadUnsafe(ref start, bytes);
                    var reversed = width switch
                    {
                        4 => Vector512.Shuffle(block.AsUInt32(), Vector512.Create(15U, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0)).AsByte(),
                        8 => Vector512.Shuffle(block.AsUInt64(), Vector512.Create(7UL, 6, 5, 4, 3, 2, 1, 0)).AsByte(),
                        _ => Vector512.Shuffle(block.AsUInt64(), Vector512.Create(6UL, 7, 4, 5, 2, 3, 0, 1)).AsByte()
                    };
                    if (width < 4)
                        reversed = Avx512BW.Shuffle(reversed, Vector512.Create(half, half));
                    reversed.StoreUnsafe(ref target);
                    target = ref Unsafe.Add(ref target, 64);
                }
            }
            if (Vector256.IsHardwareAccelerated && Avx2.IsSupported)
            {
                while (bytes >= 32)
                {
                    bytes -= 32;
                    var block = Vector256.LoadUnsafe(ref start, bytes);
                    var reversed = width switch
                    {
                        4 => Vector256.Shuffle(block.AsUInt32(), Vector256.Create(7U, 6, 5, 4, 3, 2, 1, 0)).AsByte(),
                        8 => Vector256.Shuffle(block.AsUInt64(), Vector256.Create(3UL, 2, 1, 0)).AsByte(),
                        _ => Avx2.Permute4x64(block.AsUInt64(), 0x4E).AsByte()
                    };
                    if (width < 4)
                        reversed = Avx2.Shuffle(reversed, Vector256.Create(narrow, narrow));
                    reversed.StoreUnsafe(ref target);
                    target = ref Unsafe.Add(ref target, 32);
                }
            }
            if (width < 16)
            {
                while (bytes >= 16)
                {
                    bytes -= 16;
                    var block = Vector128.LoadUnsafe(ref start, bytes);
                    var reversed = width switch
                    {
                        4 when Sse2.IsSupported => Sse2.Shuffle(block.AsUInt32(), 0x1B).AsByte(),
                        8 when Sse2.IsSupported => Sse2.Shuffle(block.AsUInt32(), 0x4E).AsByte(),
                        4 => Internal.Simd128.Shuffle(block, Vector128.Create((byte)12, 13, 14, 15, 8, 9, 10, 11, 4, 5, 6, 7, 0, 1, 2, 3)),
                        8 => Internal.Simd128.Shuffle(block, Vector128.Create((byte)8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7)),
                        _ => Internal.Simd128.Shuffle(block, narrow)
                    };
                    reversed.StoreUnsafe(ref target);
                    target = ref Unsafe.Add(ref target, 16);
                }
            }
            remaining = (int)(bytes / (uint)width);
        }
#endif
        if (width == 1 || width == 2 || (width == 4 && Unsafe.SizeOf<IntPtr>() == 8))
        {
            int lanes = Unsafe.SizeOf<IntPtr>() / width;
            while (remaining >= lanes)
            {
                remaining -= lanes;
                nuint word = Unsafe.ReadUnaligned<nuint>(ref Unsafe.Add(ref start, (nint)remaining * width));
                if (width == 1)
                {
                    nuint even = ~(nuint)0 / 257;
                    word = ((word & even) << 8) | ((word >> 8) & even);
                }
                if (width <= 2)
                {
                    nuint even = ~(nuint)0 / 65537;
                    word = ((word & even) << 16) | ((word >> 16) & even);
                }
                if (Unsafe.SizeOf<IntPtr>() == 8)
                    word = (word << 32) | (word >> 32);
                Unsafe.WriteUnaligned(ref target, word);
                target = ref Unsafe.Add(ref target, Unsafe.SizeOf<IntPtr>());
            }
        }
        for (; remaining > 0; remaining--)
        {
            ref byte item = ref Unsafe.Add(ref start, (nint)(remaining - 1) * width);
            LuminPackMarshal.CopyBlockUnaligned(ref target, ref item, (uint)width);
            target = ref Unsafe.Add(ref target, (nint)(uint)width);
        }
    }

    /// <summary>Uses the stable counters rather than a tail index temporarily changed by a peek.</summary>
    /// <typeparam name="T">The closed queue layout.</typeparam>
    /// <param name="queue">A frozen work queue.</param>
    /// <returns>The actual element count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int QueueCount<T>(object queue) => checked(LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) - LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Steal));

    /// <summary>Owns the original global and local freeze locks until a complete snapshot is captured.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    private struct FrozenBag<T> : IDisposable
    {
        private readonly object _gate;
        private bool _taken;
        internal object? Head;
        internal int Count;

        /// <summary>Stops creation of local queues, freezes their owners, and waits for in-flight operations.</summary>
        /// <param name="bag">The bag with validated metadata.</param>
        internal FrozenBag(ConcurrentBag<T> bag)
        {
            _gate = LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Gate);
            _taken = false;
            Head = null;
            Count = 0;
            try
            {
                Monitor.Enter(_gate, ref _taken);
                Head = LuminFieldLayout.Field<object?>(bag, ConcurrentBagStorage<T>.Queues);
                for (object? queue = Head; queue is not null; queue = LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next))
                    Monitor.Enter(queue, ref LuminFieldLayout.Field<bool>(queue, ConcurrentBagStorage<T>.Frozen));
                Interlocked.MemoryBarrier();
                for (object? queue = Head; queue is not null; queue = LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next))
                {
                    var spin = new SpinWait();
                    while (Volatile.Read(ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Operation)) != 0)
                        spin.SpinOnce();
                    Count = checked(Count + QueueCount<T>(queue));
                }
            }
            catch (Exception error)
            {
                Dispose();
                LuminPackExceptionHelper.Rethrow(error);
            }
        }

        /// <summary>Releases every acquired local lock before the global lock, including partial freezes.</summary>
        public void Dispose()
        {
            if (!_taken)
                return;
            for (object? queue = Head; queue is not null; queue = LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next))
            {
                ref bool frozen = ref LuminFieldLayout.Field<bool>(queue, ConcurrentBagStorage<T>.Frozen);
                if (!frozen)
                    continue;
                Volatile.Write(ref frozen, false);
                Monitor.Exit(queue);
            }
            Monitor.Exit(_gate);
            _taken = false;
        }
    }

    /// <summary>Validates the public snapshot's synchronization and work-queue storage fields.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    private static class ConcurrentBagStorage<T>
    {
        internal static readonly int Gate, Queues, Next, Array, HeadIndex, Mask, AddTake, Steal, Frozen, Operation;
        internal static readonly bool Available;

        /// <summary>Rejects missing or differently typed metadata before any internal field is read.</summary>
        static ConcurrentBagStorage()
        {
            try
            {
                Type bag = typeof(ConcurrentBag<T>);
                var queue = LuminFieldLayout.Find(bag, "_workStealingQueues")?.FieldType;
                var gate = LuminFieldLayout.Find(bag, "_locals")?.FieldType;
                if (queue is null || queue.IsValueType || gate is null || !gate.IsGenericType || gate.GetGenericTypeDefinition() != typeof(ThreadLocal<>))
                    return;
                if (LuminFieldLayout.Find(queue, "_nextQueue")?.FieldType != queue || LuminFieldLayout.Find(queue, "_array")?.FieldType != typeof(T[]) || LuminFieldLayout.Find(queue, "_frozen")?.FieldType != typeof(bool))
                    return;
                foreach (string name in new[] { "_headIndex", "_mask", "_addTakeCount", "_stealCount" })
                    if (LuminFieldLayout.Find(queue, name)?.FieldType != typeof(int))
                        return;
                var operation = LuminFieldLayout.Find(queue, "_currentOp")?.FieldType;
                if (operation != typeof(int) && (operation is null || !operation.IsEnum || Enum.GetUnderlyingType(operation) != typeof(int) || !Enum.IsDefined(operation, "None") || Convert.ToInt32(Enum.Parse(operation, "None")) != 0))
                    return;
                Gate = LuminFieldLayout.ObjectField(bag, "_locals");
                Queues = LuminFieldLayout.ObjectField(bag, "_workStealingQueues");
                Next = LuminFieldLayout.ObjectField(queue, "_nextQueue");
                Array = LuminFieldLayout.ObjectField(queue, "_array");
                HeadIndex = LuminFieldLayout.ObjectField(queue, "_headIndex");
                Mask = LuminFieldLayout.ObjectField(queue, "_mask");
                AddTake = LuminFieldLayout.ObjectField(queue, "_addTakeCount");
                Steal = LuminFieldLayout.ObjectField(queue, "_stealCount");
                Frozen = LuminFieldLayout.ObjectField(queue, "_frozen");
                Operation = LuminFieldLayout.ObjectField(queue, "_currentOp");
                Available = Gate >= 0 && Queues >= 0 && Next >= 0 && Array >= 0 && HeadIndex >= 0 && Mask >= 0 && AddTake >= 0 && Steal >= 0 && Frozen >= 0 && Operation >= 0;
            }
            catch { }
        }
    }
}
