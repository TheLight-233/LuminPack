using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif
using LuminPack.Core;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
#if NET8_0_OR_GREATER
    /// <summary>Retains a dense integer set if its entire checked input is identical in enumeration order.</summary>
    /// <typeparam name="T">An Int32 or UInt32 element.</typeparam>
    /// <param name="reader">The operation state following the count.</param>
    /// <param name="set">The existing destination, if any.</param>
    /// <param name="count">The validated item count.</param>
    /// <returns>True after consuming an exact match, otherwise false without consuming or changing anything.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static bool TryRetainIntegerSet<T>(scoped ref LuminPackReader reader, HashSet<T>? set, int count)
        where T : unmanaged
    {
        if (set is null || count < 16 || (typeof(T) != typeof(int) && typeof(T) != typeof(uint)) ||
            !TryGetHashSetTraversal(set, out var view) || view._count != count || view._freeCount != 0 ||
            view._comparer is not null || view._buckets is not { Length: > 0 })
            return false;

        int bytes = checked(count * sizeof(uint));
        reader.EnsureReadable(bytes);
        ref byte input = ref reader.CurrentReference;
        ref var entry = ref GetNotNullArrayReference(view._entries);
        int remaining = count;
        if ((Sse.IsSupported || Internal.Simd128.CanShuffle) && Unsafe.SizeOf<IntPtr>() == 8 &&
            Unsafe.SizeOf<HashSetView<T>.Entry>() == 3 * sizeof(uint) && DenseHashSetInt32Layout<T>.Available &&
            Unsafe.ByteOffset(ref Unsafe.As<HashSetView<T>.Entry, byte>(ref entry), ref Unsafe.As<T, byte>(ref entry.Value)) == 2 * sizeof(uint))
        {
            while (remaining >= 4)
            {
                var stored = ReadFourDenseHashSetInt32(ref Unsafe.As<HashSetView<T>.Entry, byte>(ref entry));
                if (stored != Vector128.LoadUnsafe(ref Unsafe.As<byte, uint>(ref input)))
                    return false;
                entry = ref Unsafe.Add(ref entry, 4);
                input = ref Unsafe.Add(ref input, 4 * sizeof(uint));
                remaining -= 4;
            }
        }
        while (remaining-- > 0)
        {
            if (Unsafe.As<T, uint>(ref entry.Value) != LuminPackReader.Read<uint>(ref input))
                return false;
            entry = ref Unsafe.Add(ref entry, 1);
            input = ref Unsafe.Add(ref input, sizeof(uint));
        }
        reader.Advance(bytes);
        // Match the version change of a complete Clear and refill even without any element stores.
        view._version = unchecked(view._version + count);
        return true;
    }
#endif

    /// <summary>Uses the checked dense entry layout to transfer groups of 32-bit values.</summary>
    /// <typeparam name="T">The raw hash-set element storage.</typeparam>
    /// <param name="destination">The first byte of the reserved payload.</param>
    /// <param name="entry">The first entry of the probed framework array.</param>
    /// <param name="count">The dense entry count.</param>
    /// <param name="capacity">The captured entry array length.</param>
    /// <returns>Whether this kernel wrote the complete payload.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryWriteDenseHashSetInt32<T>(scoped ref byte destination, scoped ref HashSetView<T>.Entry entry,
        int count, int capacity)
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || Unsafe.SizeOf<T>() != sizeof(uint) ||
            Unsafe.SizeOf<HashSetView<T>.Entry>() != 3 * sizeof(uint) || count < 16 || count > capacity ||
            !DenseHashSetInt32Layout<T>.Available)
            return false;

        ref byte source = ref Unsafe.As<HashSetView<T>.Entry, byte>(ref entry);
        ref byte value = ref Unsafe.As<T, byte>(ref entry.Value);
        if (Unsafe.ByteOffset(ref source, ref value) != (nint)(2 * sizeof(uint)))
            return false;

        nint displacement = Unsafe.ByteOffset(ref source, ref destination);
        if (displacement > -(nint)count * sizeof(uint) && displacement < (nint)count * (3 * sizeof(uint)))
            return false;

#if NETSTANDARD2_1
        if (LuminPackBurst.TryTransferCollection(ref source, ref destination, count, 3))
            return true;
#endif
        WriteDenseHashSetInt32(ref destination, ref source, count);
        return true;
    }

    /// <summary>Requires direct proof of the framework entry stride and value offset for vector loads.</summary>
    /// <typeparam name="T">The closed element storage type.</typeparam>
    private static class DenseHashSetInt32Layout<T>
    {
        /// <summary>Whether the current runtime exposes and matches the required entry layout.</summary>
        internal static readonly bool Available = Check();

        /// <summary>Probes the actual framework entry rather than relying on an unavailable-metadata fallback.</summary>
        /// <returns>Whether the runtime entry has the expected shape.</returns>
        private static bool Check()
        {
            if (LuminFieldLayout.FieldType(typeof(HashSet<T>), "_entries")?.GetElementType() is not { } entry ||
                LuminFieldLayout.ArrayStride(entry) != 3 * sizeof(uint))
                return false;
            return LuminFieldLayout.FieldType(entry, "Value") == typeof(T) &&
                LuminFieldLayout.ValueField(entry, "Value") == 2 * sizeof(uint);
        }
    }

    /// <summary>Extracts ordered values in groups of sixteen, eight or four 12-byte entries and writes the scalar tail.</summary>
    /// <param name="destination">The first byte in the reserved payload.</param>
    /// <param name="source">The first entry in the validated dense range.</param>
    /// <param name="count">The number of values to transfer.</param>
    [MethodImpl(MethodImplOptions.NoInlining | global::LuminPack.Utility.LuminPackJit.Optimized)]
    private static void WriteDenseHashSetInt32(ref byte destination, ref byte source, int count)
    {
#if NET8_0_OR_GREATER
        if (Avx512F.IsSupported)
        {
            // The first two blocks contain five values each, and the third block contains the remaining six.
            var firstTen = Vector512.Create(2U, 5U, 8U, 11U, 14U, 17U, 20U, 23U, 26U, 29U, 0U, 0U, 0U, 0U, 0U, 0U);
            var all = Vector512.Create(0U, 1U, 2U, 3U, 4U, 5U, 6U, 7U, 8U, 9U, 16U, 19U, 22U, 25U, 28U, 31U);
            while (count >= 16)
            {
                ref uint lanes = ref Unsafe.As<byte, uint>(ref source);
                var low = Vector512.LoadUnsafe(ref lanes);
                var middle = Vector512.LoadUnsafe(ref lanes, 16);
                var high = Vector512.LoadUnsafe(ref lanes, 32);
                var prefix = Avx512F.PermuteVar16x32x2(low, firstTen, middle);
                Avx512F.PermuteVar16x32x2(prefix, all, high).StoreUnsafe(ref Unsafe.As<byte, uint>(ref destination));
                source = ref Unsafe.Add(ref source, 192);
                destination = ref Unsafe.Add(ref destination, 16 * sizeof(uint));
                count -= 16;
            }
        }
        if (Avx2.IsSupported)
        {
            while (count >= 8)
            {
                var low = ReadFourDenseHashSetInt32(ref source);
                var high = ReadFourDenseHashSetInt32(ref Unsafe.Add(ref source, 48));
                Vector256.StoreUnsafe(Vector256.Create(low, high), ref Unsafe.As<byte, uint>(ref destination));
                source = ref Unsafe.Add(ref source, 96);
                destination = ref Unsafe.Add(ref destination, 8 * sizeof(uint));
                count -= 8;
            }
        }

        if (AdvSimd.Arm64.IsSupported)
        {
            // Four independent lookups cover 192 input bytes and let the JIT pair the output stores.
            while (count >= 16)
            {
                var a = ReadFourDenseHashSetInt32(ref source);
                var b = ReadFourDenseHashSetInt32(ref Unsafe.Add(ref source, 48));
                var c = ReadFourDenseHashSetInt32(ref Unsafe.Add(ref source, 96));
                var d = ReadFourDenseHashSetInt32(ref Unsafe.Add(ref source, 144));
                ref uint target = ref Unsafe.As<byte, uint>(ref destination);
                a.StoreUnsafe(ref target);
                b.StoreUnsafe(ref target, 4);
                c.StoreUnsafe(ref target, 8);
                d.StoreUnsafe(ref target, 12);
                source = ref Unsafe.Add(ref source, 192);
                destination = ref Unsafe.Add(ref destination, 16 * sizeof(uint));
                count -= 16;
            }
        }

        while (count >= 4 && (Sse.IsSupported || Internal.Simd128.CanShuffle))
        {
            Vector128.StoreUnsafe(ReadFourDenseHashSetInt32(ref source), ref Unsafe.As<byte, uint>(ref destination));
            source = ref Unsafe.Add(ref source, 48);
            destination = ref Unsafe.Add(ref destination, 4 * sizeof(uint));
            count -= 4;
        }

#endif
        if (Unsafe.SizeOf<IntPtr>() == 8)
        {
            while (count >= 2)
            {
                ulong a = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 8));
                ulong b = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 20));
                Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? a | (b << 32) : (a << 32) | b);
                source = ref Unsafe.Add(ref source, 24);
                destination = ref Unsafe.Add(ref destination, 8);
                count -= 2;
            }
        }
        while (count != 0)
        {
            Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 8)));
            source = ref Unsafe.Add(ref source, 12);
            destination = ref Unsafe.Add(ref destination, sizeof(uint));
            count--;
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Extracts four ordered values from four complete 12-byte entries.</summary>
    /// <param name="source">The first byte of the four entries.</param>
    /// <returns>The packed 32-bit values.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> ReadFourDenseHashSetInt32(ref byte source)
    {
        // Each load starts at a value and ends at the next value, in a complete pair of entries.
        var first = Vector128.LoadUnsafe(ref Unsafe.Add(ref source, 8));
        var second = Vector128.LoadUnsafe(ref Unsafe.Add(ref source, 32));
        if (Sse.IsSupported)
            return Sse.Shuffle(first.AsSingle(), second.AsSingle(), 0xCC).AsUInt32();
        if (AdvSimd.Arm64.IsSupported)
        {
            // Take lanes zero and three from each complete pair of entries.
            var indices = Vector128.Create((byte)0, 1, 2, 3, 12, 13, 14, 15, 16, 17, 18, 19, 28, 29, 30, 31);
            return AdvSimd.Arm64.VectorTableLookup((first, second), indices).AsUInt32();
        }
        var mask = Vector128.Create((byte)0, 1, 2, 3, 12, 13, 14, 15, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80);
        return Vector128.Create(Internal.Simd128.Shuffle(first, mask).GetLower(),
            Internal.Simd128.Shuffle(second, mask).GetLower()).AsUInt32();
    }
#endif
}
