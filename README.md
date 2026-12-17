<div align="center">

# ✨ LuminPack

**Source-generated binary and JSON serialization for .NET, Unity and NativeAOT**

[![NuGet](https://img.shields.io/nuget/v/LuminPack.svg?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/LuminPack)
[![Downloads](https://img.shields.io/nuget/dt/LuminPack.svg?style=flat-square&logo=nuget&label=Downloads)](https://www.nuget.org/packages/LuminPack)
[![License](https://img.shields.io/github/license/TheLight-233/LuminPack?style=flat-square&label=License)](LICENSE)
[![Stars](https://img.shields.io/github/stars/TheLight-233/LuminPack?style=flat-square&logo=github&label=Stars)](https://github.com/TheLight-233/LuminPack/stargazers)

![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![.NET Standard](https://img.shields.io/badge/.NET%20Standard-2.1-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Unity](https://img.shields.io/badge/Unity-Mono%20%7C%20IL2CPP-000000?style=flat-square&logo=unity&logoColor=white)
![NativeAOT](https://img.shields.io/badge/NativeAOT-ready-2EA043?style=flat-square)

**English** · [简体中文](docs/README.cn.md)

[Install](#installation) · [Quick start](#quick-start) · [Compare snapshots](#compare-snapshots) · [Guides](#guides) · [Languages](#languages) · [Benchmarks](#benchmarks)

</div>

Define a C# model once. Save a game in binary, inspect the same data as JSON, or [export the contract](docs/portable-runtime.md) for a server written in another language. LuminPack generates the C# readers and writers at build time.

<a id="-installation"></a>

## Installation

```shell
dotnet add package LuminPack --version 2.0.0-rc.4
```

The [NuGet release candidate 2.0.0-rc.4](https://www.nuget.org/packages/LuminPack/2.0.0-rc.4) includes the runtime, Next source generator, IDE code fixes and IL rewriter. It targets **.NET Standard 2.1** and **.NET 8–11**. The NuGet badge shows the stable channel. To install the RC in an IDE, enable **Include prerelease**.

[Project file and source references](docs/getting-started.md#installation) · [Unity setup and IL2CPP](docs/unity.md) · [Platform adapters](#platform-adapters)

<a id="-quick-start"></a>

## Quick start

Paste this into `Program.cs` in a console project. The `[LuminPackable]` attribute tells the generator to build the serializer in your assembly.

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

The program prints `{"Level":3,"Score":1250}`. For an existing object, use `Deserialize(bytes, ref target)` to [reuse eligible instances and collections](docs/reuse.md).

## Compare snapshots

In the example above, `Level` takes one byte and `Score` takes four. With four-byte alignment, three padding bytes separate them. These two little-endian snapshots have the same fields, yet their raw bytes can produce different hashes.

```text
Level   Padding    Score
  03    00 00 00   E2 04 00 00
  03    A1 7C 05   E2 04 00 00
```

**Source build** · With [Core and Next from this checkout](docs/getting-started.md#from-source), add these lines after `Console.WriteLine`. This API is unavailable in the RC.4 package.

```csharp
byte[] next = LuminPackSerializer.Serialize(copy);
bool unchanged = LuminPackSerializer.BinaryEquals<PlayerState>(snapshot, next);
```

`unchanged` is `true` even if the three padding bytes differ. [`BinaryEquals<T>`](docs/options.md#binary-equality) compares the field bits of two complete records without changing either input. It supports fixed-width unmanaged values whose layout the generator can determine, plus one-dimensional arrays and `List<T>` of those values. For arrays, use the full serialized type, for example `BinaryEquals<PlayerState[]>`.

<a id="-net-features"></a>
<a id="-a-quick-tour"></a>
<a id="-documentation"></a>

## Guides

The binary writer can copy eligible unmanaged blocks directly. Readers can reuse existing objects and buffers. Enable `TrackReferences` on a model to preserve shared references and cycles.

| Task | Guides |
| --- | --- |
| Choose members, constructors and callbacks | [Define types](docs/defining-types.md) · [IDE fixes](docs/code-fixes.md) |
| Add, remove or rename fields in saved data | [Version tolerance and reference tracking](docs/versioning.md) |
| Serialize interfaces, base classes and derived types | [Polymorphism and Unions](docs/polymorphism.md) · [Custom formatters](docs/custom-formatters.md) |
| Reuse objects and buffers, or work with streams | [Reuse and pooling](docs/reuse.md) · [Read and write APIs](docs/getting-started.md) |
| Choose string encodings and portable struct layouts | [Compile-time options](docs/options.md) · [Wire formats](docs/formats.md) |
| Handle external inputs and compressed data | [Input limits and security](docs/security.md) · [Compression](docs/compression.md) |
| Control code generation and deployment | [Automatic generation](docs/generation-modes.md) · [Unity, Burst and NativeAOT](docs/unity.md) |

## Languages

[Export a C# contract](docs/portable-runtime.md) and generate bindings for the models and wire options supported by each runtime.

[C++](src/ports/cpp/LuminPack.Cpp/README.md) · [Java](src/ports/java/LuminPack.Java/README.md) · [Go](src/ports/go/LuminPack.Go/README.md) · [TypeScript](src/ports/typescript/LuminPack.TypeScript/README.md) · [Rust](src/ports/rust/LuminPack.Rust/README.md) · [Python](src/ports/python/LuminPack.Python/README.md)

[Read and write examples in six languages](docs/portable-runtime.md#use-the-generated-binary-api) · [JSON interoperability](docs/json-compatibility.md)

<a id="-platform-packages"></a>

## Platform adapters

Reference the optional adapter projects from source.

| Area | Projects |
| --- | --- |
| Game engines | [Unity](src/unity/LuminPack.Unity/README.md) · [Burst](src/unity/LuminPack.Burst/README.md) · [MonoGame](src/adapters/LuminPack.MonoGame/README.md) |
| UI and graphics | [Avalonia](src/adapters/LuminPack.Avalonia/README.md) · [MAUI](src/adapters/LuminPack.Maui/README.md) · [WPF](src/adapters/LuminPack.Wpf/README.md) · [SkiaSharp](src/adapters/LuminPack.SkiaSharp/README.md) · [System.Drawing](src/adapters/LuminPack.Drawing/README.md) |
| Web and JSON | [ASP.NET Core](src/adapters/LuminPack.AspNetCore/README.md) · [JSON adapters](docs/json-compatibility.md) |

<a id="-benchmarks"></a>

## Benchmarks

[GitHub Actions run](https://github.com/TheLight-233/LuminPack/actions/runs/43699899116) · commit `ff599dc` · AMD EPYC 9V45 · Linux x64

The chart compares reads and writes of the same game save with nested objects, lists, dictionaries and strings. **Shorter bars mean less time.** Chart multipliers use LuminPack as the baseline.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/SerializeBenchmark-dark.svg">
  <img alt="Game save benchmark" src="docs/assets/benchmarks/SerializeBenchmark-light.svg" width="100%">
</picture>

<details>
<summary><b>Environment and reproduction</b></summary>

| Test machine | |
| --- | --- |
| Runner | GitHub Actions `ubuntu-latest`, `Benchmark (linux-x64)` job of the [CI workflow](.github/workflows/ci.yml) |
| CPU | AMD EPYC 9V45 · 2 cores / 4 threads |
| OS | Ubuntu 26.04.1 LTS |
| Runtime | .NET 11.0.0 with Satori GC (Server GC) · X64 RyuJIT x86-64-v4 (AVX-512) |
| Tooling | BenchmarkDotNet 0.15.6 · .NET SDK 11.0.100 |
| Settings | `TieredPGO-Satori` job (tiered compilation and dynamic PGO) · 3 processes × 15 iterations, 8–30 warmups, outliers kept |
| Libraries | Nino 4.0.0-rc.7 · MemoryPack 1.21.4 · MessagePack 3.1.12 · System.Text.Json (in-box) · Newtonsoft.Json 13.0.4 · RE:Dox (CAPCOM.REDox 1.0.0) |

[Run locally](CONTRIBUTING.md#benchmarks) · [Chart data](docs/assets/benchmarks/summary.json)

</details>

<details>
<summary><b>Simple class, polymorphism and JSON</b></summary>

#### Simple class

A small class with integers, 100 transforms, a dictionary and polymorphic members — the classic micro-benchmark shape.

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
<summary><b>Ratios across three hosts</b></summary>

The table shows **LuminPack time ÷ reference time**, averaged over each suite’s operations in the same run. Below 1 means LuminPack took less time.

| Host | Nino | MemoryPack | MessagePack | System.Text.Json | Newtonsoft.Json | RE:Dox |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Linux x64 · AMD EPYC 9V45 | 0.78 | 0.42 | 0.11 | 0.55 | 0.21 | 0.36 |
| Linux Arm64 · Neoverse-N2 | 0.79 | 0.37 | 0.10 | 0.57 | 0.22 | 0.35 |
| macOS x64 · Intel Core i7-8700B | 1.08 | 0.49 | 0.12 | 0.58 | 0.24 | 0.35 |

For polymorphic data on the Intel macOS host, LuminPack took 1.53× Nino's write time and 1.37× its read time. That host also showed the widest spread between processes.

</details>

<details>
<summary><b>Serialization matrix · 5,318 valid pairs</b></summary>

The matrix compares LuminPack with MemoryPack, Nino and System.Text.Json across 154 fixtures covering scalars, framework types, collections and model graphs, plus 51 collection families × value, string and object elements at three sizes (8, 256 and 4,096) and with changing values. Each cell is the mean of LuminPack ÷ reference over every valid pair. The histograms show all 5,318 pairs.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/benchmarks/matrix-dark.svg">
  <img alt="Serialization matrix" src="docs/assets/benchmarks/matrix-light.svg" width="100%">
</picture>

The matrix ran in the same CI run on a separate `ubuntu-latest` runner (AMD EPYC 9V74, .NET 10.0.15, Server GC, tiered compilation off), 3 processes × 9 rounds with the library order shuffled every round. Pairs leave out fixtures where the reference fails its own round-trip validation (MemoryPack 28, Nino 92 and System.Text.Json 225 across the scenarios). System.Text.Json has no root reuse operation.

</details>

<details>
<summary><b>Benchmarks for six language runtimes</b></summary>

The language runners use the same `SimpleClass` and `CharacterSaveData` models. Each compares Binary in the default LuminPack mode and UTF-8 JSON within one language, with separate serialization and deserialization measurements.

| Runtime | Binary comparisons | UTF-8 JSON comparisons |
| --- | --- | --- |
| C++ | struct_pack, Bitsery, cereal, MessagePack-C++ | RapidJSON, jsoncons, nlohmann/json, simdjson (read) |
| Java | Kryo, MessagePack, Jackson CBOR, Fastjson2 JSONB | Jackson, Gson, Fastjson2 |
| Go | CBOR, MessagePack, encoding/gob | encoding/json, goccy/go-json, jsoniter |
| TypeScript | @msgpack/msgpack, msgpackr, cbor-x | V8 JSON, @jsonjoy.com/json-pack, fast-json-stringify + V8 |
| Rust | bincode, Postcard, rmp-serde | serde_json |
| Python | msgspec (MessagePack), msgpack, pickle (protocol 5) | orjson, msgspec, json |

<!-- portable-benchmark-charts:start -->
<!-- portable-benchmark-charts:end -->

[Benchmark workflow](https://github.com/TheLight-233/LuminPack/actions/workflows/portable-benchmarks.yml) · [Method and reproduction](docs/ci.md#language-runtime-benchmarks)

</details>

## Contributing

- [Contributor guide](CONTRIBUTING.md) · [Architecture](docs/architecture.md) · [Design constraints](docs/mechanism-contract.md)
- [LuminPack skill for coding assistants](skills/luminpack/SKILL.md) · [Repository instructions](AGENTS.md)

## License and credits

LuminPack uses the [MIT License](LICENSE). [MemoryPack](https://github.com/Cysharp/MemoryPack) inspired the early design. JSON floating-point formatting comes from [xjb](docs/xjb-NOTICE.md) under the [Apache 2.0 license](docs/xjb-LICENSE.txt).

[xxHash license](docs/xxhash-LICENSE.txt) · [Poly1305 notice](docs/poly1305-donna-NOTICE.txt) · [Mono.Cecil license](docs/mono-cecil-LICENSE.txt)
