# JSON compatibility

[Chinese](json-compatibility.cn.md)

Use a public DTO when an API or client expects its own JSON shape. Map the application model to the DTO on write and back on read. The selected JSON library reads and writes the DTO. All LuminPack runtimes can still exchange LuminPack documents through the [exported contract workflow](portable-runtime.md).

| Runtime | JSON library | Entry point |
| --- | --- | --- |
| .NET | System.Text.Json | [`LuminPack.SystemTextJson`](../src/LuminPack.SystemTextJson/README.md) converter with `JsonTypeInfo<TContract>` |
| .NET | Newtonsoft.Json | [`LuminPack.NewtonsoftJson`](../src/LuminPack.NewtonsoftJson/README.md) converter in `JsonSerializerSettings` |
| .NET | ServiceStack.Text | [`LuminPack.ServiceStackText`](../src/LuminPack.ServiceStackText/README.md) document adapter |
| .NET | LitJSON | [`LuminPack.LitJson`](../src/LuminPack.LitJson/README.md) document adapter |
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

Java, Rust and C++ clients can exchange these public documents by defining the same DTO in their JSON library. Use the [cross-language guide](portable-runtime.md) to generate bindings for native LuminPack documents.
