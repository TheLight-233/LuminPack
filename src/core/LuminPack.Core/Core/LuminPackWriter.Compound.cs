#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackWriter
{
    /// <summary>Allocates a fixed-width compound around one complete default-profile string record.</summary>
    /// <param name="text">The captured string field, including a possible null.</param>
    /// <param name="before">The fixed number of bytes before the field.</param>
    /// <param name="after">The fixed number of bytes after the field.</param>
    /// <returns>An exact array with the fixed fields reserved for the generated caller.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] AllocateUtf16Field(string? text, int before, int after)
    {
        if (before < 0)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(before));
        if (after < 0)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(after));
        int fixedBytes = checked(before + sizeof(int) + after);
        if (text is { Length: > 0 } && StringSerializer.IsLatin1(text))
        {
            int length = text.Length;
            byte[] compact = new byte[checked(fixedBytes + length)];
            ref byte header = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(compact), before);
            Write(ref header, StringSerializer.Latin1Header(length));
            if (StringSerializer.TryNarrowLatin1(ref MemoryMarshal.GetReference(text.AsSpan()),
                ref Unsafe.Add(ref header, sizeof(int)), length))
                return compact;
        }
        return AllocateRawUtf16Field(text, before, fixedBytes);
    }

    /// <summary>Reserves the fixed fields while writing a null, empty or wide string.</summary>
    /// <param name="text">The captured text.</param>
    /// <param name="before">The offset of the string header.</param>
    /// <param name="fixedBytes">The fixed widths plus the string header.</param>
    /// <returns>The complete record with the fixed fields reserved.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AllocateRawUtf16Field(string? text, int before, int fixedBytes)
    {
        int bytes = checked((text?.Length ?? 0) * sizeof(char));
        byte[] buffer = new byte[checked(fixedBytes + bytes)];
        ref byte header = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(buffer), before);
        Write(ref header, text is null ? LuminPackCode.NullCollection : bytes);
        if (bytes != 0)
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref header, sizeof(int)),
                ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(text.AsSpan())), (uint)bytes, destinationIsNew: true);
        return buffer;
    }
}
#endif
