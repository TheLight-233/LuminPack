#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps Core byte primitives to the instruction families exposed by the Burst target.</summary>
    internal static class Simd128
    {
        /// <summary>Burst 1.8 exposes no WebAssembly packed SIMD feature query.</summary>
        internal static bool IsWasm => false;

        /// <summary>Whether the native shuffle operation is available for wide text runs.</summary>
        internal static bool CanShuffleText => IsWasm || KernelMemory.Is64Bit && CanShuffle;

        /// <summary>Whether the compiled target has a hardware vector for bounded text scans.</summary>
        internal static bool CanScanText => Vector128.IsHardwareAccelerated;

        /// <summary>Whether a byte table lookup with a high-bit zero selector is available.</summary>
        internal static bool CanShuffle => Ssse3.IsSupported || AdvSimd.Arm64.IsSupported;

        /// <summary>Whether the short JSON path can use signed-to-unsigned saturation.</summary>
        internal static bool CanNarrowJson => AdvSimd.Arm64.IsSupported;

        /// <summary>Combines adjacent continuation payloads in little-endian lanes.</summary>
        /// <param name="tail">Eight pairs of continuation bytes.</param>
        /// <returns>Twelve payload bits per lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> FoldContinuations(Vector128<byte> tail)
        {
            if (X86.Ssse3.IsSsse3Supported)
                return new Vector128<ushort>
                {
                    Value = X86.Ssse3.maddubs_epi16(X86.Sse2.and_si128(tail.Value, new v128((byte)63)), new v128((ushort)0x0140))
                };
            var pair = tail.AsUInt16() & Vector128.Create((ushort)0x3f3f);
            return ((pair << 6) & Vector128.Create((ushort)0x0fc0)) | (pair >> 8);
        }

        /// <summary>Packs signed words with unsigned saturation.</summary>
        /// <param name="low">First eight words.</param>
        /// <param name="high">Second eight words.</param>
        /// <returns>Sixteen bounded bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> NarrowUnsigned(Vector128<short> low, Vector128<short> high)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<byte>
                {
                    Value = new v128(Arm.Neon.vqmovun_s16(low.Value), Arm.Neon.vqmovun_s16(high.Value))
                };
            return Sse2.PackUnsignedSaturate(low, high);
        }

        /// <summary>Looks up bytes and clears padding selectors.</summary>
        /// <param name="table">The sixteen source bytes.</param>
        /// <param name="indices">Selectors 0 through 15 or a high-bit padding marker.</param>
        /// <returns>The selected bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Shuffle(Vector128<byte> table, Vector128<byte> indices) =>
            Ssse3.IsSupported ? Ssse3.Shuffle(table, indices) : AdvSimd.Arm64.VectorTableLookup(table, indices);
    }
}
#endif
