#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that binary set reads refill an existing default-comparer hash set in place.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class HashSetRefillReuseTest
{
    /// <summary>Checks unsigned reciprocal remainders for array lengths and lock stripes.</summary>
    [Fact]
    public void BucketRemaindersMatchUnsignedDivision()
    {
        var random = new Random(173);
        foreach (uint divisor in new uint[] { 1, 2, 3, 4, 7, 8, 11, 17, 31, 32, 257, 293, 4096, 4861, 65537, int.MaxValue })
        {
            ulong multiplier = LuminPackMarshal.GetFastModMultiplier(divisor);
            foreach (uint value in new uint[] { 0u, 1u, divisor - 1, divisor, divisor + 1, int.MaxValue, 1u << 31, uint.MaxValue })
                Assert.Equal(value % divisor, LuminPackMarshal.FastMod(value, divisor, multiplier));
            for (int i = 0; i < 1024; i++)
            {
                uint value = (uint)random.NextInt64(1L << 32);
                Assert.Equal(value % divisor, LuminPackMarshal.FastMod(value, divisor, multiplier));
            }
        }
    }

    /// <summary>Checks vector and scalar tails, failed comparisons and duplicate input in the retained set path.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(19)]
    [InlineData(73)]
    public void DenseIntegerReuseRequiresEverySlotInOrder(int count)
    {
        var target = new HashSet<int>(Enumerable.Range(0, count).Select(i => unchecked(int.MinValue + 17 * i)));
        if (!LuminPackMarshal.TryGetHashSetTraversal(target, out _))
            return;
        var original = target.ToArray();
        var wire = LuminPackSerializer.Serialize(original);
        var previous = target.GetEnumerator();
        for (int index = 0; index < count; index++)
        {
            int address = (index + 1) * sizeof(int);
            wire[address] ^= 1;
            Probe(false);
            wire[address] ^= 1;
        }
        Assert.True(previous.MoveNext());
        Assert.Equal(original, target.ToArray());
        Probe(true);
        Assert.Throws<InvalidOperationException>(() => previous.MoveNext());
        Assert.Equal(original, target.ToArray());

        original[^1] = original[0];
        wire = LuminPackSerializer.Serialize(original);
        var alias = target;
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Same(alias, target);
        Assert.Equal(original[..^1], target!.ToArray());

        void Probe(bool match)
        {
            ReadOnlySpan<byte> input = wire.AsSpan(sizeof(int));
            var reader = new LuminPackReader(ref input);
            Assert.Equal(match, LuminPackMarshal.TryRetainIntegerSet(ref reader, target, count));
            Assert.Equal(match ? input.Length : 0, reader.Position);
        }
    }

    /// <summary>Replays a collision at each position of a group without losing an earlier bucket or adding a duplicate.</summary>
    [Fact]
    public void IntegerBucketGroupsFallBackInWireOrder()
    {
        for (int length = 4; length <= 35; length++)
        {
            var set = new HashSet<uint>(length);
            if (!LuminPackMarshal.TryGetHashSetTraversal(set, out _))
                return;
            uint capacity = (uint)set.EnsureCapacity(length);
            for (int conflict = 1; conflict < length; conflict++)
            {
                foreach (uint delta in new[] { 0u, capacity, 2 * capacity })
                {
                    var values = Enumerable.Range(0, length).Select(i => uint.MaxValue - (uint)i).ToArray();
                    values[conflict] = values[conflict - 1] - delta;
                    var bytes = new byte[1 + length * sizeof(uint)];
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).CopyTo(bytes.AsSpan(1));
                    var input = bytes.AsSpan(1);
                    var reader = new LuminPackReader(ref input);
                    set.Clear();
                    LuminPackMarshal.ReadRawHashSet(ref reader, set, length);
                    Assert.Equal(input.Length, reader.Position);
                    Assert.Equal(values.Distinct(), set.ToArray());
                    foreach (uint value in values)
                        Assert.Contains(value, set);
                    foreach (uint value in values.Distinct())
                        Assert.True(set.Remove(value));
                    Assert.Empty(set);
                }
            }
        }
    }

    /// <summary>Direct bucket publication invalidates earlier enumerators even when storage and count stay the same.</summary>
    [Fact]
    public void SameSizeRefillsInvalidatePriorEnumerators()
    {
        var numbers = new HashSet<int>(Enumerable.Range(0, 64));
        var raw = numbers.GetEnumerator();
        Assert.True(raw.MoveNext());
        var wire = LuminPackSerializer.Serialize(new HashSet<int>(Enumerable.Range(64, 64)));
        LuminPackSerializer.Deserialize(wire, ref numbers);
        Assert.Throws<InvalidOperationException>(() => raw.MoveNext());
        Assert.Equal(Enumerable.Range(64, 64), numbers);

        var initial = Enumerable.Range(0, 64).Select(i => "key-" + i).ToArray();
        var changed = initial.Select(item => item + "-new").ToHashSet();
        var strings = new HashSet<string>(initial);
        var old = strings.GetEnumerator();
        var textWire = LuminPackSerializer.Serialize(changed);
        LuminPackSerializer.Deserialize(textWire, ref strings);
        Assert.Throws<InvalidOperationException>(() => old.MoveNext());
        Assert.Equal(changed.ToArray(), strings.ToArray());

        var mutable = new HashSet<string>(initial);
        ISet<string> set = mutable;
        var beforeSet = mutable.GetEnumerator();
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize((ISet<string>)changed), ref set);
        Assert.Same(mutable, set);
        Assert.Throws<InvalidOperationException>(() => beforeSet.MoveNext());

        IReadOnlySet<string> readOnly = mutable;
        var beforeSame = mutable.GetEnumerator();
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize((IReadOnlySet<string>)changed), ref readOnly);
        Assert.Same(mutable, readOnly);
        Assert.Throws<InvalidOperationException>(() => beforeSame.MoveNext());
    }

    /// <summary>Reuses the exact set, keeps its arrays and replaces the contents.</summary>
    [Fact]
    public void ScalarSetsRefillWithoutAllocation()
    {
        foreach (int count in new[] { 1, 8, 256, 4096 })
        {
            var source = new HashSet<int>(Enumerable.Range(0, count).Select(index => index * 7919));
            byte[] wire = LuminPackSerializer.Serialize(source);
            var target = new HashSet<int>(Enumerable.Range(-count, count));
            var alias = target;
            LuminPackSerializer.Deserialize(wire, ref target);
            LuminPackSerializer.Deserialize(wire, ref target);
            long before = GC.GetAllocatedBytesForCurrentThread();
            LuminPackSerializer.Deserialize(wire, ref target);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Same(alias, target);
            Assert.True(source.SetEquals(target));
            Assert.Equal(count, target.Count);
            Assert.Equal(0, allocated);
        }
    }

    /// <summary>Clears exact mutable and read-only interface destinations while retaining their storage.</summary>
    [Fact]
    public void EmptyInterfaceSetsClearExistingSets()
    {
        var mutableAlias = new HashSet<int> { 1, 2 };
        ISet<int> mutable = mutableAlias;
        int mutableCapacity = mutableAlias.EnsureCapacity(0);
        byte[] mutableWire = LuminPackSerializer.Serialize((ISet<int>)new HashSet<int>());
        Assert.Equal(mutableWire.Length, LuminPackSerializer.Deserialize(mutableWire.AsSpan(), ref mutable));
        Assert.Same(mutableAlias, mutable);
        Assert.Empty(mutableAlias);
        Assert.Equal(mutableCapacity, mutableAlias.EnsureCapacity(0));

        var readOnlyAlias = new HashSet<string> { "old" };
        IReadOnlySet<string> readOnly = readOnlyAlias;
        int readOnlyCapacity = readOnlyAlias.EnsureCapacity(0);
        byte[] readOnlyWire = LuminPackSerializer.Serialize((IReadOnlySet<string>)new HashSet<string>());
        Assert.Equal(readOnlyWire.Length, LuminPackSerializer.Deserialize(readOnlyWire.AsSpan(), ref readOnly));
        Assert.Same(readOnlyAlias, readOnly);
        Assert.Empty(readOnlyAlias);
        Assert.Equal(readOnlyCapacity, readOnlyAlias.EnsureCapacity(0));

        var custom = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "old" };
        readOnly = custom;
        LuminPackSerializer.Deserialize(readOnlyWire.AsSpan(), ref readOnly);
        Assert.NotSame(custom, readOnly);
        Assert.Empty(readOnly);
        Assert.Contains("old", custom);
    }

    /// <summary>Grows a smaller target, refills string and interface targets, and replaces sets with a custom comparer.</summary>
    [Fact]
    public void StringAndInterfaceTargetsKeepSetSemantics()
    {
        var source = new HashSet<string>(Enumerable.Range(0, 300).Select(index => "Item-" + index));
        byte[] wire = LuminPackSerializer.Serialize(source);

        var small = new HashSet<string> { "old" };
        var smallAlias = small;
        LuminPackSerializer.Deserialize(wire, ref small);
        Assert.Same(smallAlias, small);
        Assert.True(source.SetEquals(small));
        Assert.Contains("Item-299", small);
        Assert.DoesNotContain("old", small);

        ISet<string> asInterface = new HashSet<string> { "old" };
        var interfaceAlias = asInterface;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize((ISet<string>)source), ref asInterface);
        Assert.Same(interfaceAlias, asInterface);
        Assert.True(source.SetEquals(asInterface));

        var custom = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "old" };
        var customAlias = custom;
        var mixed = new HashSet<string> { "a", "A" };
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(mixed), ref custom);
        Assert.NotSame(customAlias, custom);
        Assert.Equal(2, custom.Count);
        Assert.Same(EqualityComparer<string>.Default, custom.Comparer);
    }
}
#endif
