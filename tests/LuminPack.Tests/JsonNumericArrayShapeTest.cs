#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Text;
using LuminPack;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks scalar token selection after a contiguous numeric run falls back.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonNumericArrayShapeTest
{
    /// <summary>An unexpected opener cannot supply a scalar from the next nesting level.</summary>
    /// <param name="json">A numeric array with an extra container or missing closing bracket.</param>
    [Theory]
    [InlineData("[1,[2]")]
    [InlineData("[1,[2],3]")]
    [InlineData("[1,{\"x\":2}]")]
    public void SelectedContainersCannotBecomeNumericElements(string json)
    {
        byte[] input = Encoding.UTF8.GetBytes(json);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<double[], StrictUtf8>(input));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<float[], StrictUtf8>(input));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<decimal[], StrictUtf8>(input));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<double>, StrictUtf8>(input));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<List<int>, StrictUtf8>(input));
    }

    /// <summary>Only the completed prefix can update a reused numeric destination.</summary>
    [Fact]
    public void ReusedSlotsDoNotConsumeAnInnerNumber()
    {
        byte[] input = "[1,[2],3]"u8.ToArray();
        double[] original = [7, 8, 9];
        double[] target = original;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<double[], StrictUtf8>(input, ref target));
        Assert.Same(original, target);
        Assert.Equal(new[] { 1.0, 8.0, 9.0 }, target);

        Memory<float> slice = new float[] { 7, 8, 9 };
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<Memory<float>, StrictUtf8>(input, ref slice));
        Assert.Equal(new[] { 1f, 8f, 9f }, slice.ToArray());
    }
}
#endif
