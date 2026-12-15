#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Decodes a complete dashed GUID with ASCII hexadecimal digits.</summary>
    /// <typeparam name="TUnit">A UTF-8 byte or UTF-16 character.</typeparam>
    /// <param name="text">The complete unescaped token.</param>
    /// <param name="value">The parsed GUID on success.</param>
    /// <returns>Whether every separator and digit was recognized.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseDashedGuid<TUnit>(scoped ReadOnlySpan<TUnit> text, out Guid value) where TUnit : unmanaged
    {
        value = default;
        if (text.Length != 36 || !BitConverter.IsLittleEndian || IntPtr.Size != 8 ||
            (!Ssse3.IsSupported && !AdvSimd.Arm64.IsSupported))
            return false;
        ref TUnit first = ref MemoryMarshal.GetReference(text);
        ref byte source = ref Unsafe.As<TUnit, byte>(ref first);
        int step = Unsafe.SizeOf<TUnit>();
        if (LoadPlainNumberCodeUnit(ref source, 8 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 13 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 18 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 23 * step, step) != '-')
            return false;

        // Three overlapping windows [0,16), [9,25), [20,36) cover every digit.
        Vector128<byte> start = LoadGuidDigits(ref first);
        Vector128<byte> middle = LoadGuidDigits(ref Unsafe.Add(ref first, 9));
        Vector128<byte> end = LoadGuidDigits(ref Unsafe.Add(ref first, 20));
        const byte X = 255;
        // The first three fields are little-endian. Keep the two hex digits of each byte together.
        var head = Vector128.Shuffle(start, Vector128.Create((byte)6, 7, 4, 5, 2, 3, 0, 1, X, X, X, X, X, X, X, X)) |
            Vector128.Shuffle(middle, Vector128.Create(X, X, X, X, X, X, X, X, 2, 3, 0, 1, 7, 8, 5, 6));
        var tail = Vector128.Shuffle(middle, Vector128.Create((byte)10, 11, 12, 13, X, X, X, X, X, X, X, X, X, X, X, X)) |
            Vector128.Shuffle(end, Vector128.Create(X, X, X, X, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15));
        var low = DecodeGuidDigits(head, out var validHead);
        var high = DecodeGuidDigits(tail, out var validTail);
        if ((validHead & validTail) != Vector128<byte>.AllBitsSet)
            return false;
        var bytes = Vector128.Narrow(low, high);
        value = new Guid(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<Vector128<byte>, byte>(ref bytes), 16));
        return true;
    }

    /// <summary>Loads sixteen bounded units and maps out-of-range UTF-16 input to invalid digits.</summary>
    /// <typeparam name="TUnit">A byte or a character.</typeparam>
    /// <param name="first">The beginning of a sixteen-unit window.</param>
    /// <returns>One byte per character with no valid aliases from the upper byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> LoadGuidDigits<TUnit>(ref TUnit first) where TUnit : unmanaged
    {
        if (typeof(TUnit) == typeof(byte))
            return Vector128.LoadUnsafe(ref Unsafe.As<TUnit, byte>(ref first));
        ref short start = ref Unsafe.As<TUnit, short>(ref first);
        var low = Vector128.LoadUnsafe(ref start);
        var high = Vector128.LoadUnsafe(ref start, 8);
        if (Sse2.IsSupported)
            return Sse2.PackUnsignedSaturate(low, high);
        return AdvSimd.ExtractNarrowingSaturateUnsignedUpper(AdvSimd.ExtractNarrowingSaturateUnsignedLower(low), high);
    }

    /// <summary>Combines sixteen hexadecimal digits into eight byte values.</summary>
    /// <param name="text">Adjacent pairs in high to low nibble order.</param>
    /// <param name="valid">All bits set for each valid character.</param>
    /// <returns>The byte values in sixteen-bit lanes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> DecodeGuidDigits(Vector128<byte> text, out Vector128<byte> valid)
    {
        var numbers = text - Vector128.Create((byte)'0');
        var letters = (text | Vector128.Create((byte)0x20)) - Vector128.Create((byte)'a');
        var numeric = Vector128.LessThan(numbers, Vector128.Create((byte)10));
        valid = numeric | Vector128.LessThan(letters, Vector128.Create((byte)6));
        var nibbles = Vector128.ConditionalSelect(numeric, numbers, letters + Vector128.Create((byte)10)).AsUInt16();
        return ((nibbles & Vector128.Create((ushort)15)) << 4) | (nibbles >> 8);
    }
}
#endif
