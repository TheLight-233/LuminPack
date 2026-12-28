#if !NETSTANDARD2_1
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using LuminPack.Core;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Writes fixed heap pairs in their public enumeration order into one proven binary window.</summary>
    /// <typeparam name="TElement">The reference-free element.</typeparam>
    /// <typeparam name="TPriority">The reference-free priority.</typeparam>
    /// <param name="writer">The writer at the collection header.</param>
    /// <param name="queue">The source queue.</param>
    /// <returns>Whether the complete collection was written.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWritePriorityQueueStorage<TElement, TPriority>(scoped ref LuminPackWriter writer, PriorityQueue<TElement, TPriority> queue)
        where TElement : unmanaged where TPriority : unmanaged
    {
        int elementBytes = Unsafe.SizeOf<TElement>();
        int pairBytes = elementBytes + Unsafe.SizeOf<TPriority>();
        if (queue.GetType() != typeof(PriorityQueue<TElement, TPriority>) ||
            writer.RecordRoom() < sizeof(int) + (long)queue.Count * pairBytes ||
            !TryGetPriorityQueueTraversal(queue, out var nodes, out int version))
            return false;
        long payloadBytes = (long)nodes.Length * pairBytes;
        if (writer.RecordRoom() < sizeof(int) + payloadBytes)
            return false;
        var storage = MemoryMarshal.AsBytes(nodes);
        if (storage.Overlaps(writer.Buffer))
            return false;
        int header = writer.BeginCollection();
        if (!nodes.IsEmpty)
        {
            ref byte output = ref writer.Cursor;
            if (PriorityQueuePairLayout<TElement, TPriority>.Packed)
            {
                LuminPackMarshal.CopyBlockUnaligned(ref output, ref MemoryMarshal.GetReference(storage), (uint)storage.Length);
            }
            else
            {
                ref var first = ref MemoryMarshal.GetReference(nodes);
                int index = 0;
                do
                {
                    ref readonly var node = ref Unsafe.Add(ref first, (nint)(uint)index);
                    LuminPackWriter.Write(ref output, in node.Element);
                    LuminPackWriter.Write(ref Unsafe.Add(ref output, (nint)(uint)elementBytes), in node.Priority);
                    output = ref Unsafe.Add(ref output, (nint)(uint)pairBytes);
                } while (++index < nodes.Length);
            }
        }
        writer.CompleteRun((int)payloadBytes);
        CheckPriorityQueueTraversalVersion(queue, version);
        writer.EndCollection(header, nodes.Length);
        return true;
    }

    /// <summary>Copies the count and a packed heap snapshot into the final binary output array.</summary>
    /// <typeparam name="TElement">The supported raw integer element type.</typeparam>
    /// <typeparam name="TPriority">The supported raw integer priority type.</typeparam>
    /// <param name="queue">The possible framework source queue.</param>
    /// <returns>The complete record, or null when the ordinary writer must run.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static byte[]? TryAllocatePriorityQueueRecord<TElement, TPriority>(PriorityQueue<TElement, TPriority>? queue)
        where TElement : unmanaged where TPriority : unmanaged
    {
        if (!PriorityQueuePairLayout<TElement, TPriority>.Packed || queue is null ||
            queue.GetType() != typeof(PriorityQueue<TElement, TPriority>) ||
            !TryGetPriorityQueueTraversal(queue, out var nodes, out int version))
            return null;

        long length = sizeof(int) + (long)nodes.Length * Unsafe.SizeOf<(TElement, TPriority)>();
        if (length > Array.MaxLength)
            return null;
        var storage = MemoryMarshal.AsBytes(nodes);
        var result = LuminPackMarshal.AllocateUninitializedArray<byte>((int)length);
        ref byte start = ref LuminPackMarshal.GetNotNullArrayReference(result);
        int count = nodes.Length;
        LuminPackWriter.Write(ref start, in count);
        if (!storage.IsEmpty)
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref start, sizeof(int)), ref MemoryMarshal.GetReference(storage),
                (uint)storage.Length, destinationIsNew: true);
        CheckPriorityQueueTraversalVersion(queue, version);
        return result;
    }

    /// <summary>Checks whether the heap tuple matches the wire's member order and width.</summary>
    /// <typeparam name="TElement">The element as stored in the node array.</typeparam>
    /// <typeparam name="TPriority">The priority as stored in the node array.</typeparam>
    private static class PriorityQueuePairLayout<TElement, TPriority>
        where TElement : unmanaged where TPriority : unmanaged
    {
        /// <summary>Whether a complete node can be copied as its raw wire pair.</summary>
        internal static readonly bool Packed = Check();

        /// <summary>Verifies adjacent physical members without padding or reordering.</summary>
        /// <returns>Whether the heap node matches the binary pair.</returns>
        private static bool Check()
        {
            if (Unsafe.SizeOf<IntPtr>() != 8 || !IsPackedPriorityInteger<TElement>() || !IsPackedPriorityInteger<TPriority>() ||
                Unsafe.SizeOf<(TElement, TPriority)>() != Unsafe.SizeOf<TElement>() + Unsafe.SizeOf<TPriority>())
                return false;
            var entries = new (TElement Element, TPriority Priority)[2];
            ref var pair = ref entries[0];
            ref byte start = ref Unsafe.As<(TElement, TPriority), byte>(ref pair);
            return Unsafe.ByteOffset(ref start, ref Unsafe.As<TElement, byte>(ref pair.Element)) == 0 &&
                Unsafe.ByteOffset(ref start, ref Unsafe.As<TPriority, byte>(ref pair.Priority)) == Unsafe.SizeOf<TElement>() &&
                Unsafe.ByteOffset(ref start, ref Unsafe.As<(TElement, TPriority), byte>(ref entries[1])) == Unsafe.SizeOf<(TElement, TPriority)>();
        }
    }

    /// <summary>Limits complete heap transfers to known native integer encodings.</summary>
    /// <typeparam name="T">The stored heap field type.</typeparam>
    /// <returns>Whether the field uses a supported raw integer width.</returns>
    private static bool IsPackedPriorityInteger<T>() => typeof(T) == typeof(int) || typeof(T) == typeof(uint) ||
        typeof(T) == typeof(long) || typeof(T) == typeof(ulong);

    /// <summary>Writes the checked heap order of an exact UTF-16 length queue with native priorities.</summary>
    /// <typeparam name="TPriority">The callback-free raw priority storage.</typeparam>
    /// <param name="writer">The advancing binary writer.</param>
    /// <param name="queue">The non-null heap.</param>
    /// <returns>Whether the record was written using the verified traversal.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWritePriorityStrings<TPriority>(scoped ref LuminPackWriter writer,
        PriorityQueue<string, TPriority> queue) where TPriority : unmanaged
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || !Vector128.IsHardwareAccelerated || Unsafe.SizeOf<TPriority>() > sizeof(long) ||
            queue.GetType() != typeof(PriorityQueue<string, TPriority>) ||
            !TryGetPriorityQueueTraversal(queue, out var nodes, out int version))
            return false;
        int position = writer.BeginCollection();
        int width = Unsafe.SizeOf<TPriority>();
        ref byte cursor = ref writer.CurrentReference;
        int room = writer.RecordRoom(ref cursor);
        int index = 0;
        ref var first = ref MemoryMarshal.GetReference(nodes);
        while (index < nodes.Length)
        {
            CheckPriorityQueueTraversalVersion(queue, version);
            var (text, priority) = Unsafe.Add(ref first, (nint)(uint)index);
            if (room >= 2 * (sizeof(int) + 16 + width) && index + 1 < nodes.Length)
            {
                CheckPriorityQueueTraversalVersion(queue, version);
                var (next, nextPriority) = Unsafe.Add(ref first, (nint)(uint)(index + 1));
                if (text is not null && next is not null &&
                    (uint)(text.Length - 8) <= 8 && (uint)(next.Length - 8) <= 8)
                {
                    int pair = LuminPackWriter.TryWriteShortLatin1Pair(ref cursor, text, next, width);
                    if (pair != 0)
                    {
                        LuminPackWriter.Write(ref Unsafe.Add(ref cursor, (nint)(uint)(sizeof(int) + text.Length)), in priority);
                        LuminPackWriter.Write(ref Unsafe.Add(ref cursor, (nint)(uint)(pair + width)), in nextPriority);
                        cursor = ref Unsafe.Add(ref cursor, (nint)(uint)(pair + 2 * width));
                        room -= pair + 2 * width;
                        index += 2;
                        if (System.Runtime.Intrinsics.Arm.AdvSimd.Arm64.IsSupported && text.Length == next.Length)
                        {
                            // The compact pair reserves a priority gap. Keep checking the queue before each node load.
                            int length = text.Length;
                            int stride = sizeof(int) + length + width;
                            while (index <= nodes.Length - 2 && room >= 2 * stride)
                            {
                                CheckPriorityQueueTraversalVersion(queue, version);
                                var (left, leftPriority) = Unsafe.Add(ref first, (nint)(uint)index);
                                CheckPriorityQueueTraversalVersion(queue, version);
                                var (right, rightPriority) = Unsafe.Add(ref first, (nint)(uint)(index + 1));
                                if (left is null || right is null || left.Length != length || right.Length != length ||
                                    LuminPackWriter.TryWriteLatin1Pair(ref cursor, left, right, length, length, width) == 0)
                                    break;
                                LuminPackWriter.Write(ref Unsafe.Add(ref cursor, stride - width), in leftPriority);
                                LuminPackWriter.Write(ref Unsafe.Add(ref cursor, 2 * stride - width), in rightPriority);
                                cursor = ref Unsafe.Add(ref cursor, 2 * stride);
                                room -= 2 * stride;
                                index += 2;
                            }
                        }
                        continue;
                    }
                }
            }
            if (room >= sizeof(int) + width + 2L * (text?.Length ?? 0))
            {
                int bytes = LuminPackWriter.WriteReservedUtf16Record(ref cursor, text);
                LuminPackWriter.Write(ref Unsafe.Add(ref cursor, (nint)(uint)bytes), in priority);
                cursor = ref Unsafe.Add(ref cursor, (nint)(uint)(bytes + width));
                room -= bytes + width;
            }
            else
            {
                writer.CommitRecords(ref cursor);
                WritePriorityStringPair(ref writer, text, priority);
                cursor = ref writer.CurrentReference;
                room = writer.RecordRoom(ref cursor);
            }
            index++;
        }
        writer.CommitRecords(ref cursor);
        CheckPriorityQueueTraversalVersion(queue, version);
        writer.EndCollection(position, nodes.Length);
        writer.CheckBuffer();
        return true;
    }

    /// <summary>Grows or validates the destination between the two parts of a heap record.</summary>
    /// <typeparam name="TPriority">The raw priority type.</typeparam>
    /// <param name="writer">The writer at the pending pair.</param>
    /// <param name="text">The captured heap element.</param>
    /// <param name="priority">Its captured priority.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WritePriorityStringPair<TPriority>(scoped ref LuminPackWriter writer,
        string? text, TPriority priority) where TPriority : unmanaged
    {
        writer.CheckBuffer();
        writer.Write<global::LuminPack.Option.LuminPackUtf16LengthOptions>(text);
        writer.CheckBuffer();
        writer.EnsureAdditionalCapacity(Unsafe.SizeOf<TPriority>());
        writer.Write(in priority);
    }

    /// <summary>Builds the heap-ordered prefix of a new or equally sized UTF-16 length string queue.</summary>
    /// <typeparam name="TPriority">A supported intrinsic priority type.</typeparam>
    /// <param name="reader">The unrestricted built-in reader following the count.</param>
    /// <param name="queue">The newly constructed or equally sized destination.</param>
    /// <param name="count">The validated pair count.</param>
    /// <returns>True after consuming every pair, or false before consuming input on an unsupported layout.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryReadPriorityStrings<TPriority>(scoped ref LuminPackReader reader,
        PriorityQueue<string, TPriority> queue, int count) where TPriority : unmanaged
    {
        int previous = queue.Count;
        if (Unsafe.SizeOf<IntPtr>() != 8 || count < 8 || previous != 0 && previous != count ||
            queue.GetType() != typeof(PriorityQueue<string, TPriority>) ||
            (typeof(TPriority) != typeof(int) && typeof(TPriority) != typeof(long) &&
             typeof(TPriority) != typeof(uint) && typeof(TPriority) != typeof(ulong) &&
             typeof(TPriority) != typeof(float) && typeof(TPriority) != typeof(double)) ||
            !ReferenceEquals(queue.Comparer, Comparer<TPriority>.Default) || !PriorityQueueTraversal.Available ||
            !PriorityQueueParents.Available || !TryGetPriorityQueueNodes(queue, out var nodes, out _) || nodes!.Length < count)
            return false;

        reader.EnsureReadable(0);
        ref byte cursor = ref reader.CurrentReference;
        int room = reader.Buffer.Length - reader.Position;
        int remaining = room;
        int width = Unsafe.SizeOf<TPriority>();
        int filled = 0;
        ref int size = ref LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Size);
        ref int version = ref LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Version);
        if (previous != 0)
        {
            size = 0;
            version = unchecked(version + 1);
        }
        bool ordered = true;
        try
        {
            // An empty heap has no text to compare. Leave the first exceptional record
            // unconsumed so the normal reader publishes the same prefix on failure.
            if (previous == 0)
            {
                ref var first = ref MemoryMarshal.GetArrayDataReference(nodes);
                while (filled < count && remaining >= sizeof(int) + width)
                {
                    int header = LuminPackReader.Read<int>(ref cursor);
                    bool compact = (header & 1) != 0;
                    int bytes = compact ? header >> 1 : header;
                    if (header <= 1 || bytes > remaining - sizeof(int) - width)
                        break;
                    ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                    ref byte raw = ref Unsafe.Add(ref payload, (nint)(uint)bytes);
                    TPriority priority = LuminPackReader.Read<TPriority>(ref raw);
                    if (filled != 0 && Comparer<TPriority>.Default.Compare(priority, Unsafe.Add(ref first, (filled - 1) >> 2).Priority) < 0)
                        break;
                    ref var node = ref Unsafe.Add(ref first, filled);
                    node.Element = compact
                        ? global::LuminPack.Utility.StringSerializer.ReadLatin1Payload(ref payload, bytes, null)
                        : global::LuminPack.Utility.StringSerializer.ReadUtf16Payload(ref payload, bytes, null);
                    node.Priority = priority;
                    cursor = ref Unsafe.Add(ref raw, width);
                    remaining -= sizeof(int) + bytes + width;
                    filled++;
                }
                if (filled == count)
                {
                    reader.Advance(room - remaining);
                    return true;
                }
            }
            do
            {
                ref var node = ref nodes[filled];
                string? item = node.Element;
                TPriority priority;
                int header = remaining >= sizeof(int) ? LuminPackReader.Read<int>(ref cursor) : -1;
                bool compact = (header & 1) != 0;
                int bytes = compact ? header >> 1 : header;
                if (header > 1 && bytes <= remaining - sizeof(int) - width)
                {
                    ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                    item = compact
                        ? global::LuminPack.Utility.StringSerializer.ReadLatin1Payload(ref payload, bytes, item)
                        : global::LuminPack.Utility.StringSerializer.ReadUtf16Payload(ref payload, bytes, item);
                    ref byte raw = ref Unsafe.Add(ref payload, (nint)(uint)bytes);
                    priority = LuminPackReader.Read<TPriority>(ref raw);
                    cursor = ref Unsafe.Add(ref raw, width);
                    remaining -= sizeof(int) + bytes + width;
                }
                else
                {
                    reader.Advance(room - remaining);
                    item = reader.Read<global::LuminPack.Option.LuminPackUtf16LengthOptions>(item);
                    priority = reader.Read<TPriority>();
                    cursor = ref reader.CurrentReference;
                    room = remaining = reader.Buffer.Length - reader.Position;
                }

                if (ordered)
                {
                    if (filled == 0 || Comparer<TPriority>.Default.Compare(priority, nodes[(filled - 1) >> 2].Priority) >= 0)
                    {
                        if (!ReferenceEquals(node.Element, item))
                            node.Element = item!;
                        node.Priority = priority;
                        continue;
                    }
                    // The first upward move needs the public heap operation over the accepted prefix.
                    size = filled;
                    version = unchecked(version + filled);
                    ordered = false;
                }
                queue.Enqueue(item!, priority);
            } while (++filled < count);
            reader.Advance(room - remaining);
        }
        finally
        {
            if (ordered)
            {
                size = filled;
                version = unchecked(version + filled);
            }
            if (size < previous)
                Array.Clear(nodes, size, previous - size);
        }
        return true;
    }

    /// <summary>Starts a string refill of an exact numeric heap without copying its old element array.</summary>
    /// <typeparam name="TPriority">A supported intrinsic priority type.</typeparam>
    /// <param name="queue">The existing non-null destination.</param>
    /// <param name="refill">The active refill to finish even if an item fails to decode.</param>
    /// <returns>Whether the checked heap has been logically cleared for the incoming entries.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryBeginPriorityStringRefill<TPriority>(PriorityQueue<string, TPriority> queue,
        out PriorityStringRefill<TPriority> refill)
    {
        if (Unsafe.SizeOf<IntPtr>() == 8 && queue.Count >= 8 && queue.GetType() == typeof(PriorityQueue<string, TPriority>) &&
            (typeof(TPriority) == typeof(int) || typeof(TPriority) == typeof(long) ||
             typeof(TPriority) == typeof(uint) || typeof(TPriority) == typeof(ulong) ||
             typeof(TPriority) == typeof(float) || typeof(TPriority) == typeof(double)) &&
            ReferenceEquals(queue.Comparer, Comparer<TPriority>.Default) && PriorityQueueTraversal.Available &&
            PriorityQueueParents.Available && TryGetPriorityQueueNodes(queue, out var nodes, out int count))
        {
            refill = new PriorityStringRefill<TPriority>(queue, nodes!, count);
            return true;
        }
        refill = default;
        return false;
    }

    /// <summary>Reads only the unconsumed suffix of an exact string heap and publishes each completed pair in order.</summary>
    /// <typeparam name="TPriority">The verified numeric priority.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly ref struct PriorityStringRefill<TPriority>
    {
        private readonly PriorityQueue<string, TPriority> _queue;
        private readonly (string Element, TPriority Priority)[] _nodes;
        private readonly int _count;
        private readonly int _version;

        /// <summary>Performs the destination clear while keeping old strings for the duration of the read.</summary>
        /// <param name="queue">The validated queue.</param>
        /// <param name="nodes">Its active heap array.</param>
        /// <param name="count">The original number of entries.</param>
        internal PriorityStringRefill(PriorityQueue<string, TPriority> queue, (string, TPriority)[] nodes, int count)
        {
            _queue = queue;
            _nodes = nodes;
            _count = count;
            LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Size) = 0;
            ref int version = ref LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Version);
            version = unchecked(version + 1);
            _version = version;
        }

        /// <summary>Gets the prior string at the next insertion index, if present.</summary>
        public string? Next => _queue.Count < _count ? _nodes[_queue.Count].Element : null;

        /// <summary>Appends an accepted child directly or delegates to the framework for promotion and growth.</summary>
        /// <param name="element">The checked incoming string.</param>
        /// <param name="priority">The decoded numeric priority.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Enqueue(string element, TPriority priority)
        {
            int index = _queue.Count;
            if (index < _count)
            {
                CheckPriorityQueueTraversalVersion(_queue, unchecked(_version + index));
                // An ordinary enqueue can only promote through ancestors in the already filled prefix.
                if (index == 0 || Comparer<TPriority>.Default.Compare(priority, _nodes[(index - 1) >> 2].Priority) >= 0)
                {
                    _nodes[index] = (element, priority);
                    LuminFieldLayout.Field<int>(_queue, LuminCollectionLayouts.PriorityQueueLayout.Size) = index + 1;
                    LuminFieldLayout.Field<int>(_queue, LuminCollectionLayouts.PriorityQueueLayout.Version) = unchecked(_version + index + 1);
                    return;
                }
            }
            _queue.Enqueue(element, priority);
        }

        /// <summary>Releases unread string references on shorter input and exceptional exits.</summary>
        public void Finish()
        {
            int count = _queue.Count;
            if (count < _count)
                Array.Clear(_nodes, count, _count - count);
        }
    }

    /// <summary>Fills a default-comparer heap directly while each pair already belongs in the next heap slot.</summary>
    /// <typeparam name="TElement">The reference-free element.</typeparam>
    /// <typeparam name="TPriority">The callback-free priority.</typeparam>
    /// <param name="reader">The reader after its validated count header.</param>
    /// <param name="queue">The empty destination.</param>
    /// <param name="count">The checked pair count.</param>
    /// <returns>Whether the complete input was consumed.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryReadPriorityQueueStorage<TElement, TPriority>(scoped ref LuminPackReader reader,
        PriorityQueue<TElement, TPriority> queue, int count) where TElement : unmanaged where TPriority : unmanaged
    {
        if (typeof(TElement) == typeof(bool) ||
            (typeof(TPriority) != typeof(int) && typeof(TPriority) != typeof(long) &&
             typeof(TPriority) != typeof(uint) && typeof(TPriority) != typeof(ulong)) ||
            count <= 0 || queue.GetType() != typeof(PriorityQueue<TElement, TPriority>) || queue.Count != 0 ||
            !ReferenceEquals(queue.Comparer, Comparer<TPriority>.Default) || !PriorityQueueTraversal.Available ||
            !PriorityQueueStorage.Available || !PriorityQueueParents.Available)
            return false;
        var nodes = LuminFieldLayout.Field<(TElement Element, TPriority Priority)[]>(queue, LuminCollectionLayouts.PriorityQueueLayout.Nodes);
        if (count > nodes.Length)
            return false;
        ref var first = ref LuminPackMarshal.GetNotNullArrayReference(nodes);
        if (MemoryMarshal.AsBytes(LuminPackMarshal.CreateReadOnlySpan(ref first, count)).Overlaps(reader.Buffer))
            return false;

        int elementBytes = Unsafe.SizeOf<TElement>();
        int pairBytes = elementBytes + Unsafe.SizeOf<TPriority>();
        int payloadBytes = checked(count * pairBytes);
        ref byte input = ref reader.PeekInput(payloadBytes, out bool available);
        if (!available)
            return false;

        var comparer = Comparer<TPriority>.Default;
        TPriority rootPriority = LuminPackReader.Read<TPriority>(ref Unsafe.Add(ref input, (nint)(uint)elementBytes));
        first.Element = LuminPackReader.Read<TElement>(ref input);
        first.Priority = rootPriority;
        input = ref Unsafe.Add(ref input, (nint)(uint)pairBytes);

        int childCount = count - 1;
        int acceptedChildren = 0;
        if (typeof(TPriority) == typeof(int) && elementBytes == sizeof(int) && PriorityQueuePairLayout<TElement, TPriority>.Packed &&
            Sse.IsSupported && Sse2.IsSupported && childCount >= 4)
        {
            acceptedChildren = AcceptPackedInt32Children(ref Unsafe.Subtract(ref input, pairBytes),
                ref Unsafe.As<(TElement Element, TPriority Priority), byte>(ref first), childCount);
            input = ref Unsafe.Add(ref input, (nint)(uint)acceptedChildren * 8);
        }
        ref var slot = ref Unsafe.Add(ref first, (nint)(uint)(acceptedChildren + 1));
        for (; acceptedChildren < childCount; acceptedChildren++)
        {
            TPriority priority = LuminPackReader.Read<TPriority>(ref Unsafe.Add(ref input, (nint)(uint)elementBytes));
            if (comparer.Compare(priority, Unsafe.Add(ref first, (nint)((uint)acceptedChildren >> 2)).Priority) < 0)
                break;
            slot.Element = LuminPackReader.Read<TElement>(ref input);
            slot.Priority = priority;
            slot = ref Unsafe.Add(ref slot, 1);
            input = ref Unsafe.Add(ref input, (nint)(uint)pairBytes);
        }

        // The complete input proof bounds this prefix of accepted pairs. A non-heap suffix still uses Enqueue.
        int index = acceptedChildren + 1;
        reader.Cursor = ref input;
        LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Size) = index;
        ref int version = ref LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Version);
        version = unchecked(version + index);
        if (index == count)
            return true;
        do
        {
            TElement element = default;
            TPriority priority = default;
            reader.Read(ref Unsafe.As<TElement, byte>(ref element), elementBytes);
            reader.Read(ref Unsafe.As<TPriority, byte>(ref priority), pairBytes - elementBytes);
            queue.Enqueue(element, priority);
        } while (++index < count);
        return true;
    }

    /// <summary>Copies complete groups of packed children while none orders before its parent.</summary>
    /// <param name="pairs">The checked input pairs, starting at the root.</param>
    /// <param name="nodes">The packed destination heap, whose root is already stored.</param>
    /// <param name="childCount">The number of children after the root.</param>
    /// <returns>The accepted children, a multiple of four; the scalar loop resumes at the first unchecked child.</returns>
    /// <remarks>A quaternary heap stores the four children of node <c>p</c> at <c>4p + 1</c> through <c>4p + 4</c>, so each
    /// group compares one broadcast parent priority. Every load and store stays within the checked input and node ranges.</remarks>
    private static int AcceptPackedInt32Children(ref byte pairs, ref byte nodes, int childCount)
    {
        ref byte children = ref Unsafe.Add(ref pairs, 8);
        ref byte destination = ref Unsafe.Add(ref nodes, 8);
        ref byte parentPriority = ref Unsafe.Add(ref pairs, 4);
        int accepted = 0;
        if (Avx2.IsSupported)
        {
            while (accepted <= childCount - 8)
            {
                var low = Vector256.LoadUnsafe(ref children);
                var high = Vector256.LoadUnsafe(ref children, 32);
                // The shuffle works independently in each 128-bit lane: two priorities from each parent.
                var priorities = Avx.Shuffle(low.AsSingle(), high.AsSingle(), 0b11_01_11_01).AsInt32();
                // Eight children have two complete parent pairs in the checked input.
                var parentPairs = Vector128.LoadUnsafe(ref Unsafe.Subtract(ref parentPriority, 4)).AsSingle();
                var parents = Sse.Shuffle(parentPairs, parentPairs, 0b11_11_01_01).AsInt32();
                if (Avx2.MoveMask(Avx2.CompareGreaterThan(Vector256.Create(parents, parents), priorities).AsByte()) != 0)
                    break;
                low.StoreUnsafe(ref destination);
                high.StoreUnsafe(ref destination, 32);
                children = ref Unsafe.Add(ref children, 64);
                destination = ref Unsafe.Add(ref destination, 64);
                parentPriority = ref Unsafe.Add(ref parentPriority, 16);
                accepted += 8;
            }
        }

        while (accepted <= childCount - 4)
        {
            var low = Vector128.LoadUnsafe(ref children);
            var high = Vector128.LoadUnsafe(ref children, 16);
            var priorities = Sse.Shuffle(low.AsSingle(), high.AsSingle(), 0b11_01_11_01).AsInt32();
            if (Sse2.MoveMask(Sse2.CompareGreaterThan(Vector128.Create(Unsafe.ReadUnaligned<int>(ref parentPriority)), priorities).AsByte()) != 0)
                break;
            low.StoreUnsafe(ref destination);
            high.StoreUnsafe(ref destination, 16);
            children = ref Unsafe.Add(ref children, 32);
            destination = ref Unsafe.Add(ref destination, 32);
            parentPriority = ref Unsafe.Add(ref parentPriority, 8);
            accepted += 4;
        }
        return accepted;
    }

    /// <summary>Probes the parent and tie behavior used by the default framework heap.</summary>
    private static class PriorityQueueParents
    {
        internal static readonly bool Available = Check();

        /// <summary>Returns the check for <c>PriorityQueueParents</c>.</summary>
        /// <returns>Whether the input satisfies the check check.</returns>
        private static bool Check()
        {
            try
            {
                var queue = new PriorityQueue<int, int>(8);
                if (LuminCollectionLayouts.PriorityQueueLayout.Version < 0)
                    return false;
                int version = LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Version);
                foreach (int priority in new[] { 0, 4, 4, 4, 4, 1, 1, 4 })
                    queue.Enqueue(queue.Count, priority);
                if (LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.PriorityQueueLayout.Version) != unchecked(version + 8) ||
                    !TryGetPriorityQueueNodes(queue, out var nodes, out int count) || count != 8)
                    return false;
                return nodes![1].Element == 5 && nodes[2].Element == 2 && nodes[4].Element == 4 &&
                    nodes[5].Element == 1 && nodes[6].Element == 6 && nodes[7].Element == 7;
            }
            catch
            {
                return false;
            }
        }
    }
}
#endif
