# Contributing to LuminPack

[中文](docs/CONTRIBUTING.cn.md)

Thanks for helping! Issues and pull requests are welcome. LuminPack 2.0 is being refactored on the `refactor` branch; base your work on it.

Before changing runtime or generator code, read the [mechanism contract](docs/mechanism-contract.md) (the rules every change must keep) and the [architecture](docs/architecture.md). Coding agents follow [AGENTS.md](AGENTS.md), which states the same rules.

## Building

The solution includes `net11.0` targets. Use .NET SDK 11.0.100 or a later .NET 11.0 feature band, as specified by `global.json`.

```text
dotnet build LuminPack.sln -c Release
```

With a .NET 11 SDK on x64 or Arm64 Windows, Linux or macOS, repository MSBuild builds run the SDK C# compiler in an isolated Satori GC runtime by default. Restore downloads the pinned experimental runtime pack. The build host, IDE design-time compilation and application runtime use their regular runtimes. To use the SDK compiler's regular runtime for a build, pass `-p:LuminPackUseSatori=false`.

## Checks

Run what covers your change rather than every suite. The full runtime suite is large and slow to compile; prefer one framework and a focused `--filter`.

```text
# Source standards: XML docs, English prose, exception routing, raw copy routing
dotnet run --project tools/LuminPack.RepositoryChecks/LuminPack.RepositoryChecks.csproj -c Release -- .

# Generated-code contracts (SDK Roslyn); add --verify-<area> to run one area
dotnet run --project tests/LuminPack.Tests.Codegen/LuminPack.Tests.Codegen.csproj -c Release

# Protobuf binary contracts and the optional upstream conformance runner (protobuf v37.1)
dotnet run --project tests/LuminPack.Tests.Codegen -c Release -- --verify-protobuf
dotnet build tests/LuminPack.Tests.Protobuf -c Release
conformance_test_runner --enforce_recommended tests/LuminPack.Tests.Protobuf/bin/Release/net11.0/LuminPack.Tests.Protobuf
conformance_test_runner --enforce_recommended --performance tests/LuminPack.Tests.Protobuf/bin/Release/net11.0/LuminPack.Tests.Protobuf

# Generator pipeline on Roslyn 4.3, then incremental invalidation
dotnet run --project tests/LuminPack.Tests.Generator/LuminPack.Tests.Generator.csproj -c Release
dotnet run --project tests/LuminPack.Tests.Generator/LuminPack.Tests.Generator.csproj -c Release -- --verify-incremental
dotnet run --project tests/LuminPack.Tests.Generator/LuminPack.Tests.Generator.csproj -c Release -- --verify-source-references

# Static entry backends, including real Roslyn 4.3 and the portable runtime
dotnet run --project tests/LuminPack.Tests.Codegen/LuminPack.Tests.Codegen.csproj -c Release -- --verify-interceptors
dotnet build src/core/LuminPack.Core/LuminPack.Core.csproj -c Release -f netstandard2.1 -p:CopyLocalLockFileAssemblies=true
dotnet run --project tests/LuminPack.Tests.Generator/LuminPack.Tests.Generator.csproj -c Release -- --verify-il-rewriting

# IDE code fixes: real diagnostics, cross-document edits and Fix All
dotnet run --project tests/LuminPack.Tests.CodeFixes/LuminPack.Tests.CodeFixes.csproj -c Release

# Runtime tests, one framework, focused
dotnet test tests/LuminPack.Tests/LuminPack.Tests.csproj -c Release -f net10.0 --filter "FullyQualifiedName~ReaderFixedBoundsPolicyTest"

# Test areas with their own, smaller source sets
dotnet test tests/LuminPack.Tests/LuminPack.Tests.csproj -c Release -f net10.0 -p:LuminPackTestArea=Safety
dotnet test tests/LuminPack.Tests/LuminPack.Tests.csproj -c Release -f net10.0 -p:LuminPackTestArea=Simd
dotnet test tests/LuminPack.Tests/LuminPack.Tests.csproj -c Release -f net10.0 -p:LuminPackTestArea=Hooks

# Wire compatibility against the checked-in fixtures
dotnet run --project tests/LuminPack.Tests.Aot/LuminPack.Tests.Aot.csproj -c Release -- --wire verify tests/LuminPack.Tests.Aot/Fixtures

# Platform adapters (AspNetCore, Avalonia, Drawing, Maui, MonoGame, SkiaSharp, Wpf)
dotnet run --project tests/LuminPack.Tests.Platforms -c Release -p:LuminPackPlatform=Drawing

# Public JSON contracts with the .NET compatibility adapters
dotnet run --project tests/LuminPack.Tests.JsonAdapters -c Release

# Release candidate: packages, API comparison and installation (never publishes)
pwsh -File .github/scripts/release.ps1 -ApiBaseRef HEAD

# Deterministic malformed-input smoke tests
pwsh -File .github/scripts/fuzz.ps1
```

- Reader bounds changes: run `ReaderFixedBoundsPolicyTest` and `ReaderPreaccessBoundsTest` in Debug and Release, and `--verify-codegen-performance` in the codegen contracts.
- Compatibility refactors: write fixtures with the original build (`--wire write .tmp/wire-baseline`), then verify them with the new build. Keep temporary output under `.tmp`.
- Test areas and platform selections build into separate `obj/<area>` and `bin/<area>` folders.
- Runtime profile matrices use the test-only `LuminPackUnitTest.TestProfileSerializer` adapter. Keep it separate from the generated `LuminPack.LuminPackSerializer`; a handwritten partial declaration can hide missing generated members during IDE analysis. Ordinary serializer calls use the production API.
- Add new cases to the existing suites and matrices instead of creating a project or class per optimization.

What each workflow runs, and how to configure the Unity, AVX-512 and benchmark jobs, is described in [continuous integration](docs/ci.md).

## Benchmarks

Judge performance by LuminPack's time divided by the reference library's, from the same run on the same machine, with repeated samples, dispersion and allocations (section 5 of the [contract](docs/mechanism-contract.md)). Published numbers come from CI runs only.

The [BenchmarkDotNet suites](benchmarks/LuminPack.Benchmark) compare binary serialization with Nino, MemoryPack and MessagePack, and JSON with System.Text.Json, Newtonsoft.Json and RE:Dox. The [Nino benchmark](benchmarks/LuminPack.NinoBenchmark) compares Nino and native LuminPack with LuminPack `GeneratorType.Protobuf`, protobuf-net, MessagePack and MemoryPack on the Workloads and AppData fixtures.

With the Next generator, the simple object, game save and polymorphism suites also compare `GeneratorType.Protobuf` with protobuf-net. A build tool derives shared C# models from the fixtures with both sets of attributes and matching field numbers for polymorphic cases. Setup converts the data and checks that both writers emit identical bytes. Timed writers reuse buffers and both readers consume the same input.

```text
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --filter *SimpleBenchmark*
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --jit-mode both --filter *PolymorphismBenchmark*
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --filter '*Protobuf*'
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --verify-fixtures
```

The main suite defaults to `TieredPGO-Satori` locally. CI also runs `FullOpts-Satori` by default. Main, DOM and Nino launch each measured apphost against the private .NET 11 runtime prepared by `eng/SatoriCompiler` and fail if Satori GC is inactive. Build with the .NET 11 SDK and the default `LuminPackUseSatori=true`. Use `--verify-runtime` to inspect the current process runtime, server GC and Satori GC. Set `LUMINPACK_BENCHMARK_PROFILE=ci` locally to reproduce the CI target of 250 ms per iteration. Leave it unset or use `full` for each suite’s original sampling settings.

The [Protobuf workload comparison](benchmarks/LuminPack.ProtobufBenchmark) runs the 12 seeded Nino `WorkloadTest` fixtures through native LuminPack, `GeneratorType.Protobuf` and protoc-generated Google.Protobuf. The build derives a benchmark-only schema and ordinary C# messages in the intermediate directory. The schema uses concrete variants for polymorphic slots, IDs for shared cards and alliances, binary dates, GUID bytes and integer cents. The two Protobuf readers consume the same input. Schema conversion happens outside timing.

`Write` retains output storage, `Fresh` creates a new root and `Reuse` retains the root for snapshots and idle saves. Profile and idle reads use the previous version. Each round rotates the order and reports elapsed nanoseconds and allocated bytes per call. Pass a previous build directory after the round count to include the earlier wire implementation in the same process.

```bash
dotnet run --project benchmarks/LuminPack.ProtobufBenchmark -c Release -- --verify
dotnet run --project benchmarks/LuminPack.ProtobufBenchmark -c Release --no-build -- 24 > workloads.csv
```

The independent [serialization matrix](benchmarks/LuminPack.MatrixBenchmark) exercises framework types, model graphs and 51 collection families. Binary compares with MemoryPack and Nino, including Nino's official immutable collection formatters; JSON compares with System.Text.Json using source-generated metadata. Write returns a new byte array or string, Fresh reads into an empty target and Reuse reads into an existing target; System.Text.Json has no root Reuse operation. The report lists unsupported operations and operations that fail round-trip validation, and each reference has its own ratios from valid pairs in the same process. To validate a scenario locally, pass the format, scenario, round count and JSONL output path; zero rounds only validates.

```bash
dotnet run --project benchmarks/LuminPack.MatrixBenchmark -c Release -p:LuminPackUseSatori=false -- binary small 0 matrix.jsonl
```

### README charts

The README charts are rendered from a manual `ci.yml` run with `run_benchmarks` enabled. Download its artifacts under `.tmp`, then:

```text
python .github/scripts/analyze_benchmarks.py .tmp/benchmark-artifacts
python benchmarks/make-charts.py .tmp/benchmark-artifacts/benchmark-artifacts-linux-x64 docs/assets/benchmarks --job TieredPGO-Satori
python benchmarks/LuminPack.MatrixBenchmark/chart.py .tmp/benchmark-artifacts/benchmark-matrix docs/assets/benchmarks
```

`make-charts.py` draws one host and one JIT job; it requires `--job` when a report contains several and never merges their rows. `chart.py` needs a timed matrix artifact (validation-only runs have no samples). Update the machine table in both README editions with the run.

### JSON DOM comparison

`JsonDomBenchmark` compares LuminPack with `System.Text.Json` on shared inputs. It covers UTF-8 and string parsing, first and repeated lookup, general and typed numeric traversal, escaped text comparison, reusable output buffers, tree edits and indexed replacements. The `Messages` category measures time per message across 64 inputs with varying values, widths and escaping. It compares independent documents with a reusable parser. Setup verifies results including exact Double bits and output bytes.

```bash
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --filter '*JsonDomBenchmark*'
```

The [DOM probe](tools/LuminPack.JsonDomProbe) compares LuminPack with `System.Text.Json` in the same process. Run from the repository root with the .NET 11 SDK.

```shell
dotnet run --project tools/LuminPack.JsonDomProbe -c Release -- --samples 15 --ms 100
```

Use `--cases small,rows,ints,decimals,wide,escaped` to select inputs. Both readers borrow the same UTF-8 memory or receive the same string. The probe sets a depth limit of 1024, verifies results, discards three warm-up pairs, then alternates execution order. It reports median time, managed bytes per operation and the median and quartiles of paired LuminPack / System.Text.Json time ratios. The wide-object fixture measures the first lookup including parsing separately from repeated lookups. Editing includes parsing and producing the new string. Writing uses reusable UTF-8 destinations and checks byte equality. Keep local results out of published charts.

### Native yyjson comparison

The [JSON probe](tools/LuminPack.JsonPerformanceProbe) runs [yyjson 0.13.0](https://github.com/ibireme/yyjson/tree/0.13.0) in a standalone C process. Fetch its source from the repository root, then build for your platform.

```text
git clone --depth 1 --branch 0.13.0 https://github.com/ibireme/yyjson.git .tmp/yyjson
```

On an AVX2 machine, use the x64 Native Tools Command Prompt.

```text
cl /O2 /GL /MD /arch:AVX2 /std:c11 /D_CRT_SECURE_NO_WARNINGS /I.tmp\yyjson\src .tmp\yyjson\src\yyjson.c tools\LuminPack.JsonPerformanceProbe\yybench.c /Fo.tmp\ /Fe:.tmp\yybench.exe /link /LTCG
dotnet run --project tools/LuminPack.JsonPerformanceProbe -c Release -- .tmp/yybench.exe --samples 15
```

On Linux, use the native C compiler.

```sh
cc -O3 -march=native -flto -std=c11 -I.tmp/yyjson/src .tmp/yyjson/src/yyjson.c tools/LuminPack.JsonPerformanceProbe/yybench.c -o .tmp/yybench -lm
dotnet run --project tools/LuminPack.JsonPerformanceProbe -c Release -- .tmp/yybench --samples 15
```

Append `--data <directory>` to include the original `canada.json`, `citm_catalog.json` and `poet.json` from the [upstream dataset](https://github.com/ibireme/yyjson_benchmark/tree/aeefe6a44f37fccf1f9d730766abab9ffea43c6b/data/json). Use `--cases int,points,rows` to select cases, `--cpu <index>` to pin both processes to one logical processor or `--samples 0` for validation only. The default warmup lasts at least one second per operation to give the tiered JIT time to optimize. Use `--warmup-ms` to adjust it. For full optimization from the first compilation, set `DOTNET_TieredCompilation=0` before launching the process. Record the compiler flags and .NET tiering settings when comparing runs.

Each process times its own batches after checking full consumption and JSON round trips. LuminPack reads strict UTF-8 into fresh typed values. yyjson builds and frees a DOM with default flags using either a preallocated pool or the default heap. Both writers reuse their output buffers and start with built models. File access and process communication stay outside the timers. The probe alternates execution order and reports the median and quartiles of paired time ratios. Below 1 favors LuminPack. Managed bytes count allocations on the current thread. C heap bytes count requests on a separate read, including each full reallocation. Neither measures peak memory. Pool capacity is listed separately and reusable buffers are excluded from per-operation allocations.

Use `--cases save` for the repository's `CharacterSaveData.Create()` model. The generated methods in the benchmark assembly use strict UTF-8 so both processes consume the same bytes. The separate BenchmarkDotNet `JsonBenchmark` uses UTF-16. The probe reports two different workloads for the save.

| C workload | Read | Write |
| --- | --- | --- |
| DOM (`read-pool`, `read-heap`, `write`) | Parse and free the yyjson DOM. `$type` and `$value` are ordinary properties. | Write a prebuilt immutable DOM to a reusable buffer. |
| Typed (`read-typed`, `write-typed`) | Parse with the pool, decode into owned C structs, build both dictionary indexes and free the DOM. | Rebuild a mutable yyjson DOM from the C structs, write into the reusable buffer and free the DOM. |

The [C application mapper](tools/LuminPack.JsonPerformanceProbe/character_save.h) implements the fixed save schema with tagged unions for all item, skill and event variants. It owns UTF-8 strings and contiguous collections in a reusable arena. Its arena usage is separate from the yyjson pool. LuminPack creates a fresh managed graph with UTF-16 strings and derived objects. For each operation the same managed samples are paired with each C workload. The probe checks every JSON value and requires the typed C output to reproduce the original bytes through a LuminPack read and write.

## Source conventions

- Use `LuminPackReader.Read<T>(ref source)` and `LuminPackWriter.Write(ref destination, value)` for scalar binary I/O. Do not call the read or write methods of `BinaryPrimitives`. Validate the entire window or reserve the destination first. Preserve explicit byte order with `LuminPackEndian` or byte reversal.
- Use `Unsafe.SizeOf<IntPtr>()` for native width. Prefer a managed `ref` plus `Unsafe.Add` over direct array and span indexing in validated loops. Keep checked indexing when it supplies a required bounds check. Never let a reference outlive its storage.
- Maintained C# and generated C# must compile without pointer syntax, `fixed` or `unsafe` contexts. Only native ABI boundaries (including Burst projections and their interop tests) and intrinsics that require pointers may use them. Isolate those operations and keep the rest of the code on managed references.

- Follow `.editorconfig`: four spaces, UTF-8.
- English for code, comments, XML documentation, diagnostics, tests and maintenance documents. README files and `*.cn.md` editions are the exception. Write multilingual test strings with Unicode escapes.
- Every maintained source method, constructor, operator and conversion has XML documentation with a summary, parameters, type parameters and return value. Put comments before attributes. Generated code documents directly callable `LuminPackSerializer` APIs and the facade type; internal roots, forwarders and support declarations omit XML and suppress CS1591.
- Keep emitters in separate files; split large generators into partial files by responsibility, keeping type and member names.
- Generator changes go only to `src/generators/LuminPack.Generator.Next`. The legacy generator (`src/generators/LuminPack.Generator`) is frozen and no longer maintained: do not modify it, mirror Next changes into it, or keep its parity tests current.
- Put one statement on each line under `src` and do not use identifiers with two consecutive underscores; `tools/LuminPack.RepositoryChecks` enforces both. ChaCha20 and Poly1305 keep their rounds on one line each, and the public `MethodTable.__PInvoke` keeps its name.
- Throw through `LuminPackExceptionHelper` and keep exception types, argument names and cleanup. Use `Rethrow` to keep an original exception's identity.
- Changing names, member order, enum values, null markers, string modes, framing or storage views can break persisted data. Public members without call sites here can still be used by consumers or generated code.
- Keep third-party notices (`docs/xjb-LICENSE.txt`, `docs/xjb-NOTICE.md`) when editing the ported formatters.

### Unmanaged struct layout

- `Tagged` is the default. A contiguous multi-model collection block writes its verified native layout tag and raw bytes. A reader with the same layout copies the block. A reader with a different layout converts it with SIMD where supported and a scalar fallback. A writer with an unmodeled layout uses the canonical model. Individual values omit layout tags. Multi-model values use packed field order, and single-model Tagged values use native bytes.
- `Packed` provides portable bytes in storage declaration order without padding. It propagates through enclosing storage and framework pairs and tuples. Explicit `Native` establishes a storage boundary. A raw copy requires proof that native order and width match the packed encoding.
- `Native` keeps the full host storage, including padding, for endpoints with identical layouts.
- Honor a type's layout declaration when available. Values that cannot carry a type-level option use the consuming project's assembly option. Keep tag meanings stable and verify wire fixtures and reads in both layout directions. See the [mechanism contract](docs/mechanism-contract.md#representations).

## Documentation

- README is the project cover: introduction, installation, usage and links. No release notes, version histories, migration notices or experiment reports in README or `docs`.
- Every README, CONTRIBUTING and `docs` page has an English `name.md` and a Chinese `name.cn.md`. Update both. Chinese editions live under `docs`: root-page translations directly in `docs`, module README translations in `docs/modules/<module>.cn.md`, and feature translations beside their English guides. English documents keep their locations. `AGENTS.md` is English only.
- Update `skills/luminpack` when public usage changes.

### Contributor references

| Page | Covers |
| --- | --- |
| [Mechanism contract](docs/mechanism-contract.md) | Binding rules for runtime, generator and generated code |
| [Architecture](docs/architecture.md) | Projects, layers and how an operation is built |
| [Next generator](docs/generator-next.md) | The model-based generator, its output layout and package selection |
| [Next migration status](docs/next-generator-prototype.md) | Verified capabilities and remaining legacy work |
| [Next formatter contracts](docs/next-formatters.md) | Formatter models and element contracts |
| [Formatter porting](docs/generator-formatter-porting.md) | Registering and porting formatter families |
| [JSON name lookup](docs/json-name-lookup.md) | Generated property-name tables and XXH3 grouping |
| [Pooling](docs/pooling.md) | Reuse caches and retained memory |
| [Burst hooks](docs/burst-hooks.md) | The `netstandard2.1` native kernel table |
| [Fuzzing](docs/fuzzing.md) | The fuzz harness and campaigns |
| [Releasing](docs/releasing.md) | Release candidates, API governance and SourceLink |
| [Continuous integration](docs/ci.md) | Workflows, runners and benchmark jobs |

## Commit conventions

- Every commit title follows `type(scope): description`. Use lowercase types and component scopes, and a concise English imperative description without a trailing period.
- Types: `feat` (feature), `fix` (bug fix), `perf` (performance optimization), `refactor` (restructuring), `test` (tests), `docs` (documentation), `ci` (workflows), `build` (build tooling), and `chore` (maintenance). The performance prefix is `perf`, never `pref`.
- Choose the affected component as the scope, such as `core`, `generator`, `benchmarks`, `unity`, `burst`, or `repo`. Classify benchmark fixture changes by their purpose: `fix(benchmarks)` corrects a fixture, while `ci(benchmarks)` changes its CI execution or capture.
- Every commit has a substantive English body, separated from the title by a blank line. Explain why the change is needed, what changed, and the relevant validation and its results. State material limitations, failed checks and unverified items when applicable. Scale the detail to the change; title-only messages, repeated titles and generic boilerplate do not satisfy this requirement.
- Keep independent changes in separate commits. Mark breaking changes with `!` after the scope and explain them in a `BREAKING CHANGE:` footer.
- Examples: `perf(core): reduce fixed record cursor writes`, `fix(generator): reserve large union payloads`, and `ci(benchmarks): capture polymorphism JIT assembly on all hosts`.

## Pull requests

- Describe the problem, the change and the checks you ran, with their results. Performance claims need same-run ratios against the reference library.
- A change to wire bytes or to an established mechanism needs the maintainer's approval first; open an issue describing the proposal and its evidence.
