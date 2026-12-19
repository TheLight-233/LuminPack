# JSON DOM

[English](json-dom.md) · [返回 README](README.cn.md)

当消息有固定信封和动态内容、只需要读取少量字段，或者要在保留未知属性的同时局部修改文档时，可以使用 DOM。结构固定时可直接调用 `LuminPackSerializer.DeserializeJson<T>` 读取模型。

[从源码引用 Core 和 Next](getting-started.cn.md#从源码引用)，并引入 `LuminPack` 命名空间。Core 提供只读文档和可变树。Next 支持把子树读取为强类型，并在模型中使用 DOM 字段。DOM 仅用于 JSON，没有二进制表示。

## 读取指定值

```csharp
using LuminPack;

using var document = LuminJsonDocument.Parse(
    """{"items":[{"id":7,"label":"first"},{"id":9,"label":"second"}]}""");

LuminJsonElement items = document.RootElement["items"];
int firstId = items[0]["id"].GetInt32();
bool found = items[1]["label"].ValueEquals("second"u8);

foreach (var item in items.EnumerateArray())
{
    if (item.TryGetProperty("id"u8, out var id))
        Console.WriteLine(id.GetInt32());
}

LuminJsonElement saved = document.RootElement.GetPointer("/items/1").Clone();
```

元素是指向原始输入和索引的值类型视图。调用 `GetArrayLength()` 和 `GetPropertyCount()` 可以直接得到数组长度和属性数目。顺序访问用 `EnumerateArray()` 或 `EnumerateObject()`，两者都提供结构体 `foreach` 枚举器。对象属性提供 `Name`、`NameElement`、`NameEquals` 和 `Value`。

属性名按解码后的文本做区分大小写的序号比较。枚举保留原有顺序和重复键，按名称查找返回最后一个匹配项。键不存在时，`TryGetProperty` 返回 false，输出元素为 `Undefined`。显式 `null` 的种类是 `LuminJsonValueKind.Null`，此时 `GetString()` 返回 null。按错误的种类读取会抛出异常。处理混合数据时可先查看 `ValueKind`。

`GetPointer` 和 `TryGetPointer` 使用普通 JSON Pointer 语法。空路径选中当前值。名称中的 `/` 写成 `~1`，`~` 写成 `~0`。数组下标从零开始，不允许前导零。路径不接受 URI 片段或追加标记。

## 输入和生命周期

| 入口 | 输入由谁持有 | 结果如何使用 |
| --- | --- | --- |
| `LuminJsonDocument.Parse(string)` | 文档直接持有不可变的 UTF-16 字符串 | 用完释放文档 |
| `LuminJsonDocument.Parse(ReadOnlySpan<char>)` | 将字符窗口复制到字符串 | 用完释放文档 |
| `LuminJsonDocument.Parse(ReadOnlySpan<byte>)` 或 `Parse(in ReadOnlySequence<byte>)` | 将 UTF-8 复制到文档私有的池化缓冲区 | 用完释放文档 |
| `LuminJsonDocument.ParseBorrowed(ReadOnlyMemory<byte>)` | 就地读取调用方提供的 UTF-8 窗口 | 文档释放前必须保持输入有效且内容不变 |
| `LuminJsonElement.Parse(...)` 或 `LuminJsonNode.Parse(...)` | 持有原字符串或复制 UTF-8 输入 | 无需手动释放 |

只读文档允许并发读取。所有读取完成后再调用 `Dispose()`，这也包括使用借用的 Span 和枚举器。复制一个 `LuminJsonElement` 只会复制视图。用 `Clone()` 独立保留子树，或用 `ToNode()` 得到可以独立编辑的副本。

解析会校验单个完整的 JSON 值，包括分隔符、转义、UTF-8、UTF-16 代理对和数字的有限范围。默认最大嵌套深度为 1024，可以通过 `maxDepth` 指定。非正数关闭深度限制。处理外部数据时还应在解析前限制输入大小，详见[输入安全](security.cn.md)。

## 避免临时字符串

- UTF-8 输入优先用 `GetProperty("id"u8)`，UTF-16 输入优先用 `GetProperty("id")`。两者都接受 Span。`NameEquals` 和 `ValueEquals` 比较解码后的文本。
- 对于编码匹配且没有转义的字符串，`TryGetStringUtf8` 和 `TryGetStringUtf16` 可以借用去掉引号后的内容。`CopyString(Span<byte>)` 和 `CopyString(Span<char>)` 将解码或转码后的内容写到足够大的目标缓冲区，返回写入的字节数或字符数。
- `GetRawUtf8()` 和 `GetRawUtf16()` 按文档原编码借用原始值，保留引号、转义和内部空白。`GetRawText()` 和 `ToUtf8Bytes()` 返回独立结果。文档最外层的前后空白不包含在内。
- 数字可以用 `GetInt32`、`GetUInt32`、`GetInt64`、`GetUInt64`、`GetSingle`、`GetDouble` 和 `GetDecimal` 读取。整数要求原文符合整数语法且数值没有越界。读取十进制数时直接使用原始数字。
- `WriteTo(IBufferWriter<byte>)` 输出 UTF-8。在已有 JSON 写入器中使用 `WriteTo<TOptions>(ref writer)`，传入外层文档的配置，由写入器维护编码和分隔符。

## 编辑文档

```csharp
using LuminPack;

var tree = LuminJsonNode.Parse("""{ "items": [ {"id":1} ], "cost":1.00e2 }""");
tree["items"][0]["id"] = 2;
tree["items"].AsArray().Add(new LuminJsonObject { ["id"] = 3 });
tree["note"] = null;
tree.AsObject().Remove("note");

string json = tree.ToJsonString();
LuminJsonElement snapshot = tree.ToElement();
```

解析后的树只在访问时创建子节点。替换已有值时可以直接复制未修改的片段，保留数字原文、转义和空白。插入和删除会重新生成受影响容器的标点，未修改的子树仍然保留原文。

赋值会替换最后一个同名属性，找不到时追加。`Add` 允许追加重复键，`Remove` 删除最后一个匹配项。赋值 null 会存入 JSON null。每个节点只能有一个父节点，移动前先移除，或使用 `DeepClone()` 复制。可变树需要调用方自行同步访问。`ToElement()` 返回独立快照，后续修改不会影响它。

## 在生成模型里保留动态 JSON

```csharp
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;

var envelope = LuminPackSerializer.DeserializeJson<Envelope, LuminPackUtf8LengthOptions>(
    """{"Kind":"score","Data":{"Points":9001}}"""u8);
Score score = envelope.Data.Deserialize<Score, LuminPackUtf8LengthOptions>();
string forwarded = LuminPackSerializer.SerializeJson(envelope);

[LuminPackable]
public partial class Envelope
{
    public string Kind = "";
    public LuminJsonElement Data;
}

[LuminPackable]
public partial class Score
{
    public int Points;
}
```

`element.Deserialize<T>()` 使用目标类型声明的配置，`element.Deserialize<T, TOptions>()` 允许显式指定配置。编码匹配时直接读取索引对应的原始片段，编码不同时只转换选中的值。生成代码沿用已有的输入限制、注册和静态绑定机制。使用扩展方法时请引入 `using LuminPack;`。

生成模型里的 `LuminJsonElement` 字段独立持有所选值，不依赖读取器的输入缓冲区。要修改字段可使用 `LuminJsonNode`，也可用 `LuminJsonObject`、`LuminJsonArray`、`LuminJsonContainer` 和 `LuminJsonValue` 限定种类。JSON null 读入节点引用字段时得到 C# null。`LuminJsonNode.Parse("null")` 会创建表示 null 的节点。`LuminJsonDocument` 字段同样独立持有输入，用完应释放。写入前请初始化元素字段，默认元素为 `Undefined`。

生成的 JSON 写入器直接输出这些值，不会给整段内容再加字符串引号。二进制读写执行到 DOM 格式化器时会抛出 `NotSupportedException`。如果协议还需要二进制表示，应单独定义二进制模型。
