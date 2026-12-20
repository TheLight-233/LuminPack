<div align="center">

# 🔥 LuminPack.Burst

**为 Unity 中的 LuminPack 提供 Burst 编译的 SIMD 内核**

![Optional](https://img.shields.io/badge/module-optional-8B5CF6?style=flat-square) ![Burst 1.8](https://img.shields.io/badge/Burst-1.8-000000?style=flat-square&logo=unity&logoColor=white) ![ABI v11](https://img.shields.io/badge/kernel%20ABI-v11-F97316?style=flat-square) ![32-bit | 64-bit](https://img.shields.io/badge/arch-32%20%7C%2064%20bit-2EA043?style=flat-square) ![Source only](https://img.shields.io/badge/NuGet-source%20only-lightgrey?style=flat-square)

[English](../../src/unity/LuminPack.Burst/README.md) · **简体中文**

属于 [LuminPack](../README.cn.md) · [Unity 指南](../unity.cn.md) · [Burst 钩子](../burst-hooks.cn.md) · [Unity 值编解码器](LuminPack.Unity.cn.md)

[快速开始](#-快速开始) · [内核](#-内核) · [硬件](#-硬件) · [生命周期](#-生命周期) · [安装与构建](#-安装与构建) · [测试](#-测试)

</div>

---

可选的 Burst 1.8 后端，实现 netstandard2.1 `LuminPack.Core.LuminPackBurst` ABI 的第 11 版。它引用 Core、`Unity.Burst` 和 `UnityEngine.CoreModule`；Core 与 LuminPack.Unity 都不引用它。现代 .NET 构建继续使用自己的原生 SIMD。

## 🚀 快速开始

```csharp
using LuminPack.Burst;

bool installed = BurstBackend.TryRegister();
```

- `Register()` 带有 `BeforeSceneLoad` 运行时钩子，其声明类带有 IL2CPP 预先构造特性。
- 仍然可以手动调用 `TryRegister()`；若已存在 Core 表，它返回 `false` 且不会替换。
- 所有目标均通过 Burst 探针判断可用性。禁用 Burst 或只得到托管回调时保留 Core 路径。
- 编译完成后一次性发布可用槽位，缺失的函数指针保留 Core 回退。编译抛出异常时不发布。

## 🧮 内核

后端发布当前平台支持的 ABI 槽位。

| 领域 | 槽位 |
| --- | --- |
| 内存 | 复制 · 普通相等比较 · 相等前缀匹配 · 周期性匹配扩展 · XOR |
| UTF-8 | 编码 · 解码 · 相等比较 · 短 ASCII 编码 |
| 紧凑 Latin1 | 分类 · 窄化 · 宽化 · 相等比较 |
| 读写窗口 | 分块复制、UTF-16 记录和代理对、JSON 写入和转义、DOM 行和掩码、分组及紧凑布局 |
| 布局 | 前缀转换 · 预计算的布局前缀 |
| 密码 | ChaCha20 块生成 |
| JSON | UTF-8 和 UTF-16 数组容量提示，以及只读字符串扫描、成组 Unicode 转义解码、带连字符的 GUID 解析、DOM UTF-8 扫描及 UTF-16 转义名称匹配 |
| 十进制数字 | UTF-8、UTF-16 的十六位整数窗口及带小数点的 UTF-8 窗口 |
| Boolean | Boolean 字节融合复制校验、只读校验 |
| 整数 | BigInteger 绝对值全零检查和按位取反 |
| 名称哈希 | XXH3 长输入累加 |
| 集合 | 密集字典打包与展开、HashSet 值提取、并发包反序复制、带填充树节点键值对传输、等宽键值交织与拆分 |

### 运行时代码结构

| 目录 | 职责 |
| --- | --- |
| [Vectors](../../src/unity/LuminPack.Burst/Runtime/Vectors) | 同一宽度的值类型和静态操作放在同一个文件。窄化、扩宽用到的半寄存器辅助类型放在 `Vector128.cs`。 |
| [Vectors/Intrinsics](../../src/unity/LuminPack.Burst/Runtime/Vectors/Intrinsics) | 每个指令族各自维护特性检测和指令映射。 |
| [Vectors/Primitives](../../src/unity/LuminPack.Burst/Runtime/Vectors/Primitives) | 共享的向量元素、位运算和内存原语。 |
| [Hooks](../../src/unity/LuminPack.Burst/Runtime/Hooks) | `BurstBackend.cs` 管理注册与委托生命周期，`BurstKernels.cs` 适配指针 ABI，`PortableText.cs` 对接平台编解码调用。 |
| [Generated](../../src/unity/LuminPack.Burst/Runtime/Generated) | 每个翻译类型对应一个生成文件。修改文件中标注的 Core 源码，导出到 Unity 前重新生成。 |

[翻译工具](../../src/unity/LuminPack.Burst/CodeGen~) 会独立解析 Core，逐个核对方法重载、生效的条件编译分支和已审核的原语映射。在仓库根目录执行下列命令可以校验已提交的文件，并输出逐方法的源码位置。去掉 `--verify` 即可重新生成，`--core-source-root` 可指定固定的源码副本。

```bash
dotnet run --project src/unity/LuminPack.Burst/CodeGen~/LuminPack.Burst.CodeGen.csproj -c Release -- . --verify --audit .tmp/burst-methods.tsv
```

<details>
<summary><b>内核细节</b></summary>

**复制。** `LuminKernelPolicy` 由 Core 与 Burst 共享。复制在 32 字节以内使用有界短拷贝调度。必须是 64 位进程并具备所需硬件。不支持的大小或特性会直接返回 0 且不写入，由 Core 执行其现有的 `Unsafe.CopyBlockUnaligned` 回退。不存在第二套大块复制循环，也没有替代的流式策略。

**匹配与 XOR** 保留 Core 精确的向量阈值和标量尾部。周期性扩展保留 Core 的填充/不重叠/重叠分支以及 8 字节余数路径。

**文本。** UTF 编解码器保留替换行为、流式状态以及消费/产出计数。ASCII 保留 Core 的适用条件，并在写入之前先校验。由于 Burst 1.8 拒绝 `char*` 外部函数，原生文本入口把 UTF-16 码元表示为 `ushort*`；表的发布使用 Core 未改动且二进制等价的指针签名。普通字节比较复用 Core 的向量、原生字宽和标量循环。认证标签比较仍走 Core 原有的常数时间路径。

**紧凑 Latin1。** 默认 UTF-16 配置下的紧凑 Latin1 记录使用专门的分类、窄化、宽化和复用比较槽位。它们保留完整的码元以及现有的紧凑/原始记录头。缺失的槽位保留 Core 的可移植路径。UTF-8 槽位只服务于自己的编码；请根据应用的数据契约选择编码，并在比较的两端使用相同的配置。

**布局。** 布局转换共享 Core 不可变的计划构建和完整向量前缀。Core 只为每个转换器计算一次掩码，为原生调用固定该描述符，并完成其原有的字节串尾部。原有基于偏移的槽位依然可用。计划好的原生批处理使用 Core 共享的 512 元素下限；更小的范围保留 Core 的逐字段路径。

**密码与查找表。** 密码块使用 Core 原有的轮函数，并在状态的私有副本上分派。混合 Latin1 UTF-8 洗牌表在投影时由 Core 原有的表构建器求值，并以原始常量输出——绝不单独维护。Burst 无法调用平台 UTF-8 API 时，使用 Core 的可移植编解码器和现有的 ASCII 宽化内核。

</details>

## 💻 硬件

| 平台 | 路径 |
| --- | --- |
| 带 AVX2 / SSE2 的 x64 | 最多 256 位块（Burst 1.8 暴露的最大宽度） |
| 带 AVX-512 的 x64 | Burst 1.8 可用的 256/128 位指令 |
| ARM64 | Neon |
| ARM32、x86、WebGL | 由 Burst 实际编译出的指令决定，缺少向量指令时使用 Core 的 SWAR 和标量路径 |
| Burst 禁用或未编译 | Core 托管实现 |

`Capabilities` 的位值 1、2、4、8 分别代表 SSE2、AVX2、Neon 和字节重排。值 16 表示已编译且没有映射的 SIMD 指令，值 0 表示托管探针。WebGL 仍需 Unity 工具链支持 Burst 原生函数指针。

Core 决定算法、向量宽度分支、SWAR 和尾部处理。Burst 1.8 的映射用两个 256 位半区表达 512 位操作，原生 512 位加速标志保持关闭。条件编译只负责适配不同的指令 API。

生成的 `Unsafe` 调用映射到 `KernelMemory`。Unity 自带的 `UnsafeUtility.As` 和 `AsRef` 负责引用转换。Burst 通过 `UnsafeUtility.MemCpy` 处理非对齐字节复制，托管路径通过 Core 的 `LuminPackMarshal.CopyBlockUnaligned` 处理。32 位目标不会在原始字节地址上直接解引用宽标量。

生成器在完整验证时检查 Core 中含显式 SIMD 引用的方法。`--inventory path.tsv` 列出直接翻译的方法以及留在托管层的对象操作、特性选择、指令映射和预计算表。`--audit path.tsv` 列出每个生成重载的源码比对结果。

## 🔄 生命周期

Core 会为每次原生调用固定托管所有者，静态委托根与本后端程序集共存亡。调用 Core 的 `Clear()` 会停止发布新表，但不会等待已经捕获该表的调用。

> [!WARNING]
> 只有应用的所有者可以在受控的生命周期边界替换或清除该表。在进行中的调用完成之前，必须让本程序集及其原生代码保持存活。后端有意不提供可能抹掉其他所有者表的无条件全局注销。

## 📥 安装与构建

把 `Runtime` 及其 asmdef 导入一个包含 Core 的 netstandard DLL、其依赖以及 `com.unity.burst` 1.8.x 的 Unity 项目。

- asmdef 由包版本宏启用；没有 Burst 时，这个可选程序集会被排除。
- 导入源码 **或** 预编译扩展，不要同时导入两者。
- 源码使用 C# 9 不安全函数指针和 Cdecl 签名。
- Unity 引擎 DLL 与 Burst 二进制由你的项目提供，不随本仓库分发。

不调用 Core 或其生成器的隔离构建：

```powershell
dotnet build src/unity/LuminPack.Burst/LuminPack.Burst.csproj -c Release `
  -p:UnityManagedPath="C:/Unity/Editor/Data/Managed/UnityEngine" `
  -p:UnityBurstAssemblyPath="C:/UnityProject/Library/ScriptAssemblies/Unity.Burst.dll" `
  -p:LuminPackCorePath="C:/Artifacts/LuminPack.Core.dll"
```

## 🧪 测试

`Tests~` 包含可移植的差分检查，以及一个使用真实 Burst 函数指针的编辑器测试夹具。契约覆盖完整范围、对齐、每一个不匹配位置、复制拒绝与原生回退、别名、周期重叠、编解码器标志/状态/计数、格式错误的文本、JSON 转义、布局声明顺序，以及带计数器回绕的密码 RFC 向量。

要运行原生检查，请把 `KernelContract.cs`、`Shared`、`Editor` 和测试 asmdef 复制到 Unity 项目的测试文件夹中（不要复制控制台 `Program`）。在 x64 SSE2/AVX2 与 ARM64 上执行该夹具，并在发布前测试 Mono 和 IL2CPP 播放器。

手动触发的 **Unity extensions** 工作流使用预先授权许可的 Windows x64 与 macOS ARM64 运行器，以及 `.github/scripts/invoke-unity-extensions.ps1`。它只在一个隔离的临时项目中运行扩展契约。

> [!IMPORTANT]
> 可移植执行不能证明硬件覆盖，被跳过的测试或成功的 C# 构建也不是原生验证。ARM64 与 IL2CPP 的发布验证仍需要在这些目标上真实运行——配置好工作流并不等于有执行证据。Core 现有的硬件策略要求依然有效。

---

这些内核实现的是 LuminPack 独立定义的 ABI。API 约定遵循 [Unity 官方的函数指针文档](https://docs.unity.cn/Packages/com.unity.burst%401.8/manual/csharp-function-pointers.html)。

可用 Node 检查 Burst 命令行编译器输出的无 SIMD Wasm32 模块和符号表。

```sh
node src/unity/LuminPack.Burst/Tests~/wasm-kernels.mjs path/to/probe.wasm path/to/probe.txt
```
