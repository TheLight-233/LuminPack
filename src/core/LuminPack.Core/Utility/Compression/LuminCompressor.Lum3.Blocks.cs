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
                        ref byte words = ref At(ref MemoryMarshal.GetReference(tmp), size - count);
                        ref byte workspace = ref MemoryMarshal.GetReference(planes);
                        if (turbo)
                        {
                            // The two distance planes are always raw. Reserve both headers
                            // and write the unzipped bytes straight into their final positions.
                            int second = commands + 4;
                            if (output.Length < 2 * second)
                                return 0;
                            ref byte frame = ref MemoryMarshal.GetReference(output);
                            W32(ref frame, 0, 0);
                            W32(ref frame, second, 0);
                            Split(ref words, ref At(ref frame, 4), ref At(ref frame, second + 4),
                                ref workspace, ref At(ref workspace, commands), commands);
                            output = output.Slice(2 * second);
                            if (!WriteLengths(planes, commands, ref output)
                                || !WriteLengths(planes.Slice(commands), commands, ref output))
                                return 0;
                        }
                        else
                        {
                            Split(ref words, ref workspace, ref At(ref workspace, commands),
                                ref At(ref workspace, 2 * commands), ref At(ref workspace, 3 * commands), commands);
                            for (int j = 0; j < 4; j++)
                                if (!WriteStream(planes.Slice(j * commands), commands, ref output, j < 2 ? offsetSaving : 0))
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
        /// <returns>True on success.</returns>
        private static bool WriteLengths(ReadOnlySpan<byte> s, int n, ref Span<byte> output)
        {
            if (output.Length < 4 + n)
                return false;
            int size = Lengths.Pack(s, n, output[4..]);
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
                        ReadPlane(ref input, planes.Slice(0, mid), copyRaw: true);
                        ReadPlane(ref input, planes.Slice(mid, data - mid), copyRaw: true);
                        Invert(planes, data, target);
                    }
                    else
                        ReadPlane(ref input, target, copyRaw: true);
                    if (count != 0)
                    {
                        int commands = count / 4;
                        // Raw planes remain in the input. Each coded plane has a disjoint
                        // scratch range until Join has consumed all four command bytes.
                        var low = ReadPlane(ref input, planes.Slice(0, commands));
                        var high = ReadPlane(ref input, planes.Slice(commands, commands));
                        var literals = ReadPlane(ref input, planes.Slice(2 * commands, commands), lengths: true);
                        var matches = ReadPlane(ref input, planes.Slice(3 * commands, commands), lengths: true);
                        Join(ref At(ref MemoryMarshal.GetReference(tmp), data),
                            ref MemoryMarshal.GetReference(low), ref MemoryMarshal.GetReference(high),
                            ref MemoryMarshal.GetReference(literals), ref MemoryMarshal.GetReference(matches), commands);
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

        /// <summary>Checks the plane size and returns raw bytes directly from the frame when possible.</summary>
        /// <param name="input">The unread portion of the frame.</param>
        /// <param name="output">The destination with the exact expected decoded length.</param>
        /// <param name="lengths">Whether this plane accepts packed lengths.</param>
        /// <param name="copyRaw">True when the caller needs a contiguous range in output even for raw planes.</param>
        /// <returns>The plane in the input frame or in the supplied destination.</returns>
        private static ReadOnlySpan<byte> ReadPlane(ref ReadOnlySpan<byte> input, Span<byte> output,
            bool lengths = false, bool copyRaw = false)
        {
            int n = output.Length;
            if (input.Length < 4)
                ThrowInvalidData();
            int size = BinaryPrimitives.ReadInt32LittleEndian(input);
            input = input[4..];
            if (size == 0)
            {
                if (n > input.Length)
                    ThrowInvalidData();
                var raw = input[..n];
                input = input[n..];
                if (!copyRaw)
                    return raw;
                raw.CopyTo(output);
                return output;
            }
            if (size < 0)
            {
                if (!lengths || size < -input.Length || !Lengths.Unpack(input[..-size], output, n))
                    ThrowInvalidData();
                input = input[-size..];
                return output;
            }
            if (size >= n || size > input.Length || n < 1024)
                ThrowInvalidData();
            Huffman.Unpack(input[..size], output);
            input = input[size..];
            return output;
        }
    }
}
