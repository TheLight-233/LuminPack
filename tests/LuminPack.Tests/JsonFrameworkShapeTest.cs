using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks the public JSON shapes of framework values independently of binary storage.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonFrameworkShapeTest
{
    /// <summary>Checks the named members through a standard JSON reader and reordered UTF-8 input.</summary>
    [Fact]
    public void NamedComponentsReadInAnyOrder()
    {
        var pair = new KeyValuePair<int, string?>(7, null);
        string json = LuminPackSerializer.SerializeJson(pair);
        Assert.Equal("""{"Key":7,"Value":null}""", json);
        Assert.Equal(pair, JsonSerializer.Deserialize<KeyValuePair<int, string?>>(json));
        Assert.Equal(pair, LuminPackSerializer.DeserializeJson<KeyValuePair<int, string?>, StrictUtf8>(
            """{"Value":null,"Extra":{"a":[1,2]},"K\u0065y":7}"""u8));
        const string tuple = """{"Item1":7,"Item2":"yes"}""";
        Assert.Equal(tuple, LuminPackSerializer.SerializeJson((7, "yes")));
        Assert.Equal(tuple, LuminPackSerializer.SerializeJson(Tuple.Create(7, "yes")));
        Assert.Equal((7, "yes"), LuminPackSerializer.DeserializeJson<(int, string)>(
            """{"Item2":"yes","Item1":7}"""));
        Assert.Equal(Tuple.Create(7, "yes"), LuminPackSerializer.DeserializeJson<Tuple<int, string>>(tuple));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<(int, string)>("""{"Item2":"yes"}"""));
    }

    /// <summary>Checks that object keys preserve their fields and that refills use the decoded key.</summary>
    [Fact]
    public void StructuredKeysAndPrioritiesKeepTheirTypes()
    {
        var map = new Dictionary<(int, byte), string> { [(7, 2)] = "seven" };
        const string json = """[{"Key":{"Item1":7,"Item2":2},"Value":"seven"}]""";
        Assert.Equal(json, LuminPackSerializer.SerializeJson(map));
        LuminPackSerializer.DeserializeJson("""[{"Value":"new","Key":{"Item2":3,"Item1":9}}]""", ref map);
        Assert.Equal("new", Assert.Single(map).Value);
        Assert.Equal("new", map[(9, 3)]);
        Assert.Equal("seven", LuminPackSerializer.DeserializeJson<Dictionary<(int, byte), string>, StrictUtf8>(
            Encoding.UTF8.GetBytes(json))[(7, 2)]);
        var queue = new PriorityQueue<int, long>();
        queue.Enqueue(42, long.MinValue);
        const string priority = """[{"Element":42,"Priority":-9223372036854775808}]""";
        Assert.Equal(priority, LuminPackSerializer.SerializeJson(queue));
        var copy = LuminPackSerializer.DeserializeJson<PriorityQueue<int, long>, StrictUtf8>(
            """[{"Priority":-9223372036854775808,"Element":42}]"""u8);
        Assert.True(copy.TryDequeue(out int element, out long rank));
        Assert.Equal(42, element);
        Assert.Equal(long.MinValue, rank);
    }

#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Combines direct and escaped field names, unknown members and later replacements in one object.</summary>
    [Fact]
    public void NamedFieldMatchesRetainTheOriginalDispatch()
    {
        Check<TestUtf8Length>(Encoding.UTF8);
        Check<TestUtf16Length>(Encoding.Unicode);
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Length>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            const string names = """{"Item1":3,"Item2":"first","extra":[false],"Item\u0033":true,"Item2":"last"}""";
            var tuple = LuminPackSerializer.DeserializeJson<(int, string, bool), TOptions>(encoding.GetBytes(names));
            Assert.Equal((3, "last", true), tuple);

            const string members = """{"Key":-13,"Value":null,"Key":9}""";
            var pair = LuminPackSerializer.DeserializeJson<KeyValuePair<int, string?>, TOptions>(encoding.GetBytes(members));
            Assert.Equal(9, pair.Key);
            Assert.Null(pair.Value);

            const string items = """[{"Element":"abc","Priority":3},{"Priority":7,"Elem\u0065nt":"alt"},{"Element":"xyz","Priority":1}]""";
            var queue = LuminPackSerializer.DeserializeJson<PriorityQueue<string, int>, TOptions>(encoding.GetBytes(items));
            Assert.Equal("xyz", queue.Dequeue());
            Assert.Equal("abc", queue.Dequeue());
            Assert.Equal("alt", queue.Dequeue());
        }
    }

    /// <summary>Checks that every truncated field head leaves both the strict reader and the token state intact.</summary>
    [Fact]
    public void PartialFieldHeadsCannotCommitASeparator()
    {
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Length>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            byte[] bytes = encoding.GetBytes("{\"Key\":7,\"Value\":1");
            int step = encoding.GetByteCount("{");
            for (int length = step; length <= bytes.Length; length++)
            {
                ReadOnlySpan<byte> input = bytes.AsSpan(0, length);
                var reader = new LuminPackJsonReader(ref input, new LuminPackReaderOptionalState());
                try
                {
                    Assert.True(reader.Read<TOptions>());
                    int position = reader.Position;
                    byte grammar = reader.GrammarState;
                    bool first = reader.TryReadNamedField<TOptions>("\"Key\":"u8, "\"Key\":");
                    Assert.Equal(length >= 8 * step, first);
                    if (!first)
                    {
                        Assert.Equal(position, reader.Position);
                        Assert.Equal(grammar, reader.GrammarState);
                        Assert.Equal(LuminPackJsonReader.JsonTokenType.ObjectStart, reader.CurrentTokenType);
                        continue;
                    }
                    if (length < 9 * step)
                        continue;
                    Assert.Equal(7, reader.Read<int, TOptions>());
                    position = reader.Position;
                    grammar = reader.GrammarState;
                    var token = reader.CurrentTokenType;
                    bool second = reader.TryReadNamedField<TOptions>(",\"Value\":"u8, ",\"Value\":");
                    Assert.Equal(length == bytes.Length, second);
                    if (!second)
                    {
                        Assert.Equal(position, reader.Position);
                        Assert.Equal(grammar, reader.GrammarState);
                        Assert.Equal(token, reader.CurrentTokenType);
                    }
                }
                finally
                {
                    reader.OptionState.Reset();
                }
            }
        }
    }
#endif

    /// <summary>Verifies rectangular shape inference, empty axes and ragged input rejection.</summary>
    [Fact]
    public void RectangularArraysUseNestedRows()
    {
        var matrix = new int[,] { { 1, 2 }, { 3, 4 } };
        string json = LuminPackSerializer.SerializeJson(matrix);
        Assert.Equal("[[1,2],[3,4]]", json);
        Assert.Equal(4, JsonSerializer.Deserialize<int[][]>(json)![1][1]);
        var copy = LuminPackSerializer.DeserializeJson<int[,], StrictUtf8>("[[1,2],[3,4]]"u8);
        Assert.Equal(3, copy[1, 0]);
        Assert.Equal("[[],[]]", LuminPackSerializer.SerializeJson(new int[2, 0]));
        var empty = LuminPackSerializer.DeserializeJson<int[,]>("[[],[]]");
        Assert.Equal(2, empty.GetLength(0));
        Assert.Equal(0, empty.GetLength(1));
        string?[,,] cube = { { { "one", null } }, { { "two", "three" } } };
        const string text = """[[["one",null]],[["two","three"]]]""";
        Assert.Equal(text, LuminPackSerializer.SerializeJson(cube));
        Assert.Equal("two", LuminPackSerializer.DeserializeJson<string?[,,]>(text)[1, 0, 0]);
        foreach (string invalid in new[]
        {
            "[[1],[2,3]]", "[[],[1]]", "[1,2]", "[[1],null]", "[[1]", "[[[1]]]",
            """{"Lengths":[1,1],"LowerBounds":[0,0],"Values":[1]""",
            """{"Lengths":[1,1],"LowerBounds":[0,0],"Values":[[1]]}"""
        })
        {
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(invalid, ref matrix));
            Assert.Equal(4, matrix[1, 1]);
        }
    }

    /// <summary>Checks mixed compact and spaced rows with pooled storage growth in both encodings.</summary>
    [Fact]
    public void RectangularRowsShareIntegerRunValidation()
    {
        var numbers = Enumerable.Range(-64, 129).ToArray();
        string compact = JsonSerializer.Serialize(numbers);
        string spaced = "[ " + string.Join(", ", numbers) + " ]";
        string document = $"[{compact},{spaced},{compact},{compact}]";
        var matrix = LuminPackSerializer.DeserializeJson<int[,], StrictUtf8>(Encoding.UTF8.GetBytes(document));
        Assert.Equal(4, matrix.GetLength(0));
        Assert.Equal(129, matrix.GetLength(1));
        Assert.Equal(-64, matrix[2, 0]);
        Assert.Equal(64, matrix[3, 128]);
        string canonical = $"[{compact},{compact},{compact},{compact}]";
        Assert.Equal(canonical, LuminPackSerializer.SerializeJson(matrix));
        Assert.Equal(64, LuminPackSerializer.DeserializeJson<int[,]>(canonical)[1, 128]);
        int[,] original = matrix;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson($"[{compact},[1]]", ref matrix));
        Assert.Same(original, matrix);
    }

    /// <summary>Checks null layers and ordinary object members that might be mistaken for a wrapper.</summary>
    [Fact]
    public void LazyNullMarkersCannotHideValues()
    {
        var model = new Lazy<Dictionary<string, string?>>(() => new() { ["Value"] = null, ["$lazyNull"] = "present" });
        string json = LuminPackSerializer.SerializeJson(model);
        Assert.Equal("""{"Value":null,"$lazyNull":"present"}""", json);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<Dictionary<string, string?>>>(json).Value["Value"]);
        var absent = new Lazy<Dictionary<string, string?>?>(() => null);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<Dictionary<string, string?>?>>(
            LuminPackSerializer.SerializeJson(absent)).Value);
        var first = new Lazy<Lazy<string?>?>(() => null);
        var second = new Lazy<Lazy<string?>?>(() => new Lazy<string?>(() => null));
        var firstJson = LuminPackSerializer.SerializeJson(first);
        var secondJson = LuminPackSerializer.SerializeJson(second);
        Assert.NotEqual(firstJson, secondJson);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<Lazy<string?>?>>(firstJson).Value);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<Lazy<string?>?>>(secondJson).Value!.Value);
        const string ordinary = "\"$lazy:null:1\"";
        Assert.Equal(ordinary, LuminPackSerializer.SerializeJson(new Lazy<string>("$lazy:null:1")));
        Assert.Equal("$lazy:null:1", LuminPackSerializer.DeserializeJson<Lazy<string>>(ordinary).Value);
        var segment = new Lazy<ArraySegment<int>>(() => default);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<ArraySegment<int>>>(
            LuminPackSerializer.SerializeJson(segment)).Value.Array);
        var immutable = new Lazy<ImmutableArray<int>>(() => default);
        Assert.True(LuminPackSerializer.DeserializeJson<Lazy<ImmutableArray<int>>>(
            LuminPackSerializer.SerializeJson(immutable)).Value.IsDefault);
        Assert.Equal("[]", LuminPackSerializer.SerializeJson(new Lazy<ImmutableArray<int>>(ImmutableArray<int>.Empty)));
        var array = new Lazy<int[]?>(() => null);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<int[]?>>(LuminPackSerializer.SerializeJson(array)).Value);
        var nullable = new Lazy<int?>(() => null);
        Assert.Null(LuminPackSerializer.DeserializeJson<Lazy<int?>>(LuminPackSerializer.SerializeJson(nullable)).Value);
    }
}
