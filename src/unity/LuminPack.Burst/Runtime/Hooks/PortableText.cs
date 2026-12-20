#if LUMINPACK_BURST
using System;
using System.Buffers;

namespace LuminPack.Burst
{
    /// <summary>Maps the runtime search operation to the bounded Core literal kernel.</summary>
    internal static class PortableSearch
    {
        /// <summary>Reinterprets UTF-16 without runtime metadata queries.</summary>
        /// <param name="input">Bounded characters.</param><returns>The same code units.</returns>
        internal static ReadOnlySpan<ushort> Units(ReadOnlySpan<char> input) =>
            System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref KernelMemory.As<char, ushort>(
                ref System.Runtime.InteropServices.MemoryMarshal.GetReference(input)), input.Length);

        /// <summary>Searches UTF-16 for a quote, backslash or control.</summary>
        /// <param name="source">Complete window.</param><returns>The first stop or minus one.</returns>
        internal static int IndexOfSpecial(ReadOnlySpan<char> source)
        {
            int length = CoreJsonString.LiteralLength<ushort>(Units(source), 34, 92, 32);
            return length == source.Length ? -1 : length;
        }

        /// <summary>Reads four checked ASCII hexadecimal digits.</summary>
        /// <param name="source">Four bytes.</param><returns>Code unit or minus one for invalid digits.</returns>
        internal static int ReadEscapeHex(ref byte source) =>
            CoreJsonReader.TryReadHexQuad(ref source, 1, out uint value) ? (int)value : -1;

        /// <summary>Returns the first quote, slash or control, or minus one.</summary>
        /// <param name="source">Complete UTF-8 window.</param><returns>First stop.</returns>
        internal static int IndexOfSpecial(ReadOnlySpan<byte> source)
        {
            int length = CoreJsonString.LiteralLength<byte>(source, 34, 92, 32);
            return length == source.Length ? -1 : length;
        }
    }

    /// <summary>Maps unavailable platform UTF-8 intrinsics to Core's established portable loop.</summary>
    internal static class PortableUtf8
    {
        /// <summary>Encodes through Core's portable status and replacement implementation.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="charsRead">Consumed characters.</param>
        /// <param name="bytesWritten">Produced bytes.</param>
        /// <param name="replaceInvalidSequences">Replacement policy.</param>
        /// <param name="isFinalBlock">Final block policy.</param>
        /// <returns>The operation status.</returns>
        internal static OperationStatus FromUtf16(ReadOnlySpan<char> source, Span<byte> destination, out int charsRead,
            out int bytesWritten, bool replaceInvalidSequences = true, bool isFinalBlock = true) =>
            CoreUtf8Fallback.Encode(source, destination, out charsRead, out bytesWritten, replaceInvalidSequences, isFinalBlock);

        /// <summary>Decodes through Core's portable status and replacement implementation.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="bytesRead">Consumed bytes.</param>
        /// <param name="charsWritten">Produced characters.</param>
        /// <param name="replaceInvalidSequences">Replacement policy.</param>
        /// <param name="isFinalBlock">Final block policy.</param>
        /// <returns>The operation status.</returns>
        internal static unsafe OperationStatus ToUtf16(ReadOnlySpan<byte> source, Span<char> destination, out int bytesRead,
            out int charsWritten, bool replaceInvalidSequences = true, bool isFinalBlock = true)
        {
            if (BitConverter.IsLittleEndian &&
                Vector128.IsHardwareAccelerated &&
                source.Length > 32 &&
                destination.Length >= source.Length &&
                source[0] < 128)
            {
                fixed (byte* input = source)
                fixed (char* output = destination)
                    if (CoreStringSerializer.TryWidenAscii(ref *input, source.Length, ref *(ushort*)output))
                    {
                        bytesRead = charsWritten = source.Length;
                        return OperationStatus.Done;
                    }
            }

            return CoreStringSerializer.DeserializeFromUtf8(source, destination, out bytesRead,
                out charsWritten, replaceInvalidSequences, isFinalBlock);
        }
    }

    /// <summary>Uses Core's bounded comparison fallback for the unavailable platform ASCII primitive.</summary>
    internal static class PortableAscii
    {
        /// <summary>Compares complete encoded and character ranges with strict validation.</summary>
        /// <param name="bytes">Encoded input.</param>
        /// <param name="text">Candidate.</param>
        /// <returns>Whether valid text matches.</returns>
        internal static bool Equals(ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text) =>
            CoreStringSerializer.MatchesUtf8Chunks(bytes, text);
    }
}
#endif
