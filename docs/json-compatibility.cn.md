# JSON 兼容

[English](json-compatibility.md)

键为 `42`、值为 `7` 的 `Dictionary<int, int>` 在[原生 JSON](formats.cn.md#json) 中直接写成 `{"42":7}`。接收端还需能把属性名转为声明的键类型。如果接收库只支持字符串键，可使用字符串键 DTO，映射回业务模型时校验键。

原生键值对使用 `Key` 和 `Value`，元组使用 `Item1`、`Item2` 等名称，优先队列条目使用 `Element` 和 `Priority`。零下界矩形数组如 `[[1,2],[3,4]]` 可按嵌套列表读取。请核对接收库的字段包含规则和命名设置。例如，.NET 值元组暴露的是字段。使用 System.Text.Json 时可设置 `JsonSerializerOptions.IncludeFields = true`，也可改用包含属性的 DTO。空形状、非零下界及内部空值的表示见 [JSON 格式](formats.cn.md#json)。

如果 API 或客户端要求特定的 JSON 结构，就定义一个对外 DTO。写入时把业务模型映射成 DTO，读取时映射回模型，由所选 JSON 库负责读写 DTO。各语言的 LuminPack 运行时仍可以通过[导出契约](portable-runtime.cn.md)交换 LuminPack 文档。

| 运行时 | JSON 库 | 接入方式 |
| --- | --- | --- |
| .NET | System.Text.Json | [`LuminPack.SystemTextJson`](modules/LuminPack.SystemTextJson.cn.md) 转换器，传入 `JsonTypeInfo<TContract>` |
| .NET | Newtonsoft.Json | [`LuminPack.NewtonsoftJson`](modules/LuminPack.NewtonsoftJson.cn.md) 转换器，注册到 `JsonSerializerSettings` |
| .NET | ServiceStack.Text | [`LuminPack.ServiceStackText`](modules/LuminPack.ServiceStackText.cn.md) 文档适配器 |
| .NET | LitJSON | [`LuminPack.LitJson`](modules/LuminPack.LitJson.cn.md) 文档适配器 |
| Java | Jackson 2、Jackson 3、Gson、fastjson2 | [Java 文档适配器](#java) |
| C++ | nlohmann/json、RapidJSON、Boost.JSON、jsoncons | [C++ 文档适配器](#c) |
| Go | `encoding/json` 和 `goccy/go-json` | [`MarshalJSONContract` 和 `UnmarshalJSONContract`](#go) |
| JavaScript 和 TypeScript | `JSON.parse` 和 `JSON.stringify` | [`createJsonContractAdapter`](#javascript-和-typescript) |
| Rust | `serde_json` | [`luminpack::json_contract`](#rust) |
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

## Java

把选定的库加入 classpath，并编译 `src/ports/java/LuminPack.Java/src` 下对应目录的适配器源码。

| 库 | Maven 坐标 | 源码目录 | 适配器 |
| --- | --- | --- | --- |
| Jackson 2 | `com.fasterxml.jackson.core:jackson-databind` | `jackson/java` | `JacksonJsonContractAdapter` |
| Jackson 3 | `tools.jackson.core:jackson-databind` | `jackson3/java` | `Jackson3JsonContractAdapter` |
| Gson | `com.google.code.gson:gson` | `gson/java` | `GsonJsonContractAdapter` |
| fastjson2 | `com.alibaba.fastjson2:fastjson2` | `fastjson2/java` | `Fastjson2JsonContractAdapter` |

Jackson 和 Gson 可沿用应用已有的序列化器配置。泛型 DTO 可使用对应 Jackson 版本的 `TypeReference<TContract>`、Gson 的 `TypeToken<TContract>` 或 fastjson2 的 `TypeReference<TContract>`。fastjson2 按声明的 DTO 类型读取，写入时使用映射所返回的具体 DTO。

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

每次读取一个完整文档，由读入映射决定如何处理根级 `null`。可以沿用所选库的命名策略和自定义序列化配置。

## C++

将 `src/ports/cpp/LuminPack.Cpp/include` 和选定 JSON 库的头文件加入 include 路径。各适配器都用 UTF-8，在 `luminpack::json_adapters` 下各自的命名空间中提供 `serialize` 和 `deserialize`。读入映射返回的模型需要自行持有从 JSON 文档取出的数据。

| 库 | `luminpack/json_adapters` 下的头文件 | 命名空间后缀 | 写入映射的返回值 |
| --- | --- | --- | --- |
| nlohmann/json | `nlohmann_json.h` | `nlohmann_json` | `nlohmann::json` 或可转换的 DTO |
| RapidJSON | `rapidjson.h` | `rapidjson` | 使用传入的文档分配器构造的 `rapidjson::Value` |
| Boost.JSON | `boost_json.h` | `boost_json` | `boost::json::value`，或 `boost::json::value_from` 支持的 DTO |
| jsoncons | `jsoncons.h` | `jsoncons` | `jsoncons::json`，或 `jsoncons::encode_json` 支持的 DTO |

应用可以链接 `Boost::json`，也可以在一个编译单元中编译 `<boost/json/src.hpp>`。使用 MSVC 和 Boost 1.83 自行编译该源码时，为目标定义 `BOOST_JSON_NO_LIB` 和 `BOOST_CONTAINER_NO_LIB`。nlohmann/json、RapidJSON 和 jsoncons 适配器只需要头文件。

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

使用 RapidJSON 写入时，构造 `rapidjson::Value(rapidjson::kObjectType)`，用传入的分配器和 `AddMember` 添加字段，再返回该值。使用 nlohmann/json 读取时，可以检查传入的 `const nlohmann::json&`，也可以对已定义转换规则的 DTO 调用 `get<TContract>()`。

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

[Go 模块](modules/luminpack.go.cn.md)自带使用 `encoding/json` 的适配函数。用结构体和 JSON 标签声明契约。映射函数可以返回错误来拒绝不支持的值。需要在映射中识别根级 `null` 时，使用指针 DTO。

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

使用 `goccy/go-json` 时，在应用的 `go.mod` 中引用可选模块，并将 `replace` 指向本地仓库目录。

```go
require github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson v0.0.0

replace github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson => ../LuminPack/src/ports/go/LuminPack.Go/adapters/gojson
```

导入 `github.com/TheLight-233/LuminPack/src/LuminPack.Go/adapters/gojson`，把同一套模型和 DTO 映射传给 `gojson.MarshalJSONContract` 或 `gojson.UnmarshalJSONContract`。

## JavaScript 和 TypeScript

从 [TypeScript 包](modules/luminpack.typescript.cn.md)导入 `createJsonContractAdapter`。读入映射接收 `unknown`，在构造模型前检查值的结构。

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

为 [Rust crate](modules/luminpack.rust.cn.md)启用 `values` 特性。以下示例需要在调用方添加启用了 `derive` 的 `serde`，以及 `serde_json`。适配器写出 UTF-8 字节，从字节切片读取。如果契约类型支持借用，DTO 和读入映射的结果都可以借用输入数据。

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

用 `Option<TContract>` 接收 JSON `null`。映射函数可以返回 `serde_json::Error`，拒绝不符合契约的 DTO 或模型。

## Python

从 [Python 包](modules/luminpack.python.cn.md)导入 `JsonContractAdapter`。默认使用标准库 `json`，也可以传入 `orjson` 的编码和解码函数。`dumps` 返回后端原有的结果类型，`json` 返回 `str`，`orjson` 返回 UTF-8 `bytes`。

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

需要生成 LuminPack 原生文档的绑定时，见[跨语言指南](portable-runtime.cn.md)。
