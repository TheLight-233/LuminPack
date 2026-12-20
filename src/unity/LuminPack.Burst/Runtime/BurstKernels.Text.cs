#if LUMINPACK_BURST
using System;
using System.Buffers;
using System.Runtime.InteropServices;
using AOT;
using Unity.Burst;
namespace LuminPack.Burst
{
    public static unsafe partial class BurstKernels
    {
        /// <summary>Compares complete ordinary byte ranges using the platform comparison primitive; never used for authentication tags.</summary><param name="left">First range.</param><param name="right">Second range.</param><param name="count">Byte count.</param><returns>One for equality.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.EqualFunction))]
        public static int Equal(byte* left, byte* right, uint count) => KernelMemory.SequenceEqual<byte>(new ReadOnlySpan<byte>(left, (int)count), new ReadOnlySpan<byte>(right, (int)count)) ? 1 : 0;
        /// <summary>Adapts Core's UTF-8 encoder without changing replacement, streaming or bounded-tail semantics.</summary><param name="source">Input.</param><param name="length">Character count.</param><param name="destination">Output.</param><param name="capacity">Byte capacity.</param><param name="consumed">Consumed characters.</param><param name="written">Produced bytes.</param><param name="flags">Replacement bit zero and final-block bit one.</param><returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EncodeFunction))]
        public static int Utf8Encode(ushort* source, int length, byte* destination, int capacity, int* consumed, int* written, uint flags)
        {
            int prefix = 0;
            int width = 2;
            if (length >= 8 && capacity >= 16 && source[0] >= 128 && BitConverter.IsLittleEndian &&
                Vector128.IsHardwareAccelerated && Disjoint(source, length, destination, capacity))
            {
                // Bound the input to the number of complete units the output can hold.
                var units = new ReadOnlySpan<char>(source, Math.Min(length, capacity / 2));
                if (source[0] < 0x800)
                    prefix = CoreSimd.EncodePairs(units, ref *destination);
                else if (source[0] >= 0xd800 && source[0] < 0xdc00)
                    prefix = CoreSimd.EncodeSupplementary(units, ref *destination);
                else if (Simd128.CanShuffle && capacity >= 24)
                {
                    width = 3;
                    prefix = CoreSimd.EncodeTriples(units.Slice(0, Math.Min(length, capacity / 3)), ref *destination);
                }
            }
            int bytes = width * prefix;
            if (AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian && length - prefix >= 16 &&
                length <= capacity / 3 && Disjoint(source, length, destination, capacity))
            {
                var text = new ReadOnlySpan<char>(source, length);
                if (source[prefix] < 0x800)
                {
                    prefix += CoreSimd.EncodeShortWidthsArm64(text.Slice(prefix), ref destination[bytes], out int narrow);
                    bytes += narrow;
                }
                if (length - prefix >= 8)
                    CoreSimd.EncodeMixedArm64(text, ref *destination, ref prefix, ref bytes);
            }
            var status = CoreTextAlgorithms.SerializeAsUtf8(new ReadOnlySpan<char>(source + prefix, length - prefix),
                new Span<byte>(destination + bytes, capacity - bytes), out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = prefix + read;
            *written = bytes + produced;
            return (int)status;
        }
        /// <summary>Adapts Core's UTF-8 decoder and its complete ASCII widening fast path.</summary><param name="source">Input.</param><param name="length">Byte count.</param><param name="destination">Output.</param><param name="capacity">Character capacity.</param><param name="consumed">Consumed bytes.</param><param name="written">Produced characters.</param><param name="flags">Replacement bit zero, final-block bit one and unpublished exact output bit two.</param><returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8DecodeFunction))]
        public static int Utf8Decode(byte* source, int length, ushort* destination, int capacity, int* consumed, int* written, uint flags)
        {
            int prefix = 0;
            int width = 2;
            if (length >= 16 && capacity >= 8 && source[0] >= 0xc2 && BitConverter.IsLittleEndian &&
                Vector128.IsHardwareAccelerated && Disjoint(destination, capacity, source, length))
            {
                var input = new ReadOnlySpan<byte>(source, length);
                var output = new Span<char>(destination, capacity);
                if (source[0] < 0xe0)
                    prefix = CoreSimd.DecodePairs(input, output.Slice(0, Math.Min(capacity, length / 2)));
                else if (source[0] >= 0xf0)
                    prefix = CoreSimd.DecodeSupplementary(input, output);
                else if (Simd128.CanShuffle && length >= 24)
                {
                    width = 3;
                    prefix = CoreSimd.DecodeTriples(input, output);
                }
            }
            int bytes = width * prefix;
            // Mixed decoding compacts whole registers into private output. A malformed
            // group can leave temporary bytes beyond the count returned to the strict tail.
            if ((flags & 7) == 6 && AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian &&
                length - bytes >= 32 && capacity - prefix >= 16 && length > capacity &&
                Disjoint(destination, capacity, source, length))
            {
                var input = new ReadOnlySpan<byte>(source, length);
                var output = new Span<char>(destination, capacity);
                if (source[bytes] < 0xe0)
                    CoreSimd.DecodeShortWidthsArm64(input, output, ref bytes, ref prefix);
                if (length - bytes >= 16 && capacity - prefix >= 16)
                    CoreSimd.DecodeMixedArm64(input, output, ref bytes, ref prefix);
            }
            var status = PortableUtf8.ToUtf16(new ReadOnlySpan<byte>(source + bytes, length - bytes),
                new Span<char>(destination + prefix, capacity - prefix), out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = bytes + read;
            *written = prefix + produced;
            return (int)status;
        }
        /// <summary>Compares complete UTF-8 input to a candidate using Core's strict comparison paths.</summary><param name="source">Input.</param><param name="length">Byte count.</param><param name="candidate">Candidate.</param><param name="characters">Character count.</param><returns>One only for valid equal text.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EqualFunction))]
        public static int Utf8Equal(byte* source, int length, ushort* candidate, int characters)
        {
            int matched = 0;
            if (characters >= 8 && length == 2L * characters && source[0] >= 0xf0 &&
                BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
            {
                matched = CoreSimd.MatchSupplementaryPrefix(new ReadOnlySpan<byte>(source, length), new ReadOnlySpan<char>(candidate, characters));
                if (matched < 0)
                    return 0;
            }
            return CoreTextAlgorithms.MatchesUtf8(new ReadOnlySpan<byte>(source + 2 * matched, length - 2 * matched),
                new ReadOnlySpan<char>(candidate + matched, characters - matched)) ? 1 : 0;
        }

        /// <summary>Excludes overlapping codec windows before using a prefix kernel.</summary>
        /// <param name="wide">Character buffer.</param><param name="units">Character count.</param>
        /// <param name="narrow">Byte buffer.</param><param name="bytes">Byte count.</param>
        /// <returns>Whether the complete windows are disjoint.</returns>
        private static bool Disjoint(ushort* wide, int units, byte* narrow, int bytes) =>
            (byte*)(wide + units) <= narrow || narrow + bytes <= (byte*)wide;

        /// <summary>Uses Core's existing short ASCII eligibility, full validation and exact stores.</summary><param name="source">Input.</param><param name="length">Character count.</param><param name="destination">Output with complete input-sized capacity.</param><param name="flags">JSON escaping bit zero.</param><returns>One on success; zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.AsciiEncodeFunction))]
        public static int AsciiEncode(ushort* source, int length, byte* destination, uint flags) => CoreShortAscii.TryEncode(new ReadOnlySpan<char>((char*)source, length), new Span<byte>(destination, length), (flags & 1) != 0) ? 1 : 0;
    }
}
#endif

