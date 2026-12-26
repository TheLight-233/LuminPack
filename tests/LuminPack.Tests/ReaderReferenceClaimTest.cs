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

    /// <summary>Checks identity, index growth, sparse ids and reset on the same reader state.</summary>
    /// <param name="sparseClaim">Whether the first sparse id claims a reused instance.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SequentialClaimsSurviveSparseRegistrationAndReset(bool sparseClaim)
    {
        var state = new LuminPackReaderOptionalState();
        var entries = new object[193];
        for (int i = 0; i < entries.Length; i++)
            entries[i] = new EqualValue();

        for (int pass = 0; pass < 2; pass++)
        {
            for (uint i = 0; i < entries.Length; i++)
            {
                if ((i & 1) == 0)
                    Assert.True(state.ClaimReference(i, entries[i]));
                else
                    state.AddObjectReference(i, entries[i]);
                Assert.False(state.ClaimReference(i + 1, entries[i]));
                Assert.Same(entries[i], state.GetObjectReference(i));
            }

            // Separate ids may be explicitly bound to one instance, but a new claim must never reuse it.
            uint next = (uint)entries.Length;
            state.AddObjectReference(next++, entries[0]);
            Assert.False(state.ClaimReference(next, entries[0]));
            var sparse = new EqualValue();
            if (sparseClaim)
                Assert.True(state.ClaimReference(uint.MaxValue, sparse));
            else
                state.AddObjectReference(uint.MaxValue, sparse);
            Assert.Same(sparse, state.GetObjectReference(uint.MaxValue));
            Assert.False(state.ClaimReference(next, sparse));
            foreach (object entry in entries)
            {
                Assert.True(state.IsObjectReferenceRegistered(entry));
                Assert.False(state.ClaimReference(next, entry));
            }

            var fresh = new EqualValue();
            Assert.True(state.ClaimReference(next, fresh));
            Assert.Same(fresh, state.GetObjectReference(next));
            state.ResetOperationState();
            Assert.False(state.IsObjectReferenceRegistered(sparse));
            Assert.False(state.IsObjectReferenceRegistered(fresh));
        }
    }

    /// <summary>Rejects duplicate claims before growth and reuses the same id for a distinct shell.</summary>
    [Fact]
    public void RejectedDenseClaimsLeaveTheirIdFree()
    {
        var state = new LuminPackReaderOptionalState();
        var entries = Enumerable.Range(0, 257).Select(_ => new EqualValue()).ToArray();
        for (int pass = 0; pass < 2; pass++)
        {
            for (uint id = 0; id < entries.Length; id++)
            {
                if (id != 0)
                    Assert.False(state.ClaimReference(id, entries[id / 2]));
                Assert.True(state.ClaimReference(id, entries[id]));
                Assert.Same(entries[id], state.GetObjectReference(id));
            }
            state.ResetOperationState();
            Array.Reverse(entries);
        }
    }

    /// <summary>Fails if reference tracking calls user equality or hashing.</summary>
    private sealed class EqualValue
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public override int GetHashCode() => throw new InvalidOperationException();
    }
}
