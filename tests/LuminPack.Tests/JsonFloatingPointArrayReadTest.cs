#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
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
    private static void Check<TOptions, T>(Encoding encoding, string numbers)
        where TOptions : struct, ILuminPackOptions where T : unmanaged, IFloatingPointIeee754<T>
    {
        T[] expected = numbers.Split(',').Select(token => T.Parse(token, CultureInfo.InvariantCulture)).ToArray();
        byte[] bytes = [0xFF, .. encoding.GetBytes("[[" + numbers + "],17]"), 0xFF];
        using (bytes.AsMemory().Pin())
        {
            ReadOnlySpan<byte> input = bytes.AsSpan(1, bytes.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null!);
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
    private static void CheckFresh<TOptions, T>(string numbers)
        where TOptions : struct, ILuminPackOptions where T : unmanaged, IFloatingPointIeee754<T>
    {
        T[] expected = numbers.Split(',').Select(token => T.Parse(token, CultureInfo.InvariantCulture)).ToArray();
        byte[] bytes = Encoding.UTF8.GetBytes(" [[" + numbers + "],17]");
        using (bytes.AsMemory().Pin())
        {
            ReadOnlySpan<byte> input = bytes.AsSpan(1);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            var original = reader;
            bool staged = reader.TryReadFreshFloatingPointArray<TOptions, T>(out var values);
            Assert.Equal(Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian, staged);
            if (!staged)
            {
                Assert.Null(values);
                Assert.Equal(original.Position, reader.Position);
                Assert.Equal(original.GrammarState, reader.GrammarState);
                Assert.Equal(2, reader.Depth);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
            }

            // Read from the declined cursor on x86 and cross-check the same fallback on fast-path hosts.
            var scalar = staged ? original : reader;
            var fallback = new T[expected.Length];
            for (int i = 0; i < fallback.Length; i++)
                fallback[i] = scalar.Read<T, TOptions>();
            Assert.True(scalar.Read<TOptions>());
            Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(fallback.AsSpan())));
            if (staged)
                Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(values.AsSpan())));
            else
                reader = scalar;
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
            Decline<StrictUtf8, double>(complete.AsMemory(0, end));
        Decline<StrictUtf8, float>(Encoding.UTF8.GetBytes("[3.5e38," + values + "]"));
        Decline<TestStrictUtf16Token, double>(Encoding.Unicode.GetBytes("[" + values + "]").AsMemory()[..^1]);
        Decline<StrictUtf8, decimal>(complete);
        Decline<StrictUtf8, double?>(complete);
        Decline<LuminPackUtf8VarIntOptions, double>(complete);
        Decline<StrictUtf8, double>(Encoding.UTF8.GetBytes("[" + new string('0', 262144) + "]"));
    }

    /// <summary>Checks both returned outputs and the original token, position and grammar state.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <typeparam name="T">The requested precision.</typeparam>
    /// <param name="input">A run that cannot be staged.</param>
    private static void Decline<TOptions, T>(ReadOnlyMemory<byte> input) where TOptions : struct, ILuminPackOptions
    {
        using (input.Pin())
        {
            var span = input.Span;
            var reader = new LuminPackJsonReader(ref span, null!);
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

    /// <summary>Checks the committed row boundary, parent grammar and unused lease slots at every depth transition.</summary>
    [Fact]
    public void FreshRowsStopBeforeTheFirstUnconfirmedSibling()
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian)
            return;

        const string first = "[-0,0.12345678901234567]";
        const string second = "[1.25,-3.125e12,4.5]";
        const string third = "[2.5,3.5,4.5,5.5]";
        foreach (int depth in new[] { 1, 63, 64, 191, 192, 1023 })
        foreach (int capacity in new[] { 1, 2, 4 })
        {
            string prefix = new string('[', depth);
            string suffix = new string(']', depth);
            byte[] data = Encoding.UTF8.GetBytes(" " + prefix + first + "," + second + "," + third +
                ",[ 0.00000000000000000000000000000000001]" + suffix);
            using (data.AsMemory().Pin())
            {
                ReadOnlySpan<byte> input = data.AsSpan(1);
                var reader = new LuminPackJsonReader(ref input, null!);
                for (int i = 0; i <= depth; i++)
                    Assert.True(reader.Read<StrictUtf8>());
                double[] sentinel = [99];
                double[][] rows = Enumerable.Repeat(sentinel, capacity + 2).ToArray();
                int count = reader.ReadFreshFloatingPointRows<StrictUtf8, double[]>(rows.AsSpan(1, capacity));
                Assert.Equal(Math.Min(3, capacity), count);
                Assert.Same(sentinel, rows[0]);
                Assert.Same(sentinel, rows[1 + count]);
                Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(rows[1][0]));
                Assert.Equal(0.12345678901234567, rows[1][1]);
                if (count >= 2)
                    Assert.Equal(new[] { 1.25, -3.125e12, 4.5 }, rows[2]);
                if (count >= 3)
                    Assert.Equal(new[] { 2.5, 3.5, 4.5, 5.5 }, rows[3]);
                int end = depth + first.Length + (count >= 2 ? 1 + second.Length : 0) + (count >= 3 ? 1 + third.Length : 0);
                Assert.Equal(end, reader.Position);
                Assert.Equal(depth, reader.Depth);
                Assert.Equal(LuminPackJsonReader.JsonStateAfterValue, reader.GrammarState);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
                Assert.True(reader.Read<StrictUtf8>());
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
                Assert.Equal(depth + 1, reader.Depth);
            }
        }
    }

    /// <summary>Checks fresh mixed-width rows, growth, precision fallbacks, and reuse of both ranks.</summary>
    [Fact]
    public void JaggedRunsPreserveExactBitsAndExistingStorage()
    {
        string[] cases = ["-0", "-0.0,1.25", "1e-45,1.000000059604644775390625,1.25e30",
            " 2.5 , 3.5 ", "", "0,1,2,3,4", "1,2,3,4,5,6,7,8,9"];
        var bodies = Enumerable.Range(0, 160).Select(i => i switch
        {
            5 or 17 or 63 => string.Join(",", Enumerable.Range(0, 32 + i).Select(n => n + ".125")),
            _ => cases[i % cases.Length]
        }).ToArray();
        byte[] json = Encoding.UTF8.GetBytes("[" + string.Join(",", bodies.Select(s => "[" + s + "]")) + ",null]");
        double[][] doubles = LuminPackSerializer.DeserializeJson<double[][], StrictUtf8>(json);
        float[][] singles = LuminPackSerializer.DeserializeJson<float[][], StrictUtf8>(json);
        Assert.Equal(bodies.Length + 1, doubles.Length);
        Assert.Equal(bodies.Length + 1, singles.Length);
        Assert.Null(doubles[^1]);
        Assert.Null(singles[^1]);
        for (int i = 0; i < bodies.Length; i++)
        {
            var tokens = bodies[i].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var expected = tokens.Select(token => double.Parse(token, CultureInfo.InvariantCulture)).ToArray();
            var rounded = tokens.Select(token => float.Parse(token, CultureInfo.InvariantCulture)).ToArray();
            Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(doubles[i].AsSpan())));
            Assert.True(MemoryMarshal.AsBytes(rounded.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(singles[i].AsSpan())));
        }

        var original = doubles;
        var prior = (double[][])doubles.Clone();
        prior[1][0] = 123;
        LuminPackSerializer.DeserializeJson<double[][], StrictUtf8>(json, ref doubles);
        Assert.Same(original, doubles);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(doubles[1][0]));
        for (int i = 0; i < bodies.Length; i++)
            Assert.Same(prior[i], doubles[i]);
    }

    /// <summary>Checks that invalid rows never publish the outer array even after a complete run.</summary>
    [Fact]
    public void FailedRowsDoNotPublishAReplacement()
    {
        const string prefix = "[[1.125,2.25],[3.375,4.5],";
        const string suffix = ",[5.625,6.75],[7.875,8.125]]";
        foreach (string bad in new[] { "", "[0", "[01]", "[-]", "[1e+]", "[1.]", "[2e9999]", "[3,]", "[,4]", "[5}", "[1] [2]" })
        {
            double[][] values = null!;
            byte[] bytes = Encoding.UTF8.GetBytes(prefix + bad + suffix);
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<double[][], StrictUtf8>(bytes, ref values));
            Assert.Null(values);
        }
        byte[] full = Encoding.UTF8.GetBytes(prefix + "[5e-324,-0.0]" + suffix);
        for (int size = 1; size < full.Length; size++)
        {
            double[][] values = null!;
            byte[] truncated = full.AsSpan(0, size).ToArray();
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<double[][], StrictUtf8>(truncated, ref values));
            Assert.Null(values);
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
