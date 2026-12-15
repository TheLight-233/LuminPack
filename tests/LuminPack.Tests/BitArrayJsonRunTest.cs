#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks Boolean token runs and the independent JSON bit vector contract.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class BitArrayJsonRunTest
{
    /// <summary>Checks padding boundaries, a long run and both document encodings.</summary>
    [Fact]
    public void LogicalBitsOwnAnIndependentResult()
    {
        foreach (int length in new[] { 0, 1, 7, 8, 9, 15, 16, 31, 32, 33, 63, 64, 65, 1000, 32769 })
        {
            var random = new Random(length);
            bool[] items = Enumerable.Range(0, length).Select(_ => random.Next(2) == 1).ToArray();
            var bits = new BitArray(items);
            string expected = System.Text.Json.JsonSerializer.Serialize(items);
            Assert.Equal(expected, LuminPackSerializer.SerializeJson(bits));
            Assert.Equal(expected, LuminPackSerializer.SerializeJson<BitArray, LuminPackUtf8LengthOptions>(bits));
            var target = new BitArray(length, true);
            var prior = target;
            Assert.Equal(expected.Length, LuminPackSerializer.DeserializeJson<BitArray, LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(expected), ref target));
            Assert.NotSame(prior, target);
            Assert.Equal(items, target.Cast<bool>());
            Assert.All(prior.Cast<bool>(), static bit => Assert.True(bit));
            LuminPackSerializer.DeserializeJson(expected, ref target);
            Assert.Equal(items, target.Cast<bool>());
            Assert.Equal(items, bits.Cast<bool>());
        }
    }

    /// <summary>Checks the complete prefix and failure state against ordinary scalar writes in odd-addressed windows.</summary>
    [Fact]
    public void ShortWindowsMatchIndividualTokens()
    {
        var bits = new BitArray(new[] { true, true, false, true, false, false, false, true, true, false });
        foreach (bool first in new[] { true, false })
        for (int room = 0; room <= 116; room++)
        {
            Check<LuminPackUtf8LengthOptions>(first, room);
            Check<LuminPackUtf16TokenOptions>(first, room);
        }

        void Check<TOptions>(bool first, int room) where TOptions : struct, ILuminPackOptions
        {
            byte[] baseline = Enumerable.Repeat((byte)0xCA, room + 4).ToArray();
            byte[] actual = baseline.ToArray();
            Assert.Equal(Write<TOptions>(baseline, first, false), Write<TOptions>(actual, first, true));
            Assert.Equal(baseline, actual);
        }

        (int, bool, Type?) Write<TOptions>(byte[] storage, bool first, bool batch) where TOptions : struct, ILuminPackOptions
        {
            Span<byte> span = storage.AsSpan(1, storage.Length - 4);
            var writer = new LuminPackJsonWriter(ref span, new LuminPackWriterOptionalState()) { IsFirstElement = first };
            Type? error = null;
            try
            {
                if (batch)
                    writer.WriteBitArrayItems<TOptions>(bits);
                else
                    for (int i = 0; i < bits.Length; i++)
                        writer.Write<TOptions>(bits[i]);
            }
            catch (Exception failure)
            {
                error = failure.GetType();
            }
            return (writer.Position, writer.IsFirstElement, error);
        }
    }

    /// <summary>Verifies that a failed match leaves the opening array token available to the original reader.</summary>
    [Fact]
    public void FailedAndNoncanonicalRunsPreserveTheOpeningToken()
    {
        const string prefix = "[true,false,false,true,false,false,false,false,true,";
        foreach (string suffix in new[] { "false", "true", "fals]", "faLse]", "true,]", "0]", "true ]", "true}", "truefalse]", "truex]", " true]" })
        {
            Check<LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(prefix + suffix));
            Check<LuminPackUtf16LengthOptions>(Encoding.Unicode.GetBytes(prefix + suffix));
        }
        Check<StrictUtf8>(Encoding.UTF8.GetBytes(prefix + "true]"));
        byte[] data = Encoding.Unicode.GetBytes(prefix + "false]");
        for (int i = 2; i < data.Length; i++)
            Check<LuminPackUtf16LengthOptions>(data[..i]);

        static void Check<TOptions>(byte[] bytes) where TOptions : struct, ILuminPackOptions
        {
            ReadOnlySpan<byte> source = bytes;
            var reader = new LuminPackJsonReader(ref source, null);
            reader.TryConsumeArrayStart<TOptions>();
            int start = reader.Position;
            Assert.False(reader.TryReadBitArray<TOptions>(out var value));
            Assert.Null(value);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(start, reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }
}
#endif
