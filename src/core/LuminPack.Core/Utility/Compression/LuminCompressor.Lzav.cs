// Managed port of the LZAV 7.2 default encoder and format-4 decoder.
// Copyright (c) 2023-2026 Aleksey Vaneev. MIT license, see docs/lzav-LICENSE.txt.
// https://github.com/avaneev/lzav/blob/5a60cfd78e6f6dd8347a905d520b8d03ff5ea2f4/lzav.h
// Pinned cursors stay within caller spans. Large hash tables are rented, and invalid blocks throw.

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;

namespace LuminPack.Utility;

public static partial class LuminCompressor
{
    /// <summary>Encodes and decodes standalone LZAV format-4 blocks with a five- or six-byte minimum match.</summary>
    /// <remarks>These blocks carry no original size. Keep the exact size separately. LUM2 APIs and compressed members use their own framing.</remarks>
    public static class Lzav
    {
        private const int FinalLiterals = 25;
        private const int SixByteThreshold = 1 << 18;
        private const int MaxSlots = 1 << 17;
        private const int Window = 1 << 22;

        // Indexed by the three type bits of a reference header. The upper
        // bits of its last offset byte belong to the following reference.
        private static ReadOnlySpan<byte> CarryBits => [0, 0, 2, 3, 0, 3, 5, 6];

        // The decoder indexes the same offset fields in the inverse direction.
#if NETSTANDARD2_1
        // This target lacks RuntimeHelpers.CreateSpan for multi-byte constants.
        private static readonly int[] Thresholds = [0, 512 >> 3, 32768 >> 3, Window >> 3];
        private static readonly uint[] OffsetMasks = [0, 0x1FF00, 0x7FFF00, 0x3FFFFF00, 0, 0x03F00, 0x0FFF00, 0x07FFFF00];
#else
        private static ReadOnlySpan<int> Thresholds => [0, 512 >> 3, 32768 >> 3, Window >> 3];
        private static ReadOnlySpan<uint> OffsetMasks => [0, 0x1FF00, 0x7FFF00, 0x3FFFFF00, 0, 0x03F00, 0x0FFF00, 0x07FFFF00];
        private static ReadOnlySpan<byte> RleFirst => [0, 1, 2, 1, 0, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4];
        private static ReadOnlySpan<byte> RleNext => [0, 1, 2, 2, 4, 3, 2, 1, 8, 8, 8, 8, 8, 8, 8, 8];
#endif

        /// <summary>Gets the destination capacity required by the default LZAV encoder.</summary>
        /// <param name="sourceLength">The number of uncompressed bytes.</param>
        /// <returns>The upstream buffer bound, including 32 bytes for empty input.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The input or its bound cannot fit in a span.</exception>
        public static int GetMaxCompressedSize(int sourceLength)
        {
            // LZAV's two bounds charge for literal headers and credit the
            // minimum saving of a reference. Widen before rounding up.
            long n = sourceLength;
            long bound;
            if (n < SixByteThreshold)
            {
                long pairs = n / 21;
                bound = n + (n - pairs * 5 + 15) / 16 * 2 - pairs + 32;
            }
            else
            {
                long pairs = n / 277;
                bound = n + (n - pairs * 6 + 270) / 271 * 3 - pairs + 32;
            }
            if (n < 0 || bound > int.MaxValue)
                LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(sourceLength), "Invalid LZAV source size.");
            return (int)bound;
        }

        /// <summary>Compresses one raw block using the LZAV 7.2 default match policy.</summary>
        /// <param name="source">The input block. Empty input produces an empty block.</param>
        /// <param name="destination">Disjoint storage of at least <see cref="GetMaxCompressedSize"/> bytes.</param>
        /// <returns>The exact encoded length.</returns>
        /// <exception cref="ArgumentException">The destination is too small or overlaps the source.</exception>
        public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            if (source.IsEmpty)
                return 0;
            if (destination.Length < GetMaxCompressedSize(source.Length) || source.Overlaps(destination))
                LuminPackExceptionHelper.ThrowArgumentException("LZAV requires a disjoint destination of the advertised capacity.");

            ref byte input = ref MemoryMarshal.GetReference(source);
            ref byte output = ref MemoryMarshal.GetReference(destination);
            int minimum = source.Length < SixByteThreshold ? 5 : 6;
            output = (byte)(0x40 | minimum);
            if (source.Length < 32)
            {
                int end = WriteFinal(ref output, 1, ref input, source.Length);
                int padding = FinalLiterals - source.Length;
                if (padding <= 0)
                    return end;
                destination.Slice(end, padding).Clear();
                return end + padding;
            }

            int slots = 256;
            while (slots < MaxSlots && slots * 2 < source.Length)
                slots <<= 1;
            // lzav_compress uses at most 8 KiB on the stack and caps its table at 1 MiB.
            ulong[]? table = null;
            Span<ulong> active = slots <= 1024
                ? stackalloc ulong[slots]
                : (table = ArrayPool<ulong>.Shared.Rent(slots)).AsSpan(0, slots);
            try
            {
                // Each aligned bucket stores a four-byte prefix below its
                // position. Position one leaves room for a backward match.
                active.Fill((1UL << 32) | (uint)ReadKey(ref input, 1));
                return Encode(ref input, source.Length, ref output, ref MemoryMarshal.GetReference(active), slots - 1, minimum);
            }
            finally
            {
                if (table != null)
                    ArrayPool<ulong>.Shared.Return(table);
            }
        }

        /// <summary>Reads a guarded probe in little-endian byte order.</summary>
        /// <param name="input">The input base.</param>
        /// <param name="position">A probe with at least eight available bytes.</param>
        /// <returns>The next eight bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong ReadKey(ref byte input, int position)
        {
            ulong key = ReadU64(ref Unsafe.Add(ref input, position));
            return BitConverter.IsLittleEndian ? key : BinaryPrimitives.ReverseEndianness(key);
        }

        /// <summary>Maps the five- or six-byte prefix to an eight-byte bucket.</summary>
        /// <param name="prefix">The first four bytes.</param>
        /// <param name="suffix">One or two additional bytes.</param>
        /// <param name="mask">The active bucket count minus one.</param>
        /// <returns>The index after removing the upstream byte offset's three alignment bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash(uint prefix, uint suffix, int mask)
            => (int)(unchecked((0x243F6A88u ^ prefix) * (0x85A308D3u ^ suffix)) >> 15) & mask;

        /// <summary>Stores a skipped match position in the same table as regular probes.</summary>
        /// <param name="table">The first bucket.</param>
        /// <param name="mask">The active bucket mask.</param>
        /// <param name="suffixMask">The mask for the fifth and optional sixth byte.</param>
        /// <param name="word">At least six input bytes starting at the position.</param>
        /// <param name="position">The input position to publish.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Insert(ref ulong table, int mask, uint suffixMask, ulong word, int position)
        {
            int slot = Hash((uint)word, (uint)(word >> 32) & suffixMask, mask);
            Unsafe.Add(ref table, slot) = ((ulong)(uint)position << 32) | (uint)word;
        }

        /// <summary>Scans LZAV buckets, extends matches in both directions and emits format-4 blocks.</summary>
        /// <param name="input">The input block.</param>
        /// <param name="size">At least 32 input bytes.</param>
        /// <param name="output">The reserved output including its prefix.</param>
        /// <param name="table">The fully initialized active buckets.</param>
        /// <param name="mask">The active bucket count minus one.</param>
        /// <param name="minimum">The minimum reference length.</param>
        /// <returns>The number of bytes written, including the prefix.</returns>
        private static unsafe int Encode(ref byte input, int size, ref byte output, ref ulong table, int mask, int minimum)
        {
            fixed (byte* src = &input)
            {
                uint suffixMask = minimum == 5 ? 255u : 65535u;
                int limit = size - FinalLiterals;
                // ip scans the block, ipa anchors the pending literals and ipet
                // stops probes before the minimum match and final 25 literals.
                byte* ip = src + 2;
                byte* ipet = src + limit - minimum + 1;
                byte* ipa = src;
                int written = 1;
                int carryAt = 0, carry = 0;
                ulong average = 100UL << 17;

                // lzav_compress computes the next probe before writing the current
                // block. Both paths resume at CheckTable with the probe ready.
                ulong word;
                uint prefix, suffix;
                int hash;
            Scan:
                if (ip >= ipet)
                    goto Finish;
                word = ReadKey(ref *ip, 0);
                prefix = (uint)word;
                suffix = (uint)(word >> 32) & suffixMask;
                hash = Hash(prefix, suffix, mask);

            CheckTable:
                int position = (int)(ip - src);
                ref ulong slot = ref Unsafe.Add(ref table, hash);
                ulong entry = slot;
                int previous = (int)(entry >> 32);
                // Each published position is in [1, position). Test the stored
                // prefix before fetching the secondary word from the window.
                if ((uint)entry == prefix && ((uint)(ReadKey(ref input, previous) >> 32) & suffixMask) == suffix)
                    goto Match;

                slot = ((ulong)(uint)position << 32) | prefix;
                average -= average >> 11;
                byte* probe = ip++;
                if (average < (200UL << 10) && probe != ipa)
                {
                    ip += 1 + (position & 1) + (average < (130UL << 10) ? 1 : 0);
                    if (average < (100UL << 10))
                    {
                        int advance = 100 - (int)(average >> 10);
                        if (advance <= src + limit - ip)
                            ip += advance;
                    }
                }
                goto Scan;

            Match:
                int distance = position - previous;
                if (distance > 31)
                    slot = ((ulong)(uint)position << 32) | prefix;

                // lzav_match_len scans full words, then one four-byte tail
                // and the remaining bytes. Neither probe may cross the limit.
                byte* wp = src + previous;
                int length = minimum;
                if (BitConverter.IsLittleEndian)
                {
#if !NET8_0_OR_GREATER
                    length += ExtendMatch(ref ip[length], ref wp[length], ref src[limit]);
                    goto Matched;
#else
                    int remaining = limit - position;
                    while (length <= remaining - 8)
                    {
                        ulong difference = ReadU64(ref ip[length]) ^ ReadU64(ref wp[length]);
                        if (difference != 0)
                        {
                            length += TrailingZeroBytes(difference);
                            goto Matched;
                        }
                        length += 8;
                        if (length >= 64)
                        {
                            length += LongMatch(ip + length, wp + length, src + limit);
                            goto Matched;
                        }
                    }
                    if (length <= remaining - 4)
                    {
                        uint difference = ReadU32(ref ip[length]) ^ ReadU32(ref wp[length]);
                        if (difference != 0)
                        {
                            length += TrailingZeroBytes(difference);
                            goto Matched;
                        }
                        length += 4;
                    }
#endif
                }
                while (length < limit - position && ip[length] == wp[length])
                    length++;

            Matched:
                int first = position + 1;
                int literals = (int)(ip - ipa);
                if (literals != 0 && ip[-1] == wp[-1])
                {
                    int back = MatchReverse(ref input, position, previous, Math.Min(literals, previous));
                    literals -= back;
                    length += back;
                    ip -= back;
                }

                // The previous reference and an optional literal header carry
                // low offset bits in addition to the 22 bits in the current one.
                if ((distance >> (carry + (literals == 0 ? 0 : 2))) >= Window)
                {
                    ip = src + first;
                    goto Scan;
                }

                average -= average >> 10;
                ip += length;
                byte* start = ipa;
                // Four ordered inserts after the original probe. A match covers
                // at least five bytes and the 25 final literals bound both loads.
                ulong a = ReadKey(ref input, first);
                ulong b = ReadKey(ref input, first + 2);
                Insert(ref table, mask, suffixMask, a, first);
                Insert(ref table, mask, suffixMask, a >> 8, first + 1);
                Insert(ref table, mask, suffixMask, b, first + 2);
                Insert(ref table, mask, suffixMask, b >> 8, first + 3);

                ipa = ip;
                word = ReadKey(ref *ip, 0);
                prefix = (uint)word;
                suffix = (uint)(word >> 32) & suffixMask;
                average += (ulong)(uint)length << 7;
                hash = Hash(prefix, suffix, mask);
                written = WriteBlock(ref output, written, ref *start,
                    literals, length - minimum + 1, distance, ref carryAt, ref carry);
                if (ip < ipet)
                    goto CheckTable;

            Finish:
                return WriteFinal(ref output, written, ref *ipa, (int)(src + size - ipa));
            }
        }

#if NET8_0_OR_GREATER
        /// <summary>Continues a long match in the shared SIMD kernels, outside the short scan.</summary>
        /// <param name="a">The next unchecked input byte.</param>
        /// <param name="b">The corresponding byte in the earlier match.</param>
        /// <param name="limit">The start of the final literal run.</param>
        /// <returns>The additional matching byte count.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe int LongMatch(byte* a, byte* b, byte* limit)
            => ExtendMatch(ref *a, ref *b, ref *limit);
#endif

        /// <summary>Extends a known one-byte backward match in pairs, as in lzav_match_len_r1.</summary>
        /// <param name="input">The input base.</param>
        /// <param name="position">The current probe.</param>
        /// <param name="previous">The earlier probe.</param>
        /// <param name="limit">The smaller of the literal count and previous position.</param>
        /// <returns>The number of matched preceding bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int MatchReverse(ref byte input, int position, int previous, int limit)
        {
            int length = 1;
            while (length < limit - 1)
            {
                ushort a = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, position - length - 2));
                ushort b = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref input, previous - length - 2));
                int difference = a ^ b;
                if (difference != 0)
                    return length + ((difference & (BitConverter.IsLittleEndian ? 0xFF00 : 0x00FF)) == 0 ? 1 : 0);
                length += 2;
            }
            if (length < limit && Unsafe.Add(ref input, position - limit) != Unsafe.Add(ref input, previous - limit))
                return length;
            return limit;
        }

        /// <summary>Emits a format-4 literal run and the following reference with offset carry.</summary>
        /// <param name="output">The output base.</param>
        /// <param name="index">The next header position.</param>
        /// <param name="input">The start of the literal run.</param>
        /// <param name="literals">The literal count, possibly zero.</param>
        /// <param name="length">The reference length minus the minimum plus one.</param>
        /// <param name="distance">The original positive match distance.</param>
        /// <param name="carryAt">The previous and then the current last offset byte.</param>
        /// <param name="carry">The previous and then the current number of free bits.</param>
        /// <returns>The position following the reference.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteBlock(ref byte output, int index, ref byte input, int literals,
            int length, int distance, ref int carryAt, ref int carry)
        {
            if (literals != 0)
            {
                int low = (distance & 3) << 6;
                distance >>= 2;
                // The match plus 25 terminal literals cover both wide copies.
                if (literals < 16)
                {
                    Unsafe.Add(ref output, index++) = (byte)(low | literals);
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, index), ref input, 16);
                }
                else if (literals <= 32)
                {
                    ushort pair = (ushort)(low | ((literals - 16) << 8));
                    Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, index),
                        BitConverter.IsLittleEndian ? pair : BinaryPrimitives.ReverseEndianness(pair));
                    index += 2;
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, index), ref input, 32);
                }
                else
                {
                    Unsafe.Add(ref output, index++) = (byte)low;
                    index = WriteLength(ref output, index, literals - 16);
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, index), ref input, (uint)literals);
                }
                index += literals;
            }

            Unsafe.Add(ref output, carryAt) |= unchecked((byte)(distance << (8 - carry)));
            distance >>= carry;
            int width = 1 + (distance >= 512 ? 1 : 0) + (distance >= 32768 ? 1 : 0);
            // Both differences fit in Int32. Sign masks select the short
            // offset form and the inline length without data-dependent jumps.
            int type = width | (((distance - Thresholds[width]) >> 31) & 4);
            carryAt = index + width;
            carry = CarryBits[type];
            uint header = (uint)((distance << 7) | (type << 4) | (length & ((length - 16) >> 31)));
            // Any unused bytes are overwritten before the final literal block ends.
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, index),
                BitConverter.IsLittleEndian ? header : BinaryPrimitives.ReverseEndianness(header));
            index = carryAt + 1;
            return length < 16 ? index : WriteLength(ref output, index, length - 16);
        }

        /// <summary>Writes an extension using a single byte or an escape and one or two little-endian words.</summary>
        /// <param name="output">The output base.</param>
        /// <param name="index">The first length byte.</param>
        /// <param name="extra">The length beyond the inline representation.</param>
        /// <returns>The following output position.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteLength(ref byte output, int index, int extra)
        {
            if (extra < 255)
            {
                Unsafe.Add(ref output, index) = (byte)extra;
                return index + 1;
            }
            Unsafe.Add(ref output, index++) = 255;
            if (extra < 32768)
            {
                ushort value = (ushort)extra;
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, index),
                    BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));
                return index + 2;
            }
            uint packed = ((uint)extra & 0x7FFF) | 0x8000u | (((uint)extra >> 15) << 16);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, index),
                BitConverter.IsLittleEndian ? packed : BinaryPrimitives.ReverseEndianness(packed));
            return index + 4;
        }

        /// <summary>Writes the literal-only final block without carrying distance bits.</summary>
        /// <param name="output">The output base.</param>
        /// <param name="index">The next header position.</param>
        /// <param name="input">The first remaining literal.</param>
        /// <param name="length">The remaining literal count.</param>
        /// <returns>The end of the meaningful bytes, before short-block padding.</returns>
        private static int WriteFinal(ref byte output, int index, ref byte input, int length)
        {
            Unsafe.Add(ref output, index++) = (byte)(length < 16 ? length : 0);
            if (length >= 16)
                index = WriteLength(ref output, index, length - 16);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, index), ref input, (uint)length);
            return index + length;
        }

        /// <summary>Decodes an LZAV format-4 block into an exactly sized, caller-owned buffer.</summary>
        /// <param name="source">One complete block with minimum match five or six, or an empty span.</param>
        /// <param name="destination">Disjoint storage whose length equals the original byte count.</param>
        /// <returns>The number of bytes written, equal to the destination length.</returns>
        /// <remarks>Discard the destination contents if decoding fails.</remarks>
        /// <exception cref="ArgumentException">The source and destination overlap.</exception>
        /// <exception cref="InvalidDataException">The block is invalid, unsupported or has the wrong output length.</exception>
        public static unsafe int Decompress(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            if (source.IsEmpty && destination.IsEmpty)
                return 0;
            if (source.Overlaps(destination))
                LuminPackExceptionHelper.ThrowArgumentException("LZAV requires disjoint input and output.");
            if (destination.IsEmpty || source.Length < FinalLiterals + 2 || (source[0] != 0x45 && source[0] != 0x46))
                goto Invalid;

            // lzav_decompress_4 uses an inverse shift. The previous reference
            // contributes up to six bits and a literal header contributes two.
            int bias = (source[0] & 15) - 1;
            fixed (byte* src = source)
            fixed (byte* dst = destination)
            {
                // ipet reserves the input tail for the largest header and
                // extension. Before opet a full 64-byte transfer fits.
                byte* ip = src + 1;
                byte* ipe = src + source.Length;
                byte* ipet = ipe - FinalLiterals;
                byte* op = dst;
                byte* ope = dst + destination.Length;
                byte* opet = dst + Math.Max(0, destination.Length - 63);
                int shift = 8, carry = 0;
                int header = *ip;
                while (ip < ipet)
                {
                    int count = header & 15;
                    if ((header & 0x30) == 0)
                    {
                        ip++;
                        // The short literal path can read 16 bytes after the
                        // header. The following reference must still be in range.
                        if (count != 0 && op < opet)
                        {
                            carry = (carry << 2) | (header >> 6);
                            shift -= 2;
                            header = ip[count];
                            if ((header & 0x30) == 0 || ip + count >= ipet)
                                goto Invalid;
                            LuminPackMarshal.CopyBlockUnaligned(ref *op, ref *ip, 16);
                            op += count;
                            ip += count;
                            count = header & 15;
                            goto Reference;
                        }
                        if (count == 0)
                            count = ReadCount(ref ip, 16);
                        if (count > ipe - ip || count > ope - op)
                            goto Invalid;
                        byte* literals = ip;
                        ip += count;
                        if (ip >= ipet)
                        {
                            // Only an isolated input below 25 bytes may have padding.
                            int padding = Math.Max(0, FinalLiterals - destination.Length);
                            if (count != ope - op || ipe - ip != padding || (header >> 6) != 0 || carry != 0)
                                goto Invalid;
                            while (ip < ipe)
                                if (*ip++ != 0)
                                    goto Invalid;
                            LuminPackMarshal.CopyBlockUnaligned(ref *op, ref *literals, (uint)count);
                            return destination.Length;
                        }

                        carry = (carry << 2) | (header >> 6);
                        shift -= 2;
                        header = *ip;
                        if ((header & 0x30) == 0)
                            goto Invalid;
#if NET8_0_OR_GREATER
                        if (ipet - ip > 64 && ope - op - count >= 64)
                            Copy64(ref *op, ref *literals, count);
                        else
#endif
                            LuminPackMarshal.CopyBlockUnaligned(ref *op, ref *literals, (uint)count);
                        op += count;
                        count = header & 15;
                    }

                Reference:
                    // At least 26 bytes remain here. At most four belong to
                    // the reference, five to its length and one to the next header.
                    ip++;
                    int type = (header >> 4) & 7;
                    uint value = ReadU32(ref *ip);
                    if (!BitConverter.IsLittleEndian)
                        value = BinaryPrimitives.ReverseEndianness(value);
                    int distance = (int)(((value << 9 | (uint)header << 1) & OffsetMasks[type]) >> shift) | carry;
                    shift = 8 - CarryBits[type];
                    int width = type & 3;
                    ip += width;
                    carry = ip[-1] >> shift;
                    if ((uint)(distance - 1) >= (uint)(op - dst))
                        goto Invalid;

                    byte* previous = op - distance;
                    if (count != 0)
                    {
                        count += bias;
                        header = (byte)(value >> (width * 8));
#if NET8_0_OR_GREATER
                        // Inline matches cover at most 20 bytes. Ordered copies
                        // allow a later transfer to use the previous one's bytes.
                        // Every staged byte is overwritten before success.
                        if (op < opet)
                        {
                            if (distance > 15)
                            {
                                LuminPackMarshal.CopyBlockUnaligned(ref *op, ref *previous, 16);
                                LuminPackMarshal.CopyBlockUnaligned(ref op[16], ref previous[16], 4);
                            }
                            else
                            {
                                int step = RleInit8(ref *op, ref *previous, distance);
                                LuminPackMarshal.CopyBlockUnaligned(ref op[8], ref previous[step], 8);
                                LuminPackMarshal.CopyBlockUnaligned(ref op[16], ref previous[step + 8], 4);
                            }
                            op += count;
                            continue;
                        }
#endif
                    }
                    else
                    {
                        count = ReadCount(ref ip, 16 + bias);
                        header = *ip;
                    }

                    if (count > ope - op - FinalLiterals)
                        goto Invalid;
#if NET8_0_OR_GREATER
                    if (distance > 15 && op + count < opet)
                        Copy64(ref *op, ref *previous, count);
                    else
                        CopyReference(ref *op, ref *previous, count, distance, (int)(ope - op - count));
#else
                    CopyMatch(ref *op, ref *previous, count, distance);
#endif
                    op += count;
                }
            }

        Invalid:
            ThrowInvalidBlock();
            return 0;
        }

#if NET8_0_OR_GREATER
        /// <summary>Copies a run in ordered groups of four 16-byte transfers.</summary>
        /// <param name="output">The destination with at least 63 bytes of slack after the run.</param>
        /// <param name="input">The guarded literal source or match at least 16 bytes behind the destination.</param>
        /// <param name="count">The positive logical length.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Copy64(ref byte output, ref byte input, int count)
        {
            // LZAV_LONG_COPY. Each transfer can depend on the preceding one.
            for (int i = 0; i < count; i += 64)
            {
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i), ref Unsafe.Add(ref input, i), 16);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 16), ref Unsafe.Add(ref input, i + 16), 16);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 32), ref Unsafe.Add(ref input, i + 32), 16);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 48), ref Unsafe.Add(ref input, i + 48), 16);
            }
        }

        /// <summary>Copies a reference using eight-byte transfers and a bounded final group.</summary>
        /// <param name="output">The destination at the current position.</param>
        /// <param name="previous">The validated match source.</param>
        /// <param name="count">The decoded length.</param>
        /// <param name="distance">The positive match distance.</param>
        /// <param name="remaining">The output space after the match, at least 25 bytes.</param>
        private static void CopyReference(ref byte output, ref byte previous, int count, int distance, int remaining)
        {
            int i = 0, j = 0;
            if (distance < 8)
            {
                j = RleInit8(ref output, ref previous, distance);
                i = 8;
            }
            if (remaining >= 64)
            {
                while (i < count)
                {
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i), ref Unsafe.Add(ref previous, j), 8);
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 8), ref Unsafe.Add(ref previous, j + 8), 8);
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 16), ref Unsafe.Add(ref previous, j + 16), 8);
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 24), ref Unsafe.Add(ref previous, j + 24), 8);
                    i += 32;
                    j += 32;
                }
                return;
            }

            while (count - i >= 8)
            {
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i), ref Unsafe.Add(ref previous, j), 8);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i + 8), ref Unsafe.Add(ref previous, j + 8), 8);
                i += 16;
                j += 16;
            }
            if (i < count)
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, i), ref Unsafe.Add(ref previous, j), 8);
        }

        /// <summary>Expands the first period of a short reference as in LZAV_RLE_INIT8.</summary>
        /// <param name="output">At least 20 writable bytes.</param>
        /// <param name="previous">The preceding match source, possibly overlapping.</param>
        /// <param name="distance">A validated distance from one through fifteen.</param>
        /// <returns>The source increment for the next non-overlapping eight-byte copy.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int RleInit8(ref byte output, ref byte previous, int distance)
        {
            // Each byte may immediately become the source for the next one.
            output = previous;
            Unsafe.Add(ref output, 1) = Unsafe.Add(ref previous, 1);
            Unsafe.Add(ref output, 2) = Unsafe.Add(ref previous, 2);
            Unsafe.Add(ref output, 3) = Unsafe.Add(ref previous, 3);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref output, 4),
                ref Unsafe.Add(ref previous, (int)RleFirst[distance]), 4);
            return RleNext[distance];
        }
#endif

        /// <summary>Advances a pinned cursor over a checked format-4 extension.</summary>
        /// <param name="input">The first extension byte with five bytes of lookahead.</param>
        /// <param name="bias">The length represented by an extension of zero.</param>
        /// <returns>The full decoded count.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe int ReadCount(ref byte* input, int bias)
        {
            int extra = *input++;
            if (extra != 255)
                return extra + bias;
            uint value = ReadU32(ref *input);
            if (!BitConverter.IsLittleEndian)
                value = BinaryPrimitives.ReverseEndianness(value);
            input += 2;
            extra = (int)(value & 0x7FFF);
            if ((value & 0x8000) != 0)
            {
                if (value >> 16 == 0)
                    ThrowInvalidBlock();
                extra |= (int)(value >> 16) << 15;
                input += 2;
            }
            if (extra < 255 || extra > int.MaxValue - bias)
                ThrowInvalidBlock();
            return extra + bias;
        }

        /// <summary>Rejects malformed blocks and mismatched destination lengths.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowInvalidBlock()
            => LuminPackExceptionHelper.ThrowInvalidDataException("Invalid LZAV format-4 block or uncompressed length.");
    }
}
