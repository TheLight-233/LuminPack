using System;
using System.ComponentModel;
using LuminPack.Core;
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
    /// <summary>Copies the prefix of a dense Version dictionary with a proved entry layout.</summary>
    /// <typeparam name="TValue">The primitive value type.</typeparam>
    /// <param name="target">The reserved packed output, disjoint from the entries.</param>
    /// <param name="entry">The first validated live entry.</param>
    /// <param name="count">The complete number of pairs available at both addresses.</param>
    /// <returns>The number of pairs copied before the scalar suffix.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CopyVersionDensePairPrefix<TValue>(ref byte target, ref DictionaryView<int, TValue>.Entry entry,
        int count) where TValue : unmanaged
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || count < 16)
            return 0;

        ref byte start = ref Unsafe.As<DictionaryView<int, TValue>.Entry, byte>(ref entry);
        ref byte key = ref Unsafe.As<int, byte>(ref entry.Key);
        ref byte value = ref Unsafe.As<TValue, byte>(ref entry.Value);
        if (Unsafe.ByteOffset(ref start, ref key) != (nint)8)
            return 0;

        int stride = Unsafe.SizeOf<DictionaryView<int, TValue>.Entry>();
        if (typeof(TValue) == typeof(byte) && stride == 16 && Unsafe.ByteOffset(ref start, ref value) == (nint)12)
        {
            // Four independent loads per iteration. Leave the last pair for the exact store that
            // overwrites the three spare bytes of the preceding word within the reserved payload.
            int i = 0;
            for (; i <= count - 5; i += 4)
            {
                Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<ulong>(ref key));
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 5), Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref key, 16)));
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 10), Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref key, 32)));
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 15), Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref key, 48)));
                target = ref Unsafe.Add(ref target, 20);
                key = ref Unsafe.Add(ref key, 64);
            }
            for (; i < count - 1; i++)
            {
                Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<ulong>(ref key));
                target = ref Unsafe.Add(ref target, sizeof(int) + sizeof(byte));
                key = ref Unsafe.Add(ref key, 16);
            }
            return count - 1;
        }

        if (Unsafe.SizeOf<TValue>() != sizeof(ulong) || stride != 24 ||
            Unsafe.ByteOffset(ref start, ref value) != (nint)16)
            return 0;
#if NETSTANDARD2_1
        if (LuminPackBurst.TryTransferCollection(ref key, ref target, count, 2))
            return count - 1;
#endif
        CopyVersionPairLanes(ref key, ref target, count);
        return count - 1;
    }

    /// <summary>Removes the four-byte gap in each pair. The caller writes the final pair exactly.</summary>
    /// <param name="key">First key in the validated 24-byte entries.</param>
    /// <param name="target">Packed 12-byte records.</param><param name="count">Complete records, including the last.</param>
    private static void CopyVersionPairLanes(ref byte key, ref byte target, int count)
    {
#if NET8_0_OR_GREATER
        if (Internal.Simd128.CanShuffle)
        {
            var mask = Vector128.Create((byte)0, 1, 2, 3, 8, 9, 10, 11, 12, 13, 14, 15, 0x80, 0x80, 0x80, 0x80);
            // Overlap only the unused four bytes of each shuffled lane. A full pair always follows.
            int i = 0;
            for (; i <= count - 5; i += 4)
            {
                var a = Internal.Simd128.Shuffle(Vector128.LoadUnsafe(ref key), mask);
                var b = Internal.Simd128.Shuffle(Vector128.LoadUnsafe(ref key, 24), mask);
                var c = Internal.Simd128.Shuffle(Vector128.LoadUnsafe(ref key, 48), mask);
                var d = Internal.Simd128.Shuffle(Vector128.LoadUnsafe(ref key, 72), mask);
                a.StoreUnsafe(ref target);
                b.StoreUnsafe(ref target, 12);
                c.StoreUnsafe(ref target, 24);
                d.StoreUnsafe(ref target, 36);
                target = ref Unsafe.Add(ref target, 48);
                key = ref Unsafe.Add(ref key, 96);
            }
            for (; i < count - 1; i++)
            {
                Internal.Simd128.Shuffle(Vector128.LoadUnsafe(ref key), mask).StoreUnsafe(ref target);
                target = ref Unsafe.Add(ref target, 12);
                key = ref Unsafe.Add(ref key, 24);
            }
            return;
        }
#endif
        for (int i = 0; i < count - 1; i++)
        {
            Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<uint>(ref key));
            CopyPairWord(ref Unsafe.Add(ref key, 8), ref Unsafe.Add(ref target, 4));
            target = ref Unsafe.Add(ref target, 12);
            key = ref Unsafe.Add(ref key, 24);
        }
    }

    /// <summary>Transfers a packed key and value as one word or a bounded block on narrow targets.</summary>
    /// <param name="source">Eight input bytes.</param><param name="target">Eight output bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyPairWord(ref byte source, ref byte target)
    {
        if (Unsafe.SizeOf<IntPtr>() == 8)
            Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<ulong>(ref source));
        else
            LuminPackMarshal.CopyBlockUnaligned(ref target, ref source, sizeof(ulong));
    }

    /// <summary>Expands packed raw pairs into the already allocated, unpublished entries of a fresh dictionary.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="payload">The complete pair bytes validated by the reader.</param>
    /// <param name="view">The validated view of the fresh dictionary.</param>
    /// <param name="count">The number of wire pairs and empty entry slots.</param>
    /// <returns>Whether the complete entry range was populated for the existing bucket builder.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryExpandDenseRawPairs<TKey, TValue>(scoped ReadOnlySpan<byte> payload, DictionaryView<TKey, TValue> view, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        const int pairWidth = sizeof(ulong);
        if (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>() != pairWidth ||
            Unsafe.SizeOf<DictionaryView<TKey, TValue>.Entry>() != 2 * pairWidth ||
            count < 32 || count > 1024 || payload.Length < count * pairWidth ||
            !AdjacentPair<TKey, TValue>.Value || !AdjacentPair<TKey, TValue>.UpperHalf)
            return false;

        var entries = view._entries;
        if (view._count != 0 || entries is null || count > entries.Length)
            return false;
        var destination = MemoryMarshal.AsBytes(entries.AsSpan(0, count));
        if (destination.Overlaps(payload))
            return false;
        ref ulong pairs = ref Unsafe.As<byte, ulong>(ref MemoryMarshal.GetReference(payload));
        ref ulong target = ref Unsafe.As<byte, ulong>(ref MemoryMarshal.GetReference(destination));
#if NETSTANDARD2_1
        if (LuminPackBurst.TryTransferCollection(ref MemoryMarshal.GetReference(payload),
            ref MemoryMarshal.GetReference(destination), count, 1))
            return true;
#endif
        ExpandPairs(ref pairs, ref target, count);
        return true;
    }

    /// <summary>Copies a proven dense layout with the packed pair in the upper eight bytes of each 16-byte entry.</summary>
    /// <param name="entries">The first metadata lane, followed by the live entry array.</param>
    /// <param name="target">The first packed output pair.</param>
    /// <param name="count">The number of complete entries and available output pairs.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining | global::LuminPack.Utility.LuminPackJit.Optimized)]
    private static void CopyPackedDensePairLanes(ref ulong entries, ref ulong target, int count)
    {
        int i = 0;
#if NET8_0_OR_GREATER
        if (Avx512F.IsSupported)
        {
            var indices = Vector512.Create(1UL, 3UL, 5UL, 7UL, 9UL, 11UL, 13UL, 15UL);
            for (; i <= count - 8; i += 8)
            {
                nuint offset = (nuint)i * 2;
                var first = Vector512.LoadUnsafe(ref entries, offset);
                var second = Vector512.LoadUnsafe(ref entries, offset + 8);
                var pairs = Avx512F.PermuteVar8x64x2(first, indices, second);
                Vector512.StoreUnsafe(pairs, ref target, (nuint)i);
            }
        }
        if (Avx2.IsSupported)
        {
            for (; i <= count - 4; i += 4)
            {
                nuint offset = (nuint)i * 2;
                var first = Vector256.LoadUnsafe(ref entries, offset);
                var second = Vector256.LoadUnsafe(ref entries, offset + 4);
                // Unpack works within each 128-bit lane and yields pairs in order 0, 2, 1, 3.
                var unpacked = Avx2.UnpackHigh(first, second);
                var pairs = Avx2.Permute4x64(unpacked, 0xD8);
                Vector256.StoreUnsafe(pairs, ref target, (nuint)i);
            }
        }
        if (Sse2.IsSupported || AdvSimd.Arm64.IsSupported)
        {
            for (; i <= count - 2; i += 2)
            {
                nuint offset = (nuint)i * 2;
                var first = Vector128.LoadUnsafe(ref entries, offset);
                var second = Vector128.LoadUnsafe(ref entries, offset + 2);
                var pairs = Sse2.IsSupported
                    ? Sse2.UnpackHigh(first, second)
                    : AdvSimd.Arm64.ZipHigh(first, second);
                Vector128.StoreUnsafe(pairs, ref target, (nuint)i);
            }
        }
#endif
        for (; i < count; i++)
        {
            ref byte pair = ref Unsafe.As<ulong, byte>(ref Unsafe.Add(ref entries, (nint)i * 2 + 1));
            CopyPairWord(ref pair, ref Unsafe.As<ulong, byte>(ref Unsafe.Add(ref target, i)));
        }
    }

    /// <summary>Places each pair in the upper half of its entry, leaving zeroed metadata for the bucket builder.</summary>
    /// <param name="source">The first validated wire pair.</param>
    /// <param name="destination">The first empty entry's metadata lane.</param>
    /// <param name="count">The number of complete pairs and entries.</param>
    [MethodImpl(MethodImplOptions.NoInlining | global::LuminPack.Utility.LuminPackJit.Optimized)]
    private static void ExpandPairs(ref ulong source, ref ulong destination, int count)
    {
        int index = 0;
#if NET8_0_OR_GREATER
        if (Avx512F.IsSupported)
        {
            var zero = Vector512<ulong>.Zero;
            var first = Vector512.Create(0UL, 8UL, 0UL, 9UL, 0UL, 10UL, 0UL, 11UL);
            var second = Vector512.Create(0UL, 12UL, 0UL, 13UL, 0UL, 14UL, 0UL, 15UL);
            for (; index <= count - 8; index += 8)
            {
                nuint offset = (nuint)index;
                var pairs = Vector512.LoadUnsafe(ref source, offset);
                Avx512F.PermuteVar8x64x2(zero, first, pairs).StoreUnsafe(ref destination, offset * 2);
                Avx512F.PermuteVar8x64x2(zero, second, pairs).StoreUnsafe(ref destination, offset * 2 + 8);
            }
        }
        if (Avx2.IsSupported)
        {
            var zero = Vector256<ulong>.Zero;
            for (; index <= count - 4; index += 4)
            {
                nuint offset = (nuint)index;
                var pairs = Vector256.LoadUnsafe(ref source, offset);
                var low = Avx2.UnpackLow(zero, pairs);
                var high = Avx2.UnpackHigh(zero, pairs);
                Avx2.Permute2x128(low, high, 0x20).StoreUnsafe(ref destination, offset * 2);
                Avx2.Permute2x128(low, high, 0x31).StoreUnsafe(ref destination, offset * 2 + 4);
            }
        }
        if (Sse2.IsSupported || AdvSimd.Arm64.IsSupported)
        {
            var empty = Vector128<ulong>.Zero;
            for (; index <= count - 2; index += 2)
            {
                nuint offset = (nuint)index;
                var pairs = Vector128.LoadUnsafe(ref source, offset);
                var low = Sse2.IsSupported ? Sse2.UnpackLow(empty, pairs) : AdvSimd.Arm64.ZipLow(empty, pairs);
                var high = Sse2.IsSupported ? Sse2.UnpackHigh(empty, pairs) : AdvSimd.Arm64.ZipHigh(empty, pairs);
                low.StoreUnsafe(ref destination, offset * 2);
                high.StoreUnsafe(ref destination, offset * 2 + 2);
            }
        }
#endif
        for (; index < count; index++)
        {
            ref byte target = ref Unsafe.As<ulong, byte>(ref Unsafe.Add(ref destination, (nint)index * 2));
            // Keep the metadata identical to the vector expansion, including the final odd entry.
            Unsafe.WriteUnaligned(ref target, 0u);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref target, 4), 0u);
            CopyPairWord(ref Unsafe.As<ulong, byte>(ref Unsafe.Add(ref source, index)), ref Unsafe.Add(ref target, 8));
        }
    }
}
