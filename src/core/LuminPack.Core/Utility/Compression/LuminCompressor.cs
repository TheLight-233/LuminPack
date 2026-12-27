// LUM2 uses a per-thread, uncleared table of 16-bit positions and a 64 KiB window.
// A modular distance is validated before reading a stale candidate. Matching keeps
// skip acceleration, backward extension and one-step lazy evaluation.
//
// Frame: "LUM2", original length (Int32 LE), then sequences.
// Each sequence has a token (literal length in the high nibble, match length minus
// four in the low nibble), optional literal-length extension, literals, a UInt16 LE
// distance and an optional match-length extension. A saturated nibble adds a
// byte extension (0..254), or 255 followed by a canonical base-128 remainder.
// The last sequence has literals only.
// Empty input has only the eight-byte header. Earlier LUMZ frames are rejected.

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;

#if NET6_0_OR_GREATER
using System.Numerics;
#endif

#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Utility;

/// <summary>
/// Compresses LuminPack data with LUM3 Turbo by default and reads both LUM2 and LUM3.
/// </summary>
public static partial class LuminCompressor
{
    private const uint Magic = 0x324D554C; // "LUM2" LE
    private const int HeaderSize = 8;
    private const int OffsetBytes = 2;           // 16-bit offset → 64 KB window
    private const int MinMatch = 4;
    private const int LastLiterals = 5;
    private const int MatchGuard = 12;

    private const int MinimumMatchInput = MinMatch + LastLiterals + MatchGuard;
    private const int StackCompressionLimit = 32;

    private const int SkipShift = 5;
    private const uint InitialSkip = 1u << SkipShift;
    private const int SecondaryTableBits = 12;
    // Shift the five-byte multiplier once. The upper three bytes of every
    // little-endian input word fall out of the product modulo 2^64.
    private const ulong HashMul5 = 889523592379UL << 24;
    private const uint HashMul4 = 2654435761u;

    /// <summary>Hashes the first five bytes of a complete word inside the match guard.</summary>
    /// <param name="word">The input word starting at the probe position.</param>
    /// <param name="shift">The shift for a 32-bit hash with the same table size.</param>
    /// <returns>The primary position slot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int H5(ulong word, int shift) => (int)(unchecked(word * HashMul5) >> (shift + 32));

    /// <summary>Publishes a position and reconstructs the previous slot's modular distance.</summary>
    /// <param name="table">The first entry of the current thread's position table.</param>
    /// <param name="hash">A slot in the active portion of the table.</param>
    /// <param name="position">The current input position.</param>
    /// <returns>The modular distance, which must be checked against the preceding input.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int UpdatePosition(ref ushort table, int hash, int position)
    {
        ushort previous = Unsafe.Add(ref table, (nint)(uint)hash);
        Unsafe.Add(ref table, (nint)(uint)hash) = unchecked((ushort)position);
        return unchecked((ushort)(position - previous));
    }

    /// <summary>Checks a table hit before reading the earlier four-byte prefix.</summary>
    /// <param name="input">The current probe position.</param>
    /// <param name="word">The four bytes required for a match.</param>
    /// <param name="position">The number of input bytes preceding the probe.</param>
    /// <param name="distance">The modular distance from a possibly stale slot.</param>
    /// <returns>Whether the candidate is in range and matches the prefix.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchesPrefix(ref byte input, uint word, int position, int distance)
        => (uint)(distance - 1) < (uint)position
            && ReadU32(ref Unsafe.Subtract(ref input, (nint)(uint)distance)) == word;

    // ──────────────────────────────────────────────────────────────
    //  Per-thread hash table — reused across calls, never re-zeroed
    // ──────────────────────────────────────────────────────────────
    //  Entries store the low 16 bits of source positions (0-based).
    //  A candidate is reconstructed relative to the current position, so
    //  inputs larger than 64 KiB keep using the immediately preceding window.
    //
    //  Stale entries from previous calls are safe because:
    //    (a) modular distance + current-position checks — reject any
    //        candidate that is not a valid prior position within the window
    //    (b) ReadU32(candidate) == (uint)word         — 4-byte confirm
    //  Both are checked (in that order — dist BEFORE ReadU32) so no
    //  out-of-bounds read ever occurs.
    [ThreadStatic]
    private static ushort[]? _ht;

    /// <summary>Maximum compressed-output size for a given uncompressed length.</summary>
    /// <param name="sourceLength">The source length used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetMaxCompressedSize(int sourceLength)
        => GetMaxCompressedSize(sourceLength, LuminCompression.Turbo);

    /// <summary>Returns the full scratch capacity for the selected writer.</summary>
    /// <param name="sourceLength">The uncompressed byte count.</param>
    /// <param name="profile">The selected compression writer.</param>
    /// <returns>The required destination capacity in bytes.</returns>
    public static int GetMaxCompressedSize(int sourceLength, LuminCompression profile)
    {
        if (profile > LuminCompression.Compact)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(profile));
        if (profile != LuminCompression.Lum2)
        {
            if ((uint)sourceLength > int.MaxValue - Lum3.Header)
                ThrowSourceTooLarge();
            return sourceLength + Lum3.Header;
        }
        if (sourceLength == 0)
            return HeaderSize;
        // A two-byte literal extension needs at least 270 literals. Longer
        // extensions grow logarithmically; matches pay for their own framing.
        // One extra byte per 128 input bytes plus terminal headroom bounds both.
        const int MaxSourceLength = 2_130_836_464;
        if ((uint)sourceLength > MaxSourceLength)
            ThrowSourceTooLarge();
        return HeaderSize + sourceLength + (sourceLength >> 7) + 16;
    }

    /// <summary>Original uncompressed size stored in a LuminZ header.</summary>
    /// <param name="compressed">The compressed used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    public static int GetDecompressedSize(ReadOnlySpan<byte> compressed)
        => GetDecompressedSize(compressed, automaticAllocation: false);

    /// <summary>Validates a frame before a library-owned destination can be allocated or grown.</summary>
    /// <param name="compressed">The complete input frame.</param>
    /// <returns>The checked decoded size.</returns>
    internal static int GetAutomaticDecompressedSize(ReadOnlySpan<byte> compressed)
        => GetDecompressedSize(compressed, automaticAllocation: true);

    /// <summary>Reads the declared output size and validates it for the destination's ownership policy.</summary>
    /// <param name="compressed">The complete input frame.</param>
    /// <param name="automaticAllocation">Whether the library owns the output sizing decision.</param>
    /// <returns>The declared decoded size.</returns>
    private static int GetDecompressedSize(ReadOnlySpan<byte> compressed, bool automaticAllocation)
    {
        if (Lum3.IsFrame(compressed))
            return Lum3.Inspect(compressed, automaticAllocation);
        if (compressed.Length < HeaderSize)
            ThrowInvalidData();
        ref byte p = ref MemoryMarshal.GetReference(compressed);
        if (Unsafe.ReadUnaligned<uint>(ref p) != Magic)
            ThrowInvalidData();
        int len = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref p, (nint)(uint)4));
        if (len < 0)
            ThrowInvalidData();
        ValidateDeclaredOutputSize(compressed, len, automaticAllocation);
        return len;
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="source">The input data to process.</param>
    /// <returns>The result of the operation.</returns>
    public static byte[] Compress(ReadOnlySpan<byte> source)
        => Compress(source, LuminCompression.Turbo);

    /// <summary>Compresses a block into an independently owned frame with the selected writer.</summary>
    /// <param name="source">The input to process.</param>
    /// <param name="profile">The selected compression writer.</param>
    /// <returns>An independently owned frame.</returns>
    public static byte[] Compress(ReadOnlySpan<byte> source, LuminCompression profile)
    {
        // Below the match threshold, a nonempty frame needs only its final token and at most one length byte.
        if (profile == LuminCompression.Lum2 && source.Length < Math.Min(MinimumMatchInput, 15 + byte.MaxValue))
            return CompressLiteralFrame(source);

        int maxLen = GetMaxCompressedSize(source.Length, profile);
        if (source.Length <= StackCompressionLimit)
            return CompressToSmallArray(source, profile);
        byte[] tmp = ArrayPool<byte>.Shared.Rent(maxLen);
        try
        {
            int written = Compress(source, tmp.AsSpan(0, maxLen), profile);
#if NET6_0_OR_GREATER
            var arr = GC.AllocateUninitializedArray<byte>(written);
            LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(arr.AsSpan()), ref MemoryMarshal.GetReference(tmp.AsSpan()), (uint)written);
            return arr;
#else
            var result = new byte[written];
            LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(result.AsSpan()), ref MemoryMarshal.GetReference(tmp.AsSpan()), (uint)written);
            return result;
#endif
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tmp);
        }
    }

    /// <summary>Compresses a small matchable input using a bounded stack buffer.</summary>
    /// <param name="source">The complete input whose length is already bounded.</param>
    /// <param name="profile">The selected writer.</param>
    /// <returns>The independently owned frame at its exact compressed length.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
#if NET6_0_OR_GREATER
    [SkipLocalsInit]
#endif
    private static byte[] CompressToSmallArray(ReadOnlySpan<byte> source, LuminCompression profile)
    {
        Span<byte> scratch = stackalloc byte[GetMaxCompressedSize(StackCompressionLimit, profile)];
        int written = Compress(source, scratch, profile);
#if NET6_0_OR_GREATER
        var result = GC.AllocateUninitializedArray<byte>(written);
#else
        var result = new byte[written];
#endif
        LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(result.AsSpan()), ref MemoryMarshal.GetReference(scratch), (uint)written);
        return result;
    }

    /// <summary>Restores the uncompressed bytes from a LuminPack compression frame.</summary>
    /// <param name="source">The input data to process.</param>
    /// <returns>The result of the operation.</returns>
    public static byte[] Decompress(ReadOnlySpan<byte> source)
    {
        int origLen = GetAutomaticDecompressedSize(source);
        if (origLen == 0)
            return Array.Empty<byte>();
#if NET6_0_OR_GREATER
        var result = GC.AllocateUninitializedArray<byte>(origLen);
#else
        var result = new byte[origLen];
#endif
        Decompress(source, result);
        return result;
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <returns>The result of the operation.</returns>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination)
        => Compress(source, destination, LuminCompression.Turbo);

    /// <summary>Compresses a block into disjoint caller-owned storage with the selected writer.</summary>
    /// <param name="source">The input to process.</param>
    /// <param name="destination">The storage receiving the result.</param>
    /// <param name="profile">The selected compression writer.</param>
    /// <returns>The number of bytes written.</returns>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination, LuminCompression profile)
    {
        if (destination.Length < GetMaxCompressedSize(source.Length, profile))
            ThrowInsufficientBuffer();
        if (source.Overlaps(destination))
            LuminPackExceptionHelper.ThrowArgumentException("Compression requires disjoint buffers.", nameof(destination));
        if (profile != LuminCompression.Lum2)
            return Lum3.Compress(source, destination, profile);

        if (source.IsEmpty)
        {
            ref byte d = ref MemoryMarshal.GetReference(destination);
            WriteHeader(ref d, 0);
            return HeaderSize;
        }

        ref byte src = ref MemoryMarshal.GetReference(source);
        ref byte dst = ref MemoryMarshal.GetReference(destination);
        WriteHeader(ref dst, source.Length);
        int bodyLen = CompressCore(ref src, source.Length, ref Unsafe.Add(ref dst, (nint)(uint)HeaderSize));
        return HeaderSize + bodyLen;
    }

    /// <summary>Restores the uncompressed bytes from a LuminPack compression frame.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <returns>The result of the operation.</returns>
    public static int Decompress(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (Lum3.IsFrame(source))
            return Lum3.Decompress(source, destination);
        if (source.Length < HeaderSize)
            ThrowInvalidData();
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref byte dst = ref MemoryMarshal.GetReference(destination);
        if (Unsafe.ReadUnaligned<uint>(ref src) != Magic)
            ThrowInvalidData();
        int origLen = Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref src, (nint)(uint)4));
        if (origLen < 0)
            ThrowInvalidData();
        if (origLen == 0)
        {
            ValidateEmptyFrame(source.Length);
            return 0;
        }
        if (destination.Length < origLen)
            ThrowInsufficientBuffer();
        return DecompressCore(ref Unsafe.Add(ref src, (nint)(uint)HeaderSize), source.Length - HeaderSize, ref dst, origLen);
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <returns>The result of the operation.</returns>
    public static int Compress(LuminBufferWriter source, LuminBufferWriter destination)
        => Compress(source, destination, LuminCompression.Turbo);

    /// <summary>Compresses into a buffer writer, staging input when both writers are identical.</summary>
    /// <param name="source">The input to process.</param>
    /// <param name="destination">The storage receiving the result.</param>
    /// <param name="profile">The selected compression writer.</param>
    /// <returns>The number of bytes written.</returns>
    public static int Compress(LuminBufferWriter source, LuminBufferWriter destination, LuminCompression profile)
    {
        ReadOnlySpan<byte> srcSpan = source.GetSpan();
        int needed = GetMaxCompressedSize(srcSpan.Length, profile);

        // EnsureCapacity and the output write both invalidate/corrupt srcSpan
        // when source and destination are the same unmanaged buffer.
        if (ReferenceEquals(source, destination))
            return CompressAliased(source, srcSpan, needed, profile);

        destination.EnsureCapacity(needed);
        int written = Compress(srcSpan, destination.GetFullSpan(), profile);
        destination.SetWrittenCount(written);
        return written;
    }

    /// <summary>Restores the uncompressed bytes from a LuminPack compression frame.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <returns>The result of the operation.</returns>
    public static int Decompress(LuminBufferWriter source, LuminBufferWriter destination)
    {
        ReadOnlySpan<byte> srcSpan = source.GetSpan();
        int origLen = GetAutomaticDecompressedSize(srcSpan);
        if (origLen == 0)
        {
            destination.SetWrittenCount(0);
            return 0;
        }

        if (ReferenceEquals(source, destination))
            return DecompressAliased(source, srcSpan, origLen);

        destination.EnsureCapacity(origLen);
        int written = Decompress(srcSpan, destination.GetFullSpan());
        destination.SetWrittenCount(written);
        return written;
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="buffer">The buffer used by this operation.</param>
    /// <param name="source">The input data to process.</param>
    /// <param name="maxLength">The max length used by this operation.</param>
    /// <param name="profile">The selected writer.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CompressAliased(
        LuminBufferWriter buffer,
        ReadOnlySpan<byte> source,
        int maxLength, LuminCompression profile)
    {
        byte[] temp = ArrayPool<byte>.Shared.Rent(maxLength);
        try
        {
            int written = Compress(source, temp.AsSpan(0, maxLength), profile);
            buffer.EnsureCapacity(written);
            temp.AsSpan(0, written).CopyTo(buffer.GetFullSpan());
            buffer.SetWrittenCount(written);
            return written;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(temp);
        }
    }

    /// <summary>Restores the uncompressed bytes from a LuminPack compression frame.</summary>
    /// <param name="buffer">The buffer used by this operation.</param>
    /// <param name="source">The input data to process.</param>
    /// <param name="decompressedLength">The decompressed length used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DecompressAliased(
        LuminBufferWriter buffer,
        ReadOnlySpan<byte> source,
        int decompressedLength)
    {
        byte[] temp = ArrayPool<byte>.Shared.Rent(decompressedLength);
        try
        {
            int written = Decompress(source, temp.AsSpan(0, decompressedLength));
            buffer.EnsureCapacity(written);
            temp.AsSpan(0, written).CopyTo(buffer.GetFullSpan());
            buffer.SetWrittenCount(written);
            return written;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(temp);
        }
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="writer">The writer receiving the output data.</param>
    public static void CompressAndWriteTo(ReadOnlySpan<byte> source, ref LuminPackWriter writer)
    {
        if (source.IsEmpty)
            return;
        int maxLen = GetMaxCompressedSize(source.Length);
        byte[] rent = ArrayPool<byte>.Shared.Rent(maxLen);
        try
        {
            int compLen = Compress(source, rent.AsSpan(0, maxLen));
            writer.EnsureAdditionalCapacity(compLen);
            ref byte p = ref LuminPackMarshal.GetArrayDataReference(rent);
            LuminPackMarshal.CopyBlockUnaligned(ref writer.CurrentReference, ref p, (uint)compLen);
            writer.Advance(compLen);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rent);
        }
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="src">The input data to process.</param>
    /// <param name="srcLen">The src len used by this operation.</param>
    /// <param name="dst">The destination receiving the result.</param>
    /// <returns>The result of the operation.</returns>
    private static int CompressCore(ref byte src, int srcLen, ref byte dst)
    {
        if (srcLen < MinimumMatchInput)
            return (int)Unsafe.ByteOffset(ref dst, ref WriteLastLiterals(ref dst, ref src, srcLen));

        // ── Compute optimal table size ────────────────────────────
        // tableBits = ceil(log2(srcLen)), clamped [8, 15].
        // srcLen=2143 → tableBits=12 → 4096 entries × 2B = 8 KB (L1 hot).
#if NET6_0_OR_GREATER
        int tableBits = 32 - BitOperations.LeadingZeroCount((uint)((srcLen - 1) | 1));
#else
        int tableBits = 8;
        for (int _v = (srcLen - 1) | 1; _v >= (1 << tableBits); tableBits++) { }
#endif
        if (tableBits < 8)
            tableBits = 8;
        if (tableBits > 15)
            tableBits = 15;
        int tableSize = 1 << tableBits;
        int hashShift = 32 - tableBits;

        // ── Reuse or allocate the per-thread table ────────────────
        // A zero-initialized slot can suggest a real match at position zero.
        // All subsequent calls: no init, immediate reuse.
        // Stale entries are handled correctly by the inner loop's dist + confirm checks.
        var htArr = _ht;
        if (htArr == null || htArr.Length < tableSize)
            _ht = htArr = new ushort[tableSize];
        // ⚠ NO zero-init here — see class-level comment for safety proof.

        ref ushort ht = ref Unsafe.As<byte, ushort>(ref LuminPackMarshal.GetArrayDataReference(htArr));
        return CompressInner(ref src, srcLen, ref dst, ref ht, hashShift);
    }

    /// <summary>Compresses the input using the LuminPack compression format.</summary>
    /// <param name="src">The input data to process.</param>
    /// <param name="srcLen">The src len used by this operation.</param>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="ht">The ht used by this operation.</param>
    /// <param name="hashShift">The hash shift used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(LuminPackJit.Optimized)]
    private static int CompressInner(ref byte src, int srcLen, ref byte dst, ref ushort ht, int hashShift)
    {
        ref byte ip = ref src;
        ref byte srcEnd = ref Unsafe.Add(ref src, unchecked((nint)(uint)(srcLen)));
        ref byte op = ref dst;
        ref byte anchor = ref src;
        ref byte matchLimit = ref Unsafe.Subtract(ref srcEnd, (nint)(uint)MatchGuard);
        ref byte extLimit = ref Unsafe.Subtract(ref srcEnd, (nint)(uint)LastLiterals);

        // The guard covers a full word at every probe, including the lazy and
        // boundary probes. Only the low five bytes contribute to the primary hash.
        Unsafe.Add(ref ht, (nint)(uint)H5(ReadU64(ref ip), hashShift)) = 0;
        ip = ref Unsafe.Add(ref ip, (nint)(uint)1);

        // Limit extra probes to larger tables and the first 32 misses at unit stride.
        uint secondaryLimit = hashShift <= 32 - SecondaryTableBits ? 2 * InitialSkip : 0;

        while (true)
        {
            uint skip = InitialSkip;
            int distance;
            for (; ; )
            {
                ulong word = ReadU64(ref ip);
                int currentPosition = (int)Unsafe.ByteOffset(ref src, ref ip);
                distance = UpdatePosition(ref ht, H5(word, hashShift), currentPosition);
                if (MatchesPrefix(ref ip, (uint)word, currentPosition, distance))
                    break;

                if (skip < secondaryLimit)
                {
                    int hash = (int)(unchecked((uint)word * HashMul4) >> hashShift);
                    distance = UpdatePosition(ref ht, hash, currentPosition);
                    if (MatchesPrefix(ref ip, (uint)word, currentPosition, distance))
                        break;
                }

                ip = ref Unsafe.Add(ref ip, (nint)(uint)(skip >> SkipShift));
                skip++;
                if (!Unsafe.IsAddressLessThan(ref ip, ref matchLimit))
                    goto EMIT_LAST;
            }
            ref byte candidate = ref Unsafe.Subtract(ref ip, (nint)(uint)distance);

            // Check both bounds together, then guard the preceding-byte loads.
            while ((Unsafe.IsAddressGreaterThan(ref ip, ref anchor)
                & Unsafe.IsAddressGreaterThan(ref candidate, ref src))
                && Unsafe.Subtract(ref ip, (nint)(uint)1) == Unsafe.Subtract(ref candidate, (nint)(uint)1))
            {
                ip = ref Unsafe.Subtract(ref ip, (nint)(uint)1);
                candidate = ref Unsafe.Subtract(ref candidate, (nint)(uint)1);
            }

            int matchLen = MinMatch + ExtendMatchPrefix(
                ref Unsafe.Add(ref ip, (nint)(uint)MinMatch),
                ref Unsafe.Add(ref candidate, (nint)(uint)MinMatch),
                ref extLimit);

            // ── Lazy evaluation (single-step) ─────────────────────────
            //  Before committing to the match at `ip`, probe ip+1.
            //  If that position yields a strictly longer match, pay one
            //  extra literal byte and use the better match instead.
            //
            //  Hash management:
            //    • ip's slot was already written at the top of the for-loop.
            //    • We eagerly write lip's slot here (read-before-write as usual).
            //      If we don't use the lazy match the slot is still a useful future hint.
            {
                ref byte lip = ref Unsafe.Add(ref ip, (nint)(uint)1);
                if (Unsafe.IsAddressLessThan(ref lip, ref matchLimit))
                {
                    ulong lazyWord = ReadU64(ref lip);
                    int lazyPosition = (int)Unsafe.ByteOffset(ref src, ref lip);
                    int lazyDistance = UpdatePosition(ref ht, H5(lazyWord, hashShift), lazyPosition);

                    if ((uint)(lazyDistance - 1) < (uint)lazyPosition)
                    {
                        ref byte lcand = ref Unsafe.Subtract(ref lip, (nint)(uint)lazyDistance);
                        // The tail window includes the first mismatch at ip + matchLen.
                        // This also rejects the same distance without a separate branch.
                        // If the match reached extLimit, the length check rejects it.
                        if ((nint)Unsafe.ByteOffset(ref lip, ref extLimit) > matchLen
                            && (ReadU32(ref lcand) == (uint)lazyWord
                                & ReadU32(ref Unsafe.Add(ref lip, (nint)(uint)(matchLen - 3)))
                                    == ReadU32(ref Unsafe.Add(ref lcand, (nint)(uint)(matchLen - 3)))))
                        {
                            int lazyLen = MinMatch + ExtendMatchPrefix(
                                ref Unsafe.Add(ref lip, (nint)(uint)MinMatch),
                                ref Unsafe.Add(ref lcand, (nint)(uint)MinMatch),
                                ref extLimit);
                            if (lazyLen > matchLen)
                            {
                                // The lazy match wins: treat `ip` as one more literal,
                                // shift the match start forward by 1.
                                ip = ref lip;
                                candidate = ref lcand;
                                matchLen = lazyLen;
                                // Re-run backward extension from the new (lazy) ip.
                                int backwardLength = 0;
                                while ((Unsafe.IsAddressGreaterThan(ref ip, ref anchor)
                                    & Unsafe.IsAddressGreaterThan(ref candidate, ref src))
                                    && Unsafe.Subtract(ref ip, (nint)(uint)1) == Unsafe.Subtract(ref candidate, (nint)(uint)1))
                                {
                                    ip = ref Unsafe.Subtract(ref ip, (nint)(uint)1);
                                    candidate = ref Unsafe.Subtract(ref candidate, (nint)(uint)1);
                                    backwardLength++;
                                }
                                matchLen += backwardLength;
                            }
                        }
                    }
                }
            }

            int litLen = (int)Unsafe.ByteOffset(ref anchor, ref ip);
            int matchOff = (int)Unsafe.ByteOffset(ref candidate, ref ip);
            int matchNib = matchLen - MinMatch;

            // Pack the distance and optional single-byte extension in one store.
            // MatchGuard covers the input word. Even with no literals the
            // distance, final token and LastLiterals cover eight output bytes.
            // The next sequence overwrites any unused high bytes of packed.
            if (BitConverter.IsLittleEndian && litLen <= 8 && matchNib < 15 + byte.MaxValue)
            {
                op = (byte)((litLen << 4) | Math.Min(matchNib, 15));
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref op, 1), ref anchor, 8);
                int packed = matchOff | ((matchNib - 15) << 16);
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref op, 1 + litLen), packed);
                op = ref Unsafe.Add(ref op, 1 + litLen + OffsetBytes + (matchNib >= 15 ? 1 : 0));
            }
            else
            {
                op = ref WriteLongSequence(ref op, ref anchor, litLen, matchNib, matchOff);
            }

            ip = ref Unsafe.Add(ref ip, unchecked((nint)(uint)(matchLen)));
            anchor = ref ip;

            if (!Unsafe.IsAddressLessThan(ref ip, ref matchLimit))
                goto EMIT_LAST;

            // Refresh boundary positions ip-2 and ip-1.
            // Do NOT refresh ip itself — it is written at the top of the next for-loop.
            int boundary = (int)Unsafe.ByteOffset(ref src, ref ip);
            ulong keys = ReadU64(ref Unsafe.Subtract(ref ip, (nint)(uint)2));
            Unsafe.Add(ref ht, (nint)(uint)H5(keys, hashShift)) = unchecked((ushort)(boundary - 2));
            Unsafe.Add(ref ht, (nint)(uint)H5(keys >> 8, hashShift)) = unchecked((ushort)(boundary - 1));
        }

    EMIT_LAST:
        op = ref WriteLastLiterals(ref op, ref anchor, (int)Unsafe.ByteOffset(ref anchor, ref srcEnd));
        return (int)Unsafe.ByteOffset(ref dst, ref op);
    }

    /// <summary>Emits a match with general literal and length handling outside the short sequence loop.</summary>
    /// <param name="op">The next token position.</param>
    /// <param name="anchor">The first input literal.</param>
    /// <param name="litLen">The number of literal bytes before the match.</param>
    /// <param name="matchNib">The match length minus the minimum match, before saturation.</param>
    /// <param name="matchOff">The validated backward distance.</param>
    /// <returns>The output position immediately after the sequence.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref byte WriteLongSequence(ref byte op, ref byte anchor, int litLen, int matchNib, int matchOff)
    {
        op = (byte)(((litLen < 15 ? litLen : 15) << 4)
                   | (matchNib < 15 ? matchNib : 15));
        op = ref Unsafe.Add(ref op, (nint)(uint)1);
        if (litLen >= 15)
            op = ref WriteExtendedLength(ref op, litLen - 15);
        // Each fixed copy reaches at most eight bytes beyond the literals.
        // MatchGuard covers the input. The distance, final token and LastLiterals
        // guarantee at least eight more output bytes, all overwritten below.
        if (litLen <= 8)
            LuminPackMarshal.CopyBlockUnaligned(ref op, ref anchor, 8);
        else if (litLen <= 16)
            LuminPackMarshal.CopyBlockUnaligned(ref op, ref anchor, 16);
        else
            LuminPackMarshal.CopyBlockUnaligned(ref op, ref anchor, (uint)litLen);
        op = ref Unsafe.Add(ref op, unchecked((nint)(uint)(litLen)));
        Unsafe.WriteUnaligned(ref op, (ushort)matchOff);
        op = ref Unsafe.Add(ref op, (nint)(uint)OffsetBytes);
        if (matchNib >= 15)
            op = ref WriteExtendedLength(ref op, matchNib - 15);
        return ref op;
    }

    /// <summary>Locates an early mismatch in three words before entering the vector loop or bounded tail.</summary>
    /// <param name="a">The first byte after the confirmed prefix.</param>
    /// <param name="b">The corresponding byte in the earlier candidate.</param>
    /// <param name="limit">The exclusive match limit for the later position.</param>
    /// <returns>The additional equal byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ExtendMatchPrefix(ref byte a, ref byte b, ref byte limit)
    {
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 && Unsafe.ByteOffset(ref a, ref limit) >= 24)
        {
            ulong difference = ReadU64(ref a) ^ ReadU64(ref b);
            if (difference != 0)
                return TrailingZeroBytes(difference);
            difference = ReadU64(ref Unsafe.Add(ref a, 8)) ^ ReadU64(ref Unsafe.Add(ref b, 8));
            if (difference != 0)
                return 8 + TrailingZeroBytes(difference);
            difference = ReadU64(ref Unsafe.Add(ref a, 16)) ^ ReadU64(ref Unsafe.Add(ref b, 16));
            if (difference != 0)
                return 16 + TrailingZeroBytes(difference);
            return 24 + ExtendMatch(ref Unsafe.Add(ref a, 24), ref Unsafe.Add(ref b, 24), ref limit);
        }
#endif
        return ExtendMatch(ref a, ref b, ref limit);
    }

    /// <summary>Writes the common frame signature and uncompressed byte length.</summary>
    /// <param name="destination">The start of a reserved frame.</param>
    /// <param name="length">The original payload length.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteHeader(ref byte destination, int length)
    {
        Unsafe.WriteUnaligned(ref destination, Magic);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, (nint)(uint)4), length);
    }

    /// <summary>Writes a complete frame for an input too short to enter the match loop.</summary>
    /// <param name="source">The bytes to encode as literals.</param>
    /// <returns>The exact compressed frame.</returns>
    private static byte[] CompressLiteralFrame(ReadOnlySpan<byte> source)
    {
        int tokenBytes = source.IsEmpty ? 0 : source.Length < 15 ? 1 : 2;
        byte[] frame = new byte[HeaderSize + tokenBytes + source.Length];
        ref byte destination = ref MemoryMarshal.GetReference(frame.AsSpan());
        WriteHeader(ref destination, source.Length);
        if (!source.IsEmpty)
            WriteLastLiterals(ref Unsafe.Add(ref destination, (nint)(uint)HeaderSize),
                ref MemoryMarshal.GetReference(source), source.Length);
        return frame;
    }

    /// <summary>Writes the closing sequence and returns the next output position.</summary>
    /// <param name="destination">The position of the final token.</param>
    /// <param name="source">The start of the remaining literals.</param>
    /// <param name="length">The remaining literal count.</param>
    /// <returns>The end of the frame.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref byte WriteLastLiterals(ref byte destination, ref byte source, int length)
    {
        destination = (byte)((length < 15 ? length : 15) << 4);
        ref byte output = ref Unsafe.Add(ref destination, (nint)(uint)1);
        if (length >= 15)
            output = ref WriteExtendedLength(ref output, length - 15);
        LuminPackMarshal.CopyBlockUnaligned(ref output, ref source, (uint)length);
        return ref Unsafe.Add(ref output, (nint)(uint)length);
    }

    /// <summary>Writes a short length byte or an escaped canonical base-128 remainder.</summary>
    /// <param name="op">The op used by this operation.</param>
    /// <param name="extraLen">The extra len used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte WriteExtendedLength(ref byte op, int extraLen)
    {
        if (extraLen < 255)
        {
            op = (byte)extraLen;
            return ref Unsafe.Add(ref op, (nint)(uint)1);
        }
        op = 255;
        op = ref Unsafe.Add(ref op, (nint)(uint)1);
        uint remaining = (uint)(extraLen - 255);
        while (remaining >= 128)
        {
            op = (byte)(remaining | 0x80);
            op = ref Unsafe.Add(ref op, (nint)(uint)1);
            remaining >>= 7;
        }
        op = (byte)remaining;
        return ref Unsafe.Add(ref op, (nint)(uint)1);
    }

    /// <summary>Restores the uncompressed bytes from a LuminPack compression frame.</summary>
    /// <param name="src">The input data to process.</param>
    /// <param name="srcLen">The src len used by this operation.</param>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="origLen">The orig len used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    private static int DecompressCore(ref byte src, int srcLen, ref byte dst, int origLen)
    {
        ref byte ip = ref src;
        ref byte srcEnd = ref Unsafe.Add(ref src, unchecked((nint)(uint)(srcLen)));
        ref byte op = ref dst;
        ref byte dstBase = ref dst;
        ref byte dstEnd = ref Unsafe.Add(ref dst, unchecked((nint)(uint)(origLen)));

        while (Unsafe.IsAddressLessThan(ref ip, ref srcEnd))
        {
            byte token = ip;
            ip = ref Unsafe.Add(ref ip, (nint)(uint)1);
            int litLen = token >> 4;
            int matchNib = token & 0x0F;

            // Eight literals, a distance and the minimum match fit both windows.
            // A final sequence can never pass this input check.
            bool shortRun = litLen <= 8 && (long)Unsafe.ByteOffset(ref ip, ref srcEnd) >= 8 + OffsetBytes
                && (long)Unsafe.ByteOffset(ref op, ref dstEnd) >= 8 + MinMatch;
            if (!shortRun)
            {
                if (litLen == 15)
                    ip = ref ReadExtendedLength(ref ip, ref srcEnd, litLen, (int)Unsafe.ByteOffset(ref op, ref dstEnd), out litLen);
                if (litLen > (long)Unsafe.ByteOffset(ref op, ref dstEnd))
                    ThrowInvalidData();

                long available = (long)Unsafe.ByteOffset(ref ip, ref srcEnd);
                if (available - litLen < OffsetBytes)
                {
                    // Only an exact literals-only terminator may omit the distance.
                    if (available != litLen || matchNib != 0 || (long)Unsafe.ByteOffset(ref op, ref dstEnd) != litLen)
                        ThrowInvalidData();
                    LuminPackMarshal.CopyBlockUnaligned(ref op, ref ip, (uint)litLen);
                    return origLen;
                }
            }

            ref byte literals = ref ip;
            ip = ref Unsafe.Add(ref ip, (nint)(uint)litLen);
            ref byte target = ref Unsafe.Add(ref op, (nint)(uint)litLen);
            int offset = Unsafe.ReadUnaligned<ushort>(ref ip);
            ip = ref Unsafe.Add(ref ip, (nint)(uint)OffsetBytes);
            if ((uint)(offset - 1) >= (uint)Unsafe.ByteOffset(ref dstBase, ref target))
                ThrowInvalidData();

            int matchLen = matchNib + MinMatch;
            int remaining = (int)Unsafe.ByteOffset(ref target, ref dstEnd);
            if (matchNib == 15)
                ip = ref ReadExtendedLength(ref ip, ref srcEnd, matchLen, remaining, out matchLen);
            if (matchLen > remaining)
                ThrowInvalidData();

            if (shortRun)
            {
                // Two four-byte stores cover 0..8 literals. Their end lies between
                // litLen and litLen + MinMatch, so only validated match bytes are
                // staged and the match overwrites them before they can be read.
                nint split = (nint)(uint)(litLen >> 1);
                LuminPackMarshal.CopyBlockUnaligned(ref op, ref literals, 4);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref op, split), ref Unsafe.Add(ref literals, split), 4);
            }
            else
            {
                LuminPackMarshal.CopyBlockUnaligned(ref op, ref literals, (uint)litLen);
            }

            ref byte match = ref Unsafe.Subtract(ref target, (nint)(uint)offset);
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && matchLen <= offset && matchLen <= 32)
                CopyShortMatch(ref target, ref match, matchLen);
            else
#endif
                CopyMatch(ref target, ref match, matchLen, offset);
            op = ref Unsafe.Add(ref target, (nint)(uint)matchLen);
        }

        // Every valid non-empty frame terminates in the literals-only branch
        // above. Reaching the physical end immediately after a match means the
        // final sequence was truncated, even if its match happened to fill dst.
        ThrowInvalidData();
        return 0;
    }

    /// <summary>Reads extended length from the current input.</summary>
    /// <param name="ip">The ip used by this operation.</param>
    /// <param name="srcEnd">The src end used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <param name="maxLength">The max length used by this operation.</param>
    /// <param name="decodedLength">Receives the decoded length produced by the operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref byte ReadExtendedLength(
        ref byte ip,
        ref byte srcEnd,
        int length,
        int maxLength,
        out int decodedLength)
    {
        if ((uint)length > (uint)maxLength)
            ThrowInvalidData();
        if (!Unsafe.IsAddressLessThan(ref ip, ref srcEnd))
            ThrowInvalidData();
        byte first = ip;
        ip = ref Unsafe.Add(ref ip, (nint)(uint)1);
        if (first > maxLength - length)
            ThrowInvalidData();
        length += first;
        if (first == 255)
            return ref ReadLongLength(ref ip, ref srcEnd, length, maxLength, out decodedLength);
        decodedLength = length;
        return ref ip;
    }

    /// <summary>Reads the remaining bytes of a canonical multi-byte length without signed overflow.</summary>
    /// <param name="ip">The cursor after the escape byte.</param>
    /// <param name="srcEnd">The exclusive end of the compressed input.</param>
    /// <param name="length">The saturated nibble's base length plus 255.</param>
    /// <param name="maxLength">The remaining output capacity.</param>
    /// <param name="decodedLength">Receives the complete bounded length.</param>
    /// <returns>The cursor after the extension.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref byte ReadLongLength(
        ref byte ip,
        ref byte srcEnd,
        int length,
        int maxLength,
        out int decodedLength)
    {
        uint extra = 0;
        int shift = 0;
        while (true)
        {
            if (!Unsafe.IsAddressLessThan(ref ip, ref srcEnd))
                ThrowInvalidData();
            byte next = ip;
            ip = ref Unsafe.Add(ref ip, (nint)(uint)1);
            if (shift == 28 && next > 7)
                ThrowInvalidData();
            extra |= (uint)(next & 0x7F) << shift;
            if (extra > (uint)(maxLength - length))
                ThrowInvalidData();
            if (next < 128)
            {
                if (shift != 0 && next == 0)
                    ThrowInvalidData();
                break;
            }
            shift += 7;
        }
        length += (int)extra;

        decodedLength = length;
        return ref ip;
    }

#if NET8_0_OR_GREATER
    /// <summary>Copies a validated, disjoint match with two bounded scalar or SIMD transfers.</summary>
    /// <param name="destination">The start of the match in the output.</param>
    /// <param name="source">The initialized bytes preceding the match.</param>
    /// <param name="length">The match length, from four through 32 bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyShortMatch(ref byte destination, ref byte source, int length)
    {
        // A match always has at least four bytes. The two stores may overlap
        // each other but cannot overwrite any byte of the source.
        if (length <= 8)
        {
            nint tail = (nint)(uint)(length - 4);
            LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, 4);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref source, tail), 4);
        }
        else if (length <= 16)
        {
            nint tail = (nint)(uint)(length - 8);
            LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, 8);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref source, tail), 8);
        }
        else
        {
            nint tail = (nint)(uint)(length - 16);
            LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, 16);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref source, tail), 16);
        }
    }
#endif

    /// <summary>Copies match to the supplied destination.</summary>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="src">The input data to process.</param>
    /// <param name="len">The len used by this operation.</param>
    /// <param name="offset">The position at which the operation starts.</param>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    private static void CopyMatch(ref byte dst, ref byte src, int len, int offset)
    {
#if NETSTANDARD2_1
        if (global::LuminPack.Core.LuminPackBurst.TryCopyMatch(ref dst, len, offset))
            return;
#endif
        if (offset == 1)
        {
            Unsafe.InitBlockUnaligned(ref dst, src, (uint)len);
            return;
        }
        if (len <= offset)
        {
            LuminPackMarshal.CopyBlockUnaligned(ref dst, ref src, (uint)len);
            return;
        }

        if (len >= 256 || (offset < 8 && len >= 64))
        {
            CopyLongMatch(ref dst, ref src, len, offset);
            return;
        }

        // An individual transfer never exceeds its distance from the source.
        ref byte end = ref Unsafe.Add(ref dst, unchecked((nint)(uint)len));
        if (offset >= 8)
        {
#if NET8_0_OR_GREATER
            // LZ4 wild-copy style: widen the bulk copy when the offset guarantees the
            // read window stays fully behind the current write position (offset >= width),
            // and the length is long enough that a vectorized copy pays off over the
            // chain-check overhead (short copies stay scalar).
            if (offset >= 64 && Vector512.IsHardwareAccelerated && Avx512BW.IsSupported && len >= 128)
            {
                CopyMatch512(ref dst, ref src, ref end);
                return;
            }
            if (offset >= 32 && Vector256.IsHardwareAccelerated && len >= 64)
            {
                CopyMatch256(ref dst, ref src, ref end);
                return;
            }
            if (offset >= 16 && Vector128.IsHardwareAccelerated && len >= 32)
            {
                CopyMatch128(ref dst, ref src, ref end);
                return;
            }
#endif
            CopyMatchCore8(ref dst, ref src, ref end);
            return;
        }

        if (len >= 8)
        {
            // For periods 2..7, two ordered two-byte copies initialize four bytes.
            // A multiple of the period preserves phase and backs each wider
            // load with bytes initialized by the preceding stores.
            LuminPackMarshal.CopyBlockUnaligned(ref dst, ref src, 2);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref dst, 2), ref Unsafe.Add(ref src, 2), 2);
            int step = offset < 4 ? offset * 2 : offset;
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref dst, 4), ref Unsafe.Add(ref dst, 4 - step), 4);
            if (len < 16)
            {
                if (len > 12)
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref dst, 8), ref Unsafe.Add(ref dst, 8 - step), 4);
                LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref dst, len - 4), ref Unsafe.Add(ref dst, len - 4 - step), 4);
                return;
            }

            // For period three only eleven bytes exist at this point, so
            // use distance nine instead of doubling six to twelve.
            int stride = offset == 3 ? 9 : step * 2;
            CopyMatchCore8(ref Unsafe.Add(ref dst, 8), ref Unsafe.Add(ref dst, 8 - stride), ref end);
            return;
        }

        while ((long)Unsafe.ByteOffset(ref dst, ref end) > 0)
        {
            dst = src;
            dst = ref Unsafe.Add(ref dst, (nint)(uint)1);
            src = ref Unsafe.Add(ref src, (nint)(uint)1);
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Repeats a short period in whole cycles with bounded, independent vector stores.</summary>
    /// <param name="dst">Start of the validated match.</param>
    /// <param name="src">The initialized period immediately before the match.</param>
    /// <param name="length">The number of bytes to write, at least 64.</param>
    /// <param name="offset">Period in bytes, from two through 16.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyPeriodicVector(ref byte dst, ref byte src, int length, int offset)
    {
        ulong low;
        ulong high;
        if (offset >= 8)
        {
            // Join the end of the period to the beginning of the next one.
            // For eight and sixteen bytes the last word is already in phase.
            low = ReadU64(ref src);
            high = ReadU64(ref Unsafe.Add(ref src, offset - 8));
            if (offset > 8 && offset < 16)
                high = (high >> ((16 - offset) * 8)) | (low << ((offset - 8) * 8));
        }
        else
        {
            // Overlapping head and tail loads read exactly the initialized period.
            // Double it in a register until the low word is full.
            low = offset < 4
                ? Unsafe.ReadUnaligned<ushort>(ref src)
                    | ((ulong)Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref src, offset - 2)) << ((offset - 2) * 8))
                : Unsafe.ReadUnaligned<uint>(ref src)
                    | ((ulong)Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref src, offset - 4)) << ((offset - 4) * 8));
            low |= low << (offset * 8);
            if (offset < 4)
                low |= low << (offset * 16);
            int phase = 8 % offset;
            high = (low >> (phase * 8)) | (low << ((offset - phase) * 8));
        }

        // The largest whole number of periods in a vector keeps every store
        // in phase. Adjacent stores may overlap but write identical bytes.
        var pattern = Vector128.Create(low, high).AsByte();
        int step = 16 - 16 % offset;
        int tail = length - 16;
        int i = 0;
        do
        {
            pattern.StoreUnsafe(ref dst, (nuint)i);
            pattern.StoreUnsafe(ref dst, (nuint)(i + step));
            pattern.StoreUnsafe(ref dst, (nuint)(i + 2 * step));
            pattern.StoreUnsafe(ref dst, (nuint)(i + 3 * step));
            i += 4 * step;
        } while (i <= tail - 3 * step);
        while (i <= tail)
        {
            pattern.StoreUnsafe(ref dst, (nuint)i);
            i += step;
        }

        // Anchor the final vector at the exact end. Its source is offset + step
        // bytes behind it, a whole number of periods strictly larger than 16.
        Vector128.LoadUnsafe(ref src, (nuint)(tail - step)).StoreUnsafe(ref dst, (nuint)tail);
    }
#endif

    /// <summary>Expands a periodic prefix with bounded non-overlapping copies of increasing size.</summary>
    /// <param name="dst">The complete writable match range.</param>
    /// <param name="src">The initialized prefix at the match distance before the destination.</param>
    /// <param name="length">The validated output length.</param>
    /// <param name="offset">The positive match distance, smaller than the output length.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyLongMatch(ref byte dst, ref byte src, int length, int offset)
    {
#if NET8_0_OR_GREATER
        // CopyMatch routes periods 2..7 here from 64 bytes, others from 256.
        if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated
            && offset <= 16 && length <= 1024)
        {
            CopyPeriodicVector(ref dst, ref src, length, offset);
            return;
        }
#endif
        // Each copy reads only the initialized prefix ending at its write
        // position. Doubling that prefix breaks the per-vector dependency
        // of short periods and lets the shared SIMD copy handle long runs.
        uint copied = 0;
        uint width = (uint)offset;
        while (copied < (uint)length)
        {
            uint count = Math.Min(width, (uint)length - copied);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref dst, (nint)(uint)copied), ref src, count);
            copied += count;
            width += count;
        }
    }

    /// <summary>Copies an overlapping match of at least eight bytes at a distance of at least eight.</summary>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="src">The input data to process.</param>
    /// <param name="end">The end used by this operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyMatchCore8(ref byte dst, ref byte src, ref byte end)
    {
        while ((long)Unsafe.ByteOffset(ref dst, ref end) >= 8)
        {
            if (Unsafe.SizeOf<IntPtr>() == 8)
                Unsafe.WriteUnaligned(ref dst, Unsafe.ReadUnaligned<ulong>(ref src));
            else
                LuminPackMarshal.CopyBlockUnaligned(ref dst, ref src, 8);
            dst = ref Unsafe.Add(ref dst, (nint)(uint)8);
            src = ref Unsafe.Add(ref src, (nint)(uint)8);
        }
        // At least one word has already been written here or by the wider
        // loop. Anchor the last word at end, keeping the same distance.
        nint tail = Unsafe.ByteOffset(ref dst, ref end);
        if (tail != 0)
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Subtract(ref end, 8), ref Unsafe.Add(ref src, tail - 8), 8);
    }

#if NET8_0_OR_GREATER
    /// <summary>Bounded 64-byte copy (offset ≥ 64); delegates the residual to the 32-byte path.</summary>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="src">The input data to process.</param>
    /// <param name="end">The end used by this operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyMatch512(ref byte dst, ref byte src, ref byte end)
    {
        while ((long)Unsafe.ByteOffset(ref dst, ref end) >= 64)
        {
            Vector512.StoreUnsafe(Vector512.LoadUnsafe(ref src), ref dst);
            dst = ref Unsafe.Add(ref dst, (nint)(uint)64);
            src = ref Unsafe.Add(ref src, (nint)(uint)64);
        }
        CopyMatch256(ref dst, ref src, ref end);
    }

    /// <summary>Bounded 32-byte copy (offset ≥ 32); delegates the residual to the 16-byte path.</summary>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="src">The input data to process.</param>
    /// <param name="end">The end used by this operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyMatch256(ref byte dst, ref byte src, ref byte end)
    {
        while ((long)Unsafe.ByteOffset(ref dst, ref end) >= 32)
        {
            Vector256.StoreUnsafe(Vector256.LoadUnsafe(ref src), ref dst);
            dst = ref Unsafe.Add(ref dst, (nint)(uint)32);
            src = ref Unsafe.Add(ref src, (nint)(uint)32);
        }
        CopyMatch128(ref dst, ref src, ref end);
    }

    /// <summary>Bounded 16-byte copy (offset ≥ 16); delegates the residual to the 8-byte path.</summary>
    /// <param name="dst">The destination receiving the result.</param>
    /// <param name="src">The input data to process.</param>
    /// <param name="end">The end used by this operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyMatch128(ref byte dst, ref byte src, ref byte end)
    {
        while ((long)Unsafe.ByteOffset(ref dst, ref end) >= 16)
        {
            Vector128.StoreUnsafe(Vector128.LoadUnsafe(ref src), ref dst);
            dst = ref Unsafe.Add(ref dst, (nint)(uint)16);
            src = ref Unsafe.Add(ref src, (nint)(uint)16);
        }
        CopyMatchCore8(ref dst, ref src, ref end);
    }

    /// <summary>SIMD match extension, 64-byte stride (Vector512; needs AVX512BW).</summary>
    /// <param name="a">The a used by this operation.</param>
    /// <param name="b">The b used by this operation.</param>
    /// <param name="start">The start used by this operation.</param>
    /// <param name="limit">The limit used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ExtendMatch512(ref byte a, ref byte b, ref byte start, ref byte limit)
    {
        nint remaining = (nint)Unsafe.ByteOffset(ref a, ref limit);
        while (remaining >= 256)
        {
            var d0 = Vector512.LoadUnsafe(ref a) ^ Vector512.LoadUnsafe(ref b);
            var d1 = Vector512.LoadUnsafe(ref a, 64) ^ Vector512.LoadUnsafe(ref b, 64);
            var d2 = Vector512.LoadUnsafe(ref a, 128) ^ Vector512.LoadUnsafe(ref b, 128);
            var d3 = Vector512.LoadUnsafe(ref a, 192) ^ Vector512.LoadUnsafe(ref b, 192);
            if (!Vector512.EqualsAll((d0 | d1) | (d2 | d3), Vector512<byte>.Zero))
            {
                if (!Vector512.EqualsAll(d0, Vector512<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a)
                        + BitOperations.TrailingZeroCount(~Vector512.Equals(d0, Vector512<byte>.Zero).ExtractMostSignificantBits());
                if (!Vector512.EqualsAll(d1, Vector512<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 64
                        + BitOperations.TrailingZeroCount(~Vector512.Equals(d1, Vector512<byte>.Zero).ExtractMostSignificantBits());
                if (!Vector512.EqualsAll(d2, Vector512<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 128
                        + BitOperations.TrailingZeroCount(~Vector512.Equals(d2, Vector512<byte>.Zero).ExtractMostSignificantBits());
                return (int)Unsafe.ByteOffset(ref start, ref a) + 192
                        + BitOperations.TrailingZeroCount(~Vector512.Equals(d3, Vector512<byte>.Zero).ExtractMostSignificantBits());
            }
            a = ref Unsafe.Add(ref a, (nint)(uint)256);
            b = ref Unsafe.Add(ref b, (nint)(uint)256);
            remaining -= 256;
        }
        while (remaining >= 64)
        {
            ulong mask = Vector512.Equals(
                Vector512.LoadUnsafe(ref a), Vector512.LoadUnsafe(ref b))
                .ExtractMostSignificantBits();
            if (mask != ulong.MaxValue)
                return (int)Unsafe.ByteOffset(ref start, ref a)
                     + (int)BitOperations.TrailingZeroCount(~mask);
            a = ref Unsafe.Add(ref a, (nint)(uint)64);
            b = ref Unsafe.Add(ref b, (nint)(uint)64);
            remaining -= 64;
        }
        return ExtendMatch256(ref a, ref b, ref start, ref limit);
    }

    /// <summary>SIMD match extension, 32-byte stride (Vector256 / AVX2).</summary>
    /// <param name="a">The a used by this operation.</param>
    /// <param name="b">The b used by this operation.</param>
    /// <param name="start">The start used by this operation.</param>
    /// <param name="limit">The limit used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ExtendMatch256(ref byte a, ref byte b, ref byte start, ref byte limit)
    {
        nint remaining = (nint)Unsafe.ByteOffset(ref a, ref limit);
        while (remaining >= 128)
        {
            var d0 = Vector256.LoadUnsafe(ref a) ^ Vector256.LoadUnsafe(ref b);
            var d1 = Vector256.LoadUnsafe(ref a, 32) ^ Vector256.LoadUnsafe(ref b, 32);
            var d2 = Vector256.LoadUnsafe(ref a, 64) ^ Vector256.LoadUnsafe(ref b, 64);
            var d3 = Vector256.LoadUnsafe(ref a, 96) ^ Vector256.LoadUnsafe(ref b, 96);
            if (!Vector256.EqualsAll((d0 | d1) | (d2 | d3), Vector256<byte>.Zero))
            {
                if (!Vector256.EqualsAll(d0, Vector256<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a)
                        + BitOperations.TrailingZeroCount(~Vector256.Equals(d0, Vector256<byte>.Zero).ExtractMostSignificantBits());
                if (!Vector256.EqualsAll(d1, Vector256<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 32
                        + BitOperations.TrailingZeroCount(~Vector256.Equals(d1, Vector256<byte>.Zero).ExtractMostSignificantBits());
                if (!Vector256.EqualsAll(d2, Vector256<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 64
                        + BitOperations.TrailingZeroCount(~Vector256.Equals(d2, Vector256<byte>.Zero).ExtractMostSignificantBits());
                return (int)Unsafe.ByteOffset(ref start, ref a) + 96
                        + BitOperations.TrailingZeroCount(~Vector256.Equals(d3, Vector256<byte>.Zero).ExtractMostSignificantBits());
            }
            a = ref Unsafe.Add(ref a, (nint)(uint)128);
            b = ref Unsafe.Add(ref b, (nint)(uint)128);
            remaining -= 128;
        }
        while (remaining >= 32)
        {
            uint mask = Vector256.Equals(
                Vector256.LoadUnsafe(ref a), Vector256.LoadUnsafe(ref b))
                .ExtractMostSignificantBits();
            if (mask != uint.MaxValue)
                return (int)Unsafe.ByteOffset(ref start, ref a)
                     + (int)BitOperations.TrailingZeroCount(~mask);
            a = ref Unsafe.Add(ref a, (nint)(uint)32);
            b = ref Unsafe.Add(ref b, (nint)(uint)32);
            remaining -= 32;
        }
        return ExtendMatch128(ref a, ref b, ref start, ref limit);
    }

    /// <summary>Counts the leading equal bytes of a 16-byte SIMD comparison.</summary>
    /// <param name="equal">One all-ones byte for each equal lane, zero otherwise.</param>
    /// <returns>The index of the first differing byte, or 16 if all lanes are equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CountEqualBytes(Vector128<byte> equal)
    {
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
        {
            // SHRN keeps the middle eight bits of each 16-bit pair, packing
            // two comparison bytes into adjacent nibbles in input order.
            ulong pairs = AdvSimd.ShiftRightLogicalNarrowingLower(equal.AsUInt16(), 4).AsUInt64().ToScalar();
            return BitOperations.TrailingZeroCount(~pairs) >> 2;
        }
        // The upper 16 mask bits are zero, so a full match stops at bit 16.
        return BitOperations.TrailingZeroCount(~equal.ExtractMostSignificantBits());
    }

    /// <summary>SIMD match extension with bounded 128-bit vectors on x86 and ARM64.</summary>
    /// <param name="a">The a used by this operation.</param>
    /// <param name="b">The b used by this operation.</param>
    /// <param name="start">The start used by this operation.</param>
    /// <param name="limit">The limit used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ExtendMatch128(ref byte a, ref byte b, ref byte start, ref byte limit)
    {
        nint remaining = (nint)Unsafe.ByteOffset(ref a, ref limit);
        while (remaining >= 64)
        {
            var d0 = Vector128.LoadUnsafe(ref a) ^ Vector128.LoadUnsafe(ref b);
            var d1 = Vector128.LoadUnsafe(ref a, 16) ^ Vector128.LoadUnsafe(ref b, 16);
            var d2 = Vector128.LoadUnsafe(ref a, 32) ^ Vector128.LoadUnsafe(ref b, 32);
            var d3 = Vector128.LoadUnsafe(ref a, 48) ^ Vector128.LoadUnsafe(ref b, 48);
            if (!Vector128.EqualsAll((d0 | d1) | (d2 | d3), Vector128<byte>.Zero))
            {
                if (!Vector128.EqualsAll(d0, Vector128<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a)
                        + CountEqualBytes(Vector128.Equals(d0, Vector128<byte>.Zero));
                if (!Vector128.EqualsAll(d1, Vector128<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 16
                        + CountEqualBytes(Vector128.Equals(d1, Vector128<byte>.Zero));
                if (!Vector128.EqualsAll(d2, Vector128<byte>.Zero))
                    return (int)Unsafe.ByteOffset(ref start, ref a) + 32
                        + CountEqualBytes(Vector128.Equals(d2, Vector128<byte>.Zero));
                return (int)Unsafe.ByteOffset(ref start, ref a) + 48
                        + CountEqualBytes(Vector128.Equals(d3, Vector128<byte>.Zero));
            }
            a = ref Unsafe.Add(ref a, (nint)(uint)64);
            b = ref Unsafe.Add(ref b, (nint)(uint)64);
            remaining -= 64;
        }
        while (remaining >= 16)
        {
            int count = CountEqualBytes(Vector128.Equals(Vector128.LoadUnsafe(ref a), Vector128.LoadUnsafe(ref b)));
            if (count != 16)
                return (int)Unsafe.ByteOffset(ref start, ref a) + count;
            a = ref Unsafe.Add(ref a, (nint)(uint)16);
            b = ref Unsafe.Add(ref b, (nint)(uint)16);
            remaining -= 16;
        }
        return ExtendMatchScalar(ref a, ref b, ref start, ref limit);
    }
#endif

    /// <summary>Scalar 16-byte-unrolled + 8-byte + 1-byte match extension (shared netstandard2.1 path).</summary>
    /// <param name="a">The a used by this operation.</param>
    /// <param name="b">The b used by this operation.</param>
    /// <param name="start">The start used by this operation.</param>
    /// <param name="limit">The limit used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ExtendMatchScalar(ref byte a, ref byte b, ref byte start, ref byte limit)
    {
        // 16-byte unrolled loop: two ulong XOR per iteration.
        while ((long)Unsafe.ByteOffset(ref a, ref limit) >= 16)
        {
            ulong d0 = ReadU64(ref a) ^ ReadU64(ref b);
            ulong d1 = ReadU64(ref Unsafe.Add(ref a, (nint)(uint)8)) ^ ReadU64(ref Unsafe.Add(ref b, (nint)(uint)8));
            if ((d0 | d1) != 0)
            {
                if (d0 != 0)
                    return (int)Unsafe.ByteOffset(ref start, ref a) + TrailingZeroBytes(d0);
                return (int)Unsafe.ByteOffset(ref start, ref a) + 8 + TrailingZeroBytes(d1);
            }
            a = ref Unsafe.Add(ref a, (nint)(uint)16);
            b = ref Unsafe.Add(ref b, (nint)(uint)16);
        }
        // 8-byte tail
        if ((long)Unsafe.ByteOffset(ref a, ref limit) >= 8)
        {
            ulong diff = ReadU64(ref a) ^ ReadU64(ref b);
            if (diff != 0)
                return (int)Unsafe.ByteOffset(ref start, ref a) + TrailingZeroBytes(diff);
            a = ref Unsafe.Add(ref a, (nint)(uint)8);
            b = ref Unsafe.Add(ref b, (nint)(uint)8);
        }
        // byte tail
        while ((long)Unsafe.ByteOffset(ref a, ref limit) > 0 && a == b)
        {
            a = ref Unsafe.Add(ref a, (nint)(uint)1);
            b = ref Unsafe.Add(ref b, (nint)(uint)1);
        }
        return (int)Unsafe.ByteOffset(ref start, ref a);
    }

    /// <summary>Performs the extend match step for the current operation.</summary>
    /// <param name="a">The a used by this operation.</param>
    /// <param name="b">The b used by this operation.</param>
    /// <param name="limit">The limit used by this operation.</param>
    /// <returns>The result of the operation.</returns>
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining)]
#else
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
    private static int ExtendMatch(ref byte a, ref byte b, ref byte limit)
    {
#if NETSTANDARD2_1
        int maximum = checked((int)Unsafe.ByteOffset(ref a, ref limit));
        if (global::LuminPack.Core.LuminPackBurst.TryCountMatch(ref a, ref b, maximum, out int matched))
            return matched;
#endif
        ref byte start = ref a;

#if NET8_0_OR_GREATER
        // SIMD match extension: compare 64/32/16 bytes per iteration and locate the
        // first differing byte via the comparison mask. Equal bytes set mask bit i;
        // the first mismatch is TrailingZeroCount(~mask) (lowest clear bit).
        // The width-specific loops stay outside the inline word probes.
        // The hardware checks are folded by the JIT.
        nint remaining = (nint)Unsafe.ByteOffset(ref a, ref limit);
        if (Vector128.IsHardwareAccelerated && remaining >= 16)
        {
            // Most hash hits end within a word. Reject them before loading a complete vector group.
            ulong difference = ReadU64(ref a) ^ ReadU64(ref b);
            if (difference != 0)
                return TrailingZeroBytes(difference);
        }
        if (Vector512.IsHardwareAccelerated && Avx512BW.IsSupported && remaining >= 64)
            return ExtendMatch512(ref a, ref b, ref start, ref limit);
        if (Vector256.IsHardwareAccelerated && remaining >= 32)
            return ExtendMatch256(ref a, ref b, ref start, ref limit);
        if (Vector128.IsHardwareAccelerated && remaining >= 16)
            return ExtendMatch128(ref a, ref b, ref start, ref limit);
#endif

        return ExtendMatchScalar(ref a, ref b, ref start, ref limit);
    }

    // ══════════════════════════════════════════════════════════════
    //  UTILITY
    // ══════════════════════════════════════════════════════════════

    /// <summary>Reads u32 from the current input.</summary>
    /// <param name="p">The p used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ReadU32(ref byte p) => Unsafe.ReadUnaligned<uint>(ref p);

    /// <summary>Reads u64 from the current input.</summary>
    /// <param name="p">The p used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadU64(ref byte p)
    {
        if (Unsafe.SizeOf<IntPtr>() == 8)
            return Unsafe.ReadUnaligned<ulong>(ref p);
        ulong value = default;
        LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.As<ulong, byte>(ref value), ref p, 8);
        return value;
    }

    /// <summary>Performs the trailing zero bytes step for the current operation.</summary>
    /// <param name="v">The v used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrailingZeroBytes(ulong v)
    {
#if NET6_0_OR_GREATER
        return BitOperations.TrailingZeroCount(v) >> 3;
#else
        if (v == 0)
            return 8;
        int n = 0;
        while ((v & 0xFF) == 0)
        {
            v >>= 8;
            n++;
        }
        return n;
#endif
    }

    /// <summary>Validates empty frame before the operation continues.</summary>
    /// <param name="sourceLength">The length of the complete frame.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ValidateEmptyFrame(int sourceLength)
    {
        if (sourceLength != HeaderSize)
            ThrowInvalidData();
    }

    /// <summary>Validates declared output size before the operation continues.</summary>
    /// <param name="source">The complete frame, including its validated header.</param>
    /// <param name="decompressedLength">The decompressed length used by this operation.</param>
    /// <param name="automaticAllocation">Whether the decoder chooses the output allocation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ValidateDeclaredOutputSize(ReadOnlySpan<byte> source, int decompressedLength, bool automaticAllocation)
    {
        if (decompressedLength == 0)
        {
            ValidateEmptyFrame(source.Length);
            return;
        }

        int bodyLength = source.Length - HeaderSize;
        if (bodyLength <= 0)
            ThrowInvalidData();
        // Compact lengths permit ratios above 255:1. Before allocating such an
        // output, validate every sequence and its exact expansion without writes.
        if (decompressedLength > (long)bodyLength * byte.MaxValue)
        {
            const int MaxAutomaticHighRatioOutputSize = 64 * 1024 * 1024;
            if (automaticAllocation && decompressedLength > MaxAutomaticHighRatioOutputSize)
                LuminPackExceptionHelper.ThrowInvalidDataException("LuminZ: high-ratio output exceeds the 64 MiB automatic decompression limit.");
            ValidateHighRatioFrame(source, decompressedLength);
        }
    }

    /// <summary>Checks the exact expansion of a high-ratio frame before allocation or buffer growth.</summary>
    /// <param name="source">The complete frame with a validated nonempty header.</param>
    /// <param name="decompressedLength">The declared output length.</param>
    private static void ValidateHighRatioFrame(ReadOnlySpan<byte> source, int decompressedLength)
    {
        ref byte start = ref MemoryMarshal.GetReference(source);
        ref byte ip = ref Unsafe.Add(ref start, (nint)(uint)HeaderSize);
        ref byte end = ref Unsafe.Add(ref start, (nint)(uint)source.Length);
        int produced = 0;
        while (Unsafe.IsAddressLessThan(ref ip, ref end))
        {
            byte token = ip;
            ip = ref Unsafe.Add(ref ip, (nint)(uint)1);
            int literals = token >> 4;
            if (literals == 15)
                ip = ref ReadExtendedLength(ref ip, ref end, literals, decompressedLength - produced, out literals);
            if ((uint)literals > (uint)(decompressedLength - produced)
                || (uint)literals > (uint)(int)Unsafe.ByteOffset(ref ip, ref end))
                ThrowInvalidData();
            produced += literals;
            ip = ref Unsafe.Add(ref ip, (nint)(uint)literals);
            int match = token & 15;
            if (Unsafe.AreSame(ref ip, ref end))
            {
                if (match != 0 || produced != decompressedLength)
                    ThrowInvalidData();
                return;
            }
            if ((uint)(int)Unsafe.ByteOffset(ref ip, ref end) < OffsetBytes)
                ThrowInvalidData();
            int offset = Unsafe.ReadUnaligned<ushort>(ref ip);
            ip = ref Unsafe.Add(ref ip, (nint)(uint)OffsetBytes);
            if (offset == 0 || offset > produced)
                ThrowInvalidData();
            match += MinMatch;
            if ((token & 15) == 15)
                ip = ref ReadExtendedLength(ref ip, ref end, match, decompressedLength - produced, out match);
            if ((uint)match > (uint)(decompressedLength - produced))
                ThrowInvalidData();
            produced += match;
        }
        ThrowInvalidData();
    }

    /// <summary>Raises the exception for insufficient buffer.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInsufficientBuffer()
        => LuminPackExceptionHelper.ThrowArgumentException("Destination buffer is too small for LuminZ operation.");

    /// <summary>Raises the exception for source too large.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowSourceTooLarge()
        => LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(
            "sourceLength",
            "Source is too large to represent a bounded LuminZ output in a single Span<byte>.");

    /// <summary>Raises the exception for invalid data.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidData()
        => LuminPackExceptionHelper.ThrowInvalidDataException("LuminZ: compressed data is invalid or corrupted.");
}
