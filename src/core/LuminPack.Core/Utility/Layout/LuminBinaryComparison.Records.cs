using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Internal;
using LuminPack.Option;

namespace LuminPack.Utility;

public static partial class LuminBinaryComparison
{
    public ref partial struct Cursor
    {
        /// <summary>Consumes a pair of identical Next Union name hashes.</summary>
        /// <returns>Zero for null, a positive case hash or minus one on a missing or different tag.</returns>
        public long Union()
        {
            if (_left.Length < sizeof(uint))
                return -1;
            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(_left);
            return Packed(sizeof(uint)) ? (long)tag : -1;
        }

        /// <summary>Consumes a matching narrow or wide case index from a C# union declaration.</summary>
        /// <returns>The zero-based index, minus two for null or minus one for invalid framing.</returns>
        public int CompilerUnion()
        {
            if (_left.IsEmpty)
                return -1;
            byte marker = _left[0];
            if (!Packed(1))
                return -1;
            if (marker < LuminPackCode.WideTag)
                return marker;
            if (marker == LuminPackCode.NullObject)
                return -2;
            if (marker != LuminPackCode.WideTag || _left.Length < sizeof(ushort))
                return -1;
            int index = BinaryPrimitives.ReadUInt16LittleEndian(_left);
            return index >= LuminPackCode.WideTag && Packed(sizeof(ushort)) ? index : -1;
        }

        /// <summary>Registers a first occurrence before its members and checks typed back references.</summary>
        /// <param name="type">The generated identity of this tracked declaration within the comparison.</param>
        /// <returns>The member count plus one, zero for matching nulls or references, or minus one on failure.</returns>
        public int Reference(int type)
        {
            if (_left.IsEmpty)
                return -1;
            int marker = _left[0];
            if (!Packed(1))
                return -1;
            if (marker == LuminPackCode.NullObject)
                return 0;
            int id = ReadReferenceId();
            if (marker == LuminPackCode.ReferenceId)
                return id >= 0 && _references != null && id < _references.Count && _references[id] == type ? 0 : -1;
            if (marker > LuminPackVersionRecord.MaximumFields || id != (_references?.Count ?? 0))
                return -1;
            (_references ??= new List<int>()).Add(type);
            return marker + 1;
        }

        /// <summary>Reads the writer's tagged unsigned integer, which differs from a schema ordinal.</summary>
        /// <returns>The common reference id or minus one on invalid input.</returns>
        private int ReadReferenceId()
        {
            if (_left.IsEmpty)
                return -1;
            byte tag = _left[0];
            if (!Packed(1))
                return -1;
            if (tag <= VarIntCodes.MaxSingleValue)
                return tag;
            if (tag == unchecked((byte)VarIntCodes.UInt16) && _left.Length >= sizeof(ushort))
            {
                int value = BinaryPrimitives.ReadUInt16LittleEndian(_left);
                return value > VarIntCodes.MaxSingleValue && Packed(sizeof(ushort)) ? value : -1;
            }
            if (tag == unchecked((byte)VarIntCodes.UInt32))
            {
                int value = ReadInt();
                return value > ushort.MaxValue ? value : -1;
            }
            return -1;
        }

        /// <summary>Matches a full descriptor table or a short reference in the current field scope.</summary>
        /// <param name="profile">The expected binary string profile.</param>
        /// <param name="table">The receiving contract and its checked name lookup.</param>
        /// <param name="map">The validated wire-to-member mapping, or null for the exact descriptor table.</param>
        /// <returns>One for a matching table, zero for null or minus one for invalid or incompatible framing.</returns>
        public int Version(int profile, VersionTable table, out LuminPackDescriptorMap? map)
        {
            map = null;
            int present = Header(LuminPackVersionRecord.Marker);
            if (present != 1)
                return present;
            if (_left.IsEmpty)
                return -1;
            int form = _left[0];
            if (!Packed(1))
                return -1;
            try
            {
                if (form == (LuminPackVersionRecord.Short | profile))
                {
                    int ordinal = ReadVariableLength(0);
                    if (ordinal < 0 || ordinal >= _schemas.Count)
                        return -1;
                    var previous = _schemas.Get((uint)ordinal);
                    if (ReferenceEquals(previous.Owner, table.Cache))
                        map = previous.Map;
                    else if (!table.Matches(previous.Schema, previous.Descriptors))
                        map = table.Cache.ResolveOwned(previous.Schema, previous.Descriptors).Map;
                    return 1;
                }
                if (form != (LuminPackVersionRecord.Full | profile) || _left.IsEmpty)
                    return -1;
                int count = _left[0];
                if (count > LuminPackVersionRecord.MaximumFields || !Packed(1))
                    return -1;
                int size = count * sizeof(ulong);
                if (_left.Length < sizeof(ulong) + size)
                    return -1;
                ulong schema = BinaryPrimitives.ReadUInt64LittleEndian(_left);
                var incoming = _left.Slice(sizeof(ulong), size);
                if (!Packed(sizeof(ulong) + size))
                    return -1;
                byte[] descriptors;
                if (table.Matches(schema, incoming))
                    descriptors = table.Descriptors;
                else
                {
                    var resolved = table.Cache.Resolve(schema, incoming);
                    map = resolved.Map;
                    descriptors = resolved.Descriptors;
                }
                var entry = new LuminPackVersionRegistration(schema, table.Cache, descriptors, map);
                _schemas.Add(in entry, indexBySchema: false);
                return 1;
            }
            catch (FormatException)
            {
                return -1;
            }
        }

        /// <summary>Restricts both inputs to their respective length-prefixed version fields.</summary>
        /// <param name="scope">The remaining record and schema registration boundary.</param>
        /// <returns>Whether both fields fit in their containing records.</returns>
        public bool EnterField(out FieldScope scope)
        {
            scope = default;
            if (_left.Length < sizeof(int) || _right.Length < sizeof(int))
                return false;
            int a = BinaryPrimitives.ReadInt32LittleEndian(_left);
            int b = BinaryPrimitives.ReadInt32LittleEndian(_right);
            Advance(sizeof(int));
            if ((uint)a > (uint)_left.Length || (uint)b > (uint)_right.Length)
                return false;
            scope = new FieldScope(_left.Slice(a), _right.Slice(b), _schemas.Count);
            _left = _left.Slice(0, a);
            _right = _right.Slice(0, b);
            return true;
        }

        /// <summary>Resumes a containing record and removes schemas local to the completed field.</summary>
        /// <param name="scope">The field's saved boundary.</param>
        /// <returns>Whether both payloads were consumed exactly.</returns>
        public bool ExitField(FieldScope scope)
        {
            if (!Complete)
                return false;
            _left = scope.Left;
            _right = scope.Right;
            if (_schemas.Count > scope.Schemas)
                _schemas.Truncate(scope.Schemas);
            return true;
        }

        /// <summary>Compares a compressed scalar collection after checking its declared storage size.</summary>
        /// <param name="width">The scalar width.</param>
        /// <returns>Whether the frames decode to equal data.</returns>
        public bool Compressed(int width) => Compressed(width, null);

        /// <summary>Compares compressed native storage using the same field runs as an uncompressed block.</summary>
        /// <typeparam name="T">The declared element type.</typeparam>
        /// <typeparam name="TLayout">The generated local field layout.</typeparam>
        /// <returns>Whether the decoded fields match.</returns>
        public bool Compressed<T, TLayout>() where TLayout : struct, ILuminPortableLayout =>
            Compressed(Unsafe.SizeOf<T>(), Local<T, TLayout>.Layout);

        /// <summary>Decodes independently sized frames into temporary storage owned by this call.</summary>
        /// <param name="width">Storage bytes per element.</param>
        /// <param name="layout">The field runs for padded storage, or null for a scalar.</param>
        /// <returns>Whether the complete frames match under that layout.</returns>
        private bool Compressed(int width, LuminLayout? layout)
        {
            int count = Count();
            if (count <= 0)
                return count == 0;
            long length = (long)width * count;
            if (length <= 0 || length > int.MaxValue || !EnterField(out var scope))
                return false;
            int bytes = (int)length;
            byte[]? left = null, right = null;
            try
            {
                if (LuminCompressor.GetAutomaticDecompressedSize(_left) != bytes ||
                    LuminCompressor.GetAutomaticDecompressedSize(_right) != bytes)
                    return false;
                left = ArrayPool<byte>.Shared.Rent(bytes);
                right = ArrayPool<byte>.Shared.Rent(bytes);
                var a = left.AsSpan(0, bytes);
                var b = right.AsSpan(0, bytes);
                if (LuminCompressor.Decompress(_left, a) != bytes || LuminCompressor.Decompress(_right, b) != bytes)
                    return false;
                _left = scope.Left;
                _right = scope.Right;
                return layout == null ? a.SequenceEqual(b) : layout.FieldsEqual(a, b, count);
            }
            catch (InvalidDataException)
            {
                return false;
            }
            finally
            {
                if (left != null)
                    ArrayPool<byte>.Shared.Return(left);
                if (right != null)
                    ArrayPool<byte>.Shared.Return(right);
            }
        }
    }

    /// <summary>Owns comparison-only binary descriptors without retaining a generated object reader or writer.</summary>
    public sealed class VersionTable
    {
        internal readonly LuminPackVersionMapCache Cache;
        internal readonly byte[] Descriptors;
        private readonly ulong _schema;
        private readonly uint[] _aliases;

        /// <summary>Creates the receiving table once for a closed comparison.</summary>
        /// <param name="descriptors">Descriptor words in wire order.</param>
        /// <param name="aliases">Additional name keys as pairs of slot and key.</param>
        public VersionTable(ulong[] descriptors, params uint[] aliases)
        {
            Descriptors = new byte[checked(descriptors.Length * sizeof(ulong))];
            for (int i = 0; i < descriptors.Length; i++)
                BinaryPrimitives.WriteUInt64LittleEndian(Descriptors.AsSpan(i * sizeof(ulong)), descriptors[i]);
            _schema = LuminPackVersionRecord.ComputeSchema(Descriptors);
            _aliases = aliases;
            Cache = new LuminPackVersionMapCache(Slot);
        }

        /// <summary>Confirms the complete table even on a matching hash.</summary>
        /// <param name="schema">The incoming schema identity.</param>
        /// <param name="incoming">The complete incoming table.</param>
        /// <returns>Whether the positional member order applies.</returns>
        internal bool Matches(ulong schema, ReadOnlySpan<byte> incoming) =>
            schema == _schema && incoming.SequenceEqual(Descriptors);

        /// <summary>Resolves a name on a cache miss, leaving width, type and duplicate checks to the version reader's map cache.</summary>
        /// <param name="key">The incoming name hash.</param>
        /// <param name="expected">The expected complete descriptor under that name.</param>
        /// <returns>The local slot or minus one when no field contract is available.</returns>
        private int Slot(uint key, out ulong expected)
        {
            for (int i = 0; i < Descriptors.Length; i += sizeof(ulong))
            {
                expected = BinaryPrimitives.ReadUInt64LittleEndian(Descriptors.AsSpan(i));
                if (unchecked((uint)expected) == key)
                    return i / sizeof(ulong);
            }
            for (int i = 0; i + 1 < _aliases.Length; i += 2)
            {
                if (_aliases[i + 1] != key)
                    continue;
                int slot = (int)_aliases[i];
                expected = (BinaryPrimitives.ReadUInt64LittleEndian(Descriptors.AsSpan(slot * sizeof(ulong))) &
                    0xffffffff00000000UL) | key;
                return slot;
            }
            expected = 0;
            return -1;
        }
    }

    /// <summary>Holds the two record tails and the schema visibility boundary of a versioned field.</summary>
    public readonly ref struct FieldScope
    {
        internal readonly ReadOnlySpan<byte> Left;
        internal readonly ReadOnlySpan<byte> Right;
        internal readonly int Schemas;

        /// <summary>Saves the tails after the field and the number of visible schemas.</summary>
        /// <param name="left">The first tail.</param>
        /// <param name="right">The second tail.</param>
        /// <param name="schemas">The enclosing schema count.</param>
        internal FieldScope(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, int schemas)
        {
            Left = left;
            Right = right;
            Schemas = schemas;
        }
    }
}
