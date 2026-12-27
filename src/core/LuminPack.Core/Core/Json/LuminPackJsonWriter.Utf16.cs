#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes a UTF-16 string or property head entirely within an owned output window.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="value">The immutable source string.</param>
    /// <param name="separate">Whether a comma precedes the opening quote.</param>
    /// <param name="property">Whether to append a colon and leave the writer ready for the value.</param>
    /// <returns>False without writing if the ordinary scalar operation is required.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteUtf16Window<TOptions>(string? value, bool separate, bool property)
        where TOptions : struct, ILuminPackOptions
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            !(HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) ||
            default(TOptions).JsonByteCount(1) != sizeof(char) || value is null || Owner is null)
            return false;

        int skip = separate ? 1 : 0;
        int punctuation = skip + (property ? 3 : 2);
        int length = value.Length;
        // A control character can expand to six code units. Bound both byte counts before arithmetic.
        if (length > (int.MaxValue / sizeof(char) - 4) / 6 ||
            !HasEnumerationCapacity(((length > 32 ? length * 6 : length) + punctuation) * sizeof(char)))
            return false;
        ref byte output = ref Current;
        ref byte body = ref Unsafe.Add(ref output, (skip + 1) * sizeof(char));
        if (length > 32)
            length = WriteUtf16Blocks(value, ref body);
        else
        {
            uint escapes = CopyLiteralOrFindEscapes(value, ref body);
            if (escapes != 0)
            {
                // A control expands to at most six code units. No punctuation or content has been written yet.
                int maximum = length + BitOperations.PopCount(escapes) * 5;
                if (!HasEnumerationCapacity((maximum + punctuation) * sizeof(char)))
                    return false;
                var target = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref body), maximum);
                length = WriteEscapedUtf16Block(value, target, escapes);
            }
        }
        if (separate)
            Unsafe.WriteUnaligned(ref output, (ushort)Comma);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, skip * sizeof(char)), (ushort)Quote);
        if (property)
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref body, length * sizeof(char)), (uint)Quote | ((uint)Colon << 16));
        else
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref body, length * sizeof(char)), (ushort)Quote);
        Advance((length + punctuation) * sizeof(char));
        IsFirstElement = property;
        return true;
    }

    /// <summary>Writes complete blocks and one bounded tail in the reserved worst-case range.</summary>
    /// <param name="value">The immutable string content, excluding punctuation.</param>
    /// <param name="body">The start of a window with room for six code units per input character.</param>
    /// <returns>The actual content width in characters.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteUtf16Blocks(scoped ReadOnlySpan<char> value, ref byte body)
    {
        int written = 0;
        while (value.Length >= 32)
        {
            ref byte first = ref Unsafe.Add(ref body, written * sizeof(char));
            var block = value.Slice(0, 32);
            uint mask = CopyLiteralOrFindEscapes(block, ref first);
            written += mask == 0 ? 32 :
                WriteEscapedUtf16Block(block, MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref first), 32 * 6), mask);
            value = value.Slice(32);
        }
        if (!value.IsEmpty)
        {
            ref byte first = ref Unsafe.Add(ref body, written * sizeof(char));
            uint mask = CopyLiteralOrFindEscapes(value, ref first);
            written += mask == 0 ? value.Length :
                WriteEscapedUtf16Block(value, MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref first), value.Length * 6), mask);
        }
        return written;
    }

    /// <summary>Copies literal ranges between the marked escapes without scanning them again.</summary>
    /// <param name="value">At most 32 UTF-16 code units.</param>
    /// <param name="target">The checked maximum content range, excluding punctuation.</param>
    /// <param name="escapes">One bit for each quote, backslash or control character.</param>
    /// <returns>The actual content width in characters.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteEscapedUtf16Block(scoped ReadOnlySpan<char> value, scoped Span<char> target, uint escapes)
    {
        int written = 0, start = 0;
        do
        {
            int index = BitOperations.TrailingZeroCount(escapes);
            if (index != start)
            {
                value.Slice(start, index - start).CopyTo(target.Slice(written));
                written += index - start;
            }
            char c = value[index];
            char pair = GetUtf16EscapePairCode(c);
            target[written++] = '\\';
            if (pair != 0)
                target[written++] = pair;
            else
            {
                target[written++] = 'u';
                target[written++] = '0';
                target[written++] = '0';
                target[written++] = HexCharUtf16(c >> 4);
                target[written++] = HexCharUtf16(c & 15);
            }
            start = index + 1;
            escapes &= escapes - 1;
        } while (escapes != 0);
        value.Slice(start).CopyTo(target.Slice(written));
        return written + value.Length - start;
    }

    /// <summary>Labels the exact lanes that require JSON escaping.</summary>
    /// <param name="block">Eight in-range code units.</param>
    /// <returns>All bits set in each exceptional lane.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Utf16EscapeLanes(Vector128<ushort> block) =>
        Vector128.LessThan(block, Vector128.Create((ushort)32)) |
        Vector128.Equals(block, Vector128.Create((ushort)Quote)) |
        Vector128.Equals(block, Vector128.Create((ushort)Backslash));

    /// <summary>Checks overlapping, bounded ends before copying any of the loaded characters.</summary>
    /// <param name="value">At most 32 characters of an immutable string.</param>
    /// <param name="destination">The beginning of a window large enough for the literal.</param>
    /// <returns>Zero after a complete copy, otherwise the exact escape positions without storing anything.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint CopyLiteralOrFindEscapes(scoped ReadOnlySpan<char> value, ref byte destination)
    {
        ref byte source = ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(value));
        int length = value.Length;
        if (length < 4)
        {
            uint bits = SmallEscapeMask(value);
            if (bits == 0)
                LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, (uint)length * sizeof(char));
            return bits;
        }
        if (length < 8)
        {
            int offset = (length - 4) * sizeof(char);
            nuint a = Unsafe.ReadUnaligned<nuint>(ref source);
            nuint b = Unsafe.ReadUnaligned<nuint>(ref Unsafe.Add(ref source, offset));
            // Subtraction can flag a following lane on borrow. Recover exact positions only on a hit.
            if ((LuminPackJsonStringScan.StopMask<ushort>(a) | LuminPackJsonStringScan.StopMask<ushort>(b)) != 0)
                return SmallEscapeMask(value);
            Unsafe.WriteUnaligned(ref destination, a);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, offset), b);
            return 0;
        }

        ref ushort from = ref Unsafe.As<byte, ushort>(ref source);
        ref ushort to = ref Unsafe.As<byte, ushort>(ref destination);
        nuint tail = (nuint)(uint)(length - 8);
        var first = Vector128.LoadUnsafe(ref from);
        var last = Vector128.LoadUnsafe(ref from, tail);
        var left = Utf16EscapeLanes(first);
        var right = Utf16EscapeLanes(last);
        if (length > 16)
        {
            var second = Vector128.LoadUnsafe(ref from, 8);
            var penultimate = Vector128.LoadUnsafe(ref from, tail - 8);
            var innerLeft = Utf16EscapeLanes(second);
            var innerRight = Utf16EscapeLanes(penultimate);
            if ((left | right | innerLeft | innerRight) != Vector128<ushort>.Zero)
                return left.ExtractMostSignificantBits() | (right.ExtractMostSignificantBits() << (int)tail) |
                    (innerLeft.ExtractMostSignificantBits() << 8) | (innerRight.ExtractMostSignificantBits() << ((int)tail - 8));
            second.StoreUnsafe(ref to, 8);
            penultimate.StoreUnsafe(ref to, tail - 8);
        }
        else if ((left | right) != Vector128<ushort>.Zero)
            return left.ExtractMostSignificantBits() | (right.ExtractMostSignificantBits() << (int)tail);

        first.StoreUnsafe(ref to);
        last.StoreUnsafe(ref to, tail);
        return 0;
    }

    /// <summary>Builds the exact escape positions for a string shorter than one vector.</summary>
    /// <param name="value">At most seven characters.</param>
    /// <returns>One bit per exceptional code unit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SmallEscapeMask(scoped ReadOnlySpan<char> value)
    {
        uint mask = 0;
        for (int i = 0; i < value.Length; i++)
            if (NeedsJsonEscape(value[i]))
                mask |= 1u << i;
        return mask;
    }
}
#endif
