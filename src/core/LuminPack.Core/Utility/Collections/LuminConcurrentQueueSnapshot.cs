#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Writes the raw items in one framework queue observation after the caller reserved its count.</summary>
    /// <typeparam name="T">The callback-free native element contract selected by the generator.</typeparam>
    /// <param name="writer">The original operation state at the first item.</param>
    /// <param name="queue">The queue selected for enumeration.</param>
    /// <param name="count">The number of written items for the caller's count backpatch, or zero on fallback.</param>
    /// <returns>True after writing the captured items, or false before observing the queue or changing output.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryWriteConcurrentQueueItems<T>(ref LuminPackWriter writer, ConcurrentQueue<T> queue, out int count)
        where T : unmanaged
    {
        count = 0;
        if (Unsafe.SizeOf<T>() > 32 || queue is null || queue.GetType() != typeof(ConcurrentQueue<T>) ||
            !ConcurrentQueueSegments<T>.Observation.Available)
            return false;
        count = ConcurrentQueueSegments<T>.Observation.Write(ref writer, queue);
        return true;
    }

    /// <summary>Allocates a counted native record from one preserved queue observation.</summary>
    /// <typeparam name="T">The callback-free raw scalar selected by the generator.</typeparam>
    /// <param name="queue">The queue captured in enumeration order.</param>
    /// <returns>The complete record, or null before any observation for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? TryAllocateQueueRecord<T>(ConcurrentQueue<T>? queue) where T : unmanaged =>
        Unsafe.SizeOf<T>() <= 32 && queue is not null && queue.GetType() == typeof(ConcurrentQueue<T>) &&
            ConcurrentQueueSegments<T>.Observation.Available
                ? ConcurrentQueueSegments<T>.Observation.Allocate(queue)
                : null;

    /// <summary>Writes one queue observation for a blocking collection with a known producer.</summary>
    /// <typeparam name="T">The callback-free native element type.</typeparam>
    /// <param name="writer">The caller's writer immediately after its count reservation.</param>
    /// <param name="collection">The blocking collection selected for enumeration.</param>
    /// <param name="count">The observed count to backpatch on success.</param>
    /// <returns>False before observing the producer or writing any items if enumeration is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryWriteBlockingQueueItems<T>(ref LuminPackWriter writer, BlockingCollection<T> collection, out int count)
        where T : unmanaged
    {
        count = 0;
        return BlockingQueue<T>.Get(collection) is { } queue && TryWriteConcurrentQueueItems(ref writer, queue, out count);
    }

    /// <summary>Allocates a counted blocking collection record from a single queue observation.</summary>
    /// <typeparam name="T">The callback-free native element type.</typeparam>
    /// <param name="collection">The blocking collection selected for enumeration.</param>
    /// <returns>The complete record or null for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocateBlockingRecord<T>(BlockingCollection<T>? collection) where T : unmanaged =>
        BlockingQueue<T>.Get(collection) is { } queue ? TryAllocateQueueRecord(queue) : null;

    /// <summary>Encodes a single observation of a string queue with the UTF-16 length profile.</summary>
    /// <param name="queue">The source queue.</param>
    /// <returns>The complete record or null before any observation for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocateStringQueueRecord(ConcurrentQueue<string?>? queue)
    {
        if (queue is null || queue.GetType() != typeof(ConcurrentQueue<string?>) ||
            !ConcurrentQueueSegments<string?>.Observation.Available)
            return null;

        return ConcurrentQueueSegments<string?>.Observation.AllocateStrings(queue);
    }

    /// <summary>Encodes one preserved queue of strings inside a blocking collection.</summary>
    /// <param name="collection">The source blocking collection.</param>
    /// <returns>The record or null before observing a custom producer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocateStringBlockingRecord(BlockingCollection<string?>? collection) =>
        TryAllocateStringQueueRecord(BlockingQueue<string?>.Get(collection));

    /// <summary>Checks the producer field separately from the concurrent queue layout.</summary>
    /// <typeparam name="T">The element selected by the generator.</typeparam>
    private static class BlockingQueue<T>
    {
        private static readonly int Producer = Probe();

        /// <summary>Checks the closed field type, its offset and a real wrapper's producer identity.</summary>
        /// <returns>The verified field offset, or a negative value for public enumeration.</returns>
        private static int Probe()
        {
            if (Unsafe.SizeOf<T>() > 32 || !ConcurrentQueueSegments<T>.Observation.Available)
                return LuminFieldLayout.Unavailable;
            try
            {
                var owner = typeof(BlockingCollection<T>);
                if (LuminFieldLayout.FieldType(owner, "_collection") != typeof(IProducerConsumerCollection<T>))
                    return LuminFieldLayout.Unavailable;

                var producer = new ConcurrentQueue<T>();
                int offset = LuminFieldLayout.ObjectField(owner, "_collection", producer);
                if (offset >= 0)
                {
                    using var wrapper = new BlockingCollection<T>(producer);
                    if (ReferenceEquals(producer, LuminFieldLayout.Field<IProducerConsumerCollection<T>>(wrapper, offset)))
                        return offset;
                }
            }
            catch
            {
                // Unknown runtimes keep the original enumerator.
            }
            return LuminFieldLayout.Unavailable;
        }

        /// <summary>Checks disposal and selects only the original framework producer.</summary>
        /// <param name="collection">The source collection, or null for the null marker.</param>
        /// <returns>The candidate queue for the exact-type observation guard.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ConcurrentQueue<T>? Get(BlockingCollection<T>? collection)
        {
            if (collection is null || collection.GetType() != typeof(BlockingCollection<T>) || Producer < 0)
                return null;

            // The public enumerator checks disposal before it asks the producer for a snapshot.
            _ = collection.BoundedCapacity;
            return LuminFieldLayout.Field<IProducerConsumerCollection<T>>(collection, Producer) as ConcurrentQueue<T>;
        }
    }

    private static partial class ConcurrentQueueSegments<T>
    {
        /// <summary>Separately verifies observation so a missing accessor never disables drain or refill.</summary>
        internal static partial class Observation
        {
            /// <summary>Uses shorter groups for wide elements to limit register pressure.</summary>
            private static int GroupSize => Unsafe.SizeOf<T>() <= 8 ? 8 : 4;
            private const string SegmentRef = "System.Collections.Concurrent.ConcurrentQueueSegment`1[[!0]]&, System.Private.CoreLib";
            private static readonly int Next;

            /// <summary>Whether the runtime passed the layout and observation checks for this element.</summary>
            internal static readonly bool Available;

            /// <summary>Checks the stock framework method and the link between the already verified segments.</summary>
            static Observation()
            {
                if (!RuntimeFeature.IsDynamicCodeCompiled || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ||
                    Environment.Version is not { Major: 10 or 11, Minor: 0 } || !ConcurrentQueueSegments<T>.Available)
                    return;
                try
                {
                    var segment = LuminFieldLayout.FieldType(typeof(ConcurrentQueue<T>), "_head");
                    if (segment is null || LuminFieldLayout.FieldType(segment, "_nextSegment") != segment)
                        return;
                    Next = LuminFieldLayout.ObjectField(segment, "_nextSegment");
                    if (Next >= 0)
                        Available = Probe();
                }
                catch
                {
                    // Other framework implementations keep their public enumerator.
                }
            }

            /// <summary>Captures the same preserved segments and positions as the public enumerator.</summary>
            /// <param name="queue">The exact framework queue.</param>
            /// <param name="head">The first preserved segment.</param>
            /// <param name="start">The first occupied position in the head.</param>
            /// <param name="tail">The final preserved segment.</param>
            /// <param name="end">The frozen tail position, including the enqueue freeze offset.</param>
            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SnapForObservation")]
            private static extern void Capture(ConcurrentQueue<T> queue, [UnsafeAccessorType(SegmentRef)] out object head,
                out int start, [UnsafeAccessorType(SegmentRef)] out object tail, out int end);

            /// <summary>Checks a wrapped partial segment, a grown queue and preservation after removal and clear.</summary>
            /// <returns>Whether the observations use the expected positions, item bytes or identities, and publication markers.</returns>
            private static bool Probe()
            {
                var queue = new ConcurrentQueue<T>();
                for (int i = 0; i < 28; i++)
                {
                    queue.Enqueue(default!);
                    if (!queue.TryDequeue(out _))
                        return false;
                }
                T[]? references = null;
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                {
                    if (typeof(T).IsValueType)
                        return false;
                    references = new T[60];
                    if (typeof(T) == typeof(string) || typeof(T) == typeof(object))
                    {
                        for (int i = 0; i < references.Length; i++)
                            references[i] = (T)(object)new string((char)(i + 1), 1);
                    }
                    else if (!ConcurrentQueueSegments<object>.Observation.Available ||
                        Next != ConcurrentQueueSegments<object>.Observation.Next)
                    {
                        // The segment probe already checked every other offset against the object layout.
                        // Verify identity with object sentinels and exercise the closed accessor with nulls.
                        return false;
                    }
                }
                for (int i = 1; i <= 20; i++)
                    queue.Enqueue(Sample(i));
                Capture(queue, out var first, out int position, out var last, out int limit);
                if (first != last || position != 28 || limit != 48 + 64)
                    return false;

                // The first snapshot freezes a partial ring. Additional items occupy two new rings.
                for (int i = 21; i <= 60; i++)
                    queue.Enqueue(Sample(i));
                Capture(queue, out var segment, out int start, out var tail, out int end);
                if (segment != first || start != position || segment == tail)
                    return false;
                queue.Enqueue(default!);
                for (int i = 1; i <= 60; i++)
                {
                    if (!queue.TryDequeue(out var value) || !Matches(ref value, i))
                        return false;
                }
                queue.Clear();
                int observed = 0;
                for (int part = 0; part < 3; part++)
                {
                    var slots = LuminFieldLayout.Field<Array>(segment, Slots);
                    int length = Length(segment, start, tail, end, slots.Length);
                    if (length != (part == 0 ? 20 : part == 1 ? 32 : 8) ||
                        !Volatile.Read(ref LuminFieldLayout.Field<bool>(segment, Preserved)))
                        return false;
                    for (int i = 0; i < length; i++)
                    {
                        int index = (start + i) & (slots.Length - 1);
                        ref byte slot = ref Slot(slots, index);
                        if (Volatile.Read(ref LuminFieldLayout.Field<int>(ref slot, Sequence)) != start + i + 1 ||
                            !Matches(ref LuminFieldLayout.Field<T>(ref slot, Item), ++observed))
                            return false;
                    }
                    if (segment == tail)
                        return observed == 60;
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    start = 0;
                }
                return false;

                T Sample(int index)
                {
                    if (references is not null)
                        return references[index - 1];
                    T item = default!;
                    Bytes(ref item).Fill((byte)index);
                    return item;
                }

                bool Matches(ref T value, int index)
                {
                    if (references is not null)
                        return ReferenceEquals(value, references[index - 1]);
                    T expected = Sample(index);
                    return Bytes(ref value).SequenceEqual(Bytes(ref expected));
                }
            }

            /// <summary>Gets the observed length, including a possible wrap of the signed position counters.</summary>
            /// <param name="segment">The current preserved segment.</param>
            /// <param name="start">The first position of this segment in the snapshot.</param>
            /// <param name="tail">The captured final segment.</param>
            /// <param name="end">The captured frozen end of the final segment.</param>
            /// <param name="capacity">The ring capacity.</param>
            /// <returns>The position difference after removing the framework's freeze offset.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int Length(object segment, int start, object tail, int end, int capacity)
            {
                int limit = segment == tail ? end : Volatile.Read(ref LuminFieldLayout.Field<int>(
                    ref LuminFieldLayout.Field<byte>(segment, Positions), PositionTail));
                return unchecked(limit - 2 * capacity - start);
            }

            /// <summary>Rejects a changed ring shape or an unpreserved segment before accessing its slots.</summary>
            /// <param name="segment">The current preserved segment.</param>
            /// <param name="start">The first logical position in this segment.</param>
            /// <param name="tail">The final segment captured by the observation.</param>
            /// <param name="end">The final frozen tail position.</param>
            /// <param name="capacity">The available slots in the segment.</param>
            /// <returns>The number of occupied slots in this segment.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int CheckedLength(object segment, int start, object tail, int end, int capacity)
            {
                int length = Length(segment, start, tail, end, capacity);
                if ((uint)length > (uint)capacity || !Volatile.Read(ref LuminFieldLayout.Field<bool>(segment, Preserved)))
                    LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();
                return length;
            }

            /// <summary>Measures the remaining preserved rings without reading the live queue again.</summary>
            /// <param name="segment">The first segment, already counted.</param>
            /// <param name="tail">The last segment of the observation.</param>
            /// <param name="end">The frozen position in the last ring.</param>
            /// <param name="count">The length of the first ring.</param>
            /// <returns>The total element count of the observation.</returns>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private static int CountSegments(object segment, object tail, int end, int count)
            {
                do
                {
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    int capacity = LuminFieldLayout.Field<Array>(segment, Slots).Length;
                    count = checked(count + CheckedLength(segment, 0, tail, end, capacity));
                } while (segment != tail);
                return count;
            }

            /// <summary>Encodes one observation in bounded batches of acquired references.</summary>
            /// <param name="queue">The exact queue of strings.</param>
            /// <returns>The complete record or null before observing an unsupported element type.</returns>
            internal static byte[]? AllocateStrings(ConcurrentQueue<T> queue)
            {
                if (typeof(T) != typeof(string))
                    return null;

                Capture(queue, out object segment, out int start, out object tail, out int end);
                StringSnapshot local = default;
                Span<string?> items = local;
                int filled = 0, count = 0, header = 0;
                int stride = Stride, sequenceOffset = Sequence, itemOffset = Item;
                LuminBufferWriter? owner = null;
                LuminPackWriter writer = default;
                try
                {
                    while (true)
                    {
                        var slots = LuminFieldLayout.Field<Array>(segment, Slots);
                        int length = CheckedLength(segment, start, tail, end, slots.Length);
                        count = checked(count + length);
                        int mask = slots.Length - 1;
                        ref byte first = ref MemoryMarshal.GetArrayDataReference(slots);
                        while (length != 0)
                        {
                            if (filled == items.Length)
                            {
                                if (owner == null)
                                {
                                    owner = LuminBufferWriterPool.Rent();
                                    writer = new LuminPackWriter(owner);
                                    header = writer.BeginCollection();
                                }
                                writer.WriteStrings<LuminPackUtf16LengthOptions>(items);
                                filled = 0;
                            }
                            int run = Math.Min(length, items.Length - filled);
                            var target = items.Slice(filled, run);
                            for (int i = 0; i < run; i++)
                            {
                                int position = unchecked(start + i);
                                ref byte slot = ref QueueSlot(ref first, position & mask, stride);
                                ref int sequence = ref LuminFieldLayout.Field<int>(ref slot, sequenceOffset);
                                if (Volatile.Read(ref sequence) != unchecked(position + 1))
                                    WaitForPublication(ref sequence, position & mask, mask);
                                target[i] = LuminFieldLayout.Field<string?>(ref slot, itemOffset);
                            }
                            start = unchecked(start + run);
                            length -= run;
                            filled += run;
                        }
                        if (segment == tail)
                            break;
                        segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                        start = 0;
                    }
                    if (owner == null)
                        return filled == 0 ? new byte[sizeof(int)] : LuminPackWriter.AllocateStringRun(items.Slice(0, filled));

                    writer.WriteStrings<LuminPackUtf16LengthOptions>(items.Slice(0, filled));
                    writer.EndCollection(header, count);
                    writer.CheckBuffer();
                    var result = LuminPackMarshal.AllocateUninitializedArray<byte>(writer.CurrentIndex);
                    writer.GetSpan().CopyTo(result);
                    return result;
                }
                finally
                {
                    if (owner != null)
                        LuminBufferWriterPool.Return(owner);
                }
            }

            /// <summary>Writes complete runs to a single exact array using the same acquired slots as the writer.</summary>
            /// <param name="queue">The exact framework queue on a verified runtime.</param>
            /// <returns>The complete count and native payload.</returns>
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static byte[] Allocate(ConcurrentQueue<T> queue)
            {
                Capture(queue, out object segment, out int start, out object tail, out int end);
                var slots = LuminFieldLayout.Field<Array>(segment, Slots);
                int length = CheckedLength(segment, start, tail, end, slots.Length);
                int count = segment == tail ? length : CountSegments(segment, tail, end, length);
                var record = LuminPackMarshal.AllocateUninitializedArray<byte>(checked(sizeof(int) + count * Unsafe.SizeOf<T>()));
                ref byte first = ref MemoryMarshal.GetArrayDataReference(record);
                Unsafe.WriteUnaligned(ref first, count);
                ref byte target = ref Unsafe.Add(ref first, sizeof(int));
                int remaining = count;
                while (true)
                {
                    remaining -= length;
                    int mask = slots.Length - 1;
                    while (length > 0)
                    {
                        int index = start & mask;
                        int run = Math.Min(length, slots.Length - index);
                        CopyRun(ref target, ref Slot(slots, index), start, mask, run);
                        target = ref Unsafe.Add(ref target, run * Unsafe.SizeOf<T>());
                        length -= run;
                        start = unchecked(start + run);
                    }
                    if (segment == tail)
                    {
                        if (remaining != 0)
                            LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();
                        return record;
                    }
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    slots = LuminFieldLayout.Field<Array>(segment, Slots);
                    start = 0;
                    length = CheckedLength(segment, start, tail, end, slots.Length);
                    if (length > remaining)
                        LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();
                }
            }

            /// <summary>Acquires and copies a contiguous run bounded by both the input ring and the output.</summary>
            /// <param name="destination">The start of the reserved output.</param>
            /// <param name="slot">The first slot of the run.</param>
            /// <param name="start">The initial logical position before masking.</param>
            /// <param name="mask">The ring capacity minus one.</param>
            /// <param name="run">The proven number of contiguous items.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void CopyRun(ref byte destination, ref byte slot, int start, int mask, int run)
            {
                int offset = 0;
                // A claimed position can still be waiting for its producer. Combine the
                // differences only after every publication marker has been acquired.
                for (; offset <= run - GroupSize; offset += GroupSize)
                {
                    int position = unchecked(start + offset);
                    int missing = Check(ref slot, position, 0) | Check(ref slot, position, 1) |
                        Check(ref slot, position, 2) | Check(ref slot, position, 3);
                    if (GroupSize == 8)
                        missing |= Check(ref slot, position, 4) | Check(ref slot, position, 5) |
                            Check(ref slot, position, 6) | Check(ref slot, position, 7);
                    if (missing != 0)
                        WaitForGroup(ref slot, position, mask);
                    CopyItem(ref destination, ref slot, 0);
                    CopyItem(ref destination, ref slot, 1);
                    CopyItem(ref destination, ref slot, 2);
                    CopyItem(ref destination, ref slot, 3);
                    if (GroupSize == 8)
                    {
                        CopyItem(ref destination, ref slot, 4);
                        CopyItem(ref destination, ref slot, 5);
                        CopyItem(ref destination, ref slot, 6);
                        CopyItem(ref destination, ref slot, 7);
                    }
                    slot = ref Unsafe.Add(ref slot, GroupSize * Stride);
                    destination = ref Unsafe.Add(ref destination, GroupSize * Unsafe.SizeOf<T>());
                }
                for (; offset < run; offset++)
                {
                    T value = Read(ref slot, unchecked(start + offset), mask);
                    LuminPackWriter.Write(ref destination, in value);
                    slot = ref Unsafe.Add(ref slot, Stride);
                    destination = ref Unsafe.Add(ref destination, Unsafe.SizeOf<T>());
                }
            }

            /// <summary>Writes a single observation without recapturing on a writer growth boundary.</summary>
            /// <param name="writer">The operation state after the reserved count.</param>
            /// <param name="queue">The exact queue on a verified runtime.</param>
            /// <returns>The number of observed elements.</returns>
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static int Write(ref LuminPackWriter writer, ConcurrentQueue<T> queue)
            {
                Capture(queue, out object segment, out int start, out object tail, out int end);
                int count = 0;
                while (true)
                {
                    var slots = LuminFieldLayout.Field<Array>(segment, Slots);
                    int length = CheckedLength(segment, start, tail, end, slots.Length);

                    count = checked(count + length);
                    int mask = slots.Length - 1;
                    while (length > 0)
                    {
                        int index = start & mask;
                        int run = Math.Min(Math.Min(length, slots.Length - index), writer.RecordRoom() / Unsafe.SizeOf<T>());
                        if (run <= 0)
                        {
                            // Match MoveNext before CheckBuffer and reacquire the cursor after a possible growth.
                            T value = Read(ref Slot(slots, index), start, mask);
                            writer.CheckBuffer();
                            writer.EnsureAdditionalCapacity(Unsafe.SizeOf<T>());
                            LuminPackWriter.Write(ref writer.Cursor, in value);
                            writer.Advance(Unsafe.SizeOf<T>());
                            run = 1;
                        }
                        else
                        {
                            CopyRun(ref writer.Cursor, ref Slot(slots, index), start, mask, run);
                            writer.CompleteRun(run * Unsafe.SizeOf<T>());
                        }
                        length -= run;
                        start = unchecked(start + run);
                    }
                    if (segment == tail)
                        return count;
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    start = 0;
                }
            }

            /// <summary>Checks a publication marker against its full position before copying any group item.</summary>
            /// <param name="slot">The first slot of the contiguous group.</param>
            /// <param name="position">The first logical position before masking.</param>
            /// <param name="offset">The slot within the group.</param>
            /// <returns>Zero for a published position, or differing bits that require the framework wait.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int Check(ref byte slot, int position, int offset) =>
                Volatile.Read(ref LuminFieldLayout.Field<int>(ref Unsafe.Add(ref slot, offset * Stride), Sequence)) ^ unchecked(position + offset + 1);

            /// <summary>Acquires all pending group publications in observation order.</summary>
            /// <param name="slot">The first preserved group slot.</param>
            /// <param name="position">The first logical position before masking.</param>
            /// <param name="mask">The ring capacity minus one.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void WaitForGroup(ref byte slot, int position, int mask)
            {
                for (int i = 0; i < GroupSize; i++)
                    WaitForPublication(ref LuminFieldLayout.Field<int>(ref Unsafe.Add(ref slot, i * Stride), Sequence), unchecked(position + i) & mask, mask);
            }

            /// <summary>Copies a single acquired item at a constant offset inside the validated run.</summary>
            /// <param name="destination">The output group start.</param>
            /// <param name="slot">The input group start.</param>
            /// <param name="offset">The item index inside this group.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void CopyItem(ref byte destination, ref byte slot, int offset)
            {
                T value = LuminFieldLayout.Field<T>(ref Unsafe.Add(ref slot, offset * Stride), Item);
                LuminPackWriter.Write(ref Unsafe.Add(ref destination, offset * Unsafe.SizeOf<T>()), in value);
            }

            /// <summary>Acquires a slot's publication marker before reading the preserved element.</summary>
            /// <param name="slot">The preserved slot at the masked position.</param>
            /// <param name="position">The position before masking.</param>
            /// <param name="mask">The ring capacity minus one.</param>
            /// <returns>The complete published value.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static T Read(ref byte slot, int position, int mask)
            {
                ref int sequence = ref LuminFieldLayout.Field<int>(ref slot, Sequence);
                if (Volatile.Read(ref sequence) != unchecked(position + 1))
                    WaitForPublication(ref sequence, position & mask, mask);
                return LuminFieldLayout.Field<T>(ref slot, Item);
            }

            /// <summary>Waits for the producer that already claimed the observed slot, as framework enumeration does.</summary>
            /// <param name="sequence">The publication marker of the preserved slot.</param>
            /// <param name="index">The masked ring index.</param>
            /// <param name="mask">The ring capacity minus one.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void WaitForPublication(ref int sequence, int index, int mask)
            {
                var wait = new SpinWait();
                while ((unchecked(Volatile.Read(ref sequence) - 1) & mask) != index)
                    wait.SpinOnce();
            }
        }
    }
}
#endif
