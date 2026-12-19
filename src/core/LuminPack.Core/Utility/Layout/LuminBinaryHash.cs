using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Utility;

/// <summary>Hashes a complete binary record using the field descriptions supplied by generated callers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class LuminBinaryHash
{
    /// <summary>Hashes a single bounded record in field order.</summary>
    public ref partial struct Cursor
    {
        private ReadOnlySpan<byte> _remaining;
        private LuminBinaryHash64 _hash;
        private List<int>? _references;
        private LuminPackVersionRegistry _schemas;

        /// <summary>Starts a snapshot without copying the input.</summary>
        /// <param name="record">The complete uncompressed record.</param>
        public Cursor(ReadOnlySpan<byte> record)
        {
            _remaining = record;
            _hash = default;
            _references = null;
            _schemas = default;
        }

        /// <summary>Returns a hash only when the generated traversal consumed one complete record.</summary>
        /// <param name="valid">Whether all fields and their framing were accepted.</param>
        /// <returns>The seed-zero XXH64 of the significant bytes.</returns>
        public ulong Finish(bool valid)
        {
            if (!valid || !_remaining.IsEmpty)
                LuminPackExceptionHelper.ThrowInvalidDataException("BinaryHash requires one complete record with valid framing.");
            return _hash.Digest();
        }

        /// <summary>Hashes a contiguous field or packed block and consumes its exact width.</summary>
        /// <param name="width">Bytes per value.</param>
        /// <param name="count">Number of values.</param>
        /// <returns>Whether the complete block was available.</returns>
        public bool Packed(int width, int count = 1)
        {
            long length = (long)width * count;
            if (width < 0 || count < 0 || length > _remaining.Length)
                return false;
            Append((int)length);
            return true;
        }

        /// <summary>Hashes local native storage in field order, skipping padding.</summary>
        /// <typeparam name="T">The native element type.</typeparam>
        /// <typeparam name="TLayout">Its field description.</typeparam>
        /// <param name="count">Number of elements.</param>
        /// <returns>Whether the complete block was available.</returns>
        public bool Native<T, TLayout>(int count) where TLayout : struct, ILuminPortableLayout =>
            Local<T, TLayout>.Layout.HashFields(ref _remaining, count, ref _hash);

        /// <summary>Uses a layout tag to locate fields without hashing the tag itself.</summary>
        /// <typeparam name="TLayout">The generated layout models.</typeparam>
        /// <param name="count">Number of elements.</param>
        /// <returns>Whether the block has a known layout and sufficient bytes.</returns>
        public bool Tagged<TLayout>(int count) where TLayout : struct, ILuminStorageLayout
        {
            if (count <= 0)
                return count == 0;
            var models = TaggedLayouts<TLayout>.Models;
            int index = 0;
            if (models.Length != 1)
            {
                if (_remaining.IsEmpty || _remaining[0] == 0 || _remaining[0] > models.Length)
                    return false;
                index = _remaining[0] - 1;
                _remaining = _remaining.Slice(1);
            }
            return models[index].HashFields(ref _remaining, count, ref _hash);
        }

        /// <summary>Checks a positional member count or nullable marker.</summary>
        /// <param name="expected">Marker for a present value.</param>
        /// <returns>One for present, zero for null, or minus one for invalid markers.</returns>
        public int Header(int expected)
        {
            if (_remaining.IsEmpty)
                return -1;
            int marker = _remaining[0];
            Append(1);
            return marker == LuminPackCode.NullObject ? 0 : marker == expected ? 1 : -1;
        }

        /// <summary>Checks count framing and, for rectangular arrays, every dimension and their product.</summary>
        /// <param name="rank">One for ordinary collections, otherwise the array rank.</param>
        /// <returns>The count, zero for null, or minus one on failure.</returns>
        public int Count(int rank = 1)
        {
            long product = 1;
            if (rank > 1)
            {
                int present = Header(0);
                if (present != 1)
                    return present;
                for (int i = 0; i < rank; i++)
                {
                    int dimension = ReadInt();
                    if (dimension < 0 || (product *= dimension) > int.MaxValue)
                        return -1;
                }
            }
            int count = ReadInt();
            if (rank == 1 && count == LuminPackCode.NullCollection)
                return 0;
            return count < 0 || rank > 1 && count != product ? -1 : count;
        }

        /// <summary>Checks the count and the three stored ring-buffer words of a nonempty queue.</summary>
        /// <returns>The count, or minus one for invalid framing.</returns>
        public int QueueCount()
        {
            int count = Count();
            if (count <= 0)
                return count;
            return ReadInt() >= 0 && ReadInt() >= 0 && ReadInt() == count ? count : -1;
        }

        /// <summary>Hashes encoded string bytes, including framing, without constructing a string.</summary>
        /// <param name="encoding">The declared encoding.</param>
        /// <param name="recording">The declared length or terminator format.</param>
        /// <returns>Whether the frame is complete.</returns>
        public bool Text(LuminPackStringEncoding encoding, LuminPackStringRecording recording)
        {
            bool utf8 = encoding == LuminPackStringEncoding.UTF8;
            if (recording == LuminPackStringRecording.Token)
            {
                if (utf8)
                {
                    int end = _remaining.IndexOf((byte)0);
                    return end >= 0 && Packed(end + 1);
                }
                for (int i = 0; i <= _remaining.Length - 2; i += 2)
                    if ((_remaining[i] | _remaining[i + 1]) == 0)
                        return Packed(i + 2);
                return false;
            }
            bool variable = recording == LuminPackStringRecording.VarInt;
            int header = variable ? ReadVariableHeader() : ReadInt();
            if (header < -1)
                return false;
            if (!utf8)
                return header == -1 || Packed(StringSerializer.Utf16RecordPayload(header));
            int chars = variable ? ReadVariableHeader() : ReadInt();
            if (header == -1)
                return chars == -1;
            if (chars < (variable ? 0 : -1) || chars > header || header != 0 && chars == 0)
                return false;
            return Packed(header);
        }

        /// <summary>Consumes a little-endian integer.</summary>
        /// <returns>The value, or an invalid negative length for missing bytes.</returns>
        private int ReadInt()
        {
            if (_remaining.Length < 4)
                return -2;
            int value = BinaryPrimitives.ReadInt32LittleEndian(_remaining);
            Append(4);
            return value;
        }

        /// <summary>Reads canonical base-128 lengths with the string codec's null bias.</summary>
        /// <returns>The unbiased header or an invalid negative length.</returns>
        private int ReadVariableHeader() => ReadVariableLength(1);

        /// <summary>Consumes canonical base-128 string lengths or schema ordinals.</summary>
        /// <param name="bias">One for string headers and zero for schema ordinals.</param>
        /// <returns>The decoded value, or minus two on failure.</returns>
        private int ReadVariableLength(uint bias)
        {
            uint value = 0;
            for (int i = 0; i < 5 && i < _remaining.Length; i++)
            {
                byte part = _remaining[i];
                if (i == 4 && part > 8)
                    return -2;
                value |= (uint)(part & 127) << (7 * i);
                if (part < 128)
                {
                    if (i != 0 && part == 0 || value > int.MaxValue + bias)
                        return -2;
                    Append(i + 1);
                    return unchecked((int)(value - bias));
                }
            }
            return -2;
        }

        /// <summary>Hashes a validated frame and advances the input.</summary>
        /// <param name="length">The checked byte count.</param>
        private void Append(int length)
        {
            _hash.Append(_remaining.Slice(0, length));
            _remaining = _remaining.Slice(length);
        }
    }

    /// <summary>Caches field runs for one verified local stride.</summary>
    private static class Local<T, TLayout> where TLayout : struct, ILuminPortableLayout
    {
        internal static readonly LuminLayout Layout;

        /// <summary>Measures the generated storage view once without touching user data.</summary>
        static Local()
        {
            var layout = default(TLayout);
            int width = Unsafe.SizeOf<T>();
            var offsets = new int[layout.WireSize];
            layout.Describe(offsets);
            Layout = FieldLayout(offsets, width);
        }
    }

    /// <summary>Caches one field traversal for each recognized storage model.</summary>
    private static class TaggedLayouts<TLayout> where TLayout : struct, ILuminStorageLayout
    {
        internal static readonly LuminLayout[] Models;

        /// <summary>Groups adjacent field bytes in declaration order for each model.</summary>
        static TaggedLayouts()
        {
            var layout = default(TLayout);
            int models = layout.ModelCount;
            if (models < 1 || models > 250)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage model count.");
            Models = new LuminLayout[models];
            var offsets = new int[layout.WireSize];
            for (int i = 0; i < models; i++)
            {
                int width = layout.ModelSize(i + 1);
                layout.DescribeModel(i + 1, offsets);
                Models[i] = FieldLayout(offsets, width);
            }
        }
    }

    /// <summary>Builds a checked permutation to packed field order.</summary>
    /// <param name="offsets">The field bytes in declaration order.</param>
    /// <param name="width">The complete storage stride.</param>
    /// <returns>The cached conversion to a gap-free field stream.</returns>
    private static LuminLayout FieldLayout(int[] offsets, int width)
    {
        var packed = new int[offsets.Length];
        for (int i = 0; i < offsets.Length; i++)
        {
            if (offsets[i] < 0 || offsets[i] >= width)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage field offset.");
            packed[i] = i;
        }
        return new LuminLayout(offsets, width, packed, packed.Length, allowVectors: packed.Length != 0);
    }
}
