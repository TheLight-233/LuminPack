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
        /// <param name="word">The low six or seven input bytes in little-endian order.</param>
        /// <returns>The bounded table index.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash<T>(ulong word) where T : struct =>
            (int)(unchecked(word * (889523592379UL << (typeof(T) == typeof(TurboProfile) ? 8 : 16))) >> (64 - TableBits<T>()));

        /// <summary>Identifies profiles whose entire input fits in a 16-bit position.</summary>
        /// <typeparam name="T">The compile-time match profile.</typeparam>
        /// <returns>True for inputs shorter than the history window.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool FitsWindow<T>() where T : struct =>
            typeof(T) == typeof(TinyProfile) || typeof(T) == typeof(SmallProfile) || typeof(T) == typeof(NarrowProfile);

        /// <summary>Inserts a position and returns the previous candidate in the 64 KiB window.</summary>
        /// <typeparam name="T">The compile-time command or match profile.</typeparam>
        /// <param name="ht">The first entry in the current position table.</param>
        /// <param name="position">The position being inserted.</param>
        /// <param name="word">The low six or seven input bytes in little-endian order.</param>
        /// <returns>The candidate position. A wrapped position equal to the probe is not a match.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Probe<T>(ref ushort ht, int position, ulong word) where T : struct
        {
            int hash = Hash<T>(word);
            ref ushort slot = ref Unsafe.Add(ref ht, (nint)(uint)hash);
            int previous = slot;
            slot = unchecked((ushort)position);
            // An empty slot denotes byte zero. Ordered probes in a short input
            // always point strictly backwards. Otherwise recover the most recent
            // position with these low 16 bits, possibly the probe itself.
            if (FitsWindow<T>())
                return previous;
            return position - ((position - previous) & Mask);
        }

        /// <summary>Checks four input bytes and rejects a zero distance after a window wrap.</summary>
        /// <typeparam name="T">The compile-time match profile.</typeparam>
        /// <param name="source">The first byte of the input.</param>
        /// <param name="position">The current probe position.</param>
        /// <param name="candidate">An in-range position no later than the probe.</param>
        /// <param name="word">The probe bytes in little-endian order.</param>
        /// <returns>True for a matching prefix at a positive distance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Matches<T>(ref byte source, int position, int candidate, ulong word) where T : struct =>
            (FitsWindow<T>() || candidate != position) && U32(ref source, candidate) == (uint)word;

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
            System.Diagnostics.Debug.Assert(!FitsWindow<T>() || input.Length <= Mask);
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
                int misses = 0, match;
                // Four independent lookups overlap the dependent history loads. The furthest
                // insertion is at +3. Even the earliest match advances at least four bytes.
                for (int group = 0; group < 4; group++)
                {
                    // Both hashes use at most seven low bytes, so each word supplies two probes.
                    ulong a = U64(ref s, p);
                    int aPos = Probe<T>(ref ht, p, a);
                    ulong b = a >> 8;
                    int bPos = Probe<T>(ref ht, p + 1, b);
                    ulong c = U64(ref s, p + 2);
                    int cPos = Probe<T>(ref ht, p + 2, c);
                    ulong d = c >> 8;
                    int dPos = Probe<T>(ref ht, p + 3, d);
                    if (Matches<T>(ref s, p, aPos, a))
                    {
                        match = aPos;
                        goto Found;
                    }
                    if (Matches<T>(ref s, p + 1, bPos, b))
                    {
                        match = bPos;
                        p++;
                        goto Found;
                    }
                    if (Matches<T>(ref s, p + 2, cPos, c))
                    {
                        match = cPos;
                        p += 2;
                        goto Found;
                    }
                    if (Matches<T>(ref s, p + 3, dPos, d))
                    {
                        match = dPos;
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
                    match = Probe<T>(ref ht, p, word);
                    if (Matches<T>(ref s, p, match, word))
                        break;
                    int skip = (narrow || typeof(T) == typeof(CompactProfile)) ? (misses++ >> 4) | 1 : 1 + ((misses++ >> 4) << 2);
                    if (skip > stop - p)
                        goto Finish;
                    p += skip;
                }

            Found:
                int distance = p - match;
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
