using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Utility;

/// <summary>Streaming seed-zero XXH64 for the field bytes of one snapshot.</summary>
/// <remarks>Field, element and layout boundaries may split a stripe anywhere. Only the last partial stripe is buffered.</remarks>
internal struct LuminBinaryHash64
{
    private const ulong Prime1 = 0x9E3779B185EBCA87UL;
    private const ulong Prime2 = 0xC2B2AE3D27D4EB4FUL;
    private const ulong Prime3 = 0x165667B19E3779F9UL;
    private const ulong Prime4 = 0x85EBCA77C2B2AE63UL;
    private const ulong Prime5 = 0x27D4EB2F165667C5UL;
    private const int StripeSize = 32;

    [StructLayout(LayoutKind.Sequential, Size = StripeSize)]
    private struct Tail { }

    private Tail _tail;
    private ulong _length;
    private ulong _a, _b, _c, _d;

    /// <summary>Appends one contiguous run of significant bytes.</summary>
    /// <param name="data">The current frame or field run.</param>
    internal void Append(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;
        if (_length == 0)
        {
            _a = unchecked(Prime1 + Prime2);
            _b = Prime2;
            _c = 0;
            _d = unchecked(0UL - Prime1);
        }
        int buffered = (int)(_length % StripeSize);
        _length += (uint)data.Length;
        var tail = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref _tail, 1));
        if (buffered != 0)
        {
            int take = Math.Min(StripeSize - buffered, data.Length);
            data.Slice(0, take).CopyTo(tail.Slice(buffered));
            if (buffered + take < StripeSize)
                return;
            Stripe(tail);
            data = data.Slice(take);
        }
        while (data.Length >= StripeSize)
        {
            Stripe(data);
            data = data.Slice(StripeSize);
        }
        data.CopyTo(tail);
    }

    /// <summary>Combines the lanes and the remaining zero to thirty-one bytes.</summary>
    /// <returns>The XXH64 value independent of the sizes of individual appends.</returns>
    internal ulong Digest()
    {
        unchecked
        {
            ulong hash = Prime5;
            if (_length >= StripeSize)
            {
                hash = Rotate(_a, 1) + Rotate(_b, 7) + Rotate(_c, 12) + Rotate(_d, 18);
                hash = Merge(Merge(Merge(Merge(hash, _a), _b), _c), _d);
            }
            hash += _length;
            var tail = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref _tail, 1)).Slice(0, (int)(_length % StripeSize));
            while (tail.Length >= 8)
            {
                hash = Rotate(hash ^ Round(0, BinaryPrimitives.ReadUInt64LittleEndian(tail)), 27) * Prime1 + Prime4;
                tail = tail.Slice(8);
            }
            if (tail.Length >= 4)
            {
                hash = Rotate(hash ^ BinaryPrimitives.ReadUInt32LittleEndian(tail) * Prime1, 23) * Prime2 + Prime3;
                tail = tail.Slice(4);
            }
            foreach (byte value in tail)
                hash = Rotate(hash ^ value * Prime5, 11) * Prime1;
            hash = (hash ^ (hash >> 33)) * Prime2;
            hash = (hash ^ (hash >> 29)) * Prime3;
            return hash ^ (hash >> 32);
        }
    }

    /// <summary>Processes one full stripe in four independent lanes.</summary>
    /// <param name="bytes">At least thirty-two readable bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Stripe(ReadOnlySpan<byte> bytes)
    {
        _a = Round(_a, BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        _b = Round(_b, BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(8)));
        _c = Round(_c, BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(16)));
        _d = Round(_d, BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(24)));
    }

    /// <summary>Updates one lane modulo two to the power of sixty-four.</summary>
    /// <param name="lane">The running accumulator.</param>
    /// <param name="word">The little-endian input word.</param>
    /// <returns>The updated lane.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Round(ulong lane, ulong word) => unchecked(Rotate(lane + word * Prime2, 31) * Prime1);

    /// <summary>Folds a lane into the combined accumulator.</summary>
    /// <param name="hash">The combined accumulator.</param>
    /// <param name="lane">The lane to incorporate.</param>
    /// <returns>The updated accumulator.</returns>
    private static ulong Merge(ulong hash, ulong lane) => unchecked((hash ^ Round(0, lane)) * Prime1 + Prime4);

    /// <summary>Rotates a word to the left.</summary>
    /// <param name="word">The input bits.</param>
    /// <param name="bits">The rotation distance.</param>
    /// <returns>The rotated word.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Rotate(ulong word, int bits) => (word << bits) | (word >> (64 - bits));
}
