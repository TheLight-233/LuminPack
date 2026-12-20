using System.Text;
using LuminPack;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks array traversal, enumerator lifetime and numeric reads on indexed views.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonDomReadTraversalTest
{
    /// <summary>Verifies flat and mixed arrays, error ordering and disposal of an enumerator copy.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnumeratorOrderLifetimeAndErrors(bool utf8)
    {
        using var doc = Parse("[[1,2],3,[],[[4],5],6]", utf8);
        var root = doc.RootElement;
        var items = new List<string>();
        foreach (var item in root.EnumerateArray())
            items.Add(item.ValueKind == LuminJsonValueKind.Array
                ? "[" + item.GetArrayLength() + "]" : item.GetInt32().ToString());
        Assert.Equal(new[] { "[2]", "3", "[0]", "[2]", "6" }, items);
        Assert.Equal(2, root[0][1].GetInt32());
        Assert.Equal(4, root[3][0][0].GetInt32());
        Assert.Equal(2, root[3].GetArrayLength());

        var before = root.EnumerateArray();
        Assert.Throws<InvalidOperationException>(() => before.Current);
        Assert.True(before.MoveNext());
        var copy = before;
        Assert.True(before.MoveNext());
        Assert.Equal(3, before.Current.GetInt32());
        Assert.Equal(2, copy.Current[1].GetInt32());
        while (before.MoveNext()) { }
        Assert.Throws<InvalidOperationException>(() => before.Current);
        Assert.False(before.MoveNext());

        foreach (string invalid in new[] { "{}", "1", "true", "null", "\"a\"" })
        {
            using var value = Parse(invalid, utf8);
            Assert.Throws<InvalidOperationException>(() => value.RootElement.EnumerateArray());
        }
        foreach (string invalid in new[] { "[]", "[1]", "1", "true", "null", "\"a\"" })
        {
            using var value = Parse(invalid, utf8);
            Assert.Throws<InvalidOperationException>(() => value.RootElement.EnumerateObject());
        }
        Assert.Throws<InvalidOperationException>(() => default(LuminJsonElement).EnumerateArray());

        var uninitialized = default(LuminJsonElement.ArrayEnumerator);
        Assert.False(uninitialized.MoveNext());
        Assert.Throws<InvalidOperationException>(() => uninitialized.Current);

        var empty = root[2].EnumerateArray();
        Assert.False(empty.MoveNext());
        Assert.Throws<InvalidOperationException>(() => empty.Current);
        var live = root.EnumerateArray();
        Assert.True(live.MoveNext());
        var exhausted = root[0].EnumerateArray();
        while (exhausted.MoveNext()) { }
        doc.Dispose();
        Assert.Throws<ObjectDisposedException>(() => live.Current);
        Assert.Throws<ObjectDisposedException>(() => live.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => exhausted.MoveNext());
        Assert.Throws<ObjectDisposedException>(() => empty.MoveNext());
        Assert.Throws<InvalidOperationException>(() => exhausted.Current);
    }

    /// <summary>Checks numeric traversal across signed, unsigned, floating and negative-zero values.</summary>
    /// <param name="utf8">Selects the source encoding.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnumeratedNumbersMatchBounds(bool utf8)
    {
        const string json = "[0,-0,1,-1,2147483647,-2147483648,2147483648,-2147483649,4294967295," +
            "9223372036854775807,-9223372036854775808,18446744073709551615,1.25,-0.0,1e2,5e-324,true,null]";
        using var doc = Parse(json, utf8);
        var root = doc.RootElement;
        var integers = new int?[]
        {
            0, 0, 1, -1, int.MaxValue, int.MinValue, null, null, null,
            null, null, null, null, null, null, null, null, null
        };
        var doubles = new[]
        {
            0d, -0d, 1d, -1d, 2147483647d, -2147483648d, 2147483648d, -2147483649d, 4294967295d,
            9223372036854775807d, -9223372036854775808d, 18446744073709551615d, 1.25d, -0d, 100d, double.Epsilon
        };
        int index = 0;
        foreach (var item in root.EnumerateArray())
        {
            if (index < doubles.Length)
            {
                double expected = doubles[index];
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(item.GetDouble()));
                Assert.True(item.TryGetDouble(out double tried));
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(tried));
                if (integers[index] is int expectedInt)
                {
                    Assert.Equal(expectedInt, item.GetInt32());
                    Assert.True(item.TryGetInt32(out int triedInt));
                    Assert.Equal(expectedInt, triedInt);
                }
                else
                {
                    Assert.False(item.TryGetInt32(out _));
                    Assert.Throws<FormatException>(() => item.GetInt32());
                }
            }
            else
            {
                Assert.False(item.TryGetInt32(out _));
                Assert.False(item.TryGetDouble(out _));
                Assert.Throws<InvalidOperationException>(() => item.GetInt32());
                Assert.Throws<InvalidOperationException>(() => item.GetDouble());
            }
            index++;
        }
        Assert.Equal(18, index);
        Assert.Equal(4294967295u, root[8].GetUInt32());
        Assert.Equal(ulong.MaxValue, root[11].GetUInt64());
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(root[1].GetDouble()));
        Assert.Equal(1.25m, root[12].GetDecimal());
        Assert.Equal(100d, root[14].GetDouble());
        Assert.Equal(double.Epsilon, root[15].GetDouble());
    }

    /// <summary>Verifies nested array coordinates and retained elements after disposal.</summary>
    [Fact]
    public void NestedCoordinatesAndDisposal()
    {
        var rings = LuminJsonElement.Parse("[{\"coordinates\":[[[1.5,2.5],[3.5,-4.25]],[[5.5,6.5]]]}]");
        var root = rings[0]["coordinates"];
        double sum = 0;
        int pairs = 0;
        foreach (var ring in root.EnumerateArray())
        {
            foreach (var pair in ring.EnumerateArray())
            {
                pairs++;
                foreach (var coordinate in pair.EnumerateArray())
                    sum += coordinate.GetDouble();
            }
        }
        Assert.Equal(3, pairs);
        Assert.Equal(1.5 + 2.5 + 3.5 - 4.25 + 5.5 + 6.5, sum);
        Assert.Equal(-4.25, root[0][1][1].GetDouble());
        Assert.Equal(2, root[0][0].GetArrayLength());

        var document = LuminJsonDocument.Parse("[1,2.5,-3]"u8);
        var array = document.RootElement;
        var retainedInt = array[0];
        var retainedDouble = array[1];
        var retainedNegative = array[2];
        Assert.Equal(1, retainedInt.GetInt32());
        Assert.Equal(2.5, retainedDouble.GetDouble());
        Assert.Equal(-3, retainedNegative.GetInt32());
        document.Dispose();
        Assert.Throws<ObjectDisposedException>(() => retainedInt.GetInt32());
        Assert.Throws<ObjectDisposedException>(() => retainedDouble.GetDouble());
        Assert.Throws<ObjectDisposedException>(() => retainedNegative.GetInt32());
        Assert.Throws<ObjectDisposedException>(() => retainedInt.TryGetInt32(out _));
        Assert.Throws<ObjectDisposedException>(() => retainedDouble.TryGetDouble(out _));
    }

    /// <summary>Parses the same logical document from either native encoding.</summary>
    /// <param name="json">The source JSON text.</param>
    /// <param name="utf8">Selects UTF-8 bytes when true, otherwise UTF-16 text.</param>
    /// <returns>A new document owner.</returns>
    private static LuminJsonDocument Parse(string json, bool utf8) => utf8
        ? LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(json)) : LuminJsonDocument.Parse(json);
}
