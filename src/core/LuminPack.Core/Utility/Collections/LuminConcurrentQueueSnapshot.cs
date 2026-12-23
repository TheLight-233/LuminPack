#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using LuminPack.Core;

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

    private static partial class ConcurrentQueueSegments<T>
    {
        /// <summary>Separately verifies observation so a missing accessor never disables drain or refill.</summary>
        internal static class Observation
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
            /// <returns>Whether the observations use the expected positions, item bytes and publication markers.</returns>
            private static bool Probe()
            {
                var queue = new ConcurrentQueue<T>();
                for (int i = 0; i < 28; i++)
                {
                    queue.Enqueue(default!);
                    if (!queue.TryDequeue(out _))
                        return false;
                }
                T item = default!;
                for (int i = 1; i <= 20; i++)
                {
                    Bytes(ref item).Fill((byte)i);
                    queue.Enqueue(item);
                }
                Capture(queue, out var first, out int position, out var last, out int limit);
                if (first != last || position != 28 || limit != 48 + 64)
                    return false;

                // The first snapshot freezes a partial ring. Additional items occupy two new rings.
                for (int i = 21; i <= 60; i++)
                {
                    Bytes(ref item).Fill((byte)i);
                    queue.Enqueue(item);
                }
                Capture(queue, out var segment, out int start, out var tail, out int end);
                if (segment != first || start != position || segment == tail)
                    return false;
                queue.Enqueue(default!);
                for (int i = 1; i <= 60; i++)
                {
                    Bytes(ref item).Fill((byte)i);
                    if (!queue.TryDequeue(out var value) || !Bytes(ref value).SequenceEqual(Bytes(ref item)))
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
                        Bytes(ref item).Fill((byte)++observed);
                        if (Volatile.Read(ref LuminFieldLayout.Field<int>(ref slot, Sequence)) != start + i + 1 ||
                            !Bytes(ref LuminFieldLayout.Field<T>(ref slot, Item)).SequenceEqual(Bytes(ref item)))
                            return false;
                    }
                    if (segment == tail)
                        return observed == 60;
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    start = 0;
                }
                return false;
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
                    int length = Length(segment, start, tail, end, slots.Length);
                    if ((uint)length > (uint)slots.Length || !Volatile.Read(ref LuminFieldLayout.Field<bool>(segment, Preserved)))
                        LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();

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
                            ref byte destination = ref writer.Cursor;
                            ref byte slot = ref Slot(slots, index);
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
