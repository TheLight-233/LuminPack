# Continuous integration

[Chinese](ci.cn.md) · [Contributing](../CONTRIBUTING.md)

Pushes to `main` and `refactor`, and pull requests, trigger the hosted checks. The helper scripts in `.github/scripts` are part of the workflows. CI groups runs by event and separates manual runs by commit so that a new revision can start while the previous benchmarks finish.

| Workflow | Runs |
| --- | --- |
| `ci.yml` | Repository checks, the build, codegen and generator contracts, incremental verification, the runtime suite, the Hooks area, wire fixtures and an installation test from freshly packed NuGet packages. Manual runs can add the benchmarks. |
| `test-areas.yml` | The Safety area in Debug and Release, and the platform adapter contracts, on Windows, Linux and macOS. |
| `runtime-compatibility.yml` | Trimmed and NativeAOT programs, portable runtime interoperability, SIMD fallbacks, x86 and AVX-512 hardware tests. |
| `unity.yml`, `unity-extensions.yml` | Unity Editor tests, IL2CPP and WebGL players, Unity object and Burst contracts. |
| `benchmark-matrix.yml` | Round-trip validation of the serialization matrix; timing on manual runs. |
| `benchmark-matrix-paired.yml` | Manual same-runner comparison of two or three revisions for selected Matrix fixtures, in FullOpts and TieredPGO. |
| `portable-benchmarks.yml` | Manual Binary and UTF-8 JSON comparisons with C++, Java, Go, TypeScript, Rust, and Python libraries. |
| `fuzz.yml` | Bounded SharpFuzz/libFuzzer campaigns; see [fuzzing](fuzzing.md). |
| `release.yml` | Release candidate builds, API comparison and NuGet publishing from the configured version tag. See [releasing](releasing.md). |

## Tests and platforms

- After building the Release `netstandard2.1` runtime, `ci.yml` runs `dotnet run --project tests/LuminPack.Tests.Roslyn38 -c Release` against the Roslyn 3.8 compiler.
- `test-areas.yml` runs the public JSON adapter contracts and the AspNetCore, Avalonia, Maui, MonoGame and SkiaSharp adapter contracts on all three systems, plus Drawing and Wpf on Windows. The platform adapters consume a prebuilt Core binary.
- Registry worker tests launch their adjacent apphost to keep the test process architecture, including self-contained x86.
- `runtime-compatibility.yml` runs trimmed and NativeAOT programs on Windows, Linux and macOS (x64 and ARM64), the scalar/SSSE3/AVX2 fallbacks and x86. Vendor and ARM32 runs are manual and need their labeled self-hosted runners.
- Linux x64 and ARM64 jobs also test Go and TypeScript SIMD and scalar paths and exchange managed benchmark and string boundary fixtures with Java, Go, and TypeScript. The Java string run uses the Vector API provider. The JSON number suite checks C++, Java, Go, and TypeScript against the managed UTF-8 and UTF-16 byte fixtures and checks the shared XJB tables for drift.
- The portable runtime jobs test the public DTO fixture in Go, TypeScript, Python, Java, C++ and Rust. Go uses `encoding/json` and `goccy/go-json`. Python uses its standard library. Java uses Jackson 2, Jackson 3, Gson and fastjson2. C++ uses nlohmann/json, RapidJSON, Boost.JSON and jsoncons. The Rust tests enable the `values` feature for `serde_json`.
- The same Linux runners build C++ with SIMD enabled and exercise Binary wire fixtures and UTF-8 ASCII reads across unaligned inputs and vector boundaries.

### AVX-512

AVX-512 hardware tests run automatically on pushes and same-repository pull requests, and are enabled by default for manual runs. Uncheck `run_avx512` to skip them in a manual run, or select `avx512_only` to run only these checks.

Four `ubuntu-latest` candidates probe for real AVX-512F/BW. Every supported candidate runs the tests, and the check fails if a candidate fails or is cancelled. If no candidate supports the features, the check succeeds with a skipped-coverage notice; it does not claim hardware validation. GitHub does not guarantee that a supported host is available. Set the repository variable `LUMINPACK_AVX512_RUNNER` to an AVX-512-capable Linux x64 runner label, such as `avx512`, to pin a dedicated runner. Fork pull requests do not run this job, including when a self-hosted runner is selected.

### Unity

The repository checks in `ci.yml` run the [Burst projection tool](../src/unity/LuminPack.Burst/README.md) with `--verify` on Linux. This checks the Core SIMD inventory and the committed generated sources without a Unity license. The Unity jobs separately exercise the backend in the Editor and players.

Store `UNITY_EMAIL`, `UNITY_PASSWORD` and `UNITY_SERIAL` as secrets in the GitHub Actions `unity-ci` environment. A Personal serial can be extracted from a local `.ulf` with the GameCI activation documentation. A usable `UNITY_LICENSE` can replace the serial. Restrict environment deployments to `main` and `refactor` and require review before changes can reach those branches. Remove any copies of these credentials from repository or organization Actions secrets. The license check fails when the required secrets are missing.

Unity 2022.3.51f1 and 6000.0.43f1 run Editor tests, an IL2CPP smoke player, the Unity object and Burst Editor contracts, and a WebGL IL2CPP smoke player in headless Chrome, one after another on one license. Runs queue (up to 100 pending) instead of cancelling an earlier run. License-backed jobs run on pushes and manual dispatches for `main` and `refactor`. The manual native Windows and macOS player checks need prelicensed self-hosted runners; hosted Linux does not verify those platforms.

## Benchmarks

Manually dispatching `ci.yml` with `run_benchmarks` enabled times the BenchmarkDotNet suites, the Nino Workloads and AppData suites, and the [serialization matrix](../benchmarks/LuminPack.MatrixBenchmark).

### Language runtime benchmarks

Run `ci.yml` with `run_portable_benchmarks` enabled. The workflow exports `SimpleClass` and `CharacterSaveData` once and supplies the same .NET documents to every language. Compare libraries within a language, model, format, and operation. The chart bars are medians, the thin lines show the sample range, and the multiplier divides LuminPack's time by the peer's time. The raw artifacts record the runner, runtime, timing, encoded bytes, and allocation figures where the runner can collect them.

Rust decodes into typed business models and CPython into dicts and lists. Encoders return owned bytes. JSON decoders within a language share the same UTF-8 input. Both runners check round trips, warm up and collect nine samples per operation. Their allocation columns are empty. Download `portable-benchmark-charts` from the run for per-language light and dark SVGs and the summary CSV.

The Java runner uses JMH with fresh JVM forks. Go runs rotated time windows with allocation sampling. TypeScript measures Node APIs over byte buffers and does not collect allocated bytes. These runners time complete encode and decode APIs with pre-built input values and preloaded documents. Reference adapters use their natural typed or tree/object representations and verify that they recover the same logical fields. Construction of those inputs stays outside the timed operation. The C++ runner compares generated typed DTOs, reuses supported output buffers, and reports medians across independent process runs. Its simdjson entry measures decode only.

The chart artifact uses the README renderer for both themes. To install a measured chart set in the two READMEs, extract `portable-benchmark-charts` from its CI run and pass the extracted directory to the publication script.

```sh
python3 benchmarks/LuminPack.Benchmark.Portable/publish.py .tmp/portable-benchmark-charts
```

For local fixture preparation and standalone runs, see the [shared language guide](portable-runtime.md).

| Input | Default | Effect |
| --- | --- | --- |
| `run_benchmarks` | off | Run the main BenchmarkDotNet suites on three hosts and time the Nino comparison and matrix. |
| `benchmark_jit` | `both` | Selects the main BenchmarkDotNet jobs. `TieredPGO` enables tiered compilation and dynamic PGO, and `FullOpts` disables both. |
| `benchmark_profile` | `ci` | `ci` targets 250 ms per BenchmarkDotNet iteration. `full` keeps the original sampling settings of each suite. |

### BenchmarkDotNet

- Main and DOM jobs run both `TieredPGO-Satori` and `FullOpts-Satori` by default. Each measured process checks that Satori GC is active on the private .NET 11 runtime prepared by `eng/SatoriCompiler`. Job timeouts are 150 minutes for `ci` and 240 minutes for `full`.
- The main job selects `SimpleBenchmark`, `SerializeBenchmark`, `JsonBenchmark` and `PolymorphismBenchmark` on Linux x64, macOS Intel x64 and Linux ARM64 hosts. It checks the process and OS architecture and the Intel CPUID vendor before timing. Each host uploads its own `benchmark-artifacts-*` results and metadata; compare library ratios within a host.
- A separate `JsonDomBenchmark` job on each host uses the same JIT, GC and sampling settings. Regular builds validate the six inputs and nine operation pairs against `System.Text.Json` on Linux, Windows and macOS. Manual timings appear in `benchmark-artifacts-<host>-dom`. The report separates first lookup including parsing from repeated lookup on a retained document.
- Each case uses three processes, 8–30 adaptive warmups and 15 measurements per process with outliers retained. Main and DOM target 250 ms per iteration in `ci` and one second in `full`. Before timing, `--verify-fixtures` checks fresh instances, repeated setup and stable input bytes across processes. The three binary fixtures also require byte-for-byte agreement between LuminPack Protobuf and protobuf-net and round trips through both readers. The report includes direct ratios for this pair.
- Full JSON and measurement CSV artifacts keep every process. `process-stability.md` and the job summary report process means, CV, max/min, allocations and LuminPack/reference ratios within the same operation and JIT job. A process spread above 10% produces a warning; inspect the distribution and native code before claiming a win. Independently launched libraries are not paired by process index.
- BenchmarkDotNet polymorphism disassembly runs on Windows and Linux; the installed version does not support CoreCLR disassembly on macOS. Separate, untimed JIT probes capture optimized LuminPack and Nino polymorphism read/write assembly and generated-root metadata on the Linux hosts. Validation, execution or required probe failures fail the job.

### Nino Workloads and AppData

`LuminPack.NinoBenchmark` is part of the solution. It compares Nino and native LuminPack with LuminPack `GeneratorType.Protobuf`, protobuf-net, MessagePack and MemoryPack on 12 Workloads scenarios and eight AppData scenarios adapted from the [Nino benchmark suite](https://github.com/JasonXuDeveloper/Nino/tree/185220ad24f07a9aeff53c21c4f30a0556c17e23/runtimes/csharp/benchmarks/Nino.Benchmark). Each operation uses Nino as its baseline and reports allocations and timing ratios. Regular CI verifies the fixtures on Linux, Windows and macOS. The manual timing job uses three launches on Linux x64 with the private .NET 11 runtime, TieredPGO and Satori GC. It uploads the `nino-benchmark` artifact with per-measurement CSV and full JSON reports.

The build derives a shared numbered Protobuf contract from the model declarations for LuminPack Protobuf and protobuf-net. Both Protobuf writers use the same projected message and both readers consume the same payload; each AppData array is wrapped in one message. MessagePack and MemoryPack serialize the native Nino models through attributes on the same fixture types. All six serializers write to retained, preallocated buffers. Every invocation writes an independent document. LuminPack's stateful cases reset the schema or reference state as well as the cursor. Readers decode each library's own wire bytes and use retained destinations for the same two workloads. These are default-format measurements, including Nino's adaptive Latin-1/UTF-16 strings and LuminPack's UTF-16 strings. Protobuf-net omits default map keys and values and writes single-element packed repeated fields unpacked, so its payload can differ by a few bytes from LuminPack Protobuf. Read the timing and allocation ratios alongside `payload-sizes.csv`, which lists all six wire sizes for every timed operation. Fixture verification checks repeated writes against the expected bytes, decodes every payload, and requires the LuminPack and Nino buffers to retain their initial capacity.

```bash
dotnet run --project benchmarks/LuminPack.NinoBenchmark -c Release -- --verify
dotnet run --project benchmarks/LuminPack.NinoBenchmark -c Release -- --filter '*' --artifacts .tmp/nino-benchmark
```

### Serialization matrix

`benchmark-matrix.yml` validates round trips on relevant pushes and pull requests. Manual runs of that workflow, or `ci.yml` with `run_benchmarks`, time every format and scenario in FullOpts with Satori GC on one runner. Each scenario runs in three processes with nine rounds per process. FullOpts disables tiered compilation and dynamic PGO.

Before final sample calibration, the matrix interleaves shuffled warmup batches across libraries for the same operation. Each library and operation accumulates at least 256 calls and 15 ms of active time in FullOpts or 300 ms in TieredPGO. TieredPGO also waits for 50 ms without observed process-wide JIT activity, subject to a two-second warmup limit once the call and active-time minimums are met. The report flags cases whose first and last three sample medians within a process differ by at least 20%, and retains all samples.

The `benchmark-matrix` artifact includes the raw JSONL with warmup observations, the machine information, `stability.csv` and `REPORT.md`. Compare library ratios within the same run.

Dispatch `benchmark-matrix-paired.yml` with the baseline revision, one format and scenario, and exact fixture names. An optional comparison revision supplies a third variant. Each JIT mode builds all variants with the same fixture source and rotates their process order on one host. For each round without observed global JIT activity in either measurement, divide LuminPack time by the reference time in that round. The CSV reports the median of these ratios within each process and then across processes (`over_reference`). Divide this value by the baseline's value to compare revisions (`ratio_over_stock`). The CSV also records the spread of the process ratios, absolute times and allocations.

The optional `initial_warmup` input writes `post-validation-initial-warmup.csv` with a separate comparison of the first 256 timed calls per operation, after validation and before calibration for that fixture. Fixture preparation and validation may already invoke the serializers. Earlier operations and fixtures can also warm shared code, so this metric describes initial post-validation warmup only.

Chart generation from these artifacts is described in [Contributing](../CONTRIBUTING.md#benchmarks).
