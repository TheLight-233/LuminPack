using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Locates immutable queue stacks without creating the framework's lazy reversal.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="queue">The exact framework queue.</param>
    /// <param name="forwards">Receives the oldest elements in enumeration order.</param>
    /// <param name="backwards">Receives the cached reversal or original newer-element stack.</param>
    /// <param name="reverse">Whether the newer-element stack needs reversed traversal.</param>
    /// <returns>Whether the established queue storage probe supports this traversal.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetImmutableQueueTraversal<T>(ImmutableQueue<T> queue, out ImmutableStack<T>? forwards,
        out ImmutableStack<T>? backwards, out bool reverse)
    {
        forwards = null;
        backwards = null;
        reverse = false;
        if (!ImmutableQueueStorage.Available || !ImmutableQueueReversalStorage.Available)
            return false;
        var front = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.Forwards);
        var back = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.BackwardsReversed);
        if (front is null)
            return false;
        if (back is null)
        {
            back = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.Backwards);
            if (back is null)
                return false;
            // A singleton is already in both orders and needs no temporary lease.
            reverse = !back.IsEmpty && !back.Pop().IsEmpty;
        }
        forwards = front;
        backwards = back;
        return true;
    }

    /// <summary>Copies an immutable queue's uncached back stack in enumeration order into a returned lease.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="stack">The nonempty newer-element stack, observed without changing the queue.</param>
    /// <param name="count">Receives the valid element count.</param>
    /// <returns>A shared-pool array; the caller returns it and clears references on every exit.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static T[] RentImmutableQueueReversal<T>(ImmutableStack<T> stack, out int count)
    {
        count = 0;
        var pool = ArrayPool<T>.Shared;
        if (stack.IsEmpty)
            return pool.Rent(0);

        // Fill a suffix so each new item precedes all the newer queue entries.
        // Limit the initial request for wide elements and small queues.
        T[] items = pool.Rent(Math.Min(64, Math.Max(1, 256 / Unsafe.SizeOf<T>())));
        int index = items.Length;
        try
        {
            while (!stack.IsEmpty)
            {
                if (index == 0)
                {
                    T[] previous = items;
                    // The pool may return exact sizes above its largest bucket.
                    int capacity = previous.Length;
                    if (capacity <= int.MaxValue / 2)
                        capacity *= 2;
                    else
                        for (var rest = stack; !rest.IsEmpty; rest = rest.Pop())
                            capacity = checked(capacity + 1);
                    items = pool.Rent(capacity);
                    index = items.Length - previous.Length;
                    previous.AsSpan().CopyTo(items.AsSpan(index));
                    pool.Return(previous, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
                }
                stack = stack.Pop(out T item);
                items[--index] = item;
            }
            count = items.Length - index;
            if (index != 0)
            {
                items.AsSpan(index).CopyTo(items);
                // The original suffix can overlap the prefix now owned by the caller.
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                    items.AsSpan(Math.Max(count, index)).Clear();
            }
            return items;
        }
        catch (Exception error)
        {
            pool.Return(items, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            LuminPackExceptionHelper.Rethrow(error);
            return null!;
        }
    }

    /// <summary>Validates the raw back-stack order independently of the original cached-reversal probe.</summary>
    private static class ImmutableQueueReversalStorage
    {
        internal static readonly bool Available = Check();

        /// <summary>Checks uncached and cached queues across both reference and value element layouts.</summary>
        /// <returns>Whether reversed raw stacks preserve public enumeration.</returns>
        private static bool Check()
        {
            try
            {
                if (!ImmutableQueueStorage.Available)
                    return false;
                var integers = ImmutableQueue<int>.Empty;
                var objects = ImmutableQueue<object>.Empty;
                const int sampleSize = 17;
                Span<int> integerBack = stackalloc int[sampleSize];
                Span<object> objectBack = new object[sampleSize];
                for (int index = 0; index < sampleSize; index++)
                {
                    integers = integers.Enqueue(index);
                    objects = objects.Enqueue(new object());
                    if (!Matches(integers, integerBack) || !Matches(objects, objectBack))
                        return false;
                    if (index % 3 == 2)
                    {
                        integers = integers.Dequeue();
                        objects = objects.Dequeue();
                        if (!Matches(integers, integerBack) || !Matches(objects, objectBack))
                            return false;
                    }
                }
                return Matches(ImmutableQueue<int>.Empty, integerBack);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Compares raw and cached stack orders with the public queue without modifying its membership.</summary>
        /// <typeparam name="T">The element type whose field layout is being checked.</typeparam>
        /// <param name="queue">The queue at the current enqueue/dequeue boundary.</param>
        /// <param name="reversedBack">Reusable scratch storage for at most the sample size.</param>
        /// <returns>Whether both observed traversals agree with the public sequence.</returns>
        private static bool Matches<T>(ImmutableQueue<T> queue, Span<T> reversedBack)
        {
            var front = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.Forwards);
            var back = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.Backwards);
            if (front is null || back is null)
                return false;
            int backStart = reversedBack.Length;
            foreach (T item in back)
            {
                if (backStart == 0)
                    return false;
                reversedBack[--backStart] = item;
            }

            var comparer = EqualityComparer<T>.Default;
            // SequenceEqual used the interface enumerator, which leaves the shared empty queue uncached.
            using var publicOrder = ((IEnumerable<T>)queue).GetEnumerator();
            int frontRoom = backStart;
            foreach (T item in front)
                if (frontRoom-- == 0 || !publicOrder.MoveNext() || !comparer.Equals(item, publicOrder.Current))
                    return false;
            foreach (T item in reversedBack.Slice(backStart))
                if (!publicOrder.MoveNext() || !comparer.Equals(item, publicOrder.Current))
                    return false;
            if (publicOrder.MoveNext())
                return false;

            // Public enumeration can populate the cache. Check it against the same raw back stack.
            var cached = LuminFieldLayout.Field<ImmutableStack<T>?>(queue, ImmutableQueueStorage.BackwardsReversed);
            if (cached is null)
                return back.IsEmpty;
            foreach (T item in cached)
                if (backStart == reversedBack.Length || !comparer.Equals(item, reversedBack[backStart++]))
                    return false;
            return backStart == reversedBack.Length;
        }
    }
}
