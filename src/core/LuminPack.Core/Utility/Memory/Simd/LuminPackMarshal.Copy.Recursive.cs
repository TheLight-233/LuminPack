#if NET10_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
    /// <summary>Copies a validated UTF-16 token payload on ARM64, excluding its terminator.</summary>
    /// <param name="destination">The start of the reserved, disjoint output range.</param>
    /// <param name="value">The nonempty source string.</param>
    /// <param name="count">The checked payload length in bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyBlockUnaligned(ref byte destination, string value, uint count)
    {
        ref byte source = ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(value.AsSpan()));
        if (count <= 64)
            CopyPair<CopyPair<WordCopy>>.Copy(ref destination, ref source, count);
        else
            Unsafe.CopyBlockUnaligned(ref destination, ref source, count);
    }

    /// <summary>Handles a disjoint range no longer than twice the size of the implementing type.</summary>
    private interface ICopyWidth
    {
        /// <summary>Copies the complete range without accessing bytes beyond either end.</summary>
        /// <param name="destination">The first writable byte.</param>
        /// <param name="source">The first readable byte.</param>
        /// <param name="count">The number of bytes to transfer.</param>
        static abstract void Copy(ref byte destination, ref byte source, uint count);
    }

    /// <summary>Terminates the width recursion with the existing scalar copy through sixteen bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Size = sizeof(ulong))]
    private readonly struct WordCopy : ICopyWidth
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Copy(ref byte destination, ref byte source, uint count)
            => CopyScalarBlock(ref destination, ref source, count);
    }

    /// <summary>Doubles the width at each level so the JIT sees a constant block size.</summary>
    /// <typeparam name="T">The half-width handler.</typeparam>
    [InlineArray(2)]
    private struct CopyPair<T> : ICopyWidth where T : unmanaged, ICopyWidth
    {
        private T _element;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Copy(ref byte destination, ref byte source, uint count)
        {
            uint width = (uint)Unsafe.SizeOf<CopyPair<T>>();
            if (count > width)
                CopyBlockUnaligned(ref destination, ref source, count, width);
            else
                T.Copy(ref destination, ref source, count);
        }
    }

    /// <summary>Copies two bounded ends. They may overlap within the output and write identical bytes.</summary>
    /// <param name="destination">The first writable byte.</param>
    /// <param name="source">The first readable byte of the disjoint input.</param>
    /// <param name="count">The byte count, between one and two window widths.</param>
    /// <param name="width">The constant width of each window.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyBlockUnaligned(ref byte destination, ref byte source, uint count, uint width)
    {
        nuint tail = count - width;
        Unsafe.CopyBlockUnaligned(ref destination, ref source, width);
        Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref destination, tail), ref Unsafe.Add(ref source, tail), width);
    }
}
#endif
