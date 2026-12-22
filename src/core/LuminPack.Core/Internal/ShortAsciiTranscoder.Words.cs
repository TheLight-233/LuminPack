using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Code;

namespace LuminPack.Internal;

internal static partial class ShortAsciiTranscoder
{
    /// <summary>Validates and packs four to thirty-two UTF-16 units using the native integer width.</summary>
    /// <param name="source">Complete UTF-16 input.</param><param name="destination">Writable bytes.</param>
    /// <param name="escapeJson">Whether JSON escapes require a fallback.</param>
    /// <returns>Whether the input was accepted and fully encoded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryEncodeWords(ReadOnlySpan<char> source, Span<byte> destination, bool escapeJson)
    {
        int length = source.Length;
        if (!BitConverter.IsLittleEndian || (uint)(length - 4) > 28 || destination.Length < length)
            return false;

        // Staging preserves the no-write-on-rejection contract even if the spans overlap.
        Span<byte> buffer = stackalloc byte[32];
        ref byte packed = ref MemoryMarshal.GetReference(buffer);
        ref char first = ref MemoryMarshal.GetReference(source);
        int width = Unsafe.SizeOf<IntPtr>() / sizeof(char);
        int last = length - width;
        int i = 0;
        while (true)
        {
            nuint word = Unsafe.ReadUnaligned<nuint>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref first, i)));
            if ((word & unchecked((nuint)0xff80ff80ff80ff80UL)) != 0 ||
                (escapeJson && LuminPackJsonStringScan.StopMask<ushort>(word) != 0))
                return false;
            nuint pairs = (word | (word >> 8)) & unchecked((nuint)0x0000ffff0000ffffUL);
            if (Unsafe.SizeOf<IntPtr>() == 8)
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref packed, i), (uint)(pairs | (pairs >> 16)));
            else
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref packed, i), (ushort)pairs);
            if (i == last)
                break;
            i = Math.Min(last, i + width);
        }
        LuminPackMarshal.CopyBlockUnaligned(ref MemoryMarshal.GetReference(destination), ref packed, (uint)length);
        return true;
    }
}
