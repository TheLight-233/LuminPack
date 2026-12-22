#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Globalization;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks value lookup, ordered construction and the distinct JSON failure boundaries.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class SortedJsonRefillTest
{
    /// <summary>Checks ordered seeds, reordered keys and array-form entries against the original destination.</summary>
    [Fact]
    public void APositionMissStillFindsTheOldValueByKey()
    {
        var keys = Enumerable.Range(0, 96).Select(i => "key-" + i.ToString("D3", CultureInfo.InvariantCulture)).ToArray();
        var tree = new SortedDictionary<string, string>(keys.ToDictionary(k => k, k => "value-" + k));
        var list = new SortedList<string, string>(tree);
        var treeAlias = tree;
        var listAlias = list;
        var oldValues = list.Values.ToArray();
        string json = LuminPackSerializer.SerializeJson(tree);
        LuminPackSerializer.DeserializeJson(json, ref tree);
        LuminPackSerializer.DeserializeJson(json, ref list);
        for (int i = 0; i < keys.Length; i++)
        {
            Assert.Same(oldValues[i], tree[keys[i]]);
            Assert.Same(oldValues[i], list[keys[i]]);
        }
        const string pairs = "[[\"key-095\",\"value-key-095\"],[\"key-018\",\"new\"],[\"key-001\",\"value-key-001\"]]";
        LuminPackSerializer.DeserializeJson(pairs, ref tree);
        LuminPackSerializer.DeserializeJson(pairs, ref list);
        Assert.Same(treeAlias, tree);
        Assert.Same(listAlias, list);
        Assert.Equal(3, tree.Count);
        Assert.Equal(tree.ToArray(), list.ToArray());
        Assert.Same(oldValues[95], tree[keys[95]]);
        Assert.Same(oldValues[1], list[keys[1]]);
        Assert.Equal("new", list[keys[18]]);
    }

    /// <summary>Existing destinations wait for the final token, then expose the Add prefix on a duplicate.</summary>
    [Fact]
    public void ExistingMapsDoNotClearOnInvalidInput()
    {
        var tree = new SortedDictionary<string, string> { ["old"] = "unchanged" };
        var list = new SortedList<string, string> { ["old"] = "unchanged" };
        const string invalid = "{\"first\":\"one\",\"last\":42}";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref tree));
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(invalid, ref list));
        Assert.Equal("unchanged", Assert.Single(tree).Value);
        Assert.Equal("unchanged", Assert.Single(list).Value);
        string duplicate = "{" + string.Join(",", Enumerable.Range(0, 64).Select(i => $"\"k{i:D2}\":\"v{i}\"")) + ",\"k41\":\"other\"}";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref tree));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson(duplicate, ref list));
        Assert.Equal(64, tree.Count);
        Assert.Equal("v41", tree["k41"]);
        Assert.Equal(tree.ToArray(), list.ToArray());
    }

    /// <summary>A new target stops at the first duplicate before processing a later invalid value.</summary>
    [Fact]
    public void FreshMapsDetectTheFirstFailedAdd()
    {
        const string invalid = "{\"first\":\"one\",\"first\":\"two\",\"later\":42}";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson<SortedDictionary<string, string>>(invalid));
        const string numbers = "[[1,\"a\"],[3,\"c\"],[2,\"b\"],[2,\"other\"],[4,42]]";
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.DeserializeJson<SortedDictionary<int, string>>(numbers));
        var ordered = new SortedDictionary<int, string>(Enumerable.Range(0, 4103).ToDictionary(i => i, i => "v" + i));
        var json = LuminPackSerializer.SerializeJson(ordered);
        var tree = LuminPackSerializer.DeserializeJson<SortedDictionary<int, string>>(json);
        var list = LuminPackSerializer.DeserializeJson<SortedList<int, string>>(json);
        Assert.Equal(ordered.ToArray(), tree.ToArray());
        Assert.Equal(ordered.ToArray(), list.ToArray());
        var priorTree = tree[4033];
        var priorList = list[4033];
        LuminPackSerializer.DeserializeJson(json, ref tree);
        LuminPackSerializer.DeserializeJson(json, ref list);
        Assert.Same(priorTree, tree[4033]);
        Assert.Same(priorList, list[4033]);
    }

    /// <summary>String sets preserve all completed entries when a malformed element follows them.</summary>
    [Fact]
    public void StringsSupportGrowthNullDuplicatesAndFailedSuffixes()
    {
        var words = Enumerable.Range(0, 64).Select(i => "word-" + i.ToString("D3", CultureInfo.InvariantCulture)).ToArray();
        var set = new SortedSet<string>(words);
        var original = set;
        var json = LuminPackSerializer.SerializeJson(set);
        LuminPackSerializer.DeserializeJson(json, ref set);
        Assert.Same(original, set);
        if (Unsafe.SizeOf<IntPtr>() == 8 && LuminTreeStorage.CanRebuildSortedSet(set))
            Assert.Same(words[12], set.ElementAt(12));
        string prefix = json.Substring(0, json.Length - 1);
        LuminPackSerializer.DeserializeJson(prefix + ",\"word-064\",\"word-002\",null]", ref set);
        Assert.Equal(66, set.Count);
        Assert.Null(set.Min);
        Assert.Equal("word-064", set.Max);
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson("[\"c\",\"a\",\"c\",null,42]", ref set));
        Assert.Equal(new string?[] { null, "a", "c" }, set);
        LuminPackSerializer.DeserializeJson(json, ref set);
        LuminPackSerializer.DeserializeJson("[]", ref set);
        Assert.Empty(original);
    }

    /// <summary>Integer set reuse keeps range views live and handles shorter, longer and unordered input.</summary>
    [Fact]
    public void IntegerHintsNeverLimitTheInput()
    {
        var numbers = new SortedSet<int>(Enumerable.Range(0, 128));
        var view = numbers.GetViewBetween(200, 299);
        Assert.Empty(view);
        var incoming = Enumerable.Range(200, 128).ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(incoming), ref numbers);
        Assert.Equal(100, view.Count);
        var growing = incoming.Concat(Enumerable.Range(50, 170)).ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(growing), ref numbers);
        Assert.Equal(Enumerable.Range(50, 278), numbers);
        string prefix = "[" + string.Join(",", incoming);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(prefix + ",?]", ref numbers));
        Assert.Equal(incoming, numbers);
        LuminPackSerializer.DeserializeJson(prefix + ",200,0]", ref numbers);
        Assert.Equal(incoming.Prepend(0), numbers);
        var longs = new SortedSet<long>(incoming.Select(i => (long)i));
        LuminPackSerializer.DeserializeJson(prefix + "]", ref longs);
        Assert.Equal(incoming.Select(i => (long)i), longs);
    }

    /// <summary>Custom comparison remains observable even for an otherwise exact ordered sequence.</summary>
    [Fact]
    public void CustomOrderingStillUsesLookupAndAdd()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var tree = new SortedDictionary<string, string>(comparer) { ["A"] = new string('x', 3) };
        var list = new SortedList<string, string>(tree, comparer);
        var old = tree["A"];
        LuminPackSerializer.DeserializeJson("{\"a\":\"xxx\"}", ref tree);
        LuminPackSerializer.DeserializeJson("{\"a\":\"xxx\"}", ref list);
        Assert.Same(old, tree["A"]);
        Assert.Same(old, list["A"]);
        Assert.Same(comparer, tree.Comparer);
        Assert.Same(comparer, list.Comparer);
        var set = new SortedSet<string>(Enumerable.Range(0, 32).Select(i => "key" + i), comparer);
        LuminPackSerializer.DeserializeJson("[\"Aa\",\"aa\",\"AA\"]", ref set);
        Assert.Equal("Aa", Assert.Single(set));
    }
}
#endif
