using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks both destinations of a frozen bag snapshot at every vector boundary.</summary>
public sealed class ConcurrentBagSnapshotTest
{
    /// <summary>Compares full lanes, partial lanes and unusual widths with the public snapshot.</summary>
    [Fact]
    public void SnapshotPreservesElementBytesAndWriteBounds()
    {
        Check<byte>();
        Check<ushort>();
        Check<int>();
        Check<long>();
        Check<Guid>();
        Check<Triple>();
    }

    /// <summary>Exposes every byte offset within a 512-bit group, including the scalar cutoff.</summary>
    /// <typeparam name="T">An unmanaged value whose entire representation is meaningful.</typeparam>
    private static void Check<T>() where T : unmanaged
    {
        var items = new T[257];
        new Random(691).NextBytes(MemoryMarshal.AsBytes(items.AsSpan()));
        var bag = new ConcurrentBag<T>();
        for (int length = 0; length <= items.Length; length++)
        {
            if (length != 0)
                bag.Add(items[length - 1]);
            T[] expected = bag.ToArray();
            ReadOnlySpan<byte> payload = MemoryMarshal.AsBytes(expected.AsSpan());
            T[] lease = LuminPackCollectionAccess.RentConcurrentBagSnapshot(bag, out int count, out bool pooled);
            try
            {
                Assert.Equal(length, count);
                Assert.True(payload.SequenceEqual(MemoryMarshal.AsBytes(lease.AsSpan(0, count))));
            }
            finally
            {
                if (pooled)
                    ArrayPool<T>.Shared.Return(lease);
            }

            // Start at a deliberately unaligned address and leave no spare room in the writer.
            byte[] storage = new byte[3 + sizeof(int) + payload.Length + 64];
            storage.AsSpan().Fill(0xA5);
            Span<byte> window = storage.AsSpan(3, sizeof(int) + payload.Length);
            var writer = new LuminPackWriter(ref window);
            if (LuminPackCollectionAccess.TryWriteConcurrentBagRaw(ref writer, bag))
            {
                Assert.Equal(window.Length, writer.Position);
                Assert.Equal(length, BitConverter.ToInt32(window));
                Assert.True(payload.SequenceEqual(window.Slice(sizeof(int))));
                Assert.False(storage.AsSpan(0, 3).ContainsAnyExcept((byte)0xA5));
                Assert.False(storage.AsSpan(3 + window.Length).ContainsAnyExcept((byte)0xA5));
            }
            else
            {
                Assert.Equal(0, writer.Position);
                Assert.False(storage.AsSpan().ContainsAnyExcept((byte)0xA5));
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Triple(byte A, byte B, byte C);
}
