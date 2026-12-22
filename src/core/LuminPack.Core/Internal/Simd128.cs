#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.Wasm;
using System.Runtime.Intrinsics.X86;

namespace LuminPack.Internal;

/// <summary>Shared feature checks and byte primitives for the 128-bit text and layout kernels.</summary>
internal static class Simd128
{
    /// <summary>Whether the runtime exposes WebAssembly SIMD instructions.</summary>
    internal static bool IsWasm => PackedSimd.IsSupported;

    /// <summary>Whether bounded text scans can use vector loads independently of 64-bit scalar tails.</summary>
    internal static bool CanScanText => Vector128.IsHardwareAccelerated && (Unsafe.SizeOf<IntPtr>() == 8 || IsWasm);

    /// <summary>Whether the runtime supports byte table lookup with a high-bit zero selector.</summary>
    internal static bool CanShuffle => Ssse3.IsSupported || AdvSimd.Arm64.IsSupported || IsWasm;

    /// <summary>Whether the short JSON path can use signed-to-unsigned saturation.</summary>
    internal static bool CanNarrowJson => AdvSimd.Arm64.IsSupported || IsWasm;

    /// <summary>Whether byte shuffles are available for text kernels with bounded vector loads.</summary>
    internal static bool CanShuffleText => IsWasm || (Unsafe.SizeOf<IntPtr>() == 8 && CanShuffle);

    /// <summary>Looks up byte lanes. Padding selectors always have their high bit set.</summary>
    /// <param name="table">The sixteen source bytes.</param>
    /// <param name="indices">Indices 0 through 15 or padding selectors.</param>
    /// <returns>Selected bytes or zero at padding positions.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> Shuffle(Vector128<byte> table, Vector128<byte> indices)
    {
        if (PackedSimd.IsSupported)
            return PackedSimd.Swizzle(table, indices);
        if (Ssse3.IsSupported)
            return Ssse3.Shuffle(table, indices);
        if (AdvSimd.Arm64.IsSupported)
            return AdvSimd.Arm64.VectorTableLookup(table, indices);
        return Vector128.Shuffle(table, indices);
    }

    /// <summary>Packs signed words into unsigned bytes with saturation.</summary>
    /// <param name="low">The first eight words.</param>
    /// <param name="high">The second eight words.</param>
    /// <returns>Sixteen bytes, with negative values mapped to zero.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> NarrowUnsigned(Vector128<short> low, Vector128<short> high)
    {
        if (PackedSimd.IsSupported)
            return PackedSimd.ConvertNarrowingSaturateUnsigned(low, high);
        if (Sse2.IsSupported)
            return Sse2.PackUnsignedSaturate(low, high);
        return AdvSimd.ExtractNarrowingSaturateUnsignedUpper(AdvSimd.ExtractNarrowingSaturateUnsignedLower(low), high);
    }

    /// <summary>Combines adjacent six-bit continuation payloads in little-endian lanes.</summary>
    /// <param name="tail">Eight pairs of continuation bytes.</param>
    /// <returns>The lower twelve payload bits per lane.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<ushort> FoldContinuations(Vector128<byte> tail)
    {
        if (Ssse3.IsSupported)
            return Ssse3.MultiplyAddAdjacent(tail & Vector128.Create((byte)0x3f),
                Vector128.Create((ushort)0x0140).AsSByte()).AsUInt16();
        var pair = tail.AsUInt16() & Vector128.Create((ushort)0x3f3f);
        return ((pair << 6) & Vector128.Create((ushort)0x0fc0)) | (pair >> 8);
    }
}
#endif
