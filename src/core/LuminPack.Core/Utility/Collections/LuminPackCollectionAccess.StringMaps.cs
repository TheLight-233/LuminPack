#if NET8_0_OR_GREATER
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Tries to write a default UTF-16 length root from an exact framework dictionary.</summary>
    /// <typeparam name="TValue">A string or an approved native scalar from the generated entry.</typeparam>
    /// <param name="source">The declared map, possibly reached through a framework interface.</param>
    /// <returns>The complete counted record, or null to use the ordinary formatter.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? TryAllocateStringMapRecord<TValue>(IEnumerable<KeyValuePair<string, TValue>>? source)
    {
        // The closed loop can use the JIT constant below to distinguish text from native storage.
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() && typeof(TValue) != typeof(string))
            return null;
        var map = source?.GetType() == typeof(Dictionary<string, TValue>) ? Unsafe.As<Dictionary<string, TValue>>(source!) :
            source is ReadOnlyDictionary<string, TValue> wrapper ? GetReadOnlyDictionaryStorage(wrapper) : null;
        if (map is null)
            return null;
        int count = map.Count;
        if (count <= 0)
            return count == 0 ? new byte[sizeof(int)] : null;
        return AllocateStringMap(map, count);
    }

    /// <summary>Encodes the known dictionary in a private buffer and checks its storage before publication.</summary>
    /// <typeparam name="TValue">The verified value representation.</typeparam>
    /// <param name="map">The exact dictionary to enumerate.</param>
    /// <param name="count">The observed nonzero element count.</param>
    /// <returns>The complete record on success, or null for the checked formatter.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? AllocateStringMap<TValue>(Dictionary<string, TValue> map, int count)
    {
        if (!LuminPackMarshal.TryGetDenseDictionaryView(map, out var view))
            return null;
        int used = view._count, free = view._freeCount;
        if (free < 0 || used < count || used - count != free || (count > 64 && free == 0) ||
            view._entries is not { } entries || used > entries.Length)
            return null;

        int version = view._version;
        int holes = free;
        var record = WriteStringMapRecord(entries, used, count, ref holes);
        if (view._version != version || view._count != used || view._freeCount != free || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
        return holes == 0 ? record : null;
    }

    /// <summary>Stages a counted prefix, retaining the straight-line traversal for a dense array.</summary>
    /// <typeparam name="TValue">A string or a reference-free scalar.</typeparam>
    /// <param name="entries">The captured dictionary array with a verified entry layout.</param>
    /// <param name="used">The number of initialized slots, including removed pairs.</param>
    /// <param name="count">The positive number of live pairs.</param>
    /// <param name="holes">The number of removed entries still to be accounted for.</param>
    /// <returns>The complete private record, or null if a dense key was missing.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? WriteStringMapRecord<TValue>(LuminPackMarshal.DictionaryView<string, TValue>.Entry[] entries,
        int used, int count, ref int holes)
    {
        ref var first = ref LuminPackMarshal.GetNotNullArrayReference(entries);
        Span<byte> buffer = stackalloc byte[2048];
        ref byte start = ref MemoryMarshal.GetReference(buffer);
        LuminPackWriter.Write(ref start, count);
        int index = 0, length = sizeof(int);
        if (used == count)
        {
            ref byte cursor = ref Unsafe.Add(ref start, sizeof(int));
            ref var current = ref first;
            int room = buffer.Length - sizeof(int);
            int remaining = count;
            do
            {
                string key = current.Key;
                if (key is null)
                    return null;
                int width = WriteStringMapPair(ref current, key, ref cursor, room);
                if (width < 0)
                    break;
                cursor = ref Unsafe.Add(ref cursor, (nint)(uint)width);
                room -= width;
                current = ref Unsafe.Add(ref current, 1);
            }
            while (--remaining != 0);
            index = count - remaining;
            length = buffer.Length - room;
        }
        else if (count <= 64)
        {
            length += WriteStringMapPrefix(ref first, used, ref index, ref holes,
                ref Unsafe.Add(ref start, sizeof(int)), buffer.Length - sizeof(int));
        }

        // A failed pair can leave scratch bytes after the last complete record.
        if (index != used)
            return ContinueStringMap(ref first, used, index, ref holes, buffer[..length]);

        byte[] result = LuminPackMarshal.AllocateUninitializedArray<byte>(length);
        LuminPackMarshal.CopyCollectionPayload(ref MemoryMarshal.GetArrayDataReference(result), ref start, (uint)length);
        return result;
    }

    /// <summary>Encodes one bounded key and value pair at the current position.</summary>
    /// <typeparam name="TValue">A string or a reference-free scalar.</typeparam>
    /// <param name="entry">The active dictionary entry.</param>
    /// <param name="key">Its non-null string key.</param>
    /// <param name="cursor">The next writable byte.</param>
    /// <param name="room">The available space.</param>
    /// <returns>The number of committed bytes, or -1 to discard this pair and grow.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteStringMapPair<TValue>(ref LuminPackMarshal.DictionaryView<string, TValue>.Entry entry,
        string key, ref byte cursor, int room)
    {
        bool textValues = RuntimeHelpers.IsReferenceOrContainsReferences<TValue>();
        string? text = textValues ? Unsafe.As<TValue, string?>(ref entry.Value) : null;
        long bound = textValues ? sizeof(int) + (long)sizeof(char) * (text?.Length ?? 0) : Unsafe.SizeOf<TValue>();
        int width;
        if (sizeof(int) + (long)sizeof(char) * key.Length + bound <= room)
        {
            width = !textValues && BitConverter.IsLittleEndian && (uint)(key.Length - 1) <= 1
                ? LuminPackWriter.WriteTinyUtf16Record(ref cursor, key, key.Length)
                : LuminPackWriter.WriteReservedUtf16Record(ref cursor, key);
            ref byte destination = ref Unsafe.Add(ref cursor, (nint)(uint)width);
            width += textValues
                ? LuminPackWriter.WriteReservedUtf16Record(ref destination, text)
                : LuminPackWriter.Write(ref destination, in entry.Value);
        }
        else
        {
            width = TryWriteLimitedStringPair(ref cursor, room, key, entry.Value);
        }
        return width;
    }

    /// <summary>Consumes complete pairs in the dictionary's entry order, skipping cleared string keys.</summary>
    /// <typeparam name="TValue">A string or a reference-free scalar.</typeparam>
    /// <param name="first">The first entry of the validated array.</param>
    /// <param name="used">The number of initialized slots.</param>
    /// <param name="index">The first unprocessed slot, advanced after each complete pair or empty slot.</param>
    /// <param name="holes">The number of removed entries still to be accounted for.</param>
    /// <param name="cursor">The next writable byte.</param>
    /// <param name="room">The writable byte count under the current capacity and completion limits.</param>
    /// <returns>The number of bytes in the complete pair prefix.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteStringMapPrefix<TValue>(ref LuminPackMarshal.DictionaryView<string, TValue>.Entry first, int used,
        ref int index, ref int holes, ref byte cursor, int room)
    {
        int capacity = room;
        int i = index;
        do
        {
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)i);
            string key = entry.Key;
            // A live Dictionary<string, TValue> key cannot be null. Verify the number of skipped slots before publishing.
            if (key is null)
            {
                int begin = i;
                while (i + 1 < used && Unsafe.Add(ref first, (nint)(uint)(i + 1)).Key is null)
                    i++;
                holes -= i - begin + 1;
                continue;
            }
            int width = WriteStringMapPair(ref entry, key, ref cursor, room);
            if (width < 0)
                break;
            cursor = ref Unsafe.Add(ref cursor, (nint)(uint)width);
            room -= width;
        }
        while (++i < used);
        index = i;
        return capacity - room;
    }

    /// <summary>Attempts a pair when compact text may still fit without reserving both raw widths.</summary>
    /// <typeparam name="TValue">A string or a reference-free scalar.</typeparam>
    /// <param name="cursor">The next pair position in the private buffer.</param>
    /// <param name="room">The number of writable bytes at this position.</param>
    /// <param name="key">The captured key.</param>
    /// <param name="value">The captured value.</param>
    /// <returns>The complete pair width, or -1 to discard the partial pair.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int TryWriteLimitedStringPair<TValue>(ref byte cursor, int room, string key, TValue value)
    {
        int width = LuminPackWriter.WriteUtf16RecordSlow(ref cursor, room, key);
        if (width < 0)
            return -1;
        ref byte target = ref Unsafe.Add(ref cursor, width);
        room -= width;
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
            return room < Unsafe.SizeOf<TValue>() ? -1 : width + LuminPackWriter.Write(ref target, in value);
        int next = LuminPackWriter.WriteUtf16RecordSlow(ref target, room, Unsafe.As<TValue, string?>(ref value));
        return next < 0 ? -1 : width + next;
    }

    /// <summary>Finishes the remaining pairs in a private writer without replaying the complete prefix.</summary>
    /// <typeparam name="TValue">A string or a reference-free scalar.</typeparam>
    /// <param name="first">The first entry of the validated array.</param>
    /// <param name="used">The number of initialized slots.</param>
    /// <param name="index">The next unprocessed slot.</param>
    /// <param name="holes">The number of removed entries still to be accounted for.</param>
    /// <param name="prefix">The initialized records in the local buffer.</param>
    /// <returns>The complete record including its count.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] ContinueStringMap<TValue>(ref LuminPackMarshal.DictionaryView<string, TValue>.Entry first,
        int used, int index, ref int holes, scoped ReadOnlySpan<byte> prefix)
    {
        var owner = LuminBufferWriterPool.Rent();
        try
        {
            var writer = new LuminPackWriter(owner);
            writer.EnsureAdditionalCapacity(prefix.Length);
            writer.Write(ref MemoryMarshal.GetReference(prefix), prefix.Length);
            while (index < used)
            {
                int bytes = WriteStringMapPrefix(ref first, used, ref index, ref holes, ref writer.Cursor, writer.RecordRoom());
                writer.Advance(bytes);
                if (index == used)
                    break;
                ref var entry = ref Unsafe.Add(ref first, (nint)(uint)index);
                var key = entry.Key;
                var value = entry.Value;
                writer.Write<LuminPackUtf16LengthOptions>(key);
                if (RuntimeHelpers.IsReferenceOrContainsReferences<TValue>())
                    writer.Write<LuminPackUtf16LengthOptions>(Unsafe.As<TValue, string?>(ref value));
                else
                {
                    writer.EnsureAdditionalCapacity(Unsafe.SizeOf<TValue>());
                    writer.Write(ref Unsafe.As<TValue, byte>(ref value), Unsafe.SizeOf<TValue>());
                }
                writer.CheckBuffer();
                index++;
            }
            writer.CheckBuffer();
            var result = LuminPackMarshal.AllocateUninitializedArray<byte>(writer.CurrentIndex);
            writer.GetSpan().CopyTo(result);
            return result;
        }
        finally
        {
            LuminBufferWriterPool.Return(owner);
        }
    }
}
#endif
