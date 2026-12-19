# 🚀 快速开始

[English](getting-started.md) · [返回 README](README.cn.md)

## 安装

### .NET

LuminPack 支持 `netstandard2.1`、`net8.0`、`net9.0`、`net10.0` 和 `net11.0`。

[NuGet 上的 LuminPack 2.0.0-rc.4](https://www.nuget.org/packages/LuminPack/2.0.0-rc.4) 包含运行时、Next 源代码生成器、IDE 快速修复和 IL 重写工具。在 IDE 中搜索时，请勾选“包括预发行版”。也可以使用下面的命令或项目引用。

```shell
dotnet add package LuminPack --version 2.0.0-rc.4
```

```xml
<ItemGroup>
  <PackageReference Include="LuminPack" Version="2.0.0-rc.4" />
</ItemGroup>
```

### Unity

见 [Unity、IL2CPP 与 NativeAOT](unity.cn.md)。

### 从源码引用

```xml
<ItemGroup>
  <ProjectReference Include="path/to/LuminPack/src/core/LuminPack.Core/LuminPack.Core.csproj" />
  <ProjectReference Include="path/to/LuminPack/src/generators/LuminPack.Generator.Next/LuminPack.Generator.Next.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

## 第一个类型

```csharp
using LuminPack;
using LuminPack.Attribute;

[LuminPackable]
public partial class Person
{
    public int Age { get; set; }
    public string Name { get; set; } = "";
}
```

在调用处引入 `LuminPack` 命名空间，即可用同一个模型读写二进制和 JSON。

```csharp
var person = new Person { Age = 18, Name = "Light" };

byte[] bytes = LuminPackSerializer.Serialize(person);
Person copy = LuminPackSerializer.Deserialize<Person>(bytes);

string json = LuminPackSerializer.SerializeJson(person);
Person fromJson = LuminPackSerializer.DeserializeJson<Person>(json);

LuminPackSerializer.Deserialize(bytes, ref copy);
```

编译器能确定具体类型时，Next 可以将调用直接绑定到生成的读写代码。现代编译器支持静态拦截，旧版编译器可使用包内的 IL 后处理器。详见[静态拦截](generation-modes.cn.md#静态拦截)和[运行时注册](custom-formatters.cn.md#runtime-registration)。

带 `ref` 参数的读取方法返回消耗的字节数（或字符数）。

需要保留动态字段或只读取一部分内容时，可以用 [JSON DOM](json-dom.cn.md)。从源码引用 Core 和 Next 后，可以通过 `document.RootElement["payload"].Deserialize<Person>()` 将选中的子树读成模型。

## 入口一览

| 输入 / 输出 | 二进制 | JSON |
| --- | --- | --- |
| `byte[]` / `string` | `Serialize(value)` | `SerializeJson(value)` |
| `ReadOnlySpan<byte>`、`ReadOnlySequence<byte>` | `Deserialize(span, ref value)` | `DeserializeJson(span, ref value)`；也支持 `ReadOnlySpan<char>` 和 `string` |
| `LuminBufferWriter` | `Serialize(value, buffer)`、`Deserialize(buffer, ref value)` | `SerializeJson(value, buffer)`、`DeserializeJson(buffer, ref value)` |
| `IBufferWriter<byte>` | `Serialize(value, bufferWriter)` | `SerializeJson(value, bufferWriter)` |
| `Stream` | `SerializeAsync(stream, value)`、`DeserializeAsync<T>(stream)` | |

每个入口还有一个带选项配置的形式，例如 `Serialize<Person, LuminPackUtf8LengthOptions>(value)`，见[选项](options.cn.md)。

判断快照是否变化时，可保存 [`BinaryHash<T>(record)`](options.cn.md#binary-hash) 返回的 64 位哈希值。计算时会跳过结构体填充。该 API 需要[从源码引用](#从源码引用)当前的 Core 和 Next，NuGet RC.4 尚未包含此功能。

流由调用方持有，不会被关闭。异步读取会缓冲完整输入；连续消息的分帧由你的协议负责。

```csharp
await LuminPackSerializer.SerializeAsync(stream, person, cancellationToken);
Person result = await LuminPackSerializer.DeserializeAsync<Person>(stream, cancellationToken: cancellationToken);
```

<a id="reusing-a-buffer"></a>
## 复用缓冲区

接收 `LuminBufferWriter` 的重载从当前游标追加，共用引用身份和版本 schema 登记。复用同一缓冲区写入独立记录前，请调用 `Reset()`。可单独读取的版本容忍记录也遵循这一规则。

```csharp
using var output = new LuminPack.Utility.LuminBufferWriter(true);
LuminPackSerializer.Serialize(person, output);
int firstEnd = output.CurrentIndex;
LuminPackSerializer.Serialize(person, output);   // output.GetSpan() 中按顺序包含两条记录

output.Reset();                                  // 重置写入计数和操作状态，保留容量
LuminPackSerializer.Serialize(person, output);
```

| 方法 | 作用 |
| --- | --- |
| `Reset()` | 重置写入计数和当前游标，清除读写操作状态（包括引用和 schema 登记），保留容量。 |
| `ResetWrittenCount()` | 重置写入计数和当前游标，保留容量及读写状态中的引用身份和 schema 登记。写出一个数据块后，调用此方法可继续同一次操作。 |

调用 `ResetAndRelease()` 会清除读写操作状态并归还当前数组，writer 仍可继续使用。用完后，自行构造的 writer 应调用 `Dispose()`，从池中租用的 writer 则调用 `LuminBufferWriterPool.Return(writer)`。

- 写入抛出异常后，已写入的字节和引用状态仍然保留。开始下一次独立写入前调用 `Reset()`。
- 需要重新开始写入并保留读取状态时，依次调用 `output.ResetWrittenCount()` 和 `output.WriterState.ResetOperationState()`。
- 名称以 `AndReset` 结尾的复制与压缩方法在成功后重置写入计数和游标，并保留读写操作状态。
- 追加的 JSON 文档之间不会插入分隔符，请自己记录边界。
- 返回 `byte[]`、`string` 的重载以及流、`IBufferWriter<byte>` 重载自己管理缓冲区和状态。

## 压缩

`LuminCompressor`（位于 `LuminPack.Utility`）用 LuminPack LZ 帧格式压缩任意字节序列；`[LuminPackCompress]` 用于压缩单个非托管数组成员：

```csharp
byte[] packed = LuminCompressor.Compress(bytes);
byte[] unpacked = LuminCompressor.Decompress(packed);
```

编解码器采用带紧凑长度扩展的 `LUM2` 帧。缓冲区容量、帧编码和验证规则参见[压缩](compression.cn.md)。

## 下一步

- [定义类型](defining-types.cn.md)：成员、顺序、构造、回调、支持的类型。
- [多态](polymorphism.cn.md)与[版本容忍](versioning.cn.md)。
- [复用与零分配](reuse.cn.md)。
