#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises the exact byte, identity and lifetime requirements of immutable scalar reads.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableScalarPayloadTest
{
    /// <summary>Checks slicing, replacement of a changed input buffer and the retention budget.</summary>
    /// <param name="count">The number of integers in the record.</param>
    /// <param name="shared">Whether a live result is eligible for exact byte reuse.</param>
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(16, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void ListSnapshotIsBoundedAndIndependentOfItsInput(int count, bool shared)
    {
        var source = ImmutableList.CreateRange(Enumerable.Range(0, count));
        byte[] bytes = LuminPackSerializer.Serialize(source);
        var storage = new byte[bytes.Length + 7];
        bytes.CopyTo(storage, 3);
        // Small trees require a repeated sample before a complete byte snapshot is admitted.
        ImmutableList<int> sample = null!;
        LuminPackSerializer.Deserialize(bytes, ref sample);
        ImmutableList<int> first = null!;
        ImmutableList<int> second = null!;
        LuminPackSerializer.Deserialize(bytes, ref first);
        LuminPackSerializer.Deserialize(storage.AsSpan(3, bytes.Length), ref second);
        Assert.Equal(shared, ReferenceEquals(first, second));
        Assert.Equal(source, second);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref second));
        Assert.Equal(source, second);
        foreach (int index in new[] { 0, count / 2, count - 1 })
        {
            BitConverter.GetBytes(~index).CopyTo(bytes, sizeof(int) * (index + 1));
            LuminPackSerializer.Deserialize(bytes, ref second);
            Assert.NotSame(first, second);
            Assert.Equal(~index, second[index]);
            Assert.Equal(index, first[index]);
        }
    }

    /// <summary>Distinguishes payloads with equal admission samples and checks cross-owner result identity.</summary>
    [Fact]
    public void SmallTreeSamplesNeverSupplyTheResult()
    {
        int[] items = [0, 12, 24, 36, 48, 60, 72, 0];
        byte[] wire = LuminPackSerializer.Serialize(items);
        IImmutableList<int> first = null!;
        LuminPackSerializer.Deserialize(wire, ref first);
        ImmutableList<int> second = null!;
        LuminPackSerializer.Deserialize(wire, ref second);
        IImmutableList<int> copy = null!;
        LuminPackSerializer.Deserialize(wire, ref copy);
        Assert.Same(second, copy);
        var changed = (int[])items.Clone();
        changed[4]++;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(changed), ref copy);
        Assert.NotSame(second, copy);
        Assert.Equal(changed, copy);
        Assert.Equal(items, second);

        int[] distinct = Enumerable.Range(30, 8).ToArray();
        byte[] setWire = LuminPackSerializer.Serialize(distinct);
        ImmutableHashSet<int> hash = null!;
        LuminPackSerializer.Deserialize(setWire, ref hash);
        LuminPackSerializer.Deserialize(setWire, ref hash);
        IImmutableSet<int> view = null!;
        LuminPackSerializer.Deserialize(setWire, ref view);
        Assert.Same(hash, view);
        ImmutableSortedSet<int> sorted = null!;
        LuminPackSerializer.Deserialize(setWire, ref sorted);
        LuminPackSerializer.Deserialize(setWire, ref sorted);
        ImmutableSortedSet<int> again = null!;
        LuminPackSerializer.Deserialize(setWire, ref again);
        Assert.Same(sorted, again);
        Assert.Equal(distinct, again);
        setWire[sizeof(int) * 3] ^= 0x40;
        LuminPackSerializer.Deserialize(setWire, ref again);
        Assert.NotSame(sorted, again);
        Assert.Equal(distinct, sorted);
    }

    /// <summary>Checks reverse construction, cross-entry hits, byte limits and failed suffix validation.</summary>
    /// <param name="count">The number of elements in the top-first record.</param>
    /// <param name="retained">Whether the payload is within the stack's retention window.</param>
    [Theory]
    [InlineData(127, false)]
    [InlineData(128, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void StacksCaptureExactlyTheValidatedWindow(int count, bool retained)
    {
        int[] items = Enumerable.Range(1, count).ToArray();
        byte[] wire = LuminPackSerializer.Serialize(items);
        ImmutableStack<int> original = null!;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref original));
        IImmutableStack<int> copy = null!;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref copy));
        Assert.Equal(retained, ReferenceEquals(original, copy));
        Assert.Equal(items, copy);
        Assert.Equal(wire, LuminPackSerializer.Serialize(copy));

        var before = copy;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref copy));
        Assert.Same(before, copy);
        wire[^1] ^= 1;
        ImmutableStack<int> changed = null!;
        LuminPackSerializer.Deserialize(wire, ref changed);
        Assert.NotSame(original, changed);
        Assert.Equal(wire, LuminPackSerializer.Serialize(changed));
        Assert.Equal(items, original);
        wire[^1] ^= 1;
        IImmutableStack<int> replacement = ImmutableStack.Create(-1);
        LuminPackSerializer.Deserialize(wire, ref replacement);
        Assert.Equal(items, replacement);
        Assert.NotSame(original, replacement);
    }

    /// <summary>Checks concrete type discrimination when interfaces and concrete readers see identical bytes.</summary>
    [Fact]
    public void InterfaceResultKeepsItsConcreteType()
    {
        var items = Enumerable.Range(50, 67).ToArray();
        byte[] wire = LuminPackSerializer.Serialize(items);
        ImmutableSortedSet<int> sorted = null!;
        IImmutableSet<int> set = null!;
        IImmutableList<int> list = null!;
        IImmutableQueue<int> queue = null!;
        LuminPackSerializer.Deserialize(wire, ref sorted);
        LuminPackSerializer.Deserialize(wire, ref set);
        Assert.IsType<ImmutableHashSet<int>>(set);
        Assert.Equal(items, set);
        LuminPackSerializer.Deserialize(wire, ref list);
        Assert.Equal(items, list);
        LuminPackSerializer.Deserialize(wire, ref queue);
        Assert.Equal(items, queue);
        ImmutableQueue<int> actual = null!;
        LuminPackSerializer.Deserialize(wire, ref actual);
        Assert.Same(queue, actual);
        Assert.Equal(items, sorted);
    }

    /// <summary>Checks packed pairs, changes in the last value, duplicate keys and failed publication.</summary>
    [Fact]
    public void DictionaryPayloadOmitsPaddingAndPreservesDuplicateChecks()
    {
        var map = Enumerable.Range(0, 37).ToImmutableSortedDictionary(i => i, i => (long)i << 40);
        byte[] wire = LuminPackSerializer.Serialize(map);
        ImmutableSortedDictionary<int, long> sorted = null!;
        IImmutableDictionary<int, long> first = null!;
        ImmutableDictionary<int, long> same = null!;
        LuminPackSerializer.Deserialize(wire, ref sorted);
        LuminPackSerializer.Deserialize(wire, ref first);
        Assert.IsType<ImmutableDictionary<int, long>>(first);
        LuminPackSerializer.Deserialize(wire, ref same);
        Assert.Same(first, same);
        Assert.Equal(map.ToArray(), same.ToArray());
        wire[^1] ^= 1;
        LuminPackSerializer.Deserialize(wire, ref same);
        Assert.NotSame(first, same);
        Assert.NotEqual(first[36], same[36]);
        Assert.Equal(map[36], first[36]);
        Assert.Equal(map[36], sorted[36]);
        IImmutableDictionary<int, long> previous = first;
        Array.Copy(wire, 4, wire, wire.Length - 12, 4);
        Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref previous));
        Assert.Same(first, previous);
    }

    /// <summary>Checks that numerically equal values cannot hide distinct floating-point storage.</summary>
    [Fact]
    public void DifferentFloatingBitsReplaceTheResult()
    {
        var items = new double[64];
        ImmutableList<double> list = null!;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        var original = list;
        items[51] = -0d;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        Assert.NotSame(original, list);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(list[51]));
        items[51] = BitConverter.Int64BitsToDouble(0x7ff8000000000001);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        items[51] = BitConverter.Int64BitsToDouble(0x7ff8000000000002);
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(items), ref list);
        Assert.Equal(0x7ff8000000000002, BitConverter.DoubleToInt64Bits(list[51]));
    }

    /// <summary>Checks that a retained byte snapshot does not keep its result tree alive.</summary>
    [Fact]
    public void PayloadHoldsOnlyAWeakResult()
    {
        var weak = ReadUnrooted();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.TryGetTarget(out _));
    }

    /// <summary>Deserializes a cacheable list outside the collecting stack frame.</summary>
    /// <returns>The only surviving reference to the result.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<ImmutableList<int>> ReadUnrooted()
    {
        byte[] bytes = LuminPackSerializer.Serialize(Enumerable.Range(1, 96).ToArray());
        ImmutableList<int> list = null!;
        LuminPackSerializer.Deserialize(bytes, ref list);
        return new WeakReference<ImmutableList<int>>(list);
    }
}
#endif
