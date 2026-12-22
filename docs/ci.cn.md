# 持续集成

[English](ci.md) · [贡献指南](CONTRIBUTING.cn.md)

推送到 `main`、`refactor` 或创建拉取请求都会触发托管检查。`.github/scripts` 下的辅助脚本是工作流的一部分。CI 按事件区分并发组，手动运行还按提交区分，新提交可以在上一轮基准测试结束前启动。

| 工作流 | 内容 |
| --- | --- |
| `ci.yml` | 仓库检查、构建、生成代码与生成器契约、增量验证、运行时测试、Hooks 测试区、数据格式夹具，以及从新打包的 NuGet 包安装的测试。手动运行时可加跑基准测试。 |
| `test-areas.yml` | 在 Windows、Linux、macOS 上以 Debug 和 Release 运行 Safety 测试区和平台适配契约。 |
| `runtime-compatibility.yml` | 裁剪与 NativeAOT 程序、跨语言 Runtime 互通、SIMD 回退路径、x86 以及 AVX-512 硬件测试。 |
| `unity.yml`、`unity-extensions.yml` | Unity Editor 测试、IL2CPP 与 WebGL Player、Unity 对象与 Burst 契约。 |
| `benchmark-matrix.yml` | 序列化矩阵的往返校验；手动运行时计时。 |
| `benchmark-matrix-paired.yml` | 手动在同一 runner 上以 FullOpts 和 TieredPGO 对照两个或三个版本的指定 Matrix 用例。 |
| `portable-benchmarks.yml` | 手动运行 C++、Java、Go、TypeScript、Rust、Python 各自生态的 Binary 与 UTF-8 JSON 对照。 |
| `fuzz.yml` | 有预算上限的 SharpFuzz/libFuzzer 测试，见 [Fuzz 测试](fuzzing.cn.md)。 |
| `release.yml` | 构建候选包、比较 API，并通过配置的版本标签发布到 NuGet。见[发布](releasing.cn.md)。 |

## 测试与平台

- 构建 Release 版 `netstandard2.1` 运行时后，`ci.yml` 会执行 `dotnet run --project tests/LuminPack.Tests.Roslyn38 -c Release`，在 Roslyn 3.8 编译器上验证兼容版生成器。
- `test-areas.yml` 在三个系统上运行对外 JSON 适配契约和 AspNetCore、Avalonia、Maui、MonoGame、SkiaSharp 适配契约，Windows 额外运行 Drawing 和 Wpf。平台适配模块使用预先构建好的 Core 二进制。
- 注册表子进程测试启动测试程序集旁边的 apphost，保持与测试进程一致的架构，包括自包含 x86。
- `runtime-compatibility.yml` 在 Windows、Linux、macOS（x64 和 ARM64）上运行裁剪版与 NativeAOT 程序、标量/SSSE3/AVX2 回退以及 x86。按 CPU 厂商和 ARM32 的运行需要手动触发，并需要带对应标签的自托管 runner。
- Linux x64 和 ARM64 任务也会验证 Go 和 TypeScript 的 SIMD 与标量路径，并在 .NET 与 Java、Go、TypeScript 之间交换基准模型和字符串边界夹具。Java 的字符串测试启用 Vector API。JSON 数字测试对照 C++、Java、Go、TypeScript 与托管端的 UTF-8 和 UTF-16 字节，并检查共用的 XJB 表是否一致。
- 跨语言任务在 Go、TypeScript、Python、Java、C++ 和 Rust 上验证对外 DTO 夹具。Go 使用 `encoding/json` 和 `goccy/go-json`。Python 使用标准库。Java 使用 Jackson 2、Jackson 3、Gson 和 fastjson2。C++ 使用 nlohmann/json、RapidJSON、Boost.JSON 和 jsoncons。Rust 启用 `values` 特性来测试 `serde_json`。
- 同一组 Linux 运行器启用 C++ SIMD，执行 Binary 字节夹具，并验证非对齐输入和向量边界上的 UTF-8 ASCII 读取。

### AVX-512

AVX-512 硬件测试在推送和同仓库拉取请求时自动运行，手动运行时也默认开启。手动运行可取消勾选 `run_avx512` 跳过，或勾选 `avx512_only` 只跑这项检查。

默认并行探测四台 `ubuntu-latest` 运行器是否真正支持 AVX-512F/BW。所有支持的运行器都执行测试，任一候选任务失败或被取消时检查失败。四台都不支持时检查成功，并附带跳过覆盖的提示，不算硬件验证通过。GitHub 不保证一定能分到支持的机器。可以把仓库变量 `LUMINPACK_AVX512_RUNNER` 设为支持 AVX-512 的 Linux x64 runner 标签（例如 `avx512`），固定使用专用机器。来自 fork 的拉取请求不运行此任务，选择了自托管 runner 也一样。

### Unity

`ci.yml` 的仓库检查在 Linux 上运行 [Burst 投影工具](modules/LuminPack.Burst.cn.md)的 `--verify` 模式，无需 Unity 许可证即可校验 Core 的 SIMD 方法清单和已提交的生成文件。Unity 任务另外在编辑器和播放器中验证后端。

将 `UNITY_EMAIL`、`UNITY_PASSWORD` 和 `UNITY_SERIAL` 配置为 GitHub Actions 的 `unity-ci` 环境密钥。Personal 序列号可以按 GameCI 激活文档从本机 `.ulf` 中提取，也可以用有效的 `UNITY_LICENSE` 代替序列号。仅允许 `main` 和 `refactor` 部署到该环境，并要求改动通过审查后才能进入这些分支。移除仓库或组织 Actions 密钥中的同名凭据。缺少必需的密钥会导致许可证检查失败。

Unity 2022.3.51f1 和 6000.0.43f1 依次运行 Editor 测试、IL2CPP smoke Player、Unity 对象与 Burst Editor 契约，以及在无头 Chrome 中运行的 WebGL IL2CPP smoke Player，共用一个许可证。多次运行会排队（最多 100 个），不会取消之前的运行。需要许可证的任务仅在 `main` 和 `refactor` 的推送或手动触发时运行。手动的 Windows 和 macOS 原生 Player 检查需要预先激活许可证的自托管 runner；Linux 托管机器无法验证这些平台。

## 基准测试

### 各语言 Runtime 基准

手动运行 `ci.yml` 时勾选 `run_portable_benchmarks`。工作流一次导出 `SimpleClass` 和 `CharacterSaveData`，为每种语言提供同样的 .NET 文档。对比限定在同一语言、模型、格式和读写操作内。图表条形为耗时中位数，细线为样本范围，倍率用 LuminPack 耗时除以对照库耗时。原始产物记录运行主机、运行时版本、耗时、编码大小和各测试可采集的分配数据。

Rust 和 CPython 分别解码到强类型业务模型及 dict/list。编码时间包含独立输出字节的分配，每种语言的 JSON 解码器读取相同的 UTF-8 输入。两套读写器均在验证往返后预热，随后为每项操作采集九个样本。这两种语言的 CSV 将分配列留空。下载本次运行的 `portable-benchmark-charts` 产物可查看每种语言的明暗主题 SVG 和汇总 CSV。

Java 通过 JMH 启动独立 JVM。Go 轮换运行各计时窗口并采集分配量。TypeScript 通过 Node 对字节输入与输出进行计时，分配列留空。三者都在计时前准备模型与输入字节，计时覆盖完整编码或解码调用。对照库使用其常用的类型化结构、树或对象，并验证还原到相同的逻辑字段。C++ 使用生成的类型化 DTO，按库支持的方式复用写缓冲，汇总独立进程的中位数。simdjson 只测读取。

工作流用 README 的渲染器生成浅色与深色图表。从对应 CI 运行下载并解压 `portable-benchmark-charts`，以下命令将图表和数据出处放入中英文 README。

```sh
python3 benchmarks/LuminPack.Benchmark.Portable/publish.py .tmp/portable-benchmark-charts
```

本地夹具准备和各语言运行方式见[跨语言指南](portable-runtime.cn.md)。

手动触发 `ci.yml` 并开启 `run_benchmarks` 后，会为 BenchmarkDotNet 主套件、Nino 的 Workloads 和 AppData 套件以及[序列化矩阵](../benchmarks/LuminPack.MatrixBenchmark)计时。

| 输入 | 默认值 | 作用 |
| --- | --- | --- |
| `run_benchmarks` | 关闭 | 在三台主机上运行 BenchmarkDotNet 主套件，并为 Nino 对照和矩阵计时。 |
| `benchmark_jit` | `both` | 选择 BenchmarkDotNet 主套件的任务。`TieredPGO` 启用分层编译和动态 PGO，`FullOpts` 关闭两者。 |
| `benchmark_profile` | `ci` | `ci` 将 BenchmarkDotNet 每次测量的目标时长设为 250 毫秒，`full` 沿用各套件原有的采样设置。 |

### BenchmarkDotNet

- 主套件和 DOM 默认都运行 `TieredPGO-Satori` 和 `FullOpts-Satori`。计时进程使用 `eng/SatoriCompiler` 准备的私有 .NET 11 运行时，并校验 Satori GC 已启用。`ci` 和 `full` 的单任务时限分别为 150 和 240 分钟。
- 主任务在 Linux x64、macOS Intel x64 和 Linux ARM64 主机上运行 `SimpleBenchmark`、`SerializeBenchmark`、`JsonBenchmark` 和 `PolymorphismBenchmark`。计时前校验进程与系统架构，以及 Intel 主机的 CPUID 厂商。每台主机分别上传 `benchmark-artifacts-*` 结果和环境信息；各库的比值只在同一主机内比较。
- 每种主机单独运行 `JsonDomBenchmark`，沿用相同的 JIT、GC 和采样配置。常规构建在 Linux、Windows 和 macOS 上用 `System.Text.Json` 校验六份输入和九组操作。手动计时结果保存在 `benchmark-artifacts-<host>-dom`，报告分开显示包含解析的首次查找和复用文档的重复查找。
- 每项测试启动三个进程，每个进程自适应预热 8–30 次、正式测量 15 次，保留离群值。主套件和 DOM 的单次目标时长在 `ci` 下为 250 毫秒，在 `full` 下为一秒。计时前用 `--verify-fixtures` 检查新实例、重复初始化和跨进程输入的一致性。三组二进制模型分别校验 LuminPack Protobuf 和 protobuf-net 输出逐字节相同，并验证两个读取器的往返结果。报告单独列出两者的读写耗时比。
- 完整的 JSON 和测量 CSV 产物保留每个进程的数据。`process-stability.md` 和任务摘要列出进程均值、变异系数、最大值/最小值、分配量，以及同一操作、同一 JIT 任务内的 LuminPack/对照库比值。进程间差异超过 10% 会产生警告；在宣称更快之前先检查分布和原生代码。各库独立启动的进程不按进程编号配对。
- BenchmarkDotNet 的多态反汇编在 Windows 和 Linux 上运行；当前版本不支持 macOS 上的 CoreCLR 反汇编。Linux 主机上另有不计时的 JIT 探针，采集 LuminPack 和 Nino 多态读写的优化后汇编以及生成根方法的信息。校验、执行或必需探针失败都会让任务失败。

### Nino Workloads 和 AppData

`LuminPack.NinoBenchmark` 已加入解决方案。它移植了 [Nino 基准套件](https://github.com/JasonXuDeveloper/Nino/tree/185220ad24f07a9aeff53c21c4f30a0556c17e23/runtimes/csharp/benchmarks/Nino.Benchmark)的 12 个 Workloads 场景和 8 个 AppData 场景，在 Nino 和 LuminPack 原生格式之外，还对比 LuminPack `GeneratorType.Protobuf`、protobuf-net、MessagePack 和 MemoryPack。每项操作都以 Nino 为基准，报告分配量和耗时比值。常规 CI 在 Linux、Windows 和 macOS 上校验夹具。手动计时任务在 Linux x64 上使用私有 .NET 11 运行时、TieredPGO 和 Satori GC，每项操作启动三个进程。`nino-benchmark` 产物包含逐次测量的 CSV 和完整 JSON 报告。

构建时根据模型声明生成共享的带编号 Protobuf 契约，供 LuminPack Protobuf 和 protobuf-net 使用。两个 Protobuf 写入方使用同一投影消息，两个读取方读取同一份输入；每个 AppData 数组都包在一个消息里。MessagePack 和 MemoryPack 通过同一批夹具类型上的特性序列化原生 Nino 模型。六个序列化器都写入各自预分配且重复使用的缓冲区。每次调用都写出独立文档。LuminPack 有状态的场景会同时重置游标以及版本描述表或引用状态。反序列化读取各自的格式，仅在相同的两个场景复用读取目标。结果反映各库默认格式，包括 Nino 自适应的 Latin-1/UTF-16 字符串和 LuminPack 的 UTF-16 字符串。protobuf-net 会省略 map 中的默认键值，并把只含一个元素的 packed 重复字段写成非 packed 形式，因此其负载与 LuminPack Protobuf 可能相差几个字节。`payload-sizes.csv` 列出每项操作六种格式的负载大小，可与耗时和分配量一起解读。夹具验证检查重复写出的字节是否符合预期、解码全部负载，并要求 LuminPack 和 Nino 的缓冲区保有初始容量。

```bash
dotnet run --project benchmarks/LuminPack.NinoBenchmark -c Release -- --verify
dotnet run --project benchmarks/LuminPack.NinoBenchmark -c Release -- --filter '*' --artifacts .tmp/nino-benchmark
```

### 序列化矩阵

`benchmark-matrix.yml` 在相关推送和拉取请求上做往返校验。手动触发该工作流，或在 `ci.yml` 中开启 `run_benchmarks`，会在同一台 runner 上使用 FullOpts 和 Satori GC 为所有格式和场景计时。每个场景跑三个进程，每个进程九轮。FullOpts 关闭分层编译和动态 PGO。

最终校准采样次数前，矩阵会对同一个操作的各库打乱顺序、交错预热。每个库的每项操作至少调用 256 次，并累计达到 FullOpts 的 15 毫秒或 TieredPGO 的 300 毫秒实际运行时间。TieredPGO 还要求连续 50 毫秒未观测到进程范围的 JIT 活动，达到最低调用次数和运行时间后，预热可在总时长满两秒时结束。如果同一进程的前三轮和最后三轮中位数相差至少 20%，报告会标记该项，并保留所有样本。

`benchmark-matrix` 产物包含记录了预热数据的原始 JSONL、机器信息、`stability.csv` 和 `REPORT.md`。库之间的比值在同一次运行内比较。

手动触发 `benchmark-matrix-paired.yml` 时，指定基线版本、一个格式和场景以及准确的用例名，也可指定第三个对照版本。每种 JIT 模式在同一台主机上使用相同的夹具源码构建各版本，并轮换进程启动顺序。对于双方计时期间均未观察到全局 JIT 活动的每一轮，用 LuminPack 耗时除以同轮参考库耗时。先在每个进程内对这些比值取中位数，再对各进程的结果取中位数，得到 CSV 中的 `over_reference`。各版本的这个值除以基线的值即为 `ratio_over_stock`。CSV 同时记录进程间比值的波动、绝对耗时和分配量。

可选输入 `initial_warmup` 会生成 `post-validation-initial-warmup.csv`，单独对照每项操作在当前夹具验证之后、校准之前的前 256 次计时调用。夹具准备和验证可能已经调用序列化器，更早的操作和夹具也可能预热共享代码，因此这项指标只反映验证后的初始预热。

如何用这些产物生成图表，见[贡献指南](CONTRIBUTING.cn.md#基准测试)。
