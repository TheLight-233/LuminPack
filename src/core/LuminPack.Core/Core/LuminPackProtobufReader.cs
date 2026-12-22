using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Security;
using LuminPack.Utility;

namespace LuminPack.Core;

/// <summary>Reads one bounded Protobuf message or packed field for a generated formatter.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public ref partial struct LuminPackProtobufReader
{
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

    /// <summary>Gets the byte count left in this bounded message.</summary>
    public readonly int RemainingLength => _remaining.Length;

    /// <summary>Checks the accumulated count across all occurrences before adding an element.</summary>
    /// <param name="count">The number of elements already decoded.</param>
    public readonly void CheckAppend(int count)
    {
        if (count >= _collectionLimit)
            LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf collection length exceeded.");
    }

    /// <summary>Checks a map insertion without probing for existing keys below the limit.</summary>
    /// <typeparam name="TKey">The map key type.</typeparam>
    /// <typeparam name="TValue">The map value type.</typeparam>
    /// <param name="map">The staged map.</param>
    /// <param name="key">The decoded key. A duplicate replaces its value even at the limit.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void CheckMapAppend<TKey, TValue>(Dictionary<TKey, TValue> map, TKey key) where TKey : notnull
    {
        if (map.Count >= _collectionLimit && !map.ContainsKey(key))
            LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf collection length exceeded.");
    }

    /// <summary>Validates a field key before generated dispatch.</summary>
    /// <returns>The field number shifted left three bits, combined with its wire type.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadTag()
    {
        ulong tag = ReadVarint(tag: true);
        if (tag < 8 || tag > uint.MaxValue || (tag & 7) > 5)
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf tag.");
        return (uint)tag;
    }

    /// <summary>Consumes an expected generated key, leaving a different field untouched.</summary>
    /// <param name="tag">The already validated field number and wire type from the schema.</param>
    /// <returns>Whether the next tag matched.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadTag(uint tag)
    {
        ReadOnlySpan<byte> source = _remaining;
        if (source.IsEmpty || tag < 8 || (tag & 7) > 5)
            return false;
        if (tag >= 128)
        {
            var scan = this;
            if (scan.ReadTag() != tag)
                return false;
            _remaining = scan._remaining;
            return true;
        }
        ref byte first = ref MemoryMarshal.GetReference(source);
        if (first != tag)
            return false;
        _remaining = LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, 1), source.Length - 1);
        return true;
    }

    /// <summary>Reads up to ten base-128 bytes, rejecting truncation and overflow.</summary>
    /// <returns>The unsigned bits of the integer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadVarint() => ReadVarint(tag: false);

    /// <summary>Shares the short integer paths between keys and values.</summary>
    /// <param name="tag">Whether a fifth continuation byte must be rejected.</param>
    /// <returns>The decoded unsigned bits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong ReadVarint(bool tag)
    {
        ReadOnlySpan<byte> source = _remaining;
        ref byte first = ref MemoryMarshal.GetReference(source);
        if (!source.IsEmpty && first < 128)
        {
            byte value = first;
            _remaining = LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, 1), source.Length - 1);
            return value;
        }
        if (source.Length >= 2 && Unsafe.Add(ref first, 1) < 128)
        {
            uint result = (uint)(first & 127) | (uint)Unsafe.Add(ref first, 1) << 7;
            _remaining = LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, 2), source.Length - 2);
            return result;
        }
        return ReadMultibyte(tag);
    }

    /// <summary>Validates continuation bytes, including the single data bit allowed in the tenth byte.</summary>
    /// <param name="tag">Whether the input is a field key limited to five bytes.</param>
    /// <returns>The decoded integer.</returns>
    private ulong ReadMultibyte(bool tag)
    {
        ReadOnlySpan<byte> source = _remaining;
        ref byte first = ref MemoryMarshal.GetReference(source);
        int start = 0;
        ulong value = 0;
        if (source.Length >= 5)
        {
            uint head = LuminPackReader.Read<uint>(ref first);
            if (!BitConverter.IsLittleEndian)
                head = BinaryPrimitives.ReverseEndianness(head);
            if ((head & 0x80808080u) == 0x80808080u)
            {
                // Four continuation bytes carry 28 data bits. Keep all seven bits of byte five
                // because this reader also handles lengths, tags and unsigned 64-bit values.
                ulong word = (head & 0x7fu) | ((head >> 1) & 0x3f80u) | ((head >> 2) & 0x1fc000u) |
                    ((head >> 3) & 0xfe00000u) | ((ulong)(Unsafe.Add(ref first, 4) & 127) << 28);
                if (Unsafe.Add(ref first, 4) < 128)
                {
                    _remaining = source.Slice(5);
                    return word;
                }
                // Even an overlong encoding of a small field key must end within five bytes.
                if (tag)
                    LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf tag.");
                // The sign extension of a negative int32 is always four FF bytes and a final 01.
                if (source.Length >= 10 && LuminPackReader.Read<uint>(ref Unsafe.Add(ref first, 5)) == uint.MaxValue &&
                    Unsafe.Add(ref first, 9) == 1)
                {
                    _remaining = source.Slice(10);
                    return word | (ulong.MaxValue << 35);
                }
                // The first five continuation bytes are already checked and decoded.
                value = word;
                start = 5;
            }
        }
        for (int i = start; i < source.Length && i < 10; i++)
        {
            byte current = Unsafe.Add(ref first, i);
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadFixed32()
    {
        uint bits = LuminPackReader.Read<uint>(ref MemoryMarshal.GetReference(Take(sizeof(uint))));
        return BitConverter.IsLittleEndian ? bits : BinaryPrimitives.ReverseEndianness(bits);
    }

    /// <summary>Reads a complete little-endian fixed64 field.</summary>
    /// <returns>The field bits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadFixed64()
    {
        ulong bits = LuminPackReader.Read<ulong>(ref MemoryMarshal.GetReference(Take(sizeof(ulong))));
        return BitConverter.IsLittleEndian ? bits : BinaryPrimitives.ReverseEndianness(bits);
    }

    /// <summary>Decodes a complete UTF-8 string within its character limit.</summary>
    /// <returns>The validated string.</returns>
    public string ReadString() => ReadString(null);

    /// <summary>Reuses an immutable string only when its canonical bytes match the checked field.</summary>
    /// <param name="previous">An existing string, if available.</param>
    /// <returns>The decoded or retained string.</returns>
    public string ReadString(string? previous)
    {
        ReadOnlySpan<byte> bytes = Take(ReadVarint());
        if (bytes.IsEmpty)
            return string.Empty;
        if (previous != null && previous.Length <= _stringLimit && previous.Length <= bytes.Length &&
            StringSerializer.MatchesUtf8Record(bytes, previous))
            return previous;
        ref byte source = ref MemoryMarshal.GetReference(bytes);
        if (bytes.Length <= _stringLimit)
        {
#if NET8_0_OR_GREATER
            if (StringSerializer.TryReadShortAsciiString(ref source, bytes.Length) is { } ascii)
#else
            if (StringSerializer.TryDecodeShortAscii(ref source, bytes.Length) is { } ascii)
#endif
                return ascii;
        }
        // Unlike the native UTF-8 record, Protobuf carries no UTF-16 count.
        if (!StringSerializer.TryGetStrictUtf8CharacterCount(bytes, out int count))
            LuminPackExceptionHelper.ThrowInvalidDataException("Invalid UTF-8 in Protobuf string.");
        if (count > _stringLimit)
            LuminPackExceptionHelper.ThrowInvalidDataException("Protobuf string length exceeded.");
#if NET8_0_OR_GREATER
        if (count == bytes.Length && count > 32 && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated && IntPtr.Size == 8)
            return StringSerializer.ReadValidatedAscii(ref source, count);
#endif
        return StringSerializer.DeserializeUtf8(ref source, bytes.Length, count);
    }

    /// <summary>Compares one length-delimited field on a private matching cursor.</summary>
    /// <param name="value">The previous string to retain.</param>
    /// <returns>Whether the field contains the same valid UTF-8 text within the configured limit.</returns>
    public bool MatchesString(string? value)
    {
        var bytes = Take(ReadVarint());
        return value != null && value.Length <= _stringLimit && value.Length <= bytes.Length &&
            StringSerializer.MatchesUtf8Record(bytes, value);
    }

    /// <summary>Compares a length-delimited byte array on a private matching cursor.</summary>
    /// <param name="value">The previous byte array to retain.</param>
    /// <returns>Whether the bytes are equal, independent of the payload and within the configured limit.</returns>
    public bool MatchesBytes(byte[]? value)
    {
        var bytes = Take(ReadVarint());
        return value != null && bytes.Length <= _collectionLimit && bytes.SequenceEqual(value) && !bytes.Overlaps(value);
    }

    /// <summary>Copies a complete, length-checked bytes field.</summary>
    /// <returns>The field contents.</returns>
    public byte[] ReadBytes() => ReadBytes(null);

    /// <summary>Retains matching bytes without modifying storage visible to the caller during decoding.</summary>
    /// <param name="previous">The prior field, if any.</param>
    /// <returns>A retained field or a copy independent of the input.</returns>
    public byte[] ReadBytes(byte[]? previous)
    {
        ReadOnlySpan<byte> bytes = Take(ReadVarint());
        LuminPackInputPolicy.CheckCollectionLength(bytes.Length, _collectionLimit);
        if (bytes.IsEmpty)
            return Array.Empty<byte>();
        if (previous != null && bytes.SequenceEqual(previous) && !bytes.Overlaps(previous))
            return previous;
        return CopyPackedStorage<byte>(bytes, null)!;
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuminPackProtobufReader ReadBlock(bool packed = false)
    {
        ReadOnlySpan<byte> source = _remaining;
        ref byte first = ref MemoryMarshal.GetReference(source);
        if (!source.IsEmpty)
        {
            int size = first;
            if (size < 128 && size < source.Length)
            {
                _remaining = LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, size + 1), source.Length - size - 1);
                return new LuminPackProtobufReader(LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, 1), size),
                    _collectionLimit, _stringLimit, packed ? _depth : _depth - 1);
            }
        }
        return ReadLongBlock(packed);
    }

    /// <summary>Validates a variable-width length prefix and the complete block.</summary>
    /// <param name="packed">Whether the field preserves the current nesting depth.</param>
    /// <returns>A checked child cursor.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private LuminPackProtobufReader ReadLongBlock(bool packed) =>
        new(Take(ReadVarint()), _collectionLimit, _stringLimit, packed ? _depth : _depth - 1);

    /// <summary>Starts the next occurrence of the same embedded message without crossing a field boundary.</summary>
    /// <param name="parent">The containing message, already positioned after the current occurrence.</param>
    /// <param name="tag">The singular field key, or zero for a standalone block.</param>
    /// <returns>Whether a nonempty segment follows in the run.</returns>
    public bool NextSegment(ref LuminPackProtobufReader parent, uint tag)
    {
        if (tag == 0 || !End)
            return false;
        while (parent.TryReadTag(tag))
        {
            this = parent.ReadBlock();
            if (!End)
                return true;
        }
        return false;
    }

    /// <summary>Checks the raw suffix before the generated reader validates the tags against the current schema.</summary>
    /// <param name="fields">The prior unknown fields.</param>
    /// <returns>Whether the remaining bytes are identical.</returns>
    public readonly bool MatchesUnknown(LuminPackProtobufUnknownFields fields) => _remaining.SequenceEqual(fields.Bytes);

    /// <summary>Validates and retains one whole unknown field starting at its original key.</summary>
    /// <param name="fields">The private storage of this message.</param>
    public void ReadUnknown(ref LuminPackProtobufUnknownFields.Builder fields)
    {
        ReadOnlySpan<byte> source = _remaining;
        Skip(ReadTag());
        fields.Append(source.Slice(0, source.Length - _remaining.Length));
    }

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
        ref byte first = ref MemoryMarshal.GetReference(_remaining);
        _remaining = LuminPackMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref first, (int)length), _remaining.Length - (int)length);
        return LuminPackMarshal.CreateReadOnlySpan(ref first, (int)length);
    }
}
