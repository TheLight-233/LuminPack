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
    }
}
#endif
