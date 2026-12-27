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
        private static class Huffman
        {
            const int Lanes = 13;
            const int Log = 11;
            const int Entries = 1 << Log;
            const int TableHeader = 128;
            const int Padding = 7;

            /// <summary>Reverses the low bits of a canonical prefix for LSB-first emission.</summary>
            /// <param name="v">The code to reverse.</param>
            /// <param name="n">The number of significant bits.</param>
            /// <returns>The reversed code.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static int Reverse(int v, int n)
            {
                v = ((v & 0x5555) << 1) | ((v >> 1) & 0x5555);
                v = ((v & 0x3333) << 2) | ((v >> 2) & 0x3333);
                v = ((v & 0x0F0F) << 4) | ((v >> 4) & 0x0F0F);
                return ((v << 8) & 0xff00 | (v >> 8)) >> (16 - n);
            }

            /// <summary>Removes the lighter queue head and attaches it to the new parent.</summary>
            /// <param name="weight">Ordered weights of leaves followed by internal nodes.</param>
            /// <param name="parents">The parent index for each tree node.</param>
            /// <param name="n">The number of leaves.</param>
            /// <param name="node">The parent being constructed.</param>
            /// <param name="leaf">The head of the sorted leaf queue.</param>
            /// <param name="parent">The head of the internal node queue.</param>
            /// <returns>The selected child weight.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static int Pick(ref int weight, ref int parents, int n, int node, ref int leaf, ref int parent)
            {
                int pick = parent == node || leaf < n && At(ref weight, leaf) <= At(ref weight, parent) ? leaf++ : parent++;
                At(ref parents, pick) = node;
                return At(ref weight, pick);
            }

            /// <summary>Builds a two-queue Huffman tree, limits the depths, then emits canonical code lengths.</summary>
            /// <param name="input">The input for this operation.</param>
            /// <param name="n">The number of bytes in the logical block.</param>
            /// <param name="output">The destination for the encoded or restored bytes.</param>
            /// <param name="table">The symbol lookup table.</param>
            /// <returns>The number of coded bits, or zero to use raw bytes.</returns>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            static int Prepare(ReadOnlySpan<byte> input, int n, Span<byte> output, ref int table)
            {
                // Four independent 256-entry histograms. A byte selects an entry in its own row.
                Span<int> storage = stackalloc int[4 * 256];
                storage.Clear();
                ref int a = ref MemoryMarshal.GetReference(storage);
                ref int b = ref At(ref a, 256);
                ref int c = ref At(ref a, 512);
                ref int d = ref At(ref a, 768);
                ref byte src = ref MemoryMarshal.GetReference(input);
                ref byte dst = ref MemoryMarshal.GetReference(output);
                int cursor = 0;
                while (n - cursor >= 4)
                {
                    At(ref a, At(ref src, cursor))++;
                    At(ref b, At(ref src, cursor + 1))++;
                    At(ref c, At(ref src, cursor + 2))++;
                    At(ref d, At(ref src, cursor + 3))++;
                    cursor += 4;
                }
                while (cursor < n)
                    At(ref a, At(ref src, cursor++))++;
                Span<int> sorted = stackalloc int[256];
                ref int order = ref MemoryMarshal.GetReference(sorted);
                int count = 0;
                for (int j = 0; j < 256; j++)
                {
                    int h = At(ref a, j) + At(ref b, j) + At(ref c, j) + At(ref d, j);
                    if (h != 0)
                        At(ref order, count++) = (h << 8) | j;
                }
                if (count < 2)
                    return 0;
                if (count == 256)
                {
                    int max = 0;
                    for (int i = 0; i < 256; i++)
                        max = Math.Max(max, At(ref order, i));
                    if ((max >> 8) * 128 < n)
                        return 0;
                }
#if NET8_0_OR_GREATER
                sorted.Slice(0, count).Sort();
#else
                for (int i = 1; i < count; i++)
                {
                    int j = i, value = At(ref order, i);
                    while (j > 0 && At(ref order, j - 1) > value)
                    {
                        At(ref order, j) = At(ref order, j - 1);
                        j--;
                    }
                    At(ref order, j) = value;
                }
#endif
                // With at most 256 leaves, each half of storage holds all 2*count-1 nodes.
                ref int weight = ref a;
                ref int tree = ref c;
                for (int i = 0; i < count; i++)
                    At(ref weight, i) = At(ref order, i) >> 8;
                int leaf = 0, parent = count;
                int last = 2 * count - 2;
                for (int i = count; i <= last; i++)
                    At(ref weight, i) = Pick(ref weight, ref tree, count, i, ref leaf, ref parent)
                        + Pick(ref weight, ref tree, count, i, ref leaf, ref parent);
                At(ref tree, last) = 0;
                for (int j = last - 1; j >= count; j--)
                {
                    ref int depth = ref At(ref tree, j);
                    depth = At(ref tree, depth) + 1;
                }
                Span<int> histogram = stackalloc int[Log + 1];
                histogram.Clear();
                ref int lengths = ref MemoryMarshal.GetReference(histogram);
                int occupied = 0;
                for (int i = 0; i < count; i++)
                {
                    int width = Math.Min(Log, 1 + At(ref tree, At(ref tree, i)));
                    At(ref lengths, width)++;
                    occupied += 1 << (Log - width);
                }
                // Clamping deep leaves may overfill the root. Replace a shorter leaf by
                // two children and remove one maximum-length leaf per excess slot.
                while (occupied > Entries)
                {
                    int j = Log - 1;
                    while (At(ref lengths, j) == 0)
                        j--;
                    At(ref lengths, j)--;
                    At(ref lengths, j + 1) += 2;
                    At(ref lengths, Log)--;
                    occupied--;
                }
                Span<int> codes = stackalloc int[Log + 1];
                ref int ncode = ref MemoryMarshal.GetReference(codes);
                int code = 0;
                for (int i = 1; i <= Log; i++)
                {
                    At(ref ncode, i) = code;
                    code = (code + At(ref lengths, i)) << 1;
                }
                int totalBits = 0, len = Log;
                for (int i = 0; i < count; i++)
                {
                    // Rebalancing preserves the leaf count. An unassigned symbol always
                    // has an available length in the closed interval [1, len].
                    while (Unsafe.Add(ref lengths, (nint)(uint)len) == 0)
                        len--;
                    Unsafe.Add(ref lengths, (nint)(uint)len)--;
                    int sym = (byte)At(ref order, i);
                    At(ref table, sym) = len;
                    totalBits += len * At(ref weight, i);
                }
                if (totalBits >= 8 * n - 8 * (TableHeader + 64))
                    return 0;
                for (int i = 0; i < 256; i++)
                {
                    len = At(ref table, i);
                    if (len > 0)
                        At(ref table, i) = (Reverse(Unsafe.Add(ref ncode, (nint)(uint)len)++, len) << 6) | len;
                }
                for (int j = 0; j < 256; j += 2)
                    At(ref dst, j >> 1) = (byte)((At(ref table, j) & 15) | (At(ref table, j + 1) << 4));
                return totalBits;
            }

            /// <summary>Appends five symbols per store. The low six bits of a table entry give the shift count.</summary>
            /// <param name="source">The input to process.</param>
            /// <param name="n">The number of bytes in the logical block.</param>
            /// <param name="dst">The first destination byte.</param>
            /// <param name="table">The symbol lookup table.</param>
            /// <returns>The number of encoded bytes.</returns>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            static int Emit(ref byte source, int n, ref byte dst, ref int table)
            {
                int p = 0, index = 0;
                int bit = 0;
                ulong pending = 0;
                while (n >= 5)
                {
                    int a = At(ref table, At(ref source, index));
                    int b = At(ref table, At(ref source, index + 1));
                    int c = At(ref table, At(ref source, index + 2));
                    int d = At(ref table, At(ref source, index + 3));
                    int e = At(ref table, At(ref source, index + 4));
                    ulong lo = (uint)(a >> 6) | ((ulong)(b >> 6) << a);
                    ulong hi = (uint)(c >> 6) | ((ulong)(d >> 6) << c) | ((ulong)(e >> 6) << (c + d));
                    ulong bits = lo | (hi << (a + b));
                    int width = (a + b + c + d + e) & 63;
                    pending |= bits << bit;
                    bit += width;
                    if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian)
                        Unsafe.WriteUnaligned(ref At(ref dst, p), pending);
                    else
                    {
                        W32(ref dst, p, (uint)pending);
                        W32(ref dst, p + 4, (uint)(pending >> 32));
                    }
                    p += bit >> 3;
                    pending >>= bit & ~7;
                    bit &= 7;
                    n -= 5;
                    index += 5;
                }
                while (n-- > 0)
                {
                    int code = At(ref table, At(ref source, index++));
                    pending |= (ulong)(code >> 6) << bit;
                    bit += code & 63;
                    while (bit >= 8)
                    {
                        At(ref dst, p++) = (byte)pending;
                        pending >>= 8;
                        bit -= 8;
                    }
                }
                if (bit > 0)
                    At(ref dst, p++) = (byte)pending;
                return p;
            }

            /// <summary>Rejects near-uniform planes before building a tree for a high savings threshold.</summary>
            /// <param name="input">The input for this operation.</param>
            /// <param name="n">The number of bytes in the logical block.</param>
            /// <returns>True when the histogram is too flat for a profitable tree.</returns>
            private static bool Flat(ReadOnlySpan<byte> input, int n)
            {
                ref byte src = ref MemoryMarshal.GetReference(input);
                Span<int> counts = stackalloc int[256];
                counts.Clear();
                ref int v = ref MemoryMarshal.GetReference(counts);
                for (int j = 1; j <= 4; j++)
                {
                    ref byte q = ref At(ref src, j * (n - 256) / 5);
                    for (int k = 0; k < 256; k++)
                        At(ref v, At(ref q, k))++;
                }
                int collisions = 0;
                for (int j = 0; j < 256; j++)
                    collisions += At(ref v, j) * At(ref v, j);
                return collisions < 12000;
            }

            /// <summary>Writes only profitable streams, allowing a full word of scratch at the last store.</summary>
            /// <param name="input">The input for this operation.</param>
            /// <param name="output">The destination for the encoded or restored bytes.</param>
            /// <param name="floor">The minimum saving in units of 1/256.</param>
            /// <returns>The encoded byte count, or zero to select a fallback.</returns>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            internal static int Pack(ReadOnlySpan<byte> input, Span<byte> output, int floor)
            {
                if (input.Length < 1024 || input.Length > 1048576 || output.Length < input.Length || input.Overlaps(output))
                    return 0;
                if (input.Length >= 8192 && floor > 50 && Flat(input, input.Length))
                    return 0;
                ref byte src = ref MemoryMarshal.GetReference(input);
                ref byte dst = ref MemoryMarshal.GetReference(output);
                Span<int> table = stackalloc int[256];
                table.Clear();
                ref int first = ref MemoryMarshal.GetReference(table);
                int n = Prepare(input, input.Length, output, ref first);
                if (n == 0 || ((n + 7) >> 3) + TableHeader + 5 * Lanes + 8 >= input.Length - ((floor * input.Length) >> 8))
                    return 0;
                int data = TableHeader + 4 * (Lanes - 1);
                int size = input.Length / Lanes;
                for (int i = 0; i < Lanes; i++)
                {
                    int offset = size * i;
                    int count = i == Lanes - 1 ? input.Length - offset : size;
                    int len = Emit(ref At(ref src, offset), count, ref At(ref dst, data), ref first);
                    if (i < Lanes - 1)
                        W32(ref dst, TableHeader + 4 * i, (uint)len);
                    data += len;
                }
                output.Slice(data, Padding).Clear();
                return data + Padding;
            }

            /// <summary>Requires exactly one full code tree before indexing the uninitialized lookup table.</summary>
            /// <param name="lengths">The packed four-bit code lengths.</param>
            /// <param name="table">The symbol lookup table.</param>
#if NET8_0_OR_GREATER
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
            static void DecodeTable(ref byte lengths, ref ushort table)
            {
                Span<int> counts = stackalloc int[16];
                counts.Clear();
                ref int bits = ref MemoryMarshal.GetReference(counts);
                for (int i = 0; i < TableHeader; i++)
                {
                    int pair = At(ref lengths, i);
                    At(ref bits, pair & 15)++;
                    At(ref bits, pair >> 4)++;
                }
                if ((At(ref bits, 12) | At(ref bits, 13) | At(ref bits, 14) | At(ref bits, 15)) != 0)
                    ThrowInvalidData();
                int code = 0;
                for (int i = 1; i <= Log; i++)
                {
                    int prev = code;
                    code = (code + At(ref bits, i)) << 1;
                    At(ref bits, i) = prev;
                }
                if (code != Entries * 2)
                    ThrowInvalidData();
                for (int i = 0; i < 256; i++)
                {
                    int len = (At(ref lengths, i >> 1) >> ((i & 1) << 2)) & 15;
                    if (len == 0)
                        continue;
                    int v = Reverse(At(ref bits, len)++, len);
                    for (; v < Entries; v += 1 << len)
                        At(ref table, v) = (ushort)(len | (i << 8));
                }
            }

            /// <summary>Consumes a symbol using the validated lookup table and the zero trailer.</summary>
            /// <param name="s">The beginning of the input range.</param>
            /// <param name="bit">The consumed bit count within this lane.</param>
            /// <param name="table">The symbol lookup table.</param>
            /// <returns>The decoded symbol.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static byte Next(ref byte s, ref int bit, ref ushort table)
            {
                int entry = At(ref table, (int)(U32(ref s, bit >> 3) >> (bit & 7)) & (Entries - 1));
                bit += entry & 63;
                return (byte)(entry >> 8);
            }
            /// <summary>Finishes one lane with per-symbol bounds and exact bit padding checks.</summary>
            /// <param name="s">The beginning of the input range.</param>
            /// <param name="size">The encoded lane length in bytes.</param>
            /// <param name="bit">The consumed bit count within this lane.</param>
            /// <param name="dst">The first destination byte.</param>
            /// <param name="remaining">The number of symbols remaining in the lane.</param>
            /// <param name="table">The symbol lookup table.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            static void Tail(ref byte s, int size, int bit, ref byte dst, int remaining, ref ushort table)
            {
                int written = 0;
                while (remaining-- > 0)
                {
                    if (bit >= size * 8)
                        ThrowInvalidData();
                    At(ref dst, written++) = Next(ref s, ref bit, ref table);
                }
                if ((bit + 7) >> 3 != size || bit > size * 8 || ((bit & 7) != 0 && At(ref s, bit >> 3) >> (bit & 7) != 0))
                    ThrowInvalidData();
            }

#if NET8_0_OR_GREATER
            /// <summary>Consumes at most 55 bits. The sentinel tracks consumption through the last shift.</summary>
            /// <param name="input">The input for this operation.</param>
            /// <param name="bit">The consumed bit count within this lane.</param>
            /// <param name="dst">The first destination byte.</param>
            /// <param name="table">The symbol lookup table.</param>
            /// <returns>The updated bit cursor.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int Five(ref byte input, int bit, ref byte dst, ref ushort table)
            {
                ulong word = (U64(ref input, bit >> 3) | (1UL << 63)) >> (bit & 7);
                int code0 = At(ref table, (int)word & (Entries - 1));
                dst = (byte)(code0 >> 8);
                word >>= code0;
                int code1 = At(ref table, (int)word & (Entries - 1));
                At(ref dst, 1) = (byte)(code1 >> 8);
                word >>= code1;
                int code2 = At(ref table, (int)word & (Entries - 1));
                At(ref dst, 2) = (byte)(code2 >> 8);
                word >>= code2;
                int code3 = At(ref table, (int)word & (Entries - 1));
                At(ref dst, 3) = (byte)(code3 >> 8);
                word >>= code3;
                int code4 = At(ref table, (int)word & (Entries - 1));
                At(ref dst, 4) = (byte)(code4 >> 8);
                word >>= code4;
                return (bit & ~7) + BitOperations.LeadingZeroCount(word);
            }

#endif

            /// <summary>Restores each prefix lane and verifies its exact consumption and padding.</summary>
            /// <param name="input">The input for this operation.</param>
            /// <param name="output">The destination for the encoded or restored bytes.</param>
            internal static void Unpack(ReadOnlySpan<byte> input, Span<byte> output)
            {
                const int front = TableHeader + 4 * (Lanes - 1);
                if (input.Length < front + Lanes + Padding || input.Length >= output.Length
                    || output.Length > 1048576 || output.Length < 1024 || input.Overlaps(output)
                    || !IsZero(input.Slice(input.Length - Padding)))
                    ThrowInvalidData();
                ref byte s = ref MemoryMarshal.GetReference(input);
                ref byte dst = ref MemoryMarshal.GetReference(output);
                Span<ushort> entries = stackalloc ushort[Entries];
                ref ushort table = ref MemoryMarshal.GetReference(entries);
                DecodeTable(ref s, ref table);
                int p = front;
                int end = input.Length - Padding;
                int width = output.Length / Lanes;
                int bytes0 = (int)U32(ref s, TableHeader + 0);
                if (bytes0 <= 0 || bytes0 > end - p)
                    ThrowInvalidData();
                int lane0 = p;
                p += bytes0;
                int bytes1 = (int)U32(ref s, TableHeader + 4);
                if (bytes1 <= 0 || bytes1 > end - p)
                    ThrowInvalidData();
                int lane1 = p;
                p += bytes1;
                int bytes2 = (int)U32(ref s, TableHeader + 8);
                if (bytes2 <= 0 || bytes2 > end - p)
                    ThrowInvalidData();
                int lane2 = p;
                p += bytes2;
                int bytes3 = (int)U32(ref s, TableHeader + 12);
                if (bytes3 <= 0 || bytes3 > end - p)
                    ThrowInvalidData();
                int lane3 = p;
                p += bytes3;
                int bytes4 = (int)U32(ref s, TableHeader + 16);
                if (bytes4 <= 0 || bytes4 > end - p)
                    ThrowInvalidData();
                int lane4 = p;
                p += bytes4;
                int bytes5 = (int)U32(ref s, TableHeader + 20);
                if (bytes5 <= 0 || bytes5 > end - p)
                    ThrowInvalidData();
                int lane5 = p;
                p += bytes5;
                int bytes6 = (int)U32(ref s, TableHeader + 24);
                if (bytes6 <= 0 || bytes6 > end - p)
                    ThrowInvalidData();
                int lane6 = p;
                p += bytes6;
                int bytes7 = (int)U32(ref s, TableHeader + 28);
                if (bytes7 <= 0 || bytes7 > end - p)
                    ThrowInvalidData();
                int lane7 = p;
                p += bytes7;
                int bytes8 = (int)U32(ref s, TableHeader + 32);
                if (bytes8 <= 0 || bytes8 > end - p)
                    ThrowInvalidData();
                int lane8 = p;
                p += bytes8;
                int bytes9 = (int)U32(ref s, TableHeader + 36);
                if (bytes9 <= 0 || bytes9 > end - p)
                    ThrowInvalidData();
                int lane9 = p;
                p += bytes9;
                int bytes10 = (int)U32(ref s, TableHeader + 40);
                if (bytes10 <= 0 || bytes10 > end - p)
                    ThrowInvalidData();
                int lane10 = p;
                p += bytes10;
                int bytes11 = (int)U32(ref s, TableHeader + 44);
                if (bytes11 <= 0 || bytes11 > end - p)
                    ThrowInvalidData();
                int lane11 = p;
                p += bytes11;
                int bytes12 = (int)(end - p);
                if (bytes12 <= 0 || bytes12 > end - p)
                    ThrowInvalidData();
                int lane12 = p;
                p += bytes12;
                int bit0 = 0, bit1 = 0, bit2 = 0, bit3 = 0, bit4 = 0, bit5 = 0, bit6 = 0, bit7 = 0, bit8 = 0, bit9 = 0, bit10 = 0, bit11 = 0, bit12 = 0;
                int at = 0;
#if NET8_0_OR_GREATER
                while (at < width)
                {
                    // Bound the batch using worst-case code lengths on the shortest
                    // remaining lane. Padding covers a complete word even on the last lane.
                    int remaining = 8 * bytes0 - bit0;
                    remaining = Math.Min(remaining, 8 * bytes1 - bit1);
                    remaining = Math.Min(remaining, 8 * bytes2 - bit2);
                    remaining = Math.Min(remaining, 8 * bytes3 - bit3);
                    remaining = Math.Min(remaining, 8 * bytes4 - bit4);
                    remaining = Math.Min(remaining, 8 * bytes5 - bit5);
                    remaining = Math.Min(remaining, 8 * bytes6 - bit6);
                    remaining = Math.Min(remaining, 8 * bytes7 - bit7);
                    remaining = Math.Min(remaining, 8 * bytes8 - bit8);
                    remaining = Math.Min(remaining, 8 * bytes9 - bit9);
                    remaining = Math.Min(remaining, 8 * bytes10 - bit10);
                    remaining = Math.Min(remaining, 8 * bytes11 - bit11);
                    remaining = Math.Min(remaining, 8 * bytes12 - bit12);
                    int run = Math.Min(width - at, remaining / Log);
                    if (run < 5)
                        break;
                    int barrier = at + run;
                    do
                    {
                        bit0 = Five(ref At(ref s, lane0), bit0, ref At(ref dst, 0 * width + at), ref table);
                        bit1 = Five(ref At(ref s, lane1), bit1, ref At(ref dst, 1 * width + at), ref table);
                        bit2 = Five(ref At(ref s, lane2), bit2, ref At(ref dst, 2 * width + at), ref table);
                        bit3 = Five(ref At(ref s, lane3), bit3, ref At(ref dst, 3 * width + at), ref table);
                        bit4 = Five(ref At(ref s, lane4), bit4, ref At(ref dst, 4 * width + at), ref table);
                        bit5 = Five(ref At(ref s, lane5), bit5, ref At(ref dst, 5 * width + at), ref table);
                        bit6 = Five(ref At(ref s, lane6), bit6, ref At(ref dst, 6 * width + at), ref table);
                        bit7 = Five(ref At(ref s, lane7), bit7, ref At(ref dst, 7 * width + at), ref table);
                        bit8 = Five(ref At(ref s, lane8), bit8, ref At(ref dst, 8 * width + at), ref table);
                        bit9 = Five(ref At(ref s, lane9), bit9, ref At(ref dst, 9 * width + at), ref table);
                        bit10 = Five(ref At(ref s, lane10), bit10, ref At(ref dst, 10 * width + at), ref table);
                        bit11 = Five(ref At(ref s, lane11), bit11, ref At(ref dst, 11 * width + at), ref table);
                        bit12 = Five(ref At(ref s, lane12), bit12, ref At(ref dst, 12 * width + at), ref table);
                        at += 5;
                    } while (at <= barrier - 5);
                }
#endif
                Tail(ref At(ref s, lane0), bytes0, bit0, ref At(ref dst, 0 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane1), bytes1, bit1, ref At(ref dst, 1 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane2), bytes2, bit2, ref At(ref dst, 2 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane3), bytes3, bit3, ref At(ref dst, 3 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane4), bytes4, bit4, ref At(ref dst, 4 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane5), bytes5, bit5, ref At(ref dst, 5 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane6), bytes6, bit6, ref At(ref dst, 6 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane7), bytes7, bit7, ref At(ref dst, 7 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane8), bytes8, bit8, ref At(ref dst, 8 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane9), bytes9, bit9, ref At(ref dst, 9 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane10), bytes10, bit10, ref At(ref dst, 10 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane11), bytes11, bit11, ref At(ref dst, 11 * width + at), width - at, ref table);
                Tail(ref At(ref s, lane12), bytes12, bit12, ref At(ref dst, 12 * width + at), output.Length - 12 * width - at, ref table);
            }
        }
    }
}
