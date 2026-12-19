#if NET8_0_OR_GREATER
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Lookup tables for the eight short JSON escapes and the lanes left after removing their backslashes.</summary>
    private static class Utf8EscapeTables
    {
        internal static readonly byte[] Simple = BuildSimple();
        internal static readonly ulong[] Retained = BuildRetained();

        /// <summary>Maps a simple escape to its UTF-8 byte as in yyjson's copy_escape.</summary>
        /// <returns>Zero marks all other bytes, including the Unicode escape introducer.</returns>
        private static byte[] BuildSimple()
        {
            var map = new byte[256];
            map['"'] = (byte)'"';
            map['\\'] = (byte)'\\';
            map['/'] = (byte)'/';
            map['b'] = (byte)'\b';
            map['t'] = (byte)'\t';
            map['n'] = (byte)'\n';
            map['r'] = (byte)'\r';
            map['f'] = (byte)'\f';
            return map;
        }

        /// <summary>Compacts each group of eight bytes in source order.</summary>
        /// <returns>One shuffle per mask of escape introducers to remove.</returns>
        private static ulong[] BuildRetained()
        {
            var table = new ulong[256];
            for (int mask = 0; mask < table.Length; mask++)
            {
                int shift = 0;
                for (int lane = 0; lane < 8; lane++)
                {
                    if ((mask & (1 << lane)) != 0)
                        continue;
                    table[mask] |= (ulong)lane << shift;
                    shift += 8;
                }
            }
            return table;
        }
    }

    /// <summary>Decodes a fresh strict UTF-8 string without changing the cursor or public scratch on a miss.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <param name="source">The remaining input after the opening quote.</param>
    /// <param name="first">The first backslash, within the local window.</param>
    /// <returns>The validated string, or null to resume the full escape reader.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string? TryReadFreshEscapes<TOptions>(ReadOnlySpan<byte> source, int first)
        where TOptions : struct, ILuminPackOptions
    {
        Span<byte> local = stackalloc byte[512];
        source.Slice(0, first).CopyTo(local);
        int offset = first;
        int count = first;
        var status = DecodeEscapedBlocks(source, local, ref offset, ref count);
        if (status == OperationStatus.Done)
            return FinishFreshEscapes<TOptions>(local.Slice(0, count), offset);
        if (status != OperationStatus.DestinationTooSmall || source.Length <= local.Length)
            return null;

        // A large surrounding document must not dictate the size of a speculative lease.
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Min(source.Length, 131072));
        try
        {
            local.Slice(0, count).CopyTo(rented);
            if (DecodeEscapedBlocks(source, rented, ref offset, ref count) != OperationStatus.Done)
                return null;
            return FinishFreshEscapes<TOptions>(rented.AsSpan(0, count), offset);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Checks UTF-8 and publishes exactly the decoded bytes after a complete token.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <param name="bytes">The private decoded bytes.</param>
    /// <param name="rawLength">The distance from the content start to the closing quote.</param>
    /// <returns>The validated managed string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string FinishFreshEscapes<TOptions>(scoped ReadOnlySpan<byte> bytes, int rawLength)
        where TOptions : struct, ILuminPackOptions
    {
        // Every replacement encodes a complete scalar and consumes ASCII. Validation of the result
        // checks precisely the same multibyte sequences as validation of the raw token.
        string text;
        if ((uint)(bytes.Length - 33) <= 512 - 33)
            text = System.Text.Ascii.IsValid(bytes) ? CreateUtf8String(bytes) : DecodeStrictUtf8(bytes);
        else
        {
            default(TOptions).ValidateJsonUtf8(bytes);
            text = CreateUtf8String(bytes);
        }
        AdvanceFromPosition(Position, rawLength + 1);
        bytes.CopyTo(EnsureUtf8StringScratch(rawLength));
        return text;
    }

    /// <summary>Looks up sixteen escape bytes in one native shuffle lane.</summary>
    /// <param name="table">The sixteen source bytes.</param>
    /// <param name="indices">One index from zero through fifteen per result byte.</param>
    /// <returns>The selected bytes in output order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> ShuffleEscapes(Vector128<byte> table, Vector128<byte> indices) =>
        Ssse3.IsSupported ? Ssse3.Shuffle(table, indices) : AdvSimd.Arm64.VectorTableLookup(table, indices);

    /// <summary>Scans for the closing quote while compacting validated escapes into private storage.</summary>
    /// <param name="source">The remaining input after the opening quote.</param>
    /// <param name="destination">Private storage for decoded bytes and any temporary shuffle padding.</param>
    /// <param name="offset">The first unconsumed byte, or the closing quote on success.</param>
    /// <param name="count">The exact decoded prefix length.</param>
    /// <returns>Done at the closing quote, DestinationTooSmall at a window boundary or InvalidData for the full reader.</returns>
    private static OperationStatus DecodeEscapedBlocks(ReadOnlySpan<byte> source, Span<byte> destination,
        ref int offset, ref int count)
    {
        ref byte input = ref MemoryMarshal.GetReference(source);
        ref byte output = ref MemoryMarshal.GetReference(destination);
        int read = offset;
        int written = count;
        int limit = Math.Min(source.Length, destination.Length);
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Utf8EscapeTables.Retained);
    Blocks:
        // Written never exceeds read. A full input block proves room for both private stores.
        while (read <= limit - 16)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)read);
            uint slashes = Utf8LaneMask(Vector128.Equals(block, Vector128.Create((byte)'\\')));
            uint stops = Utf8LaneMask(Vector128.Equals(block, Vector128.Create((byte)'"')) |
                Vector128.LessThan(block, Vector128.Create((byte)32)));
            if (slashes == 0)
            {
                block.StoreUnsafe(ref output, (nuint)written);
                if (stops != 0)
                {
                    int stop = BitOperations.TrailingZeroCount(stops);
                    read += stop;
                    written += stop;
                    goto Quote;
                }
                read += 16;
                written += 16;
                continue;
            }

            // Use the run parity calculation from RemoveEscapedQuotes. Retry an unpaired lane
            // 15 in the next block so that no block starts inside an escape.
            const uint odd = 0xaaaa;
            uint starts = (unchecked(((slashes << 1) | odd) - slashes) ^ odd) & slashes;
            uint escaped = starts << 1;
            uint ends = stops & ~escaped;

            // (c + ((c + 2) >> 3)) & 15 gives the eight tags distinct slots.
            // Adjacent bytes cannot affect those four bits. Fill unused slots with '/'
            // (which hashes to slot 5) and compare the entire byte to reject collisions.
            var key = (block + Vector128.ShiftRightLogical((block + Vector128.Create((byte)2)).AsUInt16(), 3).AsByte()) &
                Vector128.Create((byte)15);
            var tags = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference("r/tf//\"\\////n/b/"u8));
            var expected = ShuffleEscapes(tags, key);
            uint invalid = escaped & ~Utf8LaneMask(Vector128.Equals(expected, block));
            // Check only lanes before the first terminator. A pending escape at bit 16
            // belongs to the next block.
            uint beforeEnd = unchecked(ends - 1) & ~ends & 0xffff;
            if ((invalid & beforeEnd) != 0)
                break;

            var values = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference("\r\0\t\f\0/\"\\\0\0\0\0\n\0\b\0"u8));
            var broadcast = ShuffleEscapes(Vector128.Create((ushort)escaped).AsByte(),
                Vector128.Create(0UL, 0x0101010101010101UL).AsByte());
            var bits = Vector128.Create(0x8040201008040201UL).AsByte();
            var decoded = Vector128.ConditionalSelect(Vector128.Equals(broadcast & bits, bits), ShuffleEscapes(values, key), block);
            uint left = starts & 255;
            var order = Vector128.Create(Unsafe.Add(ref table, left), Unsafe.Add(ref table, starts >> 8) | 0x0808080808080808UL);
            var packed = ShuffleEscapes(decoded, order.AsByte());
            packed.GetLower().StoreUnsafe(ref output, (nuint)written);
            packed.GetUpper().StoreUnsafe(ref output, (nuint)(written + 8 - BitOperations.PopCount(left)));
            if (ends != 0)
            {
                int length = BitOperations.TrailingZeroCount(ends);
                read += length;
                written += length - BitOperations.PopCount(starts & ((1u << length) - 1));
                goto Quote;
            }
            read += 16 - (int)(starts >> 15);
            written += 16 - BitOperations.PopCount(starts);
        }

        while (read < limit)
        {
            byte value = Unsafe.Add(ref input, read);
            if (value == '"')
                goto Quote;
            if (value == '\\')
            {
                if (read > limit - 2)
                    break;
                byte tag = Unsafe.Add(ref input, read + 1);
                value = Utf8EscapeTables.Simple[tag];
                if (value == 0)
                {
                    if (tag != 'u')
                        return OperationStatus.InvalidData;
                    goto Unicode;
                }
                read++;
            }
            else if (value < 32)
                return OperationStatus.InvalidData;
            Unsafe.Add(ref output, written++) = value;
            read++;
        }

    More:
        offset = read;
        count = written;
        return OperationStatus.DestinationTooSmall;

    Unicode:
        // Follow yyjson's read_uni_esc through adjacent escapes. Keep a split
        // surrogate pair at its first backslash until the whole pair fits.
        do
        {
            if (read > limit - 6)
                goto More;
            ref byte digits = ref Unsafe.Add(ref input, read + 2);
            // Keep the two-digit shortcut for ASCII \u00XX escapes.
            if (Unsafe.ReadUnaligned<ushort>(ref digits) == 0x3030)
            {
                int high = HexDigits.Values[Unsafe.Add(ref digits, 2)];
                int low = HexDigits.Values[Unsafe.Add(ref digits, 3)];
                if (high <= 7 && low <= 15)
                {
                    Unsafe.Add(ref output, written++) = (byte)((high << 4) | low);
                    read += 6;
                    goto Blocks;
                }
            }

            int scalar = ReadEscapeHex(ref digits);
            if (scalar < 0)
                return OperationStatus.InvalidData;
            if ((uint)(scalar - 0xD800) < 0x800u)
            {
                if (read > limit - 12)
                    goto More;
                if (scalar >= 0xDC00 || source[read + 6] != '\\' || source[read + 7] != 'u')
                    return OperationStatus.InvalidData;
                int low = ReadEscapeHex(ref Unsafe.Add(ref input, read + 8));
                if ((uint)(low - 0xDC00) > 0x3ffu)
                    return OperationStatus.InvalidData;
                scalar = 0x10000 + ((scalar - 0xD800) << 10) + (low - 0xDC00);
                read += 6;
            }
            WriteUtf8Scalar(destination, ref written, scalar);
            read += 6;
        } while (read <= limit - 2 && source[read] == '\\' && source[read + 1] == 'u');
        goto Blocks;

    Quote:
        offset = read;
        count = written;
        return Unsafe.Add(ref input, read) == '"' ? OperationStatus.Done : OperationStatus.InvalidData;
    }
}
#endif
