#if LUMINPACK_NEXT_GENERATOR
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Models a dynamic payload surrounded by ordinary generated fields.</summary>
[LuminPackable]
public partial class JsonDomEnvelope
{
    public int Code;
    public LuminJsonElement Data;
    public LuminJsonNode? Extra;
    public int Tail;
}

/// <summary>A target with strict declaration-owned JSON limits.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxDepth = 2, MaxInputBytes = 96)]
public partial class LimitedJsonDomEnvelope
{
    public LuminJsonElement Data;
}

/// <summary>Checks Next-generated DOM formatter ownership, document profiles and operation boundaries.</summary>
public sealed class JsonDomFormatterTest
{
    /// <summary>Verifies selected-token consumption and independent lifetime under both strict document profiles.</summary>
    [Fact]
    public void OwnedFieldsRoundTrip()
    {
        foreach (string value in new[] { "null", "true", "false", "42", "-1.23e-4", "\"\\u0041\"", "[]", "{}", "[1, {\"x\":2}]" })
        {
            string text = "{\"Code\":2,\"Data\":" + value + ",\"Extra\":" + value + ",\"Tail\":3}";
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            var msg = LuminPackSerializer.DeserializeJson<JsonDomEnvelope, TestStrictUtf8Length>(bytes);
            Array.Clear(bytes);
            Assert.Equal(3, msg.Tail);
            Assert.Equal(value, msg.Data.GetRawText());
            Assert.Equal(text, LuminPackSerializer.SerializeJson(msg));
            var copy = LuminPackSerializer.DeserializeJson<JsonDomEnvelope, TestStrictUtf16Length>(text);
            Assert.Equal(text, LuminPackSerializer.SerializeJson<JsonDomEnvelope, LuminPackUtf8LengthOptions>(copy));
        }
    }

    /// <summary>Verifies direct subtree reads with matching and differing source and target encodings.</summary>
    [Fact]
    public void TypedSubtreesAndDocumentLifetime()
    {
        const string json = """[{"Code":200,"Data":{"name":"\u2603"},"Extra":[false],"Tail":42}]""";
        using var document = LuminPackSerializer.DeserializeJson<LuminJsonDocument>(json);
        var detached = document.RootElement.Clone();
        var node = document.RootElement.ToNode();
        document.Dispose();
        Assert.Equal(42, detached[0].Deserialize<JsonDomEnvelope>().Tail);
        Assert.Equal(200, node[0].ToElement().Deserialize<JsonDomEnvelope, TestStrictUtf8Length>().Code);
        using var bytes = LuminJsonDocument.Parse(Encoding.UTF8.GetBytes(json));
        var item = bytes.RootElement[0];
        var envelope = item.Deserialize<JsonDomEnvelope, TestStrictUtf8Length>();
        Assert.Equal("\u2603", envelope.Data["name"].GetString());
        Assert.Equal(42, item.Deserialize<JsonDomEnvelope>().Tail);
        Assert.Equal(200, item["Code"].Deserialize<int>());
        Assert.False(item["Extra"][0].Deserialize<bool, LuminPackUtf8LengthOptions>());
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<LuminJsonElement, TestStrictUtf8Length>("[01]"u8));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<LuminJsonElement, TestStrictUtf16Length>("1e3x"));
    }

    /// <summary>Ensures the subtree's target owns byte limits and its selected values respect the enclosing depth.</summary>
    [Fact]
    public void DeclaredLimitsApplyToSubtrees()
    {
        string oversized = "{\"Data\":\"" + new string('x', 110) + "\"}";
        var text = LuminJsonElement.Parse(oversized);
        var utf8 = LuminJsonElement.Parse(Encoding.UTF8.GetBytes(oversized));
        Assert.Throws<InvalidDataException>(() => text.Deserialize<LimitedJsonDomEnvelope>());
        Assert.Throws<InvalidDataException>(() => utf8.Deserialize<LimitedJsonDomEnvelope>());
        Assert.Throws<InvalidDataException>(() => text.Deserialize<LimitedJsonDomEnvelope, TestStrictUtf8Length>());
        var permitted = LuminJsonElement.Parse("""{"Data":[1]}""").Deserialize<LimitedJsonDomEnvelope>();
        Assert.Equal(1, permitted.Data[0].GetInt32());
        var deep = LuminJsonElement.Parse("""{"Data":[[1]]}""");
        Assert.Throws<FormatException>(() => deep.Deserialize<LimitedJsonDomEnvelope>());
        string nested = "{\"Data\":" + new string('[', 1024) + "0" + new string(']', 1024) + "}";
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonDomEnvelope, TestStrictUtf8Length>(
            Encoding.UTF8.GetBytes(nested)));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<JsonDomEnvelope, TestStrictUtf16Length>(nested));
    }

    /// <summary>Exercises concrete roots, nested lists, mutations, and rejection of binary DOM operations.</summary>
    [Fact]
    public void GeneratedRootAndContainerOperations()
    {
        const string json = """{"id":1,"values":[1,null,{"x":true}]}""";
        using var document = LuminPackSerializer.DeserializeJson<LuminJsonDocument>(json);
        Assert.Equal(json, LuminPackSerializer.SerializeJson(document));
        var obj = LuminPackSerializer.DeserializeJson<LuminJsonObject>(json);
        obj["id"] = 100;
        Assert.Equal(json.Replace(":1,", ":100,"), LuminPackSerializer.SerializeJson(obj));
        var array = LuminPackSerializer.DeserializeJson<LuminJsonArray>("[1,null]");
        array.Add(3);
        Assert.Equal("[1,null,3]", LuminPackSerializer.SerializeJson(array));
        var dynamicValues = LuminPackSerializer.DeserializeJson<List<LuminJsonElement>>("[false,{},null,2]");
        Assert.Equal("[false,{},null,2]", LuminPackSerializer.SerializeJson(dynamicValues));
        var node = LuminPackSerializer.DeserializeJson<LuminJsonNode>(json);
        Assert.True(node.GetPointer("/values/2/x").GetBoolean());
        Assert.Equal(123, LuminPackSerializer.DeserializeJson<LuminJsonValue>("123").GetInt32());
        Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.DeserializeJson<LuminJsonObject>("[1]"));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.Serialize(document.RootElement));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.Deserialize<LuminJsonElement>(new byte[4]));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.Serialize(new JsonDomEnvelope { Data = document.RootElement }));
    }
}
#endif
