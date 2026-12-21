using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Security;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Emits a packed payload directly when every 32-bit value takes one byte.</summary>
    /// <param name="values">The storage of the int32, uint32 or sint32 field.</param>
    /// <param name="zigZag">Whether the field uses sint32.</param>
    /// <returns>False without advancing if any value needs the general varint writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryWriteProtobufPacked32(scoped ReadOnlySpan<int> values, bool zigZag)
    {
#if NET8_0_OR_GREATER
        if (values.Length < 16 || (zigZag ? values.ContainsAnyExceptInRange(-64, 63) : values.ContainsAnyExceptInRange(0, 127)))
            return false;

        WriteProtobufVarint((uint)values.Length);
        Span<byte> output = Reserve(Position, values.Length);
        int i = 0;
        // Use the runtime's native SIMD width. Narrow preserves lane order across platforms.
        if (IntPtr.Size == 8 && Vector.IsHardwareAccelerated)
        {
            int width = Vector<int>.Count;
            for (; i <= values.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                var a = new Vector<int>(values.Slice(i));
                var b = new Vector<int>(values.Slice(i + width));
                var c = new Vector<int>(values.Slice(i + width * 2));
                var d = new Vector<int>(values.Slice(i + width * 3));
                var packed = Vector.Narrow(Vector.Narrow(a, b), Vector.Narrow(c, d));
                if (zigZag)
                    packed = (packed << 1) ^ (packed >> 7);
                Vector.AsVectorByte(packed).CopyTo(output.Slice(i));
            }
        }
        for (; i < values.Length; i++)
        {
            int value = values[i];
            output[i] = unchecked((byte)(zigZag ? (value << 1) ^ (value >> 31) : value));
        }
        AdvanceProven(values.Length);
        return true;
#else
        return false;
#endif
    }
}

public ref partial struct LuminPackProtobufReader
{
    /// <summary>Fills an empty list from its first little-endian fixed-width segment.</summary>
    /// <typeparam name="T">A fixed-width scalar with matching native storage.</typeparam>
    /// <param name="values">The empty accumulator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void ReadPackedFixedList<T>(List<T> values) where T : unmanaged
    {
        if (values is not { Count: 0 })
            LuminPackExceptionHelper.ThrowArgumentException("Expected an empty Protobuf list.");
        int width = Unsafe.SizeOf<T>();
        ReadOnlySpan<byte> block = ReadPackedBytes(width);
        Span<T> storage = LuminPackMarshal.GetListSpan(values, block.Length / width);
        if (!block.IsEmpty)
            LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(storage)),
                ref MemoryMarshal.GetReference(block), (uint)block.Length, destinationIsNew: true);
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
        if (Unsafe.SizeOf<T>() != 4 || source.Length < 16 || list is { Count: > 0 })
            return false;
        // A varint ends at each byte with a clear high bit. Validate the total before allocating.
        bool single = System.Text.Ascii.IsValid(source);
        int count = single ? source.Length : CountPackedIntegers(source);
        LuminPackInputPolicy.CheckCollectionLength(count, _collectionLimit);
        // Keep uninitialized storage private until even the last mixed-width integer is valid.
        T[]? result = list == null ? LuminPackMarshal.AllocateUninitializedArray<T>(count) : null;
        Span<T> storage = list == null ? result.AsSpan() : LuminPackMarshal.GetListSpan(list, count);
        Span<int> values = MemoryMarshal.Cast<T, int>(storage);
        if (!single)
        {
            for (int index = 0; index < count; index++)
                values[index] = zigZag ? ReadZigZag32() : unchecked((int)ReadVarint());
            if (!End)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf packed segment.");
            array = result;
            return true;
        }
        int i = 0;
        if (IntPtr.Size == 8 && Vector.IsHardwareAccelerated)
        {
            int width = Vector<int>.Count;
            for (; i <= source.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                var block = Vector.AsVectorSByte(new Vector<byte>(source.Slice(i)));
                if (zigZag)
                    block = (block >> 1) ^ -(block & Vector<sbyte>.One);
                Vector.Widen(block, out var lower, out var upper);
                Vector.Widen(lower, out var a, out var b);
                Vector.Widen(upper, out var c, out var d);
                a.CopyTo(values.Slice(i));
                b.CopyTo(values.Slice(i + width));
                c.CopyTo(values.Slice(i + width * 2));
                d.CopyTo(values.Slice(i + width * 3));
            }
        }
        for (; i < source.Length; i++)
        {
            int value = source[i];
            values[i] = zigZag ? (value >> 1) ^ -(value & 1) : value;
        }
        _remaining = default;
        array = result;
        return true;
#else
        return false;
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Counts complete integers in a bounded segment. Decoding still validates each varint.</summary>
    /// <param name="source">A nonempty segment containing at least one continuation bit.</param>
    /// <returns>The number of terminating bytes.</returns>
    private static int CountPackedIntegers(ReadOnlySpan<byte> source)
    {
        if (source[^1] >= 128)
            LuminPackExceptionHelper.ThrowInvalidDataException("Truncated Protobuf packed integer.");
        int count = source.Length;
        int index = 0;
        if (IntPtr.Size == 8 && Vector.IsHardwareAccelerated)
        {
            for (; index <= source.Length - Vector<byte>.Count; index += Vector<byte>.Count)
                count -= Vector.Sum(new Vector<byte>(source.Slice(index)) >> 7);
        }
        for (; index < source.Length; index++)
            count -= source[index] >> 7;
        return count;
    }
#endif
}
