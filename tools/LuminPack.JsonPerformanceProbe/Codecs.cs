extern alias SaveBenchmark;

using LuminPack;
using LuminPack.Utility;
using SaveBenchmark::LuminPackBenchmark;
using Strict = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace JsonPerformanceProbe;

internal delegate int Decode<T>(byte[] data, ref T value);

internal sealed record Codec<T>(Decode<T> Read, Action<T, LuminBufferWriter> Write) where T : class;

// Keep the closed serializer calls visible to the Next generator. An open generic
// helper here would measure fallback registration instead of the generated entry.
internal static class Codecs
{
    internal static readonly Codec<CharacterSaveData> Save = new(CharacterSaveJson.Read, CharacterSaveJson.Write);

    internal static readonly Codec<int[]> Integers = new(
        static (byte[] data, ref int[] value) => LuminPackSerializer.DeserializeJson<int[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<int[], Strict>(value, buffer));

    internal static readonly Codec<long[]> Longs = new(
        static (byte[] data, ref long[] value) => LuminPackSerializer.DeserializeJson<long[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<long[], Strict>(value, buffer));

    internal static readonly Codec<double[]> Doubles = new(
        static (byte[] data, ref double[] value) => LuminPackSerializer.DeserializeJson<double[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<double[], Strict>(value, buffer));

    internal static readonly Codec<float[]> Singles = new(
        static (byte[] data, ref float[] value) => LuminPackSerializer.DeserializeJson<float[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<float[], Strict>(value, buffer));

    internal static readonly Codec<bool[]> Booleans = new(
        static (byte[] data, ref bool[] value) => LuminPackSerializer.DeserializeJson<bool[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<bool[], Strict>(value, buffer));

    internal static readonly Codec<string> Text = new(
        static (byte[] data, ref string value) => LuminPackSerializer.DeserializeJson<string, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<string, Strict>(value, buffer));

    internal static readonly Codec<string[]> Strings = new(
        static (byte[] data, ref string[] value) => LuminPackSerializer.DeserializeJson<string[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<string[], Strict>(value, buffer));

    internal static readonly Codec<List<int>> ListOfInt = new(
        static (byte[] data, ref List<int> value) => LuminPackSerializer.DeserializeJson<List<int>, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<List<int>, Strict>(value, buffer));

    internal static readonly Codec<List<string>> ListOfString = new(
        static (byte[] data, ref List<string> value) => LuminPackSerializer.DeserializeJson<List<string>, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<List<string>, Strict>(value, buffer));

    internal static readonly Codec<List<double>> ListOfDouble = new(
        static (byte[] data, ref List<double> value) => LuminPackSerializer.DeserializeJson<List<double>, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<List<double>, Strict>(value, buffer));

    internal static readonly Codec<Row[]> Rows = new(
        static (byte[] data, ref Row[] value) => LuminPackSerializer.DeserializeJson<Row[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<Row[], Strict>(value, buffer));

    internal static readonly Codec<List<Row>> ListOfRow = new(
        static (byte[] data, ref List<Row> value) => LuminPackSerializer.DeserializeJson<List<Row>, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<List<Row>, Strict>(value, buffer));

    internal static readonly Codec<Point[]> Points = new(
        static (byte[] data, ref Point[] value) => LuminPackSerializer.DeserializeJson<Point[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<Point[], Strict>(value, buffer));

    internal static readonly Codec<Dictionary<string, int>> Map = new(
        static (byte[] data, ref Dictionary<string, int> value) => LuminPackSerializer.DeserializeJson<Dictionary<string, int>, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<Dictionary<string, int>, Strict>(value, buffer));

    internal static readonly Codec<GeoDocument> Canada = new(
        static (byte[] data, ref GeoDocument value) => LuminPackSerializer.DeserializeJson<GeoDocument, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<GeoDocument, Strict>(value, buffer));

    internal static readonly Codec<Poet[]> Poems = new(
        static (byte[] data, ref Poet[] value) => LuminPackSerializer.DeserializeJson<Poet[], Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<Poet[], Strict>(value, buffer));

    internal static readonly Codec<Catalog> Events = new(
        static (byte[] data, ref Catalog value) => LuminPackSerializer.DeserializeJson<Catalog, Strict>(data, ref value),
        static (value, buffer) => LuminPackSerializer.SerializeJson<Catalog, Strict>(value, buffer));
}
