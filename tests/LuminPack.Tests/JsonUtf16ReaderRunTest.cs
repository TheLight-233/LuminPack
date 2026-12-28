#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.Intrinsics;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Compares bounded UTF-16 string runs with token-by-token reads and publication.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonUtf16ReaderRunTest
{
    /// <summary>Stops before any incomplete literal, partial separator or incomplete code unit.</summary>
    [Fact]
    public void EveryPrefixEndsAtTheLastCompleteClosingQuote()
    {
        string[] values = ["", "abc", "\u4E2D\uD83D\uDE03", new string('\u8000', 7), new string('Q', 8),
            new string('\uFF22', 15), new string('A', 16), new string('Y', 33), "tail"];
        string json = "[\"" + string.Join("\",\"", values) + "\"]";
        byte[] buffer = new byte[json.Length * 2 + 3];
        Encoding.Unicode.GetBytes(json, buffer.AsSpan(1));
        int end = 0;
        int[] stops = values.Select(value => end += 2 * (value.Length + 3)).ToArray();
        for (int bytes = 4; bytes <= json.Length * 2; bytes++)
        {
            ReadOnlySpan<byte> window = buffer.AsSpan(1, bytes);
            var reader = new LuminPackJsonReader(ref window, null!);
            reader.TryConsumeArrayStart<TestStrictUtf16Length>();
            Assert.True(reader.Read<TestStrictUtf16Length>());
            string[] slots = Enumerable.Repeat("unchanged", values.Length + 2).ToArray();
            Assert.Equal(0, reader.ReadFreshStringRun<TestStrictUtf16Length>(Span<string>.Empty));
            Assert.Equal(0, reader.ReadExistingStringRun<TestStrictUtf16Length>(Span<string>.Empty));
            Assert.Equal(0, reader.ReadExistingStringRun<TestStrictUtf8Length>(slots));
            Assert.Equal(0, reader.ReadExistingStringRun<TestUtf16Length>(slots));
            int count = reader.ReadFreshStringRun<TestStrictUtf16Length>(slots.AsSpan(1, values.Length));
            int expected = Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && Unsafe.SizeOf<IntPtr>() == 8
                ? stops.Count(offset => offset <= bytes) : 0;
            Assert.Equal(expected, count);
            Assert.Equal(count == 0 ? 2 : stops[count - 1], reader.Position);
            Assert.Equal(count == 0 ? LuminPackJsonReader.JsonTokenType.String : LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
            Assert.Equal("unchanged", slots[0]);
            Assert.Equal(values.Take(count), slots.Skip(1).Take(count));
            Assert.All(slots.Skip(count + 1), item => Assert.Equal("unchanged", item));
            Assert.Equal(1, reader.Depth);
        }
    }

    /// <summary>Retains equal seeds and protects both ends of an existing array or list range.</summary>
    [Fact]
    public void ReplacedSlotsKeepEqualSeedsAndListVersioning()
    {
        byte[] data = Encoding.Unicode.GetBytes("[\"seed\",\"replacement\",\"third\", null, \"tail\"]");
        string seed = new("seed".AsSpan());
        foreach (bool listMode in new[] { false, true })
        {
            ReadOnlySpan<byte> window = data;
            var reader = new LuminPackJsonReader(ref window, null!);
            reader.TryConsumeArrayStart<LuminPackUtf16LengthOptions>();
            Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
            string[] slots = ["first", seed, null!];
            var list = slots.ToList();
            var before = list.GetEnumerator();
            Assert.True(before.MoveNext());
            Assert.Equal(0, reader.ReadExistingStringRun<LuminPackUtf16LengthOptions>(list, -1));
            Assert.Equal(0, reader.ReadExistingStringRun<LuminPackUtf16LengthOptions>(list, list.Count));
            int count = listMode ? reader.ReadExistingStringRun<LuminPackUtf16LengthOptions>(list, 1)
                : reader.ReadExistingStringRun<LuminPackUtf16LengthOptions>(slots.AsSpan(1));
            if (count == 0)
            {
                Assert.False(Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && Unsafe.SizeOf<IntPtr>() == 8);
                Assert.True(before.MoveNext());
                continue;
            }
            Assert.Equal(2, count);
            if (listMode)
            {
                Assert.Throws<InvalidOperationException>(() => before.MoveNext());
                slots = list.ToArray();
            }
            Assert.Equal("first", slots[0]);
            Assert.Same(seed, slots[1]);
            Assert.Equal("replacement", slots[2]);
            Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
            string item = null!;
            reader.Read<LuminPackUtf16LengthOptions>(ref item);
            Assert.Equal("third", item);
            Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
            Assert.True(reader.IsNull());
        }
    }

    /// <summary>Crosses escapes, whitespace, empty strings and nulls without reusing a fresh staging slot.</summary>
    [Fact]
    public void ScalarTransitionsKeepTheCorrectReferences()
    {
        string seed = new('q', 12);
        string escaped = new("p\nq".AsSpan());
        string prefix = "[\"" + seed + "\",\"next\",\"p\\nq\", \"\",null,\"z\",\"\\uD83D\\uDE03\"]";
        byte[] input = Encoding.Unicode.GetBytes(prefix);
        string[] expected = [seed, "next", escaped, "", null!, "z", "\uD83D\uDE03"];
        string[] target = [seed, "old", escaped, "old", "old", null!, "tail"];
        var original = target;
        var list = target.Take(3).ToList();
        LuminPackSerializer.DeserializeJson<string[], LuminPackUtf16LengthOptions>(input, ref target);
        LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf16Token>(input, ref list);
        Assert.Same(original, target);
        Assert.Equal(expected, target);
        Assert.Equal(expected, list);
        Assert.Same(seed, target[0]);
        Assert.Same(seed, list![0]);
        Assert.Same(escaped, target[2]);
        Assert.Same(escaped, list[2]);
        Assert.Equal(expected, LuminPackSerializer.DeserializeJson<string[], TestStrictUtf16Length>(input));
        Assert.Equal(expected, LuminPackSerializer.DeserializeJson<List<string>, LuminPackUtf16TokenOptions>(input));
    }

    /// <summary>Checks null tokens with a proven delimiter and stops before an invalid token.</summary>
    [Fact]
    public void NullsRespectSlotLimitsAndStrictBoundaries()
    {
        byte[] data = Encoding.Unicode.GetBytes("[\"a\",null,null,\"b\",null,nullx]");
        for (int limit = 1; limit <= 7; limit++)
        {
            ReadOnlySpan<byte> input = data;
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeArrayStart<TestStrictUtf16Length>();
            Assert.True(reader.Read<TestStrictUtf16Length>());
            string[] slots = Enumerable.Repeat("old", 8).ToArray();
            int count = reader.ReadExistingStringRun<TestStrictUtf16Length>(slots.AsSpan(0, limit));
            if (count == 0)
            {
                Assert.False(Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && Unsafe.SizeOf<IntPtr>() == 8);
                continue;
            }
            Assert.Equal(Math.Min(5, limit), count);
            Assert.Equal(new string[] { "a", null!, null!, "b", null! }.Take(count), slots.Take(count));
            Assert.All(slots.Skip(count), value => Assert.Equal("old", value));
            Assert.Equal(new[] { 4, 9, 14, 18, 23 }[count - 1] * sizeof(char), reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
        }
    }

    /// <summary>Publishes only complete list items and withholds replacement arrays on malformed suffixes.</summary>
    [Fact]
    public void InvalidSuffixKeepsTheScalarPublicationBoundary()
    {
        foreach (string suffix in new[] { "\"x\\u0Z11\"]", "\"x\\j\"]", "\"x\t\"]", "\"unterminated", "]", "\"\\", "42]", "nullx]", "nul]", "null0]" })
        {
            byte[] data = Encoding.Unicode.GetBytes("[\"abc\",\"def\",\"ghi\"," + suffix);
            Type error = suffix == "42]" ? typeof(InvalidOperationException) : typeof(FormatException);
            string[] array = null!;
            Assert.Throws(error, () => LuminPackSerializer.DeserializeJson<string[], TestStrictUtf16Length>(data, ref array));
            Assert.Null(array);
            foreach (int size in new[] { 0, 1, 3, 5 })
            {
                var list = Enumerable.Repeat("old", size).ToList();
                var original = list;
                Assert.Throws(error, () => LuminPackSerializer.DeserializeJson<List<string>, TestStrictUtf16Length>(data, ref list));
                Assert.Same(original, list);
                Assert.Equal(new[] { "abc", "def", "ghi" }.Concat(Enumerable.Repeat("old", Math.Max(0, size - 3))), list);
            }
        }
    }

    /// <summary>Checks each separator probe without consuming whitespace, escapes, wrong tokens or partial input.</summary>
    [Fact]
    public void LiteralProbeDeclinesWithoutChangingReaderState()
    {
        bool supported = Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && Unsafe.SizeOf<IntPtr>() == 8;
        foreach (string tail in new[] { ",\"x\\n\"]", ",null]", ", \"next\"]", ",\"unclosed", ",\"bad\t\"]", " ,\"next\"]", "]" })
        {
            ReadOnlySpan<byte> input = Encoding.Unicode.GetBytes("[\"first\"" + tail);
            var reader = new LuminPackJsonReader(ref input, null!);
            reader.TryConsumeArrayStart<TestStrictUtf16Token>();
            Assert.False(reader.TryReadNextStringLiteral<TestStrictUtf8Length>(out _));
            Assert.False(reader.TryReadNextStringLiteral<TestUtf16Token>(out _));
            Assert.Equal(2, reader.Position);
            Assert.Equal(supported, reader.TryReadNextStringLiteral<TestStrictUtf16Token>(out var text));
            if (supported)
                Assert.Equal("first", text.ToString());
            else
            {
                Assert.True(reader.Read<TestStrictUtf16Token>());
                string first = null!;
                reader.Read<TestStrictUtf16Token>(ref first);
            }
            Assert.Equal(16, reader.Position);
            Assert.False(reader.TryReadNextStringLiteral<TestStrictUtf16Token>(out _));
            Assert.Equal(16, reader.Position);
            Assert.Equal(LuminPackJsonReader.JsonTokenType.None, reader.CurrentTokenType);
            Assert.Equal(1, reader.Depth);
        }
    }

    /// <summary>Leaves later text unread until the preceding public insertion and its listeners finish.</summary>
    [Fact]
    public void ObservableListenerRunsBeforeTheNextLiteral()
    {
        byte[] input = Encoding.Unicode.GetBytes("[\"A\",\"B\",\"C\"]");
        var target = new ObservableCollection<string> { "old" };
        var events = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, change) =>
        {
            events.Add(change.Action);
            if (change.NewStartingIndex == 0)
                input[6 * sizeof(char)] = (byte)'Z';
        };
        LuminPackSerializer.DeserializeJson<ObservableCollection<string>, TestStrictUtf16Length>(input, ref target);
        Assert.Equal(new[] { "A", "Z", "C" }, target);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Add,
            NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add }, events);
    }

    /// <summary>Retains the existing interface backing across both list growth and equal array lengths.</summary>
    [Fact]
    public void InterfaceTargetsKeepArrayAndListOwnership()
    {
        string seed = new('q', 8);
        string[] expected = [seed, "", null!, "next", "a\nb", "tail"];
        byte[] input = Encoding.Unicode.GetBytes("[\"qqqqqqqq\",\"\",null,\"next\",\"a\\nb\", \"tail\"]");
        string[] array = [seed, "old", "old", "old", "old", "old"];
        IReadOnlyList<string> view = array;
        LuminPackSerializer.DeserializeJson<IReadOnlyList<string>, TestStrictUtf16Token>(input, ref view);
        Assert.Same(array, view);
        Assert.Same(seed, array[0]);
        Assert.Equal(expected, array);
        var storage = new List<string> { seed, "old" };
        ICollection<string> destination = storage;
        LuminPackSerializer.DeserializeJson<ICollection<string>, LuminPackUtf16LengthOptions>(input, ref destination);
        Assert.Same(storage, destination);
        Assert.Same(seed, storage[0]);
        Assert.Equal(expected, storage);
        Assert.Throws<InvalidOperationException>(() =>
            LuminPackSerializer.DeserializeJson<ICollection<string>, LuminPackUtf16LengthOptions>("[\"ok\",\"new\",42]", ref destination));
        Assert.Equal(new string?[] { "ok", "new", null, "next", "a\nb", "tail" }, storage);
    }

    /// <summary>Publishes a concurrent queue prefix once at, before and after a retained buffer boundary.</summary>
    /// <param name="size">The number of completed items before the failing token.</param>
    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(32)]
    [InlineData(49)]
    public void ConcurrentRefillsKeepCompletedItemsOnError(int size)
    {
        var queue = new ConcurrentQueue<string>(Enumerable.Repeat("previous", 16));
        var original = queue;
        string[] expected = Enumerable.Range(0, size).Select(index => index % 7 == 4 ? null! : "new" + index).ToArray();
        string input = LuminPackSerializer.SerializeJson(expected);
        string malformed = input.Substring(0, input.Length - 1) + ",42]";
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson(malformed, ref queue));
        Assert.Same(original, queue);
        Assert.Equal(expected, queue);
    }

}
#endif
