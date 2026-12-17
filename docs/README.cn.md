<div align="center">

# ✨ LuminPack

**面向 .NET、Unity 和 NativeAOT 的二进制与 JSON 序列化库**

[![NuGet](https://img.shields.io/nuget/v/LuminPack.svg?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/LuminPack)
[![Downloads](https://img.shields.io/nuget/dt/LuminPack.svg?style=flat-square&logo=nuget&label=Downloads)](https://www.nuget.org/packages/LuminPack)
[![License](https://img.shields.io/github/license/TheLight-233/LuminPack?style=flat-square&label=License)](../LICENSE)
[![Stars](https://img.shields.io/github/stars/TheLight-233/LuminPack?style=flat-square&logo=github&label=Stars)](https://github.com/TheLight-233/LuminPack/stargazers)

![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![.NET Standard](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Unity](https://img.shields.io/badge/Unity-Mono%20%7C%20IL2CPP-000000?style=flat-square&logo=unity&logoColor=white)
![NativeAOT](https://img.shields.io/badge/NativeAOT-ready-2EA043?style=flat-square)

[English](../README.md) · **简体中文**

[安装](#安装) · [快速开始](#快速开始) · [快照比较](#快照比较) · [使用指南](#使用指南) · [跨语言](#跨语言) · [基准测试](#基准测试)

</div>

用一个 C# 模型保存二进制存档，也能把同一份数据输出成便于检查的 JSON。LuminPack 在编译时生成读写代码。游戏客户端、服务端和工具还可以共享导出的[数据契约](portable-runtime.cn.md)。

<a id="-安装"></a>

## 安装

```shell
dotnet add package LuminPack --version 2.0.0-rc.4
```

[NuGet 预发布包 2.0.0-rc.4](https://www.nuget.org/packages/LuminPack/2.0.0-rc.4) 包含运行时、Next 源代码生成器、IDE 快速修复和 IL 重写工具，支持 **.NET Standard 2.1** 和 **.NET 8–11**。页首 NuGet 徽章显示稳定版。在 IDE 中安装 RC 时，请勾选“包括预发行版”。

[项目文件与源码引用](getting-started.cn.md#安装) · [Unity 安装与 IL2CPP](unity.cn.md) · [平台扩展](#平台扩展)

<a id="-快速开始"></a>

## 快速开始

把下面的代码放进控制台项目的 `Program.cs`。标注 `[LuminPackable]` 后，生成器会在你的程序集中提供 `LuminPackSerializer`。

```csharp
using System;
using LuminPack;
using LuminPack.Attribute;

var state = new PlayerState { Level = 3, Score = 1250 };

byte[] snapshot = LuminPackSerializer.Serialize(state);
PlayerState restored = LuminPackSerializer.Deserialize<PlayerState>(snapshot);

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

输出为 `{"Level":3,"Score":1250}`。已有对象可通过 `Deserialize(bytes, ref target)` 读入，符合条件的对象和集合可以[复用](reuse.cn.md)。

## 快照比较

上例的 `Level` 占 1 字节，`Score` 占 4 字节。按 4 字节对齐时，它们之间有 3 字节填充（padding）。下面两份小端序快照的字段完全相同，原始字节的哈希却可能不同。

```text
Level   Padding    Score
  03    00 00 00   E2 04 00 00
  03    A1 7C 05   E2 04 00 00
```

**源码版功能** · 使用[当前源码](getting-started.cn.md#从源码引用)中的 Core 和 Next，在上例的 `Console.WriteLine` 后加入以下两行。NuGet RC.4 尚未包含这个 API。

```csharp
byte[] next = LuminPackSerializer.Serialize(copy);
bool unchanged = LuminPackSerializer.BinaryEquals<PlayerState>(snapshot, next);
```

即使这 3 个填充字节不同，`unchanged` 仍为 `true`。[`BinaryEquals<T>`](options.cn.md#binary-equality) 直接比较两份完整记录中的字段字节，不会改写输入。它支持生成器能确定布局的定宽非托管值，以及由这些值组成的一维数组和 `List<T>`。比较数组时，类型参数也要写成数组，例如 `BinaryEquals<PlayerState[]>`。

<a id="-net-特性"></a>
<a id="-功能速览"></a>
<a id="-文档"></a>

## 使用指南

二进制写入可直接复制符合条件的非托管数据块。读取时可复用已有对象和缓冲区。需要保留共享引用或循环时，为模型启用 `TrackReferences`。

| 目标 | 指南 |
| --- | --- |
| 定义成员、构造函数和回调 | [定义类型](defining-types.cn.md) · [IDE 快速修复](code-fixes.cn.md) |
| 让旧存档支持字段增删与重命名 | [版本容忍与引用跟踪](versioning.cn.md) |
| 序列化接口、抽象类和派生类型 | [多态与 Union](polymorphism.cn.md) · [自定义格式化器](custom-formatters.cn.md) |
| 复用对象和缓冲区，读写流 | [复用与对象池](reuse.cn.md) · [读写 API](getting-started.cn.md) |
| 选择字符串编码和跨平台结构体布局 | [编译期选项](options.cn.md) · [数据格式](formats.cn.md) |
| 处理外部输入和压缩数据 | [输入限制与安全](security.cn.md) · [压缩](compression.cn.md) |
| 控制生成范围和部署方式 | [自动生成](generation-modes.cn.md) · [Unity、Burst 与 NativeAOT](unity.cn.md) |

## 跨语言

从 C# [导出契约](portable-runtime.cn.md)，按目标语言生成绑定。各运行时支持的模型和编码选项见相应指南。

[C++](modules/luminpack.cpp.cn.md) · [Java](modules/luminpack.java.cn.md) · [Go](modules/luminpack.go.cn.md) · [TypeScript](modules/luminpack.typescript.cn.md) · [Rust](modules/luminpack.rust.cn.md) · [Python](modules/luminpack.python.cn.md)

[六种语言的读写示例](portable-runtime.cn.md#使用生成的二进制-api) · [对接其他 JSON 库](json-compatibility.cn.md)

<a id="-平台扩展包"></a>

## 平台扩展

以下扩展按需从源码引用。

| 场景 | 项目 |
| --- | --- |
| 游戏与引擎 | [Unity](modules/LuminPack.Unity.cn.md) · [Burst](modules/LuminPack.Burst.cn.md) · [MonoGame](modules/LuminPack.MonoGame.cn.md) |
| 界面与图形 | [Avalonia](modules/LuminPack.Avalonia.cn.md) · [MAUI](modules/LuminPack.Maui.cn.md) · [WPF](modules/LuminPack.Wpf.cn.md) · [SkiaSharp](modules/LuminPack.SkiaSharp.cn.md) · [System.Drawing](modules/LuminPack.Drawing.cn.md) |
| Web 与 JSON | [ASP.NET Core](modules/LuminPack.AspNetCore.cn.md) · [JSON 适配器](json-compatibility.cn.md) |

<a id="-基准测试"></a>

## 基准测试

[GitHub Actions 实测](https://github.com/TheLight-233/LuminPack/actions/runs/43699899116) · 提交 `ff599dc` · AMD EPYC 9V45 · Linux x64

下图比较同一份游戏存档的读写耗时，包含嵌套对象、列表、字典和字符串。**条形越短，耗时越低**。图中倍数以 LuminPack 耗时为基准。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/SerializeBenchmark-dark.svg">
  <img alt="游戏存档基准" src="assets/benchmarks/SerializeBenchmark-light.svg" width="100%">
</picture>

<details>
<summary><b>测试环境与复现方法</b></summary>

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
<summary><b>简单类、多态与 JSON</b></summary>

#### 简单类

包含整数、100 个 Transform、字典和多态成员的类——经典的微基准形态。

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

同一份游戏存档的 JSON 文本，与.NET JSON 库对比（System.Text.Json 使用源生成上下文）。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/JsonBenchmark-dark.svg">
  <img alt="JSON 基准" src="assets/benchmarks/JsonBenchmark-light.svg" width="100%">
</picture>

</details>

<details>
<summary><b>三台主机的耗时比</b></summary>

下表按同一次运行中各套件的操作取平均，使用 **LuminPack 耗时 ÷ 对照库耗时**。数值小于 1 表示 LuminPack 耗时更短。

| 主机 | Nino | MemoryPack | MessagePack | System.Text.Json | Newtonsoft.Json | RE:Dox |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Linux x64 · AMD EPYC 9V45 | 0.78 | 0.42 | 0.11 | 0.55 | 0.21 | 0.36 |
| Linux Arm64 · Neoverse-N2 | 0.79 | 0.37 | 0.10 | 0.57 | 0.22 | 0.35 |
| macOS x64 · Intel Core i7-8700B | 1.08 | 0.49 | 0.12 | 0.58 | 0.24 | 0.35 |

在 Intel macOS 主机的多态测试中，LuminPack 的写入耗时是 Nino 的 1.53 倍，读取是 1.37 倍。这台主机的进程间波动也最大。

</details>

<details>
<summary><b>序列化矩阵 · 5,318 组有效对比</b></summary>

矩阵对比 LuminPack、MemoryPack、Nino 和 System.Text.Json。154 个测试样本 覆盖标量、框架类型、集合和模型图，另有 51 类集合 × 值、字符串、对象元素，分三种规模（8、256、4,096）以及值不断变化的场景。每个格子是全部有效配对中 LuminPack ÷ 对照库的均值，下方直方图展示全部 5,318 个配对。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/benchmarks/matrix-dark.svg">
  <img alt="序列化矩阵" src="assets/benchmarks/matrix-light.svg" width="100%">
</picture>

矩阵在同一次 CI 运行中、另一台 `ubuntu-latest` 机器上执行（AMD EPYC 9V74，.NET 10.0.15，Server GC，关闭分层编译），3 个进程 × 9 轮，每轮打乱各库的执行顺序。对照库自身往返校验失败的 样本不参与配对（各场景合计 MemoryPack 28 项、Nino 92 项、System.Text.Json 225 项）。System.Text.Json 没有根对象复用操作。

</details>

<details>
<summary><b>六种语言的运行时基准</b></summary>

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

## 参与项目

- [贡献指南](CONTRIBUTING.cn.md) · [架构](architecture.cn.md) · [设计约束](mechanism-contract.cn.md)
- [LuminPack 编程助手技能](../skills/luminpack/SKILL.md) · [仓库协作规则](../AGENTS.md)

## 许可与致谢

LuminPack 采用 [MIT 许可证](../LICENSE)。早期设计借鉴了 [MemoryPack](https://github.com/Cysharp/MemoryPack)。JSON 浮点数格式化移植自 [xjb](xjb-NOTICE.md)，遵循 [Apache 2.0 许可证](xjb-LICENSE.txt)。

[xxHash 许可证](xxhash-LICENSE.txt) · [Poly1305 声明](poly1305-donna-NOTICE.txt) · [Mono.Cecil 许可证](mono-cecil-LICENSE.txt)
