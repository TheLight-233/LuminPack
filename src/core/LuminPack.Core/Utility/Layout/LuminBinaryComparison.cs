using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Utility;

/// <summary>Compares complete binary records using the field descriptions supplied by generated callers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class LuminBinaryComparison
{
    /// <summary>Compares a scalar or packed representation with no gaps.</summary>
    /// <param name="left">The first record.</param>
    /// <param name="right">The second record.</param>
    /// <param name="width">The packed element width, possibly zero.</param>
    /// <param name="collection">Whether the records start with an element count.</param>
    /// <returns>Whether framing and all field bytes match.</returns>
    public static bool Packed(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, int width, bool collection)
    {
        var cursor = new Cursor(left, right);
        int count = collection ? cursor.Count() : 1;
        return cursor.Packed(width, count) && cursor.Complete;
    }

    /// <summary>Compares headerless elements using the actual field positions of the local runtime.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <typeparam name="TLayout">The generated field description.</typeparam>
    /// <param name="left">The first record.</param>
    /// <param name="right">The second record.</param>
    /// <param name="collection">Whether the records start with an element count.</param>
    /// <returns>Whether framing and all field bytes match.</returns>
    public static bool Native<T, TLayout>(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, bool collection)
        where TLayout : struct, ILuminPortableLayout
    {
        var cursor = new Cursor(left, right);
        int count = collection ? cursor.Count() : 1;
        return cursor.Native<T, TLayout>(count) && cursor.Complete;
    }

    /// <summary>Compares modeled blocks under their respective tags, implicit for a single model.</summary>
    /// <typeparam name="TLayout">The generated layout models.</typeparam>
    /// <param name="left">The first collection record.</param>
    /// <param name="right">The second collection record.</param>
    /// <returns>Whether both records have known layouts, equal counts and matching fields.</returns>
    public static bool Tagged<TLayout>(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        where TLayout : struct, ILuminStorageLayout
    {
        var cursor = new Cursor(left, right);
        int count = cursor.Count();
        return cursor.Tagged<TLayout>(count) && cursor.Complete;
    }

    /// <summary>Advances two bounded records independently, using only generated field and framing information.</summary>
    public ref partial struct Cursor
    {
        private ReadOnlySpan<byte> _left;
        private ReadOnlySpan<byte> _right;
        // Both inputs must agree on identities and registrations, so one operation-local history suffices.
        private List<int>? _references;
        private LuminPackVersionRegistry _schemas;

        /// <summary>Starts a read-only comparison of complete binary records.</summary>
        /// <param name="left">The first record.</param>
        /// <param name="right">The second record.</param>
        public Cursor(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            _references = null;
            _schemas = default;
            _left = left;
            _right = right;
        }

        /// <summary>Whether the comparison consumed exactly both records.</summary>
        public bool Complete => _left.IsEmpty && _right.IsEmpty;

        /// <summary>Compares a contiguous field or packed block and consumes its exact width.</summary>
        /// <param name="width">Bytes per value.</param>
        /// <param name="count">Number of values.</param>
        /// <returns>Whether the complete bytes match.</returns>
        public bool Packed(int width, int count = 1)
        {
            long length = (long)width * count;
            if (width < 0 || count < 0 || length > _left.Length || length > _right.Length ||
                !_left.Slice(0, (int)length).SequenceEqual(_right.Slice(0, (int)length)))
                return false;
            Advance((int)length);
            return true;
        }

        /// <summary>Consumes local native storage without comparing padding.</summary>
        /// <typeparam name="T">The native element type.</typeparam>
        /// <typeparam name="TLayout">Its field description.</typeparam>
        /// <param name="count">Number of elements.</param>
        /// <returns>Whether the fields match.</returns>
        public bool Native<T, TLayout>(int count) where TLayout : struct, ILuminPortableLayout =>
            count >= 0 && Local<T, TLayout>.Layout.ConsumeFields(ref _left, ref _right, count);

        /// <summary>Consumes a contiguous block under the layout recorded on each side.</summary>
        /// <typeparam name="TLayout">The generated layout models.</typeparam>
        /// <param name="count">Number of elements.</param>
        /// <returns>Whether both tags and the corresponding fields match the contract.</returns>
        public bool Tagged<TLayout>(int count) where TLayout : struct, ILuminStorageLayout
        {
            if (count <= 0)
                return count == 0;
            int models = default(TLayout).ModelCount;
            int pair = 0;
            if (models != 1)
            {
                if (_left.IsEmpty || _right.IsEmpty || _left[0] == 0 || _left[0] > models || _right[0] == 0 || _right[0] > models)
                    return false;
                pair = (_left[0] - 1) * models + _right[0] - 1;
                Advance(1);
            }
            return TaggedLayouts<TLayout>.Pairs[pair].ConsumeFields(ref _left, ref _right, count);
        }

        /// <summary>Checks a positional member count or nullable marker.</summary>
        /// <param name="expected">Marker for a present value.</param>
        /// <returns>One for present, zero for a null pair, or minus one for invalid or unequal markers.</returns>
        public int Header(int expected)
        {
            if (_left.IsEmpty || _right.IsEmpty || _left[0] != _right[0])
                return -1;
            int marker = _left[0];
            Advance(1);
            return marker == LuminPackCode.NullObject ? 0 : marker == expected ? 1 : -1;
        }

        /// <summary>Checks count framing and, for rectangular arrays, every dimension and their product.</summary>
        /// <param name="rank">One for ordinary collections, otherwise the array rank.</param>
        /// <returns>The common count, zero for matching nulls, or minus one on failure.</returns>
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
        /// <returns>The matching count, or minus one for unequal or invalid framing.</returns>
        public int QueueCount()
        {
            int count = Count();
            if (count <= 0)
                return count;
            return ReadInt() >= 0 && ReadInt() >= 0 && ReadInt() == count ? count : -1;
        }

        /// <summary>Compares encoded string bytes, including framing, without constructing a string.</summary>
        /// <param name="encoding">The declared encoding.</param>
        /// <param name="recording">The declared length or terminator format.</param>
        /// <returns>Whether the frame is complete and matches byte for byte.</returns>
        public bool Text(LuminPackStringEncoding encoding, LuminPackStringRecording recording)
        {
            bool utf8 = encoding == LuminPackStringEncoding.UTF8;
            if (recording == LuminPackStringRecording.Token)
            {
                if (utf8)
                {
                    int end = _left.IndexOf((byte)0);
                    return end >= 0 && Packed(end + 1);
                }
                for (int i = 0; i <= _left.Length - 2; i += 2)
                    if ((_left[i] | _left[i + 1]) == 0)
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

        /// <summary>Consumes an equal pair of little-endian integers.</summary>
        /// <returns>The value, or an invalid negative length for missing or different bytes.</returns>
        private int ReadInt()
        {
            if (_left.Length < 4 || _right.Length < 4)
                return -2;
            int value = BinaryPrimitives.ReadInt32LittleEndian(_left);
            if (value != BinaryPrimitives.ReadInt32LittleEndian(_right))
                return -2;
            Advance(4);
            return value;
        }

        /// <summary>Reads equal canonical base-128 lengths with the string codec's null bias.</summary>
        /// <returns>The unbiased header or an invalid negative length.</returns>
        private int ReadVariableHeader() => ReadVariableLength(1);

        /// <summary>Consumes matching canonical base-128 string lengths or schema ordinals.</summary>
        /// <param name="bias">One for string headers and zero for schema ordinals.</param>
        /// <returns>The decoded value, or minus two on failure.</returns>
        private int ReadVariableLength(uint bias)
        {
            uint value = 0;
            for (int i = 0; i < 5 && i < _left.Length && i < _right.Length; i++)
            {
                byte part = _left[i];
                if (part != _right[i] || i == 4 && part > 8)
                    return -2;
                value |= (uint)(part & 127) << (7 * i);
                if (part < 128)
                {
                    if (i != 0 && part == 0 || value > int.MaxValue + bias)
                        return -2;
                    Advance(i + 1);
                    return unchecked((int)(value - bias));
                }
            }
            return -2;
        }

        /// <summary>Advances equal validated frame lengths.</summary>
        /// <param name="length">The checked byte count.</param>
        private void Advance(int length)
        {
            _left = _left.Slice(length);
            _right = _right.Slice(length);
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
            CheckOffsets(offsets, width);
            Layout = new LuminLayout(offsets, width, offsets, width, allowVectors: false);
        }
    }

    /// <summary>Caches ordered pairs of generated models independently of the machine doing the comparison.</summary>
    private static class TaggedLayouts<TLayout> where TLayout : struct, ILuminStorageLayout
    {
        internal static readonly LuminLayout[] Pairs;

        /// <summary>Groups adjacent field bytes that are contiguous on both sides of a comparison.</summary>
        static TaggedLayouts()
        {
            var layout = default(TLayout);
            int models = layout.ModelCount;
            if (models < 1 || models > 250)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage model count.");
            var offsets = new int[models][];
            var widths = new int[models];
            for (int i = 0; i < models; i++)
            {
                widths[i] = layout.ModelSize(i + 1);
                offsets[i] = new int[layout.WireSize];
                layout.DescribeModel(i + 1, offsets[i]);
                CheckOffsets(offsets[i], widths[i]);
            }
            Pairs = new LuminLayout[models * models];
            for (int i = 0; i < models; i++)
                for (int j = 0; j < models; j++)
                    Pairs[i * models + j] = new LuminLayout(offsets[i], widths[i], offsets[j], widths[j], allowVectors: false);
        }
    }

    /// <summary>Rejects a generated description that reaches outside an element.</summary>
    /// <param name="offsets">The field bytes in declaration order.</param>
    /// <param name="width">The complete storage stride.</param>
    private static void CheckOffsets(int[] offsets, int width)
    {
        foreach (int offset in offsets)
            if (offset < 0 || offset >= width)
                LuminPackExceptionHelper.ThrowInvalidDataException("Invalid storage field offset.");
    }
}
