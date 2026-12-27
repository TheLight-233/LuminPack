using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Code;
using LuminPack.Internal;
#if NET8_0_OR_GREATER
using System.Buffers;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;
#endif

namespace LuminPack.Utility;

/// <summary>Compact Latin-1 payloads of the UTF-16 length string record.</summary>
/// <remarks>
/// A UTF-16 length record stores a positive even header for its raw code-unit byte count. A string whose code units
/// are all at most U+00FF instead stores the odd header <c>(length &lt;&lt; 1) | 1</c> followed by one byte per
/// character. Both forms carry the character count in <c>header &gt;&gt; 1</c>; readers accept both, so every record
/// written before the compact form remains readable, and an older reader rejects a compact record as malformed
/// instead of misreading it.
/// </remarks>
public static partial class StringSerializer
{
    /// <summary>Encodes the compact record header of a Latin-1 payload.</summary>
    /// <param name="length">The character count.</param>
    /// <returns>The odd record header.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Latin1Header(int length) => (length << 1) | 1;

    /// <summary>Returns the payload width of a nonnegative UTF-16 length record header.</summary>
    /// <param name="header">The record header.</param>
    /// <returns>The payload byte count; negative headers stay negative.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Utf16RecordPayload(int header) => (header & 1) != 0 ? header >> 1 : header;

    /// <summary>Returns whether every code unit of a string fits one Latin-1 byte.</summary>
    /// <param name="value">The string.</param>
    /// <returns>Whether the compact payload represents the string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsLatin1(string value) => IsLatin1(value.AsSpan());

    /// <summary>Checks a character span using the same bounded Latin-1 kernels as string records.</summary>
    /// <param name="value">The complete character range.</param>
    /// <returns>Whether every code unit fits one byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsLatin1(ReadOnlySpan<char> value)
    {
#if NETSTANDARD2_1
        if (LuminPackBurst.TryIsLatin1(value, out bool latin1))
            return latin1;
#endif
        return IsLatin1Range(ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value)), value.Length);
    }

    /// <summary>Checks an existing character range without generic comparison boxing in unoptimized JIT tiers.</summary>
    /// <param name="chars">The first character, unused for an empty range.</param>
    /// <param name="length">The nonnegative character count.</param>
    /// <returns>Whether the original vector and scalar kernels accept the complete range.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLatin1Range(ref ushort chars, int length)
    {
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8)
        {
            if (length > 16)
                return IsLatin1Long(ref chars, (nuint)(uint)length);
            if (length >= 8)
                return ((Vector128.LoadUnsafe(ref chars) | Vector128.LoadUnsafe(ref chars, (nuint)(uint)(length - 8))) & Vector128.Create((ushort)0xFF00)) == Vector128<ushort>.Zero;
            if (length >= 4)
                return ((LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref chars)) |
                    LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref chars, (nint)(uint)(length - 4))))) & 0xFF00FF00FF00FF00UL) == 0;
        }
#endif
        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && length >= 4
#if NET8_0_OR_GREATER
            && !Vector128.IsHardwareAccelerated
#endif
            )
        {
            // Each SWAR word contains four complete UTF-16 code units.
            do
            {
                ulong word = LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref chars, (nint)(uint)i)));
                if ((word & 0xFF00FF00FF00FF00UL) != 0)
                    return false;
                i += 4;
            } while (i <= length - 4);
        }

        for (; i < length; i++)
        {
            if (Unsafe.Add(ref chars, (nint)(uint)i) > 0xFF)
                return false;
        }

        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks more than sixteen characters by combining whole vectors and testing their high bytes.</summary>
    /// <param name="chars">The first character.</param>
    /// <param name="length">The character count, above sixteen.</param>
    /// <returns>Whether every character is at most U+00FF.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static bool IsLatin1Long(ref ushort chars, nuint length)
    {
        nuint i = 0;
        if (Vector256.IsHardwareAccelerated && length >= 32)
        {
            var high = Vector256.Create((ushort)0xFF00);
            // Four vectors per test keep the loop's dependency chain short; the overlapping tail reads only
            // characters inside the string.
            for (; i + 64 <= length; i += 64)
            {
                var any = Vector256.LoadUnsafe(ref chars, i) | Vector256.LoadUnsafe(ref chars, i + 16) |
                    Vector256.LoadUnsafe(ref chars, i + 32) | Vector256.LoadUnsafe(ref chars, i + 48);
                if ((any & high) != Vector256<ushort>.Zero)
                    return false;
            }

            var tail = Vector256.LoadUnsafe(ref chars, length - 16);
            for (; i + 16 < length; i += 16)
                tail |= Vector256.LoadUnsafe(ref chars, i);
            return (tail & high) == Vector256<ushort>.Zero;
        }

        var high128 = Vector128.Create((ushort)0xFF00);
        for (; i + 32 <= length; i += 32)
        {
            var first = Vector128.LoadUnsafe(ref chars, i) | Vector128.LoadUnsafe(ref chars, i + 8);
            var second = Vector128.LoadUnsafe(ref chars, i + 16) | Vector128.LoadUnsafe(ref chars, i + 24);
            if (((first | second) & high128) != Vector128<ushort>.Zero)
                return false;
        }
        var rest = Vector128.LoadUnsafe(ref chars, length - 8);
        for (; i + 8 < length; i += 8)
            rest |= Vector128.LoadUnsafe(ref chars, i);
        return (rest & high128) == Vector128<ushort>.Zero;
    }
#endif

    /// <summary>Returns the exact payload width of a nonempty UTF-16 length record.</summary>
    /// <param name="value">The string.</param>
    /// <returns>One byte per character for Latin-1 text, otherwise two.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Utf16RecordPayloadLength(string value) => IsLatin1(value) ? value.Length : value.Length * sizeof(char);

    /// <summary>Writes a nonempty string's UTF-16 length record payload and returns its header.</summary>
    /// <param name="destination">The first payload byte, followed by room for <c>2 * value.Length</c> bytes.</param>
    /// <param name="value">The nonempty string.</param>
    /// <returns>The record header: the compact Latin-1 header, or the raw UTF-16 byte count.</returns>
    /// <remarks>Only the 1 to 16 character Latin-1 form is inlined; record sites stay small enough for the JIT to
    /// keep the writer's cursor in registers around them.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteUtf16RecordPayload(ref byte destination, string value)
    {
#if NET8_0_OR_GREATER
        int length = value.Length;
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && (uint)(length - 1) <= 15)
        {
            int header = TryWriteShortUtf16RecordPayload(ref destination, value, length);
            if (header != 0)
                return header;
        }
#endif
        return WriteUtf16RecordPayloadSlow(ref destination, value);
    }

#if NET8_0_OR_GREATER
    /// <summary>Writes a 1-to-16-character Latin-1 payload within its exact compact width.</summary>
    /// <param name="destination">The first payload byte, followed by room for the compact form.</param>
    /// <param name="value">The string, on a 64-bit target with accelerated 128-bit vectors.</param>
    /// <param name="length">The string's validated length, from 1 to 16.</param>
    /// <returns>The compact record header, or zero when a code unit is above U+00FF.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryWriteShortUtf16RecordPayload(ref byte destination, string value, int length)
    {
        if (length < 8)
            return WriteSmallUtf16Payload(ref destination, value, length, allowRaw: false) ? Latin1Header(length) : 0;

        ref ushort chars = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value.AsSpan()));
        var first = Vector128.LoadUnsafe(ref chars);
        var last = Vector128.LoadUnsafe(ref chars, (nuint)(uint)(length - 8));
        if (((first | last) & Vector128.Create((ushort)0xFF00)) != Vector128<ushort>.Zero)
            return 0;
        var narrowed = StringSerializer.NarrowValidatedLatin1(first, last).AsUInt64();
        LuminPackWriter.Write(ref destination, narrowed.ToScalar());
        LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)(length - 8)), narrowed.GetElement(1));
        return Latin1Header(length);
    }

    /// <summary>Writes one to seven characters from the same bounded loads used for classification.</summary>
    /// <param name="destination">The start of the reserved payload.</param>
    /// <param name="value">The captured string on a 64-bit target.</param>
    /// <param name="length">The validated character count from one through seven.</param>
    /// <param name="allowRaw">Whether the caller has room for the full UTF-16 representation.</param>
    /// <returns>True for a compact payload. Wide text writes raw bytes only if the caller reserved room.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool WriteSmallUtf16Payload(ref byte destination, string value, int length, bool allowRaw)
    {
        ref byte input = ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(value.AsSpan()));
        if (length >= 4)
        {
            nuint back = (nuint)(uint)(length - 4);
            ulong head = LuminPackReader.Read<ulong>(ref input);
            ulong tail = LuminPackReader.Read<ulong>(ref Unsafe.Add(ref input, back * sizeof(char)));
            if (((head | tail) & 0xFF00FF00FF00FF00UL) == 0)
            {
                WritePackedLatin1(ref destination, back, head, tail);
                return true;
            }
            if (!allowRaw)
                return false;
            LuminPackWriter.Write(ref destination, head);
            LuminPackWriter.Write(ref Unsafe.Add(ref destination, back * sizeof(char)), tail);
        }
        else if (length >= 2)
        {
            nuint back = (nuint)(uint)(length - 2);
            uint head = LuminPackReader.Read<uint>(ref input);
            uint tail = LuminPackReader.Read<uint>(ref Unsafe.Add(ref input, back * sizeof(char)));
            if (((head | tail) & 0xFF00FF00U) == 0)
            {
                LuminPackWriter.Write(ref destination, (ushort)(head | (head >> 8)));
                LuminPackWriter.Write(ref Unsafe.Add(ref destination, back), (ushort)(tail | (tail >> 8)));
                return true;
            }
            if (!allowRaw)
                return false;
            LuminPackWriter.Write(ref destination, head);
            LuminPackWriter.Write(ref Unsafe.Add(ref destination, back * sizeof(char)), tail);
        }
        else
        {
            ushort unit = LuminPackReader.Read<ushort>(ref input);
            if (unit <= 0xFF)
            {
                destination = (byte)unit;
                return true;
            }
            if (!allowRaw)
                return false;
            LuminPackWriter.Write(ref destination, unit);
        }
        return false;
    }

    /// <summary>Writes the compact payload of a 1 to 16 character Latin-1 string, or nothing for other text.</summary>
    /// <param name="destination">The first payload byte, followed by room for <c>value.Length</c> bytes.</param>
    /// <param name="value">A string of 1 to 16 characters, on a 64-bit target with accelerated 128-bit vectors.</param>
    /// <returns>The compact record header, or zero when a character is above U+00FF.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryWriteShortLatin1Payload(ref byte destination, string value) =>
        TryWriteShortUtf16RecordPayload(ref destination, value, value.Length);
#endif

    /// <summary>Writes any nonempty string's UTF-16 length record payload outside inlined record sites.</summary>
    /// <param name="destination">The first payload byte, followed by room for <c>2 * value.Length</c> bytes.</param>
    /// <param name="value">The nonempty string.</param>
    /// <returns>The record header.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    internal static int WriteUtf16RecordPayloadSlow(ref byte destination, string value)
    {
#if NETSTANDARD2_1
        int header = LuminPackBurst.TryWriteRecord(value, ref destination);
        if (header > 0)
            return header;
#endif
        int length = value.Length;
        ref char source = ref MemoryMarshal.GetReference(value.AsSpan());
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && length > 16)
            return WriteLongUtf16RecordPayload(ref destination, ref source, length, reserved: false);
#endif
        if (TryNarrowLatin1(ref source, ref destination, length))
            return Latin1Header(length);
        // A code unit above U+00FF: the narrowed prefix is overwritten by the raw payload.
        int bytes = length * sizeof(char);
        StringSerializer.SerializeUtf16(ref destination, ref Unsafe.As<char, byte>(ref source), (uint)bytes);
        return bytes;
    }

    /// <summary>Narrows characters to bytes when every one is at most U+00FF.</summary>
    /// <param name="source">The first character.</param>
    /// <param name="destination">Room for <paramref name="length"/> bytes.</param>
    /// <param name="length">The positive character count.</param>
    /// <returns>Whether every character narrowed; on false a prefix may have been written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryNarrowLatin1(ref char source, ref byte destination, int length)
    {
#if NETSTANDARD2_1
        if (LuminPackBurst.TryNarrowLatin1(ref source, ref destination, length, out bool narrowed))
            return narrowed;
#endif
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8)
        {
            ref ushort chars = ref Unsafe.As<char, ushort>(ref source);
            if (length > 16)
                return TryNarrowLatin1Long(ref chars, ref destination, (nuint)(uint)length);
            if (length >= 8)
            {
                // 8 to 16 characters: the first eight and the last eight cover the string.
                var first = Vector128.LoadUnsafe(ref chars);
                var last = Vector128.LoadUnsafe(ref chars, (nuint)(uint)(length - 8));
                if (((first | last) & Vector128.Create((ushort)0xFF00)) != Vector128<ushort>.Zero)
                    return false;
                var narrowed = StringSerializer.NarrowValidatedLatin1(first, last).AsUInt64();
                LuminPackWriter.Write(ref destination, narrowed.ToScalar());
                LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)(length - 8)), narrowed.GetElement(1));
                return true;
            }

            if (length >= 4)
            {
                // 4 to 7 characters: the first four and the last four.
                ulong head = LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref chars));
                ulong tail = LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref chars, (nint)(uint)(length - 4))));
                if (((head | tail) & 0xFF00FF00FF00FF00UL) != 0)
                    return false;
                WritePackedLatin1(ref destination, (nuint)(uint)(length - 4), head, tail);
                return true;
            }
        }
#endif
        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && length >= 4
#if NET8_0_OR_GREATER
            && !Vector128.IsHardwareAccelerated
#endif
            )
        {
            do
            {
                ulong word = LuminPackReader.Read<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref source, (nint)(uint)i)));
                if ((word & 0xFF00FF00FF00FF00UL) != 0)
                    return false;
                LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)i), PackLatin1(word));
                i += 4;
            } while (i <= length - 4);
        }

        for (; i < length; i++)
        {
            char c = Unsafe.Add(ref source, (nint)(uint)i);
            if (c > 0xFF)
                return false;
            Unsafe.Add(ref destination, (nint)(uint)i) = (byte)c;
        }

        return true;
    }

    /// <summary>Packs the low bytes of four characters.</summary>
    /// <param name="chars">Four characters whose high bytes are zero.</param>
    /// <returns>The four low bytes in order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint PackLatin1(ulong chars)
    {
        chars |= chars >> 8;
        chars &= 0x0000FFFF0000FFFFUL;
        return (uint)(chars | (chars >> 16));
    }

#if NET8_0_OR_GREATER
    /// <summary>Stores two validated groups of four Latin-1 characters.</summary>
    /// <param name="destination">The first byte of the bounded payload.</param>
    /// <param name="back">The offset of its last four bytes.</param>
    /// <param name="head">The first four code units with zero high bytes.</param>
    /// <param name="tail">The last four code units with zero high bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WritePackedLatin1(ref byte destination, nuint back, ulong head, ulong tail)
    {
        if (Sse2.X64.IsSupported)
        {
            var input = Vector128.Create(head, tail).AsInt16();
            ulong packed = Sse2.PackUnsignedSaturate(input, Vector128<short>.Zero).AsUInt64().ToScalar();
            LuminPackWriter.Write(ref destination, (uint)packed);
            LuminPackWriter.Write(ref Unsafe.Add(ref destination, back), (uint)(packed >> 32));
            return;
        }
        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
        {
            var input = Vector128.Create(head, tail).AsByte();
            var packed = AdvSimd.Arm64.UnzipEven(input, input).AsUInt32();
            LuminPackWriter.Write(ref destination, packed.ToScalar());
            LuminPackWriter.Write(ref Unsafe.Add(ref destination, back), packed.GetElement(1));
            return;
        }
        LuminPackWriter.Write(ref destination, PackLatin1(head));
        LuminPackWriter.Write(ref Unsafe.Add(ref destination, back), PackLatin1(tail));
    }
#endif

#if NET8_0_OR_GREATER
    /// <summary>Encodes a long record on an accelerated 64-bit target without reclassifying small widths.</summary>
    /// <param name="destination">The first payload byte, with room for the raw form.</param>
    /// <param name="source">The first UTF-16 character.</param>
    /// <param name="length">The character count, greater than sixteen.</param>
    /// <param name="reserved">Whether the reserved writer already handled 17 to 32 characters and up to 64 on a 256-bit target.</param>
    /// <returns>The compact or raw header.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteLongUtf16RecordPayload(ref byte destination, ref char source, int length, bool reserved)
    {
        if (!reserved && Vector256.IsHardwareAccelerated && length > 32 && length <= 64)
            return WriteMediumUtf16RecordPayload256(ref destination, ref source, length);
        ref ushort chars = ref Unsafe.As<char, ushort>(ref source);
        if (length <= 32)
            return WriteMediumUtf16RecordPayload128(ref destination, ref chars, length);
        if (!Vector256.IsHardwareAccelerated && length <= 64)
            return WriteLongUtf16Blocks(ref destination, ref source, length);
        if (TryNarrowLatin1Long(ref chars, ref destination, (nuint)(uint)length))
            return Latin1Header(length);
        return WriteRawUtf16RecordPayload(ref destination, ref source, length);
    }

    /// <summary>Checks the first and last 32 characters before storing either compact block.</summary>
    /// <param name="destination">Room for the full raw UTF-16 payload.</param>
    /// <param name="source">The first character on a 64-bit target with accelerated 128-bit vectors.</param>
    /// <param name="length">The character count, from 33 to 64.</param>
    /// <returns>The compact Latin-1 header or the raw UTF-16 byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteLongUtf16Blocks(ref byte destination, ref char source, int length)
    {
        nuint back = (nuint)(uint)(length - 32);
        ref ushort chars = ref Unsafe.As<char, ushort>(ref source);
        var a = Vector128.LoadUnsafe(ref chars);
        var b = Vector128.LoadUnsafe(ref chars, 8);
        var c = Vector128.LoadUnsafe(ref chars, 16);
        var d = Vector128.LoadUnsafe(ref chars, 24);
        var e = Vector128.LoadUnsafe(ref chars, back);
        var f = Vector128.LoadUnsafe(ref chars, back + 8);
        var g = Vector128.LoadUnsafe(ref chars, back + 16);
        var h = Vector128.LoadUnsafe(ref chars, back + 24);
        var both = ((a | b) | (c | d)) | ((e | f) | (g | h));
        if ((both & Vector128.Create((ushort)0xFF00)) != Vector128<ushort>.Zero)
        {
            ref ushort target = ref Unsafe.As<byte, ushort>(ref destination);
            a.StoreUnsafe(ref target);
            b.StoreUnsafe(ref target, 8);
            c.StoreUnsafe(ref target, 16);
            d.StoreUnsafe(ref target, 24);
            e.StoreUnsafe(ref target, back);
            f.StoreUnsafe(ref target, back + 8);
            g.StoreUnsafe(ref target, back + 16);
            h.StoreUnsafe(ref target, back + 24);
            return length * sizeof(char);
        }
        StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination);
        StringSerializer.NarrowValidatedLatin1(c, d).StoreUnsafe(ref destination, 16);
        StringSerializer.NarrowValidatedLatin1(e, f).StoreUnsafe(ref destination, back);
        StringSerializer.NarrowValidatedLatin1(g, h).StoreUnsafe(ref destination, back + 16);
        return Latin1Header(length);
    }

    /// <summary>Overwrites any compact prefix when classification finds a wide code unit.</summary>
    /// <param name="destination">The reserved raw payload.</param>
    /// <param name="source">The first character.</param>
    /// <param name="length">The number of characters to copy.</param>
    /// <returns>The raw byte length.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteRawUtf16RecordPayload(ref byte destination, ref char source, int length)
    {
        int bytes = length * sizeof(char);
        StringSerializer.SerializeUtf16(ref destination, ref Unsafe.As<char, byte>(ref source), (uint)bytes);
        return bytes;
    }

    /// <summary>Classifies two overlapping blocks once and stores either their low bytes or their original units.</summary>
    /// <param name="destination">The start of a reserved payload with room for the raw UTF-16 form.</param>
    /// <param name="source">The first character on a 64-bit target with accelerated 128-bit vectors.</param>
    /// <param name="length">The character count, from 17 to 32.</param>
    /// <returns>The compact Latin-1 header or the raw UTF-16 byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteMediumUtf16RecordPayload128(ref byte destination, ref ushort source, int length)
    {
        nuint back = (nuint)(uint)(length - 16);
        var a = Vector128.LoadUnsafe(ref source);
        var b = Vector128.LoadUnsafe(ref source, 8);
        var c = Vector128.LoadUnsafe(ref source, back);
        var d = Vector128.LoadUnsafe(ref source, back + 8);
        if (((a | b | c | d) & Vector128.Create((ushort)0xFF00)) == Vector128<ushort>.Zero)
        {
            StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination);
            StringSerializer.NarrowValidatedLatin1(c, d).StoreUnsafe(ref destination, back);
            return Latin1Header(length);
        }

        // Both stores of an overlapping character write the same original bytes.
        nuint tail = back * sizeof(char);
        a.AsByte().StoreUnsafe(ref destination);
        b.AsByte().StoreUnsafe(ref destination, 16);
        c.AsByte().StoreUnsafe(ref destination, tail);
        d.AsByte().StoreUnsafe(ref destination, tail + 16);
        return length * sizeof(char);
    }

    /// <summary>Writes the compact or raw payload of a 33-to-64-character UTF-16 length record.</summary>
    /// <param name="destination">The first payload byte, followed by room for the raw UTF-16 form.</param>
    /// <param name="source">The first character, on a 64-bit target with accelerated 256-bit vectors.</param>
    /// <param name="length">The character count, from 33 to 64.</param>
    /// <param name="outlineRaw">Whether the calling traversal keeps the raw copy outside its compact path.</param>
    /// <returns>The compact Latin-1 header or the raw UTF-16 byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteMediumUtf16RecordPayload256(ref byte destination, ref char source, int length, bool outlineRaw = false)
    {
        ref ushort chars = ref Unsafe.As<char, ushort>(ref source);
        nuint tail = (nuint)(uint)(length - 32);
        var head = Vector256.LoadUnsafe(ref chars);
        var headEnd = Vector256.LoadUnsafe(ref chars, 16);
        var tailStart = Vector256.LoadUnsafe(ref chars, tail);
        var tailEnd = Vector256.LoadUnsafe(ref chars, tail + 16);
        if (((head | headEnd | tailStart | tailEnd) & Vector256.Create((ushort)0xFF00)) == Vector256<ushort>.Zero)
        {
            StringSerializer.NarrowValidatedLatin1(head, headEnd).StoreUnsafe(ref destination);
            StringSerializer.NarrowValidatedLatin1(tailStart, tailEnd).StoreUnsafe(ref destination, tail);
            return Latin1Header(length);
        }

        return outlineRaw
            ? CopyMediumUtf16PayloadOutlined(ref destination, ref source, length)
            : CopyMediumUtf16Payload(ref destination, ref source, length);
    }

    /// <inheritdoc cref="CopyMediumUtf16Payload"/>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CopyMediumUtf16PayloadOutlined(ref byte destination, ref char source, int length)
        => CopyMediumUtf16Payload(ref destination, ref source, length);

    /// <summary>Copies the raw medium payload with two complete bounded 64-byte blocks.</summary>
    /// <param name="destination">The first payload byte, followed by room for the raw UTF-16 form.</param>
    /// <param name="source">The first character on an accelerated 64-bit target.</param>
    /// <param name="length">The character count, from 33 to 64.</param>
    /// <returns>The raw UTF-16 byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CopyMediumUtf16Payload(ref byte destination, ref char source, int length)
    {
        int bytes = length * sizeof(char);
        ref byte first = ref Unsafe.As<char, byte>(ref source);
        nuint rawTail = (nuint)(uint)(bytes - 64);
        LuminPackMarshal.CopyBlockUnaligned(ref destination, ref first, 64);
        LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, rawTail), ref Unsafe.Add(ref first, rawTail), 64);
        return bytes;
    }

    /// <summary>Narrows more than sixteen characters with whole vectors and an overlapping final block.</summary>
    /// <param name="source">The first character.</param>
    /// <param name="destination">Room for <paramref name="length"/> bytes.</param>
    /// <param name="length">The character count, above sixteen.</param>
    /// <returns>Whether every character narrowed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static bool TryNarrowLatin1Long(ref ushort source, ref byte destination, nuint length)
    {
        nuint i = 0;
        if (Vector256.IsHardwareAccelerated && length >= 32)
        {
            var high = Vector256.Create((ushort)0xFF00);
            // A signed last offset also covers the 32..63 code unit tail with no full iteration.
            nint lastBlock = (nint)length - 64;
            while ((nint)i <= lastBlock)
            {
                var a = Vector256.LoadUnsafe(ref source, i);
                var b = Vector256.LoadUnsafe(ref source, i + 16);
                var c = Vector256.LoadUnsafe(ref source, i + 32);
                var d = Vector256.LoadUnsafe(ref source, i + 48);
                if ((((a | b) | (c | d)) & high) != Vector256<ushort>.Zero)
                    return false;
                StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination, i);
                StringSerializer.NarrowValidatedLatin1(c, d).StoreUnsafe(ref destination, i + 32);
                i += 64;
            }
            if (i == length)
                return true;
            nuint last = length - 32;
            if (i < last)
            {
                var a = Vector256.LoadUnsafe(ref source, i);
                var b = Vector256.LoadUnsafe(ref source, i + 16);
                if (((a | b) & high) != Vector256<ushort>.Zero)
                    return false;
                StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination, i);
            }
            {
                var a = Vector256.LoadUnsafe(ref source, last);
                var b = Vector256.LoadUnsafe(ref source, last + 16);
                if (((a | b) & high) != Vector256<ushort>.Zero)
                    return false;
                StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination, last);
            }
            return true;
        }

        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && length >= 128)
        {
            if (source > byte.MaxValue || !TryNarrowLatin1Block64(ref source, ref destination, 0))
                return false;

            // Overlap by at most 15 characters to align the next stores. The offset remains valid
            // after relocation because every load and store still uses a managed reference.
            unsafe
            {
                i = 64 - ((nuint)Unsafe.AsPointer(ref destination) & 15);
            }
            nuint lastBlock = length - 64;
            while (i <= lastBlock)
            {
                if (!TryNarrowLatin1Block64(ref source, ref destination, i))
                    return false;
                i += 64;
            }
            if (i == length)
                return true;
        }

        // Use whole vectors within the original input, including the overlapping final block.
        {
            var high = Vector128.Create((ushort)0xFF00);
            nuint last = length - 16;
            while (i < last)
            {
                var a = Vector128.LoadUnsafe(ref source, i);
                var b = Vector128.LoadUnsafe(ref source, i + 8);
                if (((a | b) & high) != Vector128<ushort>.Zero)
                    return false;
                StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination, i);
                i += 16;
            }
            {
                var a = Vector128.LoadUnsafe(ref source, last);
                var b = Vector128.LoadUnsafe(ref source, last + 8);
                if (((a | b) & high) != Vector128<ushort>.Zero)
                    return false;
                StringSerializer.NarrowValidatedLatin1(a, b).StoreUnsafe(ref destination, last);
            }
            return true;
        }
    }

    /// <summary>Checks the high bytes of 64 complete code units together before narrowing the block.</summary>
    /// <param name="source">The first character in the input.</param>
    /// <param name="destination">The start of the compact payload.</param>
    /// <param name="offset">The start of a complete 64-character block and its 64 writable bytes.</param>
    /// <returns>Whether every code unit in the block fits in a byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryNarrowLatin1Block64(ref ushort source, ref byte destination, nuint offset)
    {
        ref ushort chars = ref Unsafe.Add(ref source, offset);
        ref byte bytes = ref Unsafe.Add(ref destination, offset);
        var a = Vector128.LoadUnsafe(ref chars);
        var b = Vector128.LoadUnsafe(ref chars, 8);
        var c = Vector128.LoadUnsafe(ref chars, 16);
        var d = Vector128.LoadUnsafe(ref chars, 24);
        var e = Vector128.LoadUnsafe(ref chars, 32);
        var f = Vector128.LoadUnsafe(ref chars, 40);
        var g = Vector128.LoadUnsafe(ref chars, 48);
        var h = Vector128.LoadUnsafe(ref chars, 56);
        var combined = ((a | b) | (c | d)) | ((e | f) | (g | h));
        if (AdvSimd.Arm64.MaxAcross(combined).ToScalar() > byte.MaxValue)
            return false;

        var first = StringSerializer.NarrowValidatedLatin1(a, b);
        var second = StringSerializer.NarrowValidatedLatin1(c, d);
        var third = StringSerializer.NarrowValidatedLatin1(e, f);
        var fourth = StringSerializer.NarrowValidatedLatin1(g, h);
        first.StoreUnsafe(ref bytes);
        second.StoreUnsafe(ref bytes, 16);
        third.StoreUnsafe(ref bytes, 32);
        fourth.StoreUnsafe(ref bytes, 48);
        return true;
    }
#endif

#if NET8_0_OR_GREATER
    /// <summary>Owns the shared one-character strings for accelerated Latin-1 reads.</summary>
    private static class Latin1SingleStrings
    {
        /// <summary>The 256 strings indexed by their Latin-1 code units.</summary>
        internal static readonly string[] Values;

        /// <summary>Initializes the table when a one-character record needs a string.</summary>
        static Latin1SingleStrings()
        {
            var values = new string[256];
            for (int i = 0; i < values.Length; i++)
                values[i] = ((char)i).ToString();
            Values = values;
        }
    }
#endif

    /// <summary>Decodes or reuses a validated nonempty Latin-1 payload at an inlined record site.</summary>
    /// <param name="payload">The first payload byte.</param>
    /// <param name="length">The positive character count, equal to the payload width.</param>
    /// <param name="current">The immutable storage available for reuse.</param>
    /// <returns>The existing equal string or a fresh one.</returns>
    /// <remarks>New strings skip the reuse checks. The short comparison stays inline for an occupied slot.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ReadLatin1Payload(ref byte payload, int length, string? current)
    {
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && length >= 4)
        {
            // A different length rules out reuse. Share the allocation and widening code with an empty slot.
            if (current is not null && current.Length == length)
            {
                if (length <= 16)
                {
                    if (MatchesShortLatin1(ref payload, current, length))
                        return current;
                }
                else if (AdvSimd.Arm64.IsSupported && length <= 32)
                {
                    if (Latin1Medium(ref payload, ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(current.AsSpan())), length, compare: true))
                        return current;
                }
                else
                    return ReadLatin1PayloadSlow(ref payload, length, current);
            }

            // Allocate once before selecting a widening width. Keep the input out of SIMD registers across allocation.
            string value = FastString.Allocate(length);
            ref ushort destination = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in value.GetPinnableReference()));
            if (length <= 16)
                WidenShortLatin1(ref payload, ref destination, length);
            else if (length <= 32 || Vector256.IsHardwareAccelerated && length <= 64)
                Latin1Medium(ref payload, ref destination, length, compare: false);
            else
                WidenLatin1Long(ref payload, ref destination, (nuint)(uint)length);
            return value;
        }
        // Resolve single characters without entering the multi-byte decoder.
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && length == 1)
            return current is not null && current.Length == 1 && current[0] == payload ? current : Latin1SingleStrings.Values[payload];
#endif
        return ReadLatin1PayloadSlow(ref payload, length, current);
    }

#if NET8_0_OR_GREATER
    /// <summary>Gets the shared one-character strings once per compact string run.</summary>
    internal static ReadOnlySpan<string> Latin1Characters => Latin1SingleStrings.Values;

    /// <summary>Decodes a validated two- or three-byte compact payload on a vector-capable 64-bit runtime.</summary>
    /// <param name="payload">The two or three Latin-1 bytes.</param>
    /// <param name="length">The exact payload width.</param>
    /// <param name="current">The immutable storage available for reuse.</param>
    /// <returns>The existing equal string or a fresh one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ReadTinyLatin1(ref byte payload, int length, string? current)
    {
        // Insert a zero byte before the high byte of the pair. Write exactly two code
        // units and handle a possible third separately without touching the terminator.
        uint pair = LuminPackReader.Read<ushort>(ref payload);
        uint wide = (pair & 0xFF) | ((pair & 0xFF00) << 8);
        if (current is not null && current.Length == length &&
            LuminPackReader.Read<uint>(ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(current.AsSpan()))) == wide &&
            (length == 2 || current[2] == Unsafe.Add(ref payload, 2)))
            return current;
        string small = FastString.Allocate(length);
        ref char target = ref Unsafe.AsRef(in small.GetPinnableReference());
        LuminPackWriter.Write(ref Unsafe.As<char, byte>(ref target), wide);
        if (length == 3)
            Unsafe.Add(ref target, 2) = (char)Unsafe.Add(ref payload, 2);
        return small;
    }
#endif

    /// <summary>Decodes or reuses a validated nonempty Latin-1 payload outside inlined record sites.</summary>
    /// <param name="payload">The first payload byte.</param>
    /// <param name="length">The positive character count.</param>
    /// <param name="current">The immutable storage available for reuse.</param>
    /// <returns>The existing equal string or a fresh one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static string ReadLatin1PayloadSlow(ref byte payload, int length, string? current)
    {
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && (uint)(length - 2) <= 1)
            return ReadTinyLatin1(ref payload, length, current);

        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && (uint)(length - 17) <= 47 && (length <= 32 || Vector256.IsHardwareAccelerated))
        {
            if (current is not null && current.Length == length &&
                Latin1Medium(ref payload, ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(current.AsSpan())), length, compare: true))
                return current;
            string result = FastString.Allocate(length);
            Latin1Medium(ref payload, ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in result.GetPinnableReference())), length, compare: false);
            return result;
        }
#endif
        return ReadLatin1PayloadCore(ref payload, length, current);
    }

#if NET8_0_OR_GREATER
    /// <summary>Decodes a validated four-to-sixteen-byte payload, retaining an equal string.</summary>
    /// <param name="payload">The first readable Latin-1 byte.</param>
    /// <param name="length">The validated character count.</param>
    /// <param name="current">The optional existing string.</param>
    /// <returns>The existing equal string or a new string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ReadShortLatin1Payload(ref byte payload, int length, string? current)
    {
        if (current is not null && current.Length == length)
        {
            // The widened blocks live only inside this comparison: keeping vectors across the allocation call below
            // spills them on System V targets, which preserve no XMM registers across calls.
            if (MatchesShortLatin1(ref payload, current, length))
                return current;
        }

        // Allocate before loading the payload so no widened value is live across the call.
        string result = FastString.Allocate(length);
        WidenShortLatin1(ref payload, ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in result.GetPinnableReference())), length);
        return result;
    }

    /// <summary>Widens a complete eight-byte input directly from the low SIMD lane on ARM64.</summary>
    /// <param name="source">The first of eight checked bytes.</param>
    /// <returns>Eight zero-extended UTF-16 characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> WidenEightLatin1(ref byte source) =>
        AdvSimd.Arm64.IsSupported ? AdvSimd.ZeroExtendWideningLower(Vector64.LoadUnsafe(ref source)) :
            Vector128.WidenLower(Vector128.CreateScalarUnsafe(LuminPackReader.Read<ulong>(ref source)).AsByte());

    /// <summary>Checks both ends of an equal-length short Latin-1 record with one reduction.</summary>
    /// <param name="source">The first byte in the complete checked payload.</param>
    /// <param name="text">The equal-length candidate string.</param>
    /// <param name="length">The checked length, from four through sixteen.</param>
    /// <returns>Whether every widened byte equals its corresponding code unit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool MatchesShortLatin1(ref byte source, string text, int length)
    {
        int back = length - (length >= 8 ? 8 : 4);
        ref ushort chars = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(text.AsSpan()));
        // Even when the windows overlap, both loads end within the validated payload.
        if (length >= 8)
        {
            var first = WidenEightLatin1(ref source);
            var last = WidenEightLatin1(ref Unsafe.Add(ref source, (nint)(uint)back));
            var difference = (last ^ Vector128.LoadUnsafe(ref chars, (nuint)(uint)back)) | (first ^ Vector128.LoadUnsafe(ref chars));
            return Vector128.EqualsAll(difference, Vector128<ushort>.Zero);
        }

        ulong head = WidenFourLatin1(LuminPackReader.Read<uint>(ref source)).AsUInt64().ToScalar();
        ulong tail = WidenFourLatin1(LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, (nint)(uint)back))).AsUInt64().ToScalar();
        return ((tail ^ LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref chars, (nint)(uint)back)))) |
            (head ^ LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref chars)))) == 0;
    }

    /// <summary>Widens four bounded bytes without consuming more of the payload.</summary>
    /// <param name="bytes">The four input bytes.</param>
    /// <returns>The widened characters in the low half; the upper half is unspecified.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> WidenFourLatin1(uint bytes) =>
        Sse2.IsSupported || (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
            ? Vector128.WidenLower(Vector128.CreateScalarUnsafe(bytes).AsByte())
            : Vector128.CreateScalarUnsafe(WidenLatin1(bytes)).AsUInt16();

    /// <summary>Compares a verified seventeen-to-thirty-two byte Latin-1 payload against the equal-length candidate.</summary>
    /// <param name="payload">The start of the checked payload.</param>
    /// <param name="current">The candidate with the same character count.</param>
    /// <returns>Whether every code unit agrees.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool MatchesMediumLatin1(ref byte payload, string current) =>
        Latin1Medium(ref payload, ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(current.AsSpan())), current.Length, compare: true);

    /// <summary>Widens or compares 17 to 64 Latin-1 bytes with a leading and an overlapping trailing block.</summary>
    /// <param name="source">The first of <paramref name="length"/> readable payload bytes.</param>
    /// <param name="chars">The first character of the candidate or of the unpublished destination string.</param>
    /// <param name="length">The character count, from 17 to 32, or up to 64 when 256-bit vectors are accelerated.</param>
    /// <param name="compare">Whether to compare with <paramref name="chars"/> instead of storing into it.</param>
    /// <returns>Whether every character equals its widened byte; always <see langword="true"/> when storing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Latin1Medium(ref byte source, ref ushort chars, int length, bool compare)
    {
        if (length <= 32)
        {
            nuint back = (nuint)(uint)(length - 16);
            if (Avx2.IsSupported)
            {
                // The leading and trailing 16-byte loads both remain within the validated payload.
                var first = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref source)).AsUInt16();
                if (compare && !Vector256.EqualsAll(first, Vector256.LoadUnsafe(ref chars)))
                    return false;
                var last = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref source, back)).AsUInt16();
                if (compare)
                    return Vector256.EqualsAll(last, Vector256.LoadUnsafe(ref chars, back));

                first.StoreUnsafe(ref chars);
                last.StoreUnsafe(ref chars, back);
                return true;
            }

            var (a, b) = Vector128.Widen(Vector128.LoadUnsafe(ref source));
            if (AdvSimd.Arm64.IsSupported && length <= 24)
            {
                nuint end = (uint)(length - 8);
                var last = WidenEightLatin1(ref Unsafe.Add(ref source, end));
                if (compare)
                    return ((a ^ Vector128.LoadUnsafe(ref chars)) | (b ^ Vector128.LoadUnsafe(ref chars, 8)) |
                        (last ^ Vector128.LoadUnsafe(ref chars, end))) == Vector128<ushort>.Zero;
                a.StoreUnsafe(ref chars);
                b.StoreUnsafe(ref chars, 8);
                last.StoreUnsafe(ref chars, end);
                return true;
            }
            var (c, d) = Vector128.Widen(Vector128.LoadUnsafe(ref source, back));
            if (compare)
                return ((a ^ Vector128.LoadUnsafe(ref chars)) | (b ^ Vector128.LoadUnsafe(ref chars, 8)) |
                    (c ^ Vector128.LoadUnsafe(ref chars, back)) | (d ^ Vector128.LoadUnsafe(ref chars, back + 8))) == Vector128<ushort>.Zero;
            a.StoreUnsafe(ref chars);
            b.StoreUnsafe(ref chars, 8);
            c.StoreUnsafe(ref chars, back);
            d.StoreUnsafe(ref chars, back + 8);
            return true;
        }

        nuint tail = (nuint)(uint)(length - 32);
        if (!compare)
        {
            WidenLatin1Block(ref source, ref chars, 0);
            WidenLatin1Block(ref source, ref chars, tail);
            return true;
        }

        var (e, f) = Vector256.Widen(Vector256.LoadUnsafe(ref source));
        var (g, h) = Vector256.Widen(Vector256.LoadUnsafe(ref source, tail));
        return ((e ^ Vector256.LoadUnsafe(ref chars)) | (f ^ Vector256.LoadUnsafe(ref chars, 16)) |
            (g ^ Vector256.LoadUnsafe(ref chars, tail)) | (h ^ Vector256.LoadUnsafe(ref chars, tail + 16))) == Vector256<ushort>.Zero;
    }
#endif

    /// <summary>Decodes or reuses a validated nonempty Latin-1 payload.</summary>
    /// <param name="payload">The first payload byte.</param>
    /// <param name="length">The positive character count.</param>
    /// <param name="current">The immutable storage available for reuse.</param>
    /// <returns>The existing equal string or a fresh one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ReadLatin1PayloadCore(ref byte payload, int length, string? current) =>
        current is not null && current.Length == length && MatchesLatin1(ref payload, current) ? current : CreateLatin1String(ref payload, length);

    /// <summary>Allocates a string from a validated Latin-1 payload.</summary>
    /// <param name="payload">The first payload byte.</param>
    /// <param name="length">The positive character count, equal to the payload width.</param>
    /// <returns>A fresh string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string CreateLatin1String(ref byte payload, int length)
    {
#if NET8_0_OR_GREATER
        string result = FastString.Allocate(length);
        WidenLatin1(ref payload, ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in result.GetPinnableReference())), length);
        return result;
#else
        string result = new string('\0', length);
        ref char destination = ref MemoryMarshal.GetReference(result.AsSpan());
#if NETSTANDARD2_1
        if (LuminPackBurst.TryWidenLatin1(ref payload, ref destination, length))
            return result;
#endif
        WidenLatin1(ref payload, ref Unsafe.As<char, ushort>(ref destination), length);
        return result;
#endif
    }

    /// <summary>Widens a Latin-1 payload into an unpublished string.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="destination">The first character of the string.</param>
    /// <param name="length">The positive character count.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenLatin1(ref byte source, ref ushort destination, int length)
    {
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && length >= 8)
        {
            if (length <= 16)
                WidenShortLatin1(ref source, ref destination, length);
            else
                WidenLatin1Long(ref source, ref destination, (nuint)(uint)length);
            return;
        }

        if (Unsafe.SizeOf<IntPtr>() == 8 && (uint)(length - 4) < 4)
        {
            WidenShortLatin1(ref source, ref destination, length);
            return;
        }
#endif

        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && length >= 4
#if NET8_0_OR_GREATER
            && !Vector128.IsHardwareAccelerated
#endif
            )
        {
            do
            {
                ulong word = WidenLatin1(LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, (nint)(uint)i)));
                LuminPackWriter.Write(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref destination, (nint)(uint)i)), word);
                i += 4;
            } while (i <= length - 4);
        }

        for (; i < length; i++)
            Unsafe.Add(ref destination, (nint)(uint)i) = Unsafe.Add(ref source, (nint)(uint)i);
    }

    /// <summary>Widens four Latin-1 bytes to four characters.</summary>
    /// <param name="bytes">Four bytes in order.</param>
    /// <returns>The four characters in order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong WidenLatin1(uint bytes)
    {
        ulong value = bytes;
        value = (value | (value << 16)) & 0x0000FFFF0000FFFFUL;
        return (value | (value << 8)) & 0x00FF00FF00FF00FFUL;
    }

#if NET8_0_OR_GREATER
    /// <summary>Widens the first and last four or eight bytes of a validated short Latin-1 payload.</summary>
    /// <param name="source">The first byte of the validated four- to sixteen-byte payload.</param>
    /// <param name="destination">The first character of the unpublished string.</param>
    /// <param name="length">The number of bytes to widen.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenShortLatin1(ref byte source, ref ushort destination, int length)
    {
        if (length >= 8)
        {
            // 8 to 16 bytes: the first eight and the last eight.
            WidenEightLatin1(ref source).StoreUnsafe(ref destination);
            WidenEightLatin1(ref Unsafe.Add(ref source, (nint)(uint)(length - 8))).StoreUnsafe(ref destination, (nuint)(uint)(length - 8));
        }
        else
        {
            // 4 to 7 bytes: the first four and the last four.
            ulong head = WidenFourLatin1(LuminPackReader.Read<uint>(ref source)).AsUInt64().ToScalar();
            ulong tail = WidenFourLatin1(LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, (nint)(uint)(length - 4)))).AsUInt64().ToScalar();
            LuminPackWriter.Write(ref Unsafe.As<ushort, byte>(ref destination), head);
            LuminPackWriter.Write(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref destination, (nint)(uint)(length - 4))), tail);
        }
    }

    /// <summary>Widens more than sixteen Latin-1 bytes.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="destination">The first character of the string.</param>
    /// <param name="length">The character count, above sixteen.</param>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static void WidenLatin1Long(ref byte source, ref ushort destination, nuint length)
    {
        nuint i = 0;
        if (Vector256.IsHardwareAccelerated && length >= 32)
        {
            nuint last = length - 32;
            for (; i < last; i += 32)
                WidenLatin1Block(ref source, ref destination, i);
            WidenLatin1Block(ref source, ref destination, last);
            return;
        }

        if (AdvSimd.Arm64.IsSupported)
        {
            // Align the middle stores after one complete leading block. This is only a hint.
            // Every later access uses a managed reference and also works after relocation.
            if (length >= 128)
            {
                WidenLatin1Block128(ref source, ref destination, 0);
                unsafe
                {
                    // Skip 1 to 16 initialized code units to reach the next 32-byte boundary.
                    i = 16 - (((nuint)Unsafe.AsPointer(ref destination) >> 1) & 15);
                }
            }
            for (; i + 64 <= length; i += 64)
            {
                ref byte bytes = ref Unsafe.Add(ref source, i);
                ref ushort chars = ref Unsafe.Add(ref destination, i);
                WidenLatin1Block128(ref bytes, ref chars, 0);
                WidenLatin1Block128(ref bytes, ref chars, 16);
                WidenLatin1Block128(ref bytes, ref chars, 32);
                WidenLatin1Block128(ref bytes, ref chars, 48);
            }
            if (i == length)
                return;
        }

        nuint tail = length - 16;
        for (; i < tail; i += 16)
            WidenLatin1Block128(ref source, ref destination, i);
        WidenLatin1Block128(ref source, ref destination, tail);
    }

    /// <summary>Widens one complete 16-byte block in a validated Latin-1 input.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="destination">The first character in the unpublished string.</param>
    /// <param name="offset">The first byte and character of the block.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenLatin1Block128(ref byte source, ref ushort destination, nuint offset)
    {
        var (lower, upper) = Vector128.Widen(Vector128.LoadUnsafe(ref source, offset));
        lower.StoreUnsafe(ref destination, offset);
        upper.StoreUnsafe(ref destination, offset + 8);
    }

    /// <summary>Widens one complete 32-byte block in the validated Latin-1 input.</summary>
    /// <param name="source">The first readable byte of the payload.</param>
    /// <param name="destination">The first writable character in the new string.</param>
    /// <param name="offset">The start of a full block in code units.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenLatin1Block(ref byte source, ref ushort destination, nuint offset)
    {
        if (Avx2.IsSupported)
        {
            var first = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref source, offset)).AsUInt16();
            var last = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref source, offset + 16)).AsUInt16();
            first.StoreUnsafe(ref destination, offset);
            last.StoreUnsafe(ref destination, offset + 16);
            return;
        }
        var (lower, upper) = Vector256.Widen(Vector256.LoadUnsafe(ref source, offset));
        lower.StoreUnsafe(ref destination, offset);
        upper.StoreUnsafe(ref destination, offset + 16);
    }
#endif

    /// <summary>Compares a validated Latin-1 payload with a same-length candidate.</summary>
    /// <param name="source">The first of <c>text.Length</c> readable payload bytes.</param>
    /// <param name="text">The nonempty candidate string.</param>
    /// <returns>Whether every character equals its widened byte.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool MatchesLatin1(ref byte source, string text)
    {
#if NETSTANDARD2_1
        if (LuminPackBurst.TryLatin1Equal(ref source, text.AsSpan(), out bool equal))
            return equal;
#endif
        int length = text.Length;
        ref ushort chars = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(text.AsSpan()));
#if NET8_0_OR_GREATER
        if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 && length >= 8)
        {
            if (length > 16)
                return MatchesLatin1Long(ref source, ref chars, (nuint)(uint)length);
            return MatchesShortLatin1(ref source, text, length);
        }

        if (Unsafe.SizeOf<IntPtr>() == 8 && (uint)(length - 4) < 4)
        {
            // 4 to 7 characters: the first four and the last four.
            ref byte code = ref Unsafe.As<ushort, byte>(ref chars);
            return ((WidenLatin1(LuminPackReader.Read<uint>(ref source)) ^ LuminPackReader.Read<ulong>(ref code)) |
                (WidenLatin1(LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, (nint)(uint)(length - 4)))) ^
                LuminPackReader.Read<ulong>(ref Unsafe.Add(ref code, (nint)(uint)((length - 4) * sizeof(char)))))) == 0;
        }
#endif
        int i = 0;
        if (Unsafe.SizeOf<IntPtr>() == 8 && length >= 4
#if NET8_0_OR_GREATER
            && !Vector128.IsHardwareAccelerated
#endif
            )
        {
            do
            {
                ulong word = WidenLatin1(LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, (nint)(uint)i)));
                if (word != LuminPackReader.Read<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref chars, (nint)(uint)i))))
                    return false;
                i += 4;
            } while (i <= length - 4);
        }

        for (; i < length; i++)
        {
            if (Unsafe.Add(ref chars, (nint)(uint)i) != Unsafe.Add(ref source, (nint)(uint)i))
                return false;
        }

        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Compares a checked payload in 32-character blocks with an overlapping final block.</summary>
    /// <param name="source">The validated compact or raw bytes on little-endian ARM64.</param>
    /// <param name="value">An equal-length candidate longer than 32 characters.</param>
    /// <param name="compact">Whether each input character occupies one byte.</param>
    /// <returns>Whether all UTF-16 code units match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool MatchesLongRunPayload(ref byte source, string value, bool compact)
    {
        ref ushort chars = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value.AsSpan()));
        nuint tail = (uint)value.Length - 32;
        nuint at = 0;
        for (; at < tail; at += 32)
        {
            var diff = RunBlockDifference(ref source, ref chars, at, compact) |
                RunBlockDifference(ref source, ref chars, at + 16, compact);
            if (diff != Vector128<byte>.Zero)
                return false;
        }
        return (RunBlockDifference(ref source, ref chars, tail, compact) |
                RunBlockDifference(ref source, ref chars, tail + 16, compact)) == Vector128<byte>.Zero;
    }

    /// <summary>Combines all differences in sixteen consecutive characters.</summary>
    /// <param name="source">The first byte of the checked text.</param>
    /// <param name="chars">The candidate characters.</param>
    /// <param name="at">The start of a complete block in both ranges, in characters.</param>
    /// <param name="compact">Whether the input is Latin-1.</param>
    /// <returns>Zero in all lanes for an exact match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> RunBlockDifference(ref byte source, ref ushort chars, nuint at, bool compact)
    {
        if (compact)
            return Latin1Difference(ref source, ref chars, at);
        ref byte old = ref Unsafe.As<ushort, byte>(ref chars);
        nuint offset = at * 2;
        return (Vector128.LoadUnsafe(ref old, offset) ^ Vector128.LoadUnsafe(ref source, offset)) |
            (Vector128.LoadUnsafe(ref old, offset + 16) ^ Vector128.LoadUnsafe(ref source, offset + 16));
    }

    /// <summary>Decodes a checked payload in 32-character blocks with an overlapping final block.</summary>
    /// <param name="source">The validated compact or raw bytes on little-endian ARM64.</param>
    /// <param name="length">The number of characters, greater than 32.</param>
    /// <param name="compact">Whether each input character occupies one byte.</param>
    /// <returns>The complete, newly allocated string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string CreateLongRunString(ref byte source, int length, bool compact)
    {
        string value = FastString.Allocate(length);
        ref ushort dest = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in value.GetPinnableReference()));
        nuint at = 0;
        nuint tail = (uint)length - 32;
        do
        {
            StoreRunBlock(ref source, ref dest, at, compact);
            StoreRunBlock(ref source, ref dest, at + 16, compact);
            at += 32;
        }
        while (at < tail);
        StoreRunBlock(ref source, ref dest, tail, compact);
        StoreRunBlock(ref source, ref dest, tail + 16, compact);
        return value;
    }

    /// <summary>Writes sixteen consecutive characters without crossing the checked ranges.</summary>
    /// <param name="source">The first byte of the payload.</param>
    /// <param name="dest">The first character in the new string.</param>
    /// <param name="at">The start of a complete block, in characters.</param>
    /// <param name="compact">Whether the input is Latin-1.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreRunBlock(ref byte source, ref ushort dest, nuint at, bool compact)
    {
        if (compact)
        {
            WidenLatin1Block128(ref source, ref dest, at);
            return;
        }
        ref byte output = ref Unsafe.As<ushort, byte>(ref dest);
        nuint offset = at * 2;
        Vector128.LoadUnsafe(ref source, offset).StoreUnsafe(ref output, offset);
        Vector128.LoadUnsafe(ref source, offset + 16).StoreUnsafe(ref output, offset + 16);
    }

    /// <summary>Compares sixteen low bytes while rejecting every nonzero high byte on little-endian ARM64.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="chars">The first candidate character.</param>
    /// <param name="offset">A complete sixteen-character window within both ranges.</param>
    /// <returns>Zero in every lane for identical characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Latin1Difference(ref byte source, ref ushort chars, nuint offset)
    {
        var first = Vector128.LoadUnsafe(ref chars, offset).AsByte();
        var second = Vector128.LoadUnsafe(ref chars, offset + 8).AsByte();
        return (AdvSimd.Arm64.UnzipEven(first, second) ^ Vector128.LoadUnsafe(ref source, offset)) |
            AdvSimd.Arm64.UnzipOdd(first, second);
    }

    /// <summary>Compares more than sixteen Latin-1 bytes with their candidate characters.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="chars">The first candidate character.</param>
    /// <param name="length">The character count, above sixteen.</param>
    /// <returns>Whether every character equals its widened byte.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private static bool MatchesLatin1Long(ref byte source, ref ushort chars, nuint length)
    {
        nuint i = 0;
        if (Vector256.IsHardwareAccelerated && length >= 32)
        {
            nuint last256 = length - 32;
            for (; i < last256; i += 32)
            {
                var (lower, upper) = Vector256.Widen(Vector256.LoadUnsafe(ref source, i));
                if (((lower ^ Vector256.LoadUnsafe(ref chars, i)) | (upper ^ Vector256.LoadUnsafe(ref chars, i + 16))) != Vector256<ushort>.Zero)
                    return false;
            }
            var (tailLower256, tailUpper256) = Vector256.Widen(Vector256.LoadUnsafe(ref source, last256));
            return ((tailLower256 ^ Vector256.LoadUnsafe(ref chars, last256)) |
                (tailUpper256 ^ Vector256.LoadUnsafe(ref chars, last256 + 16))) == Vector256<ushort>.Zero;
        }

        if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && length >= 32)
        {
            // Cover two complete 32-character blocks from opposite ends. The last pair can overlap.
            // Continuing requires a gap, so the upper bound always remains valid for a 16-byte tail.
            do
            {
                length -= 32;
                ref byte head = ref Unsafe.Add(ref source, i);
                ref ushort first = ref Unsafe.Add(ref chars, i);
                ref byte tail = ref Unsafe.Add(ref source, length);
                ref ushort last = ref Unsafe.Add(ref chars, length);
                var a = Latin1Difference(ref head, ref first, 0) | Latin1Difference(ref head, ref first, 16);
                var b = Latin1Difference(ref tail, ref last, 0) | Latin1Difference(ref tail, ref last, 16);
                if ((a | b) != Vector128<byte>.Zero)
                    return false;
                i += 32;
                if (i >= length)
                    return true;
            } while (i + 32 <= length);
        }

        nuint last128 = length - 16;
        for (; i < last128; i += 16)
        {
            var (lower, upper) = Vector128.Widen(Vector128.LoadUnsafe(ref source, i));
            if (((lower ^ Vector128.LoadUnsafe(ref chars, i)) | (upper ^ Vector128.LoadUnsafe(ref chars, i + 8))) != Vector128<ushort>.Zero)
                return false;
        }
        var (tailLower, tailUpper) = Vector128.Widen(Vector128.LoadUnsafe(ref source, last128));
        return ((tailLower ^ Vector128.LoadUnsafe(ref chars, last128)) |
            (tailUpper ^ Vector128.LoadUnsafe(ref chars, last128 + 8))) == Vector128<ushort>.Zero;
    }
#endif
}
