using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Copies the exact bytes of two non-overlapping, reference-free storage ranges.</summary>
    /// <param name="destination">The first writable byte of the complete destination range.</param>
    /// <param name="src">The first readable byte of the complete source range.</param>
    /// <param name="byteCount">The exact byte count; zero does not access either reference.</param>
    /// <remarks>
    /// The caller supplies valid ranges; this method does not perform bounds checks or provide
    /// memmove, atomic or volatile semantics. Managed references stay tracked. On modern 64-bit
    /// SIMD targets, blocks through 32 bytes use bounded cached accesses. On selected .NET 10+ ARM64
    /// and x64 processors, reused disjoint blocks of 33 to 63 bytes use fixed-width copies at each end.
    /// Larger reused blocks use destination-aligned 256-bit or 512-bit stores over the measured ranges
    /// (<see cref="global::LuminPack.Code.LuminKernelPolicy"/> records the measurements). Other lengths, older targets,
    /// 32-bit targets and unsupported hardware retain <c>Unsafe.CopyBlockUnaligned</c>.
    /// An explicitly registered netstandard2.1 native copy hook may handle complete blocks of at least sixteen bytes on 64-bit.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CopyBlockUnaligned(ref byte destination, ref byte src, uint byteCount)
        => CopyBlockUnaligned(ref destination, ref src, byteCount, destinationIsNew: false);

    /// <summary>Copies a validated reader payload into a slice that may overlap the input.</summary>
    /// <param name="destination">The first byte of a writable range at least as long as the payload.</param>
    /// <param name="payload">The complete reference-free input range.</param>
    /// <param name="destinationIsNew">Whether the reader allocated the destination for this copy.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyBlockUnaligned(ref byte destination, scoped ReadOnlySpan<byte> payload, bool destinationIsNew = false)
    {
        uint count = (uint)payload.Length;
        if (count == 0)
            return;
        ref byte source = ref MemoryMarshal.GetReference(payload);
#if NET8_0_OR_GREATER
        // One unaligned word covers both ranges even when the destination overlaps the input.
        if (AdvSimd.Arm64.IsSupported && count == sizeof(uint))
        {
            Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<uint>(ref source));
            return;
        }

        // Each pair covers up to 32 bytes from opposite ends. Load all pairs before the
        // first store so even a one-byte shift is safe without a displacement check.
        if (AdvSimd.Arm64.IsSupported && unchecked(count - 16u) <= 112u)
        {
            var head = Vector128.LoadUnsafe(ref source, 0);
            var tail = Vector128.LoadUnsafe(ref source, count - 16);
            if (count > 32)
            {
                var second = Vector128.LoadUnsafe(ref source, 16);
                var secondLast = Vector128.LoadUnsafe(ref source, count - 32);
                if (count > 64)
                {
                    var third = Vector128.LoadUnsafe(ref source, 32);
                    var thirdLast = Vector128.LoadUnsafe(ref source, count - 48);
                    if (count > 96)
                    {
                        var fourth = Vector128.LoadUnsafe(ref source, 48);
                        var fourthLast = Vector128.LoadUnsafe(ref source, count - 64);
                        fourth.StoreUnsafe(ref destination, 48);
                        fourthLast.StoreUnsafe(ref destination, count - 64);
                    }
                    third.StoreUnsafe(ref destination, 32);
                    thirdLast.StoreUnsafe(ref destination, count - 48);
                }
                second.StoreUnsafe(ref destination, 16);
                secondLast.StoreUnsafe(ref destination, count - 32);
            }
            head.StoreUnsafe(ref destination, 0);
            tail.StoreUnsafe(ref destination, count - 16);
            return;
        }

        // A pair of words covers the shorter range without depending on a displacement check.
        if (AdvSimd.Arm64.IsSupported && unchecked(count - 8u) < 8u)
        {
            CopyWordPair(ref destination, ref source, count);
            return;
        }
#endif
        if (!destinationIsNew)
        {
            nint displacement = Unsafe.ByteOffset(ref source, ref destination);
            // Equal-size ranges overlap for displacements in [1 - count, count - 1].
            if (unchecked((nuint)displacement + count - 1) < count * 2 - 1)
            {
                payload.CopyTo(CreateSpan(ref destination, payload.Length));
                return;
            }
        }

        CopyDisjointSlice(ref destination, ref source, count, destinationIsNew);
    }

    /// <summary>Copies one checked, nonempty slice after excluding overlap with its destination.</summary>
    /// <param name="destination">The first byte of the writable range.</param>
    /// <param name="source">The first byte of the validated input.</param>
    /// <param name="count">The number of bytes available in both ranges.</param>
    /// <param name="destinationIsNew">Whether the destination was allocated for this transfer.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyDisjointSlice(ref byte destination, ref byte source, uint count, bool destinationIsNew)
    {
#if NET8_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && count > 128 && count <= 512)
        {
            // Both leading groups fit every disjoint range here. The final group may
            // repeat some bytes and ends exactly at the validated payload boundary.
            nuint last = count - 64;
            CopySliceGroup(ref destination, ref source, 0);
            CopySliceGroup(ref destination, ref source, 64);
            for (nuint offset = 128; offset < last; offset += 64)
                CopySliceGroup(ref destination, ref source, offset);
            CopySliceGroup(ref destination, ref source, last);
            return;
        }

        if (AdvSimd.Arm64.IsSupported && count is >= 4 * 1024 and <= 16 * 1024)
        {
            CopyDisjointArm64(ref destination, ref source, count);
            return;
        }
#endif
        CopyBlockUnaligned(ref destination, ref source, count, destinationIsNew);
    }

#if NET8_0_OR_GREATER
    /// <summary>Reuses matching immutable storage or copies a complete short ARM64 payload into a private array.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="current">The immutable array whose byte width equals the validated payload length.</param>
    /// <param name="payload">The complete input, between 8 and 1024 bytes inclusive.</param>
    /// <returns>The original array if every byte matches, otherwise an independent copy.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static T[] CopyBlockUnaligned<T>(T[] current, scoped ReadOnlySpan<byte> payload) where T : unmanaged
    {
        ref byte source = ref MemoryMarshal.GetReference(payload);
        ref byte previous = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(current));
        uint length = (uint)payload.Length;

        if (length > 96)
            return CopyImmutableGroups(current, ref source, ref previous, length);

        // Compare complete windows, then reload only on a miss. Holding vectors across
        // the allocation would spill them. Overlapping windows store identical bytes.
        if (length <= 16)
        {
            nuint last = length - 8;
            var head = Vector64.LoadUnsafe(ref source) ^ Vector64.LoadUnsafe(ref previous);
            var tail = Vector64.LoadUnsafe(ref source, last) ^ Vector64.LoadUnsafe(ref previous, last);
            if ((head | tail) == Vector64<byte>.Zero)
                return current;

            ref byte destination = ref Allocate(current.Length, out var array);
            Vector64.LoadUnsafe(ref source).StoreUnsafe(ref destination);
            Vector64.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
            return array;
        }

        if (length <= 32)
        {
            nuint last = length - 16;
            var head = Vector128.LoadUnsafe(ref source) ^ Vector128.LoadUnsafe(ref previous);
            var tail = Vector128.LoadUnsafe(ref source, last) ^ Vector128.LoadUnsafe(ref previous, last);
            if ((head | tail) == Vector128<byte>.Zero)
                return current;

            ref byte destination = ref Allocate(current.Length, out var array);
            Vector128.LoadUnsafe(ref source).StoreUnsafe(ref destination);
            Vector128.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
            return array;
        }

        if (length <= 64)
        {
            nuint last = length - 32;
            var head = Vector256.LoadUnsafe(ref source) ^ Vector256.LoadUnsafe(ref previous);
            var tail = Vector256.LoadUnsafe(ref source, last) ^ Vector256.LoadUnsafe(ref previous, last);
            if (BothHalvesZero(head | tail))
                return current;

            ref byte destination = ref Allocate(current.Length, out var array);
            Vector256.LoadUnsafe(ref source).StoreUnsafe(ref destination);
            Vector256.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
            return array;
        }
        else
        {
            // For 65 to 96 bytes the last 32-byte window overlaps or adjoins the first 64.
            nuint last = length - 32;
            var head = Difference64(ref source, ref previous, 0);
            var tail = Vector256.LoadUnsafe(ref source, last) ^ Vector256.LoadUnsafe(ref previous, last);
            if (BothHalvesZero(head | tail))
                return current;

            ref byte destination = ref Allocate(current.Length, out var array);
            CopySliceGroup(ref destination, ref source, 0);
            Vector256.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
            return array;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte Allocate(int count, out T[] array)
        {
            array = new T[count];
            return ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
        }
    }

    /// <summary>Compares complete ARM64 groups before reusing a validated immutable array.</summary>
    /// <typeparam name="T">The native element type.</typeparam>
    /// <param name="current">The retained immutable storage.</param>
    /// <param name="source">The start of the checked input.</param>
    /// <param name="previous">The start of the retained array.</param>
    /// <param name="length">The complete width of both ranges, between 97 and 1024 bytes.</param>
    /// <returns>The unchanged storage or a private copy.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T[] CopyImmutableGroups<T>(T[] current, ref byte source, ref byte previous, nuint length) where T : unmanaged
    {
        // A mismatch at any probe rules out reuse. A hit still needs every byte below.
        nuint last = length - 64;
        nuint end = length - sizeof(uint);
        nuint middle = length / 2;
        if (Unsafe.ReadUnaligned<uint>(ref source) == Unsafe.ReadUnaligned<uint>(ref previous) &&
            Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, end)) ==
                Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref previous, end)) &&
            Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, middle)) ==
                Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref previous, middle)))
        {
            if (length > 512)
            {
                // Stop at the first different block. Clamp the last load to the checked end,
                // so an incomplete tail can overlap the preceding block without leaving the range.
                nuint final = length - 128;
                nuint offset = 0;
                while (EqualBlock(ref Unsafe.Add(ref source, offset), ref Unsafe.Add(ref previous, offset), 0))
                {
                    if (offset == final)
                        return current;
                    offset = Math.Min(final, offset + 128);
                }
            }
            else
            {
                // In the shorter range, reduce the complete 64-byte groups only once.
                var bits = Difference64(ref source, ref previous, 0) |
                    Difference64(ref Unsafe.Add(ref source, last), ref Unsafe.Add(ref previous, last), 0);
                if (length > 128)
                {
                    bits |= Difference64(ref source, ref previous, 64);
                    for (nuint offset = 128; offset < last; offset += 64)
                        bits |= Difference64(ref Unsafe.Add(ref source, offset), ref Unsafe.Add(ref previous, offset), 0);
                }
                if (BothHalvesZero(bits))
                    return current;
            }
        }

        var array = new T[current.Length];
        ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
        CopySliceGroup(ref destination, ref source, 0);
        if (length > 128)
        {
            CopySliceGroup(ref destination, ref source, 64);
            for (nuint offset = 128; offset < last; offset += 64)
                CopySliceGroup(ref Unsafe.Add(ref destination, offset), ref Unsafe.Add(ref source, offset), 0);
        }
        CopySliceGroup(ref Unsafe.Add(ref destination, last), ref Unsafe.Add(ref source, last), 0);
        return array;
    }

    /// <summary>Copies a complete, validated list payload to private backing storage.</summary>
    /// <typeparam name="T">The unmanaged element type.</typeparam>
    /// <param name="count">The positive element count.</param>
    /// <param name="payload">Exactly the checked bytes of all elements.</param>
    /// <returns>The fully populated array.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static T[] CopyBlockUnaligned<T>(int count, scoped ReadOnlySpan<byte> payload) where T : unmanaged
    {
        System.Diagnostics.Debug.Assert(count > 0 && (long)count * Unsafe.SizeOf<T>() == payload.Length);
        // The upper bound leaves 64 bytes for the array header and allocation alignment
        // before ordinary list allocation becomes preferable again.
        if (AdvSimd.Arm64.IsSupported && payload.Length is >= 12 * 1024 and < 32 * 1024 - 64)
        {
            return CopyLargeList(count, payload);
        }

        var array = new T[count];
        ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array));
        CopyBlockUnaligned(ref destination, payload, destinationIsNew: true);
        return array;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static T[] CopyLargeList(int count, ReadOnlySpan<byte> payload)
        {
            var items = AllocateUninitializedArray<T>(count);
            ref byte first = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
            CopyDisjointArm64(ref first, ref MemoryMarshal.GetReference(payload), (uint)payload.Length);
            return items;
        }
    }

    /// <summary>Copies a checked, disjoint ARM64 slice in groups of eight 128-bit vectors.</summary>
    /// <param name="destination">The first byte of the writable slice.</param>
    /// <param name="source">The first byte of the readable slice.</param>
    /// <param name="count">The complete byte width of both ranges, between 4 and 32 KiB.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyDisjointArm64(ref byte destination, ref byte source, nuint count)
    {
        nuint last = count - 128;
        CopySliceGroup(ref destination, ref source, 0);

        // The first group covers the 1..64 byte prefix. Relocation only affects alignment.
        nuint address = (nuint)Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref destination);
        nuint offset = (~address & 63) + 1;
        do
        {
            CopySliceGroup(ref destination, ref source, offset);
            CopySliceGroup(ref destination, ref source, offset + 64);
            offset += 128;
        } while (offset < last);

        // The final group pair covers any remaining bytes and ends at the checked boundary.
        CopySliceGroup(ref destination, ref source, last);
        CopySliceGroup(ref destination, ref source, last + 64);
    }

    /// <summary>Copies one complete 64-byte group between disjoint slice ranges.</summary>
    /// <param name="destination">The first output byte.</param>
    /// <param name="source">The first input byte.</param>
    /// <param name="offset">The start of a group fully inside both ranges.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopySliceGroup(ref byte destination, ref byte source, nuint offset)
    {
        var a = Vector128.LoadUnsafe(ref source, offset);
        var b = Vector128.LoadUnsafe(ref source, offset + 16);
        var c = Vector128.LoadUnsafe(ref source, offset + 32);
        var d = Vector128.LoadUnsafe(ref source, offset + 48);
        a.StoreUnsafe(ref destination, offset);
        b.StoreUnsafe(ref destination, offset + 16);
        c.StoreUnsafe(ref destination, offset + 32);
        d.StoreUnsafe(ref destination, offset + 48);
    }
#endif

    /// <summary>Copies a collection payload after the writer has proved its capacity.</summary>
    /// <param name="destination">The first writable byte of the complete reserved range.</param>
    /// <param name="source">The first readable byte of the non-overlapping source.</param>
    /// <param name="count">The complete byte width.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyCollectionPayload(ref byte destination, ref byte source, uint count)
    {
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated)
        {
            if (AdvSimd.Arm64.IsSupported && unchecked(count - 16u) <= 48u)
            {
                // The end blocks overlap for 16..31 bytes. Above 32 bytes the two inner blocks
                // cover the gap, with the last load and store ending exactly at the payload end.
                var head = Vector128.LoadUnsafe(ref source);
                var tail = Vector128.LoadUnsafe(ref source, count - 16u);
                if (count > 32)
                {
                    var second = Vector128.LoadUnsafe(ref source, 16);
                    var penultimate = Vector128.LoadUnsafe(ref source, count - 32u);
                    second.StoreUnsafe(ref destination, 16);
                    penultimate.StoreUnsafe(ref destination, count - 32u);
                }
                head.StoreUnsafe(ref destination);
                tail.StoreUnsafe(ref destination, count - 16u);
                return;
            }
            if (count <= LuminKernelPolicy.ShortCopyLimit)
            {
                CopyShortBlock(ref destination, ref source, count);
                return;
            }
            if (Vector256.IsHardwareAccelerated && count < 256)
            {
                CopyShortCollection(ref destination, ref source, count);
                return;
            }
        }
#endif
        CopyCollectionPayloadFallback(ref destination, ref source, count);
    }

#if NET8_0_OR_GREATER
    /// <summary>Copies a short collection in a leaf loop separate from the processor-specific copy policy.</summary>
    /// <param name="destination">The start of the reserved range.</param>
    /// <param name="source">The start of the non-overlapping payload.</param>
    /// <param name="count">The complete byte count, from 33 through 255.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyShortCollection(ref byte destination, ref byte source, uint count)
    {
        // At least one full vector precedes the end. Only the final store can overlap a previous one.
        nuint tail = count - (nuint)Vector256<byte>.Count;
        nuint offset = 0;
        do
        {
            Vector256.LoadUnsafe(ref source, offset).StoreUnsafe(ref destination, offset);
            offset += (nuint)Vector256<byte>.Count;
        }
        while (offset < tail);
        Vector256.LoadUnsafe(ref source, tail).StoreUnsafe(ref destination, tail);
    }
#endif

    /// <summary>Keeps runtime copy policy dispatch outside the inlined short collection path.</summary>
    /// <param name="destination">The first writable byte of the reserved payload.</param>
    /// <param name="source">The first readable byte of the complete source.</param>
    /// <param name="count">The complete payload width.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyCollectionPayloadFallback(ref byte destination, ref byte source, uint count)
        => CopyBlockUnaligned(ref destination, ref source, count, destinationIsNew: false, collection: true);

    /// <summary>Copies the exact bytes into a destination that was just allocated and will be fully overwritten.</summary>
    /// <param name="destination">The first writable byte of the complete fresh destination range.</param>
    /// <param name="src">The first readable byte of the complete source range.</param>
    /// <param name="byteCount">The exact byte count; zero does not access either reference.</param>
    /// <param name="destinationIsNew">Whether the destination was newly allocated and is not yet in cache.</param>
    /// <remarks>
    /// Fresh destinations above the inline short range use the runtime block copy: vector stores
    /// read newly allocated lines before writing them, while the runtime copy writes complete lines.
    /// Reused destinations keep the aligned medium schedule. The same caller contracts as the public overload apply.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyBlockUnaligned(ref byte destination, ref byte src, uint byteCount, bool destinationIsNew)
        => CopyBlockUnaligned(ref destination, ref src, byteCount, destinationIsNew, collection: false);

    /// <summary>Shares the copy policy across general callers and the outlined collection path.</summary>
    /// <param name="destination">The start of the writable range.</param>
    /// <param name="src">The start of the non-overlapping source.</param>
    /// <param name="byteCount">The complete byte count.</param>
    /// <param name="destinationIsNew">Whether the destination was newly allocated.</param>
    /// <param name="collection">Whether the caller already handled the short collection sizes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyBlockUnaligned(ref byte destination, ref byte src, uint byteCount, bool destinationIsNew, bool collection)
    {
#if NETSTANDARD2_1
        if (Unsafe.SizeOf<IntPtr>() == 8 && byteCount >= 16 &&
            (byteCount <= LuminKernelPolicy.ShortCopyLimit
                ? global::LuminPack.Core.LuminPackBurst.TryCopy(ref destination, ref src, byteCount)
                : !destinationIsNew && global::LuminPack.Core.LuminPackBurst.TryCopyPayload(ref destination, ref src, byteCount, collection)))
            return;
#endif
#if NET8_0_OR_GREATER
        if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated)
        {
            if (!collection && LuminKernelPolicy.UseShortCopy(true, true, Vector256.IsHardwareAccelerated, Vector512.IsHardwareAccelerated, byteCount))
            {
                // A fixed field group of exactly one lane needs neither a scalar pair nor a tail.
                if (byteCount == Vector128<byte>.Count)
                    Vector128.LoadUnsafe(ref src).StoreUnsafe(ref destination);
                else
                    CopyShortBlock(ref destination, ref src, byteCount);
                return;
            }

            if (!destinationIsNew)
            {
#if NET10_0_OR_GREATER
                if (!collection && byteCount is > 32 and < 64 &&
                    (AdvSimd.Arm64.IsSupported || (Avx2.IsSupported &&
                        (!Avx512F.IsSupported || MemoryProfile.Processor == LuminKernelPolicy.ProcessorClass.AmdZen5))))
                {
                    // Through 48 bytes, the 32-byte head and 16-byte tail meet or overlap.
                    // All repeated stores read the same bytes from the disjoint source.
                    Unsafe.CopyBlockUnaligned(ref destination, ref src, 32);
                    if (Avx2.IsSupported && byteCount > 48)
                    {
                        nuint tail = byteCount - 32;
                        Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref src, tail), 32);
                    }
                    else
                    {
                        // Keep the middle ARM64 lane at offset 32 for unaligned lengths above 48.
                        if (byteCount > 48)
                            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, 32), ref Unsafe.Add(ref src, 32), 16);
                        nuint tail = byteCount - 16;
                        Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref src, tail), 16);
                    }
                    return;
                }
#endif

                // The short path above handled zero bytes, the only width an unused range matches.
                if (Vector512.IsHardwareAccelerated && MemoryProfile.Copy.Wide(byteCount))
                {
                    CopyWideBlock(ref destination, ref src, byteCount);
                    return;
                }

                if (MemoryProfile.Copy.Medium(byteCount))
                {
                    // Only the outlined collection path can absorb this loop without growing every caller.
                    if (collection)
                        CopyMediumBlockCore(ref destination, ref src, byteCount);
                    else
                        CopyMediumBlock(ref destination, ref src, byteCount);
                    return;
                }
            }

            // if ((Avx2.IsSupported || Avx512F.IsSupported) && byteCount >= 1024 * 1024)
            // {
            //     CopyStreamingBlock(ref destination, ref src, byteCount);
            //     return;
            // }
        }
#endif
        Unsafe.CopyBlockUnaligned(ref destination, ref src, byteCount);
    }

#if NET8_0_OR_GREATER
    /// <summary>Copies 80 bytes through 32 KiB with 256-bit loads and destination-aligned stores.</summary>
    /// <param name="destination">The valid writable byte range.</param>
    /// <param name="source">The valid readable non-overlapping byte range.</param>
    /// <param name="count">A byte count from 80 through 32 KiB.</param>
    /// <remarks>The first and final vectors are stored unaligned and overlap the aligned body; every access stays inside the
    /// two complete ranges. The alignment is only a position hint: a relocation during the copy changes speed, not bytes.</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyMediumBlock(ref byte destination, ref byte source, uint count)
        => CopyMediumBlockCore(ref destination, ref source, count);

    /// <summary>Runs the processor-selected medium copy schedule with a bounded first and last vector.</summary>
    /// <param name="destination">The valid writable byte range.</param>
    /// <param name="source">The valid readable non-overlapping byte range.</param>
    /// <param name="count">A byte count from 80 through 32 KiB.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyMediumBlockCore(ref byte destination, ref byte source, uint count)
    {
        Vector256.LoadUnsafe(ref source).StoreUnsafe(ref destination);
        nuint last = count - (nuint)Vector256<byte>.Count;
        // Complement the address bits to avoid the .NET 11 JIT fallback when computing the next vector boundary.
        nuint address = (nuint)Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref destination);
        nuint offset = (~address & (nuint)(Vector256<byte>.Count - 1)) + 1;
        for (; offset + 3 * (nuint)Vector256<byte>.Count <= last; offset += 4 * (nuint)Vector256<byte>.Count)
        {
            var first = Vector256.LoadUnsafe(ref source, offset);
            var second = Vector256.LoadUnsafe(ref source, offset + (nuint)Vector256<byte>.Count);
            var third = Vector256.LoadUnsafe(ref source, offset + 2 * (nuint)Vector256<byte>.Count);
            var fourth = Vector256.LoadUnsafe(ref source, offset + 3 * (nuint)Vector256<byte>.Count);
            first.StoreUnsafe(ref destination, offset);
            second.StoreUnsafe(ref destination, offset + (nuint)Vector256<byte>.Count);
            third.StoreUnsafe(ref destination, offset + 2 * (nuint)Vector256<byte>.Count);
            fourth.StoreUnsafe(ref destination, offset + 3 * (nuint)Vector256<byte>.Count);
        }

        for (; offset <= last; offset += (nuint)Vector256<byte>.Count)
            Vector256.LoadUnsafe(ref source, offset).StoreUnsafe(ref destination, offset);
        Vector256.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
    }

    /// <summary>The processor class and the copy and allocation thresholds measured for it, read once.</summary>
    /// <remarks>The vendor comes from CPUID leaf 0 and the AMD family from leaf 1 (base family plus extended family when the
    /// base is 0Fh). Family 1Ah is Zen 5; Zen 3 and Zen 4 report 19h. Without x86 the class is <c>Other</c>.</remarks>
    private static class MemoryProfile
    {
        /// <summary>The processor class.</summary>
        internal static readonly LuminKernelPolicy.ProcessorClass Processor = Detect();

        /// <summary>The reused-destination copy ranges.</summary>
        internal static readonly LuminKernelPolicy.CopyRanges Copy = LuminKernelPolicy.SelectCopyRanges(
            Unsafe.SizeOf<IntPtr>() == 8, Vector256.IsHardwareAccelerated, Vector512.IsHardwareAccelerated, Processor);

        /// <summary>The smallest array, in bytes, allocated without zeroing.</summary>
        internal static readonly ulong ZeroedArrayLimit = LuminKernelPolicy.SelectZeroedArrayLimit(Processor);

        /// <summary>Classifies the processor from its CPUID vendor string and family.</summary>
        /// <returns>The measured class, or <c>Other</c>.</returns>
        private static LuminKernelPolicy.ProcessorClass Detect()
        {
            if (!X86Base.IsSupported)
                return LuminKernelPolicy.ProcessorClass.Other;
            (_, int ebx, int ecx, int edx) = X86Base.CpuId(0, 0);
            // "Genu" "ineI" "ntel" and "Auth" "enti" "cAMD" in EBX, EDX, ECX.
            if (ebx == 0x756E6547 && edx == 0x49656E69 && ecx == 0x6C65746E)
                return LuminKernelPolicy.ProcessorClass.Intel;
            if (ebx != 0x68747541 || edx != 0x69746E65 || ecx != 0x444D4163)
                return LuminKernelPolicy.ProcessorClass.Other;
            int signature = X86Base.CpuId(1, 0).Eax;
            int family = (signature >> 8) & 0xF;
            if (family == 0xF)
                family += (signature >> 20) & 0xFF;
            return family == 0x1A ? LuminKernelPolicy.ProcessorClass.AmdZen5 : LuminKernelPolicy.ProcessorClass.Amd;
        }
    }

    /// <summary>Copies 128 bytes through 32 KiB with 512-bit loads and destination-aligned stores.</summary>
    /// <param name="destination">The valid writable byte range.</param>
    /// <param name="source">The valid readable non-overlapping byte range.</param>
    /// <param name="count">A byte count from 128 through 32 KiB.</param>
    /// <remarks>The same schedule as <see cref="CopyMediumBlockCore"/> at twice the width: the first and final vectors are stored
    /// unaligned and overlap the aligned body, and every access stays inside the two complete ranges. The alignment is only a
    /// position hint: a relocation during the copy changes speed, not bytes. <see cref="global::LuminPack.Code.LuminKernelPolicy"/> records where it
    /// beats the 256-bit schedule and the runtime copy (Intel with 512-bit vectors from 128 bytes, Zen 5 from 512 bytes
    /// through 24 KiB).</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyWideBlock(ref byte destination, ref byte source, uint count)
    {
        Vector512.LoadUnsafe(ref source).StoreUnsafe(ref destination);
        nuint last = count - (nuint)Vector512<byte>.Count;
        // Complement the address bits to avoid the .NET 11 JIT fallback when computing the next vector boundary.
        nuint address = (nuint)Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref destination);
        nuint offset = (~address & (nuint)(Vector512<byte>.Count - 1)) + 1;
        for (; offset + 3 * (nuint)Vector512<byte>.Count <= last; offset += 4 * (nuint)Vector512<byte>.Count)
        {
            var first = Vector512.LoadUnsafe(ref source, offset);
            var second = Vector512.LoadUnsafe(ref source, offset + (nuint)Vector512<byte>.Count);
            var third = Vector512.LoadUnsafe(ref source, offset + 2 * (nuint)Vector512<byte>.Count);
            var fourth = Vector512.LoadUnsafe(ref source, offset + 3 * (nuint)Vector512<byte>.Count);
            first.StoreUnsafe(ref destination, offset);
            second.StoreUnsafe(ref destination, offset + (nuint)Vector512<byte>.Count);
            third.StoreUnsafe(ref destination, offset + 2 * (nuint)Vector512<byte>.Count);
            fourth.StoreUnsafe(ref destination, offset + 3 * (nuint)Vector512<byte>.Count);
        }

        for (; offset <= last; offset += (nuint)Vector512<byte>.Count)
            Vector512.LoadUnsafe(ref source, offset).StoreUnsafe(ref destination, offset);
        Vector512.LoadUnsafe(ref source, last).StoreUnsafe(ref destination, last);
    }

    /// <summary>Copies at most 32 bytes with exact cached lanes and no long vector loop.</summary>
    /// <param name="destination">The valid writable byte range.</param>
    /// <param name="source">The valid readable non-overlapping byte range.</param>
    /// <param name="count">A byte count from zero through 32.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyShortBlock(ref byte destination, ref byte source, uint count)
    {
        if (count <= 16)
        {
            CopyScalarBlock(ref destination, ref source, count);
            return;
        }

        // This range needs only 128-bit lanes. Keep it inline without introducing the dirty
        // upper 256-bit state that the former outlined helper had to clear.
        Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<Vector128<byte>>(ref source));
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, (nint)(count - 16)),
            Unsafe.ReadUnaligned<Vector128<byte>>(ref Unsafe.Add(ref source, (nint)(count - 16))));
    }

    /// <summary>Copies 8 to 16 bytes on a 64-bit target. Both words are read before either store.</summary>
    /// <param name="destination">The start of the writable range.</param>
    /// <param name="source">The start of the readable range, possibly overlapping the destination.</param>
    /// <param name="count">The exact number of bytes in each range.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyWordPair(ref byte destination, ref byte source, uint count)
    {
        nuint last = count - sizeof(ulong);
        ulong head = Unsafe.ReadUnaligned<ulong>(ref source);
        ulong tail = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, last));
        Unsafe.WriteUnaligned(ref destination, head);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, last), tail);
    }

    /// <summary>Copies at most sixteen bytes with scalar head and tail accesses inside the ranges.</summary>
    /// <param name="destination">The valid writable range on a 64-bit target.</param>
    /// <param name="source">The valid readable non-overlapping range.</param>
    /// <param name="count">A byte count from zero through sixteen.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyScalarBlock(ref byte destination, ref byte source, uint count)
    {
        if (count >= 8)
        {
            CopyWordPair(ref destination, ref source, count);
        }
        else if (count >= 4)
        {
            uint head = Unsafe.ReadUnaligned<uint>(ref source);
            uint tail = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, (nuint)(count - 4)));
            Unsafe.WriteUnaligned(ref destination, head);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, (nuint)(count - 4)), tail);
        }
        else if (count >= 2)
        {
            ushort head = Unsafe.ReadUnaligned<ushort>(ref source);
            byte tail = Unsafe.Add(ref source, (nuint)(count - 1));
            Unsafe.WriteUnaligned(ref destination, head);
            Unsafe.Add(ref destination, (nuint)(count - 1)) = tail;
        }
        else if (count != 0)
        {
            destination = source;
        }
    }

    /// <summary>Copies a large block with aligned full-line NT stores and a fence before unpinning.</summary>
    /// <param name="destination">The writable range pinned within this helper.</param>
    /// <param name="source">The complete readable non-overlapping range.</param>
    /// <param name="count">The exact byte count, at least one MiB, on x64 AVX2 or preferred AVX-512.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void CopyStreamingBlock(ref byte destination, ref byte source, uint count)
    {
        fixed (byte* destinationPointer = &destination)
        {
            byte* target = destinationPointer;
            ref byte input = ref source;
            uint prefix = (uint)(unchecked((nuint)0 - (nuint)target) & 63);
            if (prefix != 0)
            {
                CopyBlockUnaligned(ref *target, ref input, prefix);
                target += prefix;
                input = ref Unsafe.Add(ref input, (nint)prefix);
                count -= prefix;
            }

            if (Vector512.IsHardwareAccelerated && Avx512F.IsSupported)
            {
                while (count >= 256)
                {
                    Vector512<byte> a = Vector512.LoadUnsafe(ref input);
                    Vector512<byte> b = Vector512.LoadUnsafe(ref input, 64);
                    Vector512<byte> c = Vector512.LoadUnsafe(ref input, 128);
                    Vector512<byte> d = Vector512.LoadUnsafe(ref input, 192);
                    Avx512F.StoreAlignedNonTemporal(target, a);
                    Avx512F.StoreAlignedNonTemporal(target + 64, b);
                    Avx512F.StoreAlignedNonTemporal(target + 128, c);
                    Avx512F.StoreAlignedNonTemporal(target + 192, d);
                    target += 256;
                    input = ref Unsafe.Add(ref input, (nint)256);
                    count -= 256;
                }

                while (count >= 64)
                {
                    Avx512F.StoreAlignedNonTemporal(target, Vector512.LoadUnsafe(ref input));
                    target += 64;
                    input = ref Unsafe.Add(ref input, (nint)64);
                    count -= 64;
                }
            }
            else
            {
                while (count >= 256)
                {
                    Vector256<byte> a = Vector256.LoadUnsafe(ref input);
                    Vector256<byte> b = Vector256.LoadUnsafe(ref input, 32);
                    Vector256<byte> c = Vector256.LoadUnsafe(ref input, 64);
                    Vector256<byte> d = Vector256.LoadUnsafe(ref input, 96);
                    Vector256<byte> e = Vector256.LoadUnsafe(ref input, 128);
                    Vector256<byte> f = Vector256.LoadUnsafe(ref input, 160);
                    Vector256<byte> g = Vector256.LoadUnsafe(ref input, 192);
                    Vector256<byte> h = Vector256.LoadUnsafe(ref input, 224);
                    Avx.StoreAlignedNonTemporal(target, a);
                    Avx.StoreAlignedNonTemporal(target + 32, b);
                    Avx.StoreAlignedNonTemporal(target + 64, c);
                    Avx.StoreAlignedNonTemporal(target + 96, d);
                    Avx.StoreAlignedNonTemporal(target + 128, e);
                    Avx.StoreAlignedNonTemporal(target + 160, f);
                    Avx.StoreAlignedNonTemporal(target + 192, g);
                    Avx.StoreAlignedNonTemporal(target + 224, h);
                    target += 256;
                    input = ref Unsafe.Add(ref input, (nint)256);
                    count -= 256;
                }

                while (count >= 64)
                {
                    Avx.StoreAlignedNonTemporal(target, Vector256.LoadUnsafe(ref input));
                    Avx.StoreAlignedNonTemporal(target + 32, Vector256.LoadUnsafe(ref input, 32));
                    target += 64;
                    input = ref Unsafe.Add(ref input, (nint)64);
                    count -= 64;
                }

            }

            if (count != 0)
                CopyBlockUnaligned(ref *target, ref input, count);
            Sse.StoreFence();
        }
    }
#endif
}
