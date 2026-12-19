using System.Globalization;

namespace LuminPackBenchmark;

/// <summary>Supplies identical JSON documents to the paired probe and BenchmarkDotNet.</summary>
internal static class JsonDomFixtures
{
    internal const int Depth = 1024;
    internal const string Small = """{"id":1,"age":41,"name":"Lumin","items":[{"id":3,"tag":"one"},{"id":4,"tag":"two"}],"active":true,"foo":null,"price":1.25}""";
    private const string Title = "\u65e5\u672c\u8a9e";
    private const string EscapedRow = $$"""{"title":"{{Title}}\ud83d\ude00","quoted":"\u0041\uD83D\uDE42\n\"\\\b","escaped\u0020name":"\t"}""";

    internal static readonly string Rows = "[" + string.Join(',', Enumerable.Repeat(Small, 512)) + "]";
    internal static readonly string Integers = "[" + string.Join(',', Enumerable.Range(0, 10000).Select(i => i.ToString(CultureInfo.InvariantCulture))) + "]";
    internal static readonly string Decimals = "[" + string.Join(',', Enumerable.Range(0, 10000).Select(i => FormattableString.Invariant($"{i}.1534e-2"))) + "]";
    internal static readonly string Wide = "{" + string.Join(',', Enumerable.Range(0, 512).Select(i => FormattableString.Invariant($"\"value{i}\":{i}"))) + "}";
    internal static readonly string Escaped = "[" + string.Join(',', Enumerable.Repeat(EscapedRow, 512)) + "]";
}
