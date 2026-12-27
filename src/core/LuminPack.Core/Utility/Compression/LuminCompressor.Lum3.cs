using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace LuminPack.Utility;

public static partial class LuminCompressor
{
    private static partial class Lum3
    {

        internal const int Header = 9;
        private const uint Signature = 0x334D554C;
        private enum Mode : byte { Raw, Split, Period, Progression, Columns, Records, Entropy, CountedProgression, CountedColumns, Template, Narrow = 11 }
        private readonly struct TinyProfile { }
        private readonly struct SmallProfile { }
        private readonly struct SpeedProfile { }
        private readonly struct BalancedProfile { }
        private readonly struct NarrowProfile { }
        private readonly struct CompactProfile { }
        private readonly struct TurboProfile { }

        /// <summary>Recognizes a LUM3 signature without reading the rest of the header.</summary>
        /// <param name="frame">The complete compressed frame.</param>
        /// <returns>True for the four-byte LUM3 signature.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsFrame(ReadOnlySpan<byte> frame) =>
            frame.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(frame) == Signature;

        /// <summary>Validates framing before output allocation. The caller already checked the signature.</summary>
        /// <param name="frame">The complete compressed frame.</param>
        /// <param name="mode">The validated representation of the frame body.</param>
        /// <returns>The declared number of output bytes.</returns>
        private static int ReadHeader(ReadOnlySpan<byte> frame, out Mode mode)
        {
            if (frame.Length < Header)
                ThrowInvalidData();
            int n = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(4));
            int size = frame.Length - Header;
            mode = (Mode)At(ref MemoryMarshal.GetReference(frame), 8);
            if ((uint)n > int.MaxValue - Header || (mode == Mode.Raw ? n != size :
                size >= n || size == 0 || n < (mode == Mode.Split ? 32 : 64) || (byte)mode == 10 || mode > Mode.Narrow))
                ThrowInvalidData();
            return n;
        }

        /// <summary>Validates the header and preflights high-ratio bodies before allocation.</summary>
        /// <param name="frame">The complete compressed frame.</param>
        /// <param name="automatic">True when the library would allocate or grow the destination.</param>
        /// <returns>The validated output length.</returns>
        internal static int Inspect(ReadOnlySpan<byte> frame, bool automatic)
        {
            int n = ReadHeader(frame, out Mode mode);
            if (n > (long)(frame.Length - Header) * 255)
            {
                if (automatic && n > 64 * 1024 * 1024)
                    ThrowInvalidData();
                DecodeBody(frame.Slice(Header), default, mode, n, true);
            }
            return n;
        }

        /// <summary>Encodes the representation selected by the profile.</summary>
        /// <param name="source">The input to process.</param>
        /// <param name="destination">The storage receiving the result.</param>
        /// <param name="profile">The selected compression writer.</param>
        /// <returns>The number of bytes written.</returns>
        internal static int Compress(ReadOnlySpan<byte> source, Span<byte> destination, LuminCompression profile)
        {
            int n = source.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(destination, Signature);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(4), n);
            Span<byte> body = destination.Slice(Header, n);
            ref byte modeByte = ref At(ref MemoryMarshal.GetReference(destination), 8);
            if (n >= 64)
            {
                int size = TryStructured(source, body, out Mode selected);
                if (size > 0)
                {
                    modeByte = (byte)selected;
                    return Header + size;
                }
            }
            if (n >= 32)
            {
                bool compact = profile == LuminCompression.Compact;
                bool blocks = profile != LuminCompression.Fast;
                bool narrow = blocks && n >= 4096;
                int size;
                Mode mode;
                if (blocks && n >= (compact ? 16384 : 65536))
                {
                    mode = Mode.Entropy;
                    size = compact ? EncodeBlocks<CompactProfile>(source, body) :
                        profile == LuminCompression.Turbo ? EncodeBlocks<TurboProfile>(source, body) :
                        EncodeBlocks<BalancedProfile>(source, body);
                }
                else
                {
                    mode = narrow ? Mode.Narrow : Mode.Split;
                    size = narrow ? Encode<NarrowProfile>(source, body) :
                        n < 1024 ? Encode<TinyProfile>(source, body) :
                        n < 4096 ? Encode<SmallProfile>(source, body) : Encode<SpeedProfile>(source, body);
                }
                if (size > 0)
                {
                    modeByte = (byte)mode;
                    return Header + size;
                }
            }
            modeByte = (byte)Mode.Raw;
            source.CopyTo(body);
            return n + Header;
        }

        /// <summary>Restores one complete LUM3 frame into caller-owned storage.</summary>
        /// <param name="source">The input to process.</param>
        /// <param name="destination">The storage receiving the result.</param>
        /// <returns>The number of bytes restored.</returns>
        internal static int Decompress(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            int n = ReadHeader(source, out Mode mode);
            if (destination.Length < n)
                ThrowInsufficientBuffer();
            if (source.Overlaps(destination))
                LuminPackExceptionHelper.ThrowArgumentException("Decompression requires disjoint buffers.", nameof(destination));
            DecodeBody(source.Slice(Header), destination.Slice(0, n), mode, n, false);
            return n;
        }

        /// <summary>Dispatches a validated mode with a bounded input and output.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="mode">The representation selected by the frame header.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="inspect">True to validate the structure without expanding matches into output.</param>
        private static void DecodeBody(ReadOnlySpan<byte> input, Span<byte> output, Mode mode, int n, bool inspect)
        {
            if (mode == Mode.Raw)
            {
                input.CopyTo(output);
                return;
            }
            if (mode == Mode.Entropy)
            {
                DecodeBlocks(input, output, n, inspect);
                return;
            }
            if (mode == Mode.Split || mode == Mode.Narrow)
            {
                if (mode == Mode.Narrow && (n < 4096 || n >= 65536))
                    ThrowInvalidData();
                if (mode == Mode.Narrow)
                    Decode<NarrowProfile>(input, output, n, inspect);
                else
                    Decode<SpeedProfile>(input, output, n, inspect);
                return;
            }
            RestoreStructured(input, output, mode, n, inspect);
        }

        /// <summary>Indexes a validated range with a nonnegative element offset.</summary>
        /// <typeparam name="T">The element stored in the range.</typeparam>
        /// <param name="b">The first element of the range.</param>
        /// <param name="offset">The nonnegative element index.</param>
        /// <returns>A reference to the selected element.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ref T At<T>(ref T b, int offset) => ref Unsafe.Add(ref b, (nint)(uint)offset);

        /// <summary>Reads a little-endian word from a validated four-byte range.</summary>
        /// <param name="b">The base byte reference.</param>
        /// <param name="i">The relative byte offset.</param>
        /// <returns>The decoded unsigned word.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint U32(ref byte b, int i)
        {
            uint v = ReadU32(ref At(ref b, i));
            return BitConverter.IsLittleEndian ? v : BinaryPrimitives.ReverseEndianness(v);
        }

        /// <summary>Reads a little-endian word with a portable 32-bit fallback.</summary>
        /// <param name="b">The base byte reference.</param>
        /// <param name="i">The relative byte offset.</param>
        /// <returns>The decoded unsigned word.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong U64(ref byte b, int i)
        {
            ulong v = ReadU64(ref At(ref b, i));
            return BitConverter.IsLittleEndian ? v : BinaryPrimitives.ReverseEndianness(v);
        }

        /// <summary>Writes a little-endian word to a validated four-byte range.</summary>
        /// <param name="b">The base byte reference.</param>
        /// <param name="i">The relative byte offset.</param>
        /// <param name="value">The value to encode or inspect.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void W32(ref byte b, int i, uint value) =>
            Unsafe.WriteUnaligned(ref At(ref b, i), BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));

        /// <summary>Copies sixteen accessible bytes with a portable fallback.</summary>
        /// <param name="target">The destination range.</param>
        /// <param name="source">The input to process.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Move16(ref byte target, ref byte source)
        {
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated)
            {
                Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<Vector128<byte>>(ref source));
                return;
            }
#endif
            LuminPackMarshal.CopyBlockUnaligned(ref target, ref source, 16);
        }

        /// <summary>Copies a full literal vector within the validated fast loop.</summary>
        /// <param name="target">The destination range.</param>
        /// <param name="source">The input to process.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Literal32(ref byte target, ref byte source)
        {
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && Vector256.IsHardwareAccelerated)
            {
                Unsafe.WriteUnaligned(ref target, Unsafe.ReadUnaligned<Vector256<byte>>(ref source));
                return;
            }
#endif
            Move16(ref target, ref source);
            Move16(ref At(ref target, 16), ref At(ref source, 16));
        }
    }
}
