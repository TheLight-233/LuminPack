# 📐 数据格式

[English](formats.md) · [返回 README](README.cn.md)

二进制与 JSON 是两套独立的协议。不要把 `Serialize` 的输出交给 `DeserializeJson`，反之亦然。

## 二进制

以下布局描述 LuminPack 自有格式。选择 [`GeneratorType.Protobuf`](protobuf.cn.md) 时，根输入和输出是一条独立的 Protobuf 消息。

所有值都是小端序。

二进制 `float` 和 `double` 保留存储中的 IEEE 754 位模式。在 Windows x86 上，CLR 按值返回独立的浮点数时，可能把信号 NaN 转为静默 NaN。需要在二进制往返中保留信号位时，请用 `LuminPackSerializer.Deserialize(bytes, ref value)`。

### 非托管值

不含引用的结构体按原始内存存储（包括 padding），除非它的 `StructLayout` 选项另有规定（见 [32/64 位结构体布局](options.cn.md#struct-layout)）。

在 `Tagged` 和 `Packed` 下，每个 `DateTimeOffset` 占 10 字节。前 8 字节是 UTC 时钟的 tick 数（`Int64`），后 2 字节是带符号的 UTC 偏移分钟数（`Int16`）。数组和列表保留数量头，每个元素都使用此表示。读取端会拒绝超出 ±14 小时的偏移，以及 UTC 或本地 tick 数超出 `DateTime` 范围的值。显式选择 `Native` 时，两端运行时的布局必须相同。

[`BinaryHash<T>(record)`](options.cn.md#binary-hash) 按字段顺序计算单份快照的哈希。计算时会跳过结构体填充和布局标签，保留字段位模式、字符串编码字节和元素顺序。

### Object 对象

`(byte memberCount, [values...])`

成员数为 0 到 249，`255` 表示 `null`。之后按成员顺序写值。

### 版本容忍对象

| 记录 | 字节 |
| --- | --- |
| 完整 | `251, 0x40 + profile, byte count, u64 schema, u64 descriptors[count], payloads` |
| 简写 | `251, 0x50 + profile, 规范无符号 base-128 序号, payloads` |
| 空值 | `255` |

完整记录的每个描述符包含名称键、类型契约哈希及宽度码。宽度码 0–250 表示确切字节数，254 使用记录自身的字符串分帧，255 表示负载前带四字节无符号长度。简写记录引用当前作用域内可见的既有描述符表。读取方也接受修订版 1，它把所有负载长度写在负载之前。详见[版本容忍](versioning.cn.md#binary-framing)。

### 引用跟踪对象

| 记录 | 字节 |
| --- | --- |
| 初次出现 | `byte memberCount, VarInt referenceId, 按位置编码或版本容忍 记录体` |
| 回引用 | `250, VarInt referenceId` |
| 空值 | `255` |

初次出现的标记为写入方的成员数（0–249），接着是显式引用 id 及所选格式的记录。版本容忍记录体可以是完整或简写记录。

### 字符串

长度模式，UTF-16：`(int header, payload)`。`-1` 表示 `null`，`0` 表示 `""`。正偶数 header 表示随后 UTF-16 码元的字节数。当所有字符都不超过 U+00FF 时，改写紧凑形式：奇数 header `(length << 1) | 1`，随后每个字符一个 Latin-1 字节。两种形式的字符数都是 `header >> 1`，读取时都接受。

长度模式，UTF-8：`(int utf8ByteCount, int utf16Length, utf8Bytes)`。未知时 `utf16Length` 可以为 `-1`。

可选的 `VarInt` 模式将每个长度字段替换为 `header + 1` 的规范无符号 base-128 编码（1–5 字节），负载不变。零表示 null，一表示空长度。UTF-16 在该映射前保留 Latin-1 标记；UTF-8 写两个长度字段，null 使用两个零头，空字符串使用两个一头。非 null 的 UTF-8 可变长度记录要求精确的非负字符数。读写双方必须选择 `VarInt`；默认仍为固定长度，集合元素数保持固定宽度。版本容忍记录使用配置标签 4 表示 UTF-8 VarInt，标签 5 表示 UTF-16 VarInt。

Token 模式用 U+0000 结束每个字符串。`null` 和 `""` 都会读成 `""`。如果字符串中包含 U+0000，.NET 写入器会抛出 `ArgumentException`。需要保留这个字符时，请在读写两端使用 Length 或 VarInt。

### Union

Next 为类和接口 Union 的每个生成分支写入四字节名称哈希。零表示空值。运行时注册的分支以 `0xFFFFFFFF` 开头，后接委托写入的数字标签和数据。详见[多态](polymorphism.cn.md)。

C# `union` 声明的分支序号 0 到 249 写 `(byte tag, value)`，更大的序号写 `(250, ushort tag, value)`。`255` 表示空值。

### 集合

`(int count, [values...])`。`-1` 表示 `null`。

### 元组

`(values...)`。固定数量、非空的值序列；`KeyValuePair<K,V>` 和 `ValueTuple<...>` 使用这种格式。

### 可空包装

标量 `Nullable<T>`、引用类型 `Tuple`、`Lazy`、`Version`、`Uri`、`CultureInfo`、`TimeZoneInfo` 和 `Type` 在负载前写一个非空标记；`null` 是单字节 `255`。

二进制 `TimeZoneInfo` 记录使用标记 `0` 携带发送端的完整序列化快照，标记 `1` 按当前配置的字符串格式携带系统时区标识。Next 写入器为 `TimeZoneInfo.Utc` 或系统目录中身份相同的实例选择标记 `1`。在 .NET 8 及以上版本，如果当前 `TimeZoneInfo.Local` 实例的标识、基准偏移量、规则和名称都与目录项一致，也使用标记 `1`。自定义时区写入完整快照，同名的自定义名称和规则也会保留。接收端使用自身时区目录中的规则解析标识，缺少对应标识时引发 `TimeZoneNotFoundException`。读取这类记录需要支持标记 `1` 的读取器。JSON 携带完整快照。

## JSON

[JSON DOM](json-dom.cn.md) 字段直接嵌入所选 JSON 值，保留数字原文、转义、属性顺序和重复键。DOM 类型仅支持 JSON。

默认文本编码为 UTF-16；在根类型上使用 `[LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)]` 选择 UTF-8。双方必须使用相同编码。

| C# 值 | JSON |
| --- | --- |
| `null` | `null` |
| 整数、浮点数、`decimal` | number |
| `bool` | `true` / `false` |
| `string` | 按 JSON 规则转义的字符串 |
| `char` | 一个 UTF-16 码元。.NET 读取器接受单个 `\uXXXX` 转义，包括代理码元，将 `""` 读作 U+0000，并拒绝多个码元。补充平面字符请用 `string`。 |
| `Guid`、`DateTime`、`DateTimeOffset`、`TimeSpan` 等 | string |
| `[LuminPackable]` 对象 | object；属性名就是 C# 成员名 |
| 数组和顺序集合 | `[1, 2, 3]` |
| 多维数组 | `[[1,2],[3,4]]` |
| `KeyValuePair<K,V>` | `{"Key":"one","Value":1}` |
| 字符串键的框架字典 | `{"one":1,"two":2}`。读取时也接受包含 `Key` 和 `Value` 的对象数组。 |
| 键为 `sbyte`、`byte`、`short`、`ushort`、`int`、`uint`、`long` 或 `ulong` 的字典 | `{"5":true,"-7":false}`。空字典写成 `{}`。 |
| 其他键类型的字典 | `[{"Key":true,"Value":7}]` |
| `Tuple`、`ValueTuple` | `{"Item1":7,"Item2":"text"}`。CLR 第八个组件是嵌套的 `Rest` 对象。 |
| `PriorityQueue<TElement,TPriority>` | 按堆枚举顺序写成 `[{"Element":"task","Priority":3}]` |
| `Lazy<T>` | 直接写求值结果，如 `7` 或 `"text"`。实例为空时写 `null`。 |
| 类或接口 Union | 生成 case 使用 `{"$type": hash, "$value": {...}}`。注册 case 使用数字标签。参见[多态](polymorphism.cn.md#json)。 |
| 引用跟踪 | 第一次出现时写 `$id`，之后写 `{"$ref": id}` |

- 整数属性名使用十进制 ASCII 数字，负数以减号开头。读取时检查声明类型的范围，拒绝 `+1`、`01` 和 `-0` 等写法。读取也接受键值对数组。字符串键 `"01"` 仍按字符串处理。
- 字典属性名按 JSON 字符串规则转义。重复键沿用相应字典的插入或覆盖行为。若无法识别字符串键接口或只读包装器的底层字典，仍可写出键值对数组，以保存自定义实现的 `null` 键等值。键值对列表保留重复键和顺序，如 `[{"Key":"a","Value":1},{"Key":"a","Value":2}]`。
- 属性顺序不影响匹配。读取器跳过未知属性。普通记录缺失的成员保持默认值，键值对、元组和优先队列条目则要求所有具名组件齐全。
- 矩形数组每一维对应一层嵌套，同级各行的形状必须一致。`[[],[]]` 表示 2 × 0 矩阵。如果下界非零、空维度遮住后续维度的长度，或展开空行所需的分隔符超过 UTF-16 文档大小上限，则使用形状对象，如 `{"Lengths":[0,3],"LowerBounds":[0,0],"Values":[]}`。元素按行优先顺序排列。
- `Lazy<string>` 实例存在但内部值为空时写 `{"Value":null}`。嵌套的标量包装用 `{"$lazyNull":2}` 表示第 2 层的值为空。结构化负载本身可能有 `Value` 或 `$lazyNull` 属性，因此内部空值使用 `"$lazy:null:1"` 这样的字符串标记，层数从 1 开始。字符串负载中的同名文本仍是普通字符串。`Lazy` 内的默认 `ArraySegment<T>` 或 `ImmutableArray<T>` 也需要空值标记。已初始化的空集合写成 `[]`。
- `NaN` 和无穷大不是合法的 JSON 数字：写入时抛出异常，读取时 `1e999` 这类超出范围的数字会被拒绝。
- 读取时执行 `MaxJsonDepth`（默认 1024）。处理外部来源的 JSON 请开启 `ValidateJsonSyntax`。
- `$type`、`$value`、`$id`、`$ref` 是保留名。
- 二进制多维数组格式只支持下界为 0。NativeAOT 无法创建下界非 0 的数组，因此在 NativeAOT 上读取这种 JSON 会抛出 `PlatformNotSupportedException`。

如需和其他序列化器交换对外 JSON 契约，可以用 [JSON 兼容适配器](json-compatibility.cn.md)把 LuminPack 模型映射成对外 DTO。
