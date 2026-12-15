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

    /// <summary>Verifies staged values, the final reader state, and the next token on an unaligned slice.</summary>
    /// <typeparam name="T">The exact integer width.</typeparam>
    /// <param name="range">Values covering both ends and zero.</param>
    private static void Check<T>(T[] range) where T : unmanaged
    {
        T[] items = Enumerable.Range(0, 33).Select(i => range[i % range.Length]).ToArray();
        string text = "[" + string.Join(",", items.Select(item => System.Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture))) + "]";
        VerifyRun<LuminPackUtf8LengthOptions, T>(Encoding.UTF8, text, items);
        VerifyRun<LuminPackUtf16LengthOptions, T>(Encoding.Unicode, text, items);
        VerifyRun<LuminPackUtf8TokenOptions, T>(Encoding.UTF8, text, items);
        VerifyRun<LuminPackUtf16TokenOptions, T>(Encoding.Unicode, text, items);
    }

    /// <summary>Checks the cursor, depth, initialized elements and trailing sibling.</summary>
    /// <typeparam name="TOptions">The selected built-in profile.</typeparam>
    /// <typeparam name="T">The exact element width.</typeparam>
    /// <param name="encoding">The profile's encoding.</param>
    /// <param name="text">The complete integer array.</param>
    /// <param name="expected">The expected values.</param>
    private static unsafe void VerifyRun<TOptions, T>(Encoding encoding, string text, T[] expected)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        byte[] data = [0xFF, .. encoding.GetBytes("[" + text + ",17]"), 0xFF];
        fixed (byte* pin = data)
        {
            ReadOnlySpan<byte> input = data.AsSpan(1, data.Length - 2);
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            Assert.True(reader.Read<TOptions>());
            Assert.True(reader.TryRentIntegerArray<TOptions, T>(out var storage, out int count));
            try
            {
                Assert.Equal(expected, storage.AsSpan(0, count).ToArray());
                Assert.Equal(encoding.GetByteCount("[" + text), reader.Position);
                Assert.Equal(1, reader.Depth);
                Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, reader.CurrentTokenType);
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
        Decline<StrictUtf8, int>(Encoding.UTF8.GetBytes(small + "0]"));
        byte[] utf16 = Encoding.Unicode.GetBytes(small + "-2147483648]");
        for (int i = 2; i < utf16.Length; i++)
            Decline<LuminPackUtf16LengthOptions, int>(utf16[..i]);
    }

    /// <summary>Checks every piece of state used when ordinary token parsing resumes.</summary>
    /// <typeparam name="TOptions">The target JSON profile.</typeparam>
    /// <typeparam name="T">The requested integer width or unsupported type.</typeparam>
    /// <param name="data">The document bytes.</param>
    private static unsafe void Decline<TOptions, T>(byte[] data) where TOptions : struct, ILuminPackOptions
    {
        fixed (byte* pin = data)
        {
            ReadOnlySpan<byte> input = data;
            var reader = new LuminPackJsonReader(ref input, null);
            reader.TryConsumeArrayStart<TOptions>();
            int position = reader.Position;
            int depth = reader.Depth;
            Assert.False(reader.TryRentIntegerArray<TOptions, T>(out var storage, out int count));
            Assert.Null(storage);
            Assert.Equal(0, count);
            Assert.Equal(position, reader.Position);
            Assert.Equal(depth, reader.Depth);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayStart, reader.CurrentTokenType);
        }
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
