using System.Collections;
using System.Collections.Concurrent;
using System.Text;
using System.Runtime.CompilerServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Generated;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.WireCompatibility;

/// <summary>Provides wire fixtures functionality.</summary>
internal static partial class WireFixtures
{
    private const bool Utf8Length = false;
    private const bool Utf16Length = true;

    /// <summary>Registers the closed binary fixture operations used by the generic wire harness.</summary>
    [ModuleInitializer]
    internal static unsafe void RegisterFixtures()
    {
        LuminPackSerializer.Register<int, LuminPackUtf8LengthOptions>(WriteFixture0<LuminPackUtf8LengthOptions>, ReadFixture0<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<int, LuminPackUtf16LengthOptions>(WriteFixture0<LuminPackUtf16LengthOptions>, ReadFixture0<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<string, LuminPackUtf8LengthOptions>(WriteFixture1<LuminPackUtf8LengthOptions>, ReadFixture1<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<string, LuminPackUtf16LengthOptions>(WriteFixture1<LuminPackUtf16LengthOptions>, ReadFixture1<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<int[], LuminPackUtf8LengthOptions>(WriteFixture2<LuminPackUtf8LengthOptions>, ReadFixture2<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<int[], LuminPackUtf16LengthOptions>(WriteFixture2<LuminPackUtf16LengthOptions>, ReadFixture2<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<List<string>, LuminPackUtf8LengthOptions>(WriteFixture3<LuminPackUtf8LengthOptions>, ReadFixture3<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<List<string>, LuminPackUtf16LengthOptions>(WriteFixture3<LuminPackUtf16LengthOptions>, ReadFixture3<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<string[], LuminPackUtf8LengthOptions>(WriteFixture4<LuminPackUtf8LengthOptions>, ReadFixture4<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<string[], LuminPackUtf16LengthOptions>(WriteFixture4<LuminPackUtf16LengthOptions>, ReadFixture4<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<Dictionary<string, int>, LuminPackUtf8LengthOptions>(WriteFixture5<LuminPackUtf8LengthOptions>, ReadFixture5<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<Dictionary<string, int>, LuminPackUtf16LengthOptions>(WriteFixture5<LuminPackUtf16LengthOptions>, ReadFixture5<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<Queue<int>, LuminPackUtf8LengthOptions>(WriteFixture6<LuminPackUtf8LengthOptions>, ReadFixture6<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<Queue<int>, LuminPackUtf16LengthOptions>(WriteFixture6<LuminPackUtf16LengthOptions>, ReadFixture6<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<Stack<int>, LuminPackUtf8LengthOptions>(WriteFixture7<LuminPackUtf8LengthOptions>, ReadFixture7<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<Stack<int>, LuminPackUtf16LengthOptions>(WriteFixture7<LuminPackUtf16LengthOptions>, ReadFixture7<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<BitArray, LuminPackUtf8LengthOptions>(WriteFixture8<LuminPackUtf8LengthOptions>, ReadFixture8<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<BitArray, LuminPackUtf16LengthOptions>(WriteFixture8<LuminPackUtf16LengthOptions>, ReadFixture8<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<StringBuilder, LuminPackUtf8LengthOptions>(WriteFixture9<LuminPackUtf8LengthOptions>, ReadFixture9<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<StringBuilder, LuminPackUtf16LengthOptions>(WriteFixture9<LuminPackUtf16LengthOptions>, ReadFixture9<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<int[,], LuminPackUtf8LengthOptions>(WriteFixture10<LuminPackUtf8LengthOptions>, ReadFixture10<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<int[,], LuminPackUtf16LengthOptions>(WriteFixture10<LuminPackUtf16LengthOptions>, ReadFixture10<LuminPackUtf16LengthOptions>);
        LuminPackSerializer.Register<WireModel, LuminPackUtf8LengthOptions>(WriteFixture11<LuminPackUtf8LengthOptions>, ReadFixture11<LuminPackUtf8LengthOptions>);
        LuminPackSerializer.Register<WireModel, LuminPackUtf16LengthOptions>(WriteFixture11<LuminPackUtf16LengthOptions>, ReadFixture11<LuminPackUtf16LengthOptions>);
#if LUMINPACK_NEXT_WIRE
        LuminPackSerializer.Register<TimeZoneInfo, LuminPackUtf16LengthOptions>(WriteTimeZone, ReadTimeZone);
#endif
    }

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture0<TOptions>(ref LuminPackWriter state, in int value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<int, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture0<TOptions>(ref LuminPackReader state, ref int value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<int, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture1<TOptions>(ref LuminPackWriter state, in string value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<string, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture1<TOptions>(ref LuminPackReader state, ref string value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<string, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture2<TOptions>(ref LuminPackWriter state, in int[] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<int[], TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture2<TOptions>(ref LuminPackReader state, ref int[] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<int[], TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture3<TOptions>(ref LuminPackWriter state, in List<string> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<List<string>, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture3<TOptions>(ref LuminPackReader state, ref List<string> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<List<string>, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture4<TOptions>(ref LuminPackWriter state, in string[] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<string[], TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture4<TOptions>(ref LuminPackReader state, ref string[] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<string[], TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture5<TOptions>(ref LuminPackWriter state, in Dictionary<string, int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<Dictionary<string, int>, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture5<TOptions>(ref LuminPackReader state, ref Dictionary<string, int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<Dictionary<string, int>, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture6<TOptions>(ref LuminPackWriter state, in Queue<int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<Queue<int>, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture6<TOptions>(ref LuminPackReader state, ref Queue<int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<Queue<int>, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture7<TOptions>(ref LuminPackWriter state, in Stack<int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<Stack<int>, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture7<TOptions>(ref LuminPackReader state, ref Stack<int> value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<Stack<int>, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture8<TOptions>(ref LuminPackWriter state, in BitArray value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<BitArray, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture8<TOptions>(ref LuminPackReader state, ref BitArray value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<BitArray, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture9<TOptions>(ref LuminPackWriter state, in StringBuilder value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<StringBuilder, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture9<TOptions>(ref LuminPackReader state, ref StringBuilder value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<StringBuilder, TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture10<TOptions>(ref LuminPackWriter state, in int[,] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<int[,], TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture10<TOptions>(ref LuminPackReader state, ref int[,] value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<int[,], TOptions>(ref state, ref value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void WriteFixture11<TOptions>(ref LuminPackWriter state, in WireModel value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Serialize<WireModel, TOptions>(ref state, in value);

    /// <summary>Invokes the concrete fixture operation for one closed profile.</summary>
    /// <typeparam name="TOptions">The fixture encoding profile.</typeparam>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The fixture payload.</param>
    private static void ReadFixture11<TOptions>(ref LuminPackReader state, ref WireModel value) where TOptions : struct, ILuminPackOptions
        => LuminPackSerializer.Deserialize<WireModel, TOptions>(ref state, ref value);

#if LUMINPACK_NEXT_WIRE
    /// <summary>Writes one closed time-zone fixture using its established UTF-16 profile.</summary>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The system or custom fixture zone.</param>
    private static void WriteTimeZone(ref LuminPackWriter state, in TimeZoneInfo value)
        => LuminPackSerializer.Serialize<TimeZoneInfo, LuminPackUtf16LengthOptions>(ref state, in value);

    /// <summary>Reads a closed time-zone fixture using its established UTF-16 profile.</summary>
    /// <param name="state">The original operation state.</param>
    /// <param name="value">The destination fixture zone.</param>
    private static void ReadTimeZone(ref LuminPackReader state, ref TimeZoneInfo value)
        => LuminPackSerializer.Deserialize<TimeZoneInfo, LuminPackUtf16LengthOptions>(ref state, ref value);

    /// <summary>Uses a custom zone with a catalog ID so the fixture requires an explicit snapshot.</summary>
    /// <returns>The complete sender-side custom zone.</returns>
    private static TimeZoneInfo CreateCustomZone() =>
        TimeZoneInfo.CreateCustomTimeZone("UTC", TimeSpan.FromMinutes(345), "Fixture custom", "Fixture standard");
#endif


    /// <summary>Writes  to the current output.</summary>
    /// <param name="directory">The directory used by this operation.</param>
    internal static void Write(string directory)
    {
        Put(directory, "int", -123456789);
        Put(directory, "string-utf8", "Unity \u2194 .NET 8 \uD83D\uDE00", Utf8Length);
        Put(directory, "string-utf16", "Unity \u2194 .NET 8 \uD83D\uDE00", Utf16Length);
        Put(directory, "int-array", Enumerable.Range(-32, 97).Select(x => x * 17).ToArray());
        Put(directory, "string-list", new List<string> { "alpha", "\u4E2D\u6587", "\uD83D\uDE00", string.Empty });
        Put(directory, "string-null-empty", new List<string> { null!, string.Empty, "x" });
        PutVarIntList<LuminPackUtf16VarIntOptions>(directory, "string-varint-utf16");
        PutVarIntList<LuminPackUtf8VarIntOptions>(directory, "string-varint-utf8");
        Put(directory, "short-ascii", Enumerable.Range(4, 13).Select(n => new string('x', n)).ToArray(), Utf8Length);
        Put(directory, "medium-ascii", Enumerable.Range(17, 16).Select(n => new string('x', n)).ToArray(), Utf8Length);
        Put(directory, "short-unicode", new[] { "\u4E2D\u6587", "\u73A9\u5BB6_00001_\uD83D\uDE00", "A\0B\u007fC", "\u00E9clair" }, Utf8Length);
        Put(directory, "dictionary", new Dictionary<string, int> { ["one"] = 1, ["\u4E2D\u6587"] = 2 });
#if LUMINPACK_NEXT_WIRE
        File.WriteAllBytes(Path.Combine(directory, "protobuf-move.bin"), LuminPackSerializer.Serialize(
            new WireProtobufMove { EntityId = 150, Tick = 42, Dx = -9, Dy = int.MinValue, Facing = 0, Moving = true }));
        File.WriteAllBytes(Path.Combine(directory, "dictionary-string.json"), JsonDictionaryBytes());
        File.WriteAllText(Path.Combine(directory, "dictionary-integer.json"),
            LuminPackSerializer.SerializeJson(new Dictionary<int, bool> { [5] = true, [-7] = false }));
        var shapes = new JsonFrameworkShapes
        {
            Pair = new(1, "one"), Tuple = (2, 3), Map = new() { [(4, 5)] = 6 },
            Heap = new(), Grid = new int[,] { { 7, 8 }, { 9, 10 } }, Empty = new int[0, 2],
            Lazy = new(11), PresentNull = new(() => null)
        };
        shapes.Heap.Enqueue("low", 3);
        File.WriteAllText(Path.Combine(directory, "framework-shapes.json"), LuminPackSerializer.SerializeJson(shapes));
        File.WriteAllText(Path.Combine(directory, "references.json"), ReferenceJson());
        File.WriteAllText(Path.Combine(directory, "union-hash.json"), LuminPackSerializer.SerializeJson<Choice>(new Selected { Value = 123 }));
        WriteBagFixtures(directory);
        WriteStackFixtures(directory);
        WriteVersionFixtures(directory);
        WriteRecursivePackedFixture(directory);
        File.WriteAllBytes(Path.Combine(directory, "date-time-offset.bin"), LuminPackSerializer.Serialize(Timestamps()));
#endif
        Put(directory, "queue", CreateQueue());
        Put(directory, "stack", CreateStack());
        Put(directory, "bit-array", new BitArray(new[] { true, false, true, true, false, false, true, true, false }));
        Put(directory, "string-builder", new StringBuilder("Unity-LuminPack-\u754C-\uD83D\uDE00"));
        Put(directory, "multi-array", CreateGrid());
        Put(directory, "generated-model", CreateModel());
#if LUMINPACK_NEXT_WIRE
        Put(directory, "time-zone-system", TimeZoneInfo.Utc, Utf16Length);
        Put(directory, "time-zone-custom", CreateCustomZone(), Utf16Length);
#endif
    }

#if LUMINPACK_NEXT_WIRE
    /// <summary>Includes offsets of both signs and nonzero subsecond ticks.</summary>
    /// <returns>The values encoded in the portable timestamp fixture.</returns>
    private static DateTimeOffset[] Timestamps() =>
    [
        new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.FromMinutes(-210)).AddTicks(1234567),
        new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.FromHours(8)).AddTicks(1234567)
    ];
#endif

    /// <summary>Verifies verify.</summary>
    /// <param name="directory">The directory used by this operation.</param>
    internal static void Verify(string directory)
    {
#if LUMINPACK_NEXT_WIRE
        var move = LuminPackSerializer.Deserialize<WireProtobufMove>(File.ReadAllBytes(Path.Combine(directory, "protobuf-move.bin")));
        Check(move is { EntityId: 150, Tick: 42, Dx: -9, Dy: int.MinValue, Facing: 0, Moving: true }, "protobuf-move.bin");
        VerifyBagFixtures(directory);
        VerifyStackFixtures(directory);
        VerifyJsonDictionary(directory);
        var shapes = LuminPackSerializer.DeserializeJson<JsonFrameworkShapes, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "framework-shapes.json")));
        Check(shapes.Pair is { Key: 1, Value: "one" } && shapes.Tuple == (2, 3) && shapes.Map[(4, 5)] == 6 &&
            shapes.Heap.TryDequeue(out var name, out int priority) && name == "low" && priority == 3 &&
            shapes.Grid[1, 0] == 9 && shapes.Empty.GetLength(1) == 2 && shapes.Lazy.Value == 11 &&
            shapes.PresentNull is { Value: null }, "framework-shapes.json");
        VerifyReferenceJson(directory);
        Check(LuminPackSerializer.DeserializeJson<Choice, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "union-hash.json"))) is Selected { Value: 123 }, "union-hash.json");
        VerifyVersionFixtures(directory);
        VerifyRecursivePackedFixture(directory);
        var timestamps = LuminPackSerializer.Deserialize<DateTimeOffset[]>(File.ReadAllBytes(Path.Combine(directory, "date-time-offset.bin")));
        Check(timestamps.Length == Timestamps().Length && timestamps.Zip(Timestamps()).All(pair => pair.First.EqualsExact(pair.Second)),
            "timestamp UTC ticks and offsets");
        VerifyTaggedAutomaticFixtures(directory);
#endif
        VerifyWrittenBytes(directory);
        Check(Get<int>(directory, "int") == -123456789, "int");
        Check(Get<string>(directory, "string-utf8", Utf8Length) == "Unity \u2194 .NET 8 \uD83D\uDE00", "string-utf8");
        Check(Get<string>(directory, "string-utf16", Utf16Length) == "Unity \u2194 .NET 8 \uD83D\uDE00", "string-utf16");
        Check(Get<int[]>(directory, "int-array").SequenceEqual(Enumerable.Range(-32, 97).Select(x => x * 17)), "int-array");
        var strings = Get<List<string>>(directory, "string-list");
        Check(strings.Count == 4 && strings[0] == "alpha" && strings[1] == "\u4E2D\u6587" && strings[2] == "\uD83D\uDE00" && strings[3] == "", "string-list");
        var nullEmpty = Get<List<string>>(directory, "string-null-empty");
        Check(nullEmpty.Count == 3 && nullEmpty[0] == null && nullEmpty[1] == "" && nullEmpty[2] == "x", "string-null-empty");
        Check(ReadVarIntList<LuminPackUtf16VarIntOptions>(File.ReadAllBytes(Path.Combine(directory, "string-varint-utf16.bin"))).SequenceEqual(VarIntStrings()), "string-varint-utf16");
        Check(ReadVarIntList<LuminPackUtf8VarIntOptions>(File.ReadAllBytes(Path.Combine(directory, "string-varint-utf8.bin"))).SequenceEqual(VarIntStrings()), "string-varint-utf8");
        Check(Get<string[]>(directory, "short-ascii", Utf8Length)
            .SequenceEqual(Enumerable.Range(4, 13).Select(n => new string('x', n))), "short-ascii");
        Check(Get<string[]>(directory, "medium-ascii", Utf8Length)
            .SequenceEqual(Enumerable.Range(17, 16).Select(n => new string('x', n))), "medium-ascii");
        Check(Get<string[]>(directory, "short-unicode", Utf8Length)
            .SequenceEqual(new[] { "\u4E2D\u6587", "\u73A9\u5BB6_00001_\uD83D\uDE00", "A\0B\u007fC", "\u00E9clair" }), "short-unicode");
        var dictionary = Get<Dictionary<string, int>>(directory, "dictionary");
        Check(dictionary.Count == 2 && dictionary["\u4E2D\u6587"] == 2, "dictionary");
        Check(Get<Queue<int>>(directory, "queue").SequenceEqual(CreateQueue()), "queue");
        Check(Get<Stack<int>>(directory, "stack").SequenceEqual(CreateStack()), "stack");
        Check(Get<BitArray>(directory, "bit-array").Cast<bool>().SequenceEqual(new[] { true, false, true, true, false, false, true, true, false }), "bit-array");
        Check(Get<StringBuilder>(directory, "string-builder").ToString() == "Unity-LuminPack-\u754C-\uD83D\uDE00", "string-builder");
        var grid = Get<int[,]>(directory, "multi-array");
        Check(grid.GetLength(0) == 3 && grid.GetLength(1) == 4 && grid[2, 3] == 203, "multi-array");
        var model = Get<WireModel>(directory, "generated-model");
        Check(model.Id == 42 && model.Name == "wire" && model.Stats.Health == 900 && model.Stats.Alive && model.Values.SequenceEqual(new[] { 3, 5, 8 }), "generated-model");
#if LUMINPACK_NEXT_WIRE
        Check(ReferenceEquals(Get<TimeZoneInfo>(directory, "time-zone-system", Utf16Length), TimeZoneInfo.Utc), "time-zone-system");
        Check(Get<TimeZoneInfo>(directory, "time-zone-custom", Utf16Length).ToSerializedString() == CreateCustomZone().ToSerializedString(), "time-zone-custom");
#endif
    }

#if LUMINPACK_NEXT_WIRE
    /// <summary>Stores one stack in top-first enumeration order in both formats.</summary>
    /// <param name="directory">The destination fixture directory.</param>
    private static void WriteStackFixtures(string directory)
    {
        var stack = new ConcurrentStack<int>(new[] { 0, -2, 3, 3, 999 });
        File.WriteAllBytes(Path.Combine(directory, "concurrent-stack.bin"),
            LuminPackSerializer.Serialize<ConcurrentStack<int>, LuminPackUtf8LengthOptions>(stack));
        var json = new System.Buffers.ArrayBufferWriter<byte>();
        LuminPackSerializer.SerializeJson<ConcurrentStack<int>, LuminPackUtf8LengthOptions>(stack, json);
        File.WriteAllBytes(Path.Combine(directory, "concurrent-stack.json"), json.WrittenSpan.ToArray());
    }

    /// <summary>Verifies the exact binary order and both pop sequences, including an existing target.</summary>
    /// <param name="directory">The retained fixture directory.</param>
    private static void VerifyStackFixtures(string directory)
    {
        int[] topFirst = { 999, 3, 3, -2, 0 };
        var bytes = File.ReadAllBytes(Path.Combine(directory, "concurrent-stack.bin"));
        Check(bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<int[], LuminPackUtf8LengthOptions>(topFirst)), "concurrent-stack.bin order");
        var binary = new ConcurrentStack<int>(new[] { 42 });
        var retained = binary;
        LuminPackSerializer.Deserialize<ConcurrentStack<int>, LuminPackUtf8LengthOptions>(bytes, ref binary);
        ConcurrentStack<int> json = null!;
        LuminPackSerializer.DeserializeJson<ConcurrentStack<int>, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "concurrent-stack.json")), ref json);
        Check(ReferenceEquals(retained, binary), "concurrent-stack.bin reuse");
        foreach (int expected in topFirst)
        {
            Check(binary.TryPop(out int value) && value == expected, "concurrent-stack.bin pop order");
            Check(json.TryPop(out int item) && item == expected, "concurrent-stack.json pop order");
        }
        Check(binary.IsEmpty && json.IsEmpty, "concurrent-stack count");
    }

    /// <summary>Retains the binary and UTF-8 Add order of one local queue, including a duplicate.</summary>
    /// <param name="directory">The destination fixture directory.</param>
    private static void WriteBagFixtures(string directory)
    {
        var bag = new ConcurrentBag<int>(new[] { 0, 1, -2, 1, 999 });
        File.WriteAllBytes(Path.Combine(directory, "concurrent-bag.bin"),
            LuminPackSerializer.Serialize<ConcurrentBag<int>, LuminPackUtf8LengthOptions>(bag));
        var json = new System.Buffers.ArrayBufferWriter<byte>();
        LuminPackSerializer.SerializeJson<ConcurrentBag<int>, LuminPackUtf8LengthOptions>(bag, json);
        File.WriteAllBytes(Path.Combine(directory, "concurrent-bag.json"), json.WrittenSpan.ToArray());
    }

    /// <summary>Checks that both fixtures reconstruct the original local take order.</summary>
    /// <param name="directory">The retained fixture directory.</param>
    private static void VerifyBagFixtures(string directory)
    {
        ConcurrentBag<int> binary = null!;
        LuminPackSerializer.Deserialize<ConcurrentBag<int>, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "concurrent-bag.bin")), ref binary);
        var json = new ConcurrentBag<int> { 13 };
        var retained = json;
        LuminPackSerializer.DeserializeJson<ConcurrentBag<int>, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "concurrent-bag.json")), ref json);
        Check(ReferenceEquals(retained, json), "concurrent-bag.json reuse");
        foreach (int expected in new[] { 999, 1, -2, 1, 0 })
        {
            Check(binary.TryTake(out int value) && value == expected, "concurrent-bag.bin take order");
            Check(json.TryTake(out int item) && item == expected, "concurrent-bag.json take order");
        }
        Check(binary.IsEmpty && json.IsEmpty, "concurrent-bag count");
    }

    /// <summary>Writes the string-key fixture directly into the UTF-8 destination.</summary>
    /// <returns>The exact property names, escapes and values emitted by the generated formatter.</returns>
    private static byte[] JsonDictionaryBytes()
    {
        var output = new System.Buffers.ArrayBufferWriter<byte>();
        var map = new Dictionary<string, int> { ["one"] = 1, ["a\"b"] = 2 };
        LuminPackSerializer.SerializeJson<Dictionary<string, int>, LuminPackUtf8LengthOptions>(map, output);
        return output.WrittenSpan.ToArray();
    }

    /// <summary>Reads both stored JSON forms through the shipped dictionary formatter.</summary>
    /// <param name="directory">The fixture directory.</param>
    private static void VerifyJsonDictionary(string directory)
    {
        var numbers = LuminPackSerializer.DeserializeJson<Dictionary<int, bool>, LuminPackUtf8LengthOptions>(
            File.ReadAllBytes(Path.Combine(directory, "dictionary-integer.json")));
        Check(numbers.Count == 2 && numbers[5] && !numbers[-7], "dictionary-integer.json");
        foreach (string name in new[] { "dictionary-string.json", "dictionary-string-pairs.json" })
        {
            Dictionary<string, int> map = null!;
            LuminPackSerializer.DeserializeJson<Dictionary<string, int>, LuminPackUtf8LengthOptions>(
                File.ReadAllBytes(Path.Combine(directory, name)), ref map);
            Check(map.Count == 2 && map["one"] == 1 && map["a\"b"] == 2, name);
        }
    }
#endif

    /// <summary>Compares newly emitted records with retained fixture bytes without modifying the baseline.</summary>
    /// <param name="directory">The retained fixture directory.</param>
    private static void VerifyWrittenBytes(string directory)
    {
        string temporary = Path.Combine(Path.GetTempPath(), "LuminPackWire-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            Write(temporary);
            foreach (string file in Directory.EnumerateFiles(temporary))
                Check(File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory, Path.GetFileName(file)))), Path.GetFileName(file) + " written bytes");
        }
        finally { Directory.Delete(temporary, true); }
    }

    /// <summary>Provides null, empty, Latin-1, Unicode and multi-byte header fixture records.</summary>
    /// <returns>The independently retained variable-header list fixture.</returns>
    private static List<string?> VarIntStrings() => new() { null, "", "a", "\u00E9", "\u4E2D", "\uD83D\uDE00", new string('a', 64) };

    /// <summary>Writes the opt-in list fixture without changing any established fixed-profile fixture.</summary>
    /// <typeparam name="TOptions">The selected variable-header encoding.</typeparam>
    /// <param name="directory">The fixture destination.</param>
    /// <param name="name">The fixture name.</param>
    private static void PutVarIntList<TOptions>(string directory, string name) where TOptions : struct, ILuminPackOptions
        => File.WriteAllBytes(Path.Combine(directory, name + ".bin"), LuminPackSerializer.Serialize<List<string?>, TOptions>(VarIntStrings()));
    /// <summary>Reads the concrete list fixture using its statically selected VarInt profile.</summary>
    /// <typeparam name="TOptions">The VarInt encoding profile.</typeparam>
    /// <param name="bytes">The fixture bytes.</param>
    /// <returns>The decoded list.</returns>
    private static List<string?> ReadVarIntList<TOptions>(byte[] bytes) where TOptions : struct, ILuminPackOptions
    {
        List<string?> value = null!;
        LuminPackSerializer.Deserialize<List<string?>, TOptions>(bytes, ref value);
        return value;
    }

    /// <summary>Creates queue from the supplied input.</summary>
    /// <returns>The result of the operation.</returns>
    private static Queue<int> CreateQueue()
    {
        var value = new Queue<int>(8);
        for (var i = 0; i < 8; i++) value.Enqueue(i);
        for (var i = 0; i < 3; i++) value.Dequeue();
        for (var i = 8; i < 14; i++) value.Enqueue(i);
        return value;
    }

    /// <summary>Creates stack from the supplied input.</summary>
    /// <returns>The result of the operation.</returns>
    private static Stack<int> CreateStack()
    {
        var value = new Stack<int>();
        value.Push(10); value.Push(20); value.Push(30); value.Push(40);
        return value;
    }

    /// <summary>Creates grid from the supplied input.</summary>
    /// <returns>The result of the operation.</returns>
    private static int[,] CreateGrid()
    {
        var value = new int[3, 4];
        for (var x = 0; x < 3; x++)
            for (var y = 0; y < 4; y++)
                value[x, y] = x * 100 + y;
        return value;
    }

    /// <summary>Initializes semantic fields and otherwise unspecified Native padding for retained byte fixtures.</summary>
    /// <param name="value">The actual source storage consumed by the native serializer.</param>
    private static void InitializeStats(ref WireStats value)
    {
        Unsafe.InitBlockUnaligned(ref Unsafe.As<WireStats, byte>(ref value), 0, (uint)Unsafe.SizeOf<WireStats>());
        value.Health = 900;
        value.Experience = 123456789;
        value.Speed = 3.5f;
        value.Accuracy = 0.975;
        value.Alive = true;
    }

    /// <summary>Creates model from the supplied input.</summary>
    /// <returns>The result of the operation.</returns>
    private static WireModel CreateModel()
    {
        var value = new WireModel
        {
            Id = 42,
            Name = "wire",
            Values = new List<int> { 3, 5, 8 }
        };
        InitializeStats(ref value.Stats);
        return value;
    }

    /// <summary>Verifies put.</summary>
    /// <param name="directory">The directory used by this operation.</param>
    /// <param name="name">The name used by this operation.</param>
    /// <param name="value">The value consumed or produced by this operation.</param>
    /// <param name="utf16">Whether this fixture selects the closed UTF-16 length profile.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    private static void Put<T>(string directory, string name, T value, bool utf16 = false)
    {
        var writerBuffer = LuminBufferWriterPool.Rent();
        try
        {
            var state = new LuminPackWriterOptionalState();
            var writer = new LuminPackWriter(writerBuffer, state);
            if (utf16) LuminPackSerializer.Serialize<T, LuminPackUtf16LengthOptions>(ref writer, in value);
            else LuminPackSerializer.Serialize<T, LuminPackUtf8LengthOptions>(ref writer, in value);
            writerBuffer.CompleteWrite(writer.CurrentIndex);
            File.WriteAllBytes(Path.Combine(directory, name + ".bin"), writerBuffer.GetSpan().ToArray());
            state.Reset();
        }
        finally
        {
            LuminBufferWriterPool.Return(writerBuffer);
        }
    }

    /// <summary>Obtains the requested value from the supplied input.</summary>
    /// <param name="directory">The directory used by this operation.</param>
    /// <param name="name">The name used by this operation.</param>
    /// <param name="utf16">Whether this fixture selects the closed UTF-16 length profile.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    private static T Get<T>(string directory, string name, bool utf16 = false) => utf16
        ? LuminPackSerializer.Deserialize<T, LuminPackUtf16LengthOptions>(File.ReadAllBytes(Path.Combine(directory, name + ".bin")))
        : LuminPackSerializer.Deserialize<T, LuminPackUtf8LengthOptions>(File.ReadAllBytes(Path.Combine(directory, name + ".bin")));

    /// <summary>Checks  against the operation's requirements.</summary>
    /// <param name="condition">The condition used by this operation.</param>
    /// <param name="name">The name used by this operation.</param>
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Wire fixture failed: " + name);
    }
}

/// <summary>Provides wire model functionality.</summary>
[LuminPackable]
public sealed class WireModel
{
    /// <summary>Stores the id.</summary>
    public int Id;
    /// <summary>Stores the name.</summary>
    public string Name = null!;
    /// <summary>Stores the stats.</summary>
    public WireStats Stats;
    /// <summary>Stores the values.</summary>
    public List<int> Values = null!;
}

/// <summary>Provides wire stats functionality.</summary>
[LuminPackOption(StructLayout = LuminPackStructLayout.Native)]
public struct WireStats
{
    /// <summary>Stores the health.</summary>
    public int Health;
    /// <summary>Stores the experience.</summary>
    public long Experience;
    /// <summary>Stores the speed.</summary>
    public float Speed;
    /// <summary>Stores the accuracy.</summary>
    public double Accuracy;
    /// <summary>Stores the alive.</summary>
    public bool Alive;
}

#if LUMINPACK_NEXT_WIRE
/// <summary>Matches the proto3 Move fixture independently encoded with Google.Protobuf.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class WireProtobufMove
{
    /// <summary>The uint32 entity key.</summary>
    [LuminPackOrder(1)] public uint EntityId { get; set; }
    /// <summary>The uint32 simulation tick.</summary>
    [LuminPackOrder(2)] public uint Tick;
    /// <summary>The sint32 horizontal offset.</summary>
    [LuminPackOrder(3, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dx;
    /// <summary>The sint32 vertical offset.</summary>
    [LuminPackOrder(4, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dy;
    /// <summary>The optional int32 direction, including an explicit zero.</summary>
    [LuminPackOrder(5)] public int? Facing;
    /// <summary>The Boolean movement flag.</summary>
    [LuminPackOrder(6)] public bool Moving;
}

/// <summary>Exercises framework JSON shapes inside an ordinary generated record.</summary>
[LuminPackable]
public sealed class JsonFrameworkShapes
{
    /// <summary>A standalone pair.</summary>
    public KeyValuePair<int, string> Pair;
    /// <summary>A positional tuple.</summary>
    public (int, int) Tuple;
    /// <summary>A structured dictionary key.</summary>
    public Dictionary<(int, int), int> Map = null!;
    /// <summary>A priority queue with explicit priorities.</summary>
    public PriorityQueue<string, int> Heap = null!;
    /// <summary>A zero-based matrix.</summary>
    public int[,] Grid = null!;
    /// <summary>An empty axis hiding another dimension.</summary>
    public int[,] Empty = null!;
    /// <summary>A present integer.</summary>
    public Lazy<int> Lazy = null!;
    /// <summary>A present null string.</summary>
    public Lazy<string?> PresentNull = null!;
}
#endif
