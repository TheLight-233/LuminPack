#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks single-pass strict array reads and the boundaries that still require lookahead.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonFreshArrayReadTest
{
    /// <summary>Checks growth, nested arrays, unknown properties, escaped names and null slots.</summary>
    [Fact]
    public void NewArrayPublishesOnlyAfterTheMatchingEnd()
    {
        const string record = "{\"N\\u0061me\":\"\\u00e9\",\"Values\":[1,2,3],\"Kind\":2,\"Extra\":[{\"X\":[1]}]}";
        string json = "[" + string.Join(",", Enumerable.Repeat(record, 129)) + ",null]";
        var bytes = Encoding.UTF8.GetBytes(json);
        PlainJsonRow[]? rows = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.DeserializeJson<PlainJsonRow[], StrictUtf8>(bytes, ref rows));
        Assert.Equal(130, rows!.Length);
        Assert.Null(rows[129]);
        Assert.All(rows.Take(129), item =>
        {
            Assert.Equal("\u00e9", item.Name);
            Assert.Equal(new int[] { 1, 2, 3 }, item.Values);
            Assert.Equal(DayOfWeek.Tuesday, item.Kind);
        });
        rows = null;
        LuminPackSerializer.DeserializeJson(json, ref rows);
        Assert.Equal(130, rows!.Length);
        Assert.Null(rows[129]);
        rows = null;
        LuminPackSerializer.DeserializeJson("[]", ref rows);
        Assert.Empty(rows!);
    }

    /// <summary>Failures cannot publish a prefix or mutate a reused record before lookahead succeeds.</summary>
    /// <param name="suffix">The suffix following the first complete record.</param>
    [Theory]
    [InlineData("")]
    [InlineData("}")]
    [InlineData(",]")]
    [InlineData(",{\"Values\":[0,]}]")]
    [InlineData(",{\"Name\":\"\\uD800x\"}]")]
    public void InvalidSuffixDoesNotPublishNewStorage(string suffix)
    {
        const string prefix = "[{\"Name\":\"new\",\"Values\":[2]}";
        byte[] bytes = Encoding.UTF8.GetBytes(prefix + suffix);
        PlainJsonRow[]? target = null;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<PlainJsonRow[], StrictUtf8>(bytes, ref target));
        Assert.Null(target);
        var seed = new PlainJsonRow { Name = "old", Values = [1] };
        PlainJsonRow[] original = [seed];
        target = original;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<PlainJsonRow[], StrictUtf8>(bytes, ref target));
        Assert.Same(original, target);
        Assert.Same(seed, target![0]);
        Assert.Equal("old", seed.Name);
        Assert.Equal(1, seed.Values![0]);
    }

    /// <summary>A lone surrogate can represent a char in untyped lookahead, but cannot become a string.</summary>
    [Fact]
    public void TypedStringFailureCannotPublishAFreshArray()
    {
        PlainJsonRow[]? rows = null;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<PlainJsonRow[], StrictUtf8>(
            "[{\"Name\":\"first\"},{\"Name\":\"\\uD800\"}]"u8, ref rows));
        Assert.Null(rows);
    }

    /// <summary>Matching destination records and their child buffers remain reusable.</summary>
    [Fact]
    public void ExistingArrayKeepsElementIdentity()
    {
        int[] numbers = [1, 2];
        var seed = new PlainJsonRow { Name = "old", Values = numbers };
        PlainJsonRow[] expected = [seed];
        var target = expected;
        LuminPackSerializer.DeserializeJson<PlainJsonRow[], StrictUtf8>("[{\"Name\":\"new\",\"Values\":[3,4]}]"u8, ref target);
        Assert.Same(expected, target);
        Assert.Same(seed, target[0]);
        Assert.Same(numbers, target[0].Values);
        Assert.Equal("new", seed.Name);
        Assert.Equal(new int[] { 3, 4 }, numbers);
    }

    /// <summary>Neither a nested pool rent nor an explicit constructor can run on an invalid strict array prefix.</summary>
    [Fact]
    public void ObservableConstructionWaitsForLookahead()
    {
        const string broken = "[{\"Name\":\"one\"},]";
        PoolRequests = 0;
        ConstructedJsonRow.Calls = 0;
        ObservedJsonRow[]? observed = null;
        ConstructedJsonRow[]? constructed = null;
        JsonRowGroup[]? groups = null;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ObservedJsonRow[], StrictUtf8>(Encoding.UTF8.GetBytes(broken), ref observed));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<ConstructedJsonRow[], StrictUtf8>(Encoding.UTF8.GetBytes(broken), ref constructed));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonRowGroup[], StrictUtf8>(
            "[{\"Rows\":[{\"Name\":\"one\"}]},]"u8, ref groups));
        Assert.Equal(0, PoolRequests);
        Assert.Equal(0, ConstructedJsonRow.Calls);
        Assert.Null(observed);
        Assert.Null(constructed);
        Assert.Null(groups);
        LuminPackSerializer.DeserializeJson<ObservedJsonRow[], StrictUtf8>("[{}]"u8, ref observed);
        LuminPackSerializer.DeserializeJson<ConstructedJsonRow[], StrictUtf8>("[{}]"u8, ref constructed);
        Assert.Equal(1, PoolRequests);
        Assert.Equal(1, ConstructedJsonRow.Calls);
    }

    // Store the observation outside the type so its attributed method alone prevents staging.
    internal static int PoolRequests;

    /// <summary>Only built-in strict grammar and depth combinations enable the fresh strict path.</summary>
    [Fact]
    public void StrictEligibilityDoesNotEnableGeneralStaging()
    {
        Assert.True(LuminPackJsonReader.IsBuiltInStrictJson<StrictUtf8>());
        Assert.True(LuminPackJsonReader.IsBuiltInStrictJson<LuminPackFixedOptions<TestStrictUtf16Token>>());
        Assert.False(LuminPackJsonReader.IsBuiltInStrictJson<LuminPackUtf8LengthOptions>());
        Assert.False(LuminPackJsonReader.CanStageCollection<StrictUtf8>(includeTokens: true));
    }
}

/// <summary>A plain source class whose graph contains only built-in scalar data.</summary>
[LuminPackable, Serializable]
public sealed partial class PlainJsonRow
{
    [System.ComponentModel.Description("Name")]
    public string? Name;
    public int[]? Values;
    public DayOfWeek Kind;

    /// <summary>Provides an ordinary static factory that must never be invoked by the reader.</summary>
    /// <returns>No instance.</returns>
    public static PlainJsonRow Create() => throw new InvalidOperationException();
}

/// <summary>An observable pool rent must keep lookahead before decoding the array.</summary>
[LuminPackable]
public sealed partial class ObservedJsonRow
{
    public string? Name;

    /// <summary>Exposes the order of pool requests.</summary>
    /// <returns>A new record for the current request.</returns>
    [LuminPackPoolRent]
    public static ObservedJsonRow Rent()
    {
        JsonFreshArrayReadTest.PoolRequests++;
        return new ObservedJsonRow();
    }
}

/// <summary>A class with observable construction.</summary>
[LuminPackable]
public sealed partial class ConstructedJsonRow
{
    public static int Calls;
    public string? Name;

    /// <summary>Exposes constructor order.</summary>
    public ConstructedJsonRow() => Calls++;
}

/// <summary>Callback eligibility must include nested element contracts.</summary>
[LuminPackable]
public sealed partial class JsonRowGroup
{
    public ObservedJsonRow[]? Rows;
}
#endif
