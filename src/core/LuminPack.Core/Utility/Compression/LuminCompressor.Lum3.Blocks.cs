using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Utility;

public static partial class LuminCompressor
{
    private static partial class Lum3
    {

        private const int BlockSize = 1 << 20;

        /// <summary>Splits a large input into independently coded blocks with a shared bounded workspace.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="source">The input to process.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
        private static int EncodeBlocks<T>(ReadOnlySpan<byte> source, Span<byte> output) where T : struct
        {
            bool compact = typeof(T) == typeof(CompactProfile);
            bool turbo = typeof(T) == typeof(TurboProfile);
            int n = source.Length;
            // The minimum saving is in 1/256 increments and includes the codebook.
            int minimumSaving = compact ? 0 : turbo ? 84 : 80;
            int offsetSaving = compact ? 0 : 110;
            byte[] scratch = ArrayPool<byte>.Shared.Rent(Math.Min(n, BlockSize) * 2);
            try
            {
                Span<byte> tmp = scratch;

                for (int offset = 0; offset < n;)
                {
                    int size = Math.Min(n - offset, BlockSize);
                    var block = source.Slice(offset, size);
                    int packed = size >= 32 ? Encode<T>(block, tmp.Slice(0, size)) : 0;
                    if (output.Length < 8)
                        return 0;
                    int count = packed == 0 ? 0 : BinaryPrimitives.ReadInt32LittleEndian(tmp.Slice(packed - 4));
                    int data = packed == 0 ? size : packed - 4;
                    ReadOnlySpan<byte> stream = packed == 0 ? block : tmp.Slice(0, data);
                    var planes = tmp.Slice(size, size);
                    bool delta = Wins(stream, data);
                    BinaryPrimitives.WriteUInt32LittleEndian(output, (uint)data | (delta ? 0x80000000u : 0));
                    BinaryPrimitives.WriteUInt32LittleEndian(output[4..], (uint)count);
                    output = output[8..];
                    if (delta)
                    {
                        Filter(stream, data, planes);
                        int mid = (data + 1) >> 1;
                        if (!WriteStream(planes, mid, ref output, minimumSaving)
                            || !WriteStream(planes.Slice(mid), data - mid, ref output, minimumSaving))
                            return 0;
                    }
                    else if (!WriteStream(stream, data, ref output, minimumSaving))
                        return 0;
                    if (count > 0)
                    {
                        int commands = count / 4;
                        Split(ref At(ref MemoryMarshal.GetReference(tmp), size - count), ref MemoryMarshal.GetReference(planes), commands);
                        for (int j = 0; j < 4; j++)
                        {
                            var plane = planes.Slice(j * commands, commands);
                            bool ok = turbo ? WriteQuickStream(plane, commands, ref output, j >= 2) :
                                WriteStream(plane, commands, ref output, j < 2 ? offsetSaving : 0);
                            if (!ok)
                                return 0;
                        }
                    }
                    offset += size;
                }
                return output.IsEmpty ? 0 : n - output.Length;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(scratch);
            }
        }

        /// <summary>Uses negative byte counts for packed lengths. The two distance planes stay raw.</summary>
        /// <param name="s">The beginning of the input range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="lengths">Whether the stream can use the packed length representation.</param>
        /// <returns>True on success.</returns>
        private static bool WriteQuickStream(ReadOnlySpan<byte> s, int n, ref Span<byte> output, bool lengths)
        {
            if (output.Length < 4 + n)
                return false;
            int size = lengths ? Lengths.Pack(s, n, output[4..]) : 0;
            BinaryPrimitives.WriteInt32LittleEndian(output, -size);
            if (size == 0)
            {
                size = n;
                s.Slice(0, n).CopyTo(output[4..]);
            }
            output = output[(4 + size)..];
            return true;
        }

        /// <summary>Reserves a raw fallback for this plane and records zero for unencoded bytes.</summary>
        /// <param name="s">The beginning of the input range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="minimumSaving">The minimum saving in units of 1/256.</param>
        /// <returns>True on success.</returns>
        private static bool WriteStream(ReadOnlySpan<byte> s, int n, ref Span<byte> output, int minimumSaving)
        {
            if (output.Length < 4 + n)
                return false;
            var input = s.Slice(0, n);
            int size = Huffman.Pack(input, output[4..], minimumSaving);
            BinaryPrimitives.WriteInt32LittleEndian(output, size);
            if (size == 0)
            {
                size = n;
                input.CopyTo(output[4..]);
            }
            output = output[(4 + size)..];
            return true;
        }

        /// <summary>Validates plane sizes against each block before restoring a block.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="inspect">True to validate the structure without expanding matches into output.</param>
        private static void DecodeBlocks(ReadOnlySpan<byte> input, Span<byte> output, int n, bool inspect)
        {
            if (n < 16384 || input.Length < 12)
                ThrowInvalidData();

            byte[] scratch = ArrayPool<byte>.Shared.Rent(Math.Min(n, BlockSize) * 2);
            try
            {
                Span<byte> tmp = scratch;
                for (int offset = 0; offset < n;)
                {
                    int size = Math.Min(BlockSize, n - offset);
                    if (input.Length < 8)
                        ThrowInvalidData();
                    int flags = BinaryPrimitives.ReadInt32LittleEndian(input);
                    bool delta = flags < 0;
                    int data = flags & int.MaxValue;
                    int count = BinaryPrimitives.ReadInt32LittleEndian(input[4..]);
                    input = input[8..];
                    if (data > size || (uint)count > (uint)size)
                        ThrowInvalidData();
                    if (count == 0 ? data != size : size < 32 || data < 5 || data + count + 4 >= size || count % 4 != 0)
                        ThrowInvalidData();
                    var planes = tmp.Slice(size, size);
                    Span<byte> target = count == 0 && !inspect ? output.Slice(offset, size) : tmp.Slice(0, data);
                    if (delta)
                    {
                        if (data < 16384)
                            ThrowInvalidData();
                        int mid = (data + 1) >> 1;
                        ReadStream(ref input, planes, mid);
                        ReadStream(ref input, planes.Slice(mid), data - mid);
                        Invert(planes, data, target);
                    }
                    else
                        ReadStream(ref input, target, data);
                    if (count != 0)
                    {
                        int commands = count / 4;
                        for (int j = 0; j < 4; j++)
                            ReadStream(ref input, planes.Slice(j * commands), commands, j >= 2);
                        Join(ref At(ref MemoryMarshal.GetReference(tmp), data), ref MemoryMarshal.GetReference(planes), commands);
                        Decode<WideProfile>(tmp.Slice(0, data + count), inspect ? default : output.Slice(offset, size), size, inspect, count);
                    }
                    offset += size;
                }
                if (!input.IsEmpty)
                    ThrowInvalidData();

            }
            finally
            {
                ArrayPool<byte>.Shared.Return(scratch);
            }
        }

        /// <summary>Checks both compressed and decoded byte counts before consuming a single plane.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="target">The destination range.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="lengths">Whether the stream can use the packed length representation.</param>
        private static void ReadStream(ref ReadOnlySpan<byte> input, Span<byte> target, int n, bool lengths = false)
        {
            if (input.Length < 4)
                ThrowInvalidData();
            int size = BinaryPrimitives.ReadInt32LittleEndian(input);
            input = input[4..];
            var output = target.Slice(0, n);
            if (size == 0)
            {
                if (n > input.Length)
                    ThrowInvalidData();
                input[..n].CopyTo(output);
                input = input[n..];
                return;
            }
            if (size < 0)
            {
                if (!lengths || size < -input.Length || !Lengths.Unpack(input[..-size], target, n))
                    ThrowInvalidData();
                input = input[-size..];
                return;
            }
            if (size >= n || size > input.Length || n < 1024)
                ThrowInvalidData();
            Huffman.Unpack(input[..size], output);
            input = input[size..];
        }
    }
}
