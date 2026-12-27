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
        private const int Mask = ushort.MaxValue;
        [ThreadStatic] private static ushort[]? _positions;

        /// <summary>Chooses a constant hash width for each encoder specialization.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <returns>The base-two logarithm of the table length.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int TableBits<T>() where T : struct =>
            typeof(T) == typeof(TinyProfile) ? 9 :
            typeof(T) == typeof(SmallProfile) ? 10 :
            (typeof(T) == typeof(CompactProfile) || typeof(T) == typeof(TurboProfile)) ? 15 : 14;

        /// <summary>Hashes the low six or seven bytes of a word inside the probe guard.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="word">The complete word at the current position.</param>
        /// <returns>The bounded table index.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash<T>(ulong word) where T : struct =>
            (int)(unchecked(word * (889523592379UL << (typeof(T) == typeof(TurboProfile) ? 8 : 16))) >> (64 - TableBits<T>()));

        /// <summary>Returns the nearest 16-bit position congruent to the last insertion.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="ht">The first entry in the current position table.</param>
        /// <param name="position">The position being inserted.</param>
        /// <param name="word">The complete word at the current position.</param>
        /// <returns>The modular distance to the previous entry.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Probe<T>(ref ushort ht, int position, ulong word) where T : struct
        {
            // The table starts at zero. All probes are ordered and use only earlier positions.
            // Before wrapping the distance cannot exceed position. Afterwards position >= 65536.
            int hash = Hash<T>(word);
            ref ushort slot = ref Unsafe.Add(ref ht, (nint)(uint)hash);
            int distance = (position - slot) & Mask;
            slot = unchecked((ushort)position);
            return distance;
        }

        /// <summary>Returns the inline code and emits only the bytes that do not fit in it.</summary>
        /// <param name="output">The first byte of the block with room for both extensions.</param>
        /// <param name="cursor">The next free byte in the literal stream.</param>
        /// <param name="value">The nonnegative length after subtracting the profile bias.</param>
        /// <param name="limit">The reserved extension code for this field.</param>
        /// <returns>The length code stored in the command.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int WriteLength(ref byte output, ref int cursor, int value, int limit)
        {
            if (value < limit)
                return value;
            int extra = value - limit;
            if (extra < 255)
                At(ref output, cursor++) = (byte)extra;
            else
            {
                At(ref output, cursor++) = 255;
                W32(ref output, cursor, (uint)extra);
                cursor += 4;
            }
            return limit;
        }

        /// <summary>Builds literal data forward and fixed-width commands backward in one scratch span.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static int Encode<T>(ReadOnlySpan<byte> input, Span<byte> output) where T : struct
        {
            int slots = 1 << TableBits<T>();
            ushort[] positions = _positions ?? Array.Empty<ushort>();
            if (positions.Length < slots)
                _positions = positions = new ushort[slots];
            else
                Array.Clear(positions, 0, slots);
            ref ushort ht = ref LuminPackMarshal.DangerousGetArrayDataReference(positions);
            ref byte s = ref MemoryMarshal.GetReference(input);
            ref byte dst = ref MemoryMarshal.GetReference(output);
            int n = input.Length;
            int p = 1, anchor = 0, stop = n - 24;
            int data = 0, command = n;
            bool narrow = typeof(T) == typeof(NarrowProfile);
            bool wide = typeof(T) == typeof(BalancedProfile) || typeof(T) == typeof(CompactProfile) || typeof(T) == typeof(TurboProfile);
            while (p <= stop)
            {
                int misses = 0, distance;
                // Four independent lookups overlap the dependent history loads. The furthest
                // insertion is at +3. Even the earliest match advances at least four bytes.
                for (int group = 0; group < 4; group++)
                {
                    int position = p;
                    ulong a = U64(ref s, p);
                    int da = Probe<T>(ref ht, position, a);
                    ulong b = U64(ref s, p + 1);
                    int db = Probe<T>(ref ht, position + 1, b);
                    ulong c = U64(ref s, p + 2);
                    int dc = Probe<T>(ref ht, position + 2, c);
                    ulong d = U64(ref s, p + 3);
                    int dd = Probe<T>(ref ht, position + 3, d);
                    if (da != 0 && U32(ref s, p - da) == (uint)a)
                    {
                        distance = da;
                        goto Found;
                    }
                    if (db != 0 && U32(ref s, p + 1 - db) == (uint)b)
                    {
                        distance = db;
                        p++;
                        goto Found;
                    }
                    if (dc != 0 && U32(ref s, p + 2 - dc) == (uint)c)
                    {
                        distance = dc;
                        p += 2;
                        goto Found;
                    }
                    if (dd != 0 && U32(ref s, p + 3 - dd) == (uint)d)
                    {
                        distance = dd;
                        p += 3;
                        goto Found;
                    }
                    p += 4;
                    if (p > stop)
                        goto Finish;
                }
                while (true)
                {
                    ulong word = U64(ref s, p);
                    int pos = p;
                    distance = Probe<T>(ref ht, pos, word);
                    if (distance != 0 && (uint)word == U32(ref s, p - distance))
                        break;
                    int skip = (narrow || typeof(T) == typeof(CompactProfile)) ? (misses++ >> 4) | 1 : 1 + ((misses++ >> 4) << 2);
                    if (skip > stop - p)
                        goto Finish;
                    p += skip;
                }

            Found:
                int match = p - distance;
                ulong diff = U64(ref s, p + 4) ^ U64(ref s, match + 4);
                int length;
                if (diff != 0)
                    length = 4 + TrailingZeroBytes(diff);
#if NET8_0_OR_GREATER
                else if (p <= n - 25)
                {
                    // The second word fits before the five mandatory trailing bytes.
                    // Keep the Burst count hook at its existing start on .NET Standard.
                    diff = U64(ref s, p + 12) ^ U64(ref s, match + 12);
                    length = diff != 0 ? 12 + TrailingZeroBytes(diff) :
                        20 + ExtendMatch(ref At(ref s, p + 20), ref At(ref s, match + 20), ref At(ref s, n - 5));
                }
#endif
                else
                    length = 12 + ExtendMatch(ref At(ref s, p + 12), ref At(ref s, match + 12), ref At(ref s, n - 5));
                while (p > anchor && match > 0 && At(ref s, p - 1) == At(ref s, match - 1))
                {
                    p--;
                    match--;
                    length++;
                }
                int literals = p - anchor;
                // Reserve the two longest extensions, the command and a complete literal vector.
                if (literals > command - data - (wide || narrow ? 32 : 24))
                    return 0;
                if (narrow)
                {
                    if (length < 6)
                    {
                        p += length;
                        continue;
                    }
                    int high = (distance - 1) >> 8;
                    int extra = high != 0 ? 1 : 0;
                    At(ref dst, data) = (byte)high;
                    data += extra;
                    int literalCode = WriteLength(ref dst, ref data, literals, 7);
                    int matchCode = WriteLength(ref dst, ref data, length - 6, 15);
                    ushort bits = (ushort)(((distance - 1) & 255) | (literalCode << 8)
                        | (matchCode << 11) | (extra << 15));
                    command -= 2;
                    Unsafe.WriteUnaligned(ref At(ref dst, command),
                        BitConverter.IsLittleEndian ? bits : BinaryPrimitives.ReverseEndianness(bits));
                }
                else if (wide)
                {
                    command -= 4;
                    int literalCode = WriteLength(ref dst, ref data, literals, 255);
                    int matchCode = WriteLength(ref dst, ref data, length - 4, 255);
                    W32(ref dst, command, (uint)((distance - 1) | (literalCode << 16) | (matchCode << 24)));
                }
                else
                {
                    int literalCode = WriteLength(ref dst, ref data, literals, 15);
                    int matchCode = WriteLength(ref dst, ref data, length - 4, 15);
                    int tag = literalCode | (matchCode << 4);
                    command -= 3;
                    W32(ref dst, command - 1, ((uint)tag << 8) | ((uint)distance << 16));
                }
                if (literals <= 16)
                    Move16(ref At(ref dst, data), ref At(ref s, anchor));
                else
                    LuminPackMarshal.CopyBlockUnaligned(ref At(ref dst, data), ref At(ref s, anchor), (uint)literals);
                data += literals;
                p += length;
                anchor = p;
                if (p <= stop)
                {
                    int back = narrow ? 3 : typeof(T) == typeof(CompactProfile) ? 2 : 1;
                    ulong keys = U64(ref s, p - back);
                    Unsafe.Add(ref ht, (nint)(uint)Hash<T>(keys)) = unchecked((ushort)(p - back));
                    if (narrow || typeof(T) == typeof(CompactProfile))
                        Unsafe.Add(ref ht, (nint)(uint)Hash<T>(keys >> 8)) = unchecked((ushort)(p - back + 1));
                }
            }

        Finish:
            int last = n - anchor;
            if (command - data <= (long)last + 4)
                return 0;
            input.Slice(anchor).CopyTo(output.Slice(data));
            data += last;
            int count = n - command;
            // In a block the splitter reads the command stream in place from the end of scratch.
            if (wide)
            {
                W32(ref dst, data, (uint)count);
                return data + 4;
            }
            // The ranges can overlap. Span.CopyTo provides memmove semantics.
            output.Slice(command, count).CopyTo(output.Slice(data));
            W32(ref dst, data + count, (uint)count);
            return data + count + 4;
        }
    }
}
