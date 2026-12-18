#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Checks an entire UTF-8 write without growing or committing a window.</summary>
    /// <param name="value">The input string or stable builder snapshot.</param>
    /// <param name="count">The complete output bound in bytes.</param>
    /// <returns>Whether the window fits and external storage cannot alias the source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool HasUtf8Window(scoped ReadOnlySpan<char> value, int count) =>
        HasEnumerationCapacity(count) && (uint)Position <= (uint)Buffer.Length &&
        value.Length <= int.MaxValue / 2 && !MemoryMarshal.AsBytes(value).Overlaps(Buffer);

    /// <summary>Checks and narrows complete ASCII blocks inside the retained output window.</summary>
    /// <param name="value">At least 32 characters with one available byte per character.</param>
    /// <returns>Whether the complete string was written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteAsciiContent(scoped ReadOnlySpan<char> value)
    {
        // A late miss can leave a narrowed prefix in the uncommitted space.
        // Keep fixed spans and external writers on their existing failure path.
        if (IntPtr.Size != 8 || !Avx2.IsSupported || Owner is null || !HasUtf8Window(value, value.Length))
            return false;

        // AVX2 packing produces 32 bytes in four interleaved lanes. The final
        // block ends exactly at the input boundary and can repeat only ASCII.
        // A miss leaves the cursor in place for the ordinary string writer.
        ref short input = ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        int last = value.Length - 32;
        int index = 0;
        while (true)
        {
            var lower = Vector256.LoadUnsafe(ref input, (nuint)index);
            var upper = Vector256.LoadUnsafe(ref input, (nuint)index + 16);
            // Saturation maps non-ASCII lanes to zero or a byte with the high bit set.
            var packed = Avx2.PackUnsignedSaturate(lower, upper);
            var special = Vector256.LessThan(packed.AsSByte(), Vector256.Create((sbyte)32)).AsByte() |
                Vector256.Equals(packed, Vector256.Create(Quote)) | Vector256.Equals(packed, Vector256.Create(Backslash));
            if (special != Vector256<byte>.Zero)
                return false;
            Avx2.Permute4x64(packed.AsUInt64(), 0xd8).AsByte().StoreUnsafe(ref output, (nuint)index);
            if (index == last)
                break;
            index = Math.Min(last, index + 32);
        }
        Advance(value.Length);
        return true;
    }

    /// <summary>Holds the shuffle masks for the eight possible escape positions in one group.</summary>
    private static class EscapeShuffle
    {
        internal static readonly Vector128<byte>[] Table = Create();

        /// <summary>Indexes the first and last eight encoded bytes of eight one- or two-byte characters.</summary>
        /// <returns>One shuffle per mask of characters requiring a backslash.</returns>
        private static Vector128<byte>[] Create()
        {
            var result = new Vector128<byte>[256];
            Span<byte> indices = stackalloc byte[16];
            for (int mask = 0; mask < result.Length; mask++)
            {
                int n = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    // Interleaved pairs contain a candidate backslash followed by the code.
                    if ((mask & (1 << bit)) != 0)
                        indices[n++] = (byte)(2 * bit);
                    indices[n++] = (byte)(2 * bit + 1);
                }
                result[mask] = Vector128.Create(Vector64.LoadUnsafe(ref indices[0]), Vector64.LoadUnsafe(ref indices[n - 8]));
            }
            return result;
        }
    }

    /// <summary>Writes the two overlapping ends of one expanded group.</summary>
    /// <param name="output">The next byte in a window with space for sixteen bytes.</param>
    /// <param name="pairs">Eight candidate backslashes interleaved with character codes.</param>
    /// <param name="mask">One bit for each backslash to retain.</param>
    /// <returns>Eight characters plus the selected backslashes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteEscapeGroup(ref byte output, Vector128<byte> pairs, uint mask)
    {
        // A byte shuffle operates within one 128-bit lane even on wider x86 targets.
        // The two stores overlap by 8 - popcount(mask) identical bytes.
        var bytes = Ssse3.Shuffle(pairs, EscapeShuffle.Table[mask]);
        uint count = Popcnt.PopCount(mask);
        bytes.GetLower().StoreUnsafe(ref output);
        bytes.GetUpper().StoreUnsafe(ref output, count);
        return (int)count + 8;
    }

    /// <summary>Writes nearby ASCII escapes in the current window without crossing a growth boundary.</summary>
    /// <param name="value">The remaining content, including a short ordinary prefix.</param>
    /// <returns>The number of complete UTF-16 code units written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int WriteAsciiEscapeRun(scoped ReadOnlySpan<char> value)
    {
        int length = Math.Min(128, value.Length);
        // At most six bytes per character. For fixed and external output keep
        // the original growth and failure boundaries if the whole value might not fit.
        if ((Owner is null && length != value.Length) || !HasUtf8Window(value, length * 6))
            return 0;

        // Only tab, line feed, carriage return, quote and backslash have short forms.
        // Other controls use lowercase hex, including backspace and form feed.
        const byte hex = (byte)'u', tabCode = (byte)'t', lineFeed = (byte)'n', carriageReturn = (byte)'r';
        ReadOnlySpan<byte> escapes = new byte[]
        {
            hex, hex, hex, hex, hex, hex, hex, hex, hex, tabCode, lineFeed, hex, hex, carriageReturn, hex, hex,
            hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex, hex,
              0,   0, Quote,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
              0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
              0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
              0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0, Backslash,   0,   0,   0,
              0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
              0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
        };
        ref byte output = ref Current;
        int written = 0;
        int i = 0;
        if (IntPtr.Size == 8 && Sse2.IsSupported && Ssse3.IsSupported && Popcnt.IsSupported)
        {
            ref short input = ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(value));
            for (; i <= length - 16; i += 16)
            {
                // A saturated non-ASCII lane is zero or negative as a signed byte.
                // Both are rejected by the control check before the first store.
                var chars = Sse2.PackUnsignedSaturate(Vector128.LoadUnsafe(ref input, (nuint)i),
                    Vector128.LoadUnsafe(ref input, (nuint)i + 8));
                var tab = Vector128.Equals(chars, Vector128.Create((byte)9));
                var lf = Vector128.Equals(chars, Vector128.Create((byte)10));
                var cr = Vector128.Equals(chars, Vector128.Create((byte)13));
                var control = Vector128.LessThan(chars.AsSByte(), Vector128.Create((sbyte)32)).AsByte();
                if (Vector128.AndNot(control, tab | lf | cr) != Vector128<byte>.Zero)
                    break;
                var special = control | Vector128.Equals(chars, Vector128.Create(Quote)) |
                    Vector128.Equals(chars, Vector128.Create(Backslash));
                uint mask = Vector128.ExtractMostSignificantBits(special);
                var codes = chars ^ ((tab & Vector128.Create((byte)(9 ^ 't'))) |
                    (lf & Vector128.Create((byte)(10 ^ 'n'))) | (cr & Vector128.Create((byte)(13 ^ 'r'))));
                var slash = Vector128.Create(Backslash);
                written += WriteEscapeGroup(ref Unsafe.Add(ref output, written), Sse2.UnpackLow(slash, codes), mask & 255);
                written += WriteEscapeGroup(ref Unsafe.Add(ref output, written), Sse2.UnpackHigh(slash, codes), mask >> 8);
            }
        }
        for (; i < length; i++)
        {
            char c = value[i];
            if (c >= 128)
                break;
            ref byte destination = ref Unsafe.Add(ref output, (nint)(uint)written);
            byte code = escapes[c];
            if (code == 0)
            {
                destination = (byte)c;
                written++;
            }
            else if (code != hex)
            {
                Unsafe.WriteUnaligned(ref destination, (ushort)(Backslash | (code << 8)));
                written += 2;
            }
            else
            {
                Unsafe.WriteUnaligned(ref destination, 0x3030755Cu);
                Unsafe.Add(ref destination, 4) = (byte)('0' + (c >> 4));
                Unsafe.Add(ref destination, 5) = HexChar(c & 15);
                written += 6;
            }
        }
        Advance(written);
        return i;
    }

    /// <summary>Encodes mixed Unicode content after proving the complete output window.</summary>
    /// <param name="value">The unescaped UTF-16 input.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteMixedUtf8(scoped ReadOnlySpan<char> value)
    {
        // Limit scalar conversion to short strings containing surrogates. A pair needs
        // four bytes, and an unpaired surrogate uses the normal three-byte replacement.
        ref byte output = ref Current;
        int count = 0;
        for (int i = 0; i < value.Length; i++)
        {
            ref byte dst = ref Unsafe.Add(ref output, count);
            uint c = value[i];
            if (c <= 127)
            {
                dst = (byte)c;
                count++;
            }
            else if (c < 2048)
            {
                WriteNonAsciiScalar(ref dst, c, 2);
                count += 2;
            }
            else if (char.IsHighSurrogate((char)c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                c = 0x10000u + ((c - 0xd800u) << 10) + (value[++i] - 0xdc00u);
                WriteNonAsciiScalar(ref dst, c, 4);
                count += 4;
            }
            else
            {
                WriteNonAsciiScalar(ref dst, char.IsSurrogate((char)c) ? 0xfffd : c, 3);
                count += 3;
            }
        }
        Advance(count);
    }
}
#endif
