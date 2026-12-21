using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Security;
using LuminPack.Utility;

namespace LuminPack.Core;

/// <summary>Reads one bounded Protobuf message or packed field for a generated formatter.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public ref partial struct LuminPackProtobufReader
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private ReadOnlySpan<byte> _remaining;
    private readonly int _collectionLimit;
    private readonly int _stringLimit;
    private readonly int _depth;

    /// <summary>Starts a message with the root's frozen input limits.</summary>
    /// <param name="source">Exactly one message, without a transport header.</param>
    /// <param name="collectionLimit">Maximum elements per collection or bytes field.</param>
    /// <param name="stringLimit">Maximum UTF-16 units per string.</param>
    /// <param name="depth">Remaining message depth including the current message.</param>
    public LuminPackProtobufReader(ReadOnlySpan<byte> source, int collectionLimit, int stringLimit, int depth)
    {
        if (depth <= 0)
            LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf nesting depth exceeded.");
        _remaining = source;
        _collectionLimit = collectionLimit;
        _stringLimit = stringLimit;
        _depth = depth;
    }

    /// <summary>Indicates that this field or message has been completely consumed.</summary>
    public readonly bool End => _remaining.IsEmpty;

    /// <summary>Checks the accumulated count across all occurrences before adding an element.</summary>
    /// <param name="count">The number of elements already decoded.</param>
    public readonly void CheckAppend(int count)
    {
        if (count >= _collectionLimit)
            LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf collection length exceeded.");
    }

    /// <summary>Validates a field key before generated dispatch.</summary>
    /// <returns>The field number shifted left three bits, combined with its wire type.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadTag()
    {
        ulong tag = ReadVarint();
        if (tag < 8 || tag > uint.MaxValue || (tag & 7) > 5)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf tag.");
        return (uint)tag;
    }

    /// <summary>Reads up to ten base-128 bytes, rejecting truncation and overflow.</summary>
    /// <returns>The unsigned bits of the integer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadVarint()
    {
        ReadOnlySpan<byte> source = _remaining;
        if (!source.IsEmpty && source[0] < 128)
        {
            _remaining = source.Slice(1);
            return source[0];
        }
        return ReadMultibyte();
    }

    /// <summary>Validates continuation bytes, including the single data bit allowed in the tenth byte.</summary>
    /// <returns>The decoded integer.</returns>
    private ulong ReadMultibyte()
    {
        ReadOnlySpan<byte> source = _remaining;
        if (source.Length >= 2 && source[1] < 128)
        {
            _remaining = source.Slice(2);
            return (uint)(source[0] & 127) | (uint)source[1] << 7;
        }
        if (source.Length >= 5)
        {
            uint head = BinaryPrimitives.ReadUInt32LittleEndian(source);
            if ((head & 0x80808080u) == 0x80808080u)
            {
                // Four continuation bytes carry 28 data bits. Keep all seven bits of byte five
                // because this reader also handles lengths, tags and unsigned 64-bit values.
                ulong word = (head & 0x7fu) | ((head >> 1) & 0x3f80u) | ((head >> 2) & 0x1fc000u) |
                    ((head >> 3) & 0xfe00000u) | ((ulong)(source[4] & 127) << 28);
                if (source[4] < 128)
                {
                    _remaining = source.Slice(5);
                    return word;
                }
                // The sign extension of a negative int32 is always four FF bytes and a final 01.
                if (source.Length >= 10 && BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(5)) == uint.MaxValue &&
                    source[9] == 1)
                {
                    _remaining = source.Slice(10);
                    return word | (ulong.MaxValue << 35);
                }
            }
        }
        ulong value = 0;
        for (int i = 0; i < source.Length && i < 10; i++)
        {
            byte current = source[i];
            if (i == 9 && current > 1)
                break;
            value |= (ulong)(current & 127) << (i * 7);
            if (current < 128)
            {
                _remaining = source.Slice(i + 1);
                return value;
            }
        }
        LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf varint.");
        return 0;
    }

    /// <summary>Decodes sint32 after narrowing to the low 32 bits of the input varint.</summary>
    /// <returns>The signed 32-bit value.</returns>
    public int ReadZigZag32()
    {
        uint value = unchecked((uint)ReadVarint());
        return (int)(value >> 1) ^ -(int)(value & 1);
    }

    /// <summary>Reads a signed ZigZag integer.</summary>
    /// <returns>The signed result.</returns>
    public long ReadZigZag()
    {
        ulong value = ReadVarint();
        return (long)(value >> 1) ^ -(long)(value & 1);
    }

    /// <summary>Reads a complete little-endian fixed32 field.</summary>
    /// <returns>The field bits.</returns>
    public uint ReadFixed32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    /// <summary>Reads a complete little-endian fixed64 field as two words.</summary>
    /// <returns>The field bits.</returns>
    public ulong ReadFixed64()
    {
        ReadOnlySpan<byte> bytes = Take(8);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes) | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)) << 32);
    }

    /// <summary>Decodes a complete UTF-8 string within its character limit.</summary>
    /// <returns>The validated string.</returns>
    public string ReadString()
    {
        ReadOnlySpan<byte> bytes = Take(ReadVarint());
#if NET8_0_OR_GREATER
        if (BitConverter.IsLittleEndian && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated &&
            (uint)(bytes.Length - 4) <= 28 && bytes.Length <= _stringLimit && bytes[0] < 128)
        {
            ref byte source = ref MemoryMarshal.GetReference(bytes);
            string? ascii = bytes.Length <= 16
                ? StringSerializer.ReadShortAsciiString(ref source, bytes.Length)
                : ShortAsciiTranscoder.TryDecodeMedium(ref source, bytes.Length);
            if (ascii != null)
                return ascii;
        }
#endif
        return DecodeString(bytes, _stringLimit);
    }

    /// <summary>Validates UTF-8 and enforces the UTF-16 limit before publishing a string.</summary>
    /// <param name="bytes">The delimited field bytes.</param>
    /// <param name="limit">Maximum UTF-16 character count.</param>
    /// <returns>The decoded string.</returns>
    private static string DecodeString(ReadOnlySpan<byte> bytes, int limit)
    {
        try
        {
            if (bytes.Length > limit && Utf8.GetCharCount(bytes) > limit)
                LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf string length exceeded.");
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid UTF-8 in Protobuf string.");
            return string.Empty;
        }
    }

    /// <summary>Copies a complete, length-checked bytes field.</summary>
    /// <returns>The field contents.</returns>
    public byte[] ReadBytes()
    {
        ReadOnlySpan<byte> bytes = Take(ReadVarint());
        LuminPackInputPolicy.CheckCollectionLength(bytes.Length, _collectionLimit);
        return bytes.ToArray();
    }

    /// <summary>Validates a complete fixed-width packed segment before allocating its destination.</summary>
    /// <param name="width">The wire width of one fixed scalar.</param>
    /// <returns>The checked payload, without its length prefix.</returns>
    public ReadOnlySpan<byte> ReadPackedBytes(int width)
    {
        ReadOnlySpan<byte> bytes = Take(ReadVarint());
        if (width is not (4 or 8) || bytes.Length % width != 0)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf fixed-width block.");
        LuminPackInputPolicy.CheckCollectionLength(bytes.Length / width, _collectionLimit);
        return bytes;
    }

    /// <summary>Bounds a child message or packed sequence to its own length prefix.</summary>
    /// <param name="packed">A packed scalar sequence does not increase message depth.</param>
    /// <returns>An isolated cursor sharing the root limits.</returns>
    public LuminPackProtobufReader ReadBlock(bool packed = false) =>
        new(Take(ReadVarint()), _collectionLimit, _stringLimit, packed ? _depth : _depth - 1);

    /// <summary>Skips an unknown field, including a legacy group with matching end tag.</summary>
    /// <param name="tag">The already validated field key.</param>
    public void Skip(uint tag) => Skip(tag, _depth);

    /// <summary>Bounds nested unknown groups by both the input policy and the available stack.</summary>
    /// <param name="tag">The field key.</param>
    /// <param name="depth">Remaining depth including this scope.</param>
    private void Skip(uint tag, int depth)
    {
        switch (tag & 7)
        {
            case 0:
                ReadVarint();
                break;
            case 1:
                Take(8);
                break;
            case 2:
                Take(ReadVarint());
                break;
            case 3:
                LuminPackExceptionHelper.EnsureSufficientStack();
                if (depth <= 1)
                    LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf group nesting depth exceeded.");
                uint next;
                while ((next = ReadTag()) != tag + 1)
                    Skip(next, depth - 1);
                break;
            case 5:
                Take(4);
                break;
            default:
                LuminPackExceptionHelper.ThrowInvalidDataException("Unexpected Protobuf end group.");
                break;
        }
    }

    /// <summary>Validates the full requested range before narrowing or moving the cursor.</summary>
    /// <param name="length">The field width or decoded length.</param>
    /// <returns>The checked field window.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ReadOnlySpan<byte> Take(ulong length)
    {
        if (length > (uint)_remaining.Length)
            LuminPackExceptionHelper.ThrowInvalidDataException("Truncated Protobuf field.");
        ReadOnlySpan<byte> result = _remaining.Slice(0, (int)length);
        _remaining = _remaining.Slice((int)length);
        return result;
    }
}
