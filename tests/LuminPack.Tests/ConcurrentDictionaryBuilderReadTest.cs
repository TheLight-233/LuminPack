#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Code;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks fresh concurrent dictionaries filled pair by pair while the pairs are decoded.</summary>
public sealed class ConcurrentDictionaryBuilderReadTest
{
#if NET10_0_OR_GREATER
    /// <summary>Checks the resource and table binding when the runtime moves the dictionary into CoreLib.</summary>
    [Fact]
    public void SupportedRuntimesUseTheUnpublishedBuilder()
    {
        if (System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled &&
            RuntimeInformation.ProcessArchitecture is (Architecture.X64 or Architecture.Arm64) &&
            Environment.Version is { Major: 10 or 11, Minor: 0 } && Type.GetType("Mono.RuntimeStructs") is null)
        {
            Assert.True(LuminPackCollectionAccess.ConcurrentDictionaryDirect<int, int>());
            Assert.True(LuminPackCollectionAccess.ConcurrentDictionaryDirect<string, long>());
        }

        var pairs = Enumerable.Range(0, 256).Select(i => KeyValuePair.Create("item" + (i % 131), (long)i)).ToArray();
        var result = LuminPackCollectionAccess.CreateConcurrentDictionary(pairs, pairs.Length);
        Assert.Equal(131, result.Count);
        for (int i = 0; i < result.Count; i++)
            Assert.Equal((long)i, result["item" + i]);
        Assert.True(result.TryAdd("extra", -1));
        Assert.True(result.TryRemove("item100", out long removed));
        Assert.Equal(100L, removed);
    }
#endif

    /// <summary>Produces the collection constructor's contents for small and large inputs.</summary>
    [Fact]
    public void BuilderMatchesTheCollectionConstructor()
    {
        foreach (int count in new[] { 1, 2, 30, 31, 32, 33, 100, 257, 4096 })
        {
            var pairs = Enumerable.Range(0, count).Select(index => new KeyValuePair<int, string>(index * 7 - 50, "v" + index)).ToArray();
            var expected = new ConcurrentDictionary<int, string>(Environment.ProcessorCount, pairs, null);
            var builder = LuminPackCollectionAccess.BeginConcurrentDictionary<int, string>(count);
            foreach (var pair in pairs)
                builder.Add(pair.Key, pair.Value);
            var actual = builder.Complete();
            // The streaming builder defers stripe growth while unpublished. The public constructor can grow earlier.
            Assert.Equal(expected.OrderBy(pair => pair.Key), actual.OrderBy(pair => pair.Key));
            actual.TryAdd(int.MaxValue, "late");
            Assert.True(actual.TryRemove(pairs[0].Key, out _));
            Assert.Equal(count, actual.Count);

            var strings = Enumerable.Range(0, count).Select(index => new KeyValuePair<string, int>("k" + index, index)).ToArray();
            var expectedStrings = new ConcurrentDictionary<string, int>(Environment.ProcessorCount, strings, null);
            ConcurrentDictionary<string, int>? read = null;
            LuminPackSerializer.Deserialize(LuminPackSerializer.Serialize(expectedStrings), ref read);
            Assert.Equal(expectedStrings.OrderBy(pair => pair.Key, StringComparer.Ordinal), read!.OrderBy(pair => pair.Key, StringComparer.Ordinal));
            Assert.Equal("k" + (count - 1), read.Keys.Single(key => key == "k" + (count - 1)));
        }
    }

    /// <summary>A repeated key keeps its first value and a null key throws.</summary>
    [Fact]
    public void DuplicatesKeepTheFirstValueAndNullKeysThrow()
    {
        foreach (int count in new[] { 4, 64 })
        {
            var builder = LuminPackCollectionAccess.BeginConcurrentDictionary<string, int>(count);
            for (int index = 0; index < count; index++)
                builder.Add("k" + (index % (count / 2)), index);
            var map = builder.Complete();
            Assert.Equal(count / 2, map.Count);
            Assert.Equal(0, map["k0"]);
        }
        Assert.Throws<ArgumentNullException>(() =>
        {
            var builder = LuminPackCollectionAccess.BeginConcurrentDictionary<string, int>(40);
            builder.Add(null!, 1);
        });
    }
}
#endif
