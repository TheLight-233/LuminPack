using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that reader identity claims agree with the registered wire identifiers.</summary>
public sealed class ReaderReferenceClaimTest
{
    /// <summary>Rejects an occupied identifier while leaving the new candidate available for another record.</summary>
    /// <param name="overflow">Whether the occupied identifier comes from the overflow map.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedClaimCanReuseTheCandidate(bool overflow)
    {
        var state = new LuminPackReaderOptionalState();
        var original = new object();
        uint occupied = overflow ? uint.MaxValue : 0;
        state.AddObjectReference(occupied, original);
        if (!overflow)
            for (uint id = 1; id < 10; id++)
                state.AddObjectReference(id, new object());

        var candidate = new object();
        var error = Assert.ThrowsAny<Exception>(() => state.ClaimReference(occupied, candidate));
        Assert.Contains("Object is already added", error.Message);
        Assert.Same(original, state.GetObjectReference(occupied));
        Assert.False(state.IsObjectReferenceRegistered(candidate));
        Assert.True(state.ClaimReference(15, candidate));
        Assert.Same(candidate, state.GetObjectReference(15));
        Assert.False(state.ClaimReference(16, candidate));
    }
}
