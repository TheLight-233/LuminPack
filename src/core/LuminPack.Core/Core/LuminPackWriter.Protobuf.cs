using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Internal;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Writes a Protobuf tag or unsigned base-128 integer without a LuminPack type marker.</summary>
    /// <param name="value">The tag or integer bits, sign-extended for negative int32 values.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufVarint(ulong value)
    {
        if (value < 128)
        {
            EnsureAdditionalCapacity(1);
            Current = (byte)value;
            AdvanceProven(1);
            return;
        }
        WriteProtobufMultibyte(value, 0);
    }

    /// <summary>Reserves a one-byte field tag and its varint together.</summary>
    /// <param name="tag">The generated wire key for a varint field numbered 1 through 15.</param>
    /// <param name="value">The integer bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufField(byte tag, ulong value)
    {
        if (value < 128)
        {
            EnsureAdditionalCapacity(2);
            Current = tag;
            Unsafe.Add(ref Current, 1) = (byte)value;
            AdvanceProven(2);
            return;
        }
        WriteProtobufMultibyte(value, tag);
    }

    /// <summary>Reserves the exact width even for a fixed-size destination.</summary>
    /// <param name="value">An integer that needs at least two bytes.</param>
    /// <param name="tag">A one-byte field key or zero for a bare value.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteProtobufMultibyte(ulong value, byte tag)
    {
        if (value < 16384)
        {
            int count = tag == 0 ? 2 : 3;
            EnsureAdditionalCapacity(count);
            ref byte first = ref Current;
            if (tag != 0)
                first = tag;
            Unsafe.Add(ref first, count - 2) = unchecked((byte)(value | 128));
            Unsafe.Add(ref first, count - 1) = (byte)(value >> 7);
            AdvanceProven(count);
            return;
        }
        int width = ProtobufWidth(value) + (tag == 0 ? 0 : 1);
        Span<byte> block = Reserve(Position, width);
        if (tag != 0)
        {
            block[0] = tag;
            block = block.Slice(1);
        }
        StoreProtobufVarint(block, value);
        AdvanceProven(width);
    }

    /// <summary>Counts seven-bit groups, including the last group.</summary>
    /// <param name="value">The unsigned integer bits.</param>
    /// <returns>The encoded width.</returns>
    private static int ProtobufWidth(ulong value)
    {
#if NET8_0_OR_GREATER
        return System.Numerics.BitOperations.Log2(value) / 7 + 1;
#else
        int width = 1;
        while ((value >>= 7) != 0)
            width++;
        return width;
#endif
    }

    /// <summary>Fills a reserved base-128 prefix.</summary>
    /// <param name="destination">Storage for every seven-bit group.</param>
    /// <param name="value">The unsigned integer bits.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreProtobufVarint(Span<byte> destination, ulong value)
    {
        int index = 0;
        while (value >= 128)
        {
            destination[index++] = unchecked((byte)(value | 128));
            value >>= 7;
        }
        destination[index] = (byte)value;
    }

    /// <summary>Writes little-endian fixed32, sfixed32 or float bits.</summary>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufFixed32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Reserve(Position, 4), value);
        AdvanceProven(4);
    }

    /// <summary>Writes little-endian fixed64, sfixed64 or double bits.</summary>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufFixed64(ulong value)
    {
        Span<byte> bytes = Reserve(Position, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, unchecked((uint)value));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(4), (uint)(value >> 32));
        AdvanceProven(8);
    }

    /// <summary>Writes a Protobuf bytes value including its byte count.</summary>
    /// <param name="value">The bytes in this field.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufBytes(scoped ReadOnlySpan<byte> value)
    {
        WriteProtobufVarint((uint)value.Length);
        value.CopyTo(Reserve(Position, value.Length));
        AdvanceProven(value.Length);
    }

    /// <summary>Writes one Protobuf string with a UTF-8 byte count.</summary>
    /// <param name="value">The non-null field value.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufString(string value)
    {
#if NET8_0_OR_GREATER
        if ((uint)(value.Length - 4) <= 28 && ShortAsciiTranscoder.IsSupported)
        {
            int size = value.Length + 1;
            EnsureAdditionalCapacity(size);
            if (ShortAsciiTranscoder.TryEncode(value, Buffer.Slice(Position + 1, value.Length), escapeJson: false))
            {
                Current = (byte)value.Length;
                AdvanceProven(size);
                return;
            }
        }
#endif
        int length = Encoding.UTF8.GetByteCount(value);
        WriteProtobufVarint((uint)length);
        Encoding.UTF8.GetBytes(value.AsSpan(), Reserve(Position, length));
        AdvanceProven(length);
    }

    /// <summary>Starts a length-delimited field after its tag without measuring the nested message twice.</summary>
    /// <returns>The offset to pass to <see cref="EndProtobufLength"/> after writing the body.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public int BeginProtobufLength()
    {
        int offset = Position;
        WriteProtobufVarint(0);
        return offset;
    }

    /// <summary>Backpatches a minimal varint length, moving the body only for a multi-byte length.</summary>
    /// <param name="offset">The prefix offset returned by <see cref="BeginProtobufLength"/>.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void EndProtobufLength(int offset)
    {
        int end = Position;
        if (offset < 0 || offset >= end)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(offset));
        int length = end - offset - 1;
        if (length < 128)
        {
            Buffer[offset] = (byte)length;
            return;
        }
        int width = ProtobufWidth((uint)length);
        EnsureAdditionalCapacity(width - 1);
        Span<byte> block = Buffer.Slice(offset, checked(width + length));
        block.Slice(1, length).CopyTo(block.Slice(width));
        StoreProtobufVarint(block, (uint)length);
        AdvanceProven(width - 1);
    }
}
