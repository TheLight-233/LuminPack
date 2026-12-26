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
    /// <summary>Tries to write a default UTF-16 length root from an exact small framework dictionary.</summary>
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
        if (count == 0)
            return new byte[sizeof(int)];
        return (uint)count <= 64 ? AllocateDenseStringMap(map, count) : null;
    }

    /// <summary>Encodes dense entries into a private, bounded buffer before allocating the result.</summary>
    /// <typeparam name="TValue">The verified value representation.</typeparam>
    /// <param name="map">The exact dictionary to enumerate.</param>
    /// <param name="count">The observed nonzero element count.</param>
    /// <returns>The complete record on success, or null for the checked formatter.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? AllocateDenseStringMap<TValue>(Dictionary<string, TValue> map, int count)
    {
        if (!LuminPackMarshal.TryGetDenseDictionaryView(map, out var view) || view._count != count || view._freeCount != 0 ||
            view._entries is not { } entries || count > entries.Length)
            return null;

        int version = view._version;
        Span<byte> buffer = stackalloc byte[2048];
        ref byte start = ref MemoryMarshal.GetReference(buffer);
        ref byte cursor = ref Unsafe.Add(ref start, sizeof(int));
        LuminPackWriter.Write(ref start, count);
        ref var entry = ref LuminPackMarshal.GetNotNullArrayReference(entries);
        int room = buffer.Length - sizeof(int);
        int remaining = count;
        bool textValues = RuntimeHelpers.IsReferenceOrContainsReferences<TValue>();
        do
        {
            string key = entry.Key;
            if (key is null)
                return null;
            string? text = textValues ? Unsafe.As<TValue, string?>(ref entry.Value) : null;
            long bound = textValues ? sizeof(int) + (long)sizeof(char) * (text?.Length ?? 0) : Unsafe.SizeOf<TValue>();
            int width;
            if (sizeof(int) + (long)sizeof(char) * key.Length + bound <= room)
            {
                width = LuminPackWriter.WriteReservedUtf16Record(ref cursor, key);
                ref byte destination = ref Unsafe.Add(ref cursor, (nint)(uint)width);
                width += textValues
                    ? LuminPackWriter.WriteReservedUtf16Record(ref destination, text)
                    : LuminPackWriter.Write(ref destination, in entry.Value);
            }
            else
            {
                width = TryWriteLimitedStringPair(ref cursor, room, key, entry.Value);
                if (width < 0)
                    break;
            }
            cursor = ref Unsafe.Add(ref cursor, (nint)(uint)width);
            room -= width;
            entry = ref Unsafe.Add(ref entry, 1);
        }
        while (--remaining != 0);

        // No bytes belonging to a failed pair are included in the continuation.
        int length = buffer.Length - room;
        byte[]? complete = remaining == 0 ? null : ContinueStringMap(ref entry, remaining, buffer[..length]);
        if (view._version != version || view._count != count || view._freeCount != 0 || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
        if (complete is not null)
            return complete;

        byte[] result = LuminPackMarshal.AllocateUninitializedArray<byte>(length);
        LuminPackMarshal.CopyCollectionPayload(ref MemoryMarshal.GetArrayDataReference(result), ref start, (uint)length);
        return result;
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
    /// <param name="entry">The first remaining pair in the captured array.</param>
    /// <param name="remaining">The number of pairs not written yet.</param>
    /// <param name="prefix">The initialized records in the local buffer.</param>
    /// <returns>The complete record including its count.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] ContinueStringMap<TValue>(ref LuminPackMarshal.DictionaryView<string, TValue>.Entry entry,
        int remaining, scoped ReadOnlySpan<byte> prefix)
    {
        var owner = LuminBufferWriterPool.Rent();
        try
        {
            var writer = new LuminPackWriter(owner);
            writer.EnsureAdditionalCapacity(prefix.Length);
            writer.Write(ref MemoryMarshal.GetReference(prefix), prefix.Length);
            do
            {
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
                entry = ref Unsafe.Add(ref entry, 1);
            }
            while (--remaining != 0);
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
