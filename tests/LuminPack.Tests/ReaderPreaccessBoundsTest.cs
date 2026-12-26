using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that advancing fixed reads reject short windows before accessing or changing storage.</summary>
public sealed class ReaderPreaccessBoundsTest
{
    /// <summary>Checks the Boolean probe against the batch itself, even when additional input is available.</summary>
    [Fact]
    public void CanonicalBatchRejectsInvalidWindowsBeforeCopy()
    {
        foreach (int width in new[] { 4, 8 })
        foreach (int window in new[] { int.MinValue, -1, 0, 1, 2, 3, int.MaxValue })
        {
            int batch = width + 2;
            Span<byte> input = new byte[16];
            input[1] = 2;
            var output = new byte[16];
            output.AsSpan().Fill(0xAA);
            var reader = new LuminPackReader(ref input);
            Exception? error = null;
            bool canonical = false;
            try
            {
                canonical = width == 4
                    ? reader.ReadCanonicalBatch(ref output[1], batch, window, 0xFEu)
                    : reader.ReadCanonicalBatch(ref output[1], batch, window, 0xFEUL);
            }
            catch (Exception exception) { error = exception; }
            if (window is >= 0 and <= 2)
            {
                Assert.Null(error);
                Assert.Equal(window != 1, canonical);
                Assert.Equal(batch, reader.Position);
                Assert.True(input[..batch].SequenceEqual(output.AsSpan(1, batch)));
                Assert.Equal(0xAA, output[0]);
                Assert.Equal(0xAA, output[batch + 1]);
            }
            else
            {
                Assert.Equal("LuminPackException", error?.GetType().Name);
                Assert.Equal(0, reader.Position);
                Assert.All(output, value => Assert.Equal(0xAA, value));
            }
        }
    }

#if NET8_0_OR_GREATER
    /// <summary>Copies the current window end and refreshes it independently when a reader changes slices.</summary>
    [Fact]
    public void CopiesKeepTheirOwnInputWindows()
    {
        byte[] storage = new byte[48];
        storage[7] = 37;
        storage[25] = 91;
        scoped Span<byte> first = storage.AsSpan(5, 3);
        scoped Span<byte> second = storage.AsSpan(23, 10);
        var reader = new LuminPackReader(ref first) { Position = 2 };
        var copy = new LuminPackReader(ref second);
        reader.CopyTo(ref copy);
        reader.SetSpan(ref second);

        copy.PeekInput(2, out bool fits);
        Assert.False(fits);
        Assert.Equal(37, copy.Read<byte>());
        copy.PeekInput(1, out fits);
        Assert.False(fits);
        Assert.Equal(2, reader.Position);
        reader.PeekInput(8, out fits);
        Assert.True(fits);
        Assert.Equal(91, reader.Read<byte>());

        reader.CopyTo(ref copy);
        reader.Flush();
        reader.PeekInput(1, out fits);
        Assert.False(fits);
        copy.Advance(7);
        Assert.Equal(second.Length, copy.Position);
        copy.PeekInput(1, out fits);
        Assert.False(fits);
    }

    /// <summary>Checks both endpoints of every short logical input inside a larger allocation.</summary>
    [Fact]
    public void CursorRangesStayInsideTheLogicalSlice()
    {
        byte[] storage = new byte[32];
        for (int length = 0; length <= 8; length++)
        for (int offset = -1; offset <= length + 1; offset++)
        for (int width = 0; width <= 9; width++)
        {
            Span<byte> window = storage.AsSpan(4, length);
            var reader = new LuminPackReader(ref window);
            reader.Cursor = ref storage[4 + offset];
            bool valid = offset >= 0 && offset + width <= length;
            reader.PeekInput(width, out bool available);
            Assert.Equal(valid, available);
            reader.PeekInput(-1, out bool negative);
            Assert.False(negative);
            Exception? failure = null;
            try { reader.EnsureReadable(width); }
            catch (Exception error) { failure = error; }
            Assert.Equal(valid, failure == null);
            Assert.Equal(offset, reader.Position);

            if (width is not (1 or 4 or 8))
                continue;
            failure = null;
            try
            {
                if (width == 1) reader.Read<byte>();
                else if (width == 4) reader.ReadLength();
                else reader.Read<long>();
            }
            catch (Exception error) { failure = error; }
            Assert.Equal(valid, failure == null);
            Assert.Equal(valid ? offset + width : offset, reader.Position);
        }
    }

    /// <summary>Rejects a readable-looking header just before the caller's logical input.</summary>
    [Fact]
    public void TextWindowsRejectCursorsBeforeTheSlice()
    {
        byte[] storage = new byte[80];
        int width = LuminPackWriter.WriteReservedUtf16Record(ref storage[3], "first");
        LuminPackWriter.WriteReservedUtf16Record(ref storage[3 + width], "second");
        for (int operation = 0; operation < 3; operation++)
        {
            Span<byte> window = storage.AsSpan(4);
            var reader = new LuminPackReader(ref window);
            reader.Cursor = ref storage[3];
            string?[] values = ["old", "retained"];
            Exception? failure = null;
            try
            {
                if (operation == 0)
                    reader.Read<LuminPackUtf16LengthOptions>(ref values[0]);
                else if (operation == 1)
                    reader.ReadStringPair<LuminPackUtf16LengthOptions>(ref values[0], ref values[1]);
                else
                    reader.ReadStrings<LuminPackUtf16LengthOptions>(values);
            }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(-1, reader.Position);
            Assert.Equal("old", values[0]);
            Assert.Equal("retained", values[1]);
        }
    }
#endif

    /// <summary>Validates count times minimum width before committing a nonzero header offset.</summary>
    [Fact]
    public void CollectionLengthUsesTheRemainingWindowAndWideProducts()
    {
        byte[] storage = new byte[16];
        foreach (int width in new[] { 0, 1, 4, int.MaxValue })
        foreach (int count in new[] { int.MinValue, -2, -1, 0, 1, 2, 3, 8, 9, int.MaxValue })
        {
            WireBytes.WriteInt32LittleEndian(storage.AsSpan(4), count);
            ReadOnlySpan<byte> window = storage;
            var reader = new LuminPackReader(ref window);
            reader.Advance(4);
            Exception? failure = null;
            int result = 0;
            try { result = reader.ReadLength(width); }
            catch (Exception error) { failure = error; }
            if (count >= -1 && (long)count * width <= 8)
            {
                Assert.Null(failure);
                Assert.Equal(count, result);
                Assert.Equal(8, reader.Position);
            }
            else
            {
                Assert.NotNull(failure);
                Assert.IsNotType<OverflowException>(failure);
                Assert.Equal(4, reader.Position);
                if (count > 0)
                    Assert.Contains(Math.Min(int.MaxValue, 8L + (long)count * width).ToString(), failure.Message);
            }
        }
    }

    /// <summary>Out-of-range end positions use wide diagnostics without changing the cursor or exception family.</summary>
    [Fact]
    public void ReadableRangeDiagnosticsDoNotOverflow()
    {
        ReadOnlySpan<byte> bytes = new byte[8];
        var reader = new LuminPackReader(ref bytes);
        reader.Advance(1);
        Exception? ordinary = null;
        try { reader.EnsureReadable(16); }
        catch (Exception failure) { ordinary = failure; }
        Assert.NotNull(ordinary);
        Exception? advancing = null;
        try { reader.EnsureReadable(int.MaxValue); }
        catch (Exception failure) { advancing = failure; }
        Assert.NotNull(advancing);
        Assert.Equal(ordinary.GetType(), advancing.GetType());
        Assert.Contains(((long)int.MaxValue + 1).ToString(), advancing.Message);
        Exception? indexed = null;
        try { reader.EnsureReadable(int.MaxValue, int.MaxValue); }
        catch (Exception failure) { indexed = failure; }
        Assert.NotNull(indexed);
        Assert.Equal(ordinary.GetType(), indexed.GetType());
        Assert.Contains(((long)int.MaxValue * 2).ToString(), indexed.Message);
        Assert.Equal(1, reader.Position);
    }

    /// <summary>Forged dictionary string lengths preserve ordinary bounds rejection without overflowing diagnostic arithmetic.</summary>
    /// <param name="header">The forged fixed-width UTF-16 or compact Latin-1 length header.</param>
    [Theory]
    [InlineData(int.MaxValue - 1)]
    [InlineData(int.MaxValue - 3)]
    [InlineData(int.MaxValue - 5)]
    [InlineData(int.MaxValue)]
    public void DictionaryStringLengthsRejectWithoutDiagnosticOverflow(int header)
    {
        byte[] bytes = LuminPackSerializer.Serialize(new DictionaryStringReadBoundary { Values = new() { [7] = "ok" } });
        // Locate the known string record without depending on the enclosing ordinary object layout.
        int stringHeaderOffset = bytes.AsSpan().LastIndexOf(new byte[] { 5, 0, 0, 0, (byte)'o', (byte)'k' });
        Assert.True(stringHeaderOffset >= 0);
        WireBytes.WriteInt32LittleEndian(bytes.AsSpan(stringHeaderOffset), 32);
        DictionaryStringReadBoundary target = null!;
        Exception? ordinary = Record.Exception(() => LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.NotNull(ordinary);
        Assert.IsNotType<OverflowException>(ordinary);
        WireBytes.WriteInt32LittleEndian(bytes.AsSpan(stringHeaderOffset), header);
        foreach (var existing in new DictionaryStringReadBoundary?[]
        {
            null,
            new() { Values = new() { [7] = "existing" } },
            new() { Values = new() { [8] = "other" } }
        })
        {
            target = existing!;
            Exception? failure = Record.Exception(() => LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.NotNull(failure);
            Assert.True(failure.GetType() == ordinary.GetType(), failure.ToString());
            if (existing is not null)
            {
                Assert.Same(existing, target);
                Assert.Single(existing.Values);
                Assert.Equal(existing.Values.ContainsKey(7) ? "existing" : "other", existing.Values.Values.Single());
            }
        }
    }

    /// <summary>Checks a packed struct rejects every short logical window before changing caller storage.</summary>
    [Fact]
    public void PackedStructRejectsEveryPrefixBeforeDestinationPublication()
    {
        byte[] backing = LuminPackSerializer.Serialize(new PackedReadBoundary { Tag = 137, Value = 0x123456789ABCDEF });
        for (int length = 0; length < backing.Length; length++)
        {
            var target = new PackedReadBoundary { Tag = 71, Value = 719 };
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
            Assert.Equal((byte)71, target.Tag);
            Assert.Equal(719L, target.Value);
        }
    }
    /// <summary>Keeps complete pair destinations unchanged when either scalar projection sees a short input.</summary>
    [Fact]
    public void PairScalarsRejectEveryPrefixBeforeDestinationPublication()
    {
        var narrow = new KeyValuePair<byte, string>(137, "incoming");
        byte[] backing = LuminPackSerializer.Serialize(narrow);
        string text = new('z', 7);
        for (int length = 0; length < backing.Length; length++)
        {
            var target = new KeyValuePair<byte, string>(71, text);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
            Assert.Equal((byte)71, target.Key);
            Assert.Same(text, target.Value);
        }
        var wide = new KeyValuePair<Guid, string>(Guid.Parse("2ED4AAC7-847C-4BB5-8EC4-E0212F6ABD91"), "incoming");
        backing = LuminPackSerializer.Serialize(wide);
        for (int length = 0; length < backing.Length; length++)
        {
            var target = new KeyValuePair<Guid, string>(Guid.Empty, text);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
            Assert.Equal(Guid.Empty, target.Key);
            Assert.Same(text, target.Value);
        }
    }
    /// <summary>Keeps a scalar destination and cursor unchanged when only part of its storage is readable.</summary>
    [Fact]
    public unsafe void ScalarDestinationIsUnchangedBeforeFailedAdvance()
    {
        byte[] backing = [137, 0, 0, 0];
        fixed (byte* pinned = backing)
        {
            ReadOnlySpan<byte> input = backing.AsSpan(0, 1);
            var reader = new LuminPackReader(ref input);
            int destination = 719;
            Exception? failure = null;
            try { reader.Read(ref destination); }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(719, destination);
            Assert.Equal(0, reader.Position);
        }
    }

    /// <summary>Protects large scalar storage and the 32-bit block-copy destination before an incomplete read.</summary>
    [Fact]
    public void WideScalarDestinationsAreUnchangedOnTruncatedInput()
    {
        CheckWideScalar(137L, 719L);
        CheckWideScalar(137m, 719m);
        CheckWideScalar(Guid.Parse("2ED4AAC7-847C-4BB5-8EC4-E0212F6ABD91"), Guid.Empty);
    }

    /// <summary>Checks every shortened window while keeping its complete backing allocation pinned.</summary>
    /// <typeparam name="T">The unmanaged scalar storage.</typeparam>
    /// <param name="source">The bytes present beyond the shortened input window.</param>
    /// <param name="original">The destination value that must survive rejection.</param>
    private static unsafe void CheckWideScalar<T>(T source, T original) where T : unmanaged
    {
        byte[] backing = MemoryMarshal.AsBytes(new[] { source }.AsSpan()).ToArray();
        fixed (byte* pinned = backing)
        {
            for (int length = 0; length < backing.Length; length++)
            {
                ReadOnlySpan<byte> input = backing.AsSpan(0, length);
                var reader = new LuminPackReader(ref input);
                T destination = original;
                Exception? failure = null;
                try { reader.Read(ref destination); }
                catch (Exception error) { failure = error; }
                Assert.NotNull(failure);
                Assert.Equal(original, destination);
                Assert.Equal(0, reader.Position);
            }
        }
    }

    /// <summary>Validates each complete fixed field before assigning an existing class member.</summary>
    /// <param name="length">The shortened record length including the object header.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void SingleFieldIsUnchangedOnTruncatedInput(int length)
    {
        byte[] backing = LuminPackSerializer.Serialize(new ReaderPreaccessScalar { Number = 137 });
        var target = new ReaderPreaccessScalar { Number = 719 };
        var original = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
        Assert.Same(original, target);
        Assert.Equal(719, target.Number);
    }

    /// <summary>Keeps every member of an address-proof fallback batch intact until its full input is readable.</summary>
    /// <param name="length">The shortened record length including the object header.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(12)]
    public void NonadjacentBatchIsUnchangedOnTruncatedInput(int length)
    {
        byte[] backing = LuminPackSerializer.Serialize(new ReaderPreaccessGap { Number = 137, Count = 271 });
        var target = new ReaderPreaccessGap { Number = 719, Count = 981 };
        var original = target;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
        Assert.Same(original, target);
        Assert.Equal(719, target.Number);
        Assert.Equal(981, target.Count);
    }

    /// <summary>Keeps an existing nullable value until its complete unmanaged payload can be read.</summary>
    [Fact]
    public void NullableIsUnchangedOnTruncatedInput()
    {
        int? source = 137;
        byte[] backing = LuminPackSerializer.Serialize(source);
        int? target = 719;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, 2), ref target));
        Assert.Equal(719, target);
    }

    /// <summary>Validates a complete non-bulk Union field batch before changing the existing case.</summary>
    [Fact]
    public void UnionBatchIsUnchangedOnTruncatedInput()
    {
        ReaderPreaccessUnion source = new ReaderPreaccessCase { Number = 137, Count = 271 };
        byte[] backing = LuminPackSerializer.Serialize(source);
        for (int length = 1; length < backing.Length; length++)
        {
            ReaderPreaccessUnion target = new ReaderPreaccessCase { Number = 719, Count = 981 };
            var original = target;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(backing.AsSpan(0, length), ref target));
            Assert.Same(original, target);
            var retained = Assert.IsType<ReaderPreaccessCase>(target);
            Assert.Equal(719, retained.Number);
            Assert.Equal(981, retained.Count);
        }
    }
}

/// <summary>Exercises fresh, matched-slot and staged dictionary string reads under the untrusted-input policy.</summary>
[LuminPackable]
[LuminPackOption(UntrustedData = true, MaxInputBytes = 1024, MaxCollectionLength = 4, MaxStringLength = 16)]
public partial class DictionaryStringReadBoundary
{
    public Dictionary<int, string?> Values = new();
}

/// <summary>Provides one fixed field whose read cannot be protected by another member's header.</summary>
[LuminPackable]
public sealed class ReaderPreaccessScalar
{
    public int Number;
}

/// <summary>Forces the adjacent-field proof to retain the architecture-aware field-wise fallback.</summary>
[LuminPackable, StructLayout(LayoutKind.Explicit)]
public sealed class ReaderPreaccessGap
{
    [FieldOffset(0)] public int Number;
    [FieldOffset(8)] public long Count;
}

/// <summary>Exercises the Union payload's non-bulk field-batch read.</summary>
[LuminPackable, LuminPackUnion(1, typeof(ReaderPreaccessCase))]
public abstract partial class ReaderPreaccessUnion;

/// <summary>Provides two fixed members read under the original Union frame.</summary>
[LuminPackable]
public sealed partial class ReaderPreaccessCase : ReaderPreaccessUnion
{
    public int Number;
    public long Count;
}

/// <summary>Provides a packed scalar whose native padding must not weaken input range validation.</summary>
[LuminPackable, LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]
public struct PackedReadBoundary
{
    /// <summary>The leading semantic byte.</summary>
    public byte Tag;
    /// <summary>The aligned semantic integer.</summary>
    public long Value;
}
