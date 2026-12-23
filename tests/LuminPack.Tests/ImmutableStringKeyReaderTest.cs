#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises both publication policies of the checked string-key immutable map reader.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableStringKeyReaderTest
{
    /// <summary>Accepts non-hash order, null values and both binary string encodings without touching a prior map.</summary>
    /// <param name="count">The number of decoded entries.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(255)]
    [InlineData(4097)]
    public void UnorderedEntriesCreateDefaultMaps(int count)
    {
        var entries = Enumerable.Range(0, count).Select(i => new KeyValuePair<string, MapItem?>(
            "name-" + i, i % 7 == 2 ? null : new MapItem { Id = i })).OrderByDescending(p => p.Key.GetHashCode()).ToArray();
        Check<LuminPackUtf16LengthOptions>(entries);
        Check<LuminPackUtf8LengthOptions>(entries);

        static void Check<TOptions>(KeyValuePair<string, MapItem?>[] entries) where TOptions : struct, ILuminPackOptions
        {
            var wire = LuminPackSerializer.Serialize<KeyValuePair<string, MapItem?>[], TOptions>(entries);
            var original = ImmutableDictionary.Create<string, MapItem?>(StringComparer.OrdinalIgnoreCase).Add("old", new MapItem { Id = 97 });
            var concrete = original;
            IImmutableDictionary<string, MapItem?> view = original;
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableDictionary<string, MapItem?>, TOptions>(wire, ref concrete));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<IImmutableDictionary<string, MapItem?>, TOptions>(wire, ref view));
            Assert.Same(EqualityComparer<string>.Default, concrete.KeyComparer);
            Assert.Same(EqualityComparer<string>.Default, Assert.IsType<ImmutableDictionary<string, MapItem?>>(view).KeyComparer);
            Assert.Equal(entries.Length, view.Count);
            Assert.Equal(entries.Length, concrete.Count);
            foreach (var pair in entries)
            {
                Assert.Equal(pair.Value?.Id, view[pair.Key]?.Id);
                Assert.Equal(pair.Value?.Id, concrete[pair.Key]?.Id);
            }
            Assert.Equal(97, original["old"]!.Id);
        }
    }

    /// <summary>Checks duplicate and null key failures occur at the original value callback boundary.</summary>
    /// <param name="useNull">Whether the failing key is null instead of a duplicate.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidKeyStopsAtTheOriginalBoundary(bool useNull)
    {
        string[] keys = new[] { "a", "b", "c", "d" }.OrderByDescending(key => key.GetHashCode()).ToArray();
        keys[2] = useNull ? null! : keys[0];
        var wire = LuminPackSerializer.Serialize(keys.Select((key, i) =>
            new KeyValuePair<string, MapItem>(key, new MapItem { Id = i })).ToArray());
        var original = ImmutableDictionary<string, MapItem>.Empty.Add("original", new MapItem { Id = 42 });
        IImmutableDictionary<string, MapItem> view = original;
        var concrete = original;
        var decoded = new List<int>();
        MapItem.AfterRead = item => decoded.Add(item.Id);
        try
        {
            Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref view));
            Assert.Equal(new[] { 0, 1, 2 }, decoded);
            Assert.Same(original, view);
            decoded.Clear();
            Assert.ThrowsAny<ArgumentException>(() => LuminPackSerializer.Deserialize(wire, ref concrete));
            Assert.Equal(new[] { 0, 1, 2, 3 }, decoded);
            Assert.Same(original, concrete);
        }
        finally
        {
            MapItem.AfterRead = null;
        }
    }

    /// <summary>Nested reads get independent leases and neither a callback failure nor a truncated suffix publishes a map.</summary>
    [Fact]
    public void ReentrantReadsAndFailuresKeepPrivateStaging()
    {
        var map = Enumerable.Range(0, 32).ToImmutableDictionary(i => "key-" + i, i => new MapItem { Id = i });
        var wire = LuminPackSerializer.Serialize(map);
        IImmutableDictionary<string, MapItem> view = map;
        IImmutableDictionary<string, MapItem>? nested = null;
        MapItem.AfterRead = _ =>
        {
            MapItem.AfterRead = null;
            LuminPackSerializer.Deserialize(wire, ref nested);
        };
        try
        {
            LuminPackSerializer.Deserialize(wire, ref view);
            Assert.NotSame(nested, view);
            foreach (var pair in map)
            {
                Assert.Equal(pair.Value.Id, view[pair.Key].Id);
                Assert.Equal(pair.Value.Id, nested![pair.Key].Id);
                Assert.NotSame(pair.Value, view[pair.Key]);
            }
            var prior = view;
            MapItem.AfterRead = _ => throw new InvalidOperationException("Formatter failure.");
            Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Deserialize(wire, ref view));
            Assert.Same(prior, view);
            MapItem.AfterRead = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref view));
            Assert.Same(prior, view);
        }
        finally
        {
            MapItem.AfterRead = null;
        }
    }

    /// <summary>A value whose callback exposes insertion timing.</summary>
    [LuminPackable]
    public sealed class MapItem
    {
        [ThreadStatic]
        internal static Action<MapItem>? AfterRead;

        /// <summary>The value identifier.</summary>
        public int Id;

        /// <summary>Records completion or starts another read.</summary>
        [LuminPackOnDeserialized]
        public void OnRead() => AfterRead?.Invoke(this);
    }
}
#endif
