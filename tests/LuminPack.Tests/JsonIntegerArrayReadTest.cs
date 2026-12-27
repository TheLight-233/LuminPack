#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks signed and unsigned JSON array staging and its publication boundaries.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonIntegerArrayReadTest
{
    /// <summary>A custom depth policy keeps the ordinary strict reader.</summary>
    private readonly struct CustomDepth : ILuminPackDepthOptions
    {
        /// <inheritdoc/>
        public int Value => 64;

        /// <inheritdoc/>
        public void CheckJsonDepth(int depth) => LuminPackJsonPolicy.CheckDepth(depth, Value);
    }

    /// <summary>Nested values cannot be consumed as the first scalar of an inner container.</summary>
    /// <param name="json">An array with two container-valued elements.</param>
    [Theory]
    [InlineData("[[0],[42,\"text\"]]")]
    [InlineData("[[1],[2]]")]
    [InlineData("[{},{}]")]
    public void RejectContainersInIntegerSlots(string json)
    {
        foreach (var initial in new int[]?[] { null, new int[2], new int[3] })
        {
            int[]? target = initial;
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json, ref target));
            Assert.Same(initial, target);
            var utf8 = Encoding.UTF8.GetBytes(json);
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<int[], StrictUtf8>(utf8, ref target));
            Assert.Same(initial, target);
        }
    }

    /// <summary>Checks all integer widths in the shared formatter and both document encodings.</summary>
    [Fact]
    public void AllIntegerWidthsUseTheirFullRange()
    {
        Check<sbyte>([sbyte.MinValue, -1, 0, 1, sbyte.MaxValue]);
        Check<byte>([byte.MinValue, 1, 128, byte.MaxValue]);
        Check<short>([short.MinValue, -1, 0, 1, short.MaxValue]);
        Check<ushort>([ushort.MinValue, 1, 32768, ushort.MaxValue]);
        Check<int>([int.MinValue, -1, 0, 1, int.MaxValue]);
        Check<uint>([uint.MinValue, 1, 2147483648, uint.MaxValue]);
        Check<long>([long.MinValue, -1, 0, 1, long.MaxValue]);
        Check<ulong>([ulong.MinValue, 1, 9223372036854775808, 10000000000000000000, ulong.MaxValue]);
    }

    /// <summary>Checks each integer width and every remainder after groups of eight digit and comma pairs.</summary>
    [Fact]
    public void SingleDigitGroupsLeaveTheFinalDelimiterForTheReader()
    {
        CheckDigitGroups<sbyte>();
        CheckDigitGroups<byte>();
        CheckDigitGroups<short>();
        CheckDigitGroups<ushort>();
        CheckDigitGroups<int>();
        CheckDigitGroups<uint>();
        CheckDigitGroups<long>();
        CheckDigitGroups<ulong>();
    }

    /// <summary>Exercises unaligned input, both encodings, narrow and wide destinations, and a mixed suffix.</summary>
    /// <typeparam name="T">An exact fixed-width integer.</typeparam>
    private static void CheckDigitGroups<T>() where T : unmanaged, System.Numerics.IBinaryInteger<T>
    {
        for (int count = 128; count <= 136; count++)
        {
            var values = Enumerable.Range(0, count).Select(i => i % 10).ToArray();
            var expected = values.Select(i => T.CreateChecked(i)).ToArray();
            string json = "[" + string.Join(",", values) + "]";
            VerifyRun<StrictUtf8, T>(Encoding.UTF8, json, expected);
            VerifyRun<TestStrictUtf16Length, T>(Encoding.Unicode, json, expected);
            VerifyRun<LuminPackUtf8TokenOptions, T>(Encoding.UTF8, json, expected);
            VerifyRun<LuminPackUtf16TokenOptions, T>(Encoding.Unicode, json, expected);

            values[33] = 10;
            values[^2] = 127;
            expected[33] = T.CreateChecked(10);
            expected[^2] = T.CreateChecked(127);
            json = "[" + string.Join(",", values) + "]";
            VerifyRun<LuminPackFixedOptions<TestStrictUtf8Token>, T>(Encoding.UTF8, json, expected);
            VerifyRun<TestStrictUtf16Token, T>(Encoding.Unicode, json, expected);
        }
    }

    /// <summary>A malformed lane, partial final group or overflowing suffix cannot publish a prefix.</summary>
    [Fact]
    public void SingleDigitGroupsValidateEveryCodeUnitAndRestoreStateOnFailure()
    {
        string prefix = "[" + string.Concat(Enumerable.Repeat("0,1,2,3,4,5,6,7,", 16));
        for (int lane = 0; lane < 16; lane++)
        {
            foreach (char replacement in new[] { ':', '\u0000', '\u012c', '\u0130', '\uff19' })
            {
                var input = (prefix + "8]").ToCharArray();
                input[33 + lane] = replacement;
                Decline<StrictUtf8, int>(Encoding.UTF8.GetBytes(input));
                Decline<TestStrictUtf16Length, int>(Encoding.Unicode.GetBytes(input));
            }
        }
        foreach (string tail in new[] { "", "]", "01]", "2147483648]", "-2147483649]", "1.0]", "9,]", "2 3]" })
        {
            Decline<StrictUtf8, int>(Encoding.UTF8.GetBytes(prefix + tail));
            Decline<TestStrictUtf16Length, int>(Encoding.Unicode.GetBytes(prefix + tail));
        }
        Decline<LuminPackUtf16LengthOptions, byte>(Encoding.Unicode.GetBytes(prefix + "256]"));
        Decline<LuminPackUtf8LengthOptions, short>(Encoding.UTF8.GetBytes(prefix + "-32769]"));
    }

    /// <summary>Checks null and non-null extremes, all exact widths, token profiles and both encodings.</summary>
    [Fact]
    public void OptionalIntegersAndBooleanLiteralsKeepTheirExactTypes()
    {
        CheckOptional<bool>([false, true, true, false]);
        CheckOptional<bool?>([false, null, true, null]);
        CheckOptional<sbyte?>([sbyte.MinValue, -1, null, 0, sbyte.MaxValue]);
        CheckOptional<byte?>([0, 1, null, byte.MaxValue]);
        CheckOptional<short?>([short.MinValue, null, 0, short.MaxValue]);
        CheckOptional<ushort?>([ushort.MinValue, null, 32768, ushort.MaxValue]);
        CheckOptional<int?>([int.MinValue, -1, 0, null, int.MaxValue]);
        CheckOptional<uint?>([0, null, 2147483648, uint.MaxValue]);
        CheckOptional<long?>([long.MinValue, -1, 0, null, long.MaxValue]);
        CheckOptional<ulong?>([0, null, 9223372036854775808UL, 10000000000000000000UL, ulong.MaxValue]);
    }

    /// <summary>Generates the same mixed sequence in each supported profile.</summary>
    /// <typeparam name="T">The exact nullable or Boolean element type.</typeparam>
    /// <param name="range">The values to repeat.</param>
    private static void CheckOptional<T>(T[] range)
    {
        var items = Enumerable.Range(0, 35).Select(i => range[i % range.Length]).ToArray();
        string text = "[" + string.Join(",", items.Select(value => value switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            _ => System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)
        })) + "]";
        VerifyRun<LuminPackUtf8LengthOptions, T>(Encoding.UTF8, text, items, primitive: true);
        VerifyRun<LuminPackUtf16LengthOptions, T>(Encoding.Unicode, text, items, primitive: true);
        VerifyRun<LuminPackUtf8TokenOptions, T>(Encoding.UTF8, text, items, primitive: true);
        VerifyRun<LuminPackUtf16TokenOptions, T>(Encoding.Unicode, text, items, primitive: true);
        VerifyRun<StrictUtf8, T>(Encoding.UTF8, text, items, primitive: true);
        VerifyRun<TestStrictUtf16Length, T>(Encoding.Unicode, text, items, primitive: true);
        VerifyRun<TestStrictUtf8Token, T>(Encoding.UTF8, text, items, primitive: true);
        VerifyRun<LuminPackFixedOptions<TestStrictUtf16Token>, T>(Encoding.Unicode, text, items, primitive: true);
    }

    /// <summary>Verifies staged values, the final reader state, and the next token on an unaligned slice.</summary>
    /// <typeparam name="T">The exact integer width.</typeparam>
    /// <param name="range">Values covering both ends and zero.</param>
    private static void Check<T>(T[] range) where T : unmanaged
    {
        string shortRun = "[" + string.Join(",", range.Select(item => System.Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture))) + "]";
        VerifyLocal<StrictUtf8, T>(Encoding.UTF8, shortRun, range);
        VerifyLocal<TestStrictUtf16Length, T>(Encoding.Unicode, shortRun, range);
        VerifyLocal<LuminPackUtf8TokenOptions, T>(Encoding.UTF8, shortRun, range);
        VerifyLocal<LuminPackUtf16LengthOptions, T>(Encoding.Unicode, shortRun, range);
        T[] items = Enumerable.Range(0, 33).Select(i => range[i % range.Length]).ToArray();
        string text = "[" + string.Join(",", items.Select(item => System.Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture))) + "]";
        VerifyRun<LuminPackUtf8LengthOptions, T>(Encoding.UTF8, text, items);
        VerifyRun<LuminPackUtf16LengthOptions, T>(Encoding.Unicode, text, items);
        VerifyRun<LuminPackUtf8TokenOptions, T>(Encoding.UTF8, text, items);
        VerifyRun<LuminPackUtf16TokenOptions, T>(Encoding.Unicode, text, items);
        VerifyRun<StrictUtf8, T>(Encoding.UTF8, text, items);
        VerifyRun<TestStrictUtf16Length, T>(Encoding.Unicode, text, items);
        VerifyRun<LuminPackFixedOptions<TestStrictUtf8Token>, T>(Encoding.UTF8, text, items);
        VerifyRun<TestStrictUtf16Token, T>(Encoding.Unicode, text, items);
    }

    /// <summary>Reads into a private local window surrounded by canaries, then consumes the next element.</summary>
    /// <typeparam name="TOptions">The compiled reader profile.</typeparam>
    /// <typeparam name="T">The exact integer element type.</typeparam>
    /// <param name="encoding">The document encoding.</param>
    /// <param name="text">A complete nested integer array.</param>
    /// <param name="expected">The exact expected values.</param>
    private static void VerifyLocal<TOptions, T>(Encoding encoding, string text, T[] expected)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        byte[] data = [0xFF, .. encoding.GetBytes("[" + text + ",17]"), 0xFF];
        ReadOnlySpan<byte> input = data.AsSpan(1, data.Length - 2);
        var reader = new LuminPackJsonReader(ref input, null);
        reader.TryConsumeArrayStart<TOptions>();
        Assert.True(reader.Read<TOptions>());
        Span<T> scratch = stackalloc T[66];
        scratch.Fill(expected[1]);
        Assert.True(reader.TryReadLocalIntegerRun<TOptions, T>(scratch[1..^1], out int count));
        Assert.Equal(expected, scratch.Slice(1, count).ToArray());
        Assert.Equal(expected[1], scratch[0]);
        Assert.Equal(expected[1], scratch[count + 1]);
        Assert.Equal(expected[1], scratch[^1]);
        Assert.Equal(encoding.GetByteCount("[" + text), reader.Position);
        Assert.Equal(1, reader.Depth);
        Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
        if (default(TOptions).TracksJsonGrammar())
            Assert.Equal(LuminPackJsonReader.JsonStateAfterValue, reader.GrammarState);
        Assert.True(reader.Read<TOptions>());
        Assert.Equal(17, reader.Read<int, TOptions>());
        reader.ConsumeArrayEnd<TOptions>();
        Assert.Equal(0, reader.Depth);
    }

    /// <summary>Overlapping input, invalid tokens and insufficient private storage leave the opening state intact.</summary>
    [Fact]
    public void LocalIntegersRejectAliasesAndInvalidOrLongRuns()
    {
        var scratch = new int[64];
        foreach (string json in new[] { "[1,2,3]", "[1,2,", "[1,2,]", "[1,-]", "[0,01]", "[1,2147483648]", "[1,1.5]", "[1,[]]" })
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<StrictUtf8>();
            int capacity = json == "[1,2,3]" ? 2 : scratch.Length;
            Assert.False(reader.TryReadLocalIntegerRun<StrictUtf8, int>(scratch.AsSpan(0, capacity), out int count));
            Assert.Equal(0, count);
            Assert.False(reader.TryReadLocalIntegerRun<StrictUtf8, byte>(bytes, out _));
            Assert.False(reader.TryReadLocalIntegerRun<StrictUtf8, float>(new float[8], out _));
            Assert.Equal(json, Encoding.UTF8.GetString(bytes));
            Assert.Equal(1, reader.Position);
            Assert.Equal(1, reader.Depth);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
            Assert.Equal(LuminPackJsonReader.JsonStateValueOrEnd, reader.GrammarState);
        }
    }

    /// <summary>Checks the cursor, depth, initialized elements and trailing sibling.</summary>
    /// <typeparam name="TOptions">The selected built-in profile.</typeparam>
    /// <typeparam name="T">The exact element width.</typeparam>
    /// <param name="encoding">The profile's encoding.</param>
    /// <param name="text">The complete integer array.</param>
    /// <param name="expected">The expected values.</param>
    /// <param name="primitive">Whether to use the optional integer and Boolean reader.</param>
    private static unsafe void VerifyRun<TOptions, T>(Encoding encoding, string text, T[] expected, bool primitive = false)
        where TOptions : struct, ILuminPackOptions
    {
        byte[] data = [0xFF, .. encoding.GetBytes("[" + text + ",17]"), 0xFF];
        fixed (byte* pin = data)
        {
            ReadOnlySpan<byte> input = data.AsSpan(1, data.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            Assert.True(primitive
                ? reader.TryRentPrimitiveArray<TOptions, T>(out var storage, out int count)
                : reader.TryRentIntegerArray<TOptions, T>(out storage, out count));
            try
            {
                Assert.Equal(expected, storage.AsSpan(0, count).ToArray());
                Assert.Equal(encoding.GetByteCount("[" + text), reader.Position);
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
                ArrayPool<T>.Shared.Return(storage);
            }
        }
    }

    /// <summary>All exceptional tokens and out-of-range numbers decline without consuming their valid prefix.</summary>
    [Fact]
    public void FallbackKeepsTheOriginalReader()
    {
        const string prefix = "[100,200,300,100,200,100,";
        foreach (string suffix in new[] { "00]", "-00]", "1e2]", "1.0]", "0x3]", "1 ]", "1,]", "1}", "null]", "1", "-", "", "2147483648]", "-2147483649]" })
        {
            Decline<LuminPackUtf8LengthOptions, int>(Encoding.UTF8.GetBytes(prefix + suffix));
            Decline<LuminPackUtf16LengthOptions, int>(Encoding.Unicode.GetBytes(prefix + suffix));
            Decline<StrictUtf8, int>(Encoding.UTF8.GetBytes(prefix + suffix));
            Decline<TestStrictUtf16Length, int>(Encoding.Unicode.GetBytes(prefix + suffix));
        }
        const string small = "[1,2,3,4,5,6,7,8,9,10,11,12,";
        Decline<LuminPackUtf8LengthOptions, byte>(Encoding.UTF8.GetBytes(small + "256]"));
        Decline<LuminPackUtf8LengthOptions, sbyte>(Encoding.UTF8.GetBytes(small + "-129]"));
        Decline<LuminPackUtf8LengthOptions, ushort>(Encoding.UTF8.GetBytes(small + "65536]"));
        Decline<LuminPackUtf8LengthOptions, short>(Encoding.UTF8.GetBytes(small + "-32769]"));
        Decline<LuminPackUtf8LengthOptions, uint>(Encoding.UTF8.GetBytes(small + "4294967296]"));
        Decline<LuminPackUtf8LengthOptions, long>(Encoding.UTF8.GetBytes(small + "-9223372036854775809]"));
        Decline<LuminPackUtf8LengthOptions, ulong>(Encoding.UTF8.GetBytes(small + "18446744073709551616]"));
        Decline<LuminPackUtf8LengthOptions, ulong>(Encoding.UTF8.GetBytes(small + "100000000000000000000]"));
        Decline<LuminPackUtf8LengthOptions, ulong>(Encoding.UTF8.GetBytes(small + "-1]"));
        Decline<LuminPackUtf8LengthOptions, double>(Encoding.UTF8.GetBytes(small + "0]"));
        Decline<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, CustomDepth, LuminPackStrictJson>, int>(
            Encoding.UTF8.GetBytes(small + "0]"));
        byte[] utf16 = Encoding.Unicode.GetBytes(small + "-2147483648]");
        for (int i = 2; i < utf16.Length; i++)
        {
            Decline<LuminPackUtf16LengthOptions, int>(utf16[..i]);
            Decline<TestStrictUtf16Length, int>(utf16[..i]);
        }
    }

    /// <summary>Checks the full literal, the delimiter and an incomplete final UTF-16 code unit.</summary>
    [Fact]
    public void InvalidLiteralsAndUnsupportedTypesLeaveTheOpeningToken()
    {
        string prefix = "[" + string.Concat(Enumerable.Repeat("true,null,false,", 9));
        foreach (var suffix in new[] { "nul]", "nullX]", "falsee]", "truE]", "false,]", "1]", "FALSE]", "t\\u0072ue]", "fals\uFF45]" })
        {
            Decline<LuminPackUtf8LengthOptions, bool?>(Encoding.UTF8.GetBytes(prefix + suffix), primitive: true);
            Decline<LuminPackUtf16LengthOptions, bool?>(Encoding.Unicode.GetBytes(prefix + suffix), primitive: true);
            Decline<StrictUtf8, bool?>(Encoding.UTF8.GetBytes(prefix + suffix), primitive: true);
            Decline<TestStrictUtf16Token, bool?>(Encoding.Unicode.GetBytes(prefix + suffix), primitive: true);
        }
        var complete = Encoding.Unicode.GetBytes(prefix + "false]");
        for (int length = 2; length < complete.Length; length++)
            Decline<LuminPackUtf16LengthOptions, bool?>(complete[..length], primitive: true);
        Decline<LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, CustomDepth, LuminPackStrictJson>, bool?>(
            Encoding.UTF8.GetBytes(prefix + "true]"), primitive: true);
        Decline<LuminPackUtf16LengthOptions, bool>(Encoding.Unicode.GetBytes(prefix + "true]"), primitive: true);
        byte[] nulls = Encoding.UTF8.GetBytes("[null,null,null,null,null,null]");
        Decline<LuminPackUtf8LengthOptions, string>(nulls, primitive: true);
        Decline<LuminPackUtf8LengthOptions, double?>(nulls, primitive: true);
        Decline<LuminPackUtf8LengthOptions, DayOfWeek?>(nulls, primitive: true);
        Decline<LuminPackUtf8LengthOptions, int>(nulls, primitive: true);
        string numbers = "[null,2147483647,-2147483648,null,";
        foreach (string invalid in new[] { "-2147483649]", "2147483648]", "nulp]", "0.0]", "01]", "-" })
            Decline<LuminPackUtf8LengthOptions, int?>(Encoding.UTF8.GetBytes(numbers + invalid), primitive: true);
    }

    /// <summary>Checks every piece of state used when ordinary token parsing resumes.</summary>
    /// <typeparam name="TOptions">The target JSON profile.</typeparam>
    /// <typeparam name="T">The requested integer width or unsupported type.</typeparam>
    /// <param name="data">The document bytes.</param>
    /// <param name="primitive">Whether to use the optional integer and Boolean reader.</param>
    private static unsafe void Decline<TOptions, T>(byte[] data, bool primitive = false) where TOptions : struct, ILuminPackOptions
    {
        fixed (byte* pin = data)
        {
            ReadOnlySpan<byte> input = data;
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            int position = reader.Position;
            int depth = reader.Depth;
            byte grammar = reader.GrammarState;
            ulong containers = reader.ObjectContainerBits;
            Assert.False(primitive
                ? reader.TryRentPrimitiveArray<TOptions, T>(out var storage, out int count)
                : reader.TryRentIntegerArray<TOptions, T>(out storage, out count));
            Assert.Null(storage);
            Assert.Equal(0, count);
            Assert.Equal(position, reader.Position);
            Assert.Equal(depth, reader.Depth);
            Assert.Equal(grammar, reader.GrammarState);
            Assert.Equal(containers, reader.ObjectContainerBits);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
    }

    /// <summary>Tests large optional integers, partial literals and extra non-ASCII bits inside a decimal window.</summary>
    [Fact]
    public void WideDigitRunsRespectLimitsAndCompleteBeforePublishing()
    {
        var values = Enumerable.Range(0, 1300)
            .Select(i => i % 11 == 0 ? (ulong?)null : ulong.MaxValue - (ulong)i * 19).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(values);
        VerifyRun<LuminPackUtf8LengthOptions, ulong?>(Encoding.UTF8, json, values, primitive: true);
        VerifyRun<LuminPackUtf16LengthOptions, ulong?>(Encoding.Unicode, json, values, primitive: true);
        VerifyRun<TestStrictUtf8Length, ulong?>(Encoding.UTF8, json, values, primitive: true);
        VerifyRun<TestStrictUtf16Length, ulong?>(Encoding.Unicode, json, values, primitive: true);
        string head = json[..^1] + ",";
        foreach (string invalid in new[] { "18446744073709551616]", "100000000000000000000]", "18446744073709551\uFF1123]", "1.0]", "-1]", "18446744" })
        {
            Decline<LuminPackUtf8LengthOptions, ulong?>(Encoding.UTF8.GetBytes(head + invalid), primitive: true);
            Decline<LuminPackUtf16LengthOptions, ulong?>(Encoding.Unicode.GetBytes(head + invalid), primitive: true);
            Decline<TestStrictUtf8Length, ulong?>(Encoding.UTF8.GetBytes(head + invalid), primitive: true);
            Decline<TestStrictUtf16Length, ulong?>(Encoding.Unicode.GetBytes(head + invalid), primitive: true);
        }

        var storage = Enumerable.Repeat((ulong?)4, values.Length + 2).ToArray();
        Memory<ulong?> target = storage.AsMemory(1, values.Length);
        LuminPackSerializer.DeserializeJson(json, ref target);
        Assert.True(target.Equals(storage.AsMemory(1, values.Length)));
        Assert.Equal(values, target.ToArray());
        var slice = new ArraySegment<ulong?>(storage, 1, values.Length);
        target.Span.Clear();
        LuminPackSerializer.DeserializeJson(json, ref slice);
        Assert.Same(storage, slice.Array);
        Assert.Equal(1, slice.Offset);
        Assert.Equal(values, slice.ToArray());
        Assert.Equal(4UL, storage[0]);
        Assert.Equal(4UL, storage[^1]);
        ReadOnlyMemory<ulong?> readOnly = target;
        var sequence = new ReadOnlySequence<ulong?>(target);
        LuminPackSerializer.DeserializeJson(json, ref readOnly);
        LuminPackSerializer.DeserializeJson(json, ref sequence);
        target.Span.Clear();
        Assert.Equal(values, readOnly.ToArray());
        Assert.Equal(values, sequence.ToArray());
    }

    /// <summary>Checks each unrolled exit and the nineteenth and twentieth digit across wide and scalar blocks.</summary>
    [Fact]
    public void WideDigitBlocksKeepTheFirstDelimiterAndEveryRangeCheck()
    {
        var values = Enumerable.Repeat(ulong.MaxValue, 500)
            .Concat(Enumerable.Range(1, 19).Select(n => ulong.Parse(new string('9', n))))
            .Append(0UL).Append(10UL).Append(ulong.MaxValue).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(values);
        VerifyRun<TestStrictUtf8Length, ulong>(Encoding.UTF8, json, values);
        VerifyRun<TestStrictUtf16Length, ulong>(Encoding.Unicode, json, values);
        var signed = Enumerable.Range(0, 1024).Select(i => i % 2 == 0 ? long.MinValue + i : long.MaxValue - i).ToArray();
        string negative = System.Text.Json.JsonSerializer.Serialize(signed);
        VerifyRun<TestStrictUtf8Length, long>(Encoding.UTF8, negative, signed);
        VerifyRun<TestStrictUtf16Token, long>(Encoding.Unicode, negative, signed);

        string prefix = "[" + string.Concat(Enumerable.Repeat("123456789012345678,", 512));
        foreach (string suffix in new[] { "0123456789012345]", "00]", "18446744073709551616]", "100000000000000000000]", "12345678x]", "1234567890123456" })
        {
            Decline<TestStrictUtf8Length, ulong>(Encoding.UTF8.GetBytes(prefix + suffix));
            Decline<TestStrictUtf16Length, ulong>(Encoding.Unicode.GetBytes(prefix + suffix));
        }
        foreach (string suffix in new[] { "-9223372036854775809]", "9223372036854775808]" })
        {
            Decline<TestStrictUtf8Length, long>(Encoding.UTF8.GetBytes(prefix + suffix));
            Decline<TestStrictUtf16Length, long>(Encoding.Unicode.GetBytes(prefix + suffix));
        }
        for (int lane = 0; lane < 19; lane++)
        {
            string token = "1234567890123456789]";
            byte[] utf8 = Encoding.UTF8.GetBytes(prefix + token);
            foreach (byte invalid in new byte[] { 0, (byte)'/', (byte)':', 0x80, 0xff })
            {
                utf8[prefix.Length + lane] = invalid;
                Decline<TestStrictUtf8Length, ulong>(utf8);
            }
            foreach (char invalid in new[] { '\u0131', '\u8031', '\uff11' })
            {
                string corrupt = prefix + token[..lane] + invalid + token[(lane + 1)..];
                Decline<TestStrictUtf16Length, ulong>(Encoding.Unicode.GetBytes(corrupt));
            }
        }
    }

    /// <summary>Requires an open strict array in its initial grammar state, even with valid bytes ahead.</summary>
    [Fact]
    public void StrictRunRequiresTheMatchingArrayStart()
    {
        ReadOnlySpan<byte> input = "[100,200,300,400,500,600,700]"u8;
        var reader = new LuminPackJsonReader(ref input, null);
        reader.TryConsumeArrayStart<StrictUtf8>();
        Assert.False(LuminPackJsonReader.CanStageCollection<StrictUtf8>(includeTokens: true));
        foreach (var (depth, kinds, state) in new[]
        {
            (0, 0UL, LuminPackJsonReader.JsonStateValueOrEnd),
            (1, 1UL, LuminPackJsonReader.JsonStateValueOrEnd),
            (1, 0UL, LuminPackJsonReader.JsonStateAfterValue),
            (1, 0UL, LuminPackJsonReader.JsonStateNameOrEnd)
        })
        {
            reader.Depth = depth;
            reader.ObjectContainerBits = kinds;
            reader.GrammarState = state;
            Assert.False(reader.TryReadLocalIntegerRun<StrictUtf8, int>(new int[64], out _));
            Assert.False(reader.TryRentIntegerArray<StrictUtf8, int>(out var storage, out int count));
            Assert.Null(storage);
            Assert.Equal(0, count);
            Assert.Equal(1, reader.Position);
            Assert.Equal(state, reader.GrammarState);
            Assert.Equal(depth, reader.Depth);
            Assert.Equal(kinds, reader.ObjectContainerBits);
        }
    }

    /// <summary>Checks strict generated reuse, outer separators and ordinary parsing after a staging miss.</summary>
    [Fact]
    public void StrictArraysKeepOuterGrammarAndReuse()
    {
        const string numbers = "[100,200,300,400,500,600,700]";
        const string flags = "[true,null,false,true,false,null,true]";
        var target = new int[7];
        var original = target;
        LuminPackSerializer.DeserializeJson<int[], StrictUtf8>(Encoding.UTF8.GetBytes(numbers), ref target);
        Assert.Same(original, target);
        Assert.Equal([100, 200, 300, 400, 500, 600, 700], target);
        var nested = LuminPackSerializer.DeserializeJson<bool?[][], StrictUtf8>("[" + flags + "," + flags + "]");
        Assert.Equal(2, nested.Length);
        Assert.Equal(new bool?[] { true, null, false, true, false, null, true }, nested[1]);
        foreach (string suffix in new[] { ",]", flags + "]", "}", "" })
            Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<bool?[][], StrictUtf8>("[" + flags + suffix));
        LuminPackSerializer.DeserializeJson<int[], StrictUtf8>(Encoding.UTF8.GetBytes("[100,200,300,400,500,600, 701]"), ref target);
        Assert.Same(original, target);
        Assert.Equal(701, target[^1]);
    }

    /// <summary>Preserves list identity and versioning, and detaches immutable values only after a real difference.</summary>
    [Fact]
    public void BooleanRunsHonorExistingDestinations()
    {
        var flags = Enumerable.Range(0, 163).Select(i => i % 5 == 0 ? (bool?)null : i % 2 == 0).ToArray();
        string text = System.Text.Json.JsonSerializer.Serialize(flags);
        var fresh = new bool?[flags.Length];
        var kept = fresh;
        LuminPackSerializer.DeserializeJson(text, ref fresh);
        Assert.Same(kept, fresh);
        Assert.Equal(flags, fresh);
        var list = flags.ToList();
        var previous = list;
        var old = list.GetEnumerator();
        Assert.True(old.MoveNext());
        LuminPackSerializer.DeserializeJson(text, ref list);
        Assert.Same(previous, list);
        Assert.Throws<InvalidOperationException>(() => old.MoveNext());
        Assert.Equal(flags, list);
        var immutable = ImmutableArray.CreateRange(flags);
        var original = immutable;
        LuminPackSerializer.DeserializeJson(text, ref immutable);
        Assert.True(original == immutable);
        string broken = text[..^1] + ",trux]";
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(broken, ref immutable));
        Assert.True(original == immutable);
        flags[^1] = null;
        LuminPackSerializer.DeserializeJson(System.Text.Json.JsonSerializer.Serialize(flags), ref immutable);
        Assert.False(original == immutable);
        Assert.Equal(flags, immutable.ToArray());
        Assert.True(original[^1]);
    }

    /// <summary>Checks mutable slices, detached results, typed list versions and the immutable copy boundary.</summary>
    [Fact]
    public void PublicationKeepsEachStorageContract()
    {
        int[] source = Enumerable.Range(-26, 53).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(source);
        var backing = Enumerable.Repeat(1234, source.Length + 2).ToArray();
        Memory<int> memory = backing.AsMemory(1, source.Length);
        LuminPackSerializer.DeserializeJson(json, ref memory);
        Assert.True(memory.Equals(backing.AsMemory(1, source.Length)));
        Assert.Equal(source, memory.ToArray());
        var segment = new ArraySegment<int>(backing, 1, source.Length);
        memory.Span.Clear();
        LuminPackSerializer.DeserializeJson(json, ref segment);
        Assert.Same(backing, segment.Array);
        Assert.Equal(1, segment.Offset);
        Assert.Equal(source, segment.ToArray());
        Assert.Equal(1234, backing[0]);
        Assert.Equal(1234, backing[^1]);

        ReadOnlyMemory<int> readOnly = memory;
        var sequence = new ReadOnlySequence<int>(memory);
        LuminPackSerializer.DeserializeJson(json, ref readOnly);
        LuminPackSerializer.DeserializeJson(json, ref sequence);
        memory.Span.Clear();
        Assert.Equal(source, readOnly.ToArray());
        Assert.Equal(source, sequence.ToArray());

        var list = new List<int>(backing);
        var before = list;
        var live = list.GetEnumerator();
        LuminPackSerializer.DeserializeJson(json, ref list);
        Assert.Same(before, list);
        Assert.Equal(source, list);
        Assert.Throws<InvalidOperationException>(() => live.MoveNext());

        var origin = source.ToImmutableArray();
        var immutable = origin;
        LuminPackSerializer.DeserializeJson(json, ref immutable);
        Assert.Same(ImmutableCollectionsMarshal.AsArray(origin), ImmutableCollectionsMarshal.AsArray(immutable));
        source[^1] = int.MinValue;
        LuminPackSerializer.DeserializeJson(System.Text.Json.JsonSerializer.Serialize(source), ref immutable);
        Assert.NotSame(ImmutableCollectionsMarshal.AsArray(origin), ImmutableCollectionsMarshal.AsArray(immutable));
        Assert.Equal(source, immutable.ToArray());
        Assert.Equal(26, origin[^1]);
    }

    /// <summary>Validates the ordinary reader on a declined run and verifies no immutable prefix is exposed.</summary>
    [Fact]
    public void InvalidEndNeverReplacesAnImmutableArray()
    {
        var previous = ImmutableArray.Create<int>(1, 2, 3);
        var target = previous;
        foreach (string ending in new[] { "", "2147483648]", "null]", "1.5]" })
        {
            string json = "[11,22,33,44,55,66,77,88,99," + ending;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(json, ref target));
            Assert.Equal(previous, target);
        }

        int[] source = Enumerable.Range(0, 32).ToArray();
        var array = new int[source.Length];
        var initial = array;
        LuminPackSerializer.DeserializeJson("[ " + string.Join(", ", source) + " ]", ref array);
        Assert.Same(initial, array);
        Assert.Equal(source, array);
    }

    /// <summary>Exercises nonzero bounds, duplicate value properties and failure before publishing a rectangle.</summary>
    [Fact]
    public void RectangleValidatesTheFinalShape()
    {
        const string values = "[1,2,3,4,5,6,7,8,9,10,11,12]";
        string text = "{\"Values\":" + values + ",\"Lengths\":[3,4],\"LowerBounds\":[-1,2],\"Values\":" + values + "}";
        int[,] result = LuminPackSerializer.DeserializeJson<int[,]>(text);
        Assert.Equal(1, result[-1, 2]);
        Assert.Equal(12, result[1, 5]);
        int[,] original = result;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(text.Replace("[3,4]", "[4,4]"), ref result));
        Assert.Same(original, result);
    }

    /// <summary>Checks the bounded large-array hint, exact-size storage reuse and the larger scalar fallback.</summary>
    /// <param name="count">The element count around a staging threshold.</param>
    [Theory]
    [InlineData(4095)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(65536)]
    [InlineData(65537)]
    public void LongRunsRetainTheValidatedShape(int count)
    {
        var source = Enumerable.Range(0, count).Select(i => ulong.MaxValue - (uint)i).ToArray();
        string text = System.Text.Json.JsonSerializer.Serialize(source);
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        var target = new ulong[count];
        var original = target;
        Assert.Equal(utf8.Length, LuminPackSerializer.DeserializeJson<ulong[], LuminPackUtf8LengthOptions>(utf8, ref target));
        Assert.Same(original, target);
        Assert.Equal(source, target);
        Array.Clear(target);
        LuminPackSerializer.DeserializeJson(text, ref target);
        Assert.Same(original, target);
        Assert.Equal(source, target);
    }
}
#endif
