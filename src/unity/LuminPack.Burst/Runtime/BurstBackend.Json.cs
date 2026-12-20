#if LUMINPACK_BURST
using System;
using System.Runtime.InteropServices;
using Unity.Burst;
using LuminPack.Core;
namespace LuminPack.Burst
{
    public static unsafe partial class BurstBackend
    {
        /// <summary>Counts structural UTF-8 array elements without changing the input.</summary>
        /// <param name="input">Complete input after the opening bracket.</param><param name="length">Bytes.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param><returns>The count or minus one.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUtf8Function(byte* input, int length, uint flags);

        /// <summary>Counts structural UTF-16 array elements without changing the input.</summary>
        /// <param name="input">Complete code units after the opening bracket.</param><param name="length">Code units.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param><returns>The count or minus one.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUtf16Function(ushort* input, int length, uint flags);

        /// <summary>Scans a bounded UTF-8 string body without writing or retaining its address.</summary>
        /// <param name="input">Read-only input.</param><param name="length">Code units available.</param>
        /// <returns>Literal prefix length, or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonLiteral8Function(byte* input, int length);

        /// <summary>Scans a bounded UTF-16 string body without writing or retaining its address.</summary>
        /// <param name="input">Read-only input.</param><param name="length">Code units available.</param>
        /// <returns>Literal prefix length, or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonLiteral16Function(ushort* input, int length);

        /// <summary>Scans a complete UTF-8 document window.</summary>
        /// <param name="input">Source bytes.</param><param name="length">Byte count.</param>
        /// <param name="high">Receives one for possible non-ASCII.</param><returns>Stop offset or negative status.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Document8Function(byte* input, int length, int* high);

        /// <summary>Compares a bounded UTF-16 literal prefix.</summary>
        /// <param name="input">Source units.</param><param name="query">Query units.</param>
        /// <param name="length">Shared readable length.</param><returns>Prefix length or negative status.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Match16Function(ushort* input, ushort* query, int length);

        private static readonly Document8Function Document8Root = BurstKernels.JsonDocumentUtf8;
        private static readonly Match16Function Match16Root = BurstKernels.JsonMatchUtf16;
        private static readonly JsonUtf8Function Json8Root = BurstKernels.JsonArrayHintUtf8;
        private static readonly JsonUtf16Function Json16Root = BurstKernels.JsonArrayHintUtf16;
        private static readonly JsonLiteral8Function Literal8Root = BurstKernels.JsonLiteralUtf8;
        private static readonly JsonLiteral16Function Literal16Root = BurstKernels.JsonLiteralUtf16;

        /// <summary>Compiles shared Core structural and literal scans and appends their optional ABI slots.</summary>
        /// <param name="table">The unpublished registration.</param><returns>Whether any function pointer was created.</returns>
        private static bool CompileJsonKernels(ref LuminPackBurst.KernelTable table)
        {
            var utf8 = BurstCompiler.CompileFunctionPointer<JsonUtf8Function>(Json8Root);
            var utf16 = BurstCompiler.CompileFunctionPointer<JsonUtf16Function>(Json16Root);
            table.JsonArrayHintUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, uint, int>)(void*)utf8.Value;
            table.JsonArrayHintUtf16 = (delegate* unmanaged[Cdecl]<char*, int, uint, int>)(void*)utf16.Value;
            var literal8 = BurstCompiler.CompileFunctionPointer<JsonLiteral8Function>(Literal8Root);
            table.JsonLiteralUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)literal8.Value;
            var literal16 = BurstCompiler.CompileFunctionPointer<JsonLiteral16Function>(Literal16Root);
            table.JsonLiteralUtf16 = (delegate* unmanaged[Cdecl]<char*, int, int>)(void*)literal16.Value;
            var document = BurstCompiler.CompileFunctionPointer<Document8Function>(Document8Root);
            table.JsonDocumentUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, int*, int>)(void*)document.Value;
            var match = BurstCompiler.CompileFunctionPointer<Match16Function>(Match16Root);
            table.JsonMatchUtf16 = (delegate* unmanaged[Cdecl]<char*, char*, int, int>)(void*)match.Value;
            return utf8.IsCreated || utf16.IsCreated || literal8.IsCreated || literal16.IsCreated ||
                document.IsCreated || match.IsCreated;
        }
    }
}
#endif
