#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Initializes the first local queue of an unpublished bag of native scalars.</summary>
    /// <typeparam name="T">The raw scalar element type.</typeparam>
    private static class FreshBagQueue<T> where T : unmanaged
    {
        /// <summary>Whether the framework factory and the first transition match a normal Add.</summary>
        internal static readonly bool Available;

        /// <summary>Verifies the initial state, thread registration, first transition and reuse after removal.</summary>
        static FreshBagQueue()
        {
            if (!ConcurrentBagSizing<T>.Available)
                return;
            try
            {
                var bag = new ConcurrentBag<T>();
                object queue = Create(bag);
                if (Transitions(bag) != 0 || !IsInitial(bag, queue))
                    return;
                bag.Add(default);
                if (Transitions(bag) != 1 || !ReferenceEquals(queue, LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Queues)) ||
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) != 1 ||
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.TailIndex) != 1 || !bag.TryTake(out _))
                    return;
                bag.Add(default);
                Available = Transitions(bag) == 2 && bag.Count == 1 && bag.TryTake(out _);
            }
            catch
            {
                // A missing accessor leaves the normal Add and frozen tail transfer available.
            }
        }

        /// <summary>Asks the framework to create and register the first queue under its global lock.</summary>
        /// <param name="bag">A fresh framework bag without any previous local lookup.</param>
        /// <returns>The work queue registered to the current thread.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "CreateWorkStealingQueueForCurrentThread")]
        [return: UnsafeAccessorType("System.Collections.Concurrent.ConcurrentBag`1+WorkStealingQueue[[!0]], System.Collections.Concurrent")]
        private static extern object Create(ConcurrentBag<T> bag);

        /// <summary>Gets the counter observed by stealers when queues become nonempty.</summary>
        /// <param name="bag">The unpublished bag.</param>
        /// <returns>The framework's transition counter.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_emptyToNonEmptyListTransitionCount")]
        private static extern ref long Transitions(ConcurrentBag<T> bag);

        /// <summary>Checks that only the calling thread owns the new, empty queue.</summary>
        /// <param name="bag">The new bag with its first queue registered.</param>
        /// <param name="queue">The newly created local queue.</param>
        /// <returns>Whether the queue is ready for its first insertion.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsInitial(ConcurrentBag<T> bag, object queue) =>
            ReferenceEquals(queue, LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Queues)) &&
            LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next) is null &&
            LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.OwnerThread) == Environment.CurrentManagedThreadId &&
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex) == 0 &&
            LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.TailIndex) == 0 &&
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) == 0 &&
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Steal) == 0;

        /// <summary>Publishes a single initial transition under both locks and releases the tail last.</summary>
        /// <param name="bag">An unpublished bag created by the raw reader.</param>
        /// <param name="count">The checked positive count below the ring growth limit.</param>
        /// <param name="source">The validated contiguous input.</param>
        /// <param name="bytes">The checked payload width.</param>
        /// <returns>True after the completed copy, or false while the bag is still empty.</returns>
        internal static bool TryFill(ConcurrentBag<T> bag, int count, ref byte source, int bytes)
        {
            object queue = Create(bag);
            object gate = LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Gate);
            Monitor.Enter(gate);
            try
            {
                ref bool frozen = ref LuminFieldLayout.Field<bool>(queue, ConcurrentBagStorage<T>.Frozen);
                if (Volatile.Read(ref frozen))
                    return false;
                Monitor.Enter(queue);
                try
                {
                    Volatile.Write(ref frozen, true);
                    Interlocked.MemoryBarrier();
                    if (Volatile.Read(ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Operation)) != 0 ||
                        !IsInitial(bag, queue) || Transitions(bag) != 0)
                        return false;
                    ref var array = ref LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
                    ref int mask = ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
                    if (array.Length != ConcurrentBagSizing<T>.InitialCapacity || mask != array.Length - 1)
                        return false;

                    // The framework leaves one spare slot, even at an exact power of two.
                    if (count > mask)
                    {
                        // Only the initialized prefix is published. The private spare slots are outside the ring's live range.
                        int capacity = (int)BitOperations.RoundUpToPowerOf2((uint)count + 1);
                        array = LuminPackMarshal.AllocateUninitializedArray<T>(capacity);
                        mask = array.Length - 1;
                    }
                    ref byte first = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
                    LuminPackMarshal.CopyCollectionPayload(ref first, ref source, (uint)bytes);
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) = count;
                    Interlocked.Increment(ref Transitions(bag));
                    Volatile.Write(ref LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.TailIndex), count);
                    return true;
                }
                finally
                {
                    Volatile.Write(ref frozen, false);
                    Monitor.Exit(queue);
                }
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }
    }
}
#endif
