<div align="center">

# ✨ LuminPack

**High-performance serialization for .NET and Unity**

*Native binary · Protobuf compatibility · Strongly typed JSON · Zero-copy DOM reads*

[![NuGet](https://img.shields.io/nuget/v/LuminPack.svg?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/LuminPack)
[![Downloads](https://img.shields.io/nuget/dt/LuminPack.svg?style=flat-square&logo=nuget&label=Downloads)](https://www.nuget.org/packages/LuminPack)
[![License](https://img.shields.io/github/license/TheLight-233/LuminPack?style=flat-square&label=License)](LICENSE)
[![Stars](https://img.shields.io/github/stars/TheLight-233/LuminPack?style=flat-square&logo=github&label=Stars)](https://github.com/TheLight-233/LuminPack/stargazers)

![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![.NET Standard](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Unity](https://img.shields.io/badge/Unity-Mono%20%7C%20IL2CPP-000000?style=flat-square&logo=unity&logoColor=white)
![NativeAOT](https://img.shields.io/badge/NativeAOT-ready-2EA043?style=flat-square)

**English** · [简体中文](docs/README.cn.md)

[Install](#installation) · [Example](#quick-start) · [Compression](#compression) · [Benchmarks](#benchmarks) · [Runtimes](#languages) · [Guides](#guides)

</div>

<a id="-net-features"></a>

<table align="center" width="100%">
<tr>
<td width="50%" align="center" valign="middle">

### ⚡ High-speed native binary

Copy unmanaged data in bulk when layouts match.<br>Reuse buffers for **zero-allocation writes** and [reuse objects and collections](docs/reuse.md) on reads.<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🔌 Faster Protobuf, same wire format

Generate [Protobuf readers and writers](docs/protobuf.md) directly from C# models. Keep your existing protocol and upgrade clients and servers independently.<br><br>

</td>
</tr>
<tr>
<td width="50%" align="center" valign="middle">

### 🚀 Fast, strongly typed JSON

Generated C# code reads and writes UTF-8 directly. It matches [property names](docs/json-name-lookup.md) without allocating temporary strings.<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🌳 Zero-copy JSON DOM reads

The [JSON DOM](docs/json-dom.md) can index your original UTF-8 buffer in place. Query and edit individual fields or deserialize just the subtree you need.<br><br>

</td>
</tr>
<tr>
<td width="50%" align="center" valign="middle">

### 🎮 Unity with Burst acceleration

Target Unity Mono, IL2CPP and NativeAOT. Enable [Burst](src/unity/LuminPack.Burst/README.md) in Unity to accelerate bulk memory copies and UTF-8 conversion.<br><br>

</td>
<td width="50%" align="center" valign="middle">

### 🌐 One C# model across languages

[Generate bindings](#languages) for C++, Java, Go, TypeScript, Rust and Python. Every client and server shares the same binary and JSON formats.<br><br>

</td>
</tr>
</table>

<a id="installation"></a>

## 📦 Installation

```shell
dotnet add package LuminPack --version 2.0.0-rc.5
```

[**NuGet · 2.0.0-rc.5**](https://www.nuget.org/packages/LuminPack/2.0.0-rc.5) bundles the runtime, Next generator, IDE fixes and IL rewriter. Enable **Include prerelease** in your IDE.

> **.NET** &nbsp; [Project references](docs/getting-started.md#installation) · .NET Standard 2.1 and .NET 8–11<br>
> **Included in the package** &nbsp; [Protobuf](docs/protobuf.md) · [JSON DOM](docs/json-dom.md)<br>
> **Unity** &nbsp; [Setup and IL2CPP](docs/unity.md) · [Unity types](src/unity/LuminPack.Unity/README.md) · [Burst](src/unity/LuminPack.Burst/README.md)

<a id="quick-start"></a>

## 🚀 Quick start

Paste this into `Program.cs` in a console project to save player progress in binary and inspect it as JSON.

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

**Output** &nbsp; `{"Level":3,"Score":1250}`

Add `[LuminPackable]` to a `partial` type and the generator builds the reader and writer in your project. Here, `Serialize` returns a byte array and `SerializeJson` returns a string. You can also [write to an existing buffer or stream](docs/getting-started.md#entry-points).

### 🧭 A quick tour

Expand any example and replace the contents of `Program.cs` to run it on its own.

<details>
<summary><b>♻️ Update an inventory while keeping the list used by the UI</b></summary>

The UI holds a reference to `items`. Reading into the inventory with `ref` updates that same list, so the UI sees the new contents.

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

The program prints `True`, then `7, 42`.

[Reuse rules for objects and collections →](docs/reuse.md)

</details>

<details>
<summary><b>📝 Rename a field without losing the player’s name</b></summary>

The first save stores `Name`. The new save calls it `DisplayName` and adds `Coins`. Both versions opt into version tolerance.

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

The program prints `Lumi / 0`. The old name still maps to `DisplayName`, and the missing `Coins` field takes its default value.

[Version tolerance rules →](docs/versioning.md)

</details>

<details>
<summary><b>🎭 Send coins or a badge through one reward type</b></summary>

The `Reward` base class covers both `Coins` and `Badge`. The generator discovers the derived types marked with `[LuminPackable]` in this assembly.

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

The program prints `True`. Reading through the base class restores the concrete `Coins` reward and its amount.

[Polymorphism and Unions →](docs/polymorphism.md)

</details>

<details>
<summary><b>🔗 Restore a two-way passage between rooms</b></summary>

One exit leads from the starting room to the hall. The other leads back. Enable reference tracking on `Room` to preserve the cycle.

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

The program prints `True`. Following both exits returns to the same room instance.

[Shared references and cycles →](docs/versioning.md#reference-tracking)

</details>

<a id="compression"></a>

## 🗜️ Compression

Use `LuminCompressor` on the serialized `bytes` from the [quick start](#quick-start), or mark an unmanaged array member with `[LuminPackCompress]` to compress just that array. The default writer uses **LUM3 Turbo**. The reader detects LUM3 and LUM2 automatically.

```csharp
using LuminPack.Utility;

byte[] frame = LuminCompressor.Compress(bytes);
byte[] unpacked = LuminCompressor.Decompress(frame);
```

Pass a second argument to choose a writer, for example `LuminCompressor.Compress(bytes, LuminCompression.Compact)`. All four LUM3 profiles share one decoder.

**Local measurements (non-CI)** · Apple M5 Pro · ARM64 · .NET 11.0.1 Release · 12 Silesia files · `9e7ab721`

| Writer | When to use it | Compress MB/s ↑ | Decompress MB/s ↑ | Size vs. input ↓ |
| --- | --- | ---: | ---: | ---: |
| LUM3 `Turbo` | Default for general use | 965 | 5,609 | 41.34% |
| LUM3 `Fast` | Prioritize speed and skip block entropy coding | **1,008** | **5,800** | 45.84% |
| LUM3 `Balanced` | Trade some speed for smaller frames | 814 | 4,332 | 38.30% |
| LUM3 `Compact` | Prioritize size for storage or transfer | 710 | 3,048 | **34.14%** |
| `Lum2` | Write for readers that only support LUM2 | 622 | 3,321 | 42.37% |

<details>
<summary>Measurement method and time relative to Turbo</summary>

Three single-threaded processes ran five measured rounds each after warmup, shuffling writer order each round. Each file was compressed separately and checked on decode. Throughput uses the original 211,938,580 bytes divided by total time per round (decimal MB/s). Size includes frame headers. The table shows medians. All five writers and their readers allocated 0 managed bytes after warmup with reusable span buffers.

Each ratio divides the profile's time by Turbo's time in the same round. Values below 1 are faster. Brackets show the 25th and 75th percentiles.

| Writer | Compression time / Turbo | Decompression time / Turbo |
| --- | ---: | ---: |
| `Fast` | 0.946 [0.936, 0.959] | 0.964 [0.950, 0.999] |
| `Balanced` | 1.169 [1.160, 1.174] | 1.306 [1.294, 1.323] |
| `Compact` | 1.344 [1.333, 1.365] | 1.845 [1.837, 1.883] |
| `Lum2` | 1.541 [1.522, 1.572] | 1.719 [1.681, 1.739] |

[Per-round data (CSV)](docs/assets/benchmarks/compression-local.csv)

</details>

[Buffer sizing, frame formats and validation →](docs/compression.md)

<a id="benchmarks"></a>

## 📊 Benchmarks

**🎮 Game save** &nbsp;·&nbsp; The same save contains nested objects, lists, dictionaries and strings. Shorter bars mean less time.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/SerializeBenchmark-dark.svg">
  <img alt="Game save benchmark" src="docs/assets/benchmarks/SerializeBenchmark-light.svg" width="100%">
</picture>

Each panel has its own scale. Multipliers show **library time ÷ first-row time**. The Protobuf panels compare LuminPack Protobuf with protobuf-net using identical wire bytes and reusable output buffers. [CI run #118](https://github.com/TheLight-233/LuminPack/actions/runs/50967669925) · `598f3943` · Linux x64 · AMD EPYC 9V45

<details>
<summary><b>🔬 Environment and reproduction</b></summary>

| Test machine | |
| --- | --- |
| Runner | GitHub Actions `ubuntu-latest`, `Benchmark (linux-x64, main)` job of the [CI workflow](.github/workflows/ci.yml) |
| CPU | AMD EPYC 9V45 · 2 cores / 4 threads |
| OS | Ubuntu 26.04.1 LTS |
| Benchmark runtime | .NET 11.0.0-ci with Satori GC (Server GC) · X64 RyuJIT x86-64-v4 (AVX-512) |
| BenchmarkDotNet host | .NET 10.0.16 |
| Tooling | BenchmarkDotNet 0.15.8 · .NET SDK 11.0.101 |
| Settings | `TieredPGO-Satori` · 3 processes, 8–30 warmups and 15 measurements per process, 250 ms target per iteration, outliers kept |
| Libraries | Nino 4.0.0-rc.10 · MemoryPack 1.22.0 · MessagePack 4.1.1 · protobuf-net 3.4.68 · System.Text.Json (in-box) · Newtonsoft.Json 13.0.4 · RE:Dox (CAPCOM.REDox 1.0.14) |

[Run locally](CONTRIBUTING.md#benchmarks) · [Chart data](docs/assets/benchmarks/summary.json)

</details>

<details>
<summary><b>📊 Simple class, polymorphism and JSON</b></summary>

#### Simple class

A small class with integers, 100 transforms, a dictionary and polymorphic members.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/SimpleBenchmark-dark.svg">
  <img alt="Simple class benchmark" src="docs/assets/benchmarks/SimpleBenchmark-light.svg" width="100%">
</picture>

#### Polymorphism

A list of 1,000 polymorphic objects cycling through 20 concrete types.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/PolymorphismBenchmark-dark.svg">
  <img alt="Polymorphism benchmark" src="docs/assets/benchmarks/PolymorphismBenchmark-light.svg" width="100%">
</picture>

#### JSON

The same game save as JSON text, against .NET JSON libraries (System.Text.Json with a source-generated context).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/JsonBenchmark-dark.svg">
  <img alt="JSON benchmark" src="docs/assets/benchmarks/JsonBenchmark-light.svg" width="100%">
</picture>

</details>

<details>
<summary><b>🖥️ Ratios across three hosts</b></summary>

Each cell is the arithmetic mean of **LuminPack time ÷ reference time** on one host with `TieredPGO-Satori`. Lower is better. The protobuf-net column uses LuminPack Protobuf. The other binary columns use native LuminPack. Binary comparisons cover reads and writes for three models (six operations). JSON comparisons cover one game save (two operations).

| Host | Nino | MemoryPack | MessagePack | protobuf-net | System.Text.Json | Newtonsoft.Json | RE:Dox |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Linux x64 · AMD EPYC 9V45 | 0.76 | 0.38 | 0.19 | 0.20 | 0.43 | 0.17 | 0.28 |
| Linux Arm64 · Neoverse-N2 | 0.69 | 0.33 | 0.18 | 0.16 | 0.45 | 0.17 | 0.29 |
| macOS x64 · Intel Core i7-8700B | 0.76 | 0.41 | 0.17 | 0.16 | 0.37 | 0.15 | 0.28 |

Process means varied by more than 10% in 21 of 44 benchmarks on macOS, two on Linux x64 and none on Linux Arm64. Treat small differences on macOS with caution.

</details>

<details>
<summary><b>🧮 Serialization matrix · 5,318 valid pairs</b></summary>

The matrix compares LuminPack with MemoryPack, Nino and System.Text.Json across 154 fixtures covering scalars, framework types, collections and model graphs, plus 51 collection families × value, string and object elements at three sizes (8, 256 and 4,096) and with changing values. Each cell is the mean of LuminPack ÷ reference over every valid pair. The histograms show all 5,318 pairs.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/matrix-dark.svg">
  <img alt="Serialization matrix" src="docs/assets/benchmarks/matrix-light.svg" width="100%">
</picture>

The [matrix data](docs/assets/benchmarks/matrix-summary.json) comes from a separate `ubuntu-latest` runner in the same run (Intel Xeon Platinum 8573C, .NET 11.0.0-ci, Satori GC, tiered compilation off). Each of the three processes ran nine rounds, shuffling the library order each round. Pairs exclude failed round-trip checks (MemoryPack 28, Nino 92 and System.Text.Json 225 across the scenarios). System.Text.Json has no root reuse operation.

</details>

<details>
<summary><b>🌐 Benchmarks for six language runtimes</b></summary>

Each language uses the same `SimpleClass` and `CharacterSaveData` models for default Binary and UTF-8 JSON. Compare libraries within a language, model and operation. Bars show median time, thin lines show the sample range and ratios show **LuminPack time ÷ reference time**.

| Runtime | Binary comparisons | UTF-8 JSON comparisons |
| --- | --- | --- |
| C++ | struct_pack, Bitsery, cereal, MessagePack-C++ | RapidJSON, jsoncons, nlohmann/json, simdjson (read) |
| Java | Kryo, MessagePack, Jackson CBOR, Fastjson2 JSONB | Jackson, Gson, Fastjson2 |
| Go | CBOR, MessagePack, encoding/gob | encoding/json, goccy/go-json, jsoniter |
| TypeScript | @msgpack/msgpack, msgpackr, cbor-x | V8 JSON, @jsonjoy.com/json-pack, fast-json-stringify + V8 |
| Rust | bincode, Postcard, rmp-serde | serde_json |
| Python | msgspec (MessagePack), msgpack, pickle (protocol 5) | orjson, msgspec, json |

<!-- portable-benchmark-charts:start -->

Measured in [CI](https://github.com/TheLight-233/LuminPack/actions/runs/50967669925) (commit `598f39437999`). Lower time is better.

#### C++

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/cpp-dark.svg">
  <img alt="C++ serialization benchmarks" src="docs/assets/benchmarks/portable/cpp-light.svg" width="100%">
</picture>

#### Java

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/java-dark.svg">
  <img alt="Java serialization benchmarks" src="docs/assets/benchmarks/portable/java-light.svg" width="100%">
</picture>

#### Go

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/go-dark.svg">
  <img alt="Go serialization benchmarks" src="docs/assets/benchmarks/portable/go-light.svg" width="100%">
</picture>

#### TypeScript

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/typescript-dark.svg">
  <img alt="TypeScript serialization benchmarks" src="docs/assets/benchmarks/portable/typescript-light.svg" width="100%">
</picture>

#### Rust

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/rust-dark.svg">
  <img alt="Rust serialization benchmarks" src="docs/assets/benchmarks/portable/rust-light.svg" width="100%">
</picture>

#### Python

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/portable/python-dark.svg">
  <img alt="Python serialization benchmarks" src="docs/assets/benchmarks/portable/python-light.svg" width="100%">
</picture>

<!-- portable-benchmark-charts:end -->

[Chart data (CSV)](docs/assets/benchmarks/portable/summary.csv) · [Benchmark workflow](https://github.com/TheLight-233/LuminPack/actions/workflows/portable-benchmarks.yml) · [Method and reproduction](docs/ci.md#language-runtime-benchmarks)

</details>

<a id="languages"></a>

## 🌍 Languages

Define your model in C#, [export its contract](docs/portable-runtime.md) and generate bindings. Here is how each runtime writes the same `Example.Message` record in binary.

| Language | Serialize | Runtime guide |
| --- | --- | --- |
| **C++** | `luminpack::serialize(value)` | [C++20 library and generated codecs](src/ports/cpp/LuminPack.Cpp/README.md) |
| **Java** | `Message.serialize(value)` | [JDK runtime and generated bindings](src/ports/java/LuminPack.Java/README.md) |
| **Go** | `generated.SerializeMessage(value)` | [Go module and generated types](src/ports/go/LuminPack.Go/README.md) |
| **TypeScript** | `message.serialize(value)` | [ES modules and type definitions](src/ports/typescript/LuminPack.TypeScript/README.md) |
| **Rust** | `message::serialize(&value)?` | [Typed models and native documents](src/ports/rust/LuminPack.Rust/README.md) |
| **Python** | `message.serialize(value)` | [Dictionaries, lists and native documents](src/ports/python/LuminPack.Python/README.md) |

[Compare reads and writes →](docs/portable-runtime.md#use-the-generated-binary-api) &nbsp; · &nbsp; [JSON interoperability →](docs/json-compatibility.md)

<a id="-documentation"></a>
<a id="guides"></a>

## 📚 Guides

| | Guide | What you can do |
| :---: | --- | --- |
| 🚀 | [**Reading and writing**](docs/getting-started.md) | Choose byte arrays, buffers or streams and use asynchronous I/O. |
| 🔌 | [**Protobuf**](docs/protobuf.md) | Map field numbers, scalar encodings, presence and `oneof` cases to C# models. |
| 🌳 | [**JSON DOM**](docs/json-dom.md) | Query and edit JSON, keep dynamic fields or read a subtree as a typed model. |
| 🎯 | [**Defining types**](docs/defining-types.md) | Choose fields and properties, select a constructor and add callbacks. |
| 📝 | [**Version tolerance**](docs/versioning.md) | Read older saves after adding, removing or renaming fields. |
| 🎭 | [**Polymorphism**](docs/polymorphism.md) | Serialize derived types, generic cases and implementations in other assemblies. |
| 🔗 | [**Reference tracking**](docs/versioning.md#reference-tracking) | Preserve shared objects and cycles in binary and JSON. |
| ♻️ | [**Reuse and pooling**](docs/reuse.md) | Check collection reuse rules and configure object and buffer pools. |
| 🔧 | [**Compile-time options**](docs/options.md) | Select string encodings, JSON limits and portable struct layouts. |
| ✍️ | [**Custom formatters**](docs/custom-formatters.md) | Write and register a formatter for an external type. |
| 📐 | [**Wire formats**](docs/formats.md) | Inspect binary records and JSON representations when debugging data. |
| 🗜️ | [**Compression**](docs/compression.md) | Compress a complete record or a large array inside a model. |
| 🛡️ | [**Input safety**](docs/security.md) | Set size and depth limits for external data and review encryption options. |
| 💡 | [**IDE fixes**](docs/code-fixes.md) | Find a diagnostic by ID and preview the suggested edit in your IDE. |
| ⚙️ | [**Code generation**](docs/generation-modes.md) | See which calls get specialized code and when to register a formatter. |
| 🎮 | [**Unity and AOT**](docs/unity.md) | Set up Unity projects, IL2CPP, Burst and NativeAOT builds. |
| 🌍 | [**Shared contracts**](docs/portable-runtime.md) | Export a C# model, generate bindings and test interoperability. |

<a id="-platform-packages"></a>
<a id="platform-adapters"></a>

## 🧩 Platform adapters

Reference the adapters you need from source. Each project guide covers setup, supported types and examples.

| | Adapter | Supported types and features |
| :---: | --- | --- |
| 🎮 | [**Unity**](src/unity/LuminPack.Unity/README.md) | Vectors, quaternions, matrices, colors, animation curves and gradients. |
| 🔥 | [**Burst**](src/unity/LuminPack.Burst/README.md) | Burst-compiled SIMD kernels for bulk operations in Unity. |
| 🕹️ | [**MonoGame**](src/adapters/LuminPack.MonoGame/README.md) | Vectors, matrices and bounding volumes for collision detection. |
| 🌐 | [**ASP.NET Core**](src/adapters/LuminPack.AspNetCore/README.md) | Binary request and response bodies for MVC and Minimal APIs. |
| 🔄 | [**JSON adapters**](docs/json-compatibility.md) | Adapters for System.Text.Json, Newtonsoft.Json, LitJSON and ServiceStack.Text. |
| 🖼️ | [**Avalonia**](src/adapters/LuminPack.Avalonia/README.md) | Geometry, colors and transformation matrices for UI layouts. |
| 📱 | [**MAUI**](src/adapters/LuminPack.Maui/README.md) | MAUI Graphics geometry and colors for cross-platform drawing. |
| 🪟 | [**WPF**](src/adapters/LuminPack.Wpf/README.md) | 2D geometry, 3D coordinates and colors. |
| 🖌️ | [**SkiaSharp**](src/adapters/LuminPack.SkiaSharp/README.md) | Geometry, colors and matrices for Skia drawing operations. |
| 🎨 | [**System.Drawing**](src/adapters/LuminPack.Drawing/README.md) | Preserve named and system colors when serializing `Color`. |

## 🤝 Contributing

Issues and pull requests are welcome. The [contributor guide](CONTRIBUTING.md) covers builds, tests and local benchmark runs. Before changing the generator or runtime, read the [architecture overview](docs/architecture.md) and [design constraints](docs/mechanism-contract.md).

### 🤖 Coding assistants

Copy the folder containing the [LuminPack skill](skills/luminpack/SKILL.md) into your assistant’s skills directory for examples of model declarations, Unions, version tolerance and custom formatters. When contributing to this repository, have your assistant read [AGENTS.md](AGENTS.md) first.

## 📄 License and credits

LuminPack uses the [MIT License](LICENSE). [MemoryPack](https://github.com/Cysharp/MemoryPack) inspired the early design.

The JSON reader draws on [yyjson](https://github.com/ibireme/yyjson) for string scanning, escape decoding and number parsing. JSON floating-point formatting comes from [xjb](docs/xjb-NOTICE.md) under the [Apache 2.0 license](docs/xjb-LICENSE.txt).

[xxHash license](docs/xxhash-LICENSE.txt) · [Poly1305 notice](docs/poly1305-donna-NOTICE.txt) · [Mono.Cecil license](docs/mono-cecil-LICENSE.txt)

---

<div align="center">

[↑ Back to top](#-luminpack) &nbsp; · &nbsp; **English** &nbsp; · &nbsp; [简体中文](docs/README.cn.md)

</div>
