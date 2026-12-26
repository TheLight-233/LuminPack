#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Presizes the first local work queue without changing its indices, counts, or item.</summary>
    /// <typeparam name="T">The original bag element type.</typeparam>
    /// <param name="bag">The exact fresh bag after the first ordinary Add.</param>
    /// <param name="count">The total successfully decoded item count.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void PresizeFreshConcurrentBag<T>(ConcurrentBag<T> bag, int count)
    {
        if (count is < 64 or > 4096 || bag.GetType() != typeof(ConcurrentBag<T>) || !ConcurrentBagSizing<T>.Available)
            return;

        using var frozen = new FrozenBag<T>(bag);
        if (!TryGetFirstBagQueue(in frozen, out object queue))
            return;

        ref T[] array = ref LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
        ref int mask = ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
        // The framework grows on occupancy equal to its mask, leaving a spare slot.
        int capacity = (int)BitOperations.RoundUpToPowerOf2((uint)count + 1);
        if (array.Length != ConcurrentBagSizing<T>.InitialCapacity || mask != array.Length - 1 || capacity <= array.Length * 2)
            return;

        var sized = new T[capacity];
        sized[0] = array[0];
        array = sized;
        mask = capacity - 1;
    }

    /// <summary>Validates the sole local owner immediately after the first ordinary Add.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="frozen">The destination with all work queues frozen.</param>
    /// <param name="queue">The validated queue on success.</param>
    /// <returns>Whether the initial item and counters are intact.</returns>
    private static bool TryGetFirstBagQueue<T>(in FrozenBag<T> frozen, out object queue)
    {
        queue = frozen.Head!;
        if (queue is null || frozen.Count != 1 ||
            LuminFieldLayout.Field<object?>(queue, ConcurrentBagStorage<T>.Next) is not null ||
            LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.OwnerThread) != Environment.CurrentManagedThreadId ||
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex) != 0 ||
            LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.TailIndex) != 1 ||
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) != 1 ||
            LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Steal) != 0)
            return false;
        return true;
    }

    /// <summary>Appends a fully staged tail to a fresh or cleared local queue after one ordinary Add.</summary>
    /// <typeparam name="T">The staged element type.</typeparam>
    /// <param name="bag">The exact destination that received the first element.</param>
    /// <param name="staged">The complete decoded block, including the already inserted first element.</param>
    /// <param name="count">The number of decoded elements in the array.</param>
    /// <returns>True after publishing the remaining elements, or false without modifying the queue.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryAppendStagedBag<T>(ConcurrentBag<T> bag, T[] staged, int count)
    {
        if (count < 2 || (uint)count >= 1U << 30 || count > staged.Length ||
            bag.GetType() != typeof(ConcurrentBag<T>) || !ConcurrentBagSizing<T>.Available)
            return false;

        return TryAppendBagTail(bag, new ReadOnlySpan<T>(staged, 0, count));
    }

    /// <summary>Builds a new bag from a validated raw block without staging a second copy.</summary>
    /// <typeparam name="T">The callback-free scalar element.</typeparam>
    /// <param name="reader">The input at the first item.</param>
    /// <param name="count">The element count from the collection header.</param>
    /// <returns>A complete bag, or null without consuming input when the normal path is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ConcurrentBag<T>? TryReadRawConcurrentBag<T>(
        scoped ref global::LuminPack.Core.LuminPackReader reader, int count)
        where T : unmanaged
    {
        if (count < 1 || (uint)count >= 1U << 30 || !ConcurrentBagSizing<T>.Available)
            return null;
        int bytes = checked(count * Unsafe.SizeOf<T>());
        reader.EnsureReadable(bytes);
        var bag = new ConcurrentBag<T>();
        if (!FreshBagQueue<T>.Available || !FreshBagQueue<T>.TryFill(bag, count, ref reader.CurrentReference, bytes))
        {
            var items = MemoryMarshal.Cast<byte, T>(MemoryMarshal.CreateReadOnlySpan(ref reader.CurrentReference, bytes));
            bag.Add(items[0]);
            if (count > 1 && !TryAppendBagTail(bag, items))
                for (int i = 1; i < count; i++)
                    bag.Add(items[i]);
        }
        reader.Advance(bytes);
        return bag;
    }

    /// <summary>Appends the complete tail after one ordinary Add under the normal queue freeze.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="bag">The exact bag after its first add.</param>
    /// <param name="staged">The complete validated input, including the first element.</param>
    /// <returns>Whether the entire tail has been published.</returns>
    private static bool TryAppendBagTail<T>(ConcurrentBag<T> bag, ReadOnlySpan<T> staged)
    {
        int count = staged.Length;
        using var frozen = new FrozenBag<T>(bag);
        if (!TryGetFirstBagQueue(in frozen, out object queue))
            return false;

        ref T[] array = ref LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array);
        ref int mask = ref LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask);
        if (array.Length < ConcurrentBagSizing<T>.InitialCapacity || mask != array.Length - 1 || (mask & array.Length) != 0)
            return false;

        // The ordinary Add already published the only empty-to-nonempty transition.
        // Match the framework growth boundary and leave one spare slot for the owner.
        T[] target = array;
        if (count > mask)
        {
            target = new T[BitOperations.RoundUpToPowerOf2((uint)count + 1)];
            target[0] = array[0];
        }
        staged.Slice(1).CopyTo(target.AsSpan(1));
        if (!ReferenceEquals(target, array))
        {
            array = target;
            mask = target.Length - 1;
        }
        LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.AddTake) = count;
        global::System.Threading.Volatile.Write(ref LuminFieldLayout.Field<int>(queue, ConcurrentBagSizing<T>.TailIndex), count);
        return true;
    }

    /// <summary>Recognizes the addressable fields and the growth rule of a real local queue.</summary>
    /// <typeparam name="T">The original bag element type.</typeparam>
    private static class ConcurrentBagSizing<T>
    {
        internal static readonly int OwnerThread, TailIndex, InitialCapacity;
        internal static readonly bool Available;

        /// <summary>Probes the local queue layout and verifies its growth threshold.</summary>
        static ConcurrentBagSizing()
        {
            if (!RuntimeFeature.IsDynamicCodeCompiled || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ||
                Environment.Version is not { Major: 10 or 11, Minor: 0 } || !ConcurrentBagStorage<T>.Available)
                return;

            try
            {
                var queueType = LuminFieldLayout.Find(typeof(ConcurrentBag<T>), "_workStealingQueues")?.FieldType;
                if (LuminFieldLayout.Find(queueType, "_tailIndex")?.FieldType != typeof(int) ||
                    LuminFieldLayout.Find(queueType, "_ownerThreadId")?.FieldType != typeof(int) ||
                    LuminFieldLayout.Find(queueType, "_array") is not { IsInitOnly: false } ||
                    LuminFieldLayout.Find(queueType, "_mask") is not { IsInitOnly: false })
                    return;
                TailIndex = LuminFieldLayout.ObjectField(queueType, "_tailIndex");
                OwnerThread = LuminFieldLayout.ObjectField(queueType, "_ownerThreadId");
                if ((TailIndex | OwnerThread) < 0)
                    return;

                var bag = new ConcurrentBag<T>();
                bag.Add(default!);
                var queue = LuminFieldLayout.Field<object>(bag, ConcurrentBagStorage<T>.Queues);
                InitialCapacity = LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array).Length;
                if (InitialCapacity != 32 ||
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask) != InitialCapacity - 1 ||
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex) != 0 ||
                    LuminFieldLayout.Field<int>(queue, TailIndex) != 1 ||
                    LuminFieldLayout.Field<int>(queue, OwnerThread) != Environment.CurrentManagedThreadId)
                    return;

                for (int count = 1; count < InitialCapacity; count++)
                    bag.Add(default!);
                Available = LuminFieldLayout.Field<T[]>(queue, ConcurrentBagStorage<T>.Array).Length == InitialCapacity * 2 &&
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.Mask) == InitialCapacity * 2 - 1 &&
                    LuminFieldLayout.Field<int>(queue, ConcurrentBagStorage<T>.HeadIndex) == 0 &&
                    LuminFieldLayout.Field<int>(queue, TailIndex) == InitialCapacity && bag.Count == InitialCapacity;
            }
            catch { }
        }
    }
}
#endif
