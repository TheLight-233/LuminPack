using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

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
#if NETSTANDARD2_1
        if (text.Length == 36 && LuminPackBurst.TryJsonGuid(MemoryMarshal.AsBytes(text), Unsafe.SizeOf<TUnit>(), out value))
            return true;
#endif
        return TryParseGuidBytes(text, ref Unsafe.As<Guid, byte>(ref value));
    }

    /// <summary>Validates a complete token before writing the native little-endian GUID fields.</summary>
    /// <typeparam name="TUnit">A UTF-8 byte or UTF-16 character.</typeparam>
    /// <param name="text">Unescaped token.</param><param name="output">Sixteen writable bytes.</param>
    /// <returns>Whether all sixteen bytes were written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseGuidBytes<TUnit>(scoped ReadOnlySpan<TUnit> text, ref byte output) where TUnit : unmanaged
    {
        if (text.Length != 36 || !BitConverter.IsLittleEndian)
            return false;
        ref TUnit first = ref MemoryMarshal.GetReference(text);
        ref byte source = ref Unsafe.As<TUnit, byte>(ref first);
        int step = Unsafe.SizeOf<TUnit>();
        if (LoadPlainNumberCodeUnit(ref source, 8 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 13 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 18 * step, step) != '-' ||
            LoadPlainNumberCodeUnit(ref source, 23 * step, step) != '-')
            return false;

#if NET8_0_OR_GREATER
        if (Internal.Simd128.CanShuffle)
            return TryReadGuidVector(ref first, ref output);
#endif
        if (!TryReadHexQuad(ref source, step, out uint a) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 4 * step), step, out uint b) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 9 * step), step, out uint c) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 14 * step), step, out uint d) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 19 * step), step, out uint e) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 24 * step), step, out uint f) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 28 * step), step, out uint g) ||
            !TryReadHexQuad(ref Unsafe.Add(ref source, 32 * step), step, out uint h))
            return false;

        // The first three fields are integers. The final eight bytes retain text order.
        Unsafe.WriteUnaligned(ref output, (a << 16) | b);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 4), c | (d << 16));
        uint left = e | (f << 16);
        uint right = g | (h << 16);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 8), ((left & 0x00FF00FFu) << 8) | ((left >> 8) & 0x00FF00FFu));
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, 12), ((right & 0x00FF00FFu) << 8) | ((right >> 8) & 0x00FF00FFu));
        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Gathers the digits of a dashed token with verified separators.</summary>
    /// <typeparam name="TUnit">A byte or a character.</typeparam>
    /// <param name="first">First of 36 units.</param><param name="output">Sixteen writable bytes.</param>
    /// <returns>Whether every digit was valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadGuidVector<TUnit>(ref TUnit first, ref byte output) where TUnit : unmanaged
    {
        // Three overlapping windows [0,16), [9,25), [20,36) cover every digit.
        Vector128<byte> start = LoadGuidDigits(ref first);
        Vector128<byte> middle = LoadGuidDigits(ref Unsafe.Add(ref first, 9));
        Vector128<byte> end = LoadGuidDigits(ref Unsafe.Add(ref first, 20));
        const byte X = 255;
        // The first three fields are little-endian. Keep the two hex digits of each byte together.
        var head = Internal.Simd128.Shuffle(start, Vector128.Create((byte)6, 7, 4, 5, 2, 3, 0, 1, X, X, X, X, X, X, X, X)) |
            Internal.Simd128.Shuffle(middle, Vector128.Create(X, X, X, X, X, X, X, X, 2, 3, 0, 1, 7, 8, 5, 6));
        var tail = Internal.Simd128.Shuffle(middle, Vector128.Create((byte)10, 11, 12, 13, X, X, X, X, X, X, X, X, X, X, X, X)) |
            Internal.Simd128.Shuffle(end, Vector128.Create(X, X, X, X, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15));
        var low = DecodeGuidDigits(head, out var validHead);
        var high = DecodeGuidDigits(tail, out var validTail);
        if ((validHead & validTail) != Vector128<byte>.AllBitsSet)
            return false;
        Vector128.Narrow(low, high).StoreUnsafe(ref output);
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
        return Internal.Simd128.NarrowUnsigned(low, high);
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
#endif
}
