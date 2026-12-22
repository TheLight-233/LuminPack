using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Appends the complete retained fields without introducing an additional wire header.</summary>
    /// <param name="fields">The previously validated unknown field bytes.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufUnknownFields(LuminPackProtobufUnknownFields fields)
    {
        if (fields.Length == 0)
            return;
        EnsureAdditionalCapacity(fields.Length);
        LuminPackMarshal.CopyCollectionPayload(ref Current, ref MemoryMarshal.GetReference(fields.Bytes), (uint)fields.Length);
        AdvanceProven(fields.Length);
    }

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
        if (value < 16384)
        {
            EnsureAdditionalCapacity(2);
            Current = unchecked((byte)(value | 128));
            Unsafe.Add(ref Current, 1) = (byte)(value >> 7);
            AdvanceProven(2);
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
            ushort pair = BitConverter.IsLittleEndian ? (ushort)(tag | (uint)value << 8) : (ushort)((uint)tag << 8 | (uint)value);
            CommitRecords(ref WriteReserved(ref Current, pair));
            return;
        }
        if (value < 16384)
        {
            EnsureAdditionalCapacity(3);
            Current = tag;
            Unsafe.Add(ref Current, 1) = unchecked((byte)(value | 128));
            Unsafe.Add(ref Current, 2) = (byte)(value >> 7);
            AdvanceProven(3);
            return;
        }
        WriteProtobufMultibyte(value, tag);
    }

    /// <summary>Stores the final tag byte and its varint in already reserved room.</summary>
    /// <param name="cursor">Space for the key and the declared integer type's largest encoding.</param>
    /// <param name="tag">The last byte of the generated field key.</param>
    /// <param name="value">The integer bits, sign-extended for negative int32 values.</param>
    /// <returns>The next position in the checked record window.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte StoreProtobufField(ref byte cursor, byte tag, ulong value)
    {
        if (BitConverter.IsLittleEndian && value < 128)
            return ref WriteReserved(ref cursor, (ushort)(tag | (uint)value << 8));
        if (BitConverter.IsLittleEndian && value < 16384)
        {
            cursor = tag;
            ushort two = (ushort)((value & 127) | 128 | ((value << 1) & 0x7f00));
            return ref WriteReserved(ref Unsafe.Add(ref cursor, 1), two);
        }
        if (BitConverter.IsLittleEndian && value < 1u << 21)
            return ref WriteReserved(ref cursor, ProtobufShortWord(tag, (uint)value));
        cursor = tag;
        return ref StoreWideProtobufValue(ref Unsafe.Add(ref cursor, 1), value);
    }

    /// <summary>Stores the longer varints of a reserved scalar run.</summary>
    /// <param name="cursor">Space for every remaining group at the current position.</param>
    /// <param name="value">An unsigned integer or sign-extended int32.</param>
    /// <returns>The position following the varint.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref byte StoreWideProtobufValue(ref byte cursor, ulong value)
    {
        if (BitConverter.IsLittleEndian && (value is >= (1UL << 28) and < (1UL << 35) ||
            value >= unchecked((ulong)int.MinValue)))
            return ref WriteProtobufWideInteger(ref cursor, unchecked((uint)value), unchecked((byte)(value >> 28)));
        return ref StoreProtobufVarint(ref cursor, value);
    }

    /// <summary>Combines a one-byte tag and a three-byte integer in a little-endian word.</summary>
    /// <param name="tag">The generated wire key.</param>
    /// <param name="bits">An integer with three seven-bit groups.</param>
    /// <returns>The combined word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ProtobufShortWord(byte tag, uint bits) =>
        tag | 0x00808000u | ((bits << 8) & 0x7f00u) |
        ((bits << 9) & 0x7f0000u) | ((bits << 10) & 0xff000000u);

    /// <summary>Reserves the exact width even for a fixed-size destination.</summary>
    /// <param name="value">An integer that needs at least three bytes.</param>
    /// <param name="tag">A one-byte field key or zero for a bare value.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteProtobufMultibyte(ulong value, byte tag)
    {
        if (BitConverter.IsLittleEndian && tag != 0 && value < 1u << 21)
        {
            EnsureAdditionalCapacity(sizeof(uint));
            Write(ProtobufShortWord(tag, (uint)value));
            return;
        }
        int groups = ProtobufWidth(value);
        int width = groups + (tag == 0 ? 0 : 1);
        EnsureAdditionalCapacity(width);
        ref byte cursor = ref Current;
        if (tag != 0)
            cursor = ref WriteReserved(ref cursor, tag);
        if (BitConverter.IsLittleEndian && (groups == 5 || value >= unchecked((ulong)int.MinValue)))
        {
            WriteProtobufWideInteger(ref cursor, unchecked((uint)value), unchecked((byte)(value >> 28)));
        }
        else
            StoreProtobufVarint(ref cursor, value);
        AdvanceProven(width);
    }

    /// <summary>Stores five little-endian varint bytes or a sign-extended negative int32.</summary>
    /// <param name="cursor">Space for the complete encoded integer.</param>
    /// <param name="low">The source of the low 28 payload bits.</param>
    /// <param name="tail">The fifth byte, with a continuation bit only for sign extension.</param>
    /// <returns>The position following the integer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte WriteProtobufWideInteger(ref byte cursor, uint low, byte tail)
    {
        uint head = 0x80808080u | (low & 127u) | ((low << 1) & 0x7f00u) |
            ((low << 2) & 0x7f0000u) | ((low << 3) & 0x7f000000u);
        cursor = ref WriteReserved(ref cursor, head);
        cursor = tail;
        if (tail < 128)
            return ref Unsafe.Add(ref cursor, 1);
        Write(ref Unsafe.Add(ref cursor, 1), uint.MaxValue);
        Unsafe.Add(ref cursor, 5) = 1;
        return ref Unsafe.Add(ref cursor, 6);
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
    /// <returns>The position after the last encoded byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte StoreProtobufVarint(ref byte destination, ulong value)
    {
        int index = 0;
        while (value >= 128)
        {
            Unsafe.Add(ref destination, index++) = unchecked((byte)(value | 128));
            value >>= 7;
        }
        Unsafe.Add(ref destination, index) = (byte)value;
        return ref Unsafe.Add(ref destination, index + 1);
    }

    /// <summary>Writes a one-byte field key and little-endian fixed32 bits with one reservation.</summary>
    /// <param name="tag">The generated wire key for a field numbered 1 through 15.</param>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufFixed32(byte tag, uint value)
    {
        EnsureAdditionalCapacity(1 + sizeof(uint));
        WriteObjectHeader(tag, BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));
    }

    /// <summary>Writes little-endian fixed32, sfixed32 or float bits.</summary>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufFixed32(uint value)
    {
        EnsureAdditionalCapacity(sizeof(uint));
        Write(BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));
    }

    /// <summary>Writes a one-byte field key and little-endian fixed64 bits with one reservation.</summary>
    /// <param name="tag">The generated wire key for a field numbered 1 through 15.</param>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufFixed64(byte tag, ulong value)
    {
        EnsureAdditionalCapacity(1 + sizeof(ulong));
        WriteObjectHeader(tag, BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));
    }

    /// <summary>Writes little-endian fixed64, sfixed64 or double bits.</summary>
    /// <param name="value">The field bits.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufFixed64(ulong value)
    {
        EnsureAdditionalCapacity(sizeof(ulong));
        Write(BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));
    }

    /// <summary>Writes a Protobuf bytes value including its byte count.</summary>
    /// <param name="value">The bytes in this field.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteProtobufBytes(scoped ReadOnlySpan<byte> value) => WriteProtobufBytes(0, value);

    /// <summary>Reserves a short key, length and raw payload together, moving aliased input before writing the prefix.</summary>
    /// <param name="tag">A one-byte wire key or zero for an untagged payload.</param>
    /// <param name="value">The bytes or packed storage in wire order.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufBytes(byte tag, scoped ReadOnlySpan<byte> value)
    {
        int keyLength = tag == 0 ? 0 : 1;
        int prefix = keyLength + UnsignedHeaderLength((uint)value.Length);
        int width = checked(prefix + value.Length);
        int start = Position;
        if ((ulong)(uint)start + (uint)width > (uint)_buffer.Length)
        {
            // An input obtained from the same writer must follow its storage when growth returns the old array.
            bool owned = _buffer.Overlaps(value, out int offset) && offset >= 0 && value.Length <= _buffer.Length - offset;
            EnsureAdditionalCapacity(width);
            if (owned)
                value = _buffer.Slice(offset, value.Length);
        }
        Span<byte> record = _buffer.Slice(start);
        if (!value.IsEmpty)
        {
            Span<byte> payload = record.Slice(prefix, value.Length);
            if (value.Overlaps(payload))
                value.CopyTo(payload);
            else
                LuminPackMarshal.CopyCollectionPayload(ref MemoryMarshal.GetReference(payload),
                    ref MemoryMarshal.GetReference(value), (uint)value.Length);
        }
        if (tag != 0)
            record[0] = tag;
        WriteUnsignedHeader(record.Slice(keyLength), (uint)value.Length);
        AdvanceProven(width);
    }

    /// <summary>Writes one Protobuf string with a UTF-8 byte count.</summary>
    /// <param name="value">The non-null field value.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufString(string value) => WriteProtobufString(0, value);

    /// <summary>Reserves a short ASCII record together with its field key.</summary>
    /// <param name="tag">The one-byte field key or zero when already written.</param>
    /// <param name="value">The non-null field value.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void WriteProtobufString(byte tag, string value)
    {
        int length = value.Length;
        if ((uint)(length - 4) <= 28 && ShortAsciiTranscoder.IsSupported && value[0] < 128)
        {
            int prefix = tag == 0 ? 1 : 2;
            EnsureAdditionalCapacity(length + prefix);
            if (ShortAsciiTranscoder.TryEncode(value, _buffer.Slice(Position + prefix, length), escapeJson: false))
            {
                if (tag != 0)
                    Current = tag;
                Unsafe.Add(ref Current, prefix - 1) = (byte)length;
                AdvanceProven(length + prefix);
                return;
            }
        }
        if (tag != 0)
            WriteProtobufVarint(tag);
        WriteProtobufUtf8(value);
    }

    /// <summary>Encodes a length-prefixed UTF-8 payload in place, including exact caller-owned windows.</summary>
    /// <param name="value">The complete field value.</param>
    private void WriteProtobufUtf8(string value)
    {
        // UTF-8 needs at least one byte per UTF-16 unit. Reserve the minimum prefix so
        // a caller-provided span of exactly the encoded size always works.
        int length = value.Length;
        int prefix = UnsignedHeaderLength((uint)length);
        int start = Position;
        if ((ulong)(uint)start + (uint)length + (uint)prefix > (uint)_buffer.Length)
        {
            WriteSizedProtobufUtf8(value);
            return;
        }
        Span<byte> payload = _buffer.Slice(start + prefix);
        OperationStatus status = StringSerializer.EncodeReplacingUtf8Record(value, payload, out int written);
        if (status == OperationStatus.DestinationTooSmall)
        {
            WriteSizedProtobufUtf8(value);
            return;
        }
        if (status != OperationStatus.Done)
            LuminPackExceptionHelper.ThrowFailedEncoding(status);
        if (written < 128)
        {
            Current = (byte)written;
            AdvanceProven(written + 1);
            return;
        }
        int width = UnsignedHeaderLength((uint)written);
        AdvanceProven(prefix + written);
        if (width != prefix)
            ExpandProtobufLength(start, prefix, width, written);
        WriteUnsignedHeader(_buffer.Slice(start), (uint)written);
    }

    /// <summary>Sizes an exhausted window once to grow directly to the complete UTF-8 field.</summary>
    /// <param name="value">The complete field value.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteSizedProtobufUtf8(string value)
    {
        int count = LuminPackMarshal.CountReplacingUtf8Bytes(value);
        int prefix = UnsignedHeaderLength((uint)count);
        Span<byte> record = Reserve(Position, checked(prefix + count));
        var status = StringSerializer.SerializeAsUtf8(value, record.Slice(prefix), out _, out int written);
        if (status != OperationStatus.Done || written != count)
            LuminPackExceptionHelper.ThrowFailedEncoding(status);
        WriteUnsignedHeader(record, (uint)count);
        AdvanceProven(prefix + count);
    }

    /// <summary>Moves a committed field only when its length crosses a base-128 boundary.</summary>
    /// <param name="start">The absolute prefix offset.</param>
    /// <param name="prefix">The initially reserved prefix width.</param>
    /// <param name="width">The required prefix width.</param>
    /// <param name="length">The committed payload length.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ExpandProtobufLength(int start, int prefix, int width, int length)
    {
        EnsureAdditionalCapacity(width - prefix);
        // Growth can replace the backing array. Reacquire both overlapping windows.
        _buffer.Slice(start + prefix, length).CopyTo(_buffer.Slice(start + width));
        AdvanceProven(width - prefix);
    }

    /// <summary>Starts a length-delimited field after its tag without measuring the nested message twice.</summary>
    /// <returns>The offset to pass to <see cref="EndProtobufLength"/> after writing the body.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int BeginProtobufLength()
    {
        int offset = Position;
        WriteProtobufVarint(0);
        return offset;
    }

    /// <summary>Reserves a one-byte key and length together for a nested message or map entry.</summary>
    /// <param name="tag">The length-delimited key for a field numbered 1 through 15.</param>
    /// <returns>The length position to pass to <see cref="EndProtobufLength"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int BeginProtobufLength(byte tag)
    {
        int offset = Position + 1;
        WriteProtobufField(tag, 0);
        return offset;
    }

    /// <summary>Backpatches a minimal varint length, moving the body only for a multi-byte length.</summary>
    /// <param name="offset">The prefix offset returned by <see cref="BeginProtobufLength()"/>.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EndProtobufLength(int offset)
    {
        int end = Position;
        if (offset < 0 || offset >= end)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(offset));
        int length = end - offset - 1;
        if (length < 128)
        {
            _buffer[offset] = (byte)length;
            return;
        }
        FinishLongProtobufLength(offset, length);
    }

    /// <summary>Expands a nested length which cannot fit its initial byte.</summary>
    /// <param name="offset">The committed prefix location.</param>
    /// <param name="length">The completed payload width.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void FinishLongProtobufLength(int offset, int length)
    {
        int width = UnsignedHeaderLength((uint)length);
        ExpandProtobufLength(offset, 1, width, length);
        WriteUnsignedHeader(_buffer.Slice(offset), (uint)length);
    }
}
