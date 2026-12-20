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

UTF-8 文档在建立索引时解码带转义的属性名和字符串值。未转义的文本直接引用输入，带转义的文本使用文档持有的共享缓冲区。两种情况都保留原始 JSON，借用的输入不会被改写。

解析并建立索引时会直接解码数字：整数节点保存无符号绝对值和符号，其他数字节点保存双精度值，因此标量读取不会再次解析原文本。原文读取、克隆和未修改内容的编辑仍使用原始拼写。浮点节点的单精度和 decimal 转换会使用原始文本，以保持舍入规则和精度。输入超过 536,870,911 个编码单元时以 `FormatException` 拒绝。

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

### 连续解析 UTF-8 消息

同一个消费循环可以用 `LuminJsonParser` 复用文档索引和转义缓冲区。每次调用 `ParseBorrowed` 都会让上一份结果的元素、属性、枚举器和借用的跨度失效，即使新输入解析失败也是如此。在下一次调用或释放前完成读取，保持输入有效且不变。要保留子树，请先调用 `Clone()`。每个并发消费者需要独立的解析器。

对于不超过 256 字节的消息，解析器最多保留四种消息结构的信息，其中可能包含属性名。它会核对结构并重新解析每个标量，结构变化时自动使用完整解析流程。解析器不会在下一次调用时读取旧的输入缓冲区。释放解析器会清除保留的属性名。请勿在提供输入的回调中重入或释放同一个解析器。

```csharp
using var parser = new LuminJsonParser();
foreach (ReadOnlyMemory<byte> message in messages)
{
    var root = parser.ParseBorrowed(message);
    if (root.TryGetProperty("id"u8, out var id) && id.TryGetInt32(out int number))
        Console.WriteLine(number);
}
```

## 遍历数值数组

已知一维数组中的元素都是数字时，可以直接使用 `EnumerateInt32Array()` 或 `EnumerateDoubleArray()`。它们按输入顺序读取，不会创建临时数值数组。每项的转换规则与 `GetInt32()` 或 `GetDouble()` 一致。遇到非数值、超出范围的整数或嵌套容器时，遍历会抛出异常。类型不确定时，使用 `EnumerateArray()` 和各元素的 `TryGet` 方法。

```csharp
using var doc = LuminJsonDocument.Parse("[1.5,2,-3.25]"u8);
double total = 0;
foreach (double value in doc.RootElement.EnumerateDoubleArray())
    total += value;
```

## 读取类型不确定的标量

`LuminJsonElement` 和 `LuminJsonNode` 都提供 `TryGetInt32`、`TryGetUInt32`、`TryGetInt64`、`TryGetUInt64`、`TryGetSingle`、`TryGetDouble`、`TryGetDecimal`、`TryGetBoolean` 和 `TryGetString`。每个方法都用对应类型的 `out` 参数返回结果。元素缺失、显式 `null`、类型不符或数值越界时，方法返回 `false`，结果为默认值。文档释放后再读取仍抛出 `ObjectDisposedException`。

```csharp
using LuminPack;

using var doc = LuminJsonDocument.Parse("""{"id":18446744073709551615,"enabled":false}"""u8);
var root = doc.RootElement;
if (root.TryGetProperty("id"u8, out var id) && id.TryGetUInt64(out ulong key))
    Console.WriteLine(key);
if (root["enabled"].TryGetBoolean(out bool enabled))
    Console.WriteLine(enabled);
```

JSON 的 `false` 和空字符串都能成功读取。`TryGetString(out string? value)` 会解码转义，遇到 JSON null 时返回 `false`，输出 `null`。此时 `GetString()` 仍返回 `null`。数值读取沿用对应 `Get` 方法的舍入和下溢规则。例如 `5e-324` 读成双精度是 `double.Epsilon`，读成单精度是零。

需要区分整数和浮点的写法时使用 `NumberKind`。只关心能否读成目标类型时，直接调用对应的 `TryGet` 方法即可。

| `LuminJsonNumberKind` | 解析后的值 |
| --- | --- |
| `Undefined` | 元素缺失或值不是数字 |
| `Integer` | 整数写法，范围从 `-9223372036854775808` 到 `18446744073709551615`，包括 `-0`。`TryGetInt64` 和 `TryGetUInt64` 至少有一个成功。 |
| `Floating` | 其他数字，包括 `1.0`、`1e2`、`-0.0` 和 `18446744073709551616`。两种整数读取均失败。 |

`TryGetDouble` 接受两类数字，大整数可能会舍入。新建或替换的整数节点归为 `Integer`。`decimal` 按写出的 JSON 和相同的数值范围判断，所以 `1m` 属于 `Integer`，`1.00m` 属于 `Floating`。新建的 `float` 和 `double` 节点保留 `Floating` 分类，即使写出的是整数。例如 `LuminJsonValue.Create(1.0d)` 写出 `1`，允许 `TryGetInt64` 成功读取。它的 `ToElement()` 快照和 `DeepClone()` 副本按生成的文本归为 `Integer`。

## 避免临时字符串

- UTF-8 输入优先用 `GetProperty("id"u8)`，UTF-16 输入优先用 `GetProperty("id")`。两者都接受 Span。`NameEquals` 和 `ValueEquals` 比较解码后的文本。
- 对于 UTF-8 输入，`TryGetStringUtf8` 可以借用任何字符串解码后去掉引号的字节，包括空字符串和带转义的字符串。对于 UTF-16 输入，`TryGetStringUtf16` 可以借用没有转义的字符串。`CopyString(Span<byte>)` 和 `CopyString(Span<char>)` 将内容复制或转码到足够大的目标缓冲区，并返回写入的单元数。
- `GetRawUtf8()` 和 `GetRawUtf16()` 按文档原编码借用原始值，保留引号、转义和内部空白。`GetRawText()` 和 `ToUtf8Bytes()` 返回独立结果。文档最外层的前后空白不包含在内。
- 数字可以用 `GetInt32`、`GetUInt32`、`GetInt64`、`GetUInt64`、`GetSingle`、`GetDouble` 和 `GetDecimal` 读取。整数要求原文符合整数语法且数值没有越界。读取十进制数时直接使用原始数字。
- `WriteTo(IBufferWriter<byte>)` 输出 UTF-8。在已有 JSON 写入器中使用 `WriteTo<TOptions>(ref writer)`，传入外层文档的配置，由写入器维护编码和分隔符。

## 编辑文档

### 输出时替换指定值

结构不变时可以使用 `LuminJsonEdit` 指定已有值和替换它的标量或子树。写入器复制未改动的原文区间，保留空白和数字拼写。原文档仍然只读。目标元素、用于替换的元素及其所属文档必须在写入结束前保持有效。输出缓冲区需要与输入相互独立。

```csharp
using System.Buffers;
using LuminPack;

using var doc = LuminJsonDocument.Parse("""{ "id":1, "items":[{"id":2}], "active":true }"""u8);
var root = doc.RootElement;
var output = new ArrayBufferWriter<byte>();
var id = root.GetProperty("items"u8)[0].GetProperty("id"u8);
root.WriteTo(output, new LuminJsonEdit(id, 17));

output.Clear();
root.WriteTo(output, [
    new LuminJsonEdit(id, 18),
    new LuminJsonEdit(root.GetProperty("active"u8), false)
]);
```

多个替换项用 `ReadOnlySpan<LuminJsonEdit>` 按原文顺序传入。目标必须是当前子树中互不重叠的值。重复目标、父子目标、属性名和其他文档中的目标都会被拒绝。

### 修改节点树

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

需要元素原文时用 `element.GetRawText()`，字符串会保留引号和转义。需要可变树当前的 JSON 文本时用 `node.ToJsonString()`。两者都可以用 `WriteTo(IBufferWriter<byte>)` 直接写入 UTF-8 目标。输出前要先检查元素是否存在，`Undefined` 没有对应的 JSON 文本。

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
