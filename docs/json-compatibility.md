# JSON compatibility

[Chinese](json-compatibility.cn.md)

A `Dictionary<int, int>` with key `42` and value `7` already writes `{"42":7}` in [native JSON](formats.md#json). Check that the receiving library converts property names to the declared key type. If it requires strings, use a string-keyed DTO and validate keys when mapping back.

Native pairs use `Key` and `Value`. Tuples use `Item1`, `Item2` and so on, and priority queues contain `Element` and `Priority` entries. A zero-based rectangular array like `[[1,2],[3,4]]` can be read as a list of lists. Check the receiving library's field inclusion and naming settings. For example, a .NET value tuple exposes fields. Set `JsonSerializerOptions.IncludeFields = true` in System.Text.Json or use a DTO with properties. See [JSON formats](formats.md#json) for the exceptional empty shapes, bounds and null values.

Use a public DTO when an API or client expects its own JSON shape. Map the application model to the DTO on write and back on read. The selected JSON library reads and writes the DTO. All LuminPack runtimes can still exchange LuminPack documents through the [exported contract workflow](portable-runtime.md).

| Runtime | JSON library | Entry point |
| --- | --- | --- |
| .NET | System.Text.Json | [`LuminPack.SystemTextJson`](../src/adapters/LuminPack.SystemTextJson/README.md) converter with `JsonTypeInfo<TContract>` |
| .NET | Newtonsoft.Json | [`LuminPack.NewtonsoftJson`](../src/adapters/LuminPack.NewtonsoftJson/README.md) converter in `JsonSerializerSettings` |
| .NET | ServiceStack.Text | [`LuminPack.ServiceStackText`](../src/adapters/LuminPack.ServiceStackText/README.md) document adapter |
| .NET | LitJSON | [`LuminPack.LitJson`](../src/adapters/LuminPack.LitJson/README.md) document adapter |
| Java | Jackson 2, Jackson 3, Gson, fastjson2 | [Java document adapters](#java) |
| C++ | nlohmann/json, RapidJSON, Boost.JSON, jsoncons | [C++ document adapters](#c) |
| Go | `encoding/json` and `goccy/go-json` | [`MarshalJSONContract` and `UnmarshalJSONContract`](#go) |
| JavaScript and TypeScript | `JSON.parse` and `JSON.stringify` | [`createJsonContractAdapter`](#javascript-and-typescript) |
| Rust | `serde_json` | [`luminpack::json_contract`](#rust) |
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

Add the selected library to your classpath and compile its adapter sources from `src/ports/java/LuminPack.Java/src`.

| Library | Maven coordinates | Source directory | Adapter |
| --- | --- | --- | --- |
| Jackson 2 | `com.fasterxml.jackson.core:jackson-databind` | `jackson/java` | `JacksonJsonContractAdapter` |
| Jackson 3 | `tools.jackson.core:jackson-databind` | `jackson3/java` | `Jackson3JsonContractAdapter` |
| Gson | `com.google.code.gson:gson` | `gson/java` | `GsonJsonContractAdapter` |
| fastjson2 | `com.alibaba.fastjson2:fastjson2` | `fastjson2/java` | `Fastjson2JsonContractAdapter` |

Pass your configured mapper to Jackson or Gson. For a generic DTO, use the selected Jackson version's `TypeReference<TContract>`, Gson's `TypeToken<TContract>`, or fastjson2's `TypeReference<TContract>`. The fastjson2 adapter reads the declared DTO type and writes the concrete DTO returned by the mapping.

```java
import com.fasterxml.jackson.databind.ObjectMapper;
import com.google.gson.GsonBuilder;
import com.google.gson.Strictness;
import luminpack.json.Fastjson2JsonContractAdapter;
import luminpack.json.GsonJsonContractAdapter;
import luminpack.json.Jackson3JsonContractAdapter;
import luminpack.json.JacksonJsonContractAdapter;
import tools.jackson.databind.json.JsonMapper;

record Score(int points) {}
record ScoreContract(int points) {}

var jackson = new JacksonJsonContractAdapter<>(new ObjectMapper(), ScoreContract.class,
        (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));
var gson = new GsonJsonContractAdapter<>(new GsonBuilder().setStrictness(Strictness.STRICT).create(),
        ScoreContract.class, (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));
var jackson3 = new Jackson3JsonContractAdapter<>(JsonMapper.builder().build(), ScoreContract.class,
        (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));
var fastjson = new Fastjson2JsonContractAdapter<>(ScoreContract.class,
        (Score model) -> new ScoreContract(model.points()), dto -> new Score(dto.points()));

String json = jackson.serialize(new Score(7));
Score copy = gson.deserialize(json);
Score copy3 = fastjson.deserialize(jackson3.serialize(copy));
```

The adapters read one document per call. The mapping decides how to handle a JSON `null` root. Supply the DTO type from the selected library along with any configured adapters, serializers, or naming policies.

## C++

Add `src/ports/cpp/LuminPack.Cpp/include` and the selected JSON library to your include paths. Each adapter uses UTF-8 and exposes `serialize` and `deserialize` under `luminpack::json_adapters`. Read mappings return model values that own any data taken from the parsed document.

| Library | Header under `luminpack/json_adapters` | Namespace suffix | Write mapping result |
| --- | --- | --- | --- |
| nlohmann/json | `nlohmann_json.h` | `nlohmann_json` | `nlohmann::json` or a convertible DTO |
| RapidJSON | `rapidjson.h` | `rapidjson` | `rapidjson::Value` built using the supplied document allocator |
| Boost.JSON | `boost_json.h` | `boost_json` | `boost::json::value` or a DTO supported by `boost::json::value_from` |
| jsoncons | `jsoncons.h` | `jsoncons` | `jsoncons::json` or a DTO supported by `jsoncons::encode_json` |

For Boost.JSON, link with `Boost::json` or compile `<boost/json/src.hpp>` in one translation unit. With MSVC and Boost 1.83, define `BOOST_JSON_NO_LIB` and `BOOST_CONTAINER_NO_LIB` when compiling that source in your own target. The adapters for nlohmann/json, RapidJSON and jsoncons only require headers.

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

```cpp
#include <luminpack/json_adapters/boost_json.h>
#include <luminpack/json_adapters/jsoncons.h>

namespace boost_adapter = luminpack::json_adapters::boost_json;
namespace jsoncons_adapter = luminpack::json_adapters::jsoncons;

const auto boost_text = boost_adapter::serialize(Score{7}, [](const Score& model) {
    return boost::json::object{{"points", model.points}};
});
const auto jsoncons_copy = jsoncons_adapter::deserialize(boost_text, [](const jsoncons::json& dto) {
    const auto& points = dto.at("points");
    if (!points.is<int>())
        throw std::invalid_argument("Expected an integer points field.");
    return Score{points.as<int>()};
});
```

## Go

The [Go module](../src/ports/go/LuminPack.Go/README.md) uses `encoding/json` for its adapters. Use a typed struct and JSON tags to declare the contract. Return errors from the mapping to reject unsupported values. Use a pointer DTO when the mapping needs to observe a JSON `null` root.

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

To use `goccy/go-json`, require the optional module in your application's `go.mod`. Adjust the replacement path to point to your source checkout.

```go
require github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson v0.0.0

replace github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson => ../LuminPack/src/ports/go/LuminPack.Go/adapters/gojson
```

Import `github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson` and call `gojson.MarshalJSONContract` or `gojson.UnmarshalJSONContract` with the same model and DTO mappings.

## JavaScript and TypeScript

Import `createJsonContractAdapter` from the [TypeScript package](../src/ports/typescript/LuminPack.TypeScript/README.md). Its read mapping receives `unknown`. Check the input shape before constructing the model.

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

## Rust

Enable the `values` feature on the [Rust crate](../src/ports/rust/LuminPack.Rust/README.md). Add `serde` with `derive` and `serde_json` to the consuming crate for this example. The adapter writes UTF-8 bytes and reads a byte slice. The DTO and the result of the read mapping may borrow from the input when the contract type supports it.

```rust
use luminpack::json_contract::{deserialize, serialize};

struct Score { points: u32 }

#[derive(serde::Serialize, serde::Deserialize)]
struct ScoreContract { points: u32 }

fn exchange() -> serde_json::Result<Score> {
    let json = serialize(&Score { points: 7 }, |model| {
        Ok(ScoreContract { points: model.points })
    })?;
    deserialize(&json, |dto: ScoreContract| Ok(Score { points: dto.points }))
}
```

Use `Option<TContract>` to receive JSON `null`. Mappings can return `serde_json::Error` to reject a DTO or a model that does not meet the contract.

## Python

Import `JsonContractAdapter` from the [Python package](../src/ports/python/LuminPack.Python/README.md). The default backend is the standard library. In a project that uses `orjson`, pass its encoder and decoder. `dumps` returns the backend's native result, a `str` for `json` or UTF-8 `bytes` for `orjson`.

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
