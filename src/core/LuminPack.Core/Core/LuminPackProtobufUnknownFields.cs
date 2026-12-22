using System.ComponentModel;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack;

/// <summary>Owns the unrecognized wire fields of one Protobuf message, in encounter order.</summary>
/// <remarks>Declare one writable member of this type without a field number to retain unknown fields.
/// Assign <c>default</c> to discard them. Copies share immutable storage.</remarks>
public readonly struct LuminPackProtobufUnknownFields
{
    private readonly byte[]? _data;

    /// <summary>Gets the number of retained bytes including the original keys and lengths.</summary>
    public int Length { get; }

    /// <summary>Gets the complete validated fields without copying their storage.</summary>
    public ReadOnlySpan<byte> Bytes => _data.AsSpan(0, Length);

    /// <summary>Captures storage after validation of the enclosing message.</summary>
    /// <param name="data">The owned wire bytes.</param>
    /// <param name="length">The occupied prefix.</param>
    private LuminPackProtobufUnknownFields(byte[]? data, int length)
    {
        _data = data;
        Length = length;
    }

    /// <summary>Stages a replacement or merge without modifying any published bytes.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Builder
    {
        private LuminPackProtobufUnknownFields _previous;
        private byte[]? _buffer;
        private int _length;
        private int _capacity;

        /// <summary>Indicates whether the first unknown record still needs a size scan.</summary>
        public readonly bool NeedsSize => _capacity == 0;

        /// <summary>Starts a bounded message. A replacement may reuse an equal prefix of the previous storage.</summary>
        /// <param name="previous">Fields from the previous receiver, if present.</param>
        /// <param name="merge">Whether to append to an earlier occurrence of the same message.</param>
        public Builder(LuminPackProtobufUnknownFields previous, bool merge)
        {
            _previous = previous;
            _buffer = null;
            _length = merge ? previous.Length : 0;
            _capacity = 0;
        }

        /// <summary>Records the checked sum of the unknown records before the first copy.</summary>
        /// <param name="size">The byte count of all unknown records in the current message.</param>
        public void SetSize(int size)
        {
            if (size <= 0 || _capacity != 0 || size > int.MaxValue - _length)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid Protobuf unknown field size.");
            _capacity = _length + size;
        }

        /// <summary>Appends one complete, validated wire field.</summary>
        /// <param name="field">The original key and value bytes.</param>
        internal void Append(ReadOnlySpan<byte> field)
        {
            if (field.Length > _capacity - _length)
                LuminPackExceptionHelper.ThrowInvalidDataException("The Protobuf message changed during decoding.");
            int end = _length + field.Length;
            if (_buffer == null && end <= _previous.Length && _previous.Bytes.Slice(_length, field.Length).SequenceEqual(field))
            {
                _length = end;
                return;
            }
            if (_buffer == null)
            {
                // Complete publishes only after every byte in this checked range has been supplied.
                _buffer = LuminPackMarshal.AllocateUninitializedArray<byte>(_capacity);
                _previous.Bytes.Slice(0, _length).CopyTo(_buffer);
            }
            field.CopyTo(_buffer.AsSpan(_length));
            _length = end;
        }

        /// <summary>Transfers the staged bytes to the completed message.</summary>
        /// <returns>Immutable storage independent of the source message buffer.</returns>
        public LuminPackProtobufUnknownFields Complete()
        {
            if (_capacity != 0 && _capacity != _length)
                LuminPackExceptionHelper.ThrowInvalidDataException("The Protobuf message changed during decoding.");
            var fields = _length == 0 ? default : new LuminPackProtobufUnknownFields(_buffer ?? _previous._data, _length);
            this = default;
            return fields;
        }
    }
}
