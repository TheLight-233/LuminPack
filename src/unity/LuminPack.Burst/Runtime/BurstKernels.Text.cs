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
        /// <summary>Compares complete ordinary byte ranges using the shared Core comparison; never used for authentication tags.</summary><param name="left">First range.</param><param name="right">Second range.</param><param name="count">Byte count.</param><returns>One for equality.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.EqualFunction))]
        public static int Equal(byte* left, byte* right, uint count) =>
            CoreEquality.CompareBytes(new ReadOnlySpan<byte>(left, (int)count), new ReadOnlySpan<byte>(right, (int)count)) ? 1 : 0;
        /// <summary>Adapts Core's UTF-8 encoder without changing replacement, streaming or bounded-tail semantics.</summary><param name="source">Input.</param><param name="length">Character count.</param><param name="destination">Output.</param><param name="capacity">Byte capacity.</param><param name="consumed">Consumed characters.</param><param name="written">Produced bytes.</param><param name="flags">Replacement bit zero and final-block bit one.</param><returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EncodeFunction))]
        public static int Utf8Encode(ushort* source, int length, byte* destination, int capacity, int* consumed, int* written, uint flags)
        {
            var text = new ReadOnlySpan<char>(source, length);
            var output = new Span<byte>(destination, capacity);
            int bytes = 0;
            int prefix = Disjoint(source, length, destination, capacity) ? CoreSimd.EncodePrefix(text, output, out bytes) : 0;
            var status = CoreTextAlgorithms.SerializeAsUtf8(text.Slice(prefix), output.Slice(bytes),
                out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = prefix + read;
            *written = bytes + produced;
            return (int)status;
        }
        /// <summary>Adapts Core's UTF-8 decoder and its complete ASCII widening fast path.</summary><param name="source">Input.</param><param name="length">Byte count.</param><param name="destination">Output.</param><param name="capacity">Character capacity.</param><param name="consumed">Consumed bytes.</param><param name="written">Produced characters.</param><param name="flags">Replacement bit zero, final-block bit one and unpublished exact output bit two.</param><returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8DecodeFunction))]
        public static int Utf8Decode(byte* source, int length, ushort* destination, int capacity, int* consumed, int* written, uint flags)
        {
            var input = new ReadOnlySpan<byte>(source, length);
            var output = new Span<char>(destination, capacity);
            int bytes = 0;
            int prefix = Disjoint(destination, capacity, source, length)
                ? CoreSimd.DecodePrefix(input, output, (flags & 7) == 6, out bytes) : 0;
            var status = PortableUtf8.ToUtf16(input.Slice(bytes), output.Slice(prefix),
                out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = bytes + read;
            *written = prefix + produced;
            return (int)status;
        }
        /// <summary>Compares complete UTF-8 input to a candidate using Core's strict comparison paths.</summary><param name="source">Input.</param><param name="length">Byte count.</param><param name="candidate">Candidate.</param><param name="characters">Character count.</param><returns>One only for valid equal text.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EqualFunction))]
        public static int Utf8Equal(byte* source, int length, ushort* candidate, int characters)
        {
            var bytes = new ReadOnlySpan<byte>(source, length);
            var text = new ReadOnlySpan<char>(candidate, characters);
            int matched = CoreSimd.MatchPrefix(bytes, text);
            if (matched < 0 || (matched > 0 && matched == characters))
                return matched == characters ? 1 : 0;
            return CoreTextAlgorithms.MatchesUtf8(bytes.Slice(2 * matched), text.Slice(matched)) ? 1 : 0;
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

