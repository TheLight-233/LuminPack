using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using LuminPack.Internal;
#endif
using LuminPack.Code;
using LuminPack.Security;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Interleaves a constant key and fixed-width values in one reserved region on little-endian hosts.</summary>
    /// <typeparam name="T">The fixed-width scalar whose storage matches the wire.</typeparam>
    /// <param name="key">The field number and wire type before base-128 encoding.</param>
    /// <param name="values">The contiguous array or list storage.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufExpanded<T>(uint key, scoped ReadOnlySpan<T> values) where T : unmanaged
    {
        // Generated keys are constants. Keep the width decision outside the element loop.
        if (key < 128)
            WriteProtobufShortRun((byte)key, values);
        else if (key < 16384)
            WriteProtobufShortRun((ushort)((key & 127) | 128 | ((key >> 7) << 8)), values);
        else
            WriteProtobufWideRun(key, values);
    }

    /// <summary>Encodes a three- through five-byte key once for the whole run.</summary>
    /// <typeparam name="T">The fixed-width scalar.</typeparam>
    /// <param name="key">The unencoded field key.</param>
    /// <param name="values">The contiguous values.</param>
    private void WriteProtobufWideRun<T>(uint key, scoped ReadOnlySpan<T> values) where T : unmanaged
    {
        int width = ProtobufWidth(key);
        EnsureAdditionalCapacity(checked(values.Length * (width + Unsafe.SizeOf<T>())));
        ulong tag = 0;
        StoreProtobufVarint(ref Unsafe.As<ulong, byte>(ref tag), key);
        uint low = unchecked((uint)tag);
        ref byte cursor = ref Current;
        foreach (ref readonly T value in values)
        {
            // For a three-byte key the following value overwrites byte four inside the same record.
            Write(ref cursor, in low);
            if (width == 5)
                Unsafe.Add(ref cursor, 4) = (byte)(tag >> 32);
            cursor = ref WriteReserved(ref Unsafe.Add(ref cursor, width), in value);
        }
        CommitRecords(ref cursor);
    }

    /// <summary>Inserts a short key using a byte shuffle where supported, with bounded scalar tails.</summary>
    /// <typeparam name="TTag">The byte or ushort containing the key in wire order.</typeparam>
    /// <typeparam name="T">The fixed-width scalar.</typeparam>
    /// <param name="tag">The pre-encoded key.</param>
    /// <param name="values">The contiguous values.</param>
    private void WriteProtobufShortRun<TTag, T>(TTag tag, scoped ReadOnlySpan<T> values)
        where TTag : unmanaged where T : unmanaged
    {
        EnsureAdditionalCapacity(checked(values.Length * (Unsafe.SizeOf<TTag>() + Unsafe.SizeOf<T>())));
        ref byte cursor = ref Current;
        int i = 0;
        ref T first = ref MemoryMarshal.GetReference(values);
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 && Simd128.CanShuffle && values.Length >= 8 &&
            Unsafe.SizeOf<T>() is 4 or 8)
        {
            // Shuffle a full input vector, leaving zero lanes for the repeated key. The last scalar
            // completes the run, overlapping only identical bytes in the vector store.
            const byte X = 0xff;
            bool narrow = Unsafe.SizeOf<TTag>() == 1;
            bool words = Unsafe.SizeOf<T>() == 4;
            var mask = words
                ? narrow ? Vector128.Create(X, 0, 1, 2, 3, X, 4, 5, 6, 7, X, 8, 9, 10, 11, X)
                         : Vector128.Create(X, X, 0, 1, 2, 3, X, X, 4, 5, 6, 7, X, X, 8, 9)
                : narrow ? Vector128.Create(X, 0, 1, 2, 3, 4, 5, 6, 7, X, 8, 9, 10, 11, 12, 13)
                         : Vector128.Create(X, X, 0, 1, 2, 3, 4, 5, 6, 7, X, X, 8, 9, 10, 11);
            var keys = (narrow ? Vector128.Create(Unsafe.As<TTag, byte>(ref tag))
                               : Vector128.Create(Unsafe.As<TTag, ushort>(ref tag)).AsByte()) &
                       Vector128.Equals(mask, Vector128.Create(X));
            // Three six-byte records fit with a final word store. The fourth input lane
            // must still be readable and is consumed by the next iteration or scalar tail.
            int lanes = words ? (narrow ? 4 : 3) : 2;
            int stride = lanes * (Unsafe.SizeOf<TTag>() + Unsafe.SizeOf<T>());
            for (; i <= values.Length - Vector128<byte>.Count / Unsafe.SizeOf<T>(); i += lanes)
            {
                var block = Vector128.LoadUnsafe(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref first, i)));
                T last = Unsafe.Add(ref first, i + lanes - 1);
                (Simd128.Shuffle(block, mask) | keys).StoreUnsafe(ref cursor);
                Write(ref Unsafe.Add(ref cursor, stride - Unsafe.SizeOf<T>()), in last);
                cursor = ref Unsafe.Add(ref cursor, stride);
            }
        }
#endif
        for (; i < values.Length; i++)
        {
            cursor = ref WriteReserved(ref cursor, in tag);
            cursor = ref WriteReserved(ref cursor, in Unsafe.Add(ref first, i));
        }
        CommitRecords(ref cursor);
    }

    /// <summary>Copies Boolean storage when every byte is already a canonical Protobuf varint.</summary>
    /// <param name="values">The list or array storage.</param>
    /// <returns>False without advancing when scalar normalization is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryWriteProtobufBooleans(scoped ReadOnlySpan<bool> values)
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(values);
        if (Unsafe.SizeOf<bool>() != 1 || !LuminPackInputPolicy.AreCanonicalBooleans(bytes))
            return false;
        WriteProtobufBytes(bytes);
        return true;
    }

    /// <summary>Preserves int32 sign extension when writing mixed-width packed integers.</summary>
    /// <typeparam name="T">The original int32 or uint32 storage.</typeparam>
    /// <param name="values">The array or list storage.</param>
    /// <param name="zigZag">Whether signed values use sint32.</param>
    /// <returns>False without writing when a generated scalar loop is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryWriteProtobufPacked32<T>(scoped ReadOnlySpan<T> values, bool zigZag) where T : unmanaged
    {
#if NET8_0_OR_GREATER
        if (typeof(T) != typeof(int) && (typeof(T) != typeof(uint) || zigZag))
            return false;
        return TryWriteProtobufIntegers(MemoryMarshal.Cast<T, int>(values), zigZag, true, typeof(T) == typeof(int) && !zigZag);
#else
        return false;
#endif
    }

    /// <summary>Emits a packed payload directly when all 32-bit values take one byte or all take two.</summary>
    /// <param name="values">The storage of the int32, uint32 or sint32 field.</param>
    /// <param name="zigZag">Whether the field uses sint32.</param>
    /// <returns>False without advancing if any value needs the general varint writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryWriteProtobufPacked32(scoped ReadOnlySpan<int> values, bool zigZag)
    {
#if NET8_0_OR_GREATER
        return TryWriteProtobufIntegers(values, zigZag, false, false);
#else
        return false;
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Selects a checked bulk writer for the packed integer run.</summary>
    /// <param name="values">The original 32-bit words.</param>
    /// <param name="zigZag">Whether signed values use sint32.</param>
    /// <param name="typed">Whether the generated call distinguishes int32 and uint32.</param>
    /// <param name="signed">Whether high-bit words require ten bytes.</param>
    /// <returns>True after writing the length and every integer.</returns>
    private bool TryWriteProtobufIntegers(scoped ReadOnlySpan<int> values, bool zigZag, bool typed, bool signed)
    {
        if (values.Length < 16 || values.Length > int.MaxValue / sizeof(int) ||
            _buffer.Overlaps(MemoryMarshal.AsBytes(values)))
            return false;
        if (zigZag ? values.ContainsAnyExceptInRange(-64, 63) : values.ContainsAnyExceptInRange(0, 127))
            return TryWriteProtobufPairs(values, zigZag) || typed && TryWriteProtobufMixed(values, zigZag, signed);

        WriteProtobufVarint((uint)values.Length);
        EnsureAdditionalCapacity(values.Length);
        ref byte output = ref Current;
        ref int input = ref MemoryMarshal.GetReference(values);
        int i = 0;
        // Use the runtime's native SIMD width. Narrow preserves lane order across platforms.
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector.IsHardwareAccelerated)
        {
            int width = Vector<int>.Count;
            for (; i <= values.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                var a = Vector.LoadUnsafe(ref input, (nuint)i);
                var b = Vector.LoadUnsafe(ref input, (nuint)(i + width));
                var c = Vector.LoadUnsafe(ref input, (nuint)(i + width * 2));
                var d = Vector.LoadUnsafe(ref input, (nuint)(i + width * 3));
                var packed = Vector.Narrow(Vector.Narrow(a, b), Vector.Narrow(c, d));
                if (zigZag)
                    packed = (packed << 1) ^ (packed >> 7);
                Vector.AsVectorByte(packed).StoreUnsafe(ref output, (nuint)i);
            }
        }
        for (; i < values.Length; i++)
        {
            int value = Unsafe.Add(ref input, i);
            Unsafe.Add(ref output, i) = unchecked((byte)(zigZag ? (value << 1) ^ (value >> 31) : value));
        }
        AdvanceProven(values.Length);
        return true;
    }

    /// <summary>Encodes uniform two-byte varints as a length and a contiguous run of little-endian words.</summary>
    /// <param name="values">At least sixteen 32-bit integers.</param>
    /// <param name="zigZag">Whether the field uses sint32.</param>
    /// <returns>False without touching the writer for mixed widths or unsupported storage.</returns>
    private bool TryWriteProtobufPairs(scoped ReadOnlySpan<int> values, bool zigZag)
    {
        if (!BitConverter.IsLittleEndian)
            return false;
        // One range test covers runs with a common sign. For a mixed sign run both
        // intervals must exclude all one-byte values, including -64 and 63.
        int low = !zigZag ? 128 : values[0] < 0 ? -8192 : 64;
        int high = !zigZag ? 16383 : values[0] < 0 ? -65 : 8191;
        if (values[0] < low || values[0] > high)
            return false;
        if (values.ContainsAnyExceptInRange(low, high) &&
            (!zigZag || values.ContainsAnyExceptInRange(-8192, 8191) || values.ContainsAnyInRange(-64, 63)))
            return false;

        int length = values.Length * 2;
        WriteProtobufVarint((uint)length);
        EnsureAdditionalCapacity(length);
        ref byte output = ref Current;
        ref int input = ref MemoryMarshal.GetReference(values);
        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector.IsHardwareAccelerated)
        {
            int width = Vector<int>.Count;
            for (; i <= values.Length - Vector<short>.Count; i += Vector<short>.Count)
            {
                var a = Vector.LoadUnsafe(ref input, (nuint)i);
                var b = Vector.LoadUnsafe(ref input, (nuint)(i + width));
                var packed = Vector.Narrow(a, b);
                if (zigZag)
                    packed = (packed << 1) ^ (packed >> 15);
                var pairs = (packed & new Vector<short>(127)) | new Vector<short>(128) |
                    ((packed << 1) & new Vector<short>(0x7f00));
                Vector.AsVectorByte(pairs).StoreUnsafe(ref output, (nuint)(i * 2));
            }
        }
        for (; i < values.Length; i++)
        {
            int value = Unsafe.Add(ref input, i);
            if (zigZag)
                value = (value << 1) ^ (value >> 31);
            ushort pair = (ushort)((value & 127) | 128 | ((value << 1) & 0x7f00));
            Write(ref Unsafe.Add(ref output, i * 2), in pair);
        }
        AdvanceProven(length);
        return true;
    }

    /// <summary>Writes variable-width groups into one bounded region without intermediate buffers.</summary>
    /// <param name="values">The non-overlapping array or list storage.</param>
    /// <param name="zigZag">Whether values use sint32.</param>
    /// <param name="signed">Whether to sign-extend negative int32 values.</param>
    /// <returns>False for unsupported byte order or insufficient room for the worst-case width.</returns>
    private bool TryWriteProtobufMixed(scoped ReadOnlySpan<int> values, bool zigZag, bool signed)
    {
        // Preserve exact caller-owned windows. An insufficient upper bound selects
        // the generated scalar loop, which reserves just the actual encoded width.
        int offset = Position;
        if (!BitConverter.IsLittleEndian || (uint)offset > (uint)_buffer.Length ||
            RecordDistance() < 5L + (signed ? 10L : 5L) * values.Length)
            return false;
        ref byte cursor = ref Unsafe.Add(ref Current, 1);
        foreach (int item in values)
        {
            uint value = unchecked((uint)(zigZag ? (item << 1) ^ (item >> 31) : item));
            if (value >= 1u << 28)
            {
                byte tail = signed ? unchecked((byte)(item >> 28)) : (byte)(value >> 28);
                cursor = ref WriteProtobufWideInteger(ref cursor, value, tail);
                continue;
            }
            while (value >= 128)
            {
                cursor = unchecked((byte)(value | 128));
                cursor = ref Unsafe.Add(ref cursor, 1);
                value >>= 7;
            }
            cursor = ref WriteReserved(ref cursor, (byte)value);
        }
        CommitRecords(ref cursor);
        EndProtobufLength(offset);
        return true;
    }
#endif
}

public ref partial struct LuminPackProtobufReader
{
    /// <summary>Consumes a first packed segment only when it matches a reusable field exactly.</summary>
    /// <typeparam name="T">The scalar storage of the generated array or list.</typeparam>
    /// <param name="previous">Existing storage that must stay unchanged until publication.</param>
    /// <param name="fixedWidth">Whether the wire stores fixed-width little-endian words.</param>
    /// <param name="zigZag">Whether integer values use ZigZag.</param>
    /// <returns>True when the previous storage represents this complete, validated segment.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryRetainPacked<T>(scoped ReadOnlySpan<T> previous, bool fixedWidth, bool zigZag) where T : unmanaged
    {
        if (previous.IsEmpty || previous.Length > _collectionLimit)
            return false;
        var scan = this;
        var packed = scan.ReadBlock(true);
        if (fixedWidth || typeof(T) == typeof(bool))
        {
            // Compare the actual bits, including signed zero and NaN payloads.
            if (fixedWidth && (!BitConverter.IsLittleEndian || Unsafe.SizeOf<T>() is not (4 or 8)))
                return false;
            if (packed._remaining.Length / Unsafe.SizeOf<T>() != previous.Length ||
                !packed._remaining.SequenceEqual(MemoryMarshal.AsBytes(previous)))
                return false;
            if (typeof(T) == typeof(bool) && !LuminPackInputPolicy.AreCanonicalBooleans(packed._remaining))
                return false;
        }
        else if (previous.Length > packed._remaining.Length)
            return false;
#if NET8_0_OR_GREATER
        else if (Unsafe.SizeOf<T>() == 4 && previous.Length == packed._remaining.Length)
        {
            // There is room for exactly one byte per value. Validate before interpreting the bytes as lanes.
            if (!System.Text.Ascii.IsValid(packed._remaining) ||
                !ExpandPacked32(packed._remaining, default, MemoryMarshal.Cast<T, int>(previous), zigZag))
                return false;
        }
#endif
        else if (!MatchesPackedIntegers(packed, previous, zigZag))
            return false;
        _remaining = scan._remaining;
        return true;
    }

    /// <summary>Compares each complete varint using the decoder's narrowing and overflow checks.</summary>
    /// <typeparam name="T">The generated integer or enum storage.</typeparam>
    /// <param name="packed">A private cursor over the checked packed segment.</param>
    /// <param name="previous">The complete retained field.</param>
    /// <param name="zigZag">Whether integer values use ZigZag.</param>
    /// <returns>Whether all values match and exhaust this private cursor.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool MatchesPackedIntegers<T>(LuminPackProtobufReader packed, scoped ReadOnlySpan<T> previous, bool zigZag) where T : unmanaged
    {
        if (Unsafe.SizeOf<T>() == 4)
        {
            var values = MemoryMarshal.Cast<T, int>(previous);
#if NET8_0_OR_GREATER
            if (TryExpandProtobufPairs(packed._remaining, default, values, zigZag))
                return true;
#endif
            foreach (int item in values)
                if (packed.End || item != (zigZag ? packed.ReadZigZag32() : unchecked((int)packed.ReadVarint())))
                    return false;
        }
        else if (Unsafe.SizeOf<T>() == 8)
        {
            foreach (long item in MemoryMarshal.Cast<T, long>(previous))
                if (packed.End || item != (zigZag ? packed.ReadZigZag() : unchecked((long)packed.ReadVarint())))
                    return false;
        }
        else
            return false;
        return packed.End;
    }

    /// <summary>Copies canonical Boolean varints directly into the first list or array segment.</summary>
    /// <param name="list">The empty accumulator, or null for an array field.</param>
    /// <param name="array">The array result, if requested.</param>
    /// <returns>False without consuming noncanonical varints, which still decode as nonzero or zero.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryReadPackedBooleans(List<bool>? list, out bool[]? array)
    {
        array = null;
        if (Unsafe.SizeOf<bool>() != 1 || list is { Count: > 0 } || _remaining.IsEmpty ||
            !LuminPackInputPolicy.AreCanonicalBooleans(_remaining))
            return false;
        int count = _remaining.Length;
        LuminPackInputPolicy.CheckCollectionLength(count, _collectionLimit);
        array = CopyPackedStorage(_remaining, list);
        _remaining = default;
        return true;
    }

    /// <summary>Materializes a fixed-width segment in its final little-endian array.</summary>
    /// <typeparam name="T">A fixed-width scalar with matching native storage.</typeparam>
    /// <returns>The exact checked array.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public T[] ReadPackedFixedArray<T>() where T : unmanaged
    {
        return CopyPackedStorage<T>(ReadPackedBytes(Unsafe.SizeOf<T>()), null)!;
    }

    /// <summary>Validates the element count of a bounded packed payload before allocating storage.</summary>
    /// <param name="width">Zero for varints, otherwise the scalar's fixed width.</param>
    /// <returns>The number of elements. Individual varints are still checked at decode time.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly int CountPackedElements(int width)
    {
        int count;
        if (width == 0)
            count = _remaining.IsEmpty ? 0 : CountPackedIntegers(_remaining);
        else
        {
            if (width is not (4 or 8) || _remaining.Length % width != 0)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf fixed-width block.");
            count = _remaining.Length / width;
        }
        LuminPackInputPolicy.CheckCollectionLength(count, _collectionLimit);
        return count;
    }

    /// <summary>Sizes an expanded run without consuming input or materializing its elements.</summary>
    /// <param name="tag">The first tag, already consumed.</param>
    /// <param name="maximum">An optional sizing bound for maps, where many entries may repeat a single key.</param>
    /// <returns>A capacity hint capped by the collection policy.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly int CountConsecutive(uint tag, int maximum = int.MaxValue)
    {
        int limit = Math.Min(maximum, _collectionLimit);
        if ((tag & 7) == 2 && tag < 128)
        {
            // Adjacent messages and map entries normally have a one-byte tag and length.
            // Skip only proven payloads. A wider prefix falls back to the checked scanner.
            ref byte first = ref MemoryMarshal.GetReference(_remaining);
            int offset = 0;
            int count = 0;
            while (offset < _remaining.Length && count < limit)
            {
                int size = Unsafe.Add(ref first, offset);
                if (size >= 128)
                    return CountConsecutiveSlow(tag, limit);
                if (size >= _remaining.Length - offset)
                    LuminPackExceptionHelper.ThrowInvalidDataException("Truncated Protobuf field.");
                count++;
                offset += size + 1;
                if (offset == _remaining.Length || Unsafe.Add(ref first, offset) != tag)
                    break;
                offset++;
            }
            return count;
        }
        return CountConsecutiveSlow(tag, limit);
    }

    /// <summary>Counts an expanded run with the general checked field skipper.</summary>
    /// <param name="tag">The first consumed tag.</param>
    /// <param name="limit">The capacity limit.</param>
    /// <returns>The bounded capacity hint.</returns>
    private readonly int CountConsecutiveSlow(uint tag, int limit)
    {
        var scan = this;
        int count = 0;
        while (count < limit)
        {
            scan.Skip(tag);
            count++;
            if (scan.End || scan.ReadTag() != tag)
                break;
        }
        return count;
    }

    /// <summary>Sizes an expanded array or appends a later segment without a temporary list.</summary>
    /// <typeparam name="T">The generated field's element type.</typeparam>
    /// <param name="previous">The completely populated prefix, if any.</param>
    /// <param name="tag">The first tag, already consumed.</param>
    /// <param name="wire">The unpacked scalar's wire type.</param>
    /// <returns>Private storage for the expanded run or all remaining fragments of this field.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly T[] GrowRepeatedArray<T>(T[]? previous, uint tag, uint wire)
    {
        // A grouped run of strings, bytes or messages shares the checked list sizing path.
        // A later occurrence still uses the fragment scan below to avoid repeated growth.
        if (wire == 2 && previous == null && tag < 128)
        {
            int length = CountConsecutive(tag);
            // A capped hint cannot prove that the run fits. Keep the validating scan
            // for the limit boundary and for a tag with no following length.
            if (length > 0 && length < _collectionLimit)
                return LuminPackMarshal.AllocateUninitializedArray<T>(length);
        }
        int count = previous?.Length ?? 0;
        var scan = this;
        uint field = tag & ~7u;
        // In the common grouped case look ahead only within this run. If the field reappears
        // later, count all remaining segments once to avoid quadratic growth on interleaved input.
        while (true)
        {
            if (tag == (field | wire))
            {
                CheckAppend(count);
                count++;
                scan.Skip(tag);
            }
            else if (wire != 2 && tag == (field | 2u))
            {
                int added = scan.ReadBlock(true).CountPackedElements(wire == 0 ? 0 : wire == 5 ? 4 : 8);
                // An empty segment does not require growth or a scan of later fields.
                if (added == 0 && previous != null && count == previous.Length)
                    return previous;
                if (added > _collectionLimit - count)
                    LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf collection length exceeded.");
                count += added;
            }
            else if (previous == null)
                break;
            else
                scan.Skip(tag);
            if (scan.End)
                break;
            tag = scan.ReadTag();
        }
        if (count == 0)
            return Array.Empty<T>();
        if (previous?.Length == count)
            return previous;
        T[] result = LuminPackMarshal.AllocateUninitializedArray<T>(count);
        previous.AsSpan().CopyTo(result);
        return result;
    }

    /// <summary>Fills an empty list from its first little-endian fixed-width segment.</summary>
    /// <typeparam name="T">A fixed-width scalar with matching native storage.</typeparam>
    /// <param name="values">The empty accumulator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void ReadPackedFixedList<T>(List<T> values) where T : unmanaged
    {
        if (values is not { Count: 0 })
            LuminPackExceptionHelper.ThrowArgumentException("Expected an empty Protobuf list.");
        CopyPackedStorage(ReadPackedBytes(Unsafe.SizeOf<T>()), values);
    }

    /// <summary>Copies checked whole elements into their final storage, retaining memmove semantics for aliases.</summary>
    /// <typeparam name="T">A scalar with a proven native representation.</typeparam>
    /// <param name="block">A complete block whose element count has passed the collection limit.</param>
    /// <param name="list">An empty list or null to allocate an array.</param>
    /// <returns>The new array, or null when populating a list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T[]? CopyPackedStorage<T>(ReadOnlySpan<byte> block, List<T>? list) where T : unmanaged
    {
        if (block.IsEmpty)
            return list == null ? Array.Empty<T>() : null;
        int count = block.Length / Unsafe.SizeOf<T>();
        T[]? result = list == null ? LuminPackMarshal.AllocateUninitializedArray<T>(count) : null;
        Span<T> values = list == null ? result.AsSpan() : LuminPackMarshal.GetListSpan(list, count);
        Span<byte> storage = MemoryMarshal.AsBytes(values);
        if (list != null && block.Overlaps(storage))
            block.CopyTo(storage);
        else
            LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(storage),
                ref MemoryMarshal.GetReference(block), (uint)block.Length, destinationIsNew: true);
        return result;
    }

    /// <summary>Expands a first segment of packed integers into its final list or array.</summary>
    /// <typeparam name="T">The 32-bit integer storage type.</typeparam>
    /// <param name="list">The empty accumulator, or null for an array field.</param>
    /// <param name="array">The new array when reading an array field.</param>
    /// <param name="zigZag">Whether the field uses sint32.</param>
    /// <returns>False without consuming input when the regular accumulator should handle the block.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryReadPacked32<T>(List<T>? list, out T[]? array, bool zigZag) where T : unmanaged
    {
        array = null;
#if NET8_0_OR_GREATER
        ReadOnlySpan<byte> source = _remaining;
        if (Unsafe.SizeOf<T>() != 4 || source.IsEmpty || list is { Count: > 0 })
            return false;
        // A varint ends at each byte with a clear high bit. Validate the total before allocating.
        bool single = System.Text.Ascii.IsValid(source);
        int count = single ? source.Length : CountPackedIntegers(source);
        LuminPackInputPolicy.CheckCollectionLength(count, _collectionLimit);
        // Keep uninitialized storage private until even the last mixed-width integer is valid.
        T[]? result = list == null ? LuminPackMarshal.AllocateUninitializedArray<T>(count) : null;
        Span<T> storage = list == null ? result.AsSpan() : LuminPackMarshal.GetListSpan(list, count);
        Span<int> values = MemoryMarshal.Cast<T, int>(storage);
        if (single)
            ExpandPacked32(source, values, default, zigZag);
        // Each extra byte is a continuation. Search for runs only when at least
        // seven out of eight elements are guaranteed to be single-byte values.
        else if (Vector.IsHardwareAccelerated && source.Length - count <= count / 8)
            DecodeSparsePacked32(this, values, zigZag);
        else if (!TryExpandProtobufPairs(source, values, default, zigZag))
        {
            for (int index = 0; index < count; index++)
                values[index] = zigZag ? ReadZigZag32() : unchecked((int)ReadVarint());
            if (!End)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf packed segment.");
        }
        _remaining = default;
        array = result;
        return true;
#else
        return false;
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks each pair of continuation bits before widening two-byte varints.</summary>
    /// <param name="source">A bounded packed segment.</param>
    /// <param name="destination">The private output, or empty when matching previous storage.</param>
    /// <param name="previous">The previous field, or empty when decoding.</param>
    /// <param name="zigZag">Whether these values use sint32.</param>
    /// <returns>False to reprocess the complete segment with the checked general decoder.</returns>
    private static bool TryExpandProtobufPairs(ReadOnlySpan<byte> source, Span<int> destination,
        ReadOnlySpan<int> previous, bool zigZag)
    {
        bool compare = !previous.IsEmpty;
        int count = compare ? previous.Length : destination.Length;
        if (count < 16 || source.Length != (uint)count * 2 || !BitConverter.IsLittleEndian ||
            Unsafe.SizeOf<IntPtr>() != 8 || !Vector.IsHardwareAccelerated)
            return false;

        ref int expected = ref MemoryMarshal.GetReference(previous);
        ref int output = ref MemoryMarshal.GetReference(destination);
        ref byte input = ref MemoryMarshal.GetReference(source);
        int width = Vector<int>.Count;
        int i = 0;
        for (; i <= count - Vector<short>.Count; i += Vector<short>.Count)
        {
            var pairs = Vector.AsVectorInt16(Vector.LoadUnsafe(ref input, (nuint)(i * 2)));
            if (!Vector.EqualsAll(pairs & new Vector<short>(unchecked((short)0x8080)), new Vector<short>(128)))
                return false;
            var words = (pairs & new Vector<short>(127)) | ((pairs >> 1) & new Vector<short>(0x3f80));
            if (zigZag)
                words = (words >> 1) ^ -(words & Vector<short>.One);
            Vector.Widen(words, out var a, out var b);
            if (compare)
            {
                if (!Vector.EqualsAll(a, Vector.LoadUnsafe(ref expected, (nuint)i)) ||
                    !Vector.EqualsAll(b, Vector.LoadUnsafe(ref expected, (nuint)(i + width))))
                    return false;
            }
            else
            {
                a.StoreUnsafe(ref output, (nuint)i);
                b.StoreUnsafe(ref output, (nuint)(i + width));
            }
        }
        for (; i < count; i++)
        {
            int low = Unsafe.Add(ref input, i * 2);
            int high = Unsafe.Add(ref input, i * 2 + 1);
            if (low < 128 || high >= 128)
                return false;
            int value = (low & 127) | (high << 7);
            if (zigZag)
                value = (value >> 1) ^ -(value & 1);
            if (!compare)
                Unsafe.Add(ref output, i) = value;
            else if (Unsafe.Add(ref expected, i) != value)
                return false;
        }
        return true;
    }

    /// <summary>Expands single-byte runs between sparse continuation bytes.</summary>
    /// <param name="packed">The complete checked segment.</param>
    /// <param name="values">One element per terminating byte.</param>
    /// <param name="zigZag">Whether the field uses sint32.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DecodeSparsePacked32(LuminPackProtobufReader packed, Span<int> values, bool zigZag)
    {
        while (!packed.End)
        {
            int run = packed._remaining.IndexOfAnyInRange((byte)128, byte.MaxValue);
            if (run != 0)
            {
                if (run < 0)
                    run = packed._remaining.Length;
                ExpandPacked32(packed._remaining.Slice(0, run), values.Slice(0, run), default, zigZag);
                values = values.Slice(run);
                packed._remaining = packed._remaining.Slice(run);
                if (packed.End)
                    break;
            }
            values[0] = zigZag ? packed.ReadZigZag32() : unchecked((int)packed.ReadVarint());
            values = values.Slice(1);
        }
        if (!values.IsEmpty)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf packed segment.");
    }

    /// <summary>Widens checked one-byte integers to a fresh destination or compares with a retained field.</summary>
    /// <param name="source">Nonempty input with every continuation bit clear.</param>
    /// <param name="destination">One slot per input byte when decoding, otherwise empty.</param>
    /// <param name="previous">One slot per input byte when comparing, otherwise empty.</param>
    /// <param name="zigZag">Whether these values use ZigZag encoding.</param>
    /// <returns>True on a full decode or a match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ExpandPacked32(ReadOnlySpan<byte> source, Span<int> destination, ReadOnlySpan<int> previous, bool zigZag)
    {
        bool compare = !previous.IsEmpty;
        ref int expected = ref MemoryMarshal.GetReference(previous);
        ref int output = ref MemoryMarshal.GetReference(destination);
        ref byte input = ref MemoryMarshal.GetReference(source);
        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector.IsHardwareAccelerated)
        {
            int width = Vector<int>.Count;
            for (; i <= source.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                var block = Vector.AsVectorSByte(Vector.LoadUnsafe(ref input, (nuint)i));
                if (zigZag)
                    block = (block >> 1) ^ -(block & Vector<sbyte>.One);
                Vector.Widen(block, out var lower, out var upper);
                Vector.Widen(lower, out var a, out var b);
                Vector.Widen(upper, out var c, out var d);
                if (compare)
                {
                    if (!Vector.EqualsAll(a, Vector.LoadUnsafe(ref expected, (nuint)i)) ||
                        !Vector.EqualsAll(b, Vector.LoadUnsafe(ref expected, (nuint)(i + width))) ||
                        !Vector.EqualsAll(c, Vector.LoadUnsafe(ref expected, (nuint)(i + width * 2))) ||
                        !Vector.EqualsAll(d, Vector.LoadUnsafe(ref expected, (nuint)(i + width * 3))))
                        return false;
                }
                else
                {
                    a.StoreUnsafe(ref output, (nuint)i);
                    b.StoreUnsafe(ref output, (nuint)(i + width));
                    c.StoreUnsafe(ref output, (nuint)(i + width * 2));
                    d.StoreUnsafe(ref output, (nuint)(i + width * 3));
                }
            }
        }
        for (; i < source.Length; i++)
        {
            int value = Unsafe.Add(ref input, i);
            if (zigZag)
                value = (value >> 1) ^ -(value & 1);
            if (!compare)
                Unsafe.Add(ref output, i) = value;
            else if (Unsafe.Add(ref expected, i) != value)
                return false;
        }
        return true;
    }
#endif

    /// <summary>Counts complete integers in a bounded segment. Decoding still validates each varint.</summary>
    /// <param name="source">A nonempty segment containing at least one continuation bit.</param>
    /// <returns>The number of terminating bytes.</returns>
    private static int CountPackedIntegers(ReadOnlySpan<byte> source)
    {
        if (source[^1] >= 128)
            LuminPackExceptionHelper.ThrowInvalidDataException("Truncated Protobuf packed integer.");
        int count = source.Length;
        ref byte input = ref MemoryMarshal.GetReference(source);
        int index = 0;
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector.IsHardwareAccelerated)
        {
            for (; index <= source.Length - Vector<byte>.Count; index += Vector<byte>.Count)
                count -= Vector.Sum(Vector.LoadUnsafe(ref input, (nuint)index) >> 7);
        }
#endif
        for (; index < source.Length; index++)
            count -= Unsafe.Add(ref input, index) >> 7;
        return count;
    }
}
