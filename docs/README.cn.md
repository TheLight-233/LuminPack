<div align="center">

# ✨ LuminPack

**面向 .NET 和 Unity 的高性能序列化库**

*极速二进制 · 兼容 Protobuf · 高速强类型 JSON · 零拷贝 DOM 读取*

[![NuGet](https://img.shields.io/nuget/v/LuminPack.svg?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/LuminPack)
[![Downloads](https://img.shields.io/nuget/dt/LuminPack.svg?style=flat-square&logo=nuget&label=Downloads)](https://www.nuget.org/packages/LuminPack)
[![License](https://img.shields.io/github/license/TheLight-233/LuminPack?style=flat-square&label=License)](../LICENSE)
[![Stars](https://img.shields.io/github/stars/TheLight-233/LuminPack?style=flat-square&logo=github&label=Stars)](https://github.com/TheLight-233/LuminPack/stargazers)

![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![.NET Standard](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Unity](https://img.shields.io/badge/Unity-Mono%20%7C%20IL2CPP-000000?style=flat-square&logo=unity&logoColor=white)
![NativeAOT](https://img.shields.io/badge/NativeAOT-ready-2EA043?style=flat-square)

[English](../README.md) · **简体中文**

[安装](#安装) &nbsp;·&nbsp; [快速开始](#快速开始) &nbsp;·&nbsp; [数据压缩](#数据压缩) &nbsp;·&nbsp; [基准测试](#基准测试) &nbsp;·&nbsp; [跨语言](#跨语言) &nbsp;·&nbsp; [使用指南](#使用指南)

</div>

<a id="-net-特性"></a>

<table align="center" width="100%">
<tr>
<td width="50%" align="center" valign="middle">

### ⚡ 极速原生二进制

布局匹配时，直接整块复制非托管数据。<br>复用缓冲区可**零分配写入**，读取时可[复用对象](reuse.cn.md)。<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🔌 加速 Protobuf，协议不变

为 C# 模型直接生成 [Protobuf 读写代码](protobuf.cn.md)。<br>沿用现有线格式，客户端和服务端可独立升级。<br><br>

</td>
</tr>
<tr>
<td width="50%" align="center" valign="middle">

### 🚀 高速强类型 JSON

编译时为 C# 模型生成专用读写代码。<br>直接匹配 [UTF-8 属性名](json-name-lookup.cn.md)，省去临时字符串分配。<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🌳 JSON DOM 零拷贝读取

直接在 UTF-8 原文上[建立索引](json-dom.cn.md)。<br>按需查询和编辑，只把选中的子树转成 C# 对象。<br><br>

</td>
</tr>
<tr>
<td width="50%" align="center" valign="middle">

### 🎮 Unity 原生支持与 Burst 加速

支持 Unity Mono、IL2CPP 和 NativeAOT。<br>启用 [Burst](modules/LuminPack.Burst.cn.md) 加速批量内存复制和 UTF-8 转码。<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🌐 一份 C# 模型，多端互通

从 C# [生成绑定](#跨语言)，让 C++、Java、Go、TypeScript、Rust 和 Python 共享同一套二进制和 JSON 格式。<br><br>

</td>
</tr>
</table>

<a id="安装"></a>

## 📦 安装

```shell
dotnet add package LuminPack --version 2.0.0-rc.5
```

[**NuGet · 2.0.0-rc.5**](https://www.nuget.org/packages/LuminPack/2.0.0-rc.5) 包含运行时、Next 生成器、IDE 快速修复与 IL 重写工具。用 IDE 安装时勾选“包括预发行版”。

> **.NET** &nbsp; [项目文件与源码引用](getting-started.cn.md#安装) · 支持 .NET Standard 2.1 和 .NET 8–11<br>
> **包内功能** &nbsp; [Protobuf](protobuf.cn.md) · [JSON DOM](json-dom.cn.md)<br>
> **Unity** &nbsp; [安装与 IL2CPP](unity.cn.md) · [Unity 类型](modules/LuminPack.Unity.cn.md) · [Burst](modules/LuminPack.Burst.cn.md)

<a id="快速开始"></a>

## 🚀 快速开始

把下面的代码放进控制台项目的 `Program.cs`，用同一个模型保存二进制存档，再用 JSON 查看玩家进度。

```csharp
using System;
using LuminPack;
using LuminPack.Attribute;

var state = new PlayerState { Level = 3, Score = 1250 };

byte[] bytes = LuminPackSerializer.Serialize(state);
PlayerState restored = LuminPackSerializer.Deserialize<PlayerState>(bytes);

string json = LuminPackSerializer.SerializeJson(restored);
PlayerState copy = LuminPackSerializer.DeserializeJson<PlayerState>(json);

Console.WriteLine(json);

[LuminPackable]
public partial struct PlayerState
{
    public byte Level;
    public int Score;
}
```

**输出** &nbsp; `{"Level":3,"Score":1250}`

给 `partial` 类型加上 `[LuminPackable]`，生成器就会在项目中生成读写代码。上例的 `Serialize` 返回字节数组，`SerializeJson` 返回字符串。要直接写入已有缓冲区或网络流，可以选择[相应的读写重载](getting-started.cn.md#入口一览)。

### 🧭 功能速览

展开一个场景，用其中的完整示例替换 `Program.cs` 即可运行。

<details>
<summary><b>♻️ 更新背包，复用界面绑定的物品列表</b></summary>

界面已经持有 `items` 的引用。用 `ref` 读入新背包后，它仍指向原来的列表，列表里的物品已经更新。

```csharp
using System;
using System.Collections.Generic;
using LuminPack;
using LuminPack.Attribute;

var bag = new Inventory();
var items = bag.Items;
var next = new Inventory { Items = { 7, 42 } };

byte[] bytes = LuminPackSerializer.Serialize(next);
LuminPackSerializer.Deserialize(bytes, ref bag);

Console.WriteLine(ReferenceEquals(items, bag.Items));
Console.WriteLine(string.Join(", ", items));

[LuminPackable]
public partial class Inventory
{
    public List<int> Items = new();
}
```

先输出 `True`，再输出 `7, 42`。

[哪些对象和集合可以复用 →](reuse.cn.md)

</details>

<details>
<summary><b>📝 给昵称字段改名，兼容旧存档</b></summary>

旧版把玩家名存为 `Name`。新版改用 `DisplayName`，还新增了 `Coins`。两个版本都启用版本容忍。

```csharp
using System;
using LuminPack;
using LuminPack.Attribute;

var oldSave = new SaveV1 { Name = "Lumi" };
byte[] bytes = LuminPackSerializer.Serialize(oldSave);
SaveV2 save = LuminPackSerializer.Deserialize<SaveV2>(bytes);

Console.WriteLine($"{save.DisplayName} / {save.Coins}");

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public partial class SaveV1
{
    public string Name = "";
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public partial class SaveV2
{
    [LuminPackOldName("Name")]
    public string DisplayName = "";
    public int Coins;
}
```

输出 `Lumi / 0`。`DisplayName` 读到了旧名称对应的值，旧存档中没有的 `Coins` 取默认值。

[存档兼容规则 →](versioning.cn.md)

</details>

<details>
<summary><b>🎭 用同一个基类发放金币或徽章</b></summary>

同一个 `Reward` 入口可以读写 `Coins` 和 `Badge`。生成器会收集当前程序集中标有 `[LuminPackable]` 的派生类型。

```csharp
using System;
using LuminPack;
using LuminPack.Attribute;

Reward reward = new Coins { Amount = 50 };
byte[] bytes = LuminPackSerializer.Serialize(reward);
Reward copy = LuminPackSerializer.Deserialize<Reward>(bytes);

Console.WriteLine(copy is Coins { Amount: 50 });

[LuminPackable]
public abstract partial class Reward { }

[LuminPackable]
public sealed partial class Coins : Reward
{
    public int Amount;
}

[LuminPackable]
public sealed partial class Badge : Reward
{
    public int Id;
}
```

输出 `True`。按基类读取后，得到的仍是数量为 50 的金币奖励。

[多态与 Union →](polymorphism.cn.md)

</details>

<details>
<summary><b>🔗 还原两个房间之间的双向通道</b></summary>

从起点进入大厅，再从大厅回到起点。给 `Room` 开启引用跟踪，就能保留这条循环路径。

```csharp
using System;
using LuminPack;
using LuminPack.Attribute;

var home = new Room();
var hall = new Room { Exit = home };
home.Exit = hall;

byte[] bytes = LuminPackSerializer.Serialize(home);
Room copy = LuminPackSerializer.Deserialize<Room>(bytes);

Console.WriteLine(ReferenceEquals(copy, copy.Exit?.Exit));

[LuminPackable, LuminPackOption(TrackReferences = true)]
public partial class Room
{
    public Room? Exit;
}
```

输出 `True`。沿着两个出口走一圈，回到的是原来的房间实例。

[共享引用和循环引用 →](versioning.cn.md#reference-tracking)

</details>

<a id="数据压缩"></a>

## 🗜️ 数据压缩

用 `LuminCompressor` 压缩[快速开始](#快速开始)中序列化得到的 `bytes`，也可以给非托管类型的数组成员标注 `[LuminPackCompress]`，只压缩该数组。默认写入 **LUM3 Turbo**，解压时自动识别 LUM3 和 LUM2。

```csharp
using LuminPack.Utility;

byte[] frame = LuminCompressor.Compress(bytes);
byte[] unpacked = LuminCompressor.Decompress(frame);
```

通过第二个参数选择写入方式，例如 `LuminCompressor.Compress(bytes, LuminCompression.Compact)`。LUM3 的四个档位共用一个解码器。

**本机实测（非 CI）** · Apple M5 Pro · ARM64 · .NET 11.0.1 Release · Silesia 语料库的 12 个文件 · `9e7ab721`

| 写入方式 | 适用场景 | 压缩 MB/s ↑ | 解压 MB/s ↑ | 压后占原始大小 ↓ |
| --- | --- | ---: | ---: | ---: |
| LUM3 `Turbo` | 通用场景，默认档位 | 965 | 5,609 | 41.34% |
| LUM3 `Fast` | 速度优先，跳过分块熵编码 | **1,008** | **5,800** | 45.84% |
| LUM3 `Balanced` | 适当降低速度，进一步缩小体积 | 814 | 4,332 | 38.30% |
| LUM3 `Compact` | 存储或传输时优先减小体积 | 710 | 3,048 | **34.14%** |
| `Lum2` | 接收端仅支持 LUM2 | 622 | 3,321 | 42.37% |

<details>
<summary>测试方法及相对 Turbo 的耗时</summary>

三个单线程进程各自预热后计时五轮，每轮随机打乱写入顺序。每个文件单独压缩并解压校验。吞吐量按原始总字节数 211,938,580 除以每轮总耗时计算，采用十进制 MB/s。压后大小包含帧头。表中各项取中位数。使用可复用的 Span 缓冲区时，五种写入方式在预热后的压缩和解压托管分配均为 0 字节。

耗时比为该档位耗时除以同轮 Turbo 耗时，小于 1 表示更快。方括号内为第 25 和第 75 百分位。

| 写入方式 | 压缩耗时 / Turbo | 解压耗时 / Turbo |
| --- | ---: | ---: |
| `Fast` | 0.946 [0.936, 0.959] | 0.964 [0.950, 0.999] |
| `Balanced` | 1.169 [1.160, 1.174] | 1.306 [1.294, 1.323] |
| `Compact` | 1.344 [1.333, 1.365] | 1.845 [1.837, 1.883] |
| `Lum2` | 1.541 [1.522, 1.572] | 1.719 [1.681, 1.739] |

[逐轮数据（CSV）](assets/benchmarks/compression-local.csv)

</details>

[缓冲区大小、帧格式与校验 →](compression.cn.md)

<a id="基准测试"></a>

## 📊 基准测试

**🎮 游戏存档** &nbsp;·&nbsp; 同一份存档包含嵌套对象、列表、字典和字符串。条形越短，读写耗时越低。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/SerializeBenchmark-dark.svg">
  <img alt="游戏存档基准" src="assets/benchmarks/SerializeBenchmark-light.svg" width="100%">
</picture>

每组条形图使用独立刻度，倍数为 **对照库耗时 ÷ 该组首行耗时**。Protobuf 组比较 LuminPack Protobuf 和 protobuf-net。两者写入时都复用缓冲区，三组模型的输出逐字节一致。[CI #118](https://github.com/TheLight-233/LuminPack/actions/runs/50967669925) · `598f3943` · Linux x64 · AMD EPYC 9V45

<details>
<summary><b>🔬 测试环境与复现方法</b></summary>

| 测试环境 | |
| --- | --- |
| 运行环境 | GitHub Actions `ubuntu-latest`，[CI 工作流](../.github/workflows/ci.yml)的 `Benchmark (linux-x64, main)` 任务 |
| CPU | AMD EPYC 9V45 · 2 核 / 4 线程 |
| 系统 | Ubuntu 26.04.1 LTS |
| 测量进程 | .NET 11.0.0-ci + Satori GC（Server GC）· X64 RyuJIT x86-64-v4（AVX-512） |
| BenchmarkDotNet 宿主 | .NET 10.0.16 |
| 工具 | BenchmarkDotNet 0.15.8 · .NET SDK 11.0.101 |
| 参数 | `TieredPGO-Satori` · 3 个进程，每个进程预热 8–30 次、测量 15 次，单次目标 250 毫秒，保留离群值 |
| 对照库 | Nino 4.0.0-rc.10 · MemoryPack 1.22.0 · MessagePack 4.1.1 · protobuf-net 3.4.68 · System.Text.Json（运行时自带）· Newtonsoft.Json 13.0.4 · RE:Dox（CAPCOM.REDox 1.0.14） |

[本地运行命令](CONTRIBUTING.cn.md#基准测试) · [原始图表数据](assets/benchmarks/summary.json)

</details>

<details>
<summary><b>📊 简单类、多态与 JSON</b></summary>

#### 简单类

包含整数、100 个 Transform、字典和多态成员的类。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/SimpleBenchmark-dark.svg">
  <img alt="简单类基准" src="assets/benchmarks/SimpleBenchmark-light.svg" width="100%">
</picture>

#### 多态

包含 1,000 个元素的多态对象列表，循环使用 20 种具体类型。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/PolymorphismBenchmark-dark.svg">
  <img alt="多态基准" src="assets/benchmarks/PolymorphismBenchmark-light.svg" width="100%">
</picture>

#### JSON

同一份游戏存档的 JSON 文本，与 .NET JSON 库对比（System.Text.Json 使用源生成上下文）。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/JsonBenchmark-dark.svg">
  <img alt="JSON 基准" src="assets/benchmarks/JsonBenchmark-light.svg" width="100%">
</picture>

</details>

<details>
<summary><b>🖥️ 三台主机的耗时比</b></summary>

下表按主机列出 `TieredPGO-Satori` 下 **LuminPack 耗时 ÷ 对照库耗时** 的算术平均值，越低越好。protobuf-net 列使用 LuminPack Protobuf，其他二进制列使用 LuminPack 原生格式。每个二进制库对比三种模型的读写，共 6 项。每个 JSON 库对比游戏存档的读写，共 2 项。

| 主机 | Nino | MemoryPack | MessagePack | protobuf-net | System.Text.Json | Newtonsoft.Json | RE:Dox |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Linux x64 · AMD EPYC 9V45 | 0.76 | 0.38 | 0.19 | 0.20 | 0.43 | 0.17 | 0.28 |
| Linux Arm64 · Neoverse-N2 | 0.69 | 0.33 | 0.18 | 0.16 | 0.45 | 0.17 | 0.29 |
| macOS x64 · Intel Core i7-8700B | 0.76 | 0.41 | 0.17 | 0.16 | 0.37 | 0.15 | 0.28 |

每台主机各测 44 项。进程均值相差超过 10% 的测试在 macOS 上有 21 项，在 Linux x64 上有 2 项，在 Linux Arm64 上有 0 项。解读 macOS 上的小幅差异时需留意这一波动。

</details>

<details>
<summary><b>🧮 序列化矩阵 · 5,318 组有效对比</b></summary>

矩阵对比 LuminPack、MemoryPack、Nino 和 System.Text.Json。154 个样本覆盖标量、框架类型、集合和模型图，另有 51 类集合 × 值、字符串、对象元素，分三种规模（8、256、4,096）以及值不断变化的场景。每个格子是全部有效配对中 LuminPack ÷ 对照库的均值，下方直方图展示全部 5,318 个配对。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/matrix-dark.svg">
  <img alt="序列化矩阵" src="assets/benchmarks/matrix-light.svg" width="100%">
</picture>

[矩阵数据](assets/benchmarks/matrix-summary.json)来自同一次 CI 运行中的另一台 `ubuntu-latest` 主机（Intel Xeon Platinum 8573C，.NET 11.0.0-ci，Satori GC，关闭分层编译）。3 个进程各跑 9 轮，每轮打乱各库的执行顺序。对照库自身往返校验失败的样本不参与配对（各场景合计 MemoryPack 28 项、Nino 92 项、System.Text.Json 225 项）。System.Text.Json 没有根对象复用操作。

</details>

<details>
<summary><b>🌐 六种语言的运行时基准</b></summary>

六种语言都用 `SimpleClass` 和 `CharacterSaveData` 测试默认 Binary 模式和 UTF-8 JSON。请在同一语言、同一模型、同一操作内比较各库。条形表示耗时中位数，细线表示样本范围，倍数为 **LuminPack 耗时 ÷ 对照库耗时**。

| Runtime | Binary 对照库 | UTF-8 JSON 对照库 |
| --- | --- | --- |
| C++ | struct_pack、Bitsery、cereal、MessagePack-C++ | RapidJSON、jsoncons、nlohmann/json、simdjson（读取） |
| Java | Kryo、MessagePack、Jackson CBOR、Fastjson2 JSONB | Jackson、Gson、Fastjson2 |
| Go | CBOR、MessagePack、encoding/gob | encoding/json、goccy/go-json、jsoniter |
| TypeScript | @msgpack/msgpack、msgpackr、cbor-x | V8 JSON、@jsonjoy.com/json-pack、fast-json-stringify + V8 |
| Rust | bincode, Postcard, rmp-serde | serde_json |
| Python | msgspec (MessagePack), msgpack, pickle (protocol 5) | orjson, msgspec, json |

<!-- portable-benchmark-charts:start -->

数据来自 [CI 运行](https://github.com/TheLight-233/LuminPack/actions/runs/50967669925)（提交 `598f39437999`）。耗时越低越好。

#### C++

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/cpp-dark.svg">
  <img alt="C++ 序列化基准" src="assets/benchmarks/portable/cpp-light.svg" width="100%">
</picture>

#### Java

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/java-dark.svg">
  <img alt="Java 序列化基准" src="assets/benchmarks/portable/java-light.svg" width="100%">
</picture>

#### Go

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/go-dark.svg">
  <img alt="Go 序列化基准" src="assets/benchmarks/portable/go-light.svg" width="100%">
</picture>

#### TypeScript

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/typescript-dark.svg">
  <img alt="TypeScript 序列化基准" src="assets/benchmarks/portable/typescript-light.svg" width="100%">
</picture>

#### Rust

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/rust-dark.svg">
  <img alt="Rust 序列化基准" src="assets/benchmarks/portable/rust-light.svg" width="100%">
</picture>

#### Python

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/portable/python-dark.svg">
  <img alt="Python 序列化基准" src="assets/benchmarks/portable/python-light.svg" width="100%">
</picture>

<!-- portable-benchmark-charts:end -->

[图表数据（CSV）](assets/benchmarks/portable/summary.csv) · [基准工作流](https://github.com/TheLight-233/LuminPack/actions/workflows/portable-benchmarks.yml) · [测试方法与复现](ci.cn.md#各语言-runtime-基准)

</details>

<a id="跨语言"></a>

## 🌍 跨语言

在 C# 中定义模型并[导出契约](portable-runtime.cn.md)，再为目标语言生成绑定。以 `Example.Message` 为例，各语言可以这样写入二进制数据。

| 语言 | 序列化 | 运行时指南 |
| --- | --- | --- |
| **C++** | `luminpack::serialize(value)` | [C++20 库与生成的编解码器](modules/luminpack.cpp.cn.md) |
| **Java** | `Message.serialize(value)` | [JDK 运行时与生成绑定](modules/luminpack.java.cn.md) |
| **Go** | `generated.SerializeMessage(value)` | [Go 模块与生成的类型](modules/luminpack.go.cn.md) |
| **TypeScript** | `message.serialize(value)` | [ES 模块与类型定义](modules/luminpack.typescript.cn.md) |
| **Rust** | `message::serialize(&value)?` | [强类型模型与原生文档](modules/luminpack.rust.cn.md) |
| **Python** | `message.serialize(value)` | [字典、列表与原生文档](modules/luminpack.python.cn.md) |

[六种语言的完整读写对照 →](portable-runtime.cn.md#使用生成的二进制-api) &nbsp; · &nbsp; [JSON 互通 →](json-compatibility.cn.md)

<a id="-文档"></a>
<a id="使用指南"></a>

## 📚 使用指南

| | 指南 | 适用场景 |
| :---: | --- | --- |
| 🚀 | [**读写 API**](getting-started.cn.md) | 选择字节数组、缓冲区或流，按需使用异步读写。 |
| 🔌 | [**Protobuf**](protobuf.cn.md) | 在 C# 模型上声明字段号、标量编码、字段存在性和 `oneof` 分支。 |
| 🌳 | [**JSON DOM**](json-dom.cn.md) | 查询和编辑 JSON，保留动态字段，或将子树读成强类型模型。 |
| 🎯 | [**定义类型**](defining-types.cn.md) | 选择要保存的字段和属性，指定构造函数与序列化回调。 |
| 📝 | [**版本兼容**](versioning.cn.md) | 让新旧存档互读，处理字段增删、重命名和缺失值。 |
| 🎭 | [**多态与 Union**](polymorphism.cn.md) | 通过接口或抽象类读写派生类型，处理泛型和跨程序集的实现。 |
| 🔗 | [**引用跟踪**](versioning.cn.md#reference-tracking) | 保留对象之间的共享引用，读写带有循环的对象图。 |
| ♻️ | [**复用与对象池**](reuse.cn.md) | 查阅各类集合的复用条件，配置实例池和缓冲区。 |
| 🔧 | [**编译期选项**](options.cn.md) | 选择字符串编码、JSON 限制和跨平台的结构体布局。 |
| ✍️ | [**自定义格式化器**](custom-formatters.cn.md) | 为第三方类型编写读写逻辑，按需注册自己的格式化器。 |
| 📐 | [**数据格式**](formats.cn.md) | 查看二进制记录和 JSON 的表示方式，对照字节排查读写差异。 |
| 🗜️ | [**数据压缩**](compression.cn.md) | 压缩整段二进制数据，或只压缩模型中的大型数组。 |
| 🛡️ | [**输入安全**](security.cn.md) | 为外部输入设置长度和深度限制，了解加密与校验。 |
| 💡 | [**IDE 快速修复**](code-fixes.cn.md) | 根据诊断编号找到修复方法，在编辑器里预览改动。 |
| ⚙️ | [**代码生成**](generation-modes.cn.md) | 了解哪些调用会生成专用代码，何时需要手动注册。 |
| 🎮 | [**Unity 与 AOT**](unity.cn.md) | 配置 Unity 项目、IL2CPP、Burst 和 NativeAOT 构建。 |
| 🌍 | [**跨语言契约**](portable-runtime.cn.md) | 从 C# 导出模型，为其他语言生成绑定并验证数据互通。 |

<a id="-平台扩展包"></a>
<a id="平台扩展"></a>

## 🧩 平台扩展

这些扩展按需从源码引用。选择项目名称即可查看安装方法、支持的类型和使用示例。

| | 扩展 | 支持的类型与功能 |
| :---: | --- | --- |
| 🎮 | [**Unity**](modules/LuminPack.Unity.cn.md) | 向量、四元数、矩阵、颜色、动画曲线和渐变。 |
| 🔥 | [**Burst**](modules/LuminPack.Burst.cn.md) | 在 Unity 中用 Burst 编译的 SIMD 内核加速批量读写。 |
| 🕹️ | [**MonoGame**](modules/LuminPack.MonoGame.cn.md) | 向量、矩阵和碰撞检测用的包围体。 |
| 🌐 | [**ASP.NET Core**](modules/LuminPack.AspNetCore.cn.md) | 为 MVC 和 Minimal API 接入二进制请求体和响应体。 |
| 🔄 | [**JSON 适配器**](json-compatibility.cn.md) | 对接 System.Text.Json、Newtonsoft.Json、LitJSON 和 ServiceStack.Text。 |
| 🖼️ | [**Avalonia**](modules/LuminPack.Avalonia.cn.md) | 界面布局使用的几何类型、颜色和变换矩阵。 |
| 📱 | [**MAUI**](modules/LuminPack.Maui.cn.md) | 跨平台绘图使用的 MAUI Graphics 几何类型和颜色。 |
| 🪟 | [**WPF**](modules/LuminPack.Wpf.cn.md) | 二维几何类型、三维坐标与颜色。 |
| 🖌️ | [**SkiaSharp**](modules/LuminPack.SkiaSharp.cn.md) | 绘图使用的几何类型、颜色和矩阵。 |
| 🎨 | [**System.Drawing**](modules/LuminPack.Drawing.cn.md) | 保留 `Color` 的颜色名称和系统颜色标识。 |

## 🤝 参与项目

欢迎提交 Issue 和 Pull Request。[贡献指南](CONTRIBUTING.cn.md) 介绍了如何构建项目、运行测试和复现基准。修改生成器或运行时前，可以先读[架构概览](architecture.cn.md)，再核对[需要保持的行为](mechanism-contract.cn.md)。

### 🤖 编程助手

给应用项目接入 LuminPack 时，可以把 [LuminPack 技能](../skills/luminpack/SKILL.md) 所在的目录复制到编程助手的技能目录。它包含模型声明、Union、版本兼容和自定义格式化器的示例。参与本仓库开发时，请让助手先阅读 [AGENTS.md](../AGENTS.md)。

## 📄 许可与致谢

LuminPack 采用 [MIT 许可证](../LICENSE)。早期设计借鉴了 [MemoryPack](https://github.com/Cysharp/MemoryPack)。

JSON 读取器在字符串扫描、转义解码和数字解析上借鉴了 [yyjson](https://github.com/ibireme/yyjson)。JSON 浮点数格式化移植自 [xjb](xjb-NOTICE.md)，遵循 [Apache 2.0 许可证](xjb-LICENSE.txt)。

[xxHash 许可证](xxhash-LICENSE.txt) · [Poly1305 声明](poly1305-donna-NOTICE.txt) · [Mono.Cecil 许可证](mono-cecil-LICENSE.txt)

---

<div align="center">

[↑ 返回顶部](#-luminpack) &nbsp; · &nbsp; [English](../README.md) &nbsp; · &nbsp; **简体中文**

</div>
