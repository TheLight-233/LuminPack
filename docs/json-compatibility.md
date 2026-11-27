# JSON compatibility

[Chinese](json-compatibility.cn.md)

Use a public DTO when an API or client expects its own JSON shape. Map the application model to the DTO on write and back on read. The selected JSON library reads and writes the DTO. All LuminPack runtimes can still exchange LuminPack documents through the [exported contract workflow](portable-runtime.md).

| Runtime | JSON library | Entry point |
| --- | --- | --- |
| .NET | System.Text.Json | [`LuminPack.SystemTextJson`](../src/LuminPack.SystemTextJson/README.md) converter with `JsonTypeInfo<TContract>` |
| .NET | Newtonsoft.Json | [`LuminPack.NewtonsoftJson`](../src/LuminPack.NewtonsoftJson/README.md) converter in `JsonSerializerSettings` |
| .NET | ServiceStack.Text | [`LuminPack.ServiceStackText`](../src/LuminPack.ServiceStackText/README.md) document adapter |
| .NET | LitJSON | [`LuminPack.LitJson`](../src/LuminPack.LitJson/README.md) document adapter |
| Java | Jackson 2 and Gson | [`JacksonJsonContractAdapter` and `GsonJsonContractAdapter`](#java) |
| C++ | nlohmann/json and RapidJSON | [Header-only document adapters](#c) |
| Go | `encoding/json` | [`MarshalJSONContract` and `UnmarshalJSONContract`](#go) |
| JavaScript and TypeScript | `JSON.parse` and `JSON.stringify` | [`createJsonContractAdapter`](#javascript-and-typescript) |
| Python | `json` and `orjson` | [`JsonContractAdapter`](#python) |

Choose public property names, dictionary keys, nullability and a discriminator such as `kind` for polymorphic models. Validate required fields and accepted cases in the mapping. If the DTO needs to preserve object identity, define explicit IDs and references for it. For integers outside JavaScript's safe range, use decimal strings in the public contract and convert them at each endpoint.

The examples below exchange the same document, `{"points":7}`. Each uses its language's existing model type or data structure.

## .NET

Reference the adapter's project from source or run `dotnet pack` on the adapter project for a local NuGet package. Use the package links above for the System.Text.Json and Newtonsoft.Json converter setup. The document adapters expose the same `Serialize` and `Deserialize` calls with package-specific namespaces. Import `LuminPack.ServiceStackText` for ServiceStack.Text or `LuminPack.LitJson` for LitJSON.

```csharp
using LuminPack.Attribute;
using LuminPack.LitJson;

var adapter = new LuminPackJsonAdapter<Score, ScoreContract>(
    static model => new ScoreContract { points = model.Points },
    static dto => new Score { Points = dto.points });

string json = adapter.Serialize(new Score { Points = 7 });
Score? copy = adapter.Deserialize(json);

[LuminPackable]
public sealed partial class Score
{
    public int Points { get; set; }
}

public sealed class ScoreContract
{
    public int points { get; set; }
}
```

Call the document adapter around the root DTO. For nested polymorphic members, map each case as part of that DTO. Use the System.Text.Json converter with source-generated metadata when the application uses NativeAOT.

## Java

Add the selected library to your classpath. For `com.fasterxml.jackson.core:jackson-databind` 2.x, include the source under `src/LuminPack.Java/src/jackson/java`. For `com.google.code.gson:gson`, include the source under `src/LuminPack.Java/src/gson/java`. Pass your configured `ObjectMapper` or `Gson` instance to the adapter. Use Jackson's `TypeReference<TContract>` or Gson's `TypeToken<TContract>` for a generic DTO.

```java
import com.fasterxml.jackson.databind.ObjectMapper;
import com.google.gson.GsonBuilder;
import com.google.gson.Strictness;
import luminpack.json.GsonJsonContractAdapter;
import luminpack.json.JacksonJsonContractAdapter;

record Score(int points) {}
record ScoreContract(int points) {}

var jackson = new JacksonJsonContractAdapter<>(new ObjectMapper(), ScoreContract.class,
        (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));
var gson = new GsonJsonContractAdapter<>(new GsonBuilder().setStrictness(Strictness.STRICT).create(),
        ScoreContract.class, (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));

String json = jackson.serialize(new Score(7));
Score copy = gson.deserialize(json);
```

The adapters read one document per call. The mapping decides how to handle a JSON `null` root. Supply the DTO type from the selected library along with any configured adapters, serializers, or naming policies.

## C++

Add `src/LuminPack.Cpp/include` and the selected JSON library to your include paths. Both adapters use UTF-8 and expose `serialize` and `deserialize` in their own namespace. nlohmann/json takes a `nlohmann::json` value or a DTO that the library can convert to one. RapidJSON passes a document allocator to the write mapping, which returns a `rapidjson::Value` by value. Read mappings return model values that own any data copied from the parsed document.

```cpp
#include <luminpack/json_adapters/nlohmann_json.h>
#include <luminpack/json_adapters/rapidjson.h>

namespace nlohmann_adapter = luminpack::json_adapters::nlohmann_json;
namespace rapidjson_adapter = luminpack::json_adapters::rapidjson;

struct Score { int points; };

const auto json = nlohmann_adapter::serialize(Score{7}, [](const Score& model) {
    return nlohmann::json{{"points", model.points}};
});
const auto copy = rapidjson_adapter::deserialize(json, [](const rapidjson::Value& dto) {
    if (!dto.IsObject() || !dto.HasMember("points") || !dto["points"].IsInt())
        throw std::invalid_argument("Expected an integer points field.");
    return Score{dto["points"].GetInt()};
});
```

For a RapidJSON writer, construct a `rapidjson::Value(rapidjson::kObjectType)`, add each member with `AddMember` and the supplied allocator, and return the value. For a nlohmann/json reader, inspect the supplied `const nlohmann::json&` or call `get<TContract>()` for a registered DTO conversion.

## Go

The adapter functions are part of the [Go module](../src/LuminPack.Go/README.md). Use a typed struct and JSON tags to declare the contract. Return errors from the mapping to reject unsupported values. Use a pointer DTO when the mapping needs to observe a JSON `null` root.

```go
import "github.com/TheLight-233/LuminPack/src/LuminPack.Go"

type Score struct{ Points int }

type ScoreContract struct {
    Points int `json:"points"`
}

func encodeScore(score Score) ([]byte, error) {
    return luminpack.MarshalJSONContract(score, func(model Score) (ScoreContract, error) {
        return ScoreContract{Points: model.Points}, nil
    })
}

func decodeScore(data []byte) (Score, error) {
    return luminpack.UnmarshalJSONContract(data, func(dto ScoreContract) (Score, error) {
        return Score{Points: dto.Points}, nil
    })
}
```

## JavaScript and TypeScript

Import `createJsonContractAdapter` from the [TypeScript package](../src/LuminPack.TypeScript/README.md). Its read mapping receives `unknown`. Check the input shape before constructing the model.

```ts
import { createJsonContractAdapter } from "@luminpack/typescript";

const adapter = createJsonContractAdapter(
    (model: { Points: number }) => ({ points: model.Points }),
    value => {
        if (typeof value !== "object" || value === null || !("points" in value) ||
            typeof value.points !== "number" || !Number.isSafeInteger(value.points)) {
            throw new TypeError("Expected an integer points field.");
        }
        return { Points: value.points };
    },
);

const json = adapter.stringify({ Points: 7 });
const copy = adapter.parse(json);
```

## Python

Import `JsonContractAdapter` from the [Python package](../src/LuminPack.Python/README.md). The default backend is the standard library. In a project that uses `orjson`, pass its encoder and decoder. `dumps` returns the backend's native result, a `str` for `json` or UTF-8 `bytes` for `orjson`.

```python
from luminpack import JsonContractAdapter

def to_contract(model):
    return {"points": model["Points"]}

def from_contract(dto):
    if not isinstance(dto, dict) or type(dto.get("points")) is not int:
        raise ValueError("Expected an integer points field")
    return {"Points": dto["points"]}

adapter = JsonContractAdapter(to_contract, from_contract)
text = adapter.dumps({"Points": 7})
copy = adapter.loads(text)

# With orjson installed:
# import orjson
# adapter = JsonContractAdapter(to_contract, from_contract, encode=orjson.dumps, decode=orjson.loads)
```

Use the [cross-language guide](portable-runtime.md) to generate bindings for native LuminPack documents.
