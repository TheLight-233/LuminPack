using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Protects cached capacity, caller storage lifetimes, and original cursor publication boundaries.</summary>
public class WriterCapacityCacheTest
{
    /// <summary>Rejects invalid capacities without changing a fixed span or publishing an uncommitted cursor.</summary>
    [Fact]
    public void CursorCapacityRejectsNegativeAndExcessRequestsWithoutMoving()
    {
        Span<byte> span = new byte[32];
        var writer = new LuminPackWriter(ref span);
        writer.Write(127);
        writer.EnsureAdditionalCapacity(span.Length - sizeof(int));
        foreach (int count in new[] { -1, int.MinValue, span.Length - sizeof(int) + 1, int.MaxValue })
        {
            Exception? failure = null;
            try { writer.EnsureAdditionalCapacity(count); }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(sizeof(int), writer.Position);
            Assert.Equal(127, BitConverter.ToInt32(span));
        }
    }

    /// <summary>Only a context resolved from the previous owner follows an owner replacement.</summary>
    [Fact]
    public void CachedOwnerStateFollowsTheBufferAndPreservesOverrides()
    {
        using var first = new LuminBufferWriter(true);
        using var second = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(first);
        Assert.Same(first.WriterState, writer.OptionState);
        LuminPackWriter copy = default;
        writer.CopyTo(ref copy);
        copy.SetWriteBuffer(second);
        Assert.Same(second.WriterState, copy.Options);
        Assert.Same(second.WriterState, copy.OptionState);
        Assert.Same(first.WriterState, writer.OptionState);

        // An explicit choice must win even when it is equal to the old owner's context.
        writer.Options = first.WriterState;
        writer.CopyTo(ref copy);
        copy.SetWriteBuffer(second);
        Assert.Same(first.WriterState, copy.OptionState);
        copy.Options = null;
        Assert.Same(second.WriterState, copy.OptionState);
        copy.SetWriteBuffer(first);
        Assert.Same(first.WriterState, copy.OptionState);

        var standalone = new LuminPackWriter();
        var state = standalone.OptionState;
        standalone.SetWriteBuffer(first);
        Assert.Same(state, standalone.OptionState);
    }

    /// <summary>Checks the unpublished collection cursor and refreshes cached limits after repeated growth.</summary>
    [Fact]
    public void ExplicitCursorCheckRefreshesBufferWithoutHotPublication()
    {
        using var buffer = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(buffer);
        Assert.Equal(7, writer.CheckBuffer(7));
        Assert.Equal(0, writer.Position);
        for (int iteration = 0; iteration < 7; iteration++)
        {
            int capacity = buffer.TotalLength;
            int position = capacity - (capacity >> 3) + 1;
            Assert.Equal(position, writer.CheckBuffer(position));
            Assert.True(buffer.TotalLength > capacity);
            Assert.Equal(0, writer.Position);
            global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(writer.Buffer), (nint)(uint)position) = (byte)(iteration + 1);
            Assert.Equal((byte)(iteration + 1), buffer.GetFullSpan()[position]);
        }
    }

    /// <summary>Retains the managed interior reference across collection and explicit span replacement.</summary>
    [Fact]
    public void CallerSpanStaysGcTrackedAndCanBeReplaced()
    {
        byte[] first = new byte[128];
        Span<byte> span = first;
        var writer = new LuminPackWriter(ref span);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(writer.Buffer), (nint)(uint)31) = 73;
        Assert.Equal((byte)73, first[31]);
        byte[] second = new byte[257];
        span = second;
        var replacement = new LuminPackWriter();
        replacement.SetSpan(ref span);
        replacement.Buffer[231] = 79;
        replacement.Advance(232);
        Assert.Equal((byte)79, replacement.GetSpan()[231]);
        replacement.Flush();
        Assert.Empty(replacement.GetSpan().ToArray());
        Assert.Equal((byte)79, second[231]);
    }

    /// <summary>A copied record end follows its own storage through relocation and window replacement.</summary>
    [Fact]
    public void CopiedWritersRetainIndependentRecordEnds()
    {
        Span<byte> first = new byte[131];
        Span<byte> second = new byte[67];
        var writer = new LuminPackWriter();
        writer.SetSpan(ref first);
        writer.Advance(17);
        LuminPackWriter copy = default;
        writer.CopyTo(ref copy);
        writer.SetSpan(ref second);
        copy.Advance(3);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        Assert.Equal(first.Length - 20, copy.RecordRoom());
        Assert.Equal(first.Length - 31, copy.RecordRoom(ref first[31]));
        Assert.Equal(second.Length - 17, writer.RecordRoom());
        Assert.Equal(second.Length - 23, writer.RecordRoom(ref second[23]));
        copy.Write((byte)73);
        writer.Write((byte)79);
        Assert.Equal((byte)73, first[20]);
        Assert.Equal((byte)79, second[17]);
    }

    /// <summary>Allows an unowned span to complete operations without an unrelated buffer owner.</summary>
    [Fact]
    public void UnownedChecksDoNotRequireAnOwner()
    {
        LuminPackWriter empty = default;
        empty.CheckBuffer();
        Span<byte> span = new byte[64];
        var writer = new LuminPackWriter(ref span);
        writer.AdvanceSafe(17);
        Assert.Equal(17, writer.Position);
    }

    /// <summary>A failed dynamic reservation retains its successful cursor and caller storage.</summary>
    [Fact]
    public void FailedReservationDoesNotPublishItsProposedEnd()
    {
        Span<byte> span = new byte[64];
        var writer = new LuminPackWriter(ref span);
        writer.Advance(17);
        bool failed = false;
        try { writer.Reserve(17, 48); }
        catch (Exception) { failed = true; }
        Assert.True(failed);
        Assert.Equal(17, writer.Position);
        Assert.All(span.ToArray(), value => Assert.Equal((byte)0, value));
    }
    /// <summary>Rejects a negative absolute reservation before touching an owned native buffer.</summary>
    [Fact]
    public void NegativeReservationDoesNotAddressBeforeOwnedStorage()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(owner);
        writer.Write(1729);
        bool rejected = false;
        try { writer.Reserve(-1, 8); }
        catch (Exception) { rejected = true; }
        Assert.True(rejected);
        Assert.Equal(sizeof(int), writer.Position);
        Assert.Equal(1729, BitConverter.ToInt32(writer.GetSpan()));
    }

    /// <summary>A record that crosses the threshold only at its end can keep a sufficient caller window.</summary>
    [Fact]
    public void CursorRecordKeepsTheCallerWindowWhenOnlyItsEndCrossesTheThreshold()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(owner);
        int capacity = owner.TotalLength;
        Span<byte> window = new byte[capacity];
        writer.SetSpan(ref window);
        int position = (int)writer.BufferCheckLimit - 2;

        ref byte record = ref writer.ReserveRecord(ref window[position], sizeof(int));
        Assert.True(Unsafe.AreSame(ref record, ref window[position]));
        Assert.Equal(position, writer.Position);
        Assert.Equal(capacity, owner.TotalLength);
    }

    /// <summary>Threshold and capacity growth reserve one complete record and publish the current storage.</summary>
    [Fact]
    public void CursorRecordGrowthRefreshesTheCompleteWindow()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(owner);
        int capacity = owner.TotalLength;
        int position = (int)writer.BufferCheckLimit;
        int length = capacity * 2;
        Span<byte> window = writer.Buffer;
        window[0] = 73;

        ref byte record = ref writer.ReserveRecord(ref window[position], length);
        record = 79;
        Assert.Equal(position, writer.Position);
        Assert.True(writer.Buffer.Length >= position + length);
        Assert.Equal(owner.TotalLength, writer.Buffer.Length);
        Assert.Equal((int)writer.BufferCheckLimit - 1 - position, writer.RecordRoom(ref record));
        Assert.Equal((byte)73, writer.Buffer[0]);
        Assert.Equal((byte)79, owner.GetFullSpan()[position]);
    }

    /// <summary>An invalid complete width retains the committed cursor and its existing owned window.</summary>
    [Fact]
    public void OverflowingCursorRecordKeepsItsCommittedPositionAndStorage()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackWriter(owner);
        int capacity = owner.TotalLength;
        int position = (int)writer.BufferCheckLimit;
        Span<byte> window = writer.Buffer;
        window[0] = 73;

        bool failed = false;
        try { writer.ReserveRecord(ref window[position], int.MaxValue); }
        catch (OverflowException) { failed = true; }

        Assert.True(failed);
        Assert.Equal(position, writer.Position);
        Assert.Equal(capacity, owner.TotalLength);
        Assert.Equal((byte)73, writer.Buffer[0]);
    }
}
