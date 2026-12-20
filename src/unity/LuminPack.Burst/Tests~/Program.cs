#if !UNITY_5_3_OR_NEWER
using LuminPack.Burst;

unsafe
{
    if (args is ["--verify-json-capacity"])
    {
        int cases = LuminPack.Burst.Tests.JsonCapacityKernelContract.Verify(BurstKernels.JsonArrayHintUtf8, BurstKernels.JsonArrayHintUtf16);
        Console.WriteLine("Passed portable JSON sizing contracts: " + cases + "; native execution is not established.");
        return;
    }
    LuminPack.Burst.Tests.WideVectorContract.Verify();
    LuminPack.Burst.Tests.JsonCapacityKernelContract.Verify(BurstKernels.JsonArrayHintUtf8, BurstKernels.JsonArrayHintUtf16);
    LuminPack.Burst.Tests.JsonDigitsKernelContract.Verify(BurstKernels.JsonDigits);
    LuminPack.Burst.Tests.CollectionKernelContract.Verify(BurstKernels.TransferCollection);
    LuminPack.Burst.Tests.DocumentKernelContract.Verify(BurstKernels.JsonDocumentUtf8, BurstKernels.JsonMatchUtf16);
    LuminPack.Burst.Tests.JsonLiteralKernelContract.Verify(BurstKernels.JsonLiteralUtf8, BurstKernels.JsonLiteralUtf16);
    LuminPack.Burst.Tests.SimdKernelContract.VerifyHash();
    LuminPack.Burst.Tests.WindowKernelContract.Verify(
        BurstKernels.Utf16Run,
        BurstKernels.Utf16Token,
        BurstKernels.JsonShortString,
        BurstKernels.JsonMixedUtf8,
        BurstKernels.CopyPayload,
        BurstKernels.Utf16Record,
        BurstKernels.Utf16Equal,
        BurstKernels.MaskedEqual,
        BurstKernels.CopyRows,
        BurstKernels.JsonEscaped,
        BurstKernels.JsonWriteUtf8,
        BurstKernels.JsonUnescape,
        BurstKernels.GroupedLayout,
        BurstKernels.PortableLayout);
    LuminPack.Burst.Tests.InterleavedPairKernelContract.Verify(BurstKernels.InterleavedPairs);
    LuminPack.Burst.Tests.PaddedPairKernelContract.Verify(BurstKernels.PaddedPairs);
    LuminPack.Burst.Tests.UnalignedKernelContract.Verify(BurstKernels.XxHash3Accumulate, BurstKernels.LayoutPlanned);
    LuminPack.Burst.Tests.SimdKernelContract.VerifyMixed(BurstKernels.Utf8Encode, BurstKernels.Utf8Decode);
    LuminPack.Burst.Tests.SimdKernelContract.VerifyJson(BurstKernels.JsonUnicode, BurstKernels.JsonGuid);
    LuminPack.Burst.Tests.SimdKernelContract.VerifyStorage(BurstKernels.ValidateBooleans, BurstKernels.IsZeroMagnitude, BurstKernels.ComplementMagnitude);
    LuminPack.Burst.Tests.BooleanKernelContract.Verify(BurstKernels.CopyBooleans);
    KernelContract.Verify(BurstKernels.Copy, BurstKernels.CountMatch,
        BurstKernels.Xor, BurstKernels.CopyMatch);
    LuminPack.Burst.Tests.TextKernelContract.Verify(BurstKernels.Utf8Encode, BurstKernels.Utf8Decode,
        BurstKernels.Utf8Equal, BurstKernels.AsciiEncode);
    LuminPack.Burst.Tests.TextKernelContract.VerifyBytes(BurstKernels.Equal);
    LuminPack.Burst.Tests.Latin1KernelContract.Verify(BurstKernels.IsLatin1, BurstKernels.NarrowLatin1, BurstKernels.WidenLatin1, BurstKernels.Latin1Equal);
    LuminPack.Burst.Tests.LayoutCryptoContract.Verify(BurstKernels.Layout, BurstKernels.ChaCha20);
    LuminPack.Burst.Tests.LayoutCryptoContract.VerifyPlanned(BurstKernels.Layout, BurstKernels.LayoutPlanned);
    LuminPack.Burst.Tests.PortableLayoutContract.Verify(false);
    if (BurstKernels.Capabilities() != 0)
        LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Managed execution must not report native Burst hardware coverage.");
    Console.WriteLine("Passed managed portable kernel contracts; native Burst/ISA execution is not established by this run.");
}
#endif
