# 🎮 Unity、IL2CPP 与 NativeAOT

[English](unity.md) · [返回 README](README.cn.md)

## Unity

LuminPack 通过 `netstandard2.1` 资产支持 Unity Mono 和 IL2CPP。请把 API 兼容级别设为 **.NET Standard 2.1**。

可以用 NuGetForUnity 等 NuGet 工作流安装 `LuminPack` 包，或者手动导入：

1. 把包中 `netstandard2.1` 版本的 `LuminPack.Core.dll` 及其依赖放到 `Assets/Plugins`。
2. 只把一个版本的 `LuminPack.SourceGenerator.dll` 放到 `Assets/RoslynAnalyzers`，并在 Inspector 中添加 `RoslynAnalyzer` 标签。请按编辑器自带的 C# 编译器版本（`csc -version`）选择，同一 Unity 系列的不同补丁版也可能有差异。
   - Roslyn 3.8 至 4.2 搭配 C# 9 和 .NET Standard 2.1 时，使用包内的 `tools/roslyn3.8/LuminPack.SourceGenerator.dll`。使用 Roslyn 3.10 的 Unity 2021.3 编辑器属于这一类。
   - Roslyn 4.3 及以上使用 `analyzers/dotnet/cs/LuminPack.SourceGenerator.dll`。
   - 如果之前导入过生成器，请直接替换。不要把 CodeFixes 和编译器程序集导入 Unity。[兼容版](generator-next.cn.md#编译器宿主)共用同一套 Core 和 IL 后处理器。
3. 安装 `com.unity.nuget.mono-cecil`（1.11.4 或兼容版本）。把 `src/generators/LuminPack.ILPostProcessor/Core` 和 `src/generators/LuminPack.ILPostProcessor/Unity` 中的文件放到同一个 `Assets/LuminPack.CodeGen` 目录，保留其中的 `Unity.LuminPack.CodeGen.asmdef`。
4. 在 `Assets/csc.rsp` 中添加 `-define:LUMINPACK_IL_REWRITE`。生成器与后处理器需要配套安装；只添加 define 不会执行改写。
5. 声明一个 `[LuminPackable]` 类型，验证 `Serialize(value)` 及闭合静态 `Save<T>` 包装调用。Unity 后处理器在 Mono 加载和 IL2CPP 转换前替换这些调用。不透明目标保留注册兜底。

在仓库中运行 `python .github/scripts/stage_unity_il.py /path/to/project` 可安装后处理器源码、Cecil 依赖及编译 define，不改变 Runtime DLL 的安装。改写器仅在构建时使用，不是运行时依赖。源码包装方法边界、编译器能力选择与兼容开关见[自动生成](generation-modes.cn.md)。

在 `netstandard2.1` 上，读写游标使用长度为 1 的 `Span<byte>` 字段保存托管引用。GC 通过 Span 跟踪调用方提供的托管存储。`LuminBufferWriter` 在租期内固定自己租用的数组，以保持 64 字节对齐。

32 位 IL2CPP 规则贯穿始终：大于 4 字节的固定值用块复制搬运，绝不使用类型化的非对齐访问，后者可能让 IL2CPP 崩溃。

生成的 Union 写入器在 Unity 工程中对所有 case 使用 `is Case` 类型模式，避免 IL2CPP 下反复执行 `GetType() == typeof(Case)` 运行时调用。派生 case 排在基类之前；未 sealed 的 case 在 Unity 中也会匹配派生类型。

发布前请在每个目标平台运行一次 IL2CPP Player；编译成功并不够。仓库中的 `tests/Unity` 工程是 Mono/IL2CPP 冒烟测试。

### 可选的 Unity 包

| 包 | 用途 |
| --- | --- |
| `LuminPack.Unity` | Unity 值类型的编解码：向量、`Quaternion`、`Color`、`Rect`、`Bounds`、`Matrix4x4`、`LayerMask`、`AnimationCurve`、`Gradient`、`RectOffset` 等。见[它的 README](../src/unity/LuminPack.Unity/README.md)。 |
| `LuminPack.Burst` | `netstandard2.1` 原生内核表的 Burst 1.8 后端（复制、布尔字节复制与校验、UTF-8/Latin-1 文本、布局转换、压缩和 ChaCha20）。见[它的 README](../src/unity/LuminPack.Burst/README.md) 和 [Hook ABI](burst-hooks.cn.md)。 |

Core 不引用这两个包。它们都在场景加载前完成注册。

### 原生所有者暂存与 Unity 版本

`LuminPack.Unity` 保留 `AnimationCurve`、`Gradient` 和 `RectOffset` 的显式二进制字段。它们的 JSON 编解码器仍不受支持，UTF-8 和 UTF-16 调用均会拒绝，包括 null 根值。

在 Unity 6000.2 及以上版本，曲线和渐变键快照使用公开的 Span API。每组不超过 16 个键时使用有界栈存储，更大时使用并归还 `ArrayPool<T>` 存储。在复用输出存储、池已预热的条件下，计算大小、写入以及读入已有所有者无需临时托管分配。首次创建读取结果仍会分配必需的原生所有者包装对象。池未命中（包括共享池回收后）可能分配，因此这不保证冷启动零分配。

较早的 Unity 版本通过公开曲线索引器取得写入快照，通过 `length` 计算大小。因为缺少相应的 Span API，旧版曲线读取及渐变操作仍需托管键数组。`RectOffset` 不需要键暂存。所有版本均在更改复用所有者之前校验完整负载；计算大小和写入期间，源所有者不得被并发修改。

以源码集成时 Unity 会自动提供版本符号。在 Unity 外针对 6000.2 及以上引擎程序集构建可选模块时，还需传入 `-p:DefineConstants=UNITY_6000_2_OR_NEWER`；较早引擎应省略该符号。扩展验证脚本会根据所选编辑器版本自动决定。

## NativeAOT 与裁剪

生成的代码不使用反射，所以序列化在 NativeAOT 和完全裁剪下都能工作。`tests/LuminPack.Tests.Aot` 在 CI 中发布并运行裁剪版和原生版可执行文件。

`System.Type` 是例外：在 .NET 8+ 上，如果运行时不支持动态代码（NativeAOT），读取非空的 `Type` 会抛出 `PlatformNotSupportedException`。写入 `Type` 和读取 `null` 仍然可用。支持动态代码时按名称解析类型，其元数据必须在裁剪后保留。

如果使用完全裁剪且不需要动态代码，请设置 `<DynamicCodeSupport>false</DynamicCodeSupport>`。保持动态代码开启时，完全裁剪会对按名称解析 `Type` 报告 IL2057，需要你先决定如何保留这些元数据。
