#if LUMINPACK_BURST
using System;
using Unity.Burst;
using AOT;
namespace LuminPack.Burst
{
    public static unsafe partial class BurstKernels
    {
        /// <summary>Runs Core's read-only structural sizing algorithm over complete UTF-8 input.</summary>
        /// <param name="input">Input after ArrayStart.</param><param name="length">Complete byte count.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param><returns>The count or minus one.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUtf8Function))]
        public static int JsonArrayHintUtf8(byte* input, int length, uint flags) =>
            length < 0 || flags > 1 ? -1 : CoreJsonCapacity.ScanHintByte(new ReadOnlySpan<byte>(input, length), flags != 0);

        /// <summary>Runs Core's read-only structural sizing algorithm over complete UTF-16 code units.</summary>
        /// <param name="input">Input after ArrayStart.</param><param name="length">Complete code-unit count.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param><returns>The count or minus one.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUtf16Function))]
        public static int JsonArrayHintUtf16(ushort* input, int length, uint flags) =>
            length < 0 || flags > 1 ? -1 : CoreJsonCapacity.ScanHintChar(new ReadOnlySpan<char>(input, length), flags != 0);

        /// <summary>Returns the length of the literal UTF-8 prefix before an escape, control or quote.</summary>
        /// <param name="input">Read-only input.</param><param name="length">Number of available units.</param>
        /// <returns>The complete literal prefix length, or minus one for an invalid window.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonLiteral8Function))]
        public static int JsonLiteralUtf8(byte* input, int length) =>
            length < 0 || (input == null && length != 0) ? -1 :
                CoreJsonString.LiteralLength<byte>(new ReadOnlySpan<byte>(input, length), 34, 92, 32);

        /// <summary>Returns the length of the literal UTF-16 prefix before an escape, control or quote.</summary>
        /// <param name="input">Read-only input.</param><param name="length">Number of available units.</param>
        /// <returns>The complete literal prefix length, or minus one for an invalid window.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonLiteral16Function))]
        public static int JsonLiteralUtf16(ushort* input, int length) =>
            length < 0 || (input == null && length != 0) ? -1 :
                CoreJsonString.LiteralLength<ushort>(new ReadOnlySpan<ushort>(input, length), 34, 92, 32);

        /// <summary>Runs the Core DOM scanner over a complete remaining string window.</summary>
        /// <param name="input">Source bytes.</param><param name="length">Byte count.</param>
        /// <param name="high">Receives possible non-ASCII input.</param><returns>Stop offset or negative status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Document8Function))]
        public static int JsonDocumentUtf8(byte* input, int length, int* high)
        {
            if (length < 0 || high == null || (length != 0 && input == null))
                return -2;
            int stop = CoreDocument.ScanDocumentStringUtf8(new ReadOnlySpan<byte>(input, length), 0, out bool nonAscii);
            *high = nonAscii ? 1 : 0;
            return stop;
        }

        /// <summary>Matches a UTF-16 literal up to the first backslash or mismatch.</summary>
        /// <param name="input">Source units.</param><param name="query">Query units.</param>
        /// <param name="length">Shared readable length.</param><returns>Prefix length or negative status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Match16Function))]
        public static int JsonMatchUtf16(ushort* input, ushort* query, int length)
        {
            if (length == 0)
                return 0;
            if (length < 0 || input == null || query == null)
                return -2;
            return CoreDocument.MatchDocumentLiteralUtf16(ref *(char*)input, ref *(char*)query, length);
        }
    }
}
#endif
