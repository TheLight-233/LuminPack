#if LUMINPACK_BURST
using System;
using System.Runtime.InteropServices;
using AOT;
using LuminPack.Core;
using Unity.Burst;

namespace LuminPack.Burst
{
    public static unsafe partial class BurstBackend
    {
        /// <summary>Decodes complete groups of four Unicode escapes.</summary>
        /// <param name="input">Input starting at a backslash.</param>
        /// <param name="length">Input units.</param>
        /// <param name="output">Disjoint writable window.</param>
        /// <param name="capacity">Output units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="written">Produced units.</param>
        /// <returns>Consumed units, or zero without writes when declined.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUnicodeFunction(byte* input, int length, byte* output, int capacity, int step, int* written);
        private static readonly JsonUnicodeFunction JsonUnicodeRoot = BurstKernels.JsonUnicode;

        /// <summary>Parses one dashed GUID into sixteen little-endian storage bytes.</summary>
        /// <param name="input">Complete unescaped token.</param>
        /// <param name="length">Input units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="output">Sixteen writable bytes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonGuidFunction(byte* input, int length, int step, byte* output);
        private static readonly JsonGuidFunction JsonGuidRoot = BurstKernels.JsonGuid;

        /// <summary>Checks canonical Boolean storage without copying.</summary>
        /// <param name="input">Read-only storage.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for valid, zero for invalid or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int ValidateBooleansFunction(byte* input, int length);
        private static readonly ValidateBooleansFunction ValidateBooleansRoot = BurstKernels.ValidateBooleans;

        /// <summary>Checks whether all integer magnitude bytes are zero.</summary>
        /// <param name="input">Read-only magnitude.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for zero, zero for nonzero or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int IsZeroMagnitudeFunction(byte* input, int length);
        private static readonly IsZeroMagnitudeFunction IsZeroMagnitudeRoot = BurstKernels.IsZeroMagnitude;

        /// <summary>Complements a complete integer magnitude after the carry has cleared.</summary>
        /// <param name="input">Input magnitude.</param>
        /// <param name="output">Disjoint output of the same length.</param>
        /// <param name="length">Byte count divisible by four.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int ComplementMagnitudeFunction(byte* input, byte* output, int length);
        private static readonly ComplementMagnitudeFunction ComplementMagnitudeRoot = BurstKernels.ComplementMagnitude;

        /// <summary>Accumulates all stripes of a long XXH3 input.</summary>
        /// <param name="source">Complete input.</param><param name="length">Byte length.</param>
        /// <param name="secret">Core's 192-byte constant.</param><param name="lanes">Eight initialized lanes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int XxHash3Function(byte* source, uint length, byte* secret, ulong* lanes);
        private static readonly XxHash3Function XxHash3Root = BurstKernels.XxHash3Accumulate;

        /// <summary>Attaches the available text and storage kernels before publication.</summary>
        /// <param name="table">The unpublished table.</param>
        private static void CompileSimdKernels(ref LuminPackBurst.KernelTable table)
        {
            var hash = BurstCompiler.CompileFunctionPointer<XxHash3Function>(XxHash3Root);
            if (hash.IsCreated)
                table.XxHash3Accumulate = (delegate* unmanaged[Cdecl]<byte*, uint, byte*, ulong*, int>)(void*)hash.Value;
            var jsonUnicode = BurstCompiler.CompileFunctionPointer<JsonUnicodeFunction>(JsonUnicodeRoot);
            if (jsonUnicode.IsCreated)
                table.JsonUnicode = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int, int*, int>)(void*)jsonUnicode.Value;
            var jsonGuid = BurstCompiler.CompileFunctionPointer<JsonGuidFunction>(JsonGuidRoot);
            if (jsonGuid.IsCreated)
                table.JsonGuid = (delegate* unmanaged[Cdecl]<byte*, int, int, byte*, int>)(void*)jsonGuid.Value;
            var validateBooleans = BurstCompiler.CompileFunctionPointer<ValidateBooleansFunction>(ValidateBooleansRoot);
            if (validateBooleans.IsCreated)
                table.ValidateBooleans = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)validateBooleans.Value;
            var isZeroMagnitude = BurstCompiler.CompileFunctionPointer<IsZeroMagnitudeFunction>(IsZeroMagnitudeRoot);
            if (isZeroMagnitude.IsCreated)
                table.IsZeroMagnitude = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)isZeroMagnitude.Value;
            var complementMagnitude = BurstCompiler.CompileFunctionPointer<ComplementMagnitudeFunction>(ComplementMagnitudeRoot);
            if (complementMagnitude.IsCreated)
                table.ComplementMagnitude = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)(void*)complementMagnitude.Value;
        }
    }

    public static unsafe partial class BurstKernels
    {
        /// <summary>Accumulates all stripes of a long XXH3 input.</summary>
        /// <param name="source">Complete input.</param><param name="length">Byte length.</param>
        /// <param name="secret">Core's 192-byte constant.</param><param name="lanes">Eight initialized lanes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.XxHash3Function))]
        public static int XxHash3Accumulate(byte* source, uint length, byte* secret, ulong* lanes)
        {
            if (length <= 240 || sizeof(void*) != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated)
                return 0;
            CoreSimd.HashInternalLoop(new Span<ulong>(lanes, 8), ref *source, length, ref *secret);
            return 1;
        }

        /// <summary>Decodes complete groups of four Unicode escapes.</summary>
        /// <param name="input">Input starting at a backslash.</param>
        /// <param name="length">Input units.</param>
        /// <param name="output">Disjoint writable window.</param>
        /// <param name="capacity">Output units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="written">Produced units.</param>
        /// <returns>Consumed units, or zero without writes when declined.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUnicodeFunction))]
        public static int JsonUnicode(byte* input, int length, byte* output, int capacity, int step, int* written)
        {
            *written = 0;
            if (!Simd128.CanShuffle || !BitConverter.IsLittleEndian || length < 24)
                return 0;
            if (step == 1 && capacity >= 12)
            {
                var run = CoreSimd.DecodeUnicodeRun(new ReadOnlySpan<byte>(input, length), new Span<byte>(output, capacity));
                *written = run.Written;
                return run.Consumed;
            }
            if (step == 2 && capacity >= 4)
            {
                int groups = Math.Min(length / 24, capacity / 4);
                int count = CoreSimd.DecodeUnicodeRun(new ReadOnlySpan<char>(input, groups * 24), new Span<char>(output, groups * 4));
                *written = count * 4;
                return count * 24;
            }
            return 0;
        }

        /// <summary>Parses one dashed GUID into sixteen little-endian storage bytes.</summary>
        /// <param name="input">Complete unescaped token.</param>
        /// <param name="length">Input units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="output">Sixteen writable bytes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonGuidFunction))]
        public static int JsonGuid(byte* input, int length, int step, byte* output)
        {
            if (length != 36 || (step != 1 && step != 2) || !Simd128.CanShuffleText)
                return 0;
            Vector128<byte> bytes;
            bool parsed = step == 1
                ? CoreSimd.TryParseDashedGuid(new ReadOnlySpan<byte>(input, length), out bytes)
                : CoreSimd.TryParseDashedGuid(new ReadOnlySpan<char>(input, length), out bytes);
            if (!parsed)
                return 0;
            bytes.StoreUnsafe(ref *output);
            return 1;
        }

        /// <summary>Checks canonical Boolean storage without copying.</summary>
        /// <param name="input">Read-only storage.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for valid, zero for invalid or minus one to decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.ValidateBooleansFunction))]
        public static int ValidateBooleans(byte* input, int length)
        {
            if (length < 16 || !Vector128.IsHardwareAccelerated)
                return -1;
            return CoreSimd.AreCanonicalBooleans(new ReadOnlySpan<byte>(input, length)) ? 1 : 0;
        }

        /// <summary>Checks whether all integer magnitude bytes are zero.</summary>
        /// <param name="input">Read-only magnitude.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for zero, zero for nonzero or minus one to decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.IsZeroMagnitudeFunction))]
        public static int IsZeroMagnitude(byte* input, int length)
        {
            if (length < 32 || (length & 3) != 0 || !Vector128.IsHardwareAccelerated)
                return -1;
            return CoreSimd.IsZeroBigIntegerMagnitude(new ReadOnlySpan<byte>(input, length)) ? 1 : 0;
        }

        /// <summary>Complements a complete integer magnitude after the carry has cleared.</summary>
        /// <param name="input">Input magnitude.</param>
        /// <param name="output">Disjoint output of the same length.</param>
        /// <param name="length">Byte count divisible by four.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.ComplementMagnitudeFunction))]
        public static int ComplementMagnitude(byte* input, byte* output, int length)
        {
            if (length < 16 || (length & 3) != 0 || !Vector128.IsHardwareAccelerated)
                return 0;
            CoreSimd.ComplementBigIntegerMagnitude(ref *input, ref *output, length);
            return 1;
        }
    }
}
#endif
