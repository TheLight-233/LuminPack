using System.Reflection;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks writer identity cleanup after assigning the last writable reference identifier.</summary>
public sealed class WriterReferenceLimitTest
{
    /// <summary>Releases the first identities from the small slots even after the counter exceeds Int32.MaxValue.</summary>
    [Fact]
    public void ResetClearsSmallSlotsAfterTheLastId()
    {
        var state = new LuminPackWriterOptionalState();
        var first = new object();
        Assert.Equal(0, state.TrackReference(first));
        for (int i = 1; i < 9; i++)
            Assert.Equal(i, state.TrackReference(new object()));

        // Reach the ID boundary without manufacturing a graph with billions of objects.
        Field("_nextId").SetValue(state, (uint)int.MaxValue);
        var last = new object();
        Assert.Equal((false, (uint)int.MaxValue), state.GetOrAddReference(last));
        Assert.Equal(int.MinValue, state.TrackReference(last));
        var rejected = new object();
        for (int attempt = 0; attempt < 2; attempt++)
        {
            Exception? failure = Record.Exception(() => state.TrackReference(rejected));
            Assert.NotNull(failure);
            Assert.Contains("Too many tracked references", failure.Message);
            Assert.Equal(~0, state.TrackReference(first));
            Assert.Equal(int.MinValue, state.TrackReference(last));
        }

        var smallSlots = (ReferenceSlot[])Field("_small").GetValue(state)!;
        Assert.All(smallSlots, slot => Assert.NotNull(slot.Value));
        state.Reset();
        Assert.All(smallSlots, slot => Assert.Null(slot.Value));
        Assert.Equal((false, 0u), state.GetOrAddReference(first));
        Assert.Equal((false, 1u), state.GetOrAddReference(last));
    }

    /// <summary>Preserves reference identity through the small table, hashing, growth and reuse.</summary>
    [Fact]
    public void EqualStringsKeepSeparateIdsAcrossTableGrowth()
    {
        using var state = new LuminPackWriterOptionalState();
        var keys = new string[257];
        for (int i = 0; i < keys.Length; i++)
            keys[i] = new string('a', 8);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                Assert.Equal(i, state.TrackReference(keys[i]));
                Assert.Equal(~i, state.TrackReference(keys[i]));
                Assert.Equal(~(i / 2), state.TrackReference(keys[i / 2]));
            }
            for (int i = keys.Length - 1; i >= 0; i--)
                Assert.Equal(~i, state.TrackReference(keys[i]));
            state.Reset();
            Array.Reverse(keys);
        }
    }

    /// <summary>Finds a private writer state field used by the fixture.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The requested instance field.</returns>
    private static FieldInfo Field(string name) =>
        typeof(LuminPackWriterOptionalState).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
