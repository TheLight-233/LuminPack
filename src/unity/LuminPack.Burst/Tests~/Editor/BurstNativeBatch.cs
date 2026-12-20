#if UNITY_EDITOR && LUMINPACK_BURST
using System;
using LuminPack.Burst;
using LuminPack.Core;
using Unity.Burst;
using UnityEditor;
using UnityEngine;

/// <summary>Runs native Burst pointer tests in batch mode without the full project test suite.</summary>
public static unsafe class BurstNativeBatch
{
    /// <summary>Requires native Burst execution, runs the Core-derived algorithms, then exits with a diagnostic status.</summary>
    public static void Run()
    {
        try
        {
            if (!BurstBackend.TryRegister())
                LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Native Burst registration was unavailable.");
            LuminPack.Burst.Tests.JsonDigitsKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonDigitsFunction>(BurstKernels.JsonDigits).Invoke);
            LuminPack.Burst.Tests.CollectionKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.CollectionFunction>(BurstKernels.TransferCollection).Invoke);
            LuminPack.Burst.Tests.DocumentKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.Document8Function>(BurstKernels.JsonDocumentUtf8).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.Match16Function>(BurstKernels.JsonMatchUtf16).Invoke);
            LuminPack.Burst.Tests.JsonLiteralKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonLiteral8Function>(BurstKernels.JsonLiteralUtf8).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonLiteral16Function>(BurstKernels.JsonLiteralUtf16).Invoke);
            LuminPack.Burst.Tests.SimdKernelContract.VerifyHash();
            LuminPack.Burst.Tests.WindowKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf16RunFunction>(BurstKernels.Utf16Run).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf16TokenFunction>(BurstKernels.Utf16Token).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonShortStringFunction>(BurstKernels.JsonShortString).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonMixedUtf8Function>(BurstKernels.JsonMixedUtf8).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.CopyPayloadFunction>(BurstKernels.CopyPayload).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf16RecordFunction>(BurstKernels.Utf16Record).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf16EqualFunction>(BurstKernels.Utf16Equal).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.MaskedEqualFunction>(BurstKernels.MaskedEqual).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.CopyRowsFunction>(BurstKernels.CopyRows).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonEscapedFunction>(BurstKernels.JsonEscaped).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonWriteUtf8Function>(BurstKernels.JsonWriteUtf8).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonUnescapeFunction>(BurstKernels.JsonUnescape).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.GroupedLayoutFunction>(BurstKernels.GroupedLayout).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.PortableLayoutFunction>(BurstKernels.PortableLayout).Invoke);
            LuminPack.Burst.Tests.InterleavedPairKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.InterleavedPairsFunction>(BurstKernels.InterleavedPairs).Invoke);
            LuminPack.Burst.Tests.PaddedPairKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.PaddedPairsFunction>(BurstKernels.PaddedPairs).Invoke);
            LuminPack.Burst.Tests.UnalignedKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.XxHash3Function>(BurstKernels.XxHash3Accumulate).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.LayoutPlannedFunction>(BurstKernels.LayoutPlanned).Invoke);
            LuminPack.Burst.Tests.SimdKernelContract.VerifyMixed(
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf8EncodeFunction>(BurstKernels.Utf8Encode).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.Utf8DecodeFunction>(BurstKernels.Utf8Decode).Invoke);
            LuminPack.Burst.Tests.SimdKernelContract.VerifyJson(
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonUnicodeFunction>(BurstKernels.JsonUnicode).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.JsonGuidFunction>(BurstKernels.JsonGuid).Invoke);
            LuminPack.Burst.Tests.SimdKernelContract.VerifyStorage(
                BurstCompiler.CompileFunctionPointer<BurstBackend.ValidateBooleansFunction>(BurstKernels.ValidateBooleans).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.IsZeroMagnitudeFunction>(BurstKernels.IsZeroMagnitude).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.ComplementMagnitudeFunction>(BurstKernels.ComplementMagnitude).Invoke);
            LuminPack.Burst.Tests.BooleanKernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.BooleanFunction>(BurstKernels.CopyBooleans).Invoke);
            KernelContract.Verify(
                BurstCompiler.CompileFunctionPointer<BurstBackend.CopyFunction>(BurstKernels.Copy).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.CountMatchFunction>(BurstKernels.CountMatch).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.XorFunction>(BurstKernels.Xor).Invoke,
                BurstCompiler.CompileFunctionPointer<BurstBackend.CopyMatchFunction>(BurstKernels.CopyMatch).Invoke);
            Debug.Log("LUMINPACK_BURST_NATIVE_OK: compiled capabilities=" + BurstBackend.Capabilities);
            LuminPackBurst.Clear();
            EditorApplication.Exit(0);
        }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
    }
}
#endif
