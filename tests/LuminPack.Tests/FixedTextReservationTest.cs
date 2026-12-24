#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks fixed destinations whose exact compact payload is smaller than the raw reservation.</summary>
public sealed class FixedTextReservationTest
{
    /// <summary>Uses the captured lengths for compact, wide and null text followed by fixed and variable fields.</summary>
    [Fact]
    public void FitTheActualEncodingAndGuardBothEnds()
    {
        foreach (string? text in new[] { null, "", "v100", "name-1234", "caf\u00E9", "wide-\u4E2D" })
        {
            var value = new TightTextRecord { Number = 11, Text = text, Suffix = "suffix", Values = [1, 3, 5] };
            var expected = LuminPackSerializer.Serialize(value);
            byte[] storage = Enumerable.Repeat((byte)0xA7, expected.Length + 2).ToArray();
            Assert.Equal(expected.Length, Write(value, storage, expected.Length));
            Assert.Equal(expected, storage[1..^1]);
            Assert.Equal(0xA7, storage[0]);
            Assert.Equal(0xA7, storage[^1]);

            Array.Fill(storage, (byte)0xA7);
            Assert.ThrowsAny<Exception>(() => Write(value, storage, expected.Length - 1));
            Assert.Equal(0xA7, storage[0]);
            Assert.Equal(0xA7, storage[^2]);
            Assert.Equal(0xA7, storage[^1]);
        }

        static int Write(TightTextRecord value, byte[] storage, int length)
        {
            var span = storage.AsSpan(1, length);
            var writer = new LuminPackWriter(ref span);
            LuminPackSerializer.Serialize(ref writer, in value);
            return writer.Position;
        }
    }
}

/// <summary>A positional record with consecutive strings and a fixed-width list tail.</summary>
[LuminPackable]
public sealed partial class TightTextRecord
{
    public int Number;
    public string? Text;
    public string? Suffix;
    public List<int>? Values;
}
#endif
