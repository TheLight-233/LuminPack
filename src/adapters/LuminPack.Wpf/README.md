<div align="center">

# 🪟 LuminPack.Wpf

**Binary codecs for WPF geometry, 3D types and colors**

![Optional](https://img.shields.io/badge/module-optional-8B5CF6?style=flat-square) ![net8.0](https://img.shields.io/badge/target-net8.0--windows-512BD4?style=flat-square&logo=dotnet&logoColor=white) ![WPF](https://img.shields.io/badge/WPF-0078D4?style=flat-square) ![Source only](https://img.shields.io/badge/NuGet-source%20only-lightgrey?style=flat-square)

**English** · [简体中文](../../../docs/modules/LuminPack.Wpf.cn.md)

Part of [LuminPack](../../../README.md) · [all platform modules](../LuminPack.Platforms/README.md)

[Supported types](#-supported-types) · [Quick start](#-quick-start) · [Guarantees](#-guarantees) · [Building](#-building)

</div>

---

Representative WPF constructors are not supported by the baseline generator. These public records also keep Empty geometry and linear scRGB color, instead of WPF's private storage.

## 📦 Supported types

| Category | Types |
| --- | --- |
| 2D geometry | `Point` · `Vector` · `Size` · `Rect` · `Int32Rect` · `Thickness` · `CornerRadius` |
| Layout | `GridLength` |
| 3D | `Point3D` · `Vector3D` · `Quaternion` · `Size3D` · `Rect3D` · `Matrix3D` |
| Transforms & color | `Matrix` · `Color` |

## 🚀 Quick start

### Call a codec directly

```csharp
using LuminPack.Wpf;

LuminWpf.Register(); // Initialize once before concurrent serialization.
var value = new System.Windows.Point(1.25, 2.25);
byte[] bytes = LuminWpf.PointCodec.Serialize(value);
var restored = LuminWpf.PointCodec.Deserialize(bytes);
```

Direct codec calls need no registration.

### Use it inside a generated type

For a field or collection element of an ordinary generated DTO, opt in explicitly with the existing Custom mechanism:

```csharp
using LuminPack.Attribute;
using LuminPack.Platforms;

[LuminPackable]
public partial class Snapshot
{
    public LuminPackValue<System.Windows.Point> Position;
}
```

- `LuminPackValue<T>` converts implicitly to and from the platform value, and adds no type identifier or object frame.
- Call `LuminWpf.Register()` before generated entries use it.
- JSON callbacks for these wrappers reject the call explicitly — the platform modules are binary-only.

### Empty geometry and color

Empty geometry is written as a marker plus the complete fixed scalar payload. `Color` uses `ScA`/`ScR`/`ScG`/`ScB`; profile-backed `ColorContext` values are rejected rather than silently losing their external profile.

## ✅ Guarantees

- **Validated reads** — every fixed reader checks its complete range and builds a candidate before publishing the destination or the cursor. Complete-record convenience readers also reject trailing bytes.
- **Core scalar encoding** — scalar representation and byte order follow Core.
- **Core paths unchanged** — raw unmanaged APIs and ordinary unwrapped generated fields keep Core's original behavior; registration never rewrites their contracts.
- **Value records only** — no external object identity, reference cycles, native resources, UI controls, dispatchers, bindings or renderer state. Framework constructors keep their own domain constraints.

> [!WARNING]
> These public-component records are a schema of their own. Do not silently mix them with an existing raw/native-layout record of the same type.

## 🏭 Code generation

`Codecs.json` owns the reviewed component order. Regenerate the deterministic scalar source with `python src/adapters/LuminPack.Platforms/CodeGen~/generate_codecs.py`, or check it with `--verify`. The generator neither inspects nor modifies Core; module-specific records stay in focused partial files.

## 🔨 Building

Build Core first, then build this optional project against an existing **net8.0** Core assembly:

```powershell
dotnet build src/adapters/LuminPack.Wpf/LuminPack.Wpf.csproj -c Release `
  -p:LuminPackCorePath="C:/Artifacts/LuminPack.Core.dll"
```

The project uses a read-only assembly reference and never builds Core or its generator. Core references neither this module nor the shared adapter, and these source projects are not published as NuGet packages.

See the [shared platform adapter](../LuminPack.Platforms/README.md) for focused verification and supported boundaries.
