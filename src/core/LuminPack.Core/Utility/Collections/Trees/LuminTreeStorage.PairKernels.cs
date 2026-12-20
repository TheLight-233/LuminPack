using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
#endif
using LuminPack.Code;
using LuminPack.Core;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Transfers the observed nonoverlapping fields of a padded pair between checked, disjoint windows.</summary>
    /// <typeparam name="TKey">The already verified native key format.</typeparam>
    /// <typeparam name="TValue">The already verified native value format.</typeparam>
    private static class PaddedPairLayout<TKey, TValue> where TKey : unmanaged where TValue : unmanaged
    {
        private static readonly int KeyOffset = LuminFieldLayout.ValueField(typeof(KeyValuePair<TKey, TValue>), "key");
        private static readonly int ValueOffset = LuminFieldLayout.ValueField(typeof(KeyValuePair<TKey, TValue>), "value");
        private static readonly bool Available = CheckLayout();
#if NET8_0_OR_GREATER
        private static readonly Vector128<byte> PackMask = Available ? CreateMask(Stride, Width, KeyWidth, KeyOffset, ValueOffset, false) : default;
        private static readonly Vector128<byte> UnpackMask = Available ? CreateMask(Stride, Width, KeyWidth, KeyOffset, ValueOffset, true) : default;
#endif

        private static int Stride => Unsafe.SizeOf<KeyValuePair<TKey, TValue>>();
        private static int KeyWidth => Unsafe.SizeOf<TKey>();
        private static int Width => KeyWidth + Unsafe.SizeOf<TValue>();

        /// <summary>Checks the actual fields and excludes layouts outside one complete shuffle lane.</summary>
        /// <returns>Whether the padded storage supports a bounded lane transfer.</returns>
        private static bool CheckLayout() =>
            ValidPairFields(Stride, KeyOffset, KeyWidth, ValueOffset, Unsafe.SizeOf<TValue>());

        /// <summary>Selects only batches large enough to benefit from the available transfer.</summary>
        /// <param name="count">The number of complete source records.</param>
        /// <returns>Whether the current hardware and pair layout support the transfer.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool CanTransfer(int count) =>
#if NET8_0_OR_GREATER
            (Stride is 4 or 8 || Stride == 16 && count >= 256 && (Avx2.IsSupported || Avx512BW.IsSupported)) && Available;
#else
            LuminPackBurst.HasPaddedPairs && Available;
#endif

        /// <summary>Writes a validated wire window when its typed staging storage is disjoint.</summary>
        /// <param name="writer">The writer after reserving the complete wire window.</param>
        /// <param name="pairs">The staging array proven to hold the complete count.</param>
        /// <param name="count">The number of populated pairs.</param>
        /// <param name="bytes">The validated length of their wire window.</param>
        /// <returns>Whether the window was filled.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryPack(ref LuminPackWriter writer, KeyValuePair<TKey, TValue>[] pairs, int count, int bytes)
        {
            if ((long)count * Stride > int.MaxValue)
                return false;
            var source = MemoryMarshal.AsBytes(pairs.AsSpan(0, count));
            var payload = writer.Buffer.Slice(writer.Position, bytes);
            if (source.Overlaps(payload))
                return false;
#if NET8_0_OR_GREATER
            TransferPaddedPairs(source, payload, count, Stride, KeyOffset, KeyWidth, ValueOffset,
                Width - KeyWidth, false, PackMask);
#else
            if (!LuminPackBurst.TryPaddedPairs(source, payload, count, Stride, KeyOffset, KeyWidth, ValueOffset, Width - KeyWidth, 0))
                return false;
#endif
            writer.CompleteRun(bytes);
            return true;
        }

        /// <summary>Reads a validated wire window when its typed staging storage is disjoint.</summary>
        /// <param name="reader">The reader positioned before the complete wire window.</param>
        /// <param name="pairs">The staging array proven to hold the complete count.</param>
        /// <param name="count">The number of pairs to read.</param>
        /// <param name="bytes">The validated length of their wire window.</param>
        /// <returns>Whether the window was read.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryUnpack(ref LuminPackReader reader, KeyValuePair<TKey, TValue>[] pairs, int count, int bytes)
        {
            if ((long)count * Stride > int.MaxValue)
                return false;
            var input = reader.Buffer;
            var storage = MemoryMarshal.AsBytes(pairs.AsSpan(0, count));
            if (storage.Overlaps(input))
                return false;
            var payload = input.Slice(reader.Position, bytes);
#if NET8_0_OR_GREATER
            reader.Advance(bytes);
            TransferPaddedPairs(payload, storage, count, Stride, KeyOffset, KeyWidth, ValueOffset,
                Width - KeyWidth, true, UnpackMask);
#else
            if (!LuminPackBurst.TryPaddedPairs(payload, storage, count, Stride, KeyOffset, KeyWidth, ValueOffset, Width - KeyWidth, 1))
                return false;
            reader.Advance(bytes);
#endif
            return true;
        }

    }

    /// <summary>Checks both actual field ranges inside one supported padded pair.</summary>
    /// <param name="stride">Storage bytes.</param><param name="keyOffset">First key byte.</param>
    /// <param name="keyWidth">Key bytes.</param><param name="valueOffset">First value byte.</param>
    /// <param name="valueWidth">Value bytes.</param><returns>True for disjoint fields with padding.</returns>
    private static bool ValidPairFields(int stride, int keyOffset, int keyWidth, int valueOffset, int valueWidth) =>
        (stride == 4 || stride == 8 || stride == 16) && keyWidth > 0 && keyWidth < stride &&
        valueWidth > 0 && valueWidth < stride - keyWidth &&
        (uint)keyOffset <= (uint)(stride - keyWidth) && (uint)valueOffset <= (uint)(stride - valueWidth) &&
        (keyOffset + keyWidth <= valueOffset || valueOffset + valueWidth <= keyOffset);

#if NET8_0_OR_GREATER
    /// <summary>Transfers disjoint, bounded storage using the target's available byte shuffles or word copies.</summary>
    /// <param name="input">Source bytes.</param><param name="output">Destination bytes.</param>
    /// <param name="count">Complete pairs.</param><param name="stride">Storage bytes per pair.</param>
    /// <param name="keyOffset">First key byte.</param><param name="keyWidth">Key bytes.</param>
    /// <param name="valueOffset">First value byte.</param><param name="valueWidth">Value bytes.</param>
    /// <param name="expand">Whether to unpack.</param>
    /// <param name="mask">Cached shuffle mask when supported.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void TransferPaddedPairs(ReadOnlySpan<byte> input, Span<byte> output, int count, int stride,
        int keyOffset, int keyWidth, int valueOffset, int valueWidth, bool expand, Vector128<byte> mask)
    {
        int width = keyWidth + valueWidth;
        if (!Internal.Simd128.CanShuffle)
        {
            TransferPairWords(input, output, count, stride, keyOffset, keyWidth, valueOffset, valueWidth, expand);
            return;
        }
        if (expand)
            Unpack(input, output, count, stride, width, keyWidth, keyOffset, valueOffset, mask);
        else
            Pack(input, output, count, stride, width, keyWidth, keyOffset, valueOffset, mask);
    }

    /// <summary>Moves both fields in one word when possible, excluding padding on the wire.</summary>
    /// <param name="input">Source bytes.</param><param name="output">Destination bytes.</param>
    /// <param name="count">Complete pairs.</param><param name="stride">Storage bytes per pair.</param>
    /// <param name="keyOffset">First key byte.</param><param name="keyWidth">Key bytes.</param>
    /// <param name="valueOffset">First value byte.</param><param name="valueWidth">Value bytes.</param>
    /// <param name="expand">Whether to unpack.</param>
    private static void TransferPairWords(ReadOnlySpan<byte> input, Span<byte> output, int count, int stride,
        int keyOffset, int keyWidth, int valueOffset, int valueWidth, bool expand)
    {
        ref byte source = ref MemoryMarshal.GetReference(input);
        ref byte destination = ref MemoryMarshal.GetReference(output);
        int width = keyWidth + valueWidth;
        if (BitConverter.IsLittleEndian && stride <= 8)
        {
            ulong keyMask = (1UL << (8 * keyWidth)) - 1;
            ulong valueMask = (1UL << (8 * valueWidth)) - 1;
            for (int i = 0; i < count; i++)
            {
                ulong word = 0;
                ref byte bytes = ref Unsafe.As<ulong, byte>(ref word);
                if (expand)
                {
                    LuminPackMarshal.CopyBlockUnaligned(ref bytes, ref Unsafe.Add(ref source, i * width), (uint)width);
                    word = ((word & keyMask) << (8 * keyOffset)) | (((word >> (8 * keyWidth)) & valueMask) << (8 * valueOffset));
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, i * stride), ref bytes, (uint)stride);
                }
                else
                {
                    LuminPackMarshal.CopyBlockUnaligned(ref bytes, ref Unsafe.Add(ref source, i * stride), (uint)stride);
                    word = ((word >> (8 * keyOffset)) & keyMask) | (((word >> (8 * valueOffset)) & valueMask) << (8 * keyWidth));
                    LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, i * width), ref bytes, (uint)width);
                }
            }
            return;
        }

        for (int i = 0; i < count; i++)
        {
            int key = i * stride + keyOffset;
            int value = i * stride + valueOffset;
            int wire = i * width;
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, expand ? key : wire),
                ref Unsafe.Add(ref source, expand ? wire : key), (uint)keyWidth);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, expand ? value : wire + keyWidth),
                ref Unsafe.Add(ref source, expand ? wire + keyWidth : value), (uint)valueWidth);
        }
    }

    /// <summary>Copies pairs into their padding-free wire format without crossing either window.</summary>
    /// <param name="input">The complete typed staging storage as bytes.</param>
    /// <param name="output">The complete destination wire bytes.</param>
    /// <param name="count">The validated pair count.</param>
    /// <param name="stride">Pair storage bytes.</param><param name="width">Wire bytes per pair.</param>
    /// <param name="keyWidth">Key bytes.</param><param name="keyOffset">First key byte.</param>
    /// <param name="valueOffset">First value byte.</param><param name="mask">One verified shuffle lane.</param>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static void Pack(ReadOnlySpan<byte> input, Span<byte> output, int count, int stride, int width,
        int keyWidth, int keyOffset, int valueOffset, Vector128<byte> mask)
    {
        const int lane = 16;
        int step = lane / stride, laneBytes = step * width;
        int limit = count - (lane - laneBytes + width - 1) / width;
        ref byte source = ref MemoryMarshal.GetReference(input);
        ref byte destination = ref MemoryMarshal.GetReference(output);
        int i = 0;
        // A lane writes sixteen bytes. Following lanes or the scalar tail replace the spare bytes within the window.
        if (Avx512BW.IsSupported)
        {
            var half = Vector256.Create(mask, mask);
            var wide = Vector512.Create(half, half);
            for (; i <= limit - step * 4; i += step * 4)
            {
                var packed = Avx512BW.Shuffle(Vector512.LoadUnsafe(ref source, (nuint)(i * stride)), wide);
                StoreLanes(ref destination, i * width, laneBytes, packed.GetLower());
                StoreLanes(ref destination, i * width + 2 * laneBytes, laneBytes, packed.GetUpper());
            }
        }
        if (Avx2.IsSupported)
        {
            var wide = Vector256.Create(mask, mask);
            for (; i <= limit - step * 2; i += step * 2)
            {
                var packed = Avx2.Shuffle(Vector256.LoadUnsafe(ref source, (nuint)(i * stride)), wide);
                StoreLanes(ref destination, i * width, laneBytes, packed);
            }
        }
        for (; i <= limit - step; i += step)
            Shuffle(Vector128.LoadUnsafe(ref source, (nuint)(i * stride)), mask).StoreUnsafe(ref destination, (nuint)(i * width));
        for (; i < count; i++)
        {
            ref byte pair = ref Unsafe.Add(ref source, i * stride);
            ref byte wire = ref Unsafe.Add(ref destination, i * width);
            LuminPackMarshal.CopyBlockUnaligned(ref wire, ref Unsafe.Add(ref pair, keyOffset), (uint)keyWidth);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref wire, keyWidth), ref Unsafe.Add(ref pair, valueOffset), (uint)(width - keyWidth));
        }
    }

    /// <summary>Restores wire pairs to their field slots in the checked private staging storage.</summary>
    /// <param name="input">The complete reserved wire bytes.</param>
    /// <param name="output">The complete typed staging storage as bytes.</param>
    /// <param name="count">The validated pair count.</param>
    /// <param name="stride">Pair storage bytes.</param><param name="width">Wire bytes per pair.</param>
    /// <param name="keyWidth">Key bytes.</param><param name="keyOffset">First key byte.</param>
    /// <param name="valueOffset">First value byte.</param><param name="mask">One verified shuffle lane.</param>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static void Unpack(ReadOnlySpan<byte> input, Span<byte> output, int count, int stride, int width,
        int keyWidth, int keyOffset, int valueOffset, Vector128<byte> mask)
    {
        const int lane = 16;
        int step = lane / stride, laneBytes = step * width;
        int limit = count - (lane - laneBytes + width - 1) / width;
        ref byte source = ref MemoryMarshal.GetReference(input);
        ref byte destination = ref MemoryMarshal.GetReference(output);
        int i = 0;
        // Keep every overlapping sixteen-byte load inside the checked wire payload.
        if (Avx512BW.IsSupported)
        {
            var half = Vector256.Create(mask, mask);
            var wide = Vector512.Create(half, half);
            for (; i <= limit - step * 4; i += step * 4)
            {
                int offset = i * width;
                var packed = Vector512.Create(LoadLanes(ref source, offset, laneBytes), LoadLanes(ref source, offset + 2 * laneBytes, laneBytes));
                Avx512BW.Shuffle(packed, wide).StoreUnsafe(ref destination, (nuint)(i * stride));
            }
        }
        if (Avx2.IsSupported)
        {
            var wide = Vector256.Create(mask, mask);
            for (; i <= limit - step * 2; i += step * 2)
                Avx2.Shuffle(LoadLanes(ref source, i * width, laneBytes), wide).StoreUnsafe(ref destination, (nuint)(i * stride));
        }
        for (; i <= limit - step; i += step)
            Shuffle(Vector128.LoadUnsafe(ref source, (nuint)(i * width)), mask).StoreUnsafe(ref destination, (nuint)(i * stride));
        for (; i < count; i++)
        {
            ref byte wire = ref Unsafe.Add(ref source, i * width);
            ref byte pair = ref Unsafe.Add(ref destination, i * stride);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref pair, keyOffset), ref wire, (uint)keyWidth);
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref pair, valueOffset), ref Unsafe.Add(ref wire, keyWidth), (uint)(width - keyWidth));
        }
    }

    /// <summary>Maps the verified field bytes within one lane, leaving padding out of the wire.</summary>
    /// <param name="stride">Storage bytes.</param><param name="width">Packed bytes.</param>
    /// <param name="keyWidth">Key bytes.</param><param name="keyOffset">First key byte.</param>
    /// <param name="valueOffset">First value byte.</param>
    /// <param name="expand">Whether the lane maps from wire bytes to the pair slots.</param>
    /// <returns>The byte indices used by the lane shuffle.</returns>
    private static Vector128<byte> CreateMask(int stride, int width, int keyWidth, int keyOffset, int valueOffset, bool expand)
    {
        if (!Internal.Simd128.CanShuffle)
            return default;
        Span<byte> mask = stackalloc byte[16];
        Vector128.Create((byte)0x80).StoreUnsafe(ref MemoryMarshal.GetReference(mask));
        for (int pair = 0; pair < mask.Length / stride; pair++)
        {
            for (int field = 0; field < width; field++)
            {
                int storage = pair * stride + (field < keyWidth ? keyOffset + field : valueOffset + field - keyWidth);
                int wire = pair * width + field;
                mask[expand ? storage : wire] = (byte)(expand ? wire : storage);
            }
        }
        return Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(mask));
    }

    /// <summary>Stores both compact lanes at adjacent wire offsets.</summary>
    /// <param name="destination">The validated destination start.</param>
    /// <param name="offset">The first lane's wire offset.</param>
    /// <param name="laneBytes">The unpadded bytes represented by one lane.</param>
    /// <param name="packed">The two packed lanes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreLanes(ref byte destination, int offset, int laneBytes, Vector256<byte> packed)
    {
        packed.GetLower().StoreUnsafe(ref destination, (nuint)offset);
        packed.GetUpper().StoreUnsafe(ref destination, (nuint)(offset + laneBytes));
    }

    /// <summary>Loads two compact wire lanes at their original record offsets.</summary>
    /// <param name="source">The validated source start.</param>
    /// <param name="offset">The first lane's wire offset.</param>
    /// <param name="laneBytes">The unpadded bytes represented by one lane.</param>
    /// <returns>The lanes to expand into padded pair slots.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> LoadLanes(ref byte source, int offset, int laneBytes)
        => Vector256.Create(Vector128.LoadUnsafe(ref source, (nuint)offset), Vector128.LoadUnsafe(ref source, (nuint)(offset + laneBytes)));

    /// <summary>Shuffles a validated lane on either 128-bit target.</summary>
    /// <param name="input">The raw input lane.</param>
    /// <param name="mask">The verified field mapping.</param>
    /// <returns>The packed or expanded lane.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Shuffle(Vector128<byte> input, Vector128<byte> mask)
        => Internal.Simd128.Shuffle(input, mask);
#endif
}
