<div align="center">

# ✨ LuminPack

**面向 .NET 和 Unity 的二进制与 JSON 序列化**

*为游戏存档与网络消息生成 C# 读写代码*

[![NuGet](https://img.shields.io/nuget/v/LuminPack.svg?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/LuminPack)
[![Downloads](https://img.shields.io/nuget/dt/LuminPack.svg?style=flat-square&logo=nuget&label=Downloads)](https://www.nuget.org/packages/LuminPack)
[![License](https://img.shields.io/github/license/TheLight-233/LuminPack?style=flat-square&label=License)](../LICENSE)
[![Stars](https://img.shields.io/github/stars/TheLight-233/LuminPack?style=flat-square&logo=github&label=Stars)](https://github.com/TheLight-233/LuminPack/stargazers)

![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![.NET Standard](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Unity](https://img.shields.io/badge/Unity-Mono%20%7C%20IL2CPP-000000?style=flat-square&logo=unity&logoColor=white)
![NativeAOT](https://img.shields.io/badge/NativeAOT-ready-2EA043?style=flat-square)

[English](../README.md) · **简体中文**

[安装](#安装) &nbsp;·&nbsp; [快速开始](#快速开始) &nbsp;·&nbsp; [基准测试](#基准测试) &nbsp;·&nbsp; [跨语言](#跨语言) &nbsp;·&nbsp; [使用指南](#使用指南)

</div>

<a id="-net-特性"></a>

<table>
<tr>
<td width="50%" valign="top">

### ⚡ 编译期生成

为模型生成专用读写代码，直接复制符合条件的非托管数据块。

</td>
<td width="50%" valign="top">

### ♻️ 对象复用

用 `ref` 读入已有对象，复用数组、列表和字典，减少每帧的内存分配。

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 📝 存档兼容

开启版本容忍后，可以增删、重排或重命名字段，继续读取旧版存档。

</td>
<td width="50%" valign="top">

### 🔗 多态与引用

用 Union 支持多态。开启引用跟踪后，可以还原共享对象和循环引用。

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🎮 Unity 与 AOT

支持 Mono、IL2CPP 和 NativeAOT，Unity 项目可选用 Burst 加速。

</td>
<td width="50%" valign="top">

### 🌐 跨语言契约

从 C# 导出一份契约，为 C++、Java、Go、TypeScript、Rust 和 Python 生成绑定。

</td>
</tr>
</table>

<a id="安装"></a>

## 📦 安装

```shell
dotnet add package LuminPack --version 2.0.0-rc.4
```

[**NuGet · 2.0.0-rc.4**](https://www.nuget.org/packages/LuminPack/2.0.0-rc.4) 包含运行时、Next 生成器、IDE 快速修复与 IL 重写工具。用 IDE 安装时勾选“包括预发行版”。

> **.NET** &nbsp; [项目文件与源码引用](getting-started.cn.md#安装) · 支持 .NET Standard 2.1 和 .NET 8–11<br>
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

[读写缓冲区与流 →](getting-started.cn.md#入口一览) &nbsp; · &nbsp; [复用现有对象 →](reuse.cn.md)

<a id="基准测试"></a>

## 📊 基准测试

**🎮 游戏存档** &nbsp;·&nbsp; 同一份存档包含嵌套对象、列表、字典和字符串。条形越短，读写耗时越低。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/SerializeBenchmark-dark.svg">
  <img alt="游戏存档基准" src="assets/benchmarks/SerializeBenchmark-light.svg" width="100%">
</picture>

图中倍数以 LuminPack 耗时为基准。 [查看 CI 运行记录](https://github.com/TheLight-233/LuminPack/actions/runs/43699899116) · `ff599dc` · Linux x64 · AMD EPYC 9V45

<details>
<summary><b>🔬 测试环境与复现方法</b></summary>

| 测试环境 | |
| --- | --- |
| 运行环境 | GitHub Actions `ubuntu-latest`，[CI 工作流](../.github/workflows/ci.yml)的 `Benchmark (linux-x64)` 任务 |
| CPU | AMD EPYC 9V45 · 2 核 / 4 线程 |
| 系统 | Ubuntu 26.04.1 LTS |
| 运行时 | .NET 11.0.0 + Satori GC（Server GC）· X64 RyuJIT x86-64-v4（AVX-512） |
| 工具 | BenchmarkDotNet 0.15.6 · .NET SDK 11.0.100 |
| 参数 | `TieredPGO-Satori` 任务（启用分层编译与动态 PGO）· 3 个进程 × 15 次迭代，8–30 次预热，保留离群值 |
| 对照库 | Nino 4.0.0-rc.7 · MemoryPack 1.21.4 · MessagePack 3.1.12 · System.Text.Json（运行时自带）· Newtonsoft.Json 13.0.4 · RE:Dox（CAPCOM.REDox 1.0.0） |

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

下表按同一次运行中各套件的操作取平均，使用 **LuminPack 耗时 ÷ 对照库耗时**。数值小于 1 表示 LuminPack 耗时更短。

| 主机 | Nino | MemoryPack | MessagePack | System.Text.Json | Newtonsoft.Json | RE:Dox |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Linux x64 · AMD EPYC 9V45 | 0.78 | 0.42 | 0.11 | 0.55 | 0.21 | 0.36 |
| Linux Arm64 · Neoverse-N2 | 0.79 | 0.37 | 0.10 | 0.57 | 0.22 | 0.35 |
| macOS x64 · Intel Core i7-8700B | 1.08 | 0.49 | 0.12 | 0.58 | 0.24 | 0.35 |

在 Intel macOS 主机的多态测试中，LuminPack 的写入耗时是 Nino 的 1.53 倍，读取是 1.37 倍。这台主机的进程间波动也最大。

</details>

<details>
<summary><b>🧮 序列化矩阵 · 5,318 组有效对比</b></summary>

矩阵对比 LuminPack、MemoryPack、Nino 和 System.Text.Json。154 个样本覆盖标量、框架类型、集合和模型图，另有 51 类集合 × 值、字符串、对象元素，分三种规模（8、256、4,096）以及值不断变化的场景。每个格子是全部有效配对中 LuminPack ÷ 对照库的均值，下方直方图展示全部 5,318 个配对。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/matrix-dark.svg">
  <img alt="序列化矩阵" src="assets/benchmarks/matrix-light.svg" width="100%">
</picture>

矩阵在同一次 CI 运行中、另一台 `ubuntu-latest` 机器上执行（AMD EPYC 9V74，.NET 10.0.15，Server GC，关闭分层编译），3 个进程 × 9 轮，每轮打乱各库的执行顺序。对照库自身往返校验失败的样本不参与配对（各场景合计 MemoryPack 28 项、Nino 92 项、System.Text.Json 225 项）。System.Text.Json 没有根对象复用操作。

</details>

<details>
<summary><b>🌐 六种语言的运行时基准</b></summary>

六种语言使用同一组 `SimpleClass` 和 `CharacterSaveData` 模型。在各自的语言内对比 LuminPack 默认 Binary 模式与 UTF-8 JSON，分别测量序列化和反序列化。

| Runtime | Binary 对照库 | UTF-8 JSON 对照库 |
| --- | --- | --- |
| C++ | struct_pack、Bitsery、cereal、MessagePack-C++ | RapidJSON、jsoncons、nlohmann/json、simdjson（读取） |
| Java | Kryo、MessagePack、Jackson CBOR、Fastjson2 JSONB | Jackson、Gson、Fastjson2 |
| Go | CBOR、MessagePack、encoding/gob | encoding/json、goccy/go-json、jsoniter |
| TypeScript | @msgpack/msgpack、msgpackr、cbor-x | V8 JSON、@jsonjoy.com/json-pack、fast-json-stringify + V8 |
| Rust | bincode, Postcard, rmp-serde | serde_json |
| Python | msgspec (MessagePack), msgpack, pickle (protocol 5) | orjson, msgspec, json |

<!-- portable-benchmark-charts:start -->
<!-- portable-benchmark-charts:end -->

[基准工作流](https://github.com/TheLight-233/LuminPack/actions/workflows/portable-benchmarks.yml) · [测试方法与复现](ci.cn.md#各语言-runtime-基准)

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

<a id="-功能速览"></a>
<a id="-文档"></a>
<a id="使用指南"></a>

## 📚 使用指南

**设计模型** &nbsp; [定义类型](defining-types.cn.md) · [版本容忍与引用跟踪](versioning.cn.md) · [多态与 Union](polymorphism.cn.md) · [自定义格式化器](custom-formatters.cn.md)

**读写数据** &nbsp; [读写 API](getting-started.cn.md) · [复用与对象池](reuse.cn.md) · [压缩](compression.cn.md)

**格式与安全** &nbsp; [编译期选项](options.cn.md) · [数据格式](formats.cn.md) · [输入限制与安全](security.cn.md)

**构建部署** &nbsp; [IDE 快速修复](code-fixes.cn.md) · [自动生成](generation-modes.cn.md) · [Unity、Burst 与 NativeAOT](unity.cn.md)

<a id="-平台扩展包"></a>
<a id="平台扩展"></a>

### 🧩 平台扩展

按需从源码引用以下项目。

| 场景 | 项目 |
| --- | --- |
| 🎮 游戏与引擎 | [Unity](modules/LuminPack.Unity.cn.md) · [Burst](modules/LuminPack.Burst.cn.md) · [MonoGame](modules/LuminPack.MonoGame.cn.md) |
| 🎨 界面与图形 | [Avalonia](modules/LuminPack.Avalonia.cn.md) · [MAUI](modules/LuminPack.Maui.cn.md) · [WPF](modules/LuminPack.Wpf.cn.md) · [SkiaSharp](modules/LuminPack.SkiaSharp.cn.md) · [System.Drawing](modules/LuminPack.Drawing.cn.md) |
| 🌐 Web 与 JSON | [ASP.NET Core](modules/LuminPack.AspNetCore.cn.md) · [JSON 适配器](json-compatibility.cn.md) |

## 🤝 参与项目

- [贡献指南](CONTRIBUTING.cn.md) · [架构](architecture.cn.md) · [设计约束](mechanism-contract.cn.md)
- [LuminPack 编程助手技能](../skills/luminpack/SKILL.md) · [仓库协作规则](../AGENTS.md)

## 📄 许可与致谢

LuminPack 采用 [MIT 许可证](../LICENSE)。早期设计借鉴了 [MemoryPack](https://github.com/Cysharp/MemoryPack)。JSON 浮点数格式化移植自 [xjb](xjb-NOTICE.md)，遵循 [Apache 2.0 许可证](xjb-LICENSE.txt)。

[xxHash 许可证](xxhash-LICENSE.txt) · [Poly1305 声明](poly1305-donna-NOTICE.txt) · [Mono.Cecil 许可证](mono-cecil-LICENSE.txt)

---

<div align="center">

[↑ 返回顶部](#-luminpack) &nbsp; · &nbsp; [English](../README.md) &nbsp; · &nbsp; **简体中文**

</div>
