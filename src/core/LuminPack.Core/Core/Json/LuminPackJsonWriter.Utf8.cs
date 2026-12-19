#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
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

    /// <summary>Narrows retained ASCII blocks and handles non-ASCII runs below U+0800.</summary>
    /// <param name="value">At least 32 characters of string content.</param>
    /// <returns>Whether the complete string was written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteNarrowUtf8(scoped ReadOnlySpan<char> value)
    {
        // A late miss can leave a narrowed prefix in the uncommitted space.
        // Keep fixed spans and external writers on their existing failure path.
        if (IntPtr.Size != 8 || !(Avx2.IsSupported || (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)) ||
            Owner is null || !HasUtf8Window(value, value.Length))
            return false;

        if (AdvSimd.Arm64.IsSupported)
            return TryWriteNarrowArm64(value);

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
                return ((lower | upper) & Vector256.Create((short)-128)) != Vector256<short>.Zero &&
                    TryWriteUtf8Pairs(value, index);
            Avx2.Permute4x64(packed.AsUInt64(), 0xd8).AsByte().StoreUnsafe(ref output, (nuint)index);
            if (index == last)
                break;
            index = Math.Min(last, index + 32);
        }
        Advance(value.Length);
        return true;
    }

    /// <summary>Holds the shuffle masks for groups of eight one- or two-byte sequences.</summary>
    private static class Utf8PairShuffle
    {
        internal static readonly Vector128<byte>[] Table = Create(false);

        /// <summary>Builds contiguous or overlapping shuffle masks for eight one- or two-byte characters.</summary>
        /// <param name="contiguous">Whether private room allows one padded store.</param>
        /// <returns>One shuffle per mask of two-byte output sequences.</returns>
        internal static Vector128<byte>[] Create(bool contiguous)
        {
            var result = new Vector128<byte>[256];
            Span<byte> indices = stackalloc byte[16];
            for (int mask = 0; mask < result.Length; mask++)
            {
                int n = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    // The mask selects the optional first byte of each pair.
                    if ((mask & (1 << bit)) != 0)
                        indices[n++] = (byte)(2 * bit);
                    indices[n++] = (byte)(2 * bit + 1);
                }
                if (contiguous)
                {
                    indices.Slice(n).Fill(0x80);
                    result[mask] = Vector128.LoadUnsafe(ref indices[0]);
                }
                else
                    result[mask] = Vector128.Create(Vector64.LoadUnsafe(ref indices[0]), Vector64.LoadUnsafe(ref indices[n - 8]));
            }
            return result;
        }
    }

    /// <summary>Writes the two overlapping ends of one expanded group.</summary>
    /// <param name="output">The next byte in a window with space for sixteen bytes.</param>
    /// <param name="pairs">Eight optional first bytes interleaved with the required last bytes.</param>
    /// <param name="mask">One bit for each leading byte to retain.</param>
    /// <returns>Eight bytes plus the selected first bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WritePairGroup(ref byte output, Vector128<byte> pairs, uint mask)
    {
        // A byte shuffle operates within one 128-bit lane even on wider x86 targets.
        // The two stores overlap by 8 - popcount(mask) identical bytes.
        var bytes = Ssse3.Shuffle(pairs, Utf8PairShuffle.Table[mask]);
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
        if (IntPtr.Size == 8 && ((Sse2.IsSupported && Ssse3.IsSupported && Popcnt.IsSupported) || AdvSimd.Arm64.IsSupported))
        {
            ref short input = ref Unsafe.As<char, short>(ref MemoryMarshal.GetReference(value));
            for (; i <= length - 16; i += 16)
            {
                // A saturated non-ASCII lane is zero or negative as a signed byte.
                // Both are rejected by the control check before the first store.
                var first = Vector128.LoadUnsafe(ref input, (nuint)i);
                var second = Vector128.LoadUnsafe(ref input, (nuint)i + 8);
                var chars = Sse2.IsSupported ? Sse2.PackUnsignedSaturate(first, second) :
                    AdvSimd.ExtractNarrowingSaturateUnsignedUpper(AdvSimd.ExtractNarrowingSaturateUnsignedLower(first), second);
                var tab = Vector128.Equals(chars, Vector128.Create((byte)9));
                var lf = Vector128.Equals(chars, Vector128.Create((byte)10));
                var cr = Vector128.Equals(chars, Vector128.Create((byte)13));
                var control = Vector128.LessThan(chars.AsSByte(), Vector128.Create((sbyte)32)).AsByte();
                if (Vector128.AndNot(control, tab | lf | cr) != Vector128<byte>.Zero)
                    break;
                var special = control | Vector128.Equals(chars, Vector128.Create(Quote)) |
                    Vector128.Equals(chars, Vector128.Create(Backslash));
                var codes = chars ^ ((tab & Vector128.Create((byte)(9 ^ 't'))) |
                    (lf & Vector128.Create((byte)(10 ^ 'n'))) | (cr & Vector128.Create((byte)(13 ^ 'r'))));
                var slash = Vector128.Create(Backslash);
                if (AdvSimd.Arm64.IsSupported)
                {
                    ref var table = ref MemoryMarshal.GetArrayDataReference(Utf8PairShuffle.Table);
                    var low = Vector128.WidenLower(special.AsSByte()).AsUInt16();
                    var high = Vector128.WidenUpper(special.AsSByte()).AsUInt16();
                    written += WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, written), AdvSimd.Arm64.ZipLow(slash, codes), low);
                    written += WritePairGroupArm64(ref table, ref Unsafe.Add(ref output, written), AdvSimd.Arm64.ZipHigh(slash, codes), high);
                }
                else
                {
                    uint mask = Vector128.ExtractMostSignificantBits(special);
                    written += WritePairGroup(ref Unsafe.Add(ref output, written), Sse2.UnpackLow(slash, codes), mask & 255);
                    written += WritePairGroup(ref Unsafe.Add(ref output, written), Sse2.UnpackHigh(slash, codes), mask >> 8);
                }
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

    /// <summary>Writes non-escaping UTF-16 input below U+0800, reusing the pair compaction masks.</summary>
    /// <param name="value">The retained input whose initial ASCII narrowing encountered a high bit.</param>
    /// <param name="index">The length of the proven ASCII prefix.</param>
    /// <returns>Whether the whole string was encoded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteUtf8Pairs(scoped ReadOnlySpan<char> value, int index)
    {
        if (!Avx2.IsSupported || !Ssse3.IsSupported || !Popcnt.IsSupported || !BitConverter.IsLittleEndian ||
            value.Length > int.MaxValue / 3 || !HasUtf8Window(value, value.Length * 3))
            return false;

        // The first byte of each pair is optional, just as for short escapes.
        // Leave room for a full Unicode tail after the last complete block.
        int count = index;
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        while (index <= value.Length - 16)
        {
            var block = Vector256.LoadUnsafe(ref input, (nuint)index);
            var invalid = Vector256.GreaterThan(block - Vector256.Create((ushort)32), Vector256.Create((ushort)(0x7ff - 32))) |
                Vector256.Equals(block, Vector256.Create((ushort)Quote)) | Vector256.Equals(block, Vector256.Create((ushort)Backslash));
            if (invalid != Vector256<ushort>.Zero)
                return TryWriteVariableUtf8(value.Slice(index), count);

            var wide = Vector256.GreaterThan(block.AsInt16(), Vector256.Create((short)127)).AsUInt16();
            var leading = (block >> 6) | Vector256.Create((ushort)0xc0);
            var trailing = ((block << 8) & Vector256.Create((ushort)0x3f00)) | Vector256.Create((ushort)0x8000);
            var pairs = Vector256.ConditionalSelect(wide, leading | trailing, block << 8).AsByte();
            uint mask = wide.ExtractMostSignificantBits();
            count += WritePairGroup(ref Unsafe.Add(ref output, count), pairs.GetLower(), mask & 255u);
            count += WritePairGroup(ref Unsafe.Add(ref output, count), pairs.GetUpper(), mask >> 8);
            index += 16;
        }
        return TryWriteMixedUtf8(value.Slice(index), count);
    }

    /// <summary>Encodes complete UTF-16 groups whose scalars all occupy three bytes in UTF-8.</summary>
    /// <param name="value">At least eight UTF-16 code units, including possible escapes.</param>
    /// <returns>Whether the complete string content was emitted.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteUtf8Triples(scoped ReadOnlySpan<char> value)
    {
        // Like the ASCII path, a late miss can leave uncommitted bytes in
        // private storage. The fallback rewrites that prefix in full.
        if (IntPtr.Size != 8 || !BitConverter.IsLittleEndian || Owner is null ||
            !(Ssse3.IsSupported || AdvSimd.Arm64.IsSupported) ||
            value.Length > int.MaxValue / 3)
            return false;
        if (!HasUtf8Window(value, value.Length * 3))
        {
            if (value.Length < 32 || !HasUtf8Window(value, value.Length))
                return false;
            return AdvSimd.Arm64.IsSupported ? TryWriteVariableArm64(value, 0) :
                Avx2.IsSupported && Ssse3.IsSupported && Popcnt.IsSupported && TryWriteVariableUtf8(value, 0);
        }

        int index = 0;
        int count = 0;
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;

#if NET9_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && value.Length >= 16)
        {
            index = WriteTriplesArm64(ref input, ref output, value.Length);
            count = index * 3;
            if (index == value.Length)
            {
                Advance(count);
                return true;
            }
        }
#endif
        // Each lane produces 24 bytes. Store [0, 16) and [8, 24) with identical
        // overlap. A high shuffle bit contributes zero for the other vector.
        const byte X = 0x80;
        var leadStart = Vector128.Create((byte)0, X, X, 2, X, X, 4, X, X, 6, X, X, 8, X, X, 10);
        var tailStart = Vector128.Create(X, 0, 1, X, 2, 3, X, 4, 5, X, 6, 7, X, 8, 9, X);
        var leadEnd = Vector128.Create(X, 6, X, X, 8, X, X, 10, X, X, 12, X, X, 14, X, X);
        var tailEnd = Vector128.Create((byte)5, X, 6, 7, X, 8, 9, X, 10, 11, X, 12, 13, X, 14, 15);

        while (Avx2.IsSupported && index <= value.Length - 16)
        {
            var block = Vector256.LoadUnsafe(ref input, (nuint)index);
            var tag = block & Vector256.Create((ushort)0xf800);
            if ((Vector256.Equals(tag, Vector256<ushort>.Zero) |
                Vector256.Equals(tag, Vector256.Create((ushort)0xd800))) != Vector256<ushort>.Zero)
                break;

            var lead = ((block >> 12) | Vector256.Create((ushort)0xe0)).AsByte();
            var tail = (((block >> 6) & Vector256.Create((ushort)0x003f)) | ((block << 8) & Vector256.Create((ushort)0x3f00)) |
                Vector256.Create((ushort)0x8080)).AsByte();
            var start = Avx2.Shuffle(lead, Vector256.Create(leadStart, leadStart)) |
                Avx2.Shuffle(tail, Vector256.Create(tailStart, tailStart));
            var end = Avx2.Shuffle(lead, Vector256.Create(leadEnd, leadEnd)) |
                Avx2.Shuffle(tail, Vector256.Create(tailEnd, tailEnd));
            start.GetLower().StoreUnsafe(ref output, (nuint)count);
            end.GetLower().StoreUnsafe(ref output, (nuint)count + 8);
            start.GetUpper().StoreUnsafe(ref output, (nuint)count + 24);
            end.GetUpper().StoreUnsafe(ref output, (nuint)count + 32);
            index += 16;
            count += 48;
        }

        while (index <= value.Length - 8)
        {
            var block = Vector128.LoadUnsafe(ref input, (nuint)index);
            var tag = block & Vector128.Create((ushort)0xf800);
            if ((Vector128.Equals(tag, Vector128<ushort>.Zero) |
                Vector128.Equals(tag, Vector128.Create((ushort)0xd800))) != Vector128<ushort>.Zero)
            {
                if (AdvSimd.Arm64.IsSupported)
                    return TryWriteVariableArm64(value.Slice(index), count);
                if (value.Length - index >= 16 && Avx2.IsSupported && Ssse3.IsSupported && Popcnt.IsSupported)
                    return TryWriteVariableUtf8(value.Slice(index), count);
                break;
            }

            var lead = ((block >> 12) | Vector128.Create((ushort)0xe0)).AsByte();
            var tail = (((block >> 6) & Vector128.Create((ushort)0x003f)) | ((block << 8) & Vector128.Create((ushort)0x3f00)) |
                Vector128.Create((ushort)0x8080)).AsByte();
            // ARM64 looks up the lead bytes and continuation pairs in two consecutive registers.
            var start = AdvSimd.Arm64.IsSupported
                ? AdvSimd.Arm64.VectorTableLookup((lead, tail), Vector128.Create((byte)0, 16, 17, 2, 18, 19, 4, 20, 21, 6, 22, 23, 8, 24, 25, 10))
                : Vector128.Shuffle(lead, leadStart) | Vector128.Shuffle(tail, tailStart);
            var end = AdvSimd.Arm64.IsSupported
                ? AdvSimd.Arm64.VectorTableLookup((lead, tail), Vector128.Create((byte)21, 6, 22, 23, 8, 24, 25, 10, 26, 27, 12, 28, 29, 14, 30, 31))
                : Vector128.Shuffle(lead, leadEnd) | Vector128.Shuffle(tail, tailEnd);
            start.StoreUnsafe(ref output, (nuint)count);
            end.StoreUnsafe(ref output, (nuint)count + 8);
            index += 8;
            count += 24;
        }

        // Leave long mixed runs on other architectures to the general transcoder.
        if (value.Length - index > 256)
            return false;
        return TryWriteMixedUtf8(value.Slice(index), count);
    }

    /// <summary>Shuffle controls for four UTF-16 input units that each produce one, two or three bytes.</summary>
    private static class Utf8MixedShuffle
    {
        internal static readonly Vector128<byte>[] Table = Create();

        /// <summary>Packs optional leading bytes and a mandatory final byte per unit.</summary>
        /// <returns>One control vector for each combination of the eight optional-byte flags.</returns>
        private static Vector128<byte>[] Create()
        {
            var table = new Vector128<byte>[256];
            Span<byte> lanes = stackalloc byte[16];
            for (int mask = 0; mask < table.Length; mask++)
            {
                lanes.Fill(0x80);
                int n = 0;
                for (int i = 0; i < 4; i++)
                {
                    // Each interleaved dword holds [lead, unused, middle, last].
                    if ((mask & (2 << (i * 2))) != 0)
                        lanes[n++] = (byte)(i * 4);
                    if ((mask & (1 << (i * 2))) != 0)
                        lanes[n++] = (byte)(i * 4 + 2);
                    lanes[n++] = (byte)(i * 4 + 3);
                }
                table[mask] = Vector128.LoadUnsafe(ref lanes[0]);
            }
            return table;
        }
    }

    /// <summary>Packs four units into a validated private window, leaving any padding uncommitted.</summary>
    /// <param name="table">The first of the 256 shuffle controls.</param>
    /// <param name="output">At least sixteen available bytes.</param>
    /// <param name="data">Four interleaved dwords.</param>
    /// <param name="mask">The eight optional-byte flags.</param>
    /// <returns>The exact UTF-8 length of these four units.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int StoreMixedGroup(ref Vector128<byte> table, ref byte output, Vector128<byte> data, byte mask)
    {
        Ssse3.Shuffle(data, Unsafe.Add(ref table, (nuint)mask)).StoreUnsafe(ref output);
        return 4 + (int)Popcnt.PopCount(mask);
    }

    /// <summary>Continues a private UTF-8 write across changes in sequence width without re-encoding the prefix.</summary>
    /// <param name="value">The remaining input from a non-overlapping string window.</param>
    /// <param name="count">The number of uncommitted bytes preceding this input.</param>
    /// <returns>Whether the complete input and prefix were committed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteVariableUtf8(scoped ReadOnlySpan<char> value, int count)
    {
        ref ushort input = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value));
        ref byte output = ref Current;
        ref var table = ref MemoryMarshal.GetArrayDataReference(Utf8MixedShuffle.Table);
        int room = (int)Unsafe.ByteOffset(ref Cursor, ref _end);
        int index = 0;
        while (index <= value.Length - 16)
        {
            // Four private stores start at most 12 bytes apart. The last store needs 16 bytes.
            if (count > room - (3 * 12 + 16))
                break;
            var block = Vector256.LoadUnsafe(ref input, (nuint)index);
            var escape = Vector256.LessThan(block, Vector256.Create((ushort)32)) |
                Vector256.Equals(block, Vector256.Create((ushort)Quote)) |
                Vector256.Equals(block, Vector256.Create((ushort)Backslash));
            if (escape != Vector256<ushort>.Zero)
                return false;

            var ascii = Vector256.Equals(block & Vector256.Create((ushort)0xff80), Vector256<ushort>.Zero);
            var tag = block & Vector256.Create((ushort)0xf800);
            var narrow = Vector256.Equals(tag, Vector256<ushort>.Zero);
            var surrogates = Vector256.Equals(tag, Vector256.Create((ushort)0xd800));
            var triples = ~(narrow | surrogates);
            var lead = (block >> 12) | Vector256.Create((ushort)0xe0);
            var tail = ((block >> 6) & Vector256.Create((ushort)0x3f)) | ((block << 8) & Vector256.Create((ushort)0x3f00)) |
                Vector256.Create((ushort)0x8080) | (narrow & Vector256.Create((ushort)0x40));
            tail = Vector256.ConditionalSelect(ascii, block << 8, tail);
            int pending = 0;
            if (surrogates != Vector256<ushort>.Zero)
            {
                // A pair contributes two bytes per lane. Shift across the 128-bit boundary
                // and require exactly one low surrogate after each high surrogate.
                var high = Vector256.Equals(block & Vector256.Create((ushort)0xfc00), Vector256.Create((ushort)0xd800));
                var low = surrogates ^ high;
                var previous = Avx2.AlignRight(block.AsByte(), Avx2.Permute2x128(block, block, 0x08).AsByte(), 14).AsUInt16();
                if (Vector256.Equals(previous & Vector256.Create((ushort)0xfc00), Vector256.Create((ushort)0xd800)) != low)
                    break;

                // Subtract the high-surrogate base and add 0x10000 >> 10 before splitting
                // the scalar. Its two remaining high bits go into the third UTF-8 byte.
                var adjusted = block - Vector256.Create((ushort)(0xd800 - 0x40));
                var upper = (adjusted >> 8) | ((adjusted << 6) & Vector256.Create((ushort)0x3f00)) |
                    Vector256.Create((ushort)0x80f0);
                tail = Vector256.ConditionalSelect(low & Vector256.Create((ushort)0x30), previous << 4, tail);
                tail = Vector256.ConditionalSelect(high, upper, tail);
                pending = (int)(high.AsByte().ExtractMostSignificantBits() >> 31);
            }

            // Low flag for a second byte, high flag for a third. AVX2 unpacks each half independently.
            uint mask = Avx2.BlendVariable(triples.AsByte(), (~ascii).AsByte(), Vector256.Create((ushort)0x00ff).AsByte())
                .ExtractMostSignificantBits();
            var first = Avx2.UnpackLow(lead, tail).AsByte();
            var second = Avx2.UnpackHigh(lead, tail).AsByte();
            count += StoreMixedGroup(ref table, ref Unsafe.Add(ref output, count), first.GetLower(), unchecked((byte)mask));
            count += StoreMixedGroup(ref table, ref Unsafe.Add(ref output, count), second.GetLower(), unchecked((byte)(mask >> 8)));
            count += StoreMixedGroup(ref table, ref Unsafe.Add(ref output, count), first.GetUpper(), unchecked((byte)(mask >> 16)));
            count += StoreMixedGroup(ref table, ref Unsafe.Add(ref output, count), second.GetUpper(), (byte)(mask >> 24));
            // Retry a trailing high surrogate together with its partner or the scalar replacement path.
            index += 16 - pending;
            count -= 2 * pending;
        }
        if (count > room - 3 * (value.Length - index))
            return false;
        return TryWriteMixedUtf8(value.Slice(index), count);
    }

    /// <summary>Checks escapes and writes a bounded UTF-8 tail including surrogate pairs.</summary>
    /// <param name="value">The remaining input after zero or more vector blocks.</param>
    /// <param name="count">The number of uncommitted UTF-8 bytes already written.</param>
    /// <returns>Whether all input was encoded and the combined output was committed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryWriteMixedUtf8(scoped ReadOnlySpan<char> value, int count)
    {
        ref byte output = ref Current;
        int index = 0;
        while (index < value.Length)
        {
            uint c = value[index++];
            ref byte dst = ref Unsafe.Add(ref output, count);
            if (c <= 0x7f)
            {
                if (NeedsJsonEscape((char)c))
                    return false;
                dst = (byte)c;
                count++;
            }
            else if (c < 0x800)
            {
                WriteNonAsciiScalar(ref dst, c, 2);
                count += 2;
            }
            else if ((c & 0xf800) != 0xd800)
            {
                WriteNonAsciiScalar(ref dst, c, 3);
                count += 3;
            }
            else if (char.IsHighSurrogate((char)c) && index < value.Length && char.IsLowSurrogate(value[index]))
            {
                c = 0x10000u + ((c - 0xd800u) << 10) + (value[index++] - 0xdc00u);
                WriteNonAsciiScalar(ref dst, c, 4);
                count += 4;
            }
            else
            {
                WriteNonAsciiScalar(ref dst, 0xfffd, 3);
                count += 3;
            }
        }
        Advance(count);
        return true;
    }
}
#endif
