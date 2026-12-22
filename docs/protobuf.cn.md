# Protobuf 二进制消息

[English](protobuf.md) · [定义类型](defining-types.cn.md) · [选项](options.cn.md)

对端已使用 Protobuf 时，可通过 `GeneratorType.Protobuf` 让 Next 直接为普通 C# 模型生成二进制读写代码。按现有 `.proto` 指定字段号、标量编码和字段存在性。应用无需引入 Protobuf 运行库，也不需要额外的中间模型。

假设原来的 proto3 消息如下。

```proto
syntax = "proto3";
message Move {
  uint32 entity_id = 1;
  uint32 tick = 2;
  sint32 dx = 3;
  sint32 dy = 4;
  optional int32 facing = 5;
  bool moving = 6;
}
```

声明对应的字段，仍使用原有的序列化入口。

```csharp
using LuminPack;
using LuminPack.Attribute;

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Move
{
    [LuminPackOrder(1)] public uint EntityId { get; set; }
    [LuminPackOrder(2)] public uint Tick;
    [LuminPackOrder(3, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dx;
    [LuminPackOrder(4, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dy;
    [LuminPackOrder(5)] public int? Facing;
    [LuminPackOrder(6)] public bool Moving;
}

public static class Example
{
    public static Move Decode(byte[] bytes) => LuminPackSerializer.Deserialize<Move>(bytes)!;

    public static byte[] Encode() => LuminPackSerializer.Serialize(
        new Move { EntityId = 150, Dx = -2, Facing = 0 });
}
```

示例输出 `08 96 01 18 03 28 00`。字段 5 显式写入了零值，将它设为 `null` 会省略该字段。接收端可以按任意顺序发送字段。[Protobuf 没有唯一的规范化字节表示](https://protobuf.dev/programming-guides/serialization-not-canonical/)，跨实现验证时应比较解码结果。

## 复用输出缓冲区和字段存储

`Serialize(value)` 返回调用方持有的 `byte[]`。如果无需为每条消息分配结果数组，可以[复用缓冲区](getting-started.cn.md#reusing-a-buffer)，调用 `LuminPackSerializer.Serialize(value, output)`。用完 `output.GetSpan()` 中的数据后，调用 `output.Reset()` 再写下一条独立消息。该 Span 借用缓冲区的存储，使用期间请勿改写或释放缓冲区。首次初始化、扩容和业务回调仍可能产生分配。

`LuminPackSerializer.Deserialize(bytes, ref value)` 可以复用内容相同的字符串、字节数组和打包的数值或布尔字段。在 .NET 8 及以上版本，还可以复用未变化的嵌套消息、值类型中的引用、非打包的数值或布尔集合，以及由消息、字符串或字节数组组成的重复字段。map 在条目和遍历顺序均相同时也可以复用。例如，快照只更新帧号时可以保留实体列表。若仅一个实体变化，可以替换列表和该实体，同时保留其他未变化的实体。

每次读取都会检查输入字段。未变化的对象可能与之前保存的引用共享，若需要独立的对象图，请使用新建读取。带回调、自定义构造、池租用或递归存储的嵌套类型仍走常规读取路径。字段乱序、出现后续分段或内容变化时，可能需要新的存储。缺失字段仍恢复为 Protobuf 默认值。

## 字段契约

在此模式下，`LuminPackOrder(n)` 的 `n` 就是字段号。字段号必须唯一，范围为 1 至 536870911，排除 19000 至 19999。保留原有编号空缺，删除字段后也不要复用其编号。缺少字段号、编号冲突或契约不受支持时会报告 `LuminPack126`。线格式中不包含成员名。

| Protobuf 字段 | C# 存储 | `LuminPackOrder` 附加设置 |
| --- | --- | --- |
| `int32`、`int64`、`uint32`、`uint64` | `int`、`long`、`uint`、`ulong` | 默认 varint |
| `sint32`、`sint64` | `int`、`long` | `ProtobufEncoding = LuminPackProtobufEncoding.ZigZag` |
| `sfixed32`、`sfixed64`、`fixed32`、`fixed64` | `int`、`long`、`uint`、`ulong` | `ProtobufEncoding = LuminPackProtobufEncoding.Fixed` |
| `bool`、`float`、`double`、枚举 | `bool`、`float`、`double`、底层类型为 `int` 的枚举 | 保持原有枚举值 |
| `string`、`bytes` | `string`、`byte[]` | 如需区分缺失与空值，采用可空存储并设置 `ProtobufOptional = true` |
| `optional` 值类型 | `int?`、`bool?` 等受支持的可空值类型 | `null` 表示缺失 |
| 消息 | 另一个 Protobuf 类或结构体 | 需要表达缺失时使用类或可空结构体 |
| `repeated` | 一维数组或 `List<T>` | 可打包的标量默认打包写入。设置 `ProtobufPacked = false` 逐个写出 |
| `map<K, V>` | `Dictionary<K, V>` | 整数键用 `ProtobufKeyEncoding` 指定编码。布尔和字符串键使用默认编码。`ProtobufEncoding` 作用于值 |

读取时可混用多段打包和非打包数据。重复字段按顺序追加，重复的字典键和单值标量取最后一个值，同一嵌套消息的多次出现会合并。即使复用根对象，缺失字段也会恢复为协议默认值。缺失的隐式字符串、字节串和重复字段会读成空值。除空的 oneof 包装消息外，集合元素不能为 `null`。二进制字符串始终按 UTF-8 字节长度编码。[编码规范](https://protobuf.dev/programming-guides/encoding/) · [字段存在性](https://protobuf.dev/programming-guides/field_presence/)

## 消息类型的 oneof

用 [Union](polymorphism.cn.md) 接口或无状态抽象类表示 [proto3 oneof](https://protobuf.dev/programming-guides/proto3/#oneof)。根类型和每个具体消息类都选择 Protobuf 模式。Next 自动发现程序集中的实现类。自动编号和原协议一致时，无需标注分支特性。

```proto
message Start { int32 id = 1; }
message Stop {}
message Command { oneof action { Start start = 1; Stop stop = 2; } }
message Packet {
  oneof action { Start start = 1; Stop stop = 2; }
  Command next = 3;
  repeated Command history = 4;
}
```

```csharp
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public interface ICommand { }

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Start : ICommand
{
    [LuminPackOrder(1)] public int Id;
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Stop : ICommand { }

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Packet
{
    public ICommand? Action { get; set; }
    [LuminPackOrder(3)] public ICommand? Next;
    [LuminPackOrder(4)] public List<ICommand?> History = new();
}
```

- `Action` 没有编号，选中的分支直接写在 `Packet` 中。分支编号在整条消息中必须唯一。未选择分支时不写任何字节，选中空消息 `Stop` 时写出 `12 00`。
- `Next` 带有编号，外层保留一条带长度的 `Command`。选中 `Stop` 时写出 `1A 02 12 00`。`History` 的每个元素都有独立的外层消息。单独收发 `Command` 用 `Serialize<ICommand>(value)` 和 `Deserialize<ICommand>(bytes)`。直接序列化具体类型 `Start` 只会写出 `Start` 的消息体。
- 外层消息没有已知分支时读成 `null`。重复字段中的空选择会写成空消息，保留元素位置。单值字段为 `null` 时省略外层消息。如果需要区分缺失和存在但未选择分支，请显式声明包装类，在其中放一个未编号的 Union 成员。
- 连续收到同一消息分支时合并内容，切换到其他已知分支时清除旧值。未知字段不会改变当前分支。

自动编号按全限定类型名的序数顺序从 1 开始，跳过已显式占用的编号。新增或重命名类可能导致编号变化。**对已上线协议，建议固定编号**，例如在 Union 根类型上标注 `[LuminPackUnion(7, typeof(Start))]`。该特性接受 16 位无符号编号。Protobuf 模式下禁用 0 和 19000 至 19999。写入时，最多 32 个分支按精确运行时类型匹配，超过 32 个分支走虚分派，参与类型需要声明为 `partial`。读取时按 Protobuf 字段 tag 做 `switch`。二进制中没有原生 Union 哈希。

## 标量和混合类型的 oneof

为每个分支保留原字段号，给同组成员设置相同的 `ProtobufOneOf` 名称。分支可用标量、枚举、字符串、字节串、具体消息类或可空消息结构体。此写法也支持超过 Union 16 位范围的字段号。组名只在生成时使用，不占线格式空间。

```proto
message Envelope {
  oneof body { int32 id = 1; string text = 2; Move move = 3; }
  map<sint32, fixed64> counts = 4;
}
```

```csharp
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Envelope
{
    [LuminPackOrder(1, ProtobufOneOf = "body")] public int? Id;
    [LuminPackOrder(2, ProtobufOneOf = "body")] public string? Text;
    [LuminPackOrder(3, ProtobufOneOf = "body")] public Move? Move;

    [LuminPackOrder(4, ProtobufKeyEncoding = LuminPackProtobufEncoding.ZigZag,
                       ProtobufEncoding = LuminPackProtobufEncoding.Fixed)]
    public Dictionary<int, ulong> Counts = new();

    public LuminPackProtobufUnknownFields Unknown { get; set; }
}
```

未选中的分支用 `null` 表示。字典为空时，`new Envelope { Id = 0 }` 写出 `08 00`，`new Envelope { Text = "" }` 写出 `12 00`。每组最多设置一个分支，否则写入会抛出 `ArgumentException`。读取时最后一个已识别的分支生效。同一消息分支连续出现时会合并，切换到别的分支再切回来时从空消息开始。分支不能直接使用字典、重复字段或 `ProtobufOptional`。

## 保留未知字段

默认情况下读取器跳过未知字段。需要[转发新版字段](https://protobuf.dev/programming-guides/proto3/#unknown-fields)时，在需要保留它们的每个 class 或 struct 中声明一个可访问、可读写的 `LuminPackProtobufUnknownFields` 字段或自动属性，无需标注 `LuminPackOrder`。该成员不占用字段号，也不参与生成的 JSON 读写。独立 Union 若需转发没有已知分支的消息，请显式声明包装类，放入不带编号的 Union 成员和未知字段存储成员。

- 没有未知字段时，保留机制不分配内存。需要保留时，读取器持有独立于输入的副本。`Unknown.Length` 表示字节数，`Unknown.Bytes` 提供只读视图。赋值 `default` 即可丢弃。
- 替换读取会清除这次缺失的字段。合并消息时按收到的顺序追加未知记录。写入时在已知字段后附上这些记录，保留原始标签、长度和负载。整体字段顺序可能变化。如果依赖原始顺序，尤其是旧版中转服务要编辑可能含新版分支的 oneof 时，应保留原始输入。
- 只在相同消息契约间复用这份存储。未定义的枚举值保留在枚举成员中。已知字段号遇到不匹配的线类型时按未知记录处理。格式错误仍会被拒绝。

## 消息边界与兼容性

- 每次只传入一条完整消息。根读取会消费全部剩余输入，推进式和 `ref` 读取也遵循这条规则。空输入表示默认消息。具体消息的根对象不能写入 `null`。保留原有传输层的分帧逻辑，包括 gRPC 消息头。
- 使用非泛型消息类型。继承仅支持上述 oneof 模式。每个嵌套消息都要选择同一模式。多条消息需要放在包装消息的带编号字段中。此模式不能同时使用引用跟踪、压缩特性或 `LuminPackBounded`。
- 包装类型和 `Any` 等标准消息按原字段定义为普通消息，类型 URL 由应用解析。当前不自动处理 proto2 必填校验、扩展或 `.proto` 导入。上线前请用老系统的真实数据验证双向互读。
- 根类型的[输入限制](security.cn.md)约束输入字节数、集合元素数、字符串长度和消息深度。根消息计为第一层。同一字段的多段打包数据共享元素数上限。
- `SerializeJson` 和 `DeserializeJson` 仍使用 LuminPack 的 JSON 规则。LuminPack 跨语言二进制契约导出会跳过 Protobuf 消息。切换已有 LuminPack 模型的模式会改变它的二进制表示，若仍要读取原格式存档，请另保留原模型声明。
