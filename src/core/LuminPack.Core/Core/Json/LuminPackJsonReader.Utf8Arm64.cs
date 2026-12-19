#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Validates UTF-8 and decodes literal text in the same pass as the closing quote search.</summary>
    /// <param name="source">At least sixteen bytes following the opening quote.</param>
    /// <param name="length">Checked byte count through the closing quote.</param>
    /// <returns>A decoded literal, or null to resume the regular reader.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? TryReadMixedArm64(ReadOnlySpan<byte> source, out int length)
    {
        length = 0;
        Span<char> chars = stackalloc char[Utf8LocalChars];
        ref byte src = ref MemoryMarshal.GetReference(source);
        ref ushort dst = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(chars));
        ref ulong table = ref MemoryMarshal.GetArrayDataReference(Utf8EscapeTables.Retained);
        var history = Vector128<byte>.Zero;
        var bad = Vector128<byte>.Zero;
        int index = 0;
        int count = 0;
        if (source[0] >= 0xf0 && source[4] >= 0xf0)
        {
            // One little-endian word per supplementary scalar. Validate the byte
            // domains before removing the 0x10000 bias and forming surrogate pairs.
            do
            {
                var raw = Vector128.LoadUnsafe(ref src, (nuint)index).AsUInt32();
                if ((raw & Vector128.Create(0xc0c0c0f8u)) != Vector128.Create(0x808080f0u))
                    break;
                var scalar = ((raw & Vector128.Create(7u)) << 18) | ((raw & Vector128.Create(0x3f00u)) << 4) |
                    ((raw >> 10) & Vector128.Create(0xfc0u)) | ((raw >> 24) & Vector128.Create(63u));
                var payload = scalar - Vector128.Create(0x10000u);
                if (Vector128.GreaterThanAny(payload, Vector128.Create(0xfffffu)))
                    return null;
                var pairs = Vector128.Create(0xdc00d800u) | (payload >> 10) | ((payload & Vector128.Create(0x3ffu)) << 16);
                pairs.AsUInt16().StoreUnsafe(ref dst, (nuint)count);
                index += 16;
                count += 8;
            } while (index <= source.Length - 16 && count <= chars.Length - 16);
        }

        var lanes = Vector128.Create((byte)0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15);
        while (index < source.Length && count <= chars.Length - 16 && index < 3 * Utf8LocalChars)
        {
            int remaining = source.Length - index;
            // The last short group uses a load ending exactly at the input boundary.
            // TBL supplies zero for the unused lanes, which cannot end a valid string.
            var bytes = remaining >= 16 ? Vector128.LoadUnsafe(ref src, (nuint)index) :
                AdvSimd.Arm64.VectorTableLookup(Vector128.LoadUnsafe(ref src, (nuint)(source.Length - 16)),
                    lanes + Vector128.Create((byte)(16 - remaining)));
            var stops = Vector128.LessThan(bytes, Vector128.Create((byte)32)) |
                Vector128.Equals(bytes, Vector128.Create((byte)'"')) | Vector128.Equals(bytes, Vector128.Create((byte)'\\'));
            ulong flags = AdvSimd.ShiftRightLogicalNarrowingLower(stops.AsUInt16(), 4).AsUInt64().ToScalar();
            int consumed = 16;
            if (flags != 0)
            {
                consumed = BitOperations.TrailingZeroCount(flags) >> 2;
                if (consumed >= remaining || Unsafe.Add(ref src, index + consumed) != '"')
                    return null;
                bytes &= Vector128.LessThan(lanes, Vector128.Create((byte)consumed));
            }
            // A continuation must be one byte after a lead, two bytes after
            // a three- or four-byte lead, or three bytes after a four-byte lead.
            // Zeroing from the quote catches any unfinished sequence at that boundary.
            var previous = AdvSimd.ExtractVector128(history, bytes, 15);
            var twoBack = AdvSimd.ExtractVector128(history, bytes, 14);
            var threeBack = AdvSimd.ExtractVector128(history, bytes, 13);
            var leads = Vector128.GreaterThanOrEqual(bytes, Vector128.Create((byte)0xc0));
            var trails = Vector128.Equals(bytes & Vector128.Create((byte)0xc0), Vector128.Create((byte)0x80));
            var third = Vector128.GreaterThanOrEqual(twoBack, Vector128.Create((byte)0xe0));
            var fourth = Vector128.GreaterThanOrEqual(threeBack, Vector128.Create((byte)0xf0));
            var expected = Vector128.GreaterThanOrEqual(previous, Vector128.Create((byte)0xc0)) | third | fourth;
            // Intersect lead nibbles with the high nibble of the first continuation.
            // Flags identify C0/C1, E0, ED, F0, F4 and F5..FF respectively.
            var byHigh = Vector128.Create((byte)0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 56);
            var byLow = Vector128.Create((byte)11, 1, 0, 0, 16, 32, 32, 32, 32, 32, 32, 32, 32, 36, 32, 32);
            var byNext = Vector128.Create((byte)0, 0, 0, 0, 0, 0, 0, 0, 43, 51, 53, 53, 0, 0, 0, 0);
            var invalid = AdvSimd.Arm64.VectorTableLookup(byHigh, previous >> 4) &
                AdvSimd.Arm64.VectorTableLookup(byLow, previous & Vector128.Create((byte)15)) &
                AdvSimd.Arm64.VectorTableLookup(byNext, bytes >> 4);
            bad |= invalid | (expected ^ trails);

            // Keep ASCII and the last byte of each sequence. Keep one extra lane
            // for a supplementary scalar's high surrogate.
            var skip = leads | Vector128.GreaterThanOrEqual(previous, Vector128.Create((byte)0xe0));
            var upper = Vector128.GreaterThanOrEqual(twoBack, Vector128.Create((byte)0xf0));
            var low = Vector128.ConditionalSelect(trails, (bytes & Vector128.Create((byte)63)) | (previous << 6), bytes);
            var high = Vector128.ConditionalSelect(third | fourth, ((previous >> 2) & Vector128.Create((byte)15)) |
                Vector128.ConditionalSelect(fourth, Vector128.Create((byte)0xdc), twoBack << 4),
                ((previous >> 2) & Vector128.Create((byte)7))) & trails;
            // The third byte carries the end of the high surrogate's ten bits.
            // Subtract U+10000 with a borrow when the second byte is below 0x90.
            var top = (twoBack - Vector128.Create((byte)0x18)) + Vector128.LessThan(previous, Vector128.Create((byte)0x90));
            var bottom = ((previous - Vector128.Create((byte)0x90)) << 2) | ((bytes >> 4) & Vector128.Create((byte)3));
            high = Vector128.ConditionalSelect(upper, top, high);
            low = Vector128.ConditionalSelect(upper, bottom, low);
            // Pack both halves with the same order and overlap only private padding.
            uint mask = Utf8LaneMask(skip);
            var order = Vector128.Create(Unsafe.Add(ref table, mask & 255), Unsafe.Add(ref table, mask >> 8) | 0x0808080808080808UL);
            low = AdvSimd.Arm64.VectorTableLookup(low, order.AsByte());
            high = AdvSimd.Arm64.VectorTableLookup(high, order.AsByte());
            int left = AdvSimd.Arm64.AddAcross(skip.GetLower().AsSByte()).ToScalar();
            int total = AdvSimd.Arm64.AddAcross(skip.AsSByte()).ToScalar();
            AdvSimd.Arm64.ZipLow(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)count);
            AdvSimd.Arm64.ZipHigh(low, high).AsUInt16().StoreUnsafe(ref dst, (nuint)(count + 8 + left));
            count += consumed + total;
            index += consumed;
            if (consumed != 16)
            {
                if (bad != Vector128<byte>.Zero)
                    return null;
                length = index + 1;
                return count == 1 ? char.ToString(chars[0]) : new string(chars.Slice(0, count));
            }
            history = bytes;
        }
        return null;
    }
}
#endif
