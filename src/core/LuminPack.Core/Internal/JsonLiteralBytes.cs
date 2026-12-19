#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace LuminPack.Internal;

/// <summary>Transfers verified literal bytes between disjoint JSON reader and writer windows.</summary>
internal static class JsonLiteralBytes
{
    /// <summary>Copies a verified immutable body into a checked disjoint window.</summary>
    /// <param name="input">The first byte of the retained body.</param>
    /// <param name="output">The start of the checked private destination.</param>
    /// <param name="length">The exact byte length of the value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Copy(ref byte input, ref byte output, int length)
    {
        if ((uint)(length - 64) <= 128 && Vector128.IsHardwareAccelerated)
        {
            // Overlap only the checked leading, middle and trailing blocks.
            Copy64(ref input, ref output);
            if (length > 128)
                Copy64(ref Unsafe.Add(ref input, 64), ref Unsafe.Add(ref output, 64));
            Copy64(ref Unsafe.Add(ref input, length - 64), ref Unsafe.Add(ref output, length - 64));
        }
        else
            MemoryMarshal.CreateReadOnlySpan(ref input, length).CopyTo(MemoryMarshal.CreateSpan(ref output, length));
    }

    /// <summary>Transfers exactly 64 bytes between disjoint windows.</summary>
    /// <param name="input">A verified block of literal content.</param>
    /// <param name="output">The corresponding destination block.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy64(ref byte input, ref byte output)
    {
        Vector128.LoadUnsafe(ref input).StoreUnsafe(ref output);
        Vector128.LoadUnsafe(ref input, 16).StoreUnsafe(ref output, 16);
        Vector128.LoadUnsafe(ref input, 32).StoreUnsafe(ref output, 32);
        Vector128.LoadUnsafe(ref input, 48).StoreUnsafe(ref output, 48);
    }
}
#endif
