#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Text;
using LuminPack;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks trusted JSON map staging against streaming property and pair semantics.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableJsonMapTest
{
    /// <summary>Checks equal and resized inputs, escaped names and null values through concrete and interface readers.</summary>
    [Fact]
    public void PropertyMapsRetainOnlyACompleteMatchingResult()
    {
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<LuminPackUtf16TokenOptions>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            var first = Enumerable.Range(0, 53).ToImmutableDictionary(i => "key-" + i, i => i % 5 == 0 ? null : "v-\u4e2d-" + i);
            var json = LuminPackSerializer.SerializeJson(first).Replace("key-", "\\u006bey-");
            var data = encoding.GetBytes(json);
            IImmutableDictionary<string, string?> target = first;
            LuminPackSerializer.DeserializeJson<IImmutableDictionary<string, string?>, TOptions>(data, ref target);
            Assert.Same(first, target);
            string changed = json[..^1] + ",\"key-4\":\"updated\",\"extra\":\"new\"}";
            LuminPackSerializer.DeserializeJson<IImmutableDictionary<string, string?>, TOptions>(encoding.GetBytes(changed), ref target);
            Assert.Equal(54, target.Count);
            Assert.Equal("updated", target["key-4"]);
            Assert.Equal("new", target["extra"]);
            Assert.Equal("v-\u4e2d-4", first["key-4"]);
            var prior = target;
            Assert.ThrowsAny<Exception>(() =>
                LuminPackSerializer.DeserializeJson<IImmutableDictionary<string, string?>, TOptions>(encoding.GetBytes(json[..^1]), ref target));
            Assert.Same(prior, target);
            LuminPackSerializer.DeserializeJson<IImmutableDictionary<string, string?>, TOptions>(encoding.GetBytes("{\"x\":null}"), ref target);
            Assert.Single(target);
            Assert.Null(target["x"]);
        }
    }

    /// <summary>Checks multiple property writes, noncanonical order and the default comparer after replacement.</summary>
    [Fact]
    public void DuplicatePropertiesApplyTheLastValue()
    {
        const string Object = "{\"z\":1,\"a\":2,\"A\":3,\"\\u007a\":4}";
        const string Pairs = "[[\"z\",1],[\"a\",2],[\"A\",3],[\"\\u007a\",4]]";
        var sorted = ImmutableSortedDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);
        var hash = ImmutableDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string json in new[] { Object, Pairs })
        {
            LuminPackSerializer.DeserializeJson(json, ref sorted);
            LuminPackSerializer.DeserializeJson(json, ref hash);
            Assert.Equal(3, hash.Count);
            Assert.Equal(3, sorted.Count);
            Assert.Equal(4, hash["z"]);
            Assert.Equal(4, sorted["z"]);
            Assert.Equal(2, hash["a"]);
            Assert.Equal(3, sorted["A"]);
            Assert.Same(Comparer<string>.Default, sorted.KeyComparer);
            Assert.Same(EqualityComparer<string>.Default, hash.KeyComparer);
        }
        var previous = hash;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<ImmutableDictionary<string, int>, TestStrictUtf8Length>(
            Encoding.UTF8.GetBytes("{\"key\":1,}"), ref hash));
        Assert.Same(previous, hash);
        LuminPackSerializer.DeserializeJson("{}", ref hash);
        Assert.Empty(hash);
    }

    /// <summary>Checks short pairs, ignored extras, repeated integral keys and lease growth.</summary>
    [Fact]
    public void ArrayEntriesKeepMissingValuesAndSkipNestedExtras()
    {
        const string Document = "[[4,\"first\"],[5],[],true,[4,\"last\",[99],{\"v\":2}],[6,null]]";
        var sorted = Enumerable.Range(0, 48).ToImmutableSortedDictionary(i => i, i => (string?)("value-" + i));
        var prior = sorted;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(prior), ref sorted);
        Assert.Same(prior, sorted);
        LuminPackSerializer.DeserializeJson(Document, ref sorted);
        Assert.Equal(new[] { 0, 4, 5, 6 }, sorted.Keys);
        Assert.Null(sorted[0]);
        Assert.Equal("last", sorted[4]);
        Assert.Null(sorted[5]);
        Assert.Null(sorted[6]);

        var many = Enumerable.Range(0, 4097).ToImmutableDictionary(i => i, i => (long)i << 37);
        var wire = LuminPackSerializer.SerializeJson(many);
        var result = ImmutableDictionary<int, long>.Empty;
        LuminPackSerializer.DeserializeJson(wire, ref result);
        Assert.Equal(many.ToArray(), result.ToArray());
        LuminPackSerializer.DeserializeJson("[[5,1],[5,2]]", ref result);
        Assert.Equal(2L, result[5]);
        LuminPackSerializer.DeserializeJson("[]", ref result);
        Assert.Empty(result);
    }

    /// <summary>Validates staging ranges and separates the binary add and JSON assignment policies.</summary>
    [Fact]
    public void FactoriesCheckCountsAndPreserveCollisionSemantics()
    {
        KeyValuePair<long, string>[] pairs = [new(0, "a"), new(0x100000001L, "b"), new(0, "c")];
        Assert.Equal(pairs[0].Key.GetHashCode(), pairs[1].Key.GetHashCode());
        Assert.Equal("c", LuminTreeStorage.CreateJsonImmutableDictionary(pairs, 3)[0]);
        Assert.Equal("b", LuminTreeStorage.CreateJsonImmutableDictionary(pairs, 3)[pairs[1].Key]);
        Assert.Equal("c", LuminTreeStorage.CreateJsonImmutableSortedDictionary(pairs, 3)[0]);
        Assert.ThrowsAny<ArgumentException>(() => LuminTreeStorage.CreateImmutableDictionary(pairs, 3));
        Assert.ThrowsAny<ArgumentException>(() => LuminTreeStorage.CreateImmutableSortedDictionary(pairs, 3));
        Assert.Empty(LuminTreeStorage.CreateJsonImmutableSortedDictionary(pairs, 0));
        Assert.Empty(LuminTreeStorage.CreateJsonImmutableDictionary(pairs, 0));
        Assert.Equal("LuminPackException", Assert.ThrowsAny<Exception>(() => LuminTreeStorage.CreateJsonImmutableDictionary(pairs, -1)).GetType().Name);
        Assert.Equal("LuminPackException", Assert.ThrowsAny<Exception>(() => LuminTreeStorage.CreateJsonImmutableSortedDictionary(pairs, 4)).GetType().Name);
    }
}
#endif
