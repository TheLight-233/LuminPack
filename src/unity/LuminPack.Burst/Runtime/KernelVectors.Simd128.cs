#if LUMINPACK_BURST
using System;
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;
namespace LuminPack.Burst
{
    /// <summary>Maps Core byte primitives to the instruction families exposed by the Burst target.</summary>
    internal static partial class Simd128
    {
        /// <summary>Whether the compiled target has a hardware vector for bounded text scans.</summary>
        internal static bool CanScanText => Vector128.IsHardwareAccelerated;

        /// <summary>Whether a byte table lookup with a high-bit zero selector is available.</summary>
        internal static bool CanShuffle => Ssse3.IsSupported || AdvSimd.Arm64.IsSupported;

        /// <summary>Whether the short JSON path can use signed-to-unsigned saturation.</summary>
        internal static bool CanNarrowJson => AdvSimd.Arm64.IsSupported;

        /// <summary>Looks up bytes and clears padding selectors.</summary>
        /// <param name="table">The sixteen source bytes.</param>
        /// <param name="indices">Selectors 0 through 15 or a high-bit padding marker.</param>
        /// <returns>The selected bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Shuffle(Vector128<byte> table, Vector128<byte> indices) =>
            Ssse3.IsSupported ? Ssse3.Shuffle(table, indices) : AdvSimd.Arm64.VectorTableLookup(table, indices);

        /// <summary>Whether shuffle-based text decoding is available.</summary>
        internal static bool CanShuffleText => IntPtr.Size == 8 && CanShuffle;

        /// <summary>Combines adjacent continuation payloads in little-endian lanes.</summary>
        /// <param name="tail">Eight pairs of continuation bytes.</param>
        /// <returns>Twelve payload bits per lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> FoldContinuations(Vector128<byte> tail)
        {
            if (X86.Ssse3.IsSsse3Supported)
                return new Vector128<ushort> { Value = X86.Ssse3.maddubs_epi16(
                    X86.Sse2.and_si128(tail.Value, new v128((byte)63)), new v128((ushort)0x0140)) };
            var pair = tail.AsUInt16() & Vector128.Create((ushort)0x3f3f);
            return ((pair << 6) & Vector128.Create((ushort)0x0fc0)) | (pair >> 8);
        }

        /// <summary>Packs signed words with unsigned saturation.</summary>
        /// <param name="low">First eight words.</param><param name="high">Second eight words.</param>
        /// <returns>Sixteen bounded bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> NarrowUnsigned(Vector128<short> low, Vector128<short> high)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<byte> { Value = new v128(Arm.Neon.vqmovun_s16(low.Value), Arm.Neon.vqmovun_s16(high.Value)) };
            return Sse2.PackUnsignedSaturate(low, high);
        }
    }

    internal static partial class AdvSimd
    {
        internal static unsafe partial class Arm64
        {
            /// <summary>Looks up a byte in two consecutive tables, clearing out-of-range selectors.</summary>
            /// <param name="tables">Two sixteen-byte tables.</param><param name="indices">Byte selectors.</param>
            /// <returns>Sixteen selected bytes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<byte> VectorTableLookup((Vector128<byte>, Vector128<byte>) tables, Vector128<byte> indices) =>
                VectorTableLookup(tables.Item1, indices) | VectorTableLookup(tables.Item2, indices - Vector128.Create((byte)16));
        }
    }

    internal unsafe partial struct Vector64<T> where T : unmanaged
    {
        /// <summary>Reinterprets the stored bits as bytes.</summary><returns>The same eight bytes.</returns>
        internal Vector64<byte> AsByte() => new Vector64<byte> { Value = Value };

        /// <summary>Stores a complete eight-byte group.</summary>
        /// <param name="destination">Output base.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete eight-byte group.</summary>
        /// <param name="destination">Output base.</param><param name="offset">Offset in elements.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination, nuint offset) =>
            KernelMemory.WriteUnaligned(ref KernelMemory.As<T, byte>(ref KernelMemory.Add(ref destination, offset)), Value);
    }

    internal unsafe partial struct Vector128<T> where T : unmanaged
    {
        /// <summary>Complements all lane bits.</summary><param name="value">Input bits.</param><returns>The inverted bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator ~(Vector128<T> value) =>
            new Vector128<T> { Value = new v128(~value.Value.ULong0, ~value.Value.ULong1) };

        /// <summary>Performs wrapping integer addition.</summary>
        /// <param name="left">First operand.</param><param name="right">Second operand.</param>
        /// <returns>The lane results.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator +(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = X86.Sse2.add_epi8(left.Value, right.Value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = X86.Sse2.add_epi16(left.Value, right.Value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = X86.Sse2.add_epi32(left.Value, right.Value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = X86.Sse2.add_epi64(left.Value, right.Value) };
            }
            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = Arm.Neon.vaddq_u8(left.Value, right.Value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = Arm.Neon.vaddq_u16(left.Value, right.Value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = Arm.Neon.vaddq_u32(left.Value, right.Value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = Arm.Neon.vaddq_u64(left.Value, right.Value) };
            }
            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&left.Value + i, sizeof(T)) +
                    LaneBits.Read((byte*)&right.Value + i, sizeof(T))));
            return new Vector128<T> { Value = result };
        }

        /// <summary>Performs wrapping integer subtraction.</summary>
        /// <param name="left">First operand.</param><param name="right">Second operand.</param>
        /// <returns>The lane results.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator -(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = X86.Sse2.sub_epi8(left.Value, right.Value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = X86.Sse2.sub_epi16(left.Value, right.Value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = X86.Sse2.sub_epi32(left.Value, right.Value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = X86.Sse2.sub_epi64(left.Value, right.Value) };
            }
            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = Arm.Neon.vsubq_u8(left.Value, right.Value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = Arm.Neon.vsubq_u16(left.Value, right.Value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = Arm.Neon.vsubq_u32(left.Value, right.Value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = Arm.Neon.vsubq_u64(left.Value, right.Value) };
            }
            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&left.Value + i, sizeof(T)) -
                    LaneBits.Read((byte*)&right.Value + i, sizeof(T))));
            return new Vector128<T> { Value = result };
        }
    }

    internal static unsafe partial class Vector128
    {
        /// <summary>Compares lanes for equality.</summary><param name="left">First operand.</param><param name="right">Second operand.</param>
        /// <returns>Whether any lane is equal.</returns>
        internal static bool EqualsAny(Vector128<uint> left, Vector128<uint> right) => Equals(left, right) != Vector128<uint>.Zero;

        /// <summary>Compares unsigned lanes.</summary><param name="left">First operand.</param><param name="right">Second operand.</param>
        /// <returns>Whether every first operand is smaller.</returns>
        internal static bool LessThanAll(Vector128<uint> left, Vector128<uint> right) => LessThan(left, right) == Create(uint.MaxValue);

        /// <summary>Compares unsigned lanes.</summary><param name="left">First operand.</param><param name="right">Second operand.</param>
        /// <returns>Whether no first operand is smaller.</returns>
        internal static bool GreaterThanOrEqualAll(Vector128<uint> left, Vector128<uint> right) => LessThan(left, right) == Vector128<uint>.Zero;

        /// <summary>Truncates unsigned words to their low halves.</summary><param name="low">First group.</param><param name="high">Second group.</param>
        /// <returns>The packed lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> Narrow(Vector128<uint> low, Vector128<uint> high)
        {
            if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                return new Vector128<ushort> { Value = Arm.Neon.vuzp1q_u16(low.Value, high.Value) };
            if (X86.Sse2.IsSse2Supported)
            {
                var a = X86.Sse2.srai_epi32(X86.Sse2.slli_epi32(low.Value, 16), 16);
                var b = X86.Sse2.srai_epi32(X86.Sse2.slli_epi32(high.Value, 16), 16);
                return new Vector128<ushort> { Value = X86.Sse2.packs_epi32(a, b) };
            }
            return Create((ushort)low.Value.UInt0, (ushort)low.Value.UInt1, (ushort)low.Value.UInt2, (ushort)low.Value.UInt3,
                (ushort)high.Value.UInt0, (ushort)high.Value.UInt1, (ushort)high.Value.UInt2, (ushort)high.Value.UInt3);
        }

        /// <summary>Truncates unsigned double words to their low halves.</summary><param name="low">First group.</param><param name="high">Second group.</param>
        /// <returns>The packed lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Narrow(Vector128<ulong> low, Vector128<ulong> high)
        {
            if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                return new Vector128<uint> { Value = Arm.Neon.vuzp1q_u32(low.Value, high.Value) };
            return Create(low.Value.UInt0, low.Value.UInt2, high.Value.UInt0, high.Value.UInt2);
        }
    }
}
#endif
