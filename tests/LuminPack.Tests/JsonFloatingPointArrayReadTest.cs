#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks the decimal fast path, rounding fallback and transactional array publication.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonFloatingPointArrayReadTest
{
    /// <summary>Checks midpoint rounding, signed zero, normal limits and subnormal tails in both encodings.</summary>
    [Fact]
    public void StagedValuesHaveTheExactTargetBits()
    {
        const string common = "-0,-0.0,0.000001,0.1,0.123456789012345678,1.5e-7,2E+09,-1.25e00," +
            "3.4028234663852886e38,1.401298464324817e-45,1.000000059604644775390625," +
            "12345678.12345678901,-99999999.99999999999,1.234567890123456789012345,1e-9999";
        const string doubles = common + ",1.7976931348623157e308,-5e-324,2.2250738585072014e-308," +
            "9007199254740993,1.00000000000000011102230246251565404236316680908203125";
        Check<StrictUtf8, double>(Encoding.UTF8, doubles);
        Check<TestStrictUtf16Length, double>(Encoding.Unicode, doubles);
        Check<LuminPackFixedOptions<TestStrictUtf8Token>, float>(Encoding.UTF8, common);
        Check<TestStrictUtf16Token, float>(Encoding.Unicode, common);
        Check<LuminPackUtf8LengthOptions, float>(Encoding.UTF8, common);
        Check<LuminPackUtf16TokenOptions, double>(Encoding.Unicode, doubles);
    }

    /// <summary>Moves the point and the first invalid byte across both overlapping digit windows.</summary>
    [Fact]
    public void LongSignificandsKeepExactBitsAndTokenBoundaries()
    {
        const string digits = "12345078901234567890";
        var numbers = new List<string>();
        for (int length = 15; length <= 20; length++)
        for (int point = 1; point < length; point++)
        {
            string token = digits[..length].Insert(point, ".");
            numbers.AddRange([token, "-" + token, token + "E+17", "-" + token + "e-299", token + "e-330"]);
        }
        numbers.AddRange(["-0.000000000000000", "0.123456789012345678", "-0.00", "9007199254740993.25", "0.005"]);
        string text = string.Join(",", numbers);
        CheckFresh<StrictUtf8, double>(text);
        Check<TestStrictUtf8Token, double>(Encoding.UTF8, text);

        const string valid = "1234567.890123456789";
        foreach (string bad in new[] { "01.2345678901234567", "0.123456789012345.678", "1234567890123456.", "123456789012345.1e+" })
            Decline<StrictUtf8, double>(Encoding.UTF8.GetBytes("[" + bad + "," + text + "]"));
        for (int lane = 0; lane < valid.Length; lane++)
        {
            var input = Encoding.UTF8.GetBytes("[" + valid + "," + text + "]");
            foreach (byte invalid in new byte[] { 0, (byte)'/', (byte)':', 0x80, 0xff })
            {
                input[1 + lane] = invalid;
                Decline<StrictUtf8, double>(input);
            }
        }
    }

    /// <summary>Uses an unaligned nested input to check the private lease and its enclosing cursor.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="T">The target precision.</typeparam>
    /// <param name="encoding">The matching document encoding.</param>
    /// <param name="numbers">Comma-separated finite numbers.</param>
    private static unsafe void Check<TOptions, T>(Encoding encoding, string numbers)
        where TOptions : struct, ILuminPackOptions where T : unmanaged, IFloatingPointIeee754<T>
    {
        T[] expected = numbers.Split(',').Select(token => T.Parse(token, CultureInfo.InvariantCulture)).ToArray();
        byte[] bytes = [0xFF, .. encoding.GetBytes("[[" + numbers + "],17]"), 0xFF];
        fixed (byte* pin = bytes)
        {
            ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            Assert.True(reader.TryRentFloatingPointArray<TOptions, T>(out var values, out int count));
            try
            {
                Assert.Equal(expected.Length, count);
                Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(values.AsSpan(0, count))));
                Assert.Equal(encoding.GetByteCount("[[" + numbers + "]"), reader.Position);
                Assert.Equal(1, reader.Depth);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
                if (default(TOptions).TracksJsonGrammar())
                    Assert.Equal(LuminPackJsonReader.JsonStateAfterValue, reader.GrammarState);
                Assert.True(reader.Read<TOptions>());
                Assert.Equal(17, reader.Read<int, TOptions>());
                reader.ConsumeArrayEnd<TOptions>();
                Assert.Equal(0, reader.Depth);
            }
            finally
            {
                ArrayPool<T>.Shared.Return(values);
            }
        }
    }

    /// <summary>Checks exact owned arrays around the local storage and lease boundaries.</summary>
    [Fact]
    public void FreshArraysContinueAtTheFirstUnstagedNumber()
    {
        string[] tokens = ["-0", "1", "-15.25", "1.23456789123456789e-24", "1234567890123456.123",
            "-1234567890123456789", "1234567890123456789.25", "123456789.0123456789", "-123456789012.3456789"];
        foreach (int size in new[] { 1, 2, 3, 4, 5, 31, 32, 33, 34, 64, 65, 4096, 8192 })
        {
            string numbers = string.Join(",", Enumerable.Range(0, size).Select(i => tokens[i % tokens.Length]));
            CheckFresh<StrictUtf8, double>(numbers);
            CheckFresh<LuminPackFixedOptions<TestStrictUtf8Token>, float>(numbers);
            CheckFresh<LuminPackUtf8LengthOptions, double>(numbers);
        }

        foreach (int size in new[] { 1, 31, 32, 33, 64 })
        {
            string prefix = "[" + string.Concat(Enumerable.Repeat("1.25,", size));
            foreach (string tail in new[] { "", "]", ",0]", "-1.]", "1e+]", "null]", "0.9}", "1.234e9999]" })
                Decline<StrictUtf8, double>(Encoding.UTF8.GetBytes(prefix + tail));
        }
    }

    /// <summary>Checks the exact bits, length and enclosing state of a fresh UTF-8 array.</summary>
    /// <typeparam name="TOptions">The JSON profile.</typeparam>
    /// <typeparam name="T">The target precision.</typeparam>
    /// <param name="numbers">The finite values to read.</param>
    private static unsafe void CheckFresh<TOptions, T>(string numbers)
        where TOptions : struct, ILuminPackOptions where T : unmanaged, IFloatingPointIeee754<T>
    {
        T[] expected = numbers.Split(',').Select(token => T.Parse(token, CultureInfo.InvariantCulture)).ToArray();
        byte[] bytes = Encoding.UTF8.GetBytes(" [[" + numbers + "],17]");
        fixed (byte* pin = bytes)
        {
            ReadOnlySpan<byte> input = bytes.AsSpan(1);
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            Assert.True(reader.TryReadFreshFloatingPointArray<TOptions, T>(out var values));
            Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(values.AsSpan())));
            Assert.Equal(numbers.Length + 3, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
            if (default(TOptions).TracksJsonGrammar())
                Assert.Equal(LuminPackJsonReader.JsonStateAfterValue, reader.GrammarState);
            Assert.True(reader.Read<TOptions>());
            Assert.Equal(17, reader.Read<int, TOptions>());
            reader.ConsumeArrayEnd<TOptions>();
            Assert.Equal(0, reader.Depth);
        }
    }

    /// <summary>Invalid prefixes, malformed tails and unsupported contracts leave the reader intact.</summary>
    [Fact]
    public void FailedLeaseLeavesNoObservablePrefix()
    {
        const string values = "12345678.12345678901,-0.24,1.5,0.125";
        foreach (string bad in new[] { "", "+1", " 1", ".", "-.", "00", "01.0", "-01e2", "1.", "1.e2", "2e", "-3e+", "1E-",
            "1e9999", "NaN", "-Infinity", "null", "true", "\"1\"", "[1]", "{}", "1 2", "1/2", "0x10", "1\0" })
        {
            Decline<StrictUtf8, double>(Encoding.UTF8.GetBytes("[" + bad + "," + values + "]"));
            Decline<TestStrictUtf16Length, float>(Encoding.Unicode.GetBytes("[" + values + "," + bad + "]"));
        }
        byte[] complete = Encoding.UTF8.GetBytes("[" + values + ",-12345678.12345678901e-10]");
        for (int end = 1; end < complete.Length; end++)
            Decline<StrictUtf8, double>(complete.AsSpan(0, end));
        Decline<StrictUtf8, float>(Encoding.UTF8.GetBytes("[3.5e38," + values + "]"));
        Decline<TestStrictUtf16Token, double>(Encoding.Unicode.GetBytes("[" + values + "]").AsSpan()[..^1]);
        Decline<StrictUtf8, decimal>(complete);
        Decline<StrictUtf8, double?>(complete);
        Decline<LuminPackUtf8VarIntOptions, double>(complete);
        Decline<StrictUtf8, double>(Encoding.UTF8.GetBytes("[" + new string('0', 262144) + "]"));
    }

    /// <summary>Checks both returned outputs and the original token, position and grammar state.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="T">The requested precision.</typeparam>
    /// <param name="input">A run that cannot be staged.</param>
    private static unsafe void Decline<TOptions, T>(ReadOnlySpan<byte> input) where TOptions : struct, ILuminPackOptions
    {
        fixed (byte* pin = input)
        {
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            int position = reader.Position;
            byte grammar = reader.GrammarState;
            Assert.False(reader.TryReadFreshFloatingPointArray<TOptions, T>(out var fresh));
            Assert.Null(fresh);
            Assert.Equal(position, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
            Assert.False(reader.TryRentFloatingPointArray<TOptions, T>(out var storage, out int count));
            Assert.Null(storage);
            Assert.Equal(0, count);
            Assert.Equal(position, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }

    /// <summary>Mutable slices keep their storage and immutable arrays compare the sign bit of zero.</summary>
    [Fact]
    public void PublicationRespectsStorageAndSignedZero()
    {
        const string json = "[-0,1.25,2.5,3.75,4.25,5.5,6.25]";
        double[] expected = [-0d, 1.25, 2.5, 3.75, 4.25, 5.5, 6.25];
        double[] storage = new double[expected.Length + 2];
        Memory<double> slice = storage.AsMemory(1, expected.Length);
        LuminPackSerializer.DeserializeJson(json, ref slice);
        Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(storage.AsSpan(1, expected.Length))));
        Assert.Equal(0d, storage[0]);
        Assert.Equal(0d, storage[^1]);
        ImmutableArray<double> immutable = [0d, 1.25, 2.5, 3.75, 4.25, 5.5, 6.25];
        LuminPackSerializer.DeserializeJson(json, ref immutable);
        Assert.True(double.IsNegative(immutable[0]));
        var previous = immutable;
        LuminPackSerializer.DeserializeJson(json, ref immutable);
        Assert.True(previous == immutable);
        float[] target = new float[expected.Length];
        float[] original = target;
        LuminPackSerializer.DeserializeJson<float[], StrictUtf8>(Encoding.UTF8.GetBytes(json), ref target);
        Assert.Same(original, target);
        Assert.True(float.IsNegative(target[0]));
        Assert.Equal(6.25f, target[^1]);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json.Replace("6.25]", "6e+]"), ref target));
        Assert.Same(original, target);
    }
}
#endif
