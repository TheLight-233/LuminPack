using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LuminPack.Attribute;
using Newtonsoft.Json.Serialization;
using JsonNet = Newtonsoft.Json.JsonConvert;
using JsonNetException = Newtonsoft.Json.JsonSerializationException;
using JsonNetSettings = Newtonsoft.Json.JsonSerializerSettings;
using StjAdapter = LuminPack.SystemTextJson.LuminPackJsonConverter<LuminPack.Tests.JsonAdapters.Message, LuminPack.Tests.JsonAdapters.MessageContract>;
using JsonNetAdapter = LuminPack.NewtonsoftJson.LuminPackJsonConverter<LuminPack.Tests.JsonAdapters.Message, LuminPack.Tests.JsonAdapters.MessageContract>;
using LitAdapter = LuminPack.LitJson.LuminPackJsonAdapter<LuminPack.Tests.JsonAdapters.Envelope, LuminPack.Tests.JsonAdapters.PublicEnvelope>;
using ServiceStackAdapter = LuminPack.ServiceStackText.LuminPackJsonAdapter<LuminPack.Tests.JsonAdapters.Envelope, LuminPack.Tests.JsonAdapters.PublicEnvelope>;

namespace LuminPack.Tests.JsonAdapters;

internal static class Program
{
    /// <summary>Checks the adapters against the native format and ordinary JSON clients.</summary>
    private static void Main()
    {
        var stjOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        stjOptions.Converters.Add(new StjAdapter(AdapterContext.Default.MessageContract, ToContract, FromContract));
        stjOptions.Converters.Add(new LuminPack.SystemTextJson.LuminPackJsonConverter<Quantity, int>(
            AdapterContext.Default.Int32, value => value.Value, value => new Quantity(value)));
        var stj = new AdapterContext(stjOptions);

        var jsonNet = new JsonNetSettings { ContractResolver = new CamelCasePropertyNamesContractResolver() };
        jsonNet.Converters.Add(new JsonNetAdapter(ToContract, FromContract));
        jsonNet.Converters.Add(new LuminPack.NewtonsoftJson.LuminPackJsonConverter<Quantity, int>(
            value => value.Value, value => new Quantity(value)));
        var plainJsonNet = new JsonNetSettings { ContractResolver = new CamelCasePropertyNamesContractResolver() };

        string expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "public-envelope.json")).TrimEnd();
        var model = new Envelope { Items = [new ScoreMessage { Scores = new() { [42] = 7 } }, null], Tail = 9 };
        string native = LuminPackSerializer.SerializeJson(model);
        Check(native.Contains("\"$value\":", StringComparison.Ordinal) && native.Contains("{\"42\":7}", StringComparison.Ordinal),
            "The native fixture contains a Union envelope and an integer-key object.");
        Envelope fromNative = LuminPackSerializer.DeserializeJson<Envelope>(native);

        string stjJson = JsonSerializer.Serialize(fromNative, stj.Envelope);
        string jsonNetJson = JsonNet.SerializeObject(fromNative, jsonNet);
        Check(stjJson == expected && jsonNetJson == expected, "Both adapters produce the declared shape.");
        CheckContract(JsonSerializer.Deserialize(jsonNetJson, AdapterContext.Default.EnvelopeContract));
        CheckContract(JsonNet.DeserializeObject<EnvelopeContract>(stjJson, plainJsonNet));

        var external = new EnvelopeContract([new MessageContract("score", new() { [42] = 7 }), null], 9);
        string externalStj = JsonSerializer.Serialize(external, AdapterContext.Default.EnvelopeContract);
        string externalJsonNet = JsonNet.SerializeObject(external, plainJsonNet);
        Envelope fromStj = JsonNet.DeserializeObject<Envelope>(externalStj, jsonNet)!;
        Envelope fromJsonNet = JsonSerializer.Deserialize(externalJsonNet, stj.Envelope)!;
        Check(LuminPackSerializer.SerializeJson(fromStj) == native && LuminPackSerializer.SerializeJson(fromJsonNet) == native,
            "Both adapters map ordinary client JSON back to the native model.");

        Check(JsonSerializer.Deserialize("null", stj.Message) is null && JsonNet.DeserializeObject<Message>("null", jsonNet) is null,
            "A null reference passes through either serializer.");
        Check(JsonSerializer.Deserialize("5", stj.Quantity).Value == 5 && JsonNet.DeserializeObject<Quantity>("5", jsonNet).Value == 5,
            "Both adapters can map a value type to and from a scalar contract.");
        Check(JsonSerializer.Serialize(new Quantity(5), stj.Quantity) == "5" && JsonNet.SerializeObject(new Quantity(5), jsonNet) == "5",
            "Both serializers write the projected scalar.");
        Expect<JsonException>(() => JsonSerializer.Deserialize("null", stj.Quantity));
        Expect<JsonNetException>(() => JsonNet.DeserializeObject<Quantity>("null", jsonNet));
        Expect<InvalidDataException>(() => JsonSerializer.Deserialize("""{"kind":"unknown","scores":{}}""", stj.Message));
        Expect<InvalidDataException>(() => JsonNet.DeserializeObject<Message>("""{"kind":"unknown","scores":{}}""", jsonNet));
        Expect<JsonNetException>(() => JsonNet.DeserializeObject<NoticeMessage>("""{"kind":"score","scores":{}}""", jsonNet));
        Expect<ArgumentException>(() => new LuminPack.SystemTextJson.LuminPackJsonConverter<Message, Message>(
            stj.Message, static value => value, static value => value));
        Expect<ArgumentException>(() => new LuminPack.NewtonsoftJson.LuminPackJsonConverter<Message, Message>(
            static value => value, static value => value));

        CheckFrameworkObjects();
        CheckDocumentAdapters(fromNative, native, expected);
        Console.WriteLine("All .NET JSON adapters passed the public contract checks.");
    }

    /// <summary>Exchanges ordinary framework objects and nested rows with all four external serializers.</summary>
    private static void CheckFrameworkObjects()
    {
        var pair = new KeyValuePair<int, string>(7, "seven");
        string native = LuminPackSerializer.SerializeJson(pair);
        var lit = new LuminPack.LitJson.LuminPackJsonAdapter<KeyValuePair<int, string>, PairContract>(
            static p => new() { Key = p.Key, Value = p.Value }, static p => new(p.Key, p.Value));
        var stack = new LuminPack.ServiceStackText.LuminPackJsonAdapter<KeyValuePair<int, string>, PairContract>(
            static p => new() { Key = p.Key, Value = p.Value }, static p => new(p.Key, p.Value));
        var context = new AdapterContext(new JsonSerializerOptions { IncludeFields = true });
        Check(JsonSerializer.Deserialize(native, context.IntegerPair).Equals(pair) &&
              JsonNet.DeserializeObject<KeyValuePair<int, string>>(native).Equals(pair) &&
              lit.Deserialize(native).Equals(pair) && stack.Deserialize(native).Equals(pair),
              "Every serializer reads the native Key and Value properties.");
        foreach (string text in new[] { JsonSerializer.Serialize(pair, context.IntegerPair), JsonNet.SerializeObject(pair),
                     lit.Serialize(pair), stack.Serialize(pair) })
            Check(LuminPackSerializer.DeserializeJson<KeyValuePair<int, string>>(text).Equals(pair),
                "A named pair from each serializer reads back into the native model.");

        var tuple = (7, "seven");
        string members = LuminPackSerializer.SerializeJson(tuple);
        Check(JsonSerializer.Deserialize(members, context.TupleFields) == tuple &&
              JsonNet.DeserializeObject<(int, string)>(members) == tuple,
            "Value tuples expose their public fields to field-aware readers.");
        Check(LuminPackSerializer.DeserializeJson<(int, string)>(JsonSerializer.Serialize(tuple, context.TupleFields)) == tuple &&
              LuminPackSerializer.DeserializeJson<(int, string)>(JsonNet.SerializeObject(tuple)) == tuple,
            "External tuple fields read back by name.");

        var structured = new Dictionary<(int, string), int> { [tuple] = 12 };
        string entries = LuminPackSerializer.SerializeJson(structured);
        var external = JsonSerializer.Deserialize(entries, context.Entries)!;
        Check(external.Length == 1 && external[0].Key == tuple && external[0].Value == 12,
            "An external JSON reader recovers a structured dictionary key as a pair.");
        Check(LuminPackSerializer.DeserializeJson<Dictionary<(int, string), int>>(JsonNet.SerializeObject(external))[tuple] == 12,
            "The original key type survives an exchange through two external serializers.");

        var grid = new int[,] { { 1, 2 }, { 3, 4 } };
        string rows = LuminPackSerializer.SerializeJson(grid);
        Check(JsonSerializer.Deserialize(rows, context.Rows)![1][1] == 4 && JsonNet.DeserializeObject<int[,]>(rows)![0, 1] == 2,
            "Nested rows are consumable as a jagged or rectangular array.");
        Check(LuminPackSerializer.DeserializeJson<int[,]>(JsonNet.SerializeObject(grid))[1, 0] == 3,
            "A rectangular array written by Newtonsoft.Json recovers its dimensions.");
    }

    /// <summary>Checks the standalone JSON document adapters with the shared client fixture.</summary>
    /// <param name="model">The model decoded by LuminPack.</param>
    /// <param name="native">The native LuminPack JSON document.</param>
    /// <param name="expected">The public JSON document.</param>
    private static void CheckDocumentAdapters(Envelope model, string native, string expected)
    {
        var lit = new LitAdapter(ToPublicEnvelope, FromPublicEnvelope);
        var serviceStack = new ServiceStackAdapter(ToPublicEnvelope, FromPublicEnvelope);
        CheckContract(JsonSerializer.Deserialize(lit.Serialize(model), AdapterContext.Default.EnvelopeContract));
        Check(LuminPackSerializer.SerializeJson(lit.Deserialize(expected + "\r\n\t ")!) == native,
            "LitJSON maps the client document to the native model.");

        // ServiceStack.Text writes a null POCO array element as an empty object.
        var serviceStackModel = new Envelope { Items = [model.Items[0]], Tail = model.Tail };
        string serviceStackExpected = expected.Replace(",null]", "]");
        string serviceStackJson = serviceStack.Serialize(serviceStackModel);
        Check(JsonNode.DeepEquals(JsonNode.Parse(serviceStackJson), JsonNode.Parse(serviceStackExpected)),
            $"ServiceStack.Text wrote {serviceStackJson}.");
        Check(LuminPackSerializer.SerializeJson(serviceStack.Deserialize(serviceStackExpected)!) ==
              LuminPackSerializer.SerializeJson(serviceStackModel), "ServiceStack.Text maps the client document to the native model.");
        Check(lit.Serialize(null) == "null" && lit.Deserialize(" null ") is null &&
              serviceStack.Serialize(null) == "null" && serviceStack.Deserialize(" null ") is null,
              "The standalone adapters preserve a null model.");

        var litArray = new LuminPack.LitJson.LuminPackJsonAdapter<Quantity, int[]>(static value => [value.Value], static value => new(value[0]));
        var serviceStackScalar = new LuminPack.ServiceStackText.LuminPackJsonAdapter<Quantity, int>(static value => value.Value, static value => new(value));
        Check(litArray.Serialize(new(5)) == "[5]" && litArray.Deserialize("[5]").Value == 5,
            "LitJSON projects a value model through an array contract.");
        Check(serviceStackScalar.Serialize(new(5)) == "5" && serviceStackScalar.Deserialize("5").Value == 5,
            "ServiceStack.Text projects a value model through a scalar contract.");
        Expect<InvalidDataException>(() => litArray.Deserialize("null"));
        Expect<InvalidDataException>(() => serviceStackScalar.Deserialize("null"));
        Expect<InvalidDataException>(() => lit.Deserialize(expected.Replace("\"score\"", "\"unknown\"")));
        Expect<InvalidDataException>(() => serviceStack.Deserialize(serviceStackExpected.Replace("\"score\"", "\"unknown\"")));
        Expect<global::LitJson.JsonException>(() => lit.Deserialize("{"));
        Expect<InvalidDataException>(() => lit.Deserialize(expected + " {}"));
        Expect<ArgumentNullException>(() => new ServiceStackAdapter(null!, FromPublicEnvelope));
        var broken = new LitAdapter(static _ => null!, FromPublicEnvelope);
        Expect<InvalidDataException>(() => broken.Serialize(model));
    }

    /// <summary>Projects native messages to the document adapters' public DTO.</summary>
    /// <param name="model">The native envelope.</param>
    /// <returns>The public envelope.</returns>
    private static PublicEnvelope ToPublicEnvelope(Envelope model) => new()
    {
        items = model.Items.Select(item => item is null ? null : ToPublicMessage(ToContract(item))).ToArray(),
        tail = model.Tail,
    };

    /// <summary>Projects the score case using only string dictionary keys.</summary>
    /// <param name="contract">The public score case.</param>
    /// <returns>The public message DTO.</returns>
    private static PublicMessage ToPublicMessage(MessageContract contract) => new()
    {
        kind = contract.Kind,
        scores = contract.Scores.ToDictionary(pair => pair.Key.ToString(CultureInfo.InvariantCulture), pair => pair.Value),
    };

    /// <summary>Decodes known cases from the document adapters' public DTO.</summary>
    /// <param name="contract">The public envelope.</param>
    /// <returns>The native envelope.</returns>
    private static Envelope FromPublicEnvelope(PublicEnvelope contract) => new()
    {
        Items = contract.items.Select(item => item is null ? null : FromContract(new MessageContract(item.kind,
            item.scores.ToDictionary(pair => int.Parse(pair.Key, CultureInfo.InvariantCulture), pair => pair.Value)))).ToArray(),
        Tail = contract.tail,
    };

    /// <summary>Maps a native Union case to the public DTO.</summary>
    /// <param name="model">The application message.</param>
    /// <returns>The public contract value.</returns>
    private static MessageContract ToContract(Message model) => model switch
    {
        ScoreMessage score => new("score", score.Scores),
        _ => throw new InvalidDataException("Unknown model case."),
    };

    /// <summary>Maps the public discriminator to a known native case.</summary>
    /// <param name="dto">The decoded public contract value.</param>
    /// <returns>The mapped application message.</returns>
    private static Message FromContract(MessageContract dto) => dto.Kind switch
    {
        "score" => new ScoreMessage { Scores = dto.Scores },
        _ => throw new InvalidDataException("Unknown contract case."),
    };

    /// <summary>Checks a public contract decoded without an adapter.</summary>
    /// <param name="envelope">The decoded DTO.</param>
    private static void CheckContract(EnvelopeContract? envelope)
    {
        Check(envelope is { Items: [{ Kind: "score" } entry, null], Tail: 9 } && entry.Scores[42] == 7,
            "The plain serializer reads the projected dictionary, case and sibling value.");
    }

    /// <summary>Stops the test when a contract assertion fails.</summary>
    /// <param name="condition">The asserted condition.</param>
    /// <param name="message">The name of the assertion.</param>
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    /// <summary>Checks that the operation fails with the expected exception.</summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="action">The operation to execute.</param>
    private static void Expect<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException)}.");
    }
}

[LuminPackable]
public sealed class Envelope
{
    public Message?[] Items { get; set; } = [];
    public int Tail { get; set; }
}

[LuminPackable, LuminPackUnion(1, typeof(ScoreMessage)), LuminPackUnion(2, typeof(NoticeMessage))]
public abstract partial class Message;

[LuminPackable]
public sealed class ScoreMessage : Message
{
    public Dictionary<int, int> Scores { get; set; } = new();
}

[LuminPackable]
public sealed class NoticeMessage : Message
{
    public string Text { get; set; } = "";
}

public readonly record struct Quantity(int Value);
public sealed record MessageContract(string Kind, Dictionary<int, int> Scores);
public sealed record EnvelopeContract(MessageContract?[] Items, int Tail);

public sealed class PairContract
{
    public int Key { get; set; }
    public string Value { get; set; } = "";
}

public sealed class PublicEnvelope
{
    public PublicMessage?[] items { get; set; } = [];
    public int tail { get; set; }
}

public sealed class PublicMessage
{
    public string kind { get; set; } = "";
    public Dictionary<string, int> scores { get; set; } = new();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Envelope))]
[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(EnvelopeContract))]
[JsonSerializable(typeof(Quantity))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(KeyValuePair<int, string>), TypeInfoPropertyName = "IntegerPair")]
[JsonSerializable(typeof(int[][]), TypeInfoPropertyName = "Rows")]
[JsonSerializable(typeof(ValueTuple<int, string>), TypeInfoPropertyName = "TupleFields")]
[JsonSerializable(typeof(KeyValuePair<(int, string), int>[]), TypeInfoPropertyName = "Entries")]
internal partial class AdapterContext : JsonSerializerContext;
