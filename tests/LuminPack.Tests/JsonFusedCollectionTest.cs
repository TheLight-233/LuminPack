using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the fused JSON element and dictionary entry writers and the fused entry reader against the token paths.</summary>
[Collection(nameof(RuntimeStateCollection))]
public class JsonFusedCollectionTest
{
    private static readonly string?[] Strings =
    {
        null, "", "a", "ab", "abc", "abcd", "Title_01_Master", new string('x', 32), new string('y', 33), "quote\"inside", "back\\slash",
        "tab\tline\n", "caf\u00E9", "\u89D2\u8272", "\uD83C\uDF1F", "RECORD_001", "x\u0001y"
    };

    /// <summary>Checks string, int and long arrays and lists write exactly what the unfused enumerable path writes.</summary>
    [Fact]
    public void ElementWritersMatchTheTokenPath()
    {
        for (int length = 0; length <= Strings.Length; length++)
        {
            var strings = Strings.Take(length).ToList();
            string expected = LuminPackSerializer.SerializeJson((IEnumerable<string?>)(strings));
            Assert.Equal(expected, LuminPackSerializer.SerializeJson(strings));
            Assert.Equal(expected, LuminPackSerializer.SerializeJson(strings.ToArray()));
            Assert.Equal(strings, global::LuminPackUnitTest.ConcreteReads.ReadJson<List<string?>>(expected, static (string concreteReadInput, ref List<string?> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        }

        int[] ints = { 0, 1, -1, 9, 10, 9999, 10000, -10000, int.MaxValue, int.MinValue, 123456789 };
        long[] longs = { 0, 7, -7, 99999, 100000, long.MaxValue, long.MinValue, 1234567890123L };
        Assert.Equal(LuminPackSerializer.SerializeJson((IEnumerable<int>)(ints)), LuminPackSerializer.SerializeJson(ints));
        Assert.Equal(LuminPackSerializer.SerializeJson((IEnumerable<int>)(ints)), LuminPackSerializer.SerializeJson(ints.ToList()));
        Assert.Equal(LuminPackSerializer.SerializeJson((IEnumerable<long>)(longs)), LuminPackSerializer.SerializeJson(longs));
        Assert.Equal(LuminPackSerializer.SerializeJson((IEnumerable<long>)(longs)), LuminPackSerializer.SerializeJson(longs.ToList()));
        Assert.Equal(ints, global::LuminPackUnitTest.ConcreteReads.ReadJson<int[]>(LuminPackSerializer.SerializeJson(ints), static (string concreteReadInput, ref int[] concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(longs, global::LuminPackUnitTest.ConcreteReads.ReadJson<List<long>>(LuminPackSerializer.SerializeJson(longs), static (string concreteReadInput, ref List<long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Checks string properties and integer pairs against the scalar JSON token writers.</summary>
    [Fact]
    public void EntryWritersMatchTheTokenPath()
    {
        var byString = new Dictionary<string, long>();
        var byText = new Dictionary<string, string?>();
        for (int index = 0; index < Strings.Length; index++)
            if (Strings[index] is { } key)
            {
                byString[key] = index * 1000003L - 50;
                byText[key] = Strings[(index + 3) % Strings.Length];
            }
        var byInt = Enumerable.Range(-5, 40).ToDictionary(index => index * 977, index => index * 31);
        var byIntLong = byInt.ToDictionary(pair => pair.Key, pair => (long)pair.Value * int.MaxValue);
        var byIntText = byInt.ToDictionary(pair => pair.Key, pair => Strings[Math.Abs(pair.Key) % Strings.Length]);

        CheckProperties(byString, LuminPackSerializer.SerializeJson(byString), value => Number(value));
        Assert.Equal(byString, global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>(LuminPackSerializer.SerializeJson(byString), static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(byString, global::LuminPackUnitTest.ConcreteReads.ReadJson<IDictionary<string, long>>(LuminPackSerializer.SerializeJson(byString), static (string concreteReadInput, ref IDictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        CheckProperties(byText, LuminPackSerializer.SerializeJson(byText), Text);
        Assert.Equal(byText, global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, string?>>(LuminPackSerializer.SerializeJson(byText), static (string concreteReadInput, ref Dictionary<string, string?> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Check(byInt, LuminPackSerializer.SerializeJson(byInt), key => Number(key), value => Number(value));
        Assert.Equal(byInt, global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<int, int>>(LuminPackSerializer.SerializeJson(byInt), static (string concreteReadInput, ref Dictionary<int, int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Check(byIntLong, LuminPackSerializer.SerializeJson(byIntLong), key => Number(key), value => Number(value));
        Assert.Equal(byIntLong, global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<int, long>>(LuminPackSerializer.SerializeJson(byIntLong), static (string concreteReadInput, ref Dictionary<int, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Check(byIntText, LuminPackSerializer.SerializeJson(byIntText), key => Number(key), Text);
        Assert.Equal(byIntText, global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<int, string?>>(LuminPackSerializer.SerializeJson(byIntText), static (string concreteReadInput, ref Dictionary<int, string?> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal("{}", LuminPackSerializer.SerializeJson(new Dictionary<string, int>()));

        static void CheckProperties<TValue>(Dictionary<string, TValue> value, string json, Func<TValue, string> item)
            => Assert.Equal("{" + string.Join(",", value.Select(pair => Text(pair.Key) + ":" + item(pair.Value))) + "}", json);

        // <summary>Compares fused output with pair arrays built from single-value token writes.</summary>
        static void Check<TKey, TValue>(Dictionary<TKey, TValue> value, string json, Func<TKey, string> key, Func<TValue, string> item) where TKey : notnull
            => Assert.Equal("[" + string.Join(",", value.Select(pair => "[" + key(pair.Key) + "," + item(pair.Value) + "]")) + "]", json);

        // <summary>Writes one string through the unfused enumerable path and removes its array brackets.</summary>
        static string Text(string? value)
        {
            string array = LuminPackSerializer.SerializeJson((IEnumerable<string?>)(new[] { value }));
            return array.Substring(1, array.Length - 2);
        }

        // <summary>Writes one integer through the unfused enumerable path and removes its array brackets.</summary>
        static string Number(long value)
        {
            string array = LuminPackSerializer.SerializeJson((IEnumerable<long>)(new[] { value }));
            return array.Substring(1, array.Length - 2);
        }
    }

    /// <summary>Checks trailing entry elements do not allocate scalar strings a second time.</summary>
    [Fact]
    public void CompleteEntryReaderDoesNotReparseStrings()
    {
        foreach (bool escaped in new[] { false, true })
        {
            string key = escaped ? "key\\u0061" : "keya";
            string value = escaped ? "value\\u0062" : "valueb";
            Check<Dictionary<string, int>>("\"" + key + "\",123", static (ReadOnlySpan<byte> input, ref Dictionary<string, int> target) =>
                LuminPackSerializer.DeserializeJson<Dictionary<string, int>, LuminPackUtf8LengthOptions>(input, ref target));
            Check<Dictionary<string, long>>("\"" + key + "\",123", static (ReadOnlySpan<byte> input, ref Dictionary<string, long> target) =>
                LuminPackSerializer.DeserializeJson<Dictionary<string, long>, LuminPackUtf8LengthOptions>(input, ref target));
            Check<Dictionary<string, string>>("\"" + key + "\",\"" + value + "\"", static (ReadOnlySpan<byte> input, ref Dictionary<string, string> target) =>
                LuminPackSerializer.DeserializeJson<Dictionary<string, string>, LuminPackUtf8LengthOptions>(input, ref target));
            Check<Dictionary<int, string>>("123,\"" + value + "\"", static (ReadOnlySpan<byte> input, ref Dictionary<int, string> target) =>
                LuminPackSerializer.DeserializeJson<Dictionary<int, string>, LuminPackUtf8LengthOptions>(input, ref target));
        }

        // <summary>Compares equal result allocations with and without ignored trailing values.</summary>
        static void Check<T>(string entry, ReadJsonBytesInto<T> read)
        {
            byte[] normal = System.Text.Encoding.UTF8.GetBytes("[[" + entry + "]]");
            byte[] extra = System.Text.Encoding.UTF8.GetBytes("[[" + entry + ",0,[],{}]]");
            Measure(normal, read);
            Measure(extra, read);
            // Tiered compilation can charge one sample an isolated allocation. Require the
            // same steady-state byte count in both orders, including escaped strings.
            long[] ordinary = new long[5];
            long[] extended = new long[5];
            for (int index = 0; index < ordinary.Length; index++)
            {
                if ((index & 1) == 0)
                {
                    ordinary[index] = Measure(normal, read);
                    extended[index] = Measure(extra, read);
                }
                else
                {
                    extended[index] = Measure(extra, read);
                    ordinary[index] = Measure(normal, read);
                }
            }
            Array.Sort(ordinary);
            Array.Sort(extended);
            Assert.Equal(ordinary[2], extended[2]);
        }

        // <summary>Warms reusable state and measures only fresh result reads on this thread.</summary>
        static long Measure<T>(byte[] payload, ReadJsonBytesInto<T> read)
        {
            T sink = default!;
            for (int index = 0; index < 512; index++)
            {
                T target = default!;
                read(payload, ref target);
                sink = target;
            }
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 1024; index++)
            {
                T target = default!;
                read(payload, ref target);
                sink = target;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            GC.KeepAlive(sink);
            return allocated;
        }
    }

    /// <summary>Checks the fused reader declines unusual token shapes without consuming input, keeping the token path's results.</summary>
    [Fact]
    public void EntryReaderFallsBackForOtherShapes()
    {
        Assert.Equal(new Dictionary<string, long> { ["k"] = 1, ["x"] = -2 },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>(" [ [ \"k\" , 1 ] ,\n\t[\"x\",-2]\r\n ] ", static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(new Dictionary<string, string?> { ["k"] = null },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, string?>>("[[\"k\",null]]", static (string concreteReadInput, ref Dictionary<string, string?> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(new Dictionary<string, long> { ["a\"b\u00E9"] = 5 },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>("[[\"a\\\"b\\u00e9\",5]]", static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(new Dictionary<string, long> { ["k"] = 0 },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>("[[\"k\"]]", static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(new Dictionary<string, long> { ["k"] = 3 },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>("[[\"k\",3,4]]", static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        // Extra entry elements were classified without being consumed; each drain now skips them.
        Assert.Equal(new Dictionary<string, long> { ["k"] = 3, ["m"] = 5 },
            global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<string, long>>("[[\"k\",3,\"x\",[1,{\"a\":2}]],[\"m\",5]]", static (string concreteReadInput, ref Dictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.Equal(3, global::LuminPackUnitTest.ConcreteReads.ReadJson<System.Collections.Immutable.ImmutableDictionary<string, long>>("[[\"k\",3,4]]", static (string concreteReadInput, ref System.Collections.Immutable.ImmutableDictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget))["k"]);
        Assert.Equal(3, global::LuminPackUnitTest.ConcreteReads.ReadJson<System.Collections.ObjectModel.ReadOnlyDictionary<string, long>>("[[\"k\",3,4]]", static (string concreteReadInput, ref System.Collections.ObjectModel.ReadOnlyDictionary<string, long> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget))["k"]);
        Assert.ThrowsAny<Exception>(() => global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<int, int>>("[[1,3000000000]]", static (string concreteReadInput, ref Dictionary<int, int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
        Assert.ThrowsAny<Exception>(() => global::LuminPackUnitTest.ConcreteReads.ReadJson<Dictionary<int, int>>("[[3000000000,1]]", static (string concreteReadInput, ref Dictionary<int, int> concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
    }

    /// <summary>Checks UTF-16 and strict documents keep their own token paths through the fused API.</summary>
    [Fact]
    public void OtherProfilesKeepTheirPaths()
    {
        var value = new FusedJsonHolder
        {
            Names = new List<string?> { "alpha", null, "\u89D2", "quote\"" },
            Counts = new[] { 1, -2, 3 },
            Map = new Dictionary<string, long> { ["first"] = 1, ["second"] = long.MinValue }
        };
        string utf8 = LuminPackSerializer.SerializeJson(value);
        var utf8Copy = global::LuminPackUnitTest.ConcreteReads.ReadJson<FusedJsonHolder>(utf8, static (string concreteReadInput, ref FusedJsonHolder concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(value.Names, utf8Copy.Names);
        Assert.Equal(value.Counts, utf8Copy.Counts);
        Assert.Equal(value.Map, utf8Copy.Map);

        string utf16 = LuminPackSerializer.SerializeJson<FusedJsonHolder, LuminPackUtf16LengthOptions>((FusedJsonHolder)(value));
        Assert.Equal(utf8, utf16);
        var utf16Copy = global::LuminPackUnitTest.ConcreteReads.ReadJson<FusedJsonHolder>(utf16, static (string concreteReadInput, ref FusedJsonHolder concreteReadTarget) => LuminPackSerializer.DeserializeJson<FusedJsonHolder, LuminPackUtf16LengthOptions>(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(value.Map, utf16Copy.Map);

        var strict = new StrictFusedJsonHolder { Map = value.Map };
        var strictCopy = global::LuminPackUnitTest.ConcreteReads.ReadJson<StrictFusedJsonHolder>(LuminPackSerializer.SerializeJson(strict), static (string concreteReadInput, ref StrictFusedJsonHolder concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));
        Assert.Equal(value.Map, strictCopy.Map);
        Assert.ThrowsAny<Exception>(() => global::LuminPackUnitTest.ConcreteReads.ReadJson<StrictFusedJsonHolder>("{\"Map\":[[\"k\" 1]]}", static (string concreteReadInput, ref StrictFusedJsonHolder concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget)));
    }
}

/// <summary>Holds fused collection shapes for profile checks.</summary>
[LuminPackable]
public partial class FusedJsonHolder
{
    /// <summary>A string list.</summary>
    public List<string?> Names = new();
    /// <summary>An int array.</summary>
    public int[] Counts = Array.Empty<int>();
    /// <summary>A string-keyed dictionary.</summary>
    public Dictionary<string, long> Map = new();
}

/// <summary>Holds a fused dictionary in a strictly validated JSON document.</summary>
[LuminPackable, LuminPackOption(ValidateJsonSyntax = true)]
public partial class StrictFusedJsonHolder
{
    /// <summary>A string-keyed dictionary.</summary>
    public Dictionary<string, long> Map = new();
}
