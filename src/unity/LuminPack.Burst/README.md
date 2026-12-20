<div align="center">

# 🔥 LuminPack.Burst

**Burst-compiled SIMD kernels for LuminPack in Unity**

![Optional](https://img.shields.io/badge/module-optional-8B5CF6?style=flat-square) ![Burst 1.8](https://img.shields.io/badge/Burst-1.8-000000?style=flat-square&logo=unity&logoColor=white) ![ABI v11](https://img.shields.io/badge/kernel%20ABI-v11-F97316?style=flat-square) ![32-bit | 64-bit](https://img.shields.io/badge/arch-32%20%7C%2064%20bit-2EA043?style=flat-square) ![Source only](https://img.shields.io/badge/NuGet-source%20only-lightgrey?style=flat-square)

**English** · [简体中文](../../../docs/modules/LuminPack.Burst.cn.md)

Part of [LuminPack](../../../README.md) · [Unity guide](../../../docs/unity.md) · [Burst hooks](../../../docs/burst-hooks.md) · [Unity value codecs](../LuminPack.Unity/README.md)

[Quick start](#-quick-start) · [Kernels](#-kernels) · [Hardware](#-hardware) · [Lifetime](#-lifetime) · [Installing & building](#-installing--building) · [Testing](#-testing)

</div>

---

Optional Burst 1.8 backend for version 11 of the netstandard2.1 `LuminPack.Core.LuminPackBurst` ABI. It references Core, `Unity.Burst` and `UnityEngine.CoreModule`; Core and LuminPack.Unity do not reference it. Modern .NET builds keep using their own native SIMD.

## 🚀 Quick start

```csharp
using LuminPack.Burst;

bool installed = BurstBackend.TryRegister();
```

- `Register()` has a `BeforeSceneLoad` runtime hook, and its declaring class carries the IL2CPP eager-construction attribute.
- Manual `TryRegister()` is still available; it returns `false` without replacing an existing Core table.
- All targets use a compiled Burst probe. Disabled Burst and managed callbacks leave Core in control.
- The backend publishes all available slots together after compilation. Missing slots retain Core fallbacks. Compilation exceptions prevent publication.

## 🧮 Kernels

The backend publishes the ABI slots available on the current platform.

| Area | Slots |
| --- | --- |
| Memory | copy · ordinary equality · equal-prefix matching · periodic match expansion · XOR |
| UTF-8 | encode · decode · equality · short ASCII encode |
| Compact Latin1 | classification · narrowing · widening · equality |
| Bounded reads and writes | Bulk copies, UTF-16 records and surrogate pairs, JSON writing and escapes, DOM rows and masks, grouped and portable layouts |
| Layout | prefix conversion · precomputed layout prefixes |
| Cipher | ChaCha20 block generation |
| JSON | UTF-8 and UTF-16 array capacity hints, literal scans, Unicode escape groups, dashed GUIDs, UTF-8 DOM scans and UTF-16 escaped name matching |
| Decimal digits | Sixteen-digit UTF-8 and UTF-16 integer windows and UTF-8 windows with a decimal point |
| Booleans | Fused Boolean byte copy and validation, read-only validation |
| Integers | BigInteger magnitude zero checks and bitwise complement |
| Name hashing | XXH3 accumulation for long inputs |
| Collections | Dense dictionary packing and expansion, hash-set value extraction, reversed bag segments, padded tree pairs and equal-width key/value interleaving |

### Runtime source layout

| Directory | Responsibility |
| --- | --- |
| [Vectors](Runtime/Vectors) | Each width has one file containing its value type and static operations. The half-register helpers used for narrowing and widening live in `Vector128.cs`. |
| [Vectors/Intrinsics](Runtime/Vectors/Intrinsics) | Each instruction family owns its feature probes and primitive mappings. |
| [Vectors/Primitives](Runtime/Vectors/Primitives) | Shared lane, bit and memory operations. |
| [Hooks](Runtime/Hooks) | `BurstBackend.cs` owns registration and delegate lifetimes. `BurstKernels.cs` adapts the pointer ABI. `PortableText.cs` bridges platform codec calls. |
| [Generated](Runtime/Generated) | One generated file per translated type. Edit the indicated Core source and regenerate before exporting to Unity. |

The [projection tool](CodeGen~) checks each overload against an independent parse of Core, including active framework branches and approved primitive substitutions. Run the following from the repository root to check the committed files and list each method with its source location. Omit `--verify` to regenerate. Use `--core-source-root` to check a fixed source copy.

```bash
dotnet run --project src/unity/LuminPack.Burst/CodeGen~/LuminPack.Burst.CodeGen.csproj -c Release -- . --verify --audit .tmp/burst-methods.tsv
```

<details>
<summary><b>Kernel details</b></summary>

**Copy.** `LuminKernelPolicy` is shared by Core and Burst. Copy uses the bounded short schedule up to 32 bytes. A 64-bit process and the required hardware are mandatory. Unsupported sizes or features return zero without writing, and Core runs its existing `Unsafe.CopyBlockUnaligned` fallback. There is no second large-copy loop and no alternative streaming policy.

**Matching and XOR** keep Core's exact vector thresholds and scalar tails. Periodic expansion keeps Core's fill/non-overlap/overlap branches and its eight-byte remainder path.

**Text.** UTF codecs keep replacement behavior, streaming status and consumed/produced counts. ASCII keeps Core's eligibility rules and validates before writing. Native text entry points represent UTF-16 code units as `ushort*`, because Burst 1.8 rejects `char*` external functions; table publication uses Core's unchanged, binary-equivalent pointer signatures. Ordinary byte comparison shares Core's vector, native-word and scalar loops. Authentication tags keep the original constant-time comparison.

**Compact Latin1.** The default UTF-16 profile's compact Latin1 records use dedicated classification, narrowing, widening and reuse-comparison slots. They keep complete code units and the existing compact/raw record headers. Missing slots keep Core's portable path. UTF-8 slots serve their own encoding; choose the encoding for the application's data contract and use the same profile on both sides of a comparison.

**Layout.** Layout conversion shares Core's immutable plan construction and complete-vector prefix. Core computes each converter's masks once, pins that descriptor for native calls and finishes its original byte-run tail. The original offset-based slot is still available. Planned native batches use Core's shared minimum of 512 elements; smaller ranges keep Core's field-wise path.

**Cipher and tables.** Cipher blocks use Core's original rounds and dispatch over a private state copy. The mixed Latin1 UTF-8 shuffle table is evaluated by the original Core table builder during projection and emitted as primitive constants — it is never maintained separately. Where Burst cannot call the platform UTF-8 APIs, it uses Core's portable codec and the existing ASCII widening kernel.

</details>

## 💻 Hardware

| Platform | Path |
| --- | --- |
| x64 with AVX2 / SSE2 | Up to 256-bit blocks (the widest Burst 1.8 exposes) |
| x64 with AVX-512 | Supported 256/128-bit instructions on Burst 1.8 |
| ARM64 | Neon |
| ARM32, x86, WebGL | Compiled target features, with Core's SWAR and scalar paths when vectors are unavailable |
| Burst disabled or uncompiled | Managed Core implementation |

The `Capabilities` bits 1, 2, 4 and 8 denote SSE2, AVX2, Neon and byte shuffle. Value 16 denotes native compilation without mapped SIMD instructions. A managed probe returns zero. WebGL still requires a Unity toolchain capable of producing native Burst function pointers.

Core owns traversal, width selection, SWAR and tails. Burst 1.8 represents 512-bit operations as two 256-bit halves and reports native 512-bit acceleration as unavailable. Keep version-specific instruction API differences in the mapping layer.

Generated `Unsafe` calls map to `KernelMemory`. Unity’s `UnsafeUtility.As` and `AsRef` convert references. Unaligned copies use `UnsafeUtility.MemCpy` under Burst and Core’s `LuminPackMarshal.CopyBlockUnaligned` on the managed path. On 32-bit targets the adapters avoid wide scalar dereferences at raw byte addresses.

Full verification checks each Core method with explicit SIMD references. Use `--inventory path.tsv` to list projected methods and the managed owners, feature selectors, ISA mappings and table factories that stay separate. Use `--audit path.tsv` for the independent comparison of each generated overload.

## 🔄 Lifetime

Core pins managed owners for every native call, and static delegate roots live with this backend assembly. Calling Core's `Clear()` stops new table publication but does not wait for calls that already captured the table.

> [!WARNING]
> Only the application owner may replace or clear the table, at a controlled lifecycle boundary. Keep this assembly and its native code alive until in-flight calls finish. The backend deliberately offers no unconditional global unregister that could erase another owner's table.

## 📥 Installing & building

Import `Runtime` and its asmdef into a Unity project that contains Core's netstandard DLL, its dependencies and `com.unity.burst` 1.8.x.

- The asmdef is enabled by a package version define; without Burst the optional assembly is excluded.
- Import the source **or** a precompiled extension, not both.
- The source uses C# 9 unsafe function pointers and Cdecl signatures.
- Unity engine DLLs and Burst binaries come from your project and are not vendored here.

For an isolated build that does not invoke Core or its generator:

```powershell
dotnet build src/unity/LuminPack.Burst/LuminPack.Burst.csproj -c Release `
  -p:UnityManagedPath="C:/Unity/Editor/Data/Managed/UnityEngine" `
  -p:UnityBurstAssemblyPath="C:/UnityProject/Library/ScriptAssemblies/Unity.Burst.dll" `
  -p:LuminPackCorePath="C:/Artifacts/LuminPack.Core.dll"
```

## 🧪 Testing

`Tests~` holds portable differential checks and an Editor fixture that uses real Burst function pointers. The contracts cover complete ranges, alignments, every mismatch position, copy refusal and native fallback, aliasing, periodic overlap, codec flags/status/counts, malformed text, JSON escapes, layout declaration order, and cipher RFC vectors with counter wrap.

To run the native checks, copy `KernelContract.cs`, `Shared`, `Editor` and the test asmdef into a Unity project's test folder (not the console `Program`). Run the fixture on x64 SSE2/AVX2 and ARM64, and test Mono and IL2CPP players before a release.

The manual **Unity extensions** workflow uses prelicensed Windows x64 and macOS ARM64 runners and `.github/scripts/invoke-unity-extensions.ps1`. It runs only the extension contracts, in an isolated temporary project.

> [!IMPORTANT]
> Portable execution does not prove hardware coverage, and a skipped test or a successful C# build is not native validation. ARM64 and IL2CPP release validation still need real runs on those targets — a configured workflow is not execution evidence. Core's existing hardware-policy requirements stay in force.

---

These kernels implement LuminPack's independently defined ABI. API conventions follow [Unity's official function-pointer documentation](https://docs.unity.cn/Packages/com.unity.burst%401.8/manual/csharp-function-pointers.html).

Use Node to check a linked scalar Wasm32 module and its symbol list from the Burst command-line compiler.

```sh
node src/unity/LuminPack.Burst/Tests~/wasm-kernels.mjs path/to/probe.wasm path/to/probe.txt
```
