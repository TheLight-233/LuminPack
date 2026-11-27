# JSON 兼容

[English](json-compatibility.md)

如果 API 或客户端要求特定的 JSON 结构，就定义一个对外 DTO。写入时把业务模型映射成 DTO，读取时映射回模型，由所选 JSON 库负责读写 DTO。各语言的 LuminPack 运行时仍可以通过[导出契约](portable-runtime.cn.md)交换 LuminPack 文档。

| 运行时 | JSON 库 | 接入方式 |
| --- | --- | --- |
| .NET | System.Text.Json | [`LuminPack.SystemTextJson`](modules/LuminPack.SystemTextJson.cn.md) 转换器，传入 `JsonTypeInfo<TContract>` |
| .NET | Newtonsoft.Json | [`LuminPack.NewtonsoftJson`](modules/LuminPack.NewtonsoftJson.cn.md) 转换器，注册到 `JsonSerializerSettings` |
| .NET | ServiceStack.Text | [`LuminPack.ServiceStackText`](modules/LuminPack.ServiceStackText.cn.md) 文档适配器 |
| .NET | LitJSON | [`LuminPack.LitJson`](modules/LuminPack.LitJson.cn.md) 文档适配器 |
| Go | `encoding/json` | [`MarshalJSONContract` 和 `UnmarshalJSONContract`](#go) |
| JavaScript 和 TypeScript | `JSON.parse` 和 `JSON.stringify` | [`createJsonContractAdapter`](#javascript-和-typescript) |
| Python | `json` 和 `orjson` | [`JsonContractAdapter`](#python) |

在对外契约中约定属性名、字典键、空值语义和多态判别字段（例如 `kind`），在读入映射中检查必填字段和允许的子类型。如果需要保留共享对象的身份，给 DTO 定义显式 ID 和引用。超过 JavaScript 安全整数范围的值可以约定为十进制字符串，由各端转换。

以下示例都交换 `{"points":7}`，并映射到各自语言的模型类型或数据结构。

## .NET

从源码引用适配器项目，或者对项目运行 `dotnet pack` 来生成本地 NuGet 包。System.Text.Json 和 Newtonsoft.Json 的转换器注册方法见上表。两个文档适配器都提供 `Serialize` 和 `Deserialize`。接入 ServiceStack.Text 时导入 `LuminPack.ServiceStackText`，接入 LitJSON 时导入 `LuminPack.LitJson`。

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

在根 DTO 上调用文档适配器。嵌套多态成员的各个子类型可以在根 DTO 的映射中处理。使用 NativeAOT 时，可以选用配合源生成元数据的 System.Text.Json 转换器。

## Go

适配函数随 [Go 模块](modules/LuminPack.Go.cn.md)提供。用结构体和 JSON 标签声明契约。映射函数可以返回错误来拒绝不支持的值。需要在映射中识别根级 `null` 时，使用指针 DTO。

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

## JavaScript 和 TypeScript

从 [TypeScript 包](modules/LuminPack.TypeScript.cn.md)导入 `createJsonContractAdapter`。读入映射接收 `unknown`，在构造模型前检查值的结构。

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

从 [Python 包](modules/LuminPack.Python.cn.md)导入 `JsonContractAdapter`。默认使用标准库 `json`，也可以传入 `orjson` 的编码和解码函数。`dumps` 返回后端原有的结果类型，`json` 返回 `str`，`orjson` 返回 UTF-8 `bytes`。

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

Java、Rust 和 C++ 客户端可以在已有 JSON 库中定义相同 DTO 来交换对外文档。需要生成 LuminPack 原生文档的绑定时，见[跨语言指南](portable-runtime.cn.md)。
