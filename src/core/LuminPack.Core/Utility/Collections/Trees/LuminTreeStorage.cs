using System.Buffers;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

/// <summary>Copies and builds tree-backed framework collections through their node storage.</summary>
/// <remarks>
/// <para>Generated formatters call these members. Each copy yields exactly the collection's enumeration order, so the written
/// bytes are unchanged; each build produces a tree that answers every operation as the collection's own construction does.</para>
/// <para>The fields of each collection and node type are located at run time by <see cref="LuminFieldLayout"/> for the closed
/// types in use, then the family is checked once through its public API. A field that cannot be located, a failed check, a
/// derived or view collection and unsupported input use the public API, preserving the original fallback exceptions.
/// General hash construction retains its collision fallback; the separately validated framework-element constructor
/// also builds collision buckets. Writes into destinations stay bounds-checked.</para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class LuminTreeStorage
{
    /// <summary>Copies complete raw pairs from a staged tree snapshot into an existing bounded output window.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The output state after the collection header.</param>
    /// <param name="pairs">The captured pairs in enumeration order.</param>
    /// <param name="count">The number of captured pairs.</param>
    /// <returns>Whether the complete packed payload was written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWritePackedPairs<TKey, TValue>(ref LuminPackWriter writer, KeyValuePair<TKey, TValue>[] pairs, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        if (count < 64 || count > pairs.Length)
            return false;
        long bytes = (long)count * (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>());
        if (bytes > writer.RecordRoom())
            return false;
        if (!PackedPairLayout<TKey, TValue>.CanCopy)
        {
            return PaddedPairLayout<TKey, TValue>.CanTransfer(count) &&
                PaddedPairLayout<TKey, TValue>.TryPack(ref writer, pairs, count, (int)bytes);
        }
        if (Unsafe.SizeOf<IntPtr>() != 8)
            return false;
        var source = MemoryMarshal.AsBytes(pairs.AsSpan(0, count));
        var payload = writer.Buffer.Slice(writer.Position, (int)bytes);
        if (source.Overlaps(payload))
            return false;
        source.CopyTo(payload);
        writer.CompleteRun((int)bytes);
        return true;
    }

    /// <summary>Reads complete raw pairs into an existing staged snapshot with a verified pair layout.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="reader">The reader positioned after the collection header.</param>
    /// <param name="pairs">The private staging array.</param>
    /// <param name="count">The number of wire pairs.</param>
    /// <returns>Whether the complete payload was consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadPackedPairs<TKey, TValue>(ref LuminPackReader reader, KeyValuePair<TKey, TValue>[] pairs, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        if (count < 64 || count > pairs.Length)
            return false;
        long bytes = (long)count * (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>());
        var input = reader.Buffer;
        int position = reader.Position;
        if ((uint)position > (uint)input.Length || bytes > input.Length - position)
            return false;
        if (!PackedPairLayout<TKey, TValue>.CanCopy)
        {
            return PaddedPairLayout<TKey, TValue>.CanTransfer(count) &&
                PaddedPairLayout<TKey, TValue>.TryUnpack(ref reader, pairs, count, (int)bytes);
        }
        if (Unsafe.SizeOf<IntPtr>() != 8)
            return false;
        var destination = pairs.AsSpan(0, count);
        if (MemoryMarshal.AsBytes(destination).Overlaps(input))
            return false;
        reader.Read(destination);
        return true;
    }

    /// <summary>Caches the actual offsets and total storage width of the closed framework pair.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    private static class PackedPairLayout<TKey, TValue> where TKey : unmanaged where TValue : unmanaged
    {
        internal static readonly bool CanCopy = Unsafe.SizeOf<KeyValuePair<TKey, TValue>>() == Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>() &&
            ValueField(typeof(KeyValuePair<TKey, TValue>), "key") == 0 &&
            ValueField(typeof(KeyValuePair<TKey, TValue>), "value") == Unsafe.SizeOf<TKey>();
    }

    /// <summary>Copies a sorted set's items in order.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="set">The set to copy.</param>
    /// <param name="destination">Storage for at least <c>set.Count</c> elements.</param>
    public static void CopyTo<T>(SortedSet<T> set, Span<T> destination)
    {
        if (set.GetType() == typeof(SortedSet<T>) && SortedSetLayout<T>.Available)
        {
            var nodes = SortedSetLayout<T>.Nodes;
            CopyRedBlack(Field<object?>(set, SortedSetLayout<T>.Root), in nodes, destination);
            return;
        }
        int position = 0;
        foreach (var item in set)
            destination[position++] = item;
    }

    /// <summary>Writes the integer elements of an exact sorted set in enumeration order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The framework integer type.</typeparam>
    /// <param name="writer">The JSON writer after opening the array.</param>
    /// <param name="set">The nonempty collection to traverse.</param>
    /// <returns>Whether the validated tree walk was selected.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWriteIntegerSortedSetJson<TOptions, T>(scoped ref LuminPackJsonWriter writer, SortedSet<T> set)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        var encoding = default(TOptions).StringEncoding;
        if ((encoding != LuminPackStringEncoding.UTF8 &&
             (encoding != LuminPackStringEncoding.UTF16 ||
              !LuminPackJsonWriter.HasConstantGeneratedPropertyEncoding<TOptions>() ||
              writer.Output is not null || writer.Owner is null)) ||
            (typeof(T) != typeof(int) && typeof(T) != typeof(long)) ||
            !SortedSetLayout<T>.Available || set.GetType() != typeof(SortedSet<T>))
            return false;

        ref int version = ref Field<int>(set, SortedSetLayout<T>.Version);
        int captured = version;
        if (encoding == LuminPackStringEncoding.UTF16)
        {
            // A custom culture or an owner growth can call consumer code during an integer write.
            Span<byte> buffer = writer.Buffer;
#if NET8_0_OR_GREATER
            nint position = Unsafe.ByteOffset(ref MemoryMarshal.GetReference(buffer), ref writer.Cursor);
#else
            nint position = Unsafe.ByteOffset(ref MemoryMarshal.GetReference(buffer), ref MemoryMarshal.GetReference(writer.Cursor));
#endif
            var culture = CultureInfo.CurrentCulture;
            if (culture.GetType() != typeof(CultureInfo) || (nuint)position > (nuint)buffer.Length)
                return false;

            int width = typeof(T) == typeof(int) ? 24 : 42;
            int count = set.Count;
            int available = buffer.Length - (int)position;
            if (count > available / width &&
                (typeof(T) != typeof(int) || !ReferenceEquals(culture, CultureInfo.InvariantCulture) ||
                 !CanWriteCompactInt32SortedSet(Unsafe.As<SortedSet<int>>(set), count, available, writer.IsFirstElement) ||
                 version != captured))
                return false;
        }

        WriteIntegerTree<TOptions, T>(ref writer, Field<object?>(set, SortedSetLayout<T>.Root),
            in SortedSetLayout<T>.Nodes, ref version, captured);
        return true;
    }

    /// <summary>Proves the full existing integer write window from a few ordered, nonnegative keys.</summary>
    /// <param name="set">The exact, layout-probed framework set.</param>
    /// <param name="count">The number of values in the set.</param>
    /// <param name="available">The remaining logical bytes after the array opener.</param>
    /// <param name="firstElement">Whether the first write omits its separator.</param>
    /// <returns>Whether all element writes keep their original unconditionally fitting path.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CanWriteCompactInt32SortedSet(SortedSet<int> set, int count, int available, bool firstElement)
    {
        if (count < 3 || available < 24 || !ReferenceEquals(set.Comparer, Comparer<int>.Default))
            return false;

        object? minimum = Field<object?>(set, SortedSetLayout<int>.Root);
        if (minimum is null)
            return false;

        ref readonly NodeOffsets offsets = ref SortedSetLayout<int>.Nodes;
        object? second = null;
        while (Field<object?>(minimum, offsets.Left) is { } left)
        {
            second = minimum;
            minimum = left;
        }

        int first = Field<int>(minimum, offsets.Key);
        if (first < 0)
            return false;

        Span<char> buffer = stackalloc char[10];
        set.Max.TryFormat(buffer, out int widest);
        first.TryFormat(buffer, out int firstWidth);
        // The last element still needs the full writer reservation. Its preceding
        // elements use at most the maximum digit width, with the first width known.
        long required = 24L + (long)(count - 1) * ((widest + 1) * sizeof(char)) -
            (widest - firstWidth + (firstElement ? 1 : 0)) * sizeof(char);
        if (required <= available)
            return true;
        if (firstWidth == widest)
            return false;

        if (Field<object?>(minimum, offsets.Right) is { } right)
        {
            second = right;
            while (Field<object?>(second, offsets.Left) is { } child)
                second = child;
        }
        if (second is null)
            return false;

        Field<int>(second, offsets.Key).TryFormat(buffer, out int secondWidth);
        return required - (widest - secondWidth) * sizeof(char) <= available;
    }

    /// <summary>Writes integer tree.</summary>
    /// <typeparam name="TOptions">The compiled serialization options.</typeparam>
    /// <typeparam name="T">The value type processed by the operation.</typeparam>
    /// <param name="writer">The writer receiving the output.</param>
    /// <param name="node">The syntax node being inspected.</param>
    /// <param name="offsets">The offsets supplied to <c>WriteIntegerTree</c>.</param>
    /// <param name="version">The version supplied to <c>WriteIntegerTree</c>.</param>
    /// <param name="captured">The captured supplied to <c>WriteIntegerTree</c>.</param>
    private static void WriteIntegerTree<TOptions, T>(scoped ref LuminPackJsonWriter writer, object? node,
        in NodeOffsets offsets, scoped ref int version, int captured)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        int left = offsets.Left, right = offsets.Right, key = offsets.Key;
        while (node is not null)
        {
            object? child = Field<object?>(node, left);
            if (child is not null)
                WriteIntegerTree<TOptions, T>(ref writer, child, in offsets, ref version, captured);
            T item = Field<T>(node, key);
            bool separate = !writer.IsFirstElement;
            if (typeof(T) == typeof(int))
                writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, int>(ref item), separate);
            else
                writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, long>(ref item), separate);

            // The original enumerator checks on its next MoveNext, including after the final item.
            if (version != captured)
                LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
            node = Field<object?>(node, right);
        }
    }

    /// <summary>Reads a sorted integer array into an already prepared default-comparer set.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The framework integer type.</typeparam>
    /// <param name="reader">The reader after consuming the start of the array.</param>
    /// <param name="set">The original, now empty destination.</param>
    /// <returns>Whether the operation consumed the array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadIntegerSortedSetJson<TOptions, T>(scoped ref LuminPackJsonReader reader, SortedSet<T> set)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        if (!reader.HasArrayCapacityInput<TOptions>(128))
            return false;
        return ReadIntegerSortedSetJson<TOptions, T>(ref reader, set);
    }

    /// <summary>Reuses an eligible integer tree after consuming the start of a JSON array.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The supported integer type.</typeparam>
    /// <param name="reader">The reader positioned just after the array start.</param>
    /// <param name="set">The previously supplied destination.</param>
    /// <returns>Whether the entire array was read and published.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadRetainedIntegerSetJson<TOptions, T>(scoped ref LuminPackJsonReader reader, SortedSet<T> set)
        where TOptions : struct, ILuminPackOptions where T : unmanaged =>
        LuminPackJsonReader.CanStageCollection<TOptions>() && reader.HasArrayCapacityInput<TOptions>(128) &&
        set.GetType() == typeof(SortedSet<T>) &&
        set.Count is >= 16 and <= 4096 && ReadIntegerSortedSetJson<TOptions, T>(ref reader, set, true);

    /// <summary>Reads integer sorted set JSON.</summary>
    /// <typeparam name="TOptions">The compiled serialization options.</typeparam>
    /// <typeparam name="T">The value type processed by the operation.</typeparam>
    /// <param name="reader">The reader positioned at the input value.</param>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="retain">Whether to use the existing count as the initial capacity before clearing.</param>
    /// <returns>Whether the input satisfies the read integer sorted set JSON check.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadIntegerSortedSetJson<TOptions, T>(scoped ref LuminPackJsonReader reader, SortedSet<T> set, bool retain = false)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        if ((typeof(T) != typeof(int) && typeof(T) != typeof(long)) || !CanRebuildSortedSet(set) || !retain && set.Count != 0)
            return false;

#if NET8_0_OR_GREATER
        if (reader.TryRentIntegerArray<TOptions, T>(out var run, out int length))
        {
            try
            {
                var nodes = retain ? ClearSortedSet(set, length) : default;
                if (!TryRefillSortedSet(set, run, length, nodes))
                {
                    for (int index = 0; index < length; index++)
                        set.Add(run[index]);
                }
                return true;
            }
            finally
            {
                ArrayPool<T>.Shared.Return(run);
            }
        }
#endif
        int capacity = retain ? set.Count : reader.GetArrayLengthHint<TOptions>();
        if (capacity < 16)
            return false;
        var prior = retain ? ClearSortedSet(set, capacity) : default;
        var items = ArrayPool<T>.Shared.Rent(capacity);
        int count = 0;
        bool streaming = false;
        try
        {
            try
            {
                while (reader.Read<TOptions>())
                {
                    if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ArrayEnd)
                        break;
                    if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ObjectEnd)
                        continue;

                    T item = reader.Read<T, TOptions>();
                    if (!streaming)
                    {
                        if (count < items.Length && (count == 0 || Comparer<T>.Default.Compare(items[count - 1], item) < 0))
                        {
                            items[count++] = item;
                            continue;
                        }

                        // A hint is never a parsing bound. The first duplicate, decrease or excess resumes Add in input order.
                        streaming = true;
                        AddPrefix();
                    }
                    set.Add(item);
                }
            }
            catch (Exception exception)
            {
                if (!streaming)
                    AddPrefix();
                LuminPackExceptionHelper.Rethrow(exception);
            }

            if (!streaming && count != 0 && (!prior.Present || !prior.TryRestore(set, items, count, count)))
                PublishOrderedSortedSet(set, items, count);
            return true;
        }
        finally
        {
            ArrayPool<T>.Shared.Return(items);
        }

        void AddPrefix()
        {
            for (int i = 0; i < count; i++)
                set.Add(items[i]);
        }
    }

    /// <summary>Copies a sorted dictionary's pairs in key order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The dictionary to copy.</param>
    /// <param name="destination">Storage for at least <c>dictionary.Count</c> pairs.</param>
    public static void CopyTo<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary, Span<KeyValuePair<TKey, TValue>> destination) where TKey : notnull
    {
        if (dictionary.GetType() == typeof(SortedDictionary<TKey, TValue>) && SortedDictionaryLayout<TKey, TValue>.Available)
        {
            var nodes = SortedSetLayout<KeyValuePair<TKey, TValue>>.Nodes;
            object set = Field<object>(dictionary, SortedDictionaryLayout<TKey, TValue>.Set);
            CopyRedBlack(Field<object?>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Root), in nodes, destination);
            return;
        }
        int position = 0;
        foreach (var pair in dictionary)
            destination[position++] = pair;
    }

    /// <summary>Copies immutable list elements in their public sequence order.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The immutable list to copy.</param>
    /// <param name="destination">Storage for at least the list count.</param>
    public static void CopyTo<T>(ImmutableList<T> list, Span<T> destination)
    {
        if (ImmutableListLayout<T>.Available)
        {
            WalkAvl(Field<object>(list, ImmutableListLayout<T>.Root), in ImmutableListLayout<T>.Nodes, destination, 0);
            return;
        }
        int position = 0;
        foreach (var item in list)
            destination[position++] = item;
    }

    /// <summary>Copies an immutable sorted set's items in order.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="set">The set to copy.</param>
    /// <param name="destination">Storage for at least <c>set.Count</c> elements.</param>
    public static void CopyTo<T>(ImmutableSortedSet<T> set, Span<T> destination)
    {
        if (ImmutableSortedSetLayout<T>.Available)
        {
            var nodes = ImmutableSortedSetLayout<T>.Nodes;
            WalkAvl<T>(Field<object>(set, ImmutableSortedSetLayout<T>.Root), in nodes, destination, 0);
            return;
        }
        int position = 0;
        foreach (var item in set)
            destination[position++] = item;
    }

    /// <summary>Copies an immutable sorted dictionary's pairs in key order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The dictionary to copy.</param>
    /// <param name="destination">Storage for at least <c>dictionary.Count</c> pairs.</param>
    public static void CopyTo<TKey, TValue>(ImmutableSortedDictionary<TKey, TValue> dictionary, Span<KeyValuePair<TKey, TValue>> destination) where TKey : notnull
    {
        if (ImmutableSortedDictionaryLayout<TKey, TValue>.Available)
        {
            var nodes = ImmutableSortedDictionaryLayout<TKey, TValue>.Nodes;
            WalkPairs<TKey, TValue>(Field<object>(dictionary, ImmutableSortedDictionaryLayout<TKey, TValue>.Root), in nodes, destination, 0);
            return;
        }
        int position = 0;
        foreach (var pair in dictionary)
            destination[position++] = pair;
    }

    /// <summary>Copies an immutable hash set's items in its enumeration order.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="set">The set to copy.</param>
    /// <param name="destination">Storage for at least <c>set.Count</c> elements.</param>
    public static void CopyTo<T>(ImmutableHashSet<T> set, Span<T> destination)
    {
        if (ImmutableHashSetLayout<T>.Available)
        {
            ref readonly var hash = ref ImmutableHashSetLayout<T>.Hash;
            WalkHash(Field<object>(set, ImmutableHashSetLayout<T>.Root), in hash,
                ref MemoryMarshal.GetReference(destination), destination.Length, 0);
            return;
        }
        int position = 0;
        foreach (var item in set)
            destination[position++] = item;
    }

    /// <summary>Compares the raw representations in the set's wire order, stopping at the first mismatch.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="set">The candidate sorted set.</param>
    /// <param name="items">The decoded wire values.</param>
    /// <returns>Whether every item has the same representation.</returns>
    public static bool MatchesRaw<T>(ImmutableSortedSet<T> set, ReadOnlySpan<T> items) where T : unmanaged
    {
        if (set.Count != items.Length)
            return false;
        if (ImmutableSortedSetLayout<T>.Available)
        {
            object root = Field<object>(set, ImmutableSortedSetLayout<T>.Root);
            ref readonly var offsets = ref ImmutableSortedSetLayout<T>.Nodes;
            if (items.Length == 1)
                return RawEqual(Field<T>(root, offsets.Key), items[0]);
            if (items.Length == 2)
            {
                object left = Field<object>(root, offsets.Left);
                // Either key can be the root after an edit. The empty sentinel has a null left link.
                bool rootFirst = Field<object?>(left, offsets.Left) is null;
                return RawEqual(Field<T>(rootFirst ? root : left, offsets.Key), items[0]) &&
                    RawEqual(Field<T>(rootFirst ? Field<object>(root, offsets.Right) : root, offsets.Key), items[1]);
            }
            // The left subtree size gives the root's exact in-order rank, including after an edit.
            if (items.Length > 2 && !RawEqual(Field<T>(root, offsets.Key),
                items[Field<int>(Field<object>(root, offsets.Left), offsets.Count)]))
                return false;
            return MatchAvl(root, in offsets, items, 0) == items.Length;
        }
        int index = 0;
        foreach (var item in set)
            if (!RawEqual(item, items[index++]))
                return false;
        return true;
    }

    /// <summary>Compares an in-order subtree with the remaining input prefix.</summary>
    /// <typeparam name="T">The raw key type.</typeparam>
    /// <param name="node">The subtree root.</param>
    /// <param name="offsets">The validated node field offsets.</param>
    /// <param name="items">The wire values in enumeration order.</param>
    /// <param name="index">The next wire value to compare.</param>
    /// <returns>The index just past the subtree, or a negative value on a mismatch.</returns>
    [MethodImpl(LuminPackJit.Optimized)]
    private static int MatchAvl<T>(object node, in NodeOffsets offsets, ReadOnlySpan<T> items, int index) where T : unmanaged
    {
        while (Field<object?>(node, offsets.Left) is { } left)
        {
            byte height = Field<byte>(left, offsets.Height);
            if (height == 1)
            {
                if (!RawEqual(Field<T>(left, offsets.Key), items[index++]))
                    return -1;
            }
            else if (height == 2)
            {
                object first = Field<object>(left, offsets.Left);
                if (Field<object?>(first, offsets.Left) is not null && !RawEqual(Field<T>(first, offsets.Key), items[index++]))
                    return -1;
                if (!RawEqual(Field<T>(left, offsets.Key), items[index++]))
                    return -1;
                object last = Field<object>(left, offsets.Right);
                if (Field<object?>(last, offsets.Left) is not null && !RawEqual(Field<T>(last, offsets.Key), items[index++]))
                    return -1;
            }
            else if (height > 2)
            {
                index = MatchAvl(left, in offsets, items, index);
                if (index < 0)
                    return -1;
            }
            if (!RawEqual(Field<T>(node, offsets.Key), items[index++]))
                return -1;
            node = Field<object>(node, offsets.Right);
        }
        return index;
    }

    /// <summary>Compares every storage bit, including signed zero and NaN payloads.</summary>
    /// <typeparam name="T">The unmanaged value type.</typeparam>
    /// <param name="left">The stored value.</param>
    /// <param name="right">The wire value.</param>
    /// <returns>Whether the two raw representations match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool RawEqual<T>(T left, T right) where T : unmanaged =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref left, 1)).SequenceEqual(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref right, 1)));

    /// <summary>Copies an immutable dictionary's pairs in its enumeration order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The dictionary to copy.</param>
    /// <param name="destination">Storage for at least <c>dictionary.Count</c> pairs.</param>
    public static void CopyTo<TKey, TValue>(ImmutableDictionary<TKey, TValue> dictionary, Span<KeyValuePair<TKey, TValue>> destination) where TKey : notnull
    {
        if (ImmutableDictionaryLayout<TKey, TValue>.Available)
        {
            ref readonly var hash = ref ImmutableDictionaryLayout<TKey, TValue>.Hash;
            WalkHash(Field<object>(dictionary, ImmutableDictionaryLayout<TKey, TValue>.Root), in hash,
                ref MemoryMarshal.GetReference(destination), destination.Length, 0);
            return;
        }
        int position = 0;
        foreach (var pair in dictionary)
            destination[position++] = pair;
    }

    /// <summary>Writes an immutable list's raw elements directly into a proven output record when possible.</summary>
    /// <typeparam name="T">The unmanaged list element type.</typeparam>
    /// <param name="writer">The writer receiving the complete list record.</param>
    /// <param name="list">The non-null immutable list.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void WriteRawList<T>(ref LuminPackWriter writer, ImmutableList<T> list) where T : unmanaged
    {
        int count = list.Count;
#if NET8_0_OR_GREATER
        // Restrict direct typed stores to the same architecture-specific contract as individual scalar stores.
        if (count != 0 && (Unsafe.SizeOf<IntPtr>() == 8 || Unsafe.SizeOf<T>() <= 4) && ImmutableListLayout<T>.Available)
        {
            long width = sizeof(int) + (long)count * Unsafe.SizeOf<T>();
            if (writer.RecordRoom() >= width)
            {
                ref byte header = ref writer.Cursor;
                LuminPackWriter.Write<int>(ref header, count);
                var output = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, T>(ref Unsafe.Add(ref header, sizeof(int))), count);
                WalkAvl(Field<object>(list, ImmutableListLayout<T>.Root), in ImmutableListLayout<T>.Nodes, output, 0);
                writer.Advance((int)width);
                return;
            }
        }
#endif
        WriteStaged(ref writer, list, count);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteStaged(ref LuminPackWriter writer, ImmutableList<T> list, int count)
        {
            if (count == 0)
            {
                writer.Write<T>(ReadOnlySpan<T>.Empty, 0);
                return;
            }
            var items = LuminStaging<T>.Rent(count);
            try
            {
                list.CopyTo(items);
                writer.Write<T>(items.AsSpan(0, count), count);
            }
            finally
            {
                LuminStaging<T>.Return(items, count);
            }
        }
    }

    /// <summary>Writes a sorted set of raw elements as the count followed by the elements in order.</summary>
    /// <typeparam name="T">The raw element type, written as its storage.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    /// <remarks>The node walk stores into the reserved output directly where a typed store of the element is permitted.</remarks>
    public static void WriteRaw<T>(ref LuminPackWriter writer, SortedSet<T> set) where T : unmanaged
    {
        int count = set.Count;
        if (TryReserveRaw<T>(ref writer, count, out var destination))
        {
            CopyTo(set, destination);
            CompleteRaw<T>(ref writer, count);
            return;
        }
        var pooled = LuminStaging<T>.Rent(count);
        try
        {
            CopyTo(set, pooled.AsSpan(0, count));
            writer.Write<T>(new ReadOnlySpan<T>(pooled, 0, count), count);
        }
        finally
        {
            LuminStaging<T>.Return(pooled, count); }
    }

    /// <summary>Writes an immutable sorted set of raw elements as the count followed by the elements in order.</summary>
    /// <typeparam name="T">The raw element type, written as its storage.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    /// <remarks>The node walk stores into the reserved output directly where a typed store of the element is permitted.</remarks>
    public static void WriteRaw<T>(ref LuminPackWriter writer, ImmutableSortedSet<T> set) where T : unmanaged
    {
        int count = set.Count;
        if (TryReserveRaw<T>(ref writer, count, out var destination))
        {
            CopyTo(set, destination);
            CompleteRaw<T>(ref writer, count);
            return;
        }
        var pooled = LuminStaging<T>.Rent(count);
        try
        {
            CopyTo(set, pooled.AsSpan(0, count));
            writer.Write<T>(new ReadOnlySpan<T>(pooled, 0, count), count);
        }
        finally
        {
            LuminStaging<T>.Return(pooled, count); }
    }

    /// <summary>Writes an immutable hash set of raw elements as the count followed by the elements in enumeration order.</summary>
    /// <typeparam name="T">The raw element type, written as its storage.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    /// <remarks>The hash-tree walk stores into the reserved output directly where a typed store of the element is permitted.</remarks>
    public static void WriteRaw<T>(ref LuminPackWriter writer, ImmutableHashSet<T> set) where T : unmanaged
    {
        int count = set.Count;
        if (TryReserveRaw<T>(ref writer, count, out var destination))
        {
            CopyTo(set, destination);
            CompleteRaw<T>(ref writer, count);
            return;
        }
        var pooled = LuminStaging<T>.Rent(count);
        try
        {
            CopyTo(set, pooled.AsSpan(0, count));
            writer.Write<T>(new ReadOnlySpan<T>(pooled, 0, count), count);
        }
        finally
        {
            LuminStaging<T>.Return(pooled, count); }
    }

    /// <summary>Reserves a raw record and writes its count, exposing the element block as typed storage.</summary>
    /// <remarks>On 32-bit targets only elements of at most four bytes use typed stores; larger ones keep the block copy.</remarks>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="count">The number of items.</param>
    /// <param name="destination">Storage receiving the items in enumeration order.</param>
    /// <returns>Whether the operation used the located storage.</returns>
    private static bool TryReserveRaw<T>(ref LuminPackWriter writer, int count, out Span<T> destination) where T : unmanaged
    {
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 || Unsafe.SizeOf<T>() <= 4)
        {
            writer.EnsureAdditionalCapacity(checked(sizeof(int) + count * Unsafe.SizeOf<T>()));
            LuminPackWriter.Write<int>(ref writer.Cursor, count);
            destination = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
                ref Unsafe.As<byte, T>(ref Unsafe.Add(ref writer.Cursor, sizeof(int))), count);
            return true;
        }
#endif
        destination = default;
        return false;
    }

    /// <summary>Advances past a reserved raw record through the established completed-position check.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="count">The number of items.</param>
    private static void CompleteRaw<T>(ref LuminPackWriter writer, int count) where T : unmanaged
        => writer.AdvanceSafe(sizeof(int) + count * Unsafe.SizeOf<T>());

    /// <summary>Builds a fresh default-comparer set from strictly ascending elements without a second array.</summary>
    /// <typeparam name="T">The framework element storage selected by the generator.</typeparam>
    /// <param name="items">The fully parsed elements, which remain owned by the caller.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>A fresh default-comparer set with the original constructor's element semantics.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static SortedSet<T> CreateSortedSet<T>(T[] items, int count)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count == 0)
            return new SortedSet<T>();
#if NET8_0_OR_GREATER
        // Native publication retains the public construction rather than rooting a new dynamic node allocator.
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return new SortedSet<T>(new ArraySegment<T>(items, 0, count));
#endif
        if (SortedSetLayout<T>.Available && (count == 1 || IsStrictlyAscending(items, count)))
        {
            var result = new SortedSet<T>();
            var offsets = SortedSetLayout<T>.Nodes;
            object? root = BuildRedBlack(in offsets, items, count);
            Field<object?>(result, SortedSetLayout<T>.Root) = root;
            Field<int>(result, SortedSetLayout<T>.Count) = count;
            return result;
        }
        return new SortedSet<T>(new ArraySegment<T>(items, 0, count));
    }

    /// <summary>Checks whether an exact empty-or-mutable default-comparer set supports ordered reconstruction.</summary>
    /// <typeparam name="T">The statically approved framework element type.</typeparam>
    /// <param name="set">The original destination.</param>
    /// <returns>Whether direct ordered reconstruction is available without replacing the destination.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool CanRebuildSortedSet<T>(SortedSet<T> set)
    {
#if NET8_0_OR_GREATER
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return false;
#endif
        return set.GetType() == typeof(SortedSet<T>) && ReferenceEquals(set.Comparer, Comparer<T>.Default) &&
            (typeof(T) != typeof(string) || System.Globalization.CultureInfo.CurrentCulture.GetType() == typeof(System.Globalization.CultureInfo)) && SortedSetLayout<T>.Available;
    }

    /// <summary>Links ordered elements into an already cleared destination, retaining its comparer and identity.</summary>
    /// <typeparam name="T">The statically approved framework element type.</typeparam>
    /// <param name="set">The cleared exact default-comparer set.</param>
    /// <param name="items">The complete parsed element block, owned by the caller.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>Whether direct construction succeeded; false leaves the set empty for original Add semantics.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryRebuildSortedSet<T>(SortedSet<T> set, T[] items, int count) =>
        TryRefillSortedSet(set, items, count, default);

    /// <summary>Publishes ordered set entries with optional storage from a prior clear.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="set">The destination set.</param>
    /// <param name="items">The staged values.</param>
    /// <param name="count">The number of items to publish.</param>
    /// <param name="prior">The nodes captured during clearing.</param>
    /// <returns>Whether ordered publication succeeded.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryRefillSortedSet<T>(SortedSet<T> set, T[] items, int count, SortedRefill prior)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (set.Count != 0 || !CanRebuildSortedSet(set))
            return false;
        if (count == 0)
            return true;
        if (count > 1 && !IsStrictlyAscending(items, count))
            return false;
        if (!prior.Present || !prior.TryRestore(set, items, count, count))
            PublishOrderedSortedSet(set, items, count);
        return true;
    }

    /// <summary>Publishes ordered sorted set.</summary>
    /// <typeparam name="T">The value type processed by the operation.</typeparam>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="items">The items supplied to <c>PublishOrderedSortedSet</c>.</param>
    /// <param name="count">The number of items to process.</param>
    private static void PublishOrderedSortedSet<T>(SortedSet<T> set, T[] items, int count)
    {
        var offsets = SortedSetLayout<T>.Nodes;
        object? root = BuildRedBlack(in offsets, items, count);
        Field<object?>(set, SortedSetLayout<T>.Root) = root;
        Field<int>(set, SortedSetLayout<T>.Count) = count;
        Field<int>(set, SortedSetLayout<T>.Version) = unchecked(Field<int>(set, SortedSetLayout<T>.Version) + count);
    }

#if NET10_0_OR_GREATER
    /// <summary>Builds a default-comparer immutable set from a short, privately staged block.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="items">The complete, stable input in wire order.</param>
    /// <returns>The same set as the array-based constructor.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ImmutableSortedSet<T> CreateImmutableSortedSet<T>(ReadOnlySpan<T> items) where T : unmanaged
    {
        if (items.IsEmpty || !typeof(T).IsPrimitive || !BclTrees.ImmutableSortedSet<T>.Available)
            return BuildStagedSet(items);
        if (items.Length == 1)
            return BclTrees.ImmutableSortedSet<T>.Single(items[0]);

        // Only primitive comparisons can run before staging a fallback. Equal keys
        // need the framework's ordinary choice of representative and cardinality.
        var comparer = Comparer<T>.Default;
        for (int i = 1; i < items.Length; i++)
            if (comparer.Compare(items[i - 1], items[i]) >= 0)
                return BuildStagedSet(items);

        return items.Length == 2
            ? BclTrees.ImmutableSortedSet<T>.Pair(items[0], items[1])
            : BclTrees.ImmutableSortedSet<T>.Build(items, items.Length);
    }

    /// <summary>Uses the ordinary array path for noncanonical input or an unavailable constructor.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="items">The complete staged input.</param>
    /// <returns>The completed immutable set.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ImmutableSortedSet<T> BuildStagedSet<T>(ReadOnlySpan<T> items) where T : unmanaged
    {
        var buffer = LuminStaging<T>.Rent(items.Length);
        try
        {
            items.CopyTo(buffer);
            return CreateImmutableSortedSet(buffer, items.Length);
        }
        finally
        {
            LuminStaging<T>.Return(buffer, items.Length);
        }
    }
#endif

    /// <summary>Builds an immutable sorted set with the default comparer from items.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The items, in the order they were read.</param>
    /// <param name="count">The number of items, at least one.</param>
    /// <returns>A set equal to the one its sorted construction produces from the same items.</returns>
    /// <remarks>Strictly ascending items link a balanced tree of frozen nodes in one pass; any other input uses the sorted
    /// construction, which sorts and removes duplicates.</remarks>
    public static ImmutableSortedSet<T> CreateImmutableSortedSet<T>(T[] items, int count)
    {
        if (count == 1 && items is { Length: > 0 })
        {
#if NET10_0_OR_GREATER
            if (typeof(T).IsPrimitive && BclTrees.ImmutableSortedSet<T>.Available)
                return BclTrees.ImmutableSortedSet<T>.Single(items[0]);
#endif
            return ImmutableSortedSet.Create<T>(items[0]);
        }
#if NET10_0_OR_GREATER
        if (count == 2 && typeof(T).IsPrimitive && items is { Length: >= 2 } && BclTrees.ImmutableSortedSet<T>.Available)
        {
            T first = items[0];
            T last = items[1];
            if (Comparer<T>.Default.Compare(first, last) < 0)
                return BclTrees.ImmutableSortedSet<T>.Pair(first, last);
            return ImmutableSortedSet.CreateRange(new ArraySegment<T>(items, 0, count));
        }
        if (count > 1 && BclTrees.ImmutableSortedSet<T>.Available && IsStrictlyAscending(items, count))
            return BclTrees.ImmutableSortedSet<T>.Build(items, count);
#endif
        if (count > 1 && ImmutableSortedSetLayout<T>.Available && IsStrictlyAscending(items, count))
        {
            var result = ImmutableSortedSet.Create(items[0]);
            var offsets = ImmutableSortedSetLayout<T>.Nodes;
            object node = Field<object>(result, ImmutableSortedSetLayout<T>.Root);
            BuildItems(node, in offsets, items, count);
            return result;
        }
        return ImmutableSortedSet.CreateRange(new ArraySegment<T>(items, 0, count));
    }

#if NET10_0_OR_GREATER
    /// <summary>Replaces a distinct default-comparer key while keeping unaffected frozen branches.</summary>
    /// <typeparam name="T">The key type.</typeparam>
    /// <param name="source">The previous immutable set.</param>
    /// <param name="previous">The key removed from the input.</param>
    /// <param name="replacement">The key now occupying that input position.</param>
    /// <returns>The result of removing the old key and adding the replacement.</returns>
    public static ImmutableSortedSet<T> ReplaceImmutableSetItem<T>(ImmutableSortedSet<T> source, T previous, T replacement)
    {
        if (source.Count >= 8 && DefaultOrdering<T>.CallbackFree && ReferenceEquals(source.KeyComparer, Comparer<T>.Default) &&
            BclTrees.ImmutableSortedSet<T>.Available && CompactTree<T, SetShape>.Available)
        {
            object root = Field<object>(source, ImmutableSortedSetLayout<T>.Root);
            object? edited = BclTrees.ImmutableSortedSet<T>.Replace(root, previous, replacement);
            if (edited is not null)
                return BclTrees.ImmutableSortedSet<T>.Wrap(edited, source.KeyComparer);
        }
        return source.Remove(previous).Add(replacement);
    }

    /// <summary>Links a completed JSON integer set when its input is strictly ascending.</summary>
    /// <param name="items">The staged elements.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>The completed set, or null to continue with the ordinary builder.</returns>
    public static ImmutableSortedSet<int>? CreateOrderedSetIfSupported(int[] items, int count) =>
        CreateOrderedSetIfSupported<int>(items, count);

    /// <summary>Links a buffered JSON set when the default ordering has no user callbacks.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The staged elements.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>The completed set, or null to continue with the ordinary builder.</returns>
    public static ImmutableSortedSet<T>? CreateOrderedSetIfSupported<T>(T[] items, int count)
    {
        if (typeof(T) == typeof(string))
            return (ImmutableSortedSet<T>?)(object?)CreateOrderedSetIfSupported((string[])(object)items, count);
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        return DefaultOrdering<T>.CallbackFree && CanLinkOrderedSet(items, count) && IsStrictlyAscending(items, count)
            ? BclTrees.ImmutableSortedSet<T>.Build(items, count) : null;
    }

    /// <summary>Links a completed JSON string set in strictly ascending default comparer order.</summary>
    /// <param name="items">The staged strings.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>The completed set, or null to continue with the ordinary builder.</returns>
    public static ImmutableSortedSet<string>? CreateOrderedSetIfSupported(string[] items, int count)
    {
        if (count == 1 && items.Length > 0 && items[0] is not null &&
            ImmutableSortedSetLayout<string>.Available && BclTrees.ImmutableSortedSet<string>.Available)
            return BclTrees.ImmutableSortedSet<string>.Single(items[0]);
        if (!CanLinkOrderedSet(items, count) || items[0] is null)
            return null;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (culture.GetType() != typeof(System.Globalization.CultureInfo))
            return null;
        var comparison = culture.CompareInfo;
        ref string first = ref LuminPackMarshal.GetNotNullArrayReference(items);
        string previous = first;
        int i = 1;
        do
        {
            string current = Unsafe.Add(ref first, (nint)(uint)i);
            if (comparison.Compare(previous, current) >= 0)
                return null;
            previous = current;
        } while (++i < count);
        return ReferenceEquals(culture, System.Globalization.CultureInfo.CurrentCulture)
            ? BclTrees.ImmutableSortedSet<string>.Build(items, count) : null;
    }

    /// <summary>Checks the input range and the two framework tree probes before linking a JSON set.</summary>
    /// <typeparam name="T">The framework element type.</typeparam>
    /// <param name="items">The completed staging array.</param>
    /// <param name="count">The valid element count.</param>
    /// <returns>Whether the buffer can use the framework node constructor.</returns>
    private static bool CanLinkOrderedSet<T>(T[] items, int count)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        return count > 1 && ImmutableSortedSetLayout<T>.Available && BclTrees.ImmutableSortedSet<T>.Available;
    }
#endif

    /// <summary>Completes a fresh singleton's unpublished root with balanced frozen children.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="node">The exclusively owned root of a newly constructed singleton.</param>
    /// <param name="offsets">The validated node fields.</param>
    /// <param name="items">The complete strictly ascending item block.</param>
    /// <param name="count">The positive item count.</param>
    private static void BuildItems<T>(object node, in NodeOffsets offsets, T[] items, int count)
    {
        object empty = Field<object>(node, offsets.Left);
        int middle = (count - 1) >> 1;
        Field<T>(node, offsets.Key) = items[middle];
        object left = LinkItems(empty, in offsets, items, 0, middle - 1);
        object right = LinkItems(empty, in offsets, items, middle + 1, count - 1);
        Seal(node, left, right, in offsets);
    }

    /// <summary>Links an AVL subtree of new frozen item nodes with subtree counts.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="empty">The collection's shared empty node.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="start">The first index of the range.</param>
    /// <param name="end">The last index of the range.</param>
    /// <returns>The root of the linked subtree.</returns>
    private static object LinkItems<T>(object empty, in NodeOffsets offsets, T[] items, int start, int end)
    {
        if (start > end)
            return empty;
        int middle = start + ((end - start) >> 1);
        object node = offsets.New();
        Field<T>(node, offsets.Key) = items[middle];
        object left = LinkItems(empty, in offsets, items, start, middle - 1);
        object right = LinkItems(empty, in offsets, items, middle + 1, end);
        Seal(node, left, right, in offsets);
        return node;
    }

    /// <summary>Checks that items ascend strictly under the default comparer, the order of a sorted set's own writes.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="count">The number of items.</param>
    /// <returns>Whether the condition holds.</returns>
    private static bool IsStrictlyAscending<T>(T[] items, int count)
    {
        if (typeof(T) == typeof(string))
        {
            var strings = (string[])(object)items;
            var culture = CultureInfo.CurrentCulture;
            if (culture.GetType() == typeof(CultureInfo))
            {
                var comparison = culture.CompareInfo;
                for (int i = 1; i < count; i++)
                    if (comparison.Compare(strings[i - 1], strings[i]) >= 0)
                        return false;
                return ReferenceEquals(culture, CultureInfo.CurrentCulture);
            }
            for (int i = 1; i < count; i++)
                if (string.Compare(strings[i - 1], strings[i], StringComparison.CurrentCulture) >= 0)
                    return false;
            return true;
        }
#if NET8_0_OR_GREATER
        if (typeof(T) == typeof(int) && System.Numerics.Vector.IsHardwareAccelerated &&
            count > System.Numerics.Vector<int>.Count && (uint)count <= (uint)items.Length)
        {
            var integers = (int[])(object)items;
            int last = count - System.Numerics.Vector<int>.Count - 1;
            int start = 0;
            do
            {
                int index = Math.Min(start, last);
                if (!System.Numerics.Vector.LessThanAll(new System.Numerics.Vector<int>(integers, index),
                    new System.Numerics.Vector<int>(integers, index + 1)))
                    return false;
                if (index == last)
                    return true;
                start += System.Numerics.Vector<int>.Count;
            } while (true);
        }
#endif
        var comparer = Comparer<T>.Default;
        for (int i = 1; i < count; i++)
            if (comparer.Compare(items[i - 1], items[i]) >= 0)
                return false;
        return true;
    }

    /// <summary>Builds an immutable sorted dictionary with the default comparers from pairs.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of pairs, at least one.</param>
    /// <returns>A dictionary equal to the one the builder produces from the same pairs.</returns>
    /// <remarks>Strictly ascending keys link a balanced tree of frozen nodes in one pass; any other input adds the pairs through
    /// the builder, which throws for duplicate keys as before.</remarks>
    public static ImmutableSortedDictionary<TKey, TValue> CreateImmutableSortedDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count) where TKey : notnull =>
        BuildImmutableSortedDictionary(pairs, count, replace: false);

    /// <summary>Constructs a default immutable map from staged JSON entries with indexer semantics.</summary>
    /// <typeparam name="TKey">The framework key type.</typeparam>
    /// <typeparam name="TValue">The framework value type.</typeparam>
    /// <param name="pairs">The completed input retained by the calling reader.</param>
    /// <param name="count">The number of decoded entries.</param>
    /// <returns>The immutable map after applying the entries in order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableSortedDictionary<TKey, TValue> CreateJsonImmutableSortedDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count)
        where TKey : notnull => BuildImmutableSortedDictionary(pairs, count, replace: true);

    /// <summary>Links unambiguous nodes and leaves duplicate handling to the original builder operation.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the associated values.</typeparam>
    /// <param name="pairs">The staged pairs in input order.</param>
    /// <param name="count">The number of decoded entries.</param>
    /// <param name="replace">Whether duplicate keys use assignment instead of addition.</param>
    /// <returns>The completed map with the requested duplicate policy.</returns>
    private static ImmutableSortedDictionary<TKey, TValue> BuildImmutableSortedDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count, bool replace)
        where TKey : notnull
    {
        if ((uint)count > (uint)pairs.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count == 0)
            return ImmutableSortedDictionary<TKey, TValue>.Empty;
        if (ImmutableSortedDictionaryLayout<TKey, TValue>.Available && IsStrictlyAscending(pairs, count))
            return BuildSortedDictionary(pairs, count);
        var builder = LuminImmutableBuilders.RentSortedDictionary<TKey, TValue>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (replace)
                    builder[pairs[i].Key] = pairs[i].Value;
                else
                    builder.Add(pairs[i].Key, pairs[i].Value);
            }
            return builder.ToImmutable();
        }
        finally
        {
            LuminImmutableBuilders.ReturnSortedDictionary(builder);
        }
    }

    /// <summary>Fills a new, empty sorted dictionary with the default comparer from pairs.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">An empty dictionary; one with another comparer is filled pair by pair.</param>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of pairs.</param>
    /// <remarks>Strictly ascending keys link the red-black tree that the sorted-array construction of <see cref="SortedSet{T}"/>
    /// builds; any other input is added pair by pair, which throws for duplicate keys as before.</remarks>
    public static void FillSortedDictionary<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary, KeyValuePair<TKey, TValue>[] pairs, int count)
        where TKey : notnull => RefillSortedDictionary(dictionary, pairs, count, default);

    /// <summary>Publishes staged pairs into a cleared dictionary with optional retained tree storage.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The destination dictionary.</param>
    /// <param name="pairs">The complete staged pairs.</param>
    /// <param name="count">The number of pairs to publish.</param>
    /// <param name="prior">The nodes captured during clearing.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void RefillSortedDictionary<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary,
        KeyValuePair<TKey, TValue>[] pairs, int count, SortedRefill prior) where TKey : notnull
    {
        if ((uint)count > (uint)pairs.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count > 1 && dictionary.GetType() == typeof(SortedDictionary<TKey, TValue>) && dictionary.Count == 0 &&
            ReferenceEquals(dictionary.Comparer, Comparer<TKey>.Default) && SortedDictionaryLayout<TKey, TValue>.Available && IsStrictlyAscending(pairs, count))
        {
            if (!prior.Present || !prior.TryRestore(Field<object>(dictionary, SortedDictionaryLayout<TKey, TValue>.Set), pairs, count, 2))
                LinkSortedDictionary(dictionary, pairs, count);
            return;
        }
        for (int i = 0; i < count; i++)
            dictionary.Add(pairs[i].Key, pairs[i].Value);
    }

    /// <summary>Builds an immutable hash set with the default comparer from items.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The items, in the order they were read.</param>
    /// <param name="count">The number of items, at least one.</param>
    /// <returns>A set equal to the one the builder produces from the same items.</returns>
    /// <remarks>Items with distinct hash codes are linked into the hash tree in one pass; equal hash codes, which include
    /// duplicates, add the items through the builder.</remarks>
    public static ImmutableHashSet<T> CreateImmutableHashSet<T>(T[] items, int count)
    {
        if (count == 1)
            return ImmutableHashSet.Create<T>(items[0]);
        if (count > 1 && ImmutableHashSetLayout<T>.Available)
        {
            var keys = System.Buffers.ArrayPool<long>.Shared.Rent(count);
            try
            {
                if (TrySortHashes(items, count, keys))
                    return BuildDistinctHashSet(items, count, keys, preserveFirstHashCallback: true);
            }
            finally
            {
                System.Buffers.ArrayPool<long>.Shared.Return(keys); }
        }
        var builder = LuminImmutableBuilders.RentHashSet<T>();
        try
        {
            for (int i = 0; i < count; i++)
                builder.Add(items[i]);
            return builder.ToImmutable();
        }
        finally
        {
            LuminImmutableBuilders.ReturnHashSet(builder); }
    }

    /// <summary>Builds an immutable dictionary with the default comparers from pairs.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of pairs, at least one.</param>
    /// <returns>A dictionary equal to the one the builder produces from the same pairs.</returns>
    /// <remarks>Keys with distinct hash codes are linked into the hash tree in one pass; equal hash codes, which include
    /// duplicate keys, add the pairs through the builder, which throws for duplicates as before.</remarks>
    public static ImmutableDictionary<TKey, TValue> CreateImmutableDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count) where TKey : notnull =>
        BuildImmutableDictionary(pairs, count, replace: false);

    /// <summary>Constructs a default immutable map from staged JSON entries with indexer semantics.</summary>
    /// <typeparam name="TKey">The framework key type.</typeparam>
    /// <typeparam name="TValue">The framework value type.</typeparam>
    /// <param name="pairs">The completed input retained by the calling reader.</param>
    /// <param name="count">The number of decoded entries.</param>
    /// <returns>The immutable map after applying the entries in order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableDictionary<TKey, TValue> CreateJsonImmutableDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count)
        where TKey : notnull => BuildImmutableDictionary(pairs, count, replace: true);

    /// <summary>Links complete pairs with strictly increasing, validated default hash codes.</summary>
    /// <typeparam name="TKey">The default-comparer key.</typeparam>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <param name="pairs">The decoded key and value storage.</param>
    /// <param name="count">The number of complete entries.</param>
    /// <param name="keys">Each signed hash followed by its original unsigned index.</param>
    /// <returns>A new default-comparer map that owns all newly linked nodes.</returns>
    private static ImmutableDictionary<TKey, TValue> BuildDistinctHashDictionary<TKey, TValue>(
        KeyValuePair<TKey, TValue>[] pairs, int count, long[] keys) where TKey : notnull
    {
#if NET10_0_OR_GREATER
        if (ImmutableDictionaryConstructors<TKey, TValue>.Wrap is { } wrap)
        {
            // Every node is new, so the tree is linked whole and handed to the dictionary's own constructor.
            object root = LinkHash(ImmutableDictionaryConstructors<TKey, TValue>.EmptyTree!, ImmutableDictionaryConstructors<TKey, TValue>.EmptyList!,
                in ImmutableDictionaryLayout<TKey, TValue>.Hash, pairs, keys, 0, count - 1);
            return wrap(root, ImmutableDictionaryConstructors<TKey, TValue>.Comparers!, count);
        }
#endif
        var result = ImmutableDictionary<TKey, TValue>.Empty.Add(pairs[0].Key, pairs[0].Value);
        BuildHash<KeyValuePair<TKey, TValue>>(Field<object>(result, ImmutableDictionaryLayout<TKey, TValue>.Root),
            in ImmutableDictionaryLayout<TKey, TValue>.Hash, pairs, keys, count);
        Field<int>(result, ImmutableDictionaryLayout<TKey, TValue>.Count) = count;
        return result;
    }

    /// <summary>Links unambiguous nodes and leaves duplicate handling to the original builder operation.</summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TValue">The type of the associated values.</typeparam>
    /// <param name="pairs">The staged pairs in input order.</param>
    /// <param name="count">The number of decoded entries.</param>
    /// <param name="replace">Whether duplicate keys use assignment instead of addition.</param>
    /// <returns>The completed map with the requested duplicate policy.</returns>
    private static ImmutableDictionary<TKey, TValue> BuildImmutableDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count, bool replace)
        where TKey : notnull
    {
        if ((uint)count > (uint)pairs.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count == 0)
            return ImmutableDictionary<TKey, TValue>.Empty;
        if (count == 1)
            return ImmutableDictionary<TKey, TValue>.Empty.Add(pairs[0].Key, pairs[0].Value);
        if (count > 1 && ImmutableDictionaryLayout<TKey, TValue>.Available)
        {
            var keys = System.Buffers.ArrayPool<long>.Shared.Rent(count);
            try
            {
                if (TrySortHashes(pairs, count, keys))
                    return BuildDistinctHashDictionary(pairs, count, keys);
            }
            finally
            {
                System.Buffers.ArrayPool<long>.Shared.Return(keys); }
        }
        var builder = LuminImmutableBuilders.RentDictionary<TKey, TValue>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (replace)
                    builder[pairs[i].Key] = pairs[i].Value;
                else
                    builder.Add(pairs[i].Key, pairs[i].Value);
            }
            return builder.ToImmutable();
        }
        finally
        {
            LuminImmutableBuilders.ReturnDictionary(builder);
        }
    }

    // Each walk keeps its offsets in locals: a store through the destination could otherwise alias the offsets and force reloads.

    /// <summary>Copies a red-black subtree in order.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="destination">Storage receiving the items in enumeration order.</param>
    /// <param name="index">The next destination index, advanced past each copied item.</param>
    private static void WalkRedBlack<T>(object? node, in NodeOffsets offsets, Span<T> destination, ref int index)
    {
        int left = offsets.Left, right = offsets.Right, key = offsets.Key;
        while (node is not null)
        {
            object? child = Field<object?>(node, left);
            if (child is not null)
                WalkRedBlack(child, in offsets, destination, ref index);
            destination[index++] = Field<T>(node, key);
            node = Field<object?>(node, right);
        }
    }

    /// <summary>Chooses a checked traversal once per tree.</summary>
    /// <typeparam name="T">The element or pair stored in the node.</typeparam>
    /// <param name="node">The root of the exact collection.</param>
    /// <param name="offsets">The verified offsets of its closed node type.</param>
    /// <param name="destination">The caller's bounded output.</param>
    private static void CopyRedBlack<T>(object? node, in NodeOffsets offsets, Span<T> destination)
    {
        if (Unsafe.SizeOf<IntPtr>() == 8 && offsets.Left == CompactRedBlack<T>.Left &&
            offsets.Right == CompactRedBlack<T>.Right && offsets.Key == CompactRedBlack<T>.Key)
            CompactRedBlack<T>.Walk(node, destination);
        else
            WalkRedBlackByOffset(node, in offsets, ref MemoryMarshal.GetReference(destination), destination.Length, 0);
    }

    /// <summary>Walks a verified red-black layout using constant offsets for its element category.</summary>
    /// <typeparam name="T">The exact element or pair type.</typeparam>
    private static class CompactRedBlack<T>
    {
        // These are candidates only. CopyRedBlack checks all three against the closed node layout.
        internal static int Left => typeof(T).IsValueType ? 0 : 8;
        internal static int Right => Left + 8;
        internal static int Key => !typeof(T).IsValueType ? 0 :
            RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? 24 : 16;

        /// <summary>Visits the left child and its leaf children in this frame, then iterates to the right.</summary>
        /// <param name="node">The current node, or null.</param>
        /// <param name="destination">The caller's bounded output.</param>
        /// <returns>The unfilled tail of the destination.</returns>
        [MethodImpl(LuminPackJit.Optimized)]
        internal static Span<T> Walk(object? node, Span<T> destination)
        {
            while (node is not null)
            {
                if (Field<object?>(node, Left) is { } child)
                {
                    if (Field<object?>(child, Left) is { } before)
                        destination = CopyBranch(before, destination);
                    destination[0] = Field<T>(child, Key);
                    destination = destination.Slice(1);
                    if (Field<object?>(child, Right) is { } after)
                        destination = CopyBranch(after, destination);
                }
                destination[0] = Field<T>(node, Key);
                destination = destination.Slice(1);
                node = Field<object?>(node, Right);
            }
            return destination;

            // Both links must be absent to copy a node alone. No balance assumption is needed.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static Span<T> CopyBranch(object branch, Span<T> output)
            {
                if ((Field<object?>(branch, Left) is null) & (Field<object?>(branch, Right) is null))
                {
                    output[0] = Field<T>(branch, Key);
                    return output.Slice(1);
                }
                return Walk(branch, output);
            }
        }
    }

    /// <summary>Copies a red-black subtree in order without passing an address-taken index across recursion.</summary>
    /// <typeparam name="T">The element storage.</typeparam>
    /// <param name="node">The current node, or null.</param>
    /// <param name="offsets">The verified immutable node offsets.</param>
    /// <param name="destination">The tracked first element of the complete destination.</param>
    /// <param name="length">The complete destination length.</param>
    /// <param name="index">The next writable element index.</param>
    /// <returns>The index after this subtree.</returns>
    private static int WalkRedBlackByOffset<T>(object? node, in NodeOffsets offsets, ref T destination, int length, int index)
    {
        int left = offsets.Left, right = offsets.Right, key = offsets.Key;
        while (node is not null)
        {
            if (Field<object?>(node, left) is { } child)
            {
                // Visit the left child here so a leaf never needs its own recursive frame.
                if (Field<object?>(child, left) is { } before)
                    index = WalkRedBlackByOffset(before, in offsets, ref destination, length, index);
                MemoryMarshal.CreateSpan(ref destination, length)[index++] = Field<T>(child, key);
                if (Field<object?>(child, right) is { } after)
                    index = WalkRedBlackByOffset(after, in offsets, ref destination, length, index);
            }
            MemoryMarshal.CreateSpan(ref destination, length)[index++] = Field<T>(node, key);
            node = Field<object?>(node, right);
        }
        return index;
    }

    /// <summary>Data-relative field offsets for the compact AVL shape shared by lists and ordered sets.</summary>
    private readonly struct CompactAvlNode
    {
        internal const int Left = 0, Right = 8, Key = 16, Height = 25;

        /// <summary>Verifies the four offsets consumed by the specialized walk.</summary>
        /// <param name="offsets">The runtime layout of this closed node type.</param>
        /// <returns>Whether constant offsets can be used for the complete traversal.</returns>
        internal static bool Matches(in NodeOffsets offsets) =>
            Unsafe.SizeOf<IntPtr>() == 8 && offsets.Left == Left && offsets.Right == Right &&
            offsets.Key == Key && offsets.Height == Height;
    }

    /// <summary>Copies an AVL subtree in order, skipping the shared empty node.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="destination">Storage receiving the items in enumeration order.</param>
    /// <param name="index">The next destination index, advanced past each copied item.</param>
    /// <returns>The next destination index after this subtree.</returns>
    private static int WalkAvl<T>(object node, in NodeOffsets offsets, Span<T> destination, int index)
    {
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() && CompactAvlNode.Matches(in offsets))
            return WalkAvl<T, CompactAvlNode>(node, in offsets, destination, index);
        return WalkAvl<T, NodeOffsets>(node, in offsets, destination, index);
    }

    // An AVL subtree of height two has at most two leaves. Handle these small subtrees in place,
    // keeping checked stores in order. Typed item and pair loads avoid per-node dispatch on shared generics.
    /// <summary>Copies an AVL subtree in order, skipping the shared empty node.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <typeparam name="TLayout">The verified fixed offsets or the runtime offsets.</typeparam>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="destination">Storage receiving the items in enumeration order.</param>
    /// <param name="index">The next destination index, advanced past each copied item.</param>
    /// <returns>The next destination index after this subtree.</returns>
    [MethodImpl(LuminPackJit.Optimized)]
    private static int WalkAvl<T, TLayout>(object node, in NodeOffsets offsets, Span<T> destination, int index)
    {
        bool compact = typeof(TLayout) == typeof(CompactAvlNode);
        int left = compact ? CompactAvlNode.Left : offsets.Left;
        int right = compact ? CompactAvlNode.Right : offsets.Right;
        int key = compact ? CompactAvlNode.Key : offsets.Key;
        int height = compact ? CompactAvlNode.Height : offsets.Height;
        while (Field<object?>(node, left) is { } child)
        {
            byte childHeight = Field<byte>(child, height);
            if (childHeight == 1)
                destination[index++] = Field<T>(child, key);
            else if (childHeight == 2)
            {
                object branch = Field<object>(child, left);
                if (Field<object?>(branch, left) is not null)
                    destination[index++] = Field<T>(branch, key);
                destination[index++] = Field<T>(child, key);
                branch = Field<object>(child, right);
                if (Field<object?>(branch, left) is not null)
                    destination[index++] = Field<T>(branch, key);
            }
            else if (childHeight > 2)
                index = WalkAvl<T, TLayout>(child, in offsets, destination, index);
            destination[index++] = Field<T>(node, key);
            node = Field<object>(node, right);
        }
        return index;
    }

    /// <summary>Copies an immutable sorted dictionary subtree in order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="destination">Storage receiving the items in enumeration order.</param>
    /// <param name="index">The next destination index, advanced past each copied item.</param>
    /// <returns>The next destination index after this subtree.</returns>
    [MethodImpl(LuminPackJit.Optimized)]
    private static int WalkPairs<TKey, TValue>(object node, in NodeOffsets offsets, Span<KeyValuePair<TKey, TValue>> destination, int index)
    {
        int left = offsets.Left, right = offsets.Right, key = offsets.Key, value = offsets.Value, height = offsets.Height;
        while (Field<object?>(node, left) is { } child)
        {
            byte childHeight = Field<byte>(child, height);
            if (childHeight == 1)
                destination[index++] = ReadAvlPair<TKey, TValue>(child, key, value);
            else if (childHeight == 2)
            {
                object branch = Field<object>(child, left);
                if (Field<object?>(branch, left) is not null)
                    destination[index++] = ReadAvlPair<TKey, TValue>(branch, key, value);
                destination[index++] = ReadAvlPair<TKey, TValue>(child, key, value);
                branch = Field<object>(child, right);
                if (Field<object?>(branch, left) is not null)
                    destination[index++] = ReadAvlPair<TKey, TValue>(branch, key, value);
            }
            else if (childHeight > 2)
                index = WalkPairs(child, in offsets, destination, index);
            destination[index++] = ReadAvlPair<TKey, TValue>(node, key, value);
            node = Field<object>(node, right);
        }
        return index;
    }

    /// <summary>Reads a complete pair from the same immutable node.</summary>
    /// <typeparam name="TKey">The dictionary key type.</typeparam>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <param name="node">The nonempty dictionary node.</param>
    /// <param name="key">The validated key offset.</param>
    /// <param name="value">The validated value offset.</param>
    /// <returns>The pair in the framework's enumeration order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static KeyValuePair<TKey, TValue> ReadAvlPair<TKey, TValue>(object node, int key, int value) =>
        new(Field<TKey>(node, key), Field<TValue>(node, value));

    /// <summary>Candidate offsets for a reference element or an embedded value, verified before traversal.</summary>
    /// <typeparam name="T">The bucket element or dictionary pair.</typeparam>
    private static class CompactBucket<T>
    {
        internal static int First => typeof(T).IsValueType ? 8 : 0;
        internal static int Additional => typeof(T).IsValueType ? 0 : 8;
        internal static int ListLeft => typeof(T).IsValueType ? 0 : 8;
    }

    /// <summary>Offsets relative to object data and to the embedded bucket, checked for the closed node types.</summary>
    private readonly struct CompactHashNode
    {
        internal const int Left = 0, Right = 8, Height = 21, Value = 24;

        /// <summary>Checks every constant used in the specialized walk against the resolved fields.</summary>
        /// <typeparam name="T">The bucket element or dictionary pair.</typeparam>
        /// <param name="offsets">The verified runtime layout.</param>
        /// <returns>Whether the branch and collision list have the compact layout.</returns>
        internal static bool Matches<T>(in HashOffsets offsets) =>
            Unsafe.SizeOf<IntPtr>() == 8 && offsets.Tree.Left == Left && offsets.Tree.Right == Right &&
            offsets.Tree.Height == Height && offsets.Tree.Value == Value &&
            offsets.First == CompactBucket<T>.First && offsets.Additional == CompactBucket<T>.Additional &&
            offsets.List.Left == CompactBucket<T>.ListLeft;
    }

    /// <summary>Copies a hash tree in order of hash code, each bucket's first value before its additional values.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="destination">The first destination element.</param>
    /// <param name="length">The complete checked destination length.</param>
    /// <param name="index">The next destination index.</param>
    /// <returns>The next destination index after copying this subtree.</returns>
    private static int WalkHash<T>(object node, in HashOffsets offsets, ref T destination, int length, int index)
    {
        if (CompactHashNode.Matches<T>(in offsets))
            return HashTraversal<T, CompactHashNode>.Walk(node, in offsets, ref destination, length, index);
        return HashTraversal<T, HashOffsets>.Walk(node, in offsets, ref destination, length, index);
    }

    /// <summary>Keeps recursive visits and collision copies in the same closed generic context.</summary>
    /// <typeparam name="T">The stored element or dictionary pair.</typeparam>
    /// <typeparam name="TLayout">The verified compact layout or the resolved offsets.</typeparam>
    private static class HashTraversal<T, TLayout>
    {
        /// <summary>Copies a hash tree in order of hash code, each bucket's first value before its additional values.</summary>
        /// <param name="node">The current node; the shared empty node has no children.</param>
        /// <param name="offsets">The field offsets of the collection's node type.</param>
        /// <param name="destination">The first destination element.</param>
        /// <param name="length">The complete checked destination length.</param>
        /// <param name="index">The next destination index.</param>
        /// <returns>The next destination index after copying this subtree.</returns>
        [MethodImpl(LuminPackJit.Optimized)]
        internal static int Walk(object node, in HashOffsets offsets, ref T destination, int length, int index)
        {
            bool compact = typeof(TLayout) == typeof(CompactHashNode);
            int left = compact ? CompactHashNode.Left : offsets.Tree.Left;
            int right = compact ? CompactHashNode.Right : offsets.Tree.Right;
            object? child;
            while ((child = Field<object?>(node, left)) is not null)
            {
                // Keep the smaller managed walk for other layouts. The compact probe verifies the height field.
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && !compact)
                {
                    if (Field<object?>(child, left) is object grandchild)
                    {
                        // Empty nodes have null child links. A leaf contributes one bucket without another recursive frame.
                        if (Field<object?>(grandchild, left) is null && Field<object?>(Field<object>(child, right), left) is null)
                            index = CopyBucket(child, in offsets, ref destination, length, index);
                        else
                            index = Walk(child, in offsets, ref destination, length, index);
                    }
                }
                else
                {
                    byte height = Field<byte>(child, compact ? CompactHashNode.Height : offsets.Tree.Height);
                    if (height == 1)
                        index = CopyBucket(child, in offsets, ref destination, length, index);
                    else if (height == 2)
                    {
                        object branch = Field<object>(child, left);
                        if (Field<object?>(branch, left) is not null)
                            index = CopyBucket(branch, in offsets, ref destination, length, index);
                        index = CopyBucket(child, in offsets, ref destination, length, index);
                        branch = Field<object>(child, right);
                        if (Field<object?>(branch, left) is not null)
                            index = CopyBucket(branch, in offsets, ref destination, length, index);
                    }
                    else if (height > 2)
                        index = Walk(child, in offsets, ref destination, length, index);
                }
                index = CopyBucket(node, in offsets, ref destination, length, index);
                node = Field<object>(node, right);
            }
            return index;
        }

        /// <summary>Copies one hash bucket using the same checked element store and collision subtree.</summary>
        /// <param name="node">The current nonempty hash node.</param>
        /// <param name="offsets">The node and collision layouts.</param>
        /// <param name="destination">The first destination element.</param>
        /// <param name="length">The complete checked destination length.</param>
        /// <param name="index">The next destination index.</param>
        /// <returns>The next destination index after copying the bucket.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CopyBucket(object node, in HashOffsets offsets, ref T destination, int length, int index)
        {
            bool compact = typeof(TLayout) == typeof(CompactHashNode);
            ref byte bucket = ref Field<byte>(node, compact ? CompactHashNode.Value : offsets.Tree.Value);
            MemoryMarshal.CreateSpan(ref destination, length)[index++] = Field<T>(ref bucket, compact ? CompactBucket<T>.First : offsets.First);
            object list = Field<object>(ref bucket, compact ? CompactBucket<T>.Additional : offsets.Additional);
            if (Field<object?>(list, compact ? CompactBucket<T>.ListLeft : offsets.List.Left) is not null)
                index = WalkHashAdditional(list, in offsets.List, ref destination, length, index);
            return index;
        }

        /// <summary>Copies the collision subtree with the list walk and its checked span stores.</summary>
        /// <param name="node">The collision subtree.</param>
        /// <param name="offsets">The collision node layout.</param>
        /// <param name="destination">The first destination element.</param>
        /// <param name="length">The complete checked destination length.</param>
        /// <param name="index">The next destination index.</param>
        /// <returns>The next destination index after copying the subtree.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int WalkHashAdditional(object node, in NodeOffsets offsets, ref T destination, int length, int index)
        {
            return WalkAvl(node, in offsets, MemoryMarshal.CreateSpan(ref destination, length), index);
        }
    }

    /// <summary>Skips boxing non-nullable value keys on runtimes that do not fold generic null tests.</summary>
    private static class KeyNullability<TKey>
    {
        internal static readonly bool CanBeNull = default(TKey) is null;
    }

    /// <summary>Checks that keys ascend strictly under the default comparer, the order of a sorted dictionary's own writes.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of items.</param>
    /// <returns>Whether the condition holds.</returns>
    private static bool IsStrictlyAscending<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count)
    {
        if (KeyNullability<TKey>.CanBeNull && pairs[0].Key is null)
            return false;
        if (typeof(TKey) == typeof(string))
        {
            var entries = (KeyValuePair<string, TValue>[])(object)pairs;
            var culture = CultureInfo.CurrentCulture;
            if (culture.GetType() == typeof(CultureInfo))
            {
                var comparison = culture.CompareInfo;
                for (int i = 1; i < count; i++)
                    if (comparison.Compare(entries[i - 1].Key, entries[i].Key) >= 0)
                        return false;
                return ReferenceEquals(culture, CultureInfo.CurrentCulture);
            }
            // A later null key cannot follow an earlier key in strictly ascending string order.
            for (int i = 1; i < count; i++)
                if (string.Compare(entries[i - 1].Key, entries[i].Key, StringComparison.CurrentCulture) >= 0)
                    return false;
            return true;
        }
        var comparer = Comparer<TKey>.Default;
        for (int i = 1; i < count; i++)
            if ((KeyNullability<TKey>.CanBeNull && pairs[i].Key is null) || comparer.Compare(pairs[i - 1].Key, pairs[i].Key) >= 0)
                return false;
        return true;
    }

    /// <summary>Links a balanced tree of frozen nodes over strictly ascending pairs.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of items.</param>
    /// <returns>The root of the built tree.</returns>
    private static ImmutableSortedDictionary<TKey, TValue> BuildSortedDictionary<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count) where TKey : notnull
    {
#if NET10_0_OR_GREATER
        if (BclTrees.ImmutableSortedDictionary<TKey, TValue>.Available)
            return BclTrees.ImmutableSortedDictionary<TKey, TValue>.Build(pairs, count);
#endif
        var result = ImmutableSortedDictionary<TKey, TValue>.Empty.Add(pairs[0].Key, pairs[0].Value);
        var offsets = ImmutableSortedDictionaryLayout<TKey, TValue>.Nodes;
        object node = Field<object>(result, ImmutableSortedDictionaryLayout<TKey, TValue>.Root);
        object empty = Field<object>(node, offsets.Left);
        int middle = (count - 1) >> 1;
        Field<TKey>(node, offsets.Key) = pairs[middle].Key;
        Field<TValue>(node, offsets.Value) = pairs[middle].Value;
        object left = LinkPairs(empty, in offsets, pairs, 0, middle - 1);
        object right = LinkPairs(empty, in offsets, pairs, middle + 1, count - 1);
        Seal(node, left, right, in offsets);
        Field<int>(result, ImmutableSortedDictionaryLayout<TKey, TValue>.Count) = count;
        return result;
    }

    /// <summary>Links an AVL subtree of new frozen pair nodes.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="empty">The collection's shared empty node.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="start">The first index of the range.</param>
    /// <param name="end">The last index of the range.</param>
    /// <returns>The root of the linked subtree.</returns>
    private static object LinkPairs<TKey, TValue>(object empty, in NodeOffsets offsets, KeyValuePair<TKey, TValue>[] pairs, int start, int end)
    {
        if (start > end)
            return empty;
        int middle = start + ((end - start) >> 1);
        object node = offsets.New();
        Field<TKey>(node, offsets.Key) = pairs[middle].Key;
        Field<TValue>(node, offsets.Value) = pairs[middle].Value;
        object left = LinkPairs(empty, in offsets, pairs, start, middle - 1);
        object right = LinkPairs(empty, in offsets, pairs, middle + 1, end);
        Seal(node, left, right, in offsets);
        return node;
    }

    /// <summary>Completes an exclusively owned singleton root with frozen buckets ordered by hash code.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="template">The unpublished root of a newly constructed singleton.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="keys">The ordered hash keys, each holding a hash code above an item index.</param>
    /// <param name="count">The number of items.</param>
    /// <returns>The root of the built tree.</returns>
    private static object BuildHash<T>(object template, in HashOffsets offsets, T[] items, long[] keys, int count)
    {
        object empty = Field<object>(template, offsets.Tree.Left);
        object emptyList = Field<object>(ref Field<byte>(template, offsets.Tree.Value), offsets.Additional);
        int middle = (count - 1) >> 1;
        Field<int>(template, offsets.Tree.Key) = (int)(keys[middle] >> 32);
        ref byte bucket = ref Field<byte>(template, offsets.Tree.Value);
        Field<T>(ref bucket, offsets.First) = items[(int)(uint)keys[middle]];
        Field<object>(ref bucket, offsets.Additional) = emptyList;
        object left = LinkHash(empty, emptyList, in offsets, items, keys, 0, middle - 1);
        object right = LinkHash(empty, emptyList, in offsets, items, keys, middle + 1, count - 1);
        Seal(template, left, right, in offsets.Tree);
        return template;
    }

    /// <summary>Creates and links the bucket nodes of a range of ordered hash keys.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="empty">The collection's shared empty node.</param>
    /// <param name="emptyList">The shared empty list node of single-item buckets.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="keys">The ordered hash keys, each holding a hash code above an item index.</param>
    /// <param name="start">The first index of the range.</param>
    /// <param name="end">The last index of the range.</param>
    /// <returns>The root of the linked subtree.</returns>
    private static object LinkHash<T>(object empty, object emptyList, in HashOffsets offsets, T[] items, long[] keys, int start, int end)
    {
        if (start > end)
            return empty;
        int middle = start + ((end - start) >> 1);
        object left = start == middle ? empty : start + 1 == middle
            ? CreateHashNode(emptyList, in offsets, items, keys[start], empty, empty, 1)
            : LinkHash(empty, emptyList, in offsets, items, keys, start, middle - 1);
        object right = middle == end ? empty : middle + 1 == end
            ? CreateHashNode(emptyList, in offsets, items, keys[end], empty, empty, 1)
            : LinkHash(empty, emptyList, in offsets, items, keys, middle + 1, end);
        return CreateHashNode(emptyList, in offsets, items, keys[middle], left, right, end - start + 1);
    }

    /// <summary>Completes one frozen node of a median-split tree with one item per hash.</summary>
    /// <typeparam name="T">The item or dictionary pair.</typeparam>
    /// <param name="emptyList">The shared empty collision list.</param>
    /// <param name="offsets">The validated field offsets for this tree.</param>
    /// <param name="items">The decoded items in input order.</param>
    /// <param name="indexedHash">The signed hash and its original item index.</param>
    /// <param name="left">The subtree of smaller hashes.</param>
    /// <param name="right">The subtree of larger hashes.</param>
    /// <param name="count">The number of nodes in this subtree.</param>
    /// <returns>The newly linked node.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object CreateHashNode<T>(object emptyList, in HashOffsets offsets, T[] items, long indexedHash,
        object left, object right, int count)
    {
        return InitializeHashNode(offsets.Tree.New(), emptyList, in offsets, (int)(indexedHash >> 32),
            items[(int)(uint)indexedHash], left, right, count);
    }

    /// <summary>Fills one private, collision-free bucket and freezes the completed subtree.</summary>
    /// <typeparam name="T">The item or dictionary pair.</typeparam>
    /// <param name="node">The verified unpublished node.</param>
    /// <param name="emptyList">The framework sentinel for an empty collision list.</param>
    /// <param name="offsets">The verified node and bucket layout.</param>
    /// <param name="hash">The signed primary hash.</param>
    /// <param name="item">The only item with this hash.</param>
    /// <param name="left">The subtree of smaller hashes.</param>
    /// <param name="right">The subtree of larger hashes.</param>
    /// <param name="count">The element count of this median split.</param>
    /// <returns>The completed frozen node.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object InitializeHashNode<T>(object node, object emptyList, in HashOffsets offsets, int hash,
        T item, object left, object right, int count)
    {
        Field<int>(node, offsets.Tree.Key) = hash;
        ref byte bucket = ref Field<byte>(node, offsets.Tree.Value);
        Field<T>(ref bucket, offsets.First) = item;
        Field<object>(ref bucket, offsets.Additional) = emptyList;
        Field<object>(node, offsets.Tree.Left) = left;
        Field<object>(node, offsets.Tree.Right) = right;
#if NET8_0_OR_GREATER
        // The larger child of a median split always has count / 2 nodes.
        Field<byte>(node, offsets.Tree.Height) = (byte)(1 + global::System.Numerics.BitOperations.Log2((uint)count));
#else
        Field<byte>(node, offsets.Tree.Height) = (byte)(1 + Math.Max(Field<byte>(left, offsets.Tree.Height), Field<byte>(right, offsets.Tree.Height)));
#endif
        Field<bool>(node, offsets.Tree.Frozen) = true;
        return node;
    }

    /// <summary>Publishes an AVL node's children, its height and its frozen state.</summary>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <param name="left">The left subtree.</param>
    /// <param name="right">The right subtree.</param>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    private static void Seal(object node, object left, object right, in NodeOffsets offsets)
    {
        Field<object>(node, offsets.Left) = left;
        Field<object>(node, offsets.Right) = right;
        Field<byte>(node, offsets.Height) = (byte)(1 + Math.Max(Field<byte>(left, offsets.Height), Field<byte>(right, offsets.Height)));
        Field<bool>(node, offsets.Frozen) = true;
        if (offsets.Counted)
            Field<int>(node, offsets.Count) = 1 + Field<int>(left, offsets.Count) + Field<int>(right, offsets.Count);
    }

    /// <summary>Replaces an empty sorted dictionary's tree with the one the sorted-array construction builds.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The dictionary.</param>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of items.</param>
    private static void LinkSortedDictionary<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary, KeyValuePair<TKey, TValue>[] pairs, int count) where TKey : notnull
    {
        object set = Field<object>(dictionary, SortedDictionaryLayout<TKey, TValue>.Set);
        var offsets = SortedSetLayout<KeyValuePair<TKey, TValue>>.Nodes;
        ref object? root = ref Field<object?>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Root);
        int versionIncrement = 2;
        if (root is not null || pairs[0].Key is null)
        {
            // Keep the real insertion if a comparison populated the tree or Add must reject the key.
            dictionary.Add(pairs[0].Key, pairs[0].Value);
            versionIncrement = 1;
        }
        root = BuildRedBlack(in offsets, pairs, count);
        Field<int>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Count) = count;
        ref int version = ref Field<int>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Version);
        version = unchecked(version + versionIncrement);
    }

    private const byte Black = 0;
    private const byte Red = 1;

    /// <summary>Builds the red-black tree of strictly ascending items, through the set's own sorted-array construction where
    /// it is bound.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="items">The items, in order.</param>
    /// <param name="count">The number of items, at least one.</param>
    /// <returns>The root of the built tree.</returns>
    private static object? BuildRedBlack<T>(in NodeOffsets offsets, T[] items, int count)
    {
#if NET10_0_OR_GREATER
        if (BclTrees.SortedSet<T>.Available)
        {
            // Run 44213256237 measured the typed builder against the framework on Xeon 6975P-C, EPYC 9V74 and
            // two EPYC 9V45 runners. Across 512, 1024, 2048 and 4096 strings, fresh and reused sets retained their
            // allocations. The bound is the largest measured size, including a complete extra tree level at 4096.
            const int typedStringLimit = 4096;
            if (typeof(T).IsClass && (typeof(T) != typeof(string) || count <= typedStringLimit) && count > 1 &&
                count <= int.MaxValue / 2 && (uint)count <= (uint)items.Length &&
                TypedSortedSetNodes<T>.Factory is { } construct)
                return construct(ref MemoryMarshal.GetArrayDataReference(items), 0, count - 1, null);
            return BclTrees.SortedSet<T>.Build(items, count);
        }
#endif
        return LinkRedBlack(in offsets, items, 0, count - 1, null);
    }

    /// <summary>Builds the red-black tree that <see cref="SortedSet{T}"/> constructs from a sorted array.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="start">The first index of the range.</param>
    /// <param name="end">The last index of the range.</param>
    /// <param name="redNode">A red node attached as the leftmost child of the range, or null.</param>
    /// <returns>The root of the linked subtree.</returns>
    private static object? LinkRedBlack<T>(in NodeOffsets offsets, T[] items, int start, int end, object? redNode)
    {
        int size = end - start + 1;
        object root;
        switch (size)
        {
            case 0:
                return null;
            case 1:
                root = NewNode(in offsets, items[start], Black);
                if (redNode is not null)
                    Field<object?>(root, offsets.Left) = redNode;
                break;
            case 2:
                root = NewNode(in offsets, items[start], Black);
                Field<object?>(root, offsets.Right) = NewNode(in offsets, items[end], Red);
                if (redNode is not null)
                    Field<object?>(root, offsets.Left) = redNode;
                break;
            case 3:
                root = NewNode(in offsets, items[start + 1], Black);
                object left = NewNode(in offsets, items[start], Black);
                Field<object?>(root, offsets.Left) = left;
                Field<object?>(root, offsets.Right) = NewNode(in offsets, items[end], Black);
                if (redNode is not null)
                    Field<object?>(left, offsets.Left) = redNode;
                break;
            default:
                int middle = (start + end) / 2;
                root = NewNode(in offsets, items[middle], Black);
                Field<object?>(root, offsets.Left) = LinkRedBlack(in offsets, items, start, middle - 1, redNode);
                Field<object?>(root, offsets.Right) = size % 2 == 0
                    ? LinkRedBlack(in offsets, items, middle + 2, end, NewNode(in offsets, items[middle + 1], Red))
                    : LinkRedBlack(in offsets, items, middle + 1, end, null);
                break;
        }
        return root;
    }

    /// <summary>Creates a red-black node of the collection's own node type.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="offsets">The field offsets of the collection's node type.</param>
    /// <param name="item">The node's item.</param>
    /// <param name="color">The red-black color.</param>
    /// <returns>The new node.</returns>
    private static object NewNode<T>(in NodeOffsets offsets, T item, byte color)
    {
        object node = offsets.New();
        Field<T>(node, offsets.Key) = item;
        Field<object?>(node, offsets.Left) = null;
        Field<object?>(node, offsets.Right) = null;
        Field<byte>(node, offsets.Color) = color;
        return node;
    }

    /// <summary>Orders items by their default hash codes, with the item index in the low half.</summary>
    /// <returns>Whether every hash code is distinct, so each bucket holds one item.</returns>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The items, in the order they were read or stored.</param>
    /// <param name="count">The number of items.</param>
    /// <param name="keys">Caller-owned storage for a hash code above each item index.</param>
    private static bool TrySortHashes<T>(T[] items, int count, long[] keys)
    {
        if (count > 0)
        {
            var comparer = EqualityComparer<T>.Default;
            long previous = long.MinValue;
            bool ordered = true;
            int i = 0;
            do
            {
                var item = items[i];
                long current = (long)(item is null ? 0 : comparer.GetHashCode(item)) << 32;
                ordered &= previous < current;
                keys[i] = current | (uint)i;
                previous = current;
            } while (++i < count);
            if (ordered)
                return true;
        }
        return SortDistinct(keys, count);
    }

    /// <summary>Orders pairs by their keys' default hash codes, with the pair index in the low half.</summary>
    /// <returns>Whether every key hash code is distinct, so each bucket holds one pair.</returns>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="pairs">The pairs, in the order they were read.</param>
    /// <param name="count">The number of items.</param>
    /// <param name="keys">Caller-owned storage for a hash code above each pair index.</param>
    private static bool TrySortHashes<TKey, TValue>(KeyValuePair<TKey, TValue>[] pairs, int count, long[] keys)
    {
        if (count > 0)
        {
            var comparer = EqualityComparer<TKey>.Default;
            long previous = long.MinValue;
            bool ordered = true;
            int i = 0;
            do
            {
                var key = pairs[i].Key;
                if (KeyNullability<TKey>.CanBeNull && key is null)
                    return false;
                long current = (long)comparer.GetHashCode(key!) << 32;
                ordered &= previous < current;
                keys[i] = current | (uint)i;
                previous = current;
            } while (++i < count);
            if (ordered)
                return true;
        }
        return SortDistinct(keys, count);
    }

    /// <summary>Orders hash keys, skipping the sort for the hash order a LuminPack write produces.</summary>
    /// <returns>Whether every hash code is distinct; the caller retains ownership of the supplied storage.</returns>
    /// <param name="keys">The ordered hash keys, each holding a hash code above an item index.</param>
    /// <param name="count">The number of items.</param>
    private static bool SortDistinct(long[] keys, int count)
    {
        int i = 1;
        if (i < count)
        {
            int previousHash = (int)(keys[0] >> 32);
            do
            {
                int hash = (int)(keys[i] >> 32);
                if (previousHash >= hash)
                    break;
                previousHash = hash;
            } while (++i < count);
        }
        if (i == count)
            return true;
        if (i < count && IsOrderedFrom(keys, i, count))
            return false;
#if NETSTANDARD2_1
        if (LegacyHashSort.Enabled)
            SortHashKeys(keys, count);
        else
            Array.Sort(keys, 0, count);
#elif NET8_0_OR_GREATER
        OrderHashKeys(keys, count);
#else
        Array.Sort(keys, 0, count);
#endif
        for (i = 1; i < count; i++)
            if ((int)(keys[i - 1] >> 32) == (int)(keys[i] >> 32))
            {
#if NET8_0_OR_GREATER
                // Stable hash passes preserve the input order of ties. Decoded indices already
                // increase, but a reordered prefix may contain a later out-of-order bucket.
                if (!IsOrderedFrom(keys, i, count))
                    Array.Sort(keys, 0, count);
#endif
                return false;
            }
        return true;
    }

    /// <summary>Checks the remaining packed keys, including the index words of equal hashes.</summary>
    /// <param name="keys">The hash and index records.</param>
    /// <param name="i">The first index to compare with its predecessor.</param>
    /// <param name="count">The length of the initialized prefix.</param>
    /// <returns>Whether all remaining pairs are in ascending order.</returns>
    private static bool IsOrderedFrom(long[] keys, int i, int count)
    {
        while (i < count && keys[i - 1] <= keys[i])
            i++;
        return i == count;
    }

#if NET8_0_OR_GREATER
    /// <summary>Orders hash/index records by signed hash while preserving input order inside each bucket.</summary>
    /// <param name="keys">The decoded prefix, normally in increasing original index order.</param>
    /// <param name="count">The number of initialized keys in the array.</param>
    private static void OrderHashKeys(long[] keys, int count)
    {
        if (count < 128 || count > (1 << 20))
        {
            Array.Sort(keys, 0, count);
            return;
        }

        // The low word normally increases. Four stable byte passes on the high word leave the
        // result in the original array. Flip the sign bit only on the final pass.
        long[] scratch = ArrayPool<long>.Shared.Rent(count);
        try
        {
            Span<int> next = stackalloc int[256];
            long[] input = keys;
            long[] output = scratch;
            for (int shift = 32; shift <= 56; shift += 8)
            {
                int flip = shift == 56 ? 128 : 0;
                next.Clear();
                for (int i = 0; i < count; i++)
                    next[(int)(input[i] >> shift) & 255]++;
                int position = 0;
                for (int bucket = 0; bucket < 256; bucket++)
                {
                    int slot = bucket ^ flip;
                    int size = next[slot];
                    next[slot] = position;
                    position += size;
                }
                for (int i = 0; i < count; i++)
                {
                    long key = input[i];
                    output[next[(int)(key >> shift) & 255]++] = key;
                }
                (input, output) = (output, input);
            }
        }
        finally
        {
            ArrayPool<long>.Shared.Return(scratch);
        }
    }
#endif

#if NETSTANDARD2_1
    /// <summary>Identifies legacy core libraries whose range-sort adapters can allocate a comparison delegate per call.</summary>
    private static class LegacyHashSort
    {
        internal static readonly bool Enabled = typeof(object).Assembly.GetName().Name == "mscorlib";
    }

    /// <summary>Orders the valid packed-key prefix without delegates, recursion or additional scratch storage.</summary>
    /// <param name="keys">The caller-owned ordering lease; its unused tail is preserved.</param>
    /// <param name="count">The number of initialized packed hash and original-index keys.</param>
    private static void SortHashKeys(long[] keys, int count)
    {
        for (int parent = (count >> 1) - 1; parent >= 0; parent--)
            SiftHashKey(keys, parent, count, keys[parent]);
        for (int end = count - 1; end > 0; end--)
        {
            long value = keys[end];
            keys[end] = keys[0];
            SiftHashKey(keys, 0, end, value);
        }
    }

    /// <summary>Restores the maximum heap below a displaced key using only children within the active prefix.</summary>
    /// <param name="keys">The initialized ordering storage.</param>
    /// <param name="parent">The position vacated by the displaced key.</param>
    /// <param name="count">The exclusive end of the active heap.</param>
    /// <param name="value">The key to reinsert.</param>
    private static void SiftHashKey(long[] keys, int parent, int count, long value)
    {
        while (parent < (count >> 1))
        {
            int child = (parent << 1) + 1;
            if (child + 1 < count && keys[child] < keys[child + 1])
                child++;
            if (value >= keys[child])
                break;
            keys[parent] = keys[child];
            parent = child;
        }
        keys[parent] = value;
    }
#endif

    /// <summary>Copies an object of any type, allocating the object's own type.</summary>
    /// <param name="source">The object to copy.</param>
    /// <returns>The copy.</returns>
    private static object Clone(object source)
    {
        object copy = Unsafe.As<Cloner>(source).Copy();
        if (copy.GetType() != source.GetType())
            LuminPackExceptionHelper.ThrowMessage("A storage copy produced another type.");
        return copy;
    }

    /// <summary>Runs <see cref="object.MemberwiseClone"/>, which copies by the actual type of the object it is called on.</summary>
    /// <remarks>Unsealed and not inlined, so no exact type of the receiver is assumed.</remarks>
    private class Cloner
    {
        /// <summary>Copies the receiver by its actual type.</summary>
        /// <returns>The copy.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal object Copy() => MemberwiseClone();
    }

    /// <summary>Field offsets of a tree node.</summary>
    private readonly struct NodeOffsets
    {
        internal readonly int Key, Value, Left, Right, Height, Frozen, Color, Count;
        internal readonly bool Counted;
        internal readonly Type? Type;
        private readonly Func<object>? _factory;

        /// <summary>Whether the supplied allocator returned exactly the expected framework node type.</summary>
        internal bool HasFactory => _factory is not null;

        /// <summary>Locates the named fields of a node type.</summary>
        /// <param name="node">The node type, or null when its metadata is unavailable.</param>
        /// <param name="key">The item or key field.</param>
        /// <param name="value">The value field of a pair node, or null.</param>
        /// <param name="left">The left child field.</param>
        /// <param name="right">The right child field.</param>
        /// <param name="height">The AVL height field, or null.</param>
        /// <param name="frozen">The frozen flag field, or null.</param>
        /// <param name="color">The red-black color field, or null.</param>
        /// <param name="count">The subtree count field, or null.</param>
        /// <param name="factory">Allocates the node type directly, or null to use an uninitialized-object request.</param>
        internal NodeOffsets(Type? node, string key, string? value, string left, string right, string? height, string? frozen, string? color,
            string? count = null, Func<object>? factory = null)
        {
            Type = node;
            Counted = count is not null;
            Count = count is null ? 0 : ObjectField(node, count);
            Key = ObjectField(node, key);
            Value = value is null ? 0 : ObjectField(node, value);
            Left = ObjectField(node, left);
            Right = ObjectField(node, right);
            Height = height is null ? 0 :
                FieldType(node, height) == typeof(byte) && FieldType(node, left) == node && FieldType(node, right) == node
                    ? ObjectField(node, height) : Unavailable;
            Frozen = frozen is null ? 0 : ObjectField(node, frozen);
            Color = color is null ? 0 : ObjectField(node, color);
            _factory = Verify(node, factory);
        }

        /// <summary>Keeps a direct allocation delegate only when it produces exactly the located node type.</summary>
        /// <param name="node">The located node type.</param>
        /// <param name="factory">The candidate delegate.</param>
        /// <returns>The delegate, or null when it is missing or fails.</returns>
        private static Func<object>? Verify(Type? node, Func<object>? factory)
        {
            if (node is null || factory is null)
                return null;
            try
            {
                return factory().GetType() == node ? factory : null; }
            catch
            {
                return null; }
        }

        internal bool Located => (Key | Value | Left | Right | Height | Frozen | Color | Count) >= 0 && Type is { IsAbstract: false, IsValueType: false };

        /// <summary>Allocates a node of the collection's own node type; every field the trees use is assigned afterwards.</summary>
        /// <returns>The new node.</returns>
        internal object New() => _factory is not null ? _factory() : RuntimeHelpers.GetUninitializedObject(Type!);

        /// <summary>Allocates a collision-construction node, cloning the established empty node when no direct allocator is bound.</summary>
        /// <param name="empty">The existing empty node of the exact validated node type.</param>
        /// <returns>A fresh unpublished node whose payload and links the caller completes.</returns>
        internal object New(object empty) => _factory is not null ? _factory() : Clone(empty);
    }

#if NET10_0_OR_GREATER
    /// <summary>Calls the framework's own construction of sorted trees, whose nodes it allocates directly.</summary>
    /// <remarks>The members are bound by the runtime, including under ahead-of-time compilation. Each family checks its
    /// binding once with a one-element build; a framework version without the member keeps the field-linked build.</remarks>
    private static class BclTrees
    {
        private const string Immutable = "System.Collections.Immutable";

        /// <summary>Builds the red-black tree of a sorted array exactly as <see cref="SortedSet{T}"/>'s constructor does.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        internal static class SortedSet<T>
        {
            private const string Node = "System.Collections.Generic.SortedSet`1+Node[[!0]], System.Collections";

            /// <summary>Runs the set's sorted-array construction.</summary>
            /// <param name="owner">Unused; the member is static.</param>
            /// <param name="items">The ordered items.</param>
            /// <param name="startIndex">The first index.</param>
            /// <param name="endIndex">The last index.</param>
            /// <param name="redNode">A red node to attach as the leftmost child, or null.</param>
            /// <returns>The root node.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "ConstructRootFromSortedArray")]
            [return: UnsafeAccessorType(Node)]
            private static extern object? Construct(System.Collections.Generic.SortedSet<T>? owner, T[] items, int startIndex, int endIndex,
                [UnsafeAccessorType(Node)] object? redNode);

            internal static readonly bool Available = Probe();

            /// <summary>Builds the tree of strictly ascending items.</summary>
            /// <param name="items">The items.</param>
            /// <param name="count">The number of items, at least one.</param>
            /// <returns>The root node.</returns>
            internal static object? Build(T[] items, int count) => Construct(null, items, 0, count - 1, null);

            /// <summary>Checks the binding with a one-item build.</summary>
            /// <returns>Whether the construction returns the set's own node type.</returns>
            private static bool Probe()
            {
                try
                {
                    return Construct(null, new T[1], 0, 0, null)?.GetType() == FieldType(typeof(System.Collections.Generic.SortedSet<T>), "root"); }
                catch
                {
                    return false; }
            }
        }

        /// <summary>Links verified compact scalar trees or uses the framework constructor for each frozen node.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        internal static class ImmutableSortedSet<T>
        {
            private const string Node = "System.Collections.Immutable.ImmutableSortedSet`1+Node[[!0]], " + Immutable;

            /// <summary>Creates a private empty node before linking verified scalar storage.</summary>
            /// <returns>A new node of this closed set type.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            [return: UnsafeAccessorType(Node)]
            internal static extern object Allocate();

            /// <summary>Calls the node constructor.</summary>
            /// <param name="key">The item.</param>
            /// <param name="left">The left subtree.</param>
            /// <param name="right">The right subtree.</param>
            /// <param name="frozen">Whether the node is frozen.</param>
            /// <returns>The node.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            [return: UnsafeAccessorType(Node)]
            private static extern object NewNode(T key, [UnsafeAccessorType(Node)] object left, [UnsafeAccessorType(Node)] object right, bool frozen);

            /// <summary>Calls the set constructor over a root.</summary>
            /// <param name="root">The root node.</param>
            /// <param name="comparer">The comparer.</param>
            /// <returns>The set.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            internal static extern System.Collections.Immutable.ImmutableSortedSet<T> Wrap([UnsafeAccessorType(Node)] object root, IComparer<T> comparer);

            private static readonly object? Empty = ImmutableSortedSetLayout<T>.Root >= 0
                ? Field<object>(System.Collections.Immutable.ImmutableSortedSet<T>.Empty, ImmutableSortedSetLayout<T>.Root) : null;

            internal static readonly bool Available = Probe();

            /// <summary>Copies a single path if the new key stays between its predecessor and successor.</summary>
            /// <param name="node">The root of this frozen subtree.</param>
            /// <param name="previous">The old key.</param>
            /// <param name="replacement">The new key.</param>
            /// <returns>The updated root, or null if the key is absent or changes position.</returns>
            internal static object? Replace(object node, T previous, T replacement)
            {
                object? left = Field<object?>(node, CompactAvlNode.Left);
                if (left is null)
                    return null;
                object right = Field<object>(node, CompactAvlNode.Right);
                T key = Field<T>(node, CompactAvlNode.Key);
                int before = Comparer<T>.Default.Compare(previous, key);
                int after = Comparer<T>.Default.Compare(replacement, key);
                if (before < 0)
                {
                    if (after >= 0)
                        return null;
                    var updated = Replace(left, previous, replacement);
                    return updated is null ? null : NewNode(key, updated, right, true);
                }
                if (before > 0)
                {
                    if (after <= 0)
                        return null;
                    var updated = Replace(right, previous, replacement);
                    return updated is null ? null : NewNode(key, left, updated, true);
                }
                // The search established the ancestor bounds. Check the extreme key of the
                // child on the side toward which the replacement moves.
                object edge = after < 0 ? left : right;
                if (after != 0 && !ReferenceEquals(edge, Empty))
                {
                    int direction = after < 0 ? CompactAvlNode.Right : CompactAvlNode.Left;
                    while (!ReferenceEquals(Field<object>(edge, direction), Empty))
                        edge = Field<object>(edge, direction);
                    int bound = Comparer<T>.Default.Compare(replacement, Field<T>(edge, CompactAvlNode.Key));
                    if (after < 0 ? bound <= 0 : bound >= 0)
                        return null;
                }
                return NewNode(replacement, left, right, true);
            }

            /// <summary>Links the sole key between the shared empty children.</summary>
            /// <param name="item">The only key.</param>
            /// <returns>The frozen singleton.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static System.Collections.Immutable.ImmutableSortedSet<T> Single(T item) =>
                Wrap(NewNode(item, Empty!, Empty!, true), Comparer<T>.Default);

            /// <summary>Links a strictly ascending pair using the lower median as root.</summary>
            /// <param name="first">The smaller key.</param>
            /// <param name="last">The larger key.</param>
            /// <returns>A persistent set using the default comparer.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static System.Collections.Immutable.ImmutableSortedSet<T> Pair(T first, T last) =>
                Wrap(NewNode(first, Empty!, NewNode(last, Empty!, Empty!, true), true), Comparer<T>.Default);

            /// <summary>Builds a default-comparer set of strictly ascending items.</summary>
            /// <param name="items">The items.</param>
            /// <param name="count">The number of items, at least one.</param>
            /// <returns>The set.</returns>
            internal static System.Collections.Immutable.ImmutableSortedSet<T> Build(ReadOnlySpan<T> items, int count) =>
                Wrap(CompactTree<T, SetShape>.Available
                    ? CompactTree<T, SetShape>.Link(items, 0, count, Empty!)
                    : Link(items, 0, count - 1, Empty!), Comparer<T>.Default);

            /// <summary>Links a balanced subtree.</summary>
            /// <param name="items">The items.</param>
            /// <param name="start">The first index.</param>
            /// <param name="end">The last index.</param>
            /// <param name="empty">The set's shared empty node.</param>
            /// <returns>The subtree root.</returns>
            private static object Link(ReadOnlySpan<T> items, int start, int end, object empty)
            {
                int middle = start + ((end - start) >> 1);
                return NewNode(items[middle],
                    start < middle ? Link(items, start, middle - 1, empty) : empty,
                    middle < end ? Link(items, middle + 1, end, empty) : empty, true);
            }

            /// <summary>Checks the binding with a one-item build.</summary>
            /// <returns>Whether the built set answers as one.</returns>
            private static bool Probe()
            {
                if (Empty is null)
                    return false;
                try
                {
                    // Nodes reject a null key, so a reference family relies on the value-type check of the same members.
                    if (default(T) is null)
                        return Wrap(Empty, Comparer<T>.Default).Count == 0 && ImmutableSortedSet<int>.Available;
                    // Probe the ordinary constructor even if a compact singleton could skip it.
                    return Wrap(NewNode(default!, Empty, Empty, true), Comparer<T>.Default).Count == 1;
                }
                catch
                {
                    return false; }
            }
        }

        /// <summary>Links frozen pair nodes through the node constructor, which computes each height itself.</summary>
        /// <typeparam name="TKey">The key type.</typeparam>
        /// <typeparam name="TValue">The value type.</typeparam>
        internal static class ImmutableSortedDictionary<TKey, TValue> where TKey : notnull
        {
            private const string Node = "System.Collections.Immutable.ImmutableSortedDictionary`2+Node[[!0],[!1]], " + Immutable;

            /// <summary>Calls the node constructor.</summary>
            /// <param name="key">The key.</param>
            /// <param name="value">The value.</param>
            /// <param name="left">The left subtree.</param>
            /// <param name="right">The right subtree.</param>
            /// <param name="frozen">Whether the node is frozen.</param>
            /// <returns>The node.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            [return: UnsafeAccessorType(Node)]
            private static extern object NewNode(TKey key, TValue value, [UnsafeAccessorType(Node)] object left, [UnsafeAccessorType(Node)] object right, bool frozen);

            /// <summary>Calls the dictionary constructor over a root.</summary>
            /// <param name="root">The root node.</param>
            /// <param name="count">The number of pairs.</param>
            /// <param name="keyComparer">The key comparer.</param>
            /// <param name="valueComparer">The value comparer.</param>
            /// <returns>The dictionary.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            private static extern System.Collections.Immutable.ImmutableSortedDictionary<TKey, TValue> Wrap([UnsafeAccessorType(Node)] object root, int count,
                IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer);

            private static readonly object? Empty = ImmutableSortedDictionaryLayout<TKey, TValue>.Root >= 0
                ? Field<object>(System.Collections.Immutable.ImmutableSortedDictionary<TKey, TValue>.Empty, ImmutableSortedDictionaryLayout<TKey, TValue>.Root) : null;

            internal static readonly bool Available = Probe();

            /// <summary>Builds a default-comparer dictionary of pairs with strictly ascending keys.</summary>
            /// <param name="pairs">The pairs.</param>
            /// <param name="count">The number of pairs, at least one.</param>
            /// <returns>The dictionary.</returns>
            internal static System.Collections.Immutable.ImmutableSortedDictionary<TKey, TValue> Build(KeyValuePair<TKey, TValue>[] pairs, int count)
            {
                int end = count - 1;
                object empty = Empty!;
                object root = end < 0 ? empty : Link(pairs, 0, end, empty);
                return Wrap(root, count, Comparer<TKey>.Default, EqualityComparer<TValue>.Default);
            }

            /// <summary>Links a balanced subtree.</summary>
            /// <param name="pairs">The pairs.</param>
            /// <param name="start">The first index.</param>
            /// <param name="end">The last index.</param>
            /// <param name="empty">The dictionary's shared empty node.</param>
            /// <returns>The subtree root.</returns>
            private static object Link(KeyValuePair<TKey, TValue>[] pairs, int start, int end, object empty)
            {
                int middle = start + ((end - start) >> 1);
                return NewNode(pairs[middle].Key, pairs[middle].Value,
                    start < middle ? Link(pairs, start, middle - 1, empty) : empty,
                    middle < end ? Link(pairs, middle + 1, end, empty) : empty, true);
            }

            /// <summary>Checks the binding with a one-pair build.</summary>
            /// <returns>Whether the built dictionary answers as one.</returns>
            private static bool Probe()
            {
                if (Empty is null)
                    return false;
                try
                {
                    // Nodes reject a null key, so a reference family relies on the value-type check of the same members.
                    if (default(TKey) is null)
                        return Wrap(Empty, 0, Comparer<TKey>.Default, EqualityComparer<TValue>.Default).Count == 0 && ImmutableSortedDictionary<int, int>.Available;
                    return Build(new KeyValuePair<TKey, TValue>[1], 1).Count == 1;
                }
                catch
                {
                    return false; }
            }
        }
    }
#endif

#if NET10_0_OR_GREATER
    /// <summary>Allocates hash tree and list nodes through their own constructors, which costs about half as much as an
    /// uninitialized-object request.</summary>
    /// <remarks>The accessors are bound by the runtime, including under ahead-of-time compilation; a member that a
    /// framework version lacks fails the one-time check in <see cref="NodeOffsets"/>, which then keeps the
    /// uninitialized-object request.</remarks>
    private static class NodeAllocators
    {
        private const string Immutable = "System.Collections.Immutable";

        /// <summary>Allocates immutable list nodes, which hold the additional values of a hash bucket.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        internal static class ImmutableListNode<T>
        {
            /// <summary>Calls the parameterless node constructor.</summary>
            /// <returns>The new node.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            [return: UnsafeAccessorType("System.Collections.Immutable.ImmutableList`1+Node[[!0]], " + Immutable)]
            internal static extern object New();
        }

        /// <summary>Allocates the hash tree nodes of an immutable hash set.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        internal static class ImmutableHashSetNode<T>
        {
            /// <summary>Calls the parameterless node constructor.</summary>
            /// <returns>The new node.</returns>
            [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
            [return: UnsafeAccessorType("System.Collections.Immutable.SortedInt32KeyNode`1[[System.Collections.Immutable.ImmutableHashSet`1+HashBucket[[!0]], " + Immutable + "]], " + Immutable)]
            internal static extern object New();
        }
    }
#endif

    /// <summary>Field offsets of a hash tree, its buckets and their additional-value lists.</summary>
    private readonly struct HashOffsets
    {
        internal readonly NodeOffsets Tree, List;
        internal readonly int First, Additional;

        /// <summary>Locates the hash tree, bucket and list fields of a hash collection.</summary>
        /// <param name="collection">The closed collection type.</param>
        /// <param name="tree">Allocates hash tree nodes directly, or null.</param>
        /// <param name="list">Allocates additional-value list nodes directly, or null.</param>
        internal HashOffsets(Type? collection, Func<object>? tree, Func<object>? list)
        {
            var node = FieldType(collection, "_root");
            var bucket = FieldType(node, "_value");
            var listNode = FieldType(bucket, "_additionalElements");
            Tree = new NodeOffsets(node, "_key", "_value", "_left", "_right", "_height", "_frozen", null, factory: tree);
            List = AvlList(listNode, list);
            First = ValueField(bucket, "_firstValue");
            Additional = ValueField(bucket, "_additionalElements");
        }

        internal bool Located => Tree.Located && List.Located && (First | Additional) >= 0;
    }

    /// <summary>Gets the offsets of an immutable AVL node with a subtree count.</summary>
    /// <param name="node">The current node; the shared empty node has no children.</param>
    /// <returns>The result.</returns>
    /// <param name="factory">Allocates the node type directly, or null.</param>
    private static NodeOffsets AvlList(Type? node, Func<object>? factory) => new(node, "_key", null, "_left", "_right", "_height", "_frozen", null, "_count", factory);

    /// <summary>Runs a family check, treating any failure as an unrecognized layout.</summary>
    /// <param name="check">The check to run.</param>
    /// <returns>Whether the storage behaves as the public API does.</returns>
    private static bool Check(Func<bool> check)
    {
        try
        {
            return check(); }
        catch
        {
            return false; }
    }

    // These families validate fixed Int32 fixtures. Each closed type locates its own fields first.
    // During Int32 initialization Available is still false, so its probe runs before the result can be reused.
    private static class SortedSetLayout<T>
    {
        internal static readonly int Root = ObjectField(typeof(SortedSet<T>), "root");
        internal static readonly int Count = ObjectField(typeof(SortedSet<T>), "count");
        internal static readonly int Version = ObjectField(typeof(SortedSet<T>), "version");
        internal static readonly NodeOffsets Nodes = new(FieldType(typeof(SortedSet<T>), "root"),
            "<Item>k__BackingField", null, "<Left>k__BackingField", "<Right>k__BackingField", null, null, "<Color>k__BackingField");
        internal static readonly bool Available = (Root | Count | Version) >= 0 && Nodes.Located &&
            (SortedSetLayout<int>.Available || Check(SortedSetLayout<int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            var set = new SortedSet<int> { 5, 1, 4, 2, 3 };
            if (SortedSetLayout<int>.Root < 0 || !SortedSetLayout<int>.Nodes.Located || Field<int>(set, SortedSetLayout<int>.Count) != 5)
                return false;
            var copy = new int[5];
            int index = 0;
            WalkRedBlack<int>(Field<object?>(set, SortedSetLayout<int>.Root), in SortedSetLayout<int>.Nodes, copy, ref index);
            return index == 5 && copy.AsSpan().SequenceEqual(new[] { 1, 2, 3, 4, 5 });
        }
    }

    private static class SortedDictionaryLayout<TKey, TValue> where TKey : notnull
    {
        internal static readonly int Set = ObjectField(typeof(SortedDictionary<TKey, TValue>), "_set");
        internal static readonly bool Available = Set >= 0 && SortedSetLayout<KeyValuePair<TKey, TValue>>.Available &&
            FieldType(typeof(SortedDictionary<TKey, TValue>), "_set")?.BaseType == typeof(SortedSet<KeyValuePair<TKey, TValue>>) &&
            (SortedDictionaryLayout<int, int>.Available || Check(SortedDictionaryLayout<int, int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            var filled = new SortedDictionary<int, int>();
            var pairs = new KeyValuePair<int, int>[9];
            for (int i = 0; i < pairs.Length; i++)
                pairs[i] = new(i * 2, i);
            if (SortedDictionaryLayout<int, int>.Set < 0 || !SortedSetLayout<KeyValuePair<int, int>>.Available)
                return false;
            object set = Field<object>(filled, SortedDictionaryLayout<int, int>.Set);
            ref int version = ref Field<int>(set, SortedSetLayout<KeyValuePair<int, int>>.Version);
            int initialVersion = version;
            filled.Add(pairs[0].Key, pairs[0].Value);
            if (version != initialVersion + 1)
                return false;
            filled.Clear();
            int emptyVersion = version;
            LinkSortedDictionary(filled, pairs, pairs.Length);
            if (version != emptyVersion + 2)
                return false;
            var copy = new KeyValuePair<int, int>[9];
            int index = 0;
            WalkRedBlack<KeyValuePair<int, int>>(Field<object?>(set, SortedSetLayout<KeyValuePair<int, int>>.Root),
                in SortedSetLayout<KeyValuePair<int, int>>.Nodes, copy, ref index);
            return index == 9 && copy.SequenceEqual(pairs) && filled.Count == 9 && filled.SequenceEqual(pairs) && filled[16] == 8 &&
                filled.Remove(8) && !filled.ContainsKey(8) && filled.TryAdd(9, 1) && filled.TryAdd(-1, 0) && filled.Keys.First() == -1 && filled.Count == 10;
        }
    }

    /// <summary>Checks the height convention on small framework-built trees before using it to skip recursion.</summary>
    /// <param name="node">The fixture root or one of its children.</param>
    /// <param name="offsets">The verified child and height offsets.</param>
    /// <param name="limit">A strict height bound for the small probe, decreased on every step.</param>
    /// <returns>Whether empty nodes have height zero and every parent has the expected height.</returns>
    private static bool ProbeAvlHeight(object? node, in NodeOffsets offsets, int limit = 8)
    {
        if (node is null)
            return false;
        int height = Field<byte>(node, offsets.Height);
        if (height >= limit)
            return false;
        object? left = Field<object?>(node, offsets.Left);
        object? right = Field<object?>(node, offsets.Right);
        if (height == 0)
            return left is null && right is null;
        return left is not null && right is not null &&
            height == 1 + Math.Max(Field<byte>(left, offsets.Height), Field<byte>(right, offsets.Height)) &&
            ProbeAvlHeight(left, in offsets, height) && ProbeAvlHeight(right, in offsets, height);
    }

    private static class ImmutableListLayout<T>
    {
        internal static readonly int Root = ObjectField(typeof(ImmutableList<T>), "_root");
        internal static readonly NodeOffsets Nodes = AvlList(FieldType(typeof(ImmutableList<T>), "_root"), null);
        internal static readonly bool Available = Root >= 0 && Nodes.Located &&
            FieldType(Nodes.Type, "_key") == typeof(T) && FieldType(Nodes.Type, "_left") == Nodes.Type &&
            FieldType(Nodes.Type, "_right") == Nodes.Type && Check(Probe);

        /// <summary>Verifies the empty sentinel and three in-order item addresses against the public list.</summary>
        /// <returns>Whether the closed node layout supports the read-only walk.</returns>
        private static bool Probe()
        {
            object? empty = Field<object?>(ImmutableList<T>.Empty, Root);
            if (empty is null || Field<object?>(empty, Nodes.Left) is not null || Field<object?>(empty, Nodes.Right) is not null)
                return false;
            var list = ImmutableList<T>.Empty.Add(default!).Add(default!).Add(default!);
            object? root = Field<object?>(list, Root);
            if (root is null || Field<object?>(root, Nodes.Left) is not { } left || Field<object?>(root, Nodes.Right) is not { } right)
                return false;
            return ProbeAvlHeight(root, in Nodes) &&
                ReferenceEquals(Field<object>(left, Nodes.Left), empty) && ReferenceEquals(Field<object>(left, Nodes.Right), empty) &&
                ReferenceEquals(Field<object>(right, Nodes.Left), empty) && ReferenceEquals(Field<object>(right, Nodes.Right), empty) &&
                Unsafe.AreSame(ref Field<T>(left, Nodes.Key), ref Unsafe.AsRef(in list.ItemRef(0))) &&
                Unsafe.AreSame(ref Field<T>(root, Nodes.Key), ref Unsafe.AsRef(in list.ItemRef(1))) &&
                Unsafe.AreSame(ref Field<T>(right, Nodes.Key), ref Unsafe.AsRef(in list.ItemRef(2)));
        }
    }

    private static class ImmutableSortedSetLayout<T>
    {
        internal static readonly int Root = ObjectField(typeof(ImmutableSortedSet<T>), "_root");
        internal static readonly NodeOffsets Nodes = AvlList(FieldType(typeof(ImmutableSortedSet<T>), "_root"), null);
        internal static readonly bool Available = Root >= 0 && Nodes.Located &&
            FieldType(Nodes.Type, "_key") == typeof(T) && FieldType(Nodes.Type, "_count") == typeof(int) &&
            (ImmutableSortedSetLayout<int>.Available || Check(ImmutableSortedSetLayout<int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            if (ImmutableSortedSetLayout<int>.Root < 0 || !ImmutableSortedSetLayout<int>.Nodes.Located)
                return false;
            var set = ImmutableSortedSet.Create(5, 1, 4, 2, 3);
            if (!ProbeAvlHeight(Field<object>(set, ImmutableSortedSetLayout<int>.Root), in ImmutableSortedSetLayout<int>.Nodes))
                return false;
            var copy = new int[5];
            int index = WalkAvl<int>(Field<object>(set, ImmutableSortedSetLayout<int>.Root), in ImmutableSortedSetLayout<int>.Nodes, copy, 0);
            if (index != 5 || !copy.AsSpan().SequenceEqual(new[] { 1, 2, 3, 4, 5 }))
                return false;
            var items = Enumerable.Range(-9, 19).ToArray();
            var template = ImmutableSortedSet.Create(items[0]);
            var offsets = ImmutableSortedSetLayout<int>.Nodes;
            object node = Field<object>(template, ImmutableSortedSetLayout<int>.Root);
            var built = Unsafe.As<ImmutableSortedSet<int>>(Clone(template));
            BuildItems(node, in offsets, items, items.Length);
            var modified = built.Remove(0).Add(100).Add(-100);
            return built.Count == 19 && built.SequenceEqual(items) && built[7] == -2 && built.IndexOf(9) == 18 && built.Min == -9 && built.Max == 9 &&
                modified.Count == 20 && modified[0] == -100 && !modified.Contains(0) && built.Contains(0) && built.Reverse().First() == 9;
        }
    }

    private static class ImmutableSortedDictionaryLayout<TKey, TValue> where TKey : notnull
    {
        internal static readonly int Root = ObjectField(typeof(ImmutableSortedDictionary<TKey, TValue>), "_root");
        internal static readonly int Count = ObjectField(typeof(ImmutableSortedDictionary<TKey, TValue>), "_count");
        internal static readonly NodeOffsets Nodes = new(FieldType(typeof(ImmutableSortedDictionary<TKey, TValue>), "_root"),
            "_key", "_value", "_left", "_right", "_height", "_frozen", null);
        internal static readonly bool Available = (Root | Count) >= 0 && Nodes.Located &&
            FieldType(Nodes.Type, "_key") == typeof(TKey) && FieldType(Nodes.Type, "_value") == typeof(TValue) &&
            (ImmutableSortedDictionaryLayout<int, int>.Available || Check(ImmutableSortedDictionaryLayout<int, int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            if ((ImmutableSortedDictionaryLayout<int, int>.Root | ImmutableSortedDictionaryLayout<int, int>.Count) < 0 ||
                !ImmutableSortedDictionaryLayout<int, int>.Nodes.Located)
                return false;
            var pairs = new KeyValuePair<int, int>[10];
            for (int i = 0; i < pairs.Length; i++)
                pairs[i] = new(i, i * 3);
            var source = ImmutableSortedDictionary.CreateRange(pairs);
            if (!ProbeAvlHeight(Field<object>(source, ImmutableSortedDictionaryLayout<int, int>.Root), in ImmutableSortedDictionaryLayout<int, int>.Nodes))
                return false;
            var built = BuildSortedDictionary(pairs, pairs.Length);
            var copy = new KeyValuePair<int, int>[10];
            int index = WalkPairs<int, int>(Field<object>(built, ImmutableSortedDictionaryLayout<int, int>.Root), in ImmutableSortedDictionaryLayout<int, int>.Nodes, copy, 0);
            var modified = built.Remove(4).Add(4, 1).Add(10, 30).Add(-1, 0);
            return index == 10 && copy.SequenceEqual(pairs) && built.Count == 10 && built.SequenceEqual(pairs) && built[7] == 21 &&
                modified.Count == 12 && modified[4] == 1 && built[4] == 12 && modified.Keys.SequenceEqual(Enumerable.Range(-1, 12));
        }
    }

    private static class ImmutableHashSetLayout<T>
    {
        internal static readonly int Root = ObjectField(typeof(ImmutableHashSet<T>), "_root");
        internal static readonly int Count = ObjectField(typeof(ImmutableHashSet<T>), "_count");
#if NET10_0_OR_GREATER
        internal static readonly HashOffsets Hash = new(typeof(ImmutableHashSet<T>), NodeAllocators.ImmutableHashSetNode<T>.New, NodeAllocators.ImmutableListNode<T>.New);
#else
        internal static readonly HashOffsets Hash = new(typeof(ImmutableHashSet<T>), null, null);
#endif
        internal static readonly bool Available = (Root | Count) >= 0 && Hash.Located &&
            (ImmutableHashSetLayout<int>.Available || Check(ImmutableHashSetLayout<int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            if ((ImmutableHashSetLayout<int>.Root | ImmutableHashSetLayout<int>.Count) < 0 || !ImmutableHashSetLayout<int>.Hash.Located)
                return false;
            var source = ImmutableHashSet.CreateRange(new[] { 3, -7, 11, 0, 42, int.MinValue, 5 });
            var copy = new int[source.Count];
            if (!ProbeAvlHeight(Field<object>(source, ImmutableHashSetLayout<int>.Root), in ImmutableHashSetLayout<int>.Hash.Tree))
                return false;
            int index = WalkHash(Field<object>(source, ImmutableHashSetLayout<int>.Root), in ImmutableHashSetLayout<int>.Hash,
                ref copy[0], copy.Length, 0);
            if (index != source.Count || !copy.SequenceEqual(source))
                return false;
            var items = Enumerable.Range(-20, 41).ToArray();
            var keys = System.Buffers.ArrayPool<long>.Shared.Rent(items.Length);
            try
            {
                if (!TrySortHashes(items, items.Length, keys))
                    return false;
                var template = ImmutableHashSet.Create(items[0]);
                object root = BuildHash<int>(Field<object>(template, ImmutableHashSetLayout<int>.Root), in ImmutableHashSetLayout<int>.Hash, items, keys, items.Length);
                var built = Unsafe.As<ImmutableHashSet<int>>(Clone(template));
                Field<object>(built, ImmutableHashSetLayout<int>.Root) = root;
                Field<int>(built, ImmutableHashSetLayout<int>.Count) = items.Length;
                var modified = built.Remove(0).Add(100).Add(-20);
                return built.Count == 41 && built.SetEquals(items) && built.SequenceEqual(ImmutableHashSet.CreateRange(items)) && built.Contains(-20) &&
                    !built.Contains(21) && modified.Count == 41 && modified.Contains(100) && !modified.Contains(0) && built.Contains(0);
            }
            finally
            {
                System.Buffers.ArrayPool<long>.Shared.Return(keys); }
        }
    }

    private static class ImmutableDictionaryLayout<TKey, TValue> where TKey : notnull
    {
        internal static readonly int Root = ObjectField(typeof(ImmutableDictionary<TKey, TValue>), "_root");
        internal static readonly int Count = ObjectField(typeof(ImmutableDictionary<TKey, TValue>), "_count");
#if NET10_0_OR_GREATER
        // The runtime cannot bind a type-name accessor for this two-parameter bucket node, so its tree nodes use the
        // emitted constructor call where dynamic code is compiled and the uninitialized-object request elsewhere.
        internal static readonly HashOffsets Hash = new(typeof(ImmutableDictionary<TKey, TValue>), ImmutableDictionaryConstructors<TKey, TValue>.Node,
            NodeAllocators.ImmutableListNode<KeyValuePair<TKey, TValue>>.New);
#else
        internal static readonly HashOffsets Hash = new(typeof(ImmutableDictionary<TKey, TValue>), null, null);
#endif
        internal static readonly bool Available = (Root | Count) >= 0 && Hash.Located &&
            (ImmutableDictionaryLayout<int, int>.Available || Check(ImmutableDictionaryLayout<int, int>.Probe));

        /// <summary>Checks this family's storage through its public API.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Probe()
        {
            if ((ImmutableDictionaryLayout<int, int>.Root | ImmutableDictionaryLayout<int, int>.Count) < 0 || !ImmutableDictionaryLayout<int, int>.Hash.Located)
                return false;
            var source = ImmutableDictionary.CreateRange(new[] { new KeyValuePair<int, int>(9, 1), new(-3, 2), new(77, 3), new(0, 4) });
            var copy = new KeyValuePair<int, int>[source.Count];
            if (!ProbeAvlHeight(Field<object>(source, ImmutableDictionaryLayout<int, int>.Root), in ImmutableDictionaryLayout<int, int>.Hash.Tree))
                return false;
            int index = WalkHash(Field<object>(source, ImmutableDictionaryLayout<int, int>.Root), in ImmutableDictionaryLayout<int, int>.Hash,
                ref copy[0], copy.Length, 0);
            if (index != source.Count || !copy.SequenceEqual(source))
                return false;
            var pairs = Enumerable.Range(-15, 31).Select(i => new KeyValuePair<int, int>(i, i * 5)).ToArray();
            var keys = System.Buffers.ArrayPool<long>.Shared.Rent(pairs.Length);
            try
            {
                if (!TrySortHashes(pairs, pairs.Length, keys))
                    return false;
                var template = ImmutableDictionary<int, int>.Empty.Add(pairs[0].Key, pairs[0].Value);
                object root = BuildHash<KeyValuePair<int, int>>(Field<object>(template, ImmutableDictionaryLayout<int, int>.Root), in ImmutableDictionaryLayout<int, int>.Hash, pairs, keys, pairs.Length);
                var built = Unsafe.As<ImmutableDictionary<int, int>>(Clone(template));
                Field<object>(built, ImmutableDictionaryLayout<int, int>.Root) = root;
                Field<int>(built, ImmutableDictionaryLayout<int, int>.Count) = pairs.Length;
                if (!Behaves(built, pairs))
                    return false;
#if NET10_0_OR_GREATER
                if (ImmutableDictionaryConstructors<int, int>.Wrap is { } wrap)
                {
                    object linked = LinkHash(ImmutableDictionaryConstructors<int, int>.EmptyTree!, ImmutableDictionaryConstructors<int, int>.EmptyList!,
                        in ImmutableDictionaryLayout<int, int>.Hash, pairs, keys, 0, pairs.Length - 1);
                    if (!Behaves(wrap(linked, ImmutableDictionaryConstructors<int, int>.Comparers!, pairs.Length), pairs))
                        return false;
                }
#endif
                return true;
            }
            finally
            {
                System.Buffers.ArrayPool<long>.Shared.Return(keys); }
        }

        /// <summary>Checks a built dictionary against the builder's result and its own persistent operations.</summary>
        /// <param name="built">The built dictionary.</param>
        /// <param name="pairs">The 31 distinct pairs it was built from.</param>
        /// <returns>Whether the dictionary behaves as the public construction does.</returns>
        private static bool Behaves(ImmutableDictionary<int, int> built, KeyValuePair<int, int>[] pairs)
        {
            var modified = built.Remove(3).SetItem(4, -1).Add(99, 0);
            return built.Count == 31 && built[-15] == -75 && built[15] == 75 && !built.ContainsKey(16) &&
                built.SequenceEqual(ImmutableDictionary.CreateRange(pairs)) && modified.Count == 31 && modified[4] == -1 && built[4] == 20 && !modified.ContainsKey(3);
        }
    }


}
