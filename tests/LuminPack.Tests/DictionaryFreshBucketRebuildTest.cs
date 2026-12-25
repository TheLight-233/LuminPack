using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Preserves dictionary hash, equality and GC behavior while rebuilding fresh entries.</summary>
public class DictionaryFreshBucketRebuildTest
{
    /// <summary>Preserves direct and reduced integer hashes through fresh publication, removal and growth.</summary>
    [Fact]
    public void FreshIntegerTextEntriesKeepHashLinks()
    {
        foreach (int[] keys in new[] { new[] { 4, 0, 5, 1, 3, 2 }, new[] { 0, 1, 7, 8, -1, int.MinValue, int.MaxValue } })
        {
            var source = keys.ToDictionary(key => key, key => key == 0 ? null : "value-" + key);
            var bytes = LuminPackSerializer.Serialize(source);
            Dictionary<int, string?>? copy = null;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref copy));
            Assert.NotNull(copy);
            Assert.Equal(source.ToArray(), copy.ToArray());
            foreach (int key in keys)
                Assert.Equal(source[key], copy[key]);
            Assert.True(copy.Remove(0));
            copy.Add(0, "again");
            for (int key = 10; key < 100; key++)
                copy[key] = "grow";
            Assert.Equal("again", copy[0]);
        }
        var unsigned = new Dictionary<uint, string> { [1] = "one", [uint.MaxValue] = "max", [0] = "zero" };
        Dictionary<uint, string>? result = null;
        LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(unsigned), ref result);
        Assert.NotNull(result);
        Assert.Equal(unsigned.ToArray(), result.ToArray());
        Assert.Equal("max", result[uint.MaxValue]);
    }

    /// <summary>Leaves the fresh target unpublished for duplicate keys and a truncated value after a duplicate.</summary>
    [Fact]
    public void FailedIntegerTextRecordsPublishNoDictionary()
    {
        var source = new Dictionary<int, string> { [2] = "aaaa", [1] = "bbbb", [0] = "cccc" };
        byte[] bytes = LuminPackSerializer.Serialize(source);
        int stride = (bytes.Length - sizeof(int)) / 3;
        bytes.AsSpan(sizeof(int), sizeof(int)).CopyTo(bytes.AsSpan(sizeof(int) + stride));
        Dictionary<int, string>? target = null;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Null(target);
        var truncated = Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
        // The 64-bit entry view reads every record before rebuilding buckets, so the missing byte wins.
        // The 32-bit fallback adds each record as it is read and reports the duplicate key first.
        if (global::LuminPack.Code.LuminPackMarshal.CanPopulateDictionaryEntries<int, string>())
            Assert.IsNotType<ArgumentException>(truncated);
        else
            Assert.IsType<ArgumentException>(truncated);
        Assert.Null(target);
        var complete = LuminPackSerializer.Serialize(source);
        var missing = Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(complete.AsSpan(0, complete.Length - 1), ref target));
        Assert.IsNotType<ArgumentException>(missing);
        Assert.Null(target);
    }

    /// <summary>Retains colliding value keys through compacting GC and the long-chain Add fallback.</summary>
    /// <param name="count">The number of distinct keys sharing one hash code.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(104)]
    public void CollidingValueKeysRetainLookupAndMutationBehavior(int count)
    {
        var source = Enumerable.Range(0, count).ToDictionary(index => new CollisionKey { Value = index }, index => index * 7);
        byte[] payload = LuminPackSerializer.Serialize(source);
        try
        {
            CollisionKey.BeforeHash = CompactHeap;
            var copy = global::LuminPackUnitTest.ConcreteReads.Read<Dictionary<CollisionKey, int>>(payload, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Dictionary<CollisionKey, int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
            CollisionKey.BeforeHash = null;
            Assert.Equal(source.ToArray(), copy.ToArray());
            foreach (var pair in source) Assert.Equal(pair.Value, copy[pair.Key]);
            copy.Add(new CollisionKey { Value = count }, 701);
            Assert.Equal(701, copy[new CollisionKey { Value = count }]);
            Assert.True(copy.Remove(new CollisionKey { Value = count }));
            Assert.Equal(payload, LuminPackSerializer.Serialize(copy));
        }
        finally { CollisionKey.BeforeHash = null; }
    }

    /// <summary>Rejects equal struct keys instead of publishing a dictionary with duplicate entries.</summary>
    [Fact]
    public void EqualValueKeysStillRejectDuplicateInput()
    {
        var source = new Dictionary<CollisionKey, int>
        {
            [new CollisionKey { Value = 11 }] = 71,
            [new CollisionKey { Value = 23 }] = 73
        };
        byte[] payload = LuminPackSerializer.Serialize(source);
        Assert.Equal(20, payload.Length);
        payload.AsSpan(4, 4).CopyTo(payload.AsSpan(12, 4));
        Assert.Throws<ArgumentException>(() => global::LuminPackUnitTest.ConcreteReads.Read<Dictionary<CollisionKey, int>>(payload, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Dictionary<CollisionKey, int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Retains reference-key equality and managed entry roots during hash callbacks.</summary>
    [Fact]
    public void CollidingReferenceKeysSurviveCompactingCollection()
    {
        var source = Enumerable.Range(0, 32).ToDictionary(index => new ReferenceKey { Value = index }, index => index * 11);
        byte[] payload = LuminPackSerializer.Serialize(source);
        try
        {
            ReferenceKey.BeforeHash = CompactHeap;
            var copy = global::LuminPackUnitTest.ConcreteReads.Read<Dictionary<ReferenceKey, int>>(payload, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Dictionary<ReferenceKey, int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));
            ReferenceKey.BeforeHash = null;
            Assert.Equal(source.Select(pair => (pair.Key.Value, pair.Value)), copy.Select(pair => (pair.Key.Value, pair.Value)));
            foreach (var pair in source) Assert.Equal(pair.Value, copy[new ReferenceKey { Value = pair.Key.Value }]);
            Assert.Equal(payload, LuminPackSerializer.Serialize(copy));
        }
        finally { ReferenceKey.BeforeHash = null; }
    }

    /// <summary>Preserves the public dictionary null-key failure when a fresh key formatter returns null.</summary>
    [Fact]
    public void NullReferenceKeyStillFails()
    {
        byte[] payload = [1, 0, 0, 0, 255, 17, 0, 0, 0];
        Assert.Throws<ArgumentNullException>(() => global::LuminPackUnitTest.ConcreteReads.Read<Dictionary<ReferenceKey, int>>(payload, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref Dictionary<ReferenceKey, int> concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Collects while the bucket builder holds managed interior references into its entry array.</summary>
    private static void CompactHeap()
    {
        CollisionKey.BeforeHash = null;
        ReferenceKey.BeforeHash = null;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>Provides raw value storage with caller-defined hashing and equality.</summary>
    [LuminPackable]
    public partial struct CollisionKey : IEquatable<CollisionKey>
    {
        public int Value;
        public static Action? BeforeHash { get; set; }

        /// <summary>Creates collisions without treating distinct values as equal.</summary>
        /// <returns>The deliberately shared hash code.</returns>
        public override int GetHashCode()
        {
            BeforeHash?.Invoke();
            return 7;
        }

        /// <summary>Compares the serialized identity of two value keys.</summary>
        /// <param name="other">The key to compare.</param>
        /// <returns>Whether both keys have the same identity.</returns>
        public bool Equals(CollisionKey other) => Value == other.Value;

        /// <summary>Compares a boxed key using the same value equality.</summary>
        /// <param name="obj">The possible key.</param>
        /// <returns>Whether the object is an equal key.</returns>
        public override bool Equals(object? obj) => obj is CollisionKey other && Equals(other);
    }

    /// <summary>Provides reference keys whose hash callback can relocate the containing entry array.</summary>
    [LuminPackable]
    public sealed partial class ReferenceKey : IEquatable<ReferenceKey>
    {
        public int Value;
        public static Action? BeforeHash { get; set; }

        /// <summary>Creates collisions while allowing a controlled GC callback.</summary>
        /// <returns>The deliberately shared hash code.</returns>
        public override int GetHashCode()
        {
            BeforeHash?.Invoke();
            return 7;
        }

        /// <summary>Compares serialized identities rather than object references.</summary>
        /// <param name="other">The key to compare.</param>
        /// <returns>Whether both keys have the same identity.</returns>
        public bool Equals(ReferenceKey? other) => other is not null && Value == other.Value;

        /// <summary>Compares an object using the typed key contract.</summary>
        /// <param name="obj">The possible key.</param>
        /// <returns>Whether the object is an equal key.</returns>
        public override bool Equals(object? obj) => obj is ReferenceKey other && Equals(other);
    }
}
