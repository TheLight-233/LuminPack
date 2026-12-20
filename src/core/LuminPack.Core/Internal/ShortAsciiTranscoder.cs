#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Core;
using LuminPack.Utility;

namespace LuminPack.Internal;

/// <summary>Provides short ascii transcoder functionality.</summary>
internal static partial class ShortAsciiTranscoder
{
    /// <summary>Gets whether the short ASCII path is available.</summary>
    internal static bool IsSupported => Vector128.IsHardwareAccelerated || BitConverter.IsLittleEndian;

    // Two overlapping loads/stores cover 4..32 characters without touching bytes
    // outside either span. Check the entire input before writing anything.
    /// <summary>Attempts to encode and reports whether it succeeded.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <param name="escapeJson">The escape json used by this operation.</param>
    /// <returns>Whether the requested condition or operation succeeded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryEncode(ReadOnlySpan<char> source, Span<byte> destination, bool escapeJson)
    {
        int length = source.Length;
        if (!Vector128.IsHardwareAccelerated)
            return TryEncodeWords(source, destination, escapeJson);
        if ((uint)(length - 4) > 28 || destination.Length < length)
            return false;

        // Non-ASCII names commonly start with a non-ASCII character. Avoid two
        // vector loads and a reduction before entering their normal transcoder.
        if (source[0] > 0x7F)
            return false;

        if (length > 16)
            return TryEncodeMedium(source, destination, escapeJson);

        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source));
        if (length < 8)
        {
            var chars = Unsafe.SizeOf<IntPtr>() == 8
                ? Vector128.Create(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref input)),
                    Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref input, unchecked((nint)(uint)(length - 4)))))).AsUInt16()
                : Vector128.Create(Vector64.LoadUnsafe(ref input),
                    Vector64.LoadUnsafe(ref input, (nuint)(length - 4)));
            if ((chars & Vector128.Create((ushort)0xFF80)) != Vector128<ushort>.Zero)
                return false;
            var packed = StringSerializer.NarrowValidatedLatin1(chars, chars);
            if (escapeJson && NeedsJsonEscape(packed))
                return false;
            ref byte shortOutput = ref MemoryMarshal.GetReference(destination);
            Unsafe.WriteUnaligned(ref shortOutput, packed.AsUInt32().GetElement(0));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref shortOutput, unchecked((nint)(uint)(length - 4))), packed.AsUInt32().GetElement(1));
            return true;
        }

        var first = Vector128.LoadUnsafe(ref input);
        var last = Vector128.LoadUnsafe(ref input, (nuint)(length - 8));
        if (escapeJson && Simd128.CanNarrowJson && BitConverter.IsLittleEndian)
        {
            // As in the larger blocks, signed saturation folds non-ASCII and control
            // detection into one comparison. Check the entire value before either store.
            var packed = Simd128.NarrowUnsigned(first.AsInt16(), last.AsInt16());
            var stop = Vector128.LessThan(packed.AsSByte(), Vector128.Create((sbyte)32)).AsByte() |
                Vector128.Equals(packed, Vector128.Create((byte)'"')) | Vector128.Equals(packed, Vector128.Create((byte)'\\'));
            if (stop != Vector128<byte>.Zero)
                return false;
            ref byte target = ref MemoryMarshal.GetReference(destination);
            packed.GetLower().StoreUnsafe(ref target);
            packed.GetUpper().StoreUnsafe(ref target, (nuint)(length - 8));
            return true;
        }
        if (((first | last) & Vector128.Create((ushort)0xFF80)) != Vector128<ushort>.Zero)
            return false;

        var bytes = StringSerializer.NarrowValidatedLatin1(first, last);
        if (escapeJson && NeedsJsonEscape(bytes))
            return false;

        ref byte output = ref MemoryMarshal.GetReference(destination);
        if (Unsafe.SizeOf<IntPtr>() == 8)
        {
            Unsafe.WriteUnaligned(ref output, bytes.AsUInt64().GetElement(0));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, unchecked((nint)(uint)(length - 8))), bytes.AsUInt64().GetElement(1));
        }
        else
        {
            // Vector64 is an eight-byte value, even on 32-bit targets. Use the fixed storage copy path.
            LuminPackWriter.Write(ref output, bytes.GetLower());
            LuminPackWriter.Write(ref Unsafe.Add(ref output, unchecked((nint)(uint)(length - 8))), bytes.GetUpper());
        }
        return true;
    }

    /// <summary>Checks two groups of sixteen characters for literal ASCII before storing either one.</summary>
    /// <param name="input">At least sixteen readable characters at both offsets.</param>
    /// <param name="output">Space for sixteen output bytes at both offsets.</param>
    /// <param name="distance">Offset of the second group from the first, from one through sixteen.</param>
    /// <returns>Whether all the input characters were unescaped ASCII.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryEncodeJsonArm64(ref short input, ref byte output, nuint distance)
    {
        // Saturating narrowing maps non-ASCII characters to zero or a negative signed byte.
        var start = Simd128.NarrowUnsigned(Vector128.LoadUnsafe(ref input), Vector128.LoadUnsafe(ref input, 8));
        var end = Simd128.NarrowUnsigned(Vector128.LoadUnsafe(ref input, distance), Vector128.LoadUnsafe(ref input, distance + 8));
        var special = Vector128.LessThan(Vector128.Min(start.AsSByte(), end.AsSByte()), Vector128.Create((sbyte)32)).AsByte() |
            Vector128.Equals(start, Vector128.Create((byte)'"')) | Vector128.Equals(end, Vector128.Create((byte)'"')) |
            Vector128.Equals(start, Vector128.Create((byte)'\\')) | Vector128.Equals(end, Vector128.Create((byte)'\\'));
        if (special != Vector128<byte>.Zero)
            return false;
        start.StoreUnsafe(ref output);
        end.StoreUnsafe(ref output, distance);
        return true;
    }

    /// <summary>Attempts to encode medium and reports whether it succeeded.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="destination">The destination receiving the result.</param>
    /// <param name="escapeJson">The escape json used by this operation.</param>
    /// <returns>Whether the requested condition or operation succeeded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryEncodeMedium(ReadOnlySpan<char> source, Span<byte> destination, bool escapeJson)
    {
        if (escapeJson && Simd128.CanNarrowJson)
            return TryEncodeJsonArm64(ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(source)),
                ref MemoryMarshal.GetReference(destination), (nuint)(source.Length - 16));
        if (!Vector256.IsHardwareAccelerated)
            return TryEncodeWords(source, destination, escapeJson);

        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(source));
        var first = Vector256.LoadUnsafe(ref input);
        var last = Vector256.LoadUnsafe(ref input, (nuint)(source.Length - 16));
        if (((first | last) & Vector256.Create((ushort)0xFF80)) != Vector256<ushort>.Zero)
            return false;
        var bytes = StringSerializer.NarrowValidatedLatin1(first, last);
        if (escapeJson)
        {
            var escapes = Vector256.LessThan(bytes, Vector256.Create((byte)0x20)) |
                Vector256.Equals(bytes, Vector256.Create((byte)'"')) |
                Vector256.Equals(bytes, Vector256.Create((byte)'\\'));
            if (!Vector256.EqualsAll(escapes, Vector256<byte>.Zero))
                return false;
        }
        ref byte output = ref MemoryMarshal.GetReference(destination);
        bytes.GetLower().StoreUnsafe(ref output);
        bytes.GetUpper().StoreUnsafe(ref output, (nuint)(source.Length - 16));
        return true;
    }

    // Callers supply a bounded payload. Reject non-ASCII before allocating or
    // publishing a string, so their original validating/replacing decoder can run.
    /// <summary>Attempts to decode medium and reports whether it succeeded.</summary>
    /// <param name="source">The input data to process.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static string? TryDecodeMedium(ref byte source, int length)
    {
        if (!Vector128.IsHardwareAccelerated || (uint)(length - 17) > 15 || source >= 0x80)
            return null;

        var first = Vector128.LoadUnsafe(ref source);
        var last = Vector128.LoadUnsafe(ref source, (nuint)(length - 16));
        if ((first | last).ExtractMostSignificantBits() != 0)
            return null;

        string result = FastString.Allocate(length);
        ref ushort output = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in result.GetPinnableReference()));
        if (Vector256.IsHardwareAccelerated)
        {
            var bytes = Vector256.Create(first, last);
            Vector256.WidenLower(bytes).StoreUnsafe(ref output);
            Vector256.WidenUpper(bytes).StoreUnsafe(ref output, (nuint)(length - 16));
        }
        else
        {
            Vector128.WidenLower(first).StoreUnsafe(ref output);
            Vector128.WidenUpper(first).StoreUnsafe(ref output, 8);
            Vector128.WidenLower(last).StoreUnsafe(ref output, (nuint)(length - 16));
            Vector128.WidenUpper(last).StoreUnsafe(ref output, (nuint)(length - 8));
        }
        return result;
    }

    /// <summary>Performs the needs json escape step for the current operation.</summary>
    /// <param name="bytes">The bytes used by this operation.</param>
    /// <returns>Whether the requested condition or operation succeeded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NeedsJsonEscape(Vector128<byte> bytes)
    {
        var escapes = Vector128.LessThan(bytes, Vector128.Create((byte)0x20)) |
            Vector128.Equals(bytes, Vector128.Create((byte)'"')) |
            Vector128.Equals(bytes, Vector128.Create((byte)'\\'));
        return !Vector128.EqualsAll(escapes, Vector128<byte>.Zero);
    }
}
#endif
