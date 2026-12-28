# LuminPack

Source-generated binary and JSON serializer for C#: .NET (`netstandard2.1`, `net8.0` to `net11.0`), Unity (Mono,
IL2CPP, Burst) and NativeAOT. The `LuminPack` NuGet candidate bundles Core, the Next generator, CodeFixes and the IL
postprocessor. Platform adapters are source projects. Version 2.0 is in development on the `refactor` branch (NuGet's
`LuminPack` 1.x is the previous generation). Code, comments, XML docs, diagnostics, tests, commits and maintenance
documents are English; README files and `*.cn.md` editions are the exception.

This file is the instruction set for coding agents (the open `AGENTS.md` convention). Human contributors start with
[CONTRIBUTING.md](CONTRIBUTING.md); both describe the same rules.

## Commands

```bash
dotnet build LuminPack.sln -c Release                                                       # needs the .NET 11 SDK from global.json
dotnet run --project tools/LuminPack.RepositoryChecks -c Release -- .                        # source standards
dotnet run --project tests/LuminPack.Tests.Codegen -c Release -- --verify-<area>             # generated-code contracts, one area
dotnet run --project tests/LuminPack.Tests.Generator -c Release -- --verify-incremental      # generator pipeline and caching
dotnet test tests/LuminPack.Tests -c Release -f net10.0 --filter "FullyQualifiedName~<Test>" # runtime tests, focused
dotnet test tests/LuminPack.Tests -c Release -f net10.0 -p:LuminPackTestArea=Safety          # a test area (Safety, Simd, Hooks)
dotnet run --project tests/LuminPack.Tests.Aot -c Release -- --wire verify tests/LuminPack.Tests.Aot/Fixtures
```

The complete check list, the benchmark commands and the chart scripts are in [CONTRIBUTING.md](CONTRIBUTING.md). The
test project compiles slowly: batch edits, pick one framework and a filter, test area or `--verify-<area>` selector,
and run the full suites only when the change needs them.

## Layout

```
src/core/       LuminPack.Core (runtime and NuGet package)
src/generators/ LuminPack.Generator (frozen legacy generator), LuminPack.Generator.Next (shipped generator),
                LuminPack.CodeFixes, LuminPack.ILPostProcessor (build task)
src/adapters/   LuminPack.Platforms (shared adapter code), the platform adapters (AspNetCore, Avalonia, Drawing,
                Maui, MonoGame, SkiaSharp, Wpf) and the JSON adapters (JsonAdapters, SystemTextJson,
                NewtonsoftJson, LitJson, ServiceStackText)
src/unity/      LuminPack.Unity, LuminPack.Burst
src/ports/      cpp (LuminPack.Cpp, LuminPack.Native), go, java, python, rust, typescript
tests/          runtime tests (LuminPack.Tests, with test areas), codegen and generator contracts, code fixes, AOT and
                wire fixtures, platform adapters, fuzzing, Unity projects
benchmarks/     LuminPack.Benchmark (BenchmarkDotNet suites), LuminPack.MatrixBenchmark (serialization matrix),
                make-charts.py and MatrixBenchmark/chart.py (README charts)
tools/          RepositoryChecks (source standards), performance probes, xjb tables
eng/            Versions.props, API compatibility suppressions, the Satori GC compiler runtime
docs/           user guides and contributor references; every page has an English and a Chinese edition
skills/         skills/luminpack, the public skill that teaches users' agents to write LuminPack code
.github/        workflows and their scripts (see docs/ci.md)
experiments/    untracked, isolated performance experiments; nothing here ships
.tmp/           untracked scratch output (logs, fixtures, downloaded CI artifacts)
```

## Read before changing code

| Read | Before |
| --- | --- |
| [Mechanism contract](docs/mechanism-contract.md) | any change to runtime code, the generators, generated code, optional modules or conditional targets. It is binding. |
| [Architecture](docs/architecture.md) | finding where something lives and how the pieces fit |
| [Next generator](docs/generator-next.md), [formatter contracts](docs/next-formatters.md), [migration status](docs/next-generator-prototype.md) | working in `src/generators/LuminPack.Generator.Next` |
| [Formatter porting](docs/generator-formatter-porting.md) | adding or porting a generator formatter family |
| [JSON name lookup](docs/json-name-lookup.md), [pooling](docs/pooling.md), [Burst hooks](docs/burst-hooks.md), [compression](docs/compression.md) | changing those subsystems |
| [CI](docs/ci.md), [fuzzing](docs/fuzzing.md), [releasing](docs/releasing.md) | changing workflows, the fuzz harness or packaging |

## Mechanism rules

### Managed C# memory access

- Use `LuminPackReader.Read<T>(ref source)` and `LuminPackWriter.Write(ref destination, value)` for scalar binary I/O. Do not call the read or write methods of `BinaryPrimitives`. Validate the entire window or reserve the destination first. Preserve explicit byte order with `LuminPackEndian` or byte reversal.
- Use `Unsafe.SizeOf<IntPtr>()` for native width. Prefer a managed `ref` plus `Unsafe.Add` over direct array and span indexing in validated loops. Keep checked indexing when it supplies a required bounds check. Never let a reference outlive its storage.
- Maintained C# and generated C# must compile without pointer syntax, `fixed` or `unsafe` contexts. Only native ABI boundaries (including Burst projections and their interop tests) and intrinsics that require pointers may use them. Isolate those operations and keep the rest of the code on managed references.

### Implementation constraints

1. **Keep every established mechanism.** Local + As storage views, virtual Union dispatch and its cached generic
   slots, version-tolerant descriptor tables and scoped schema registration, reference tracking, raw unmanaged paths and
   `StructLayout`, constructor/pool/reuse behavior, callbacks, specialized formatters, registration through typed
   delegates, compiled options and state ownership. A faster design needs an isolated experiment in `experiments/` with
   same-run reference ratios, allocations and IL/native evidence, and the owner's explicit approval of that concrete
   proposal. A performance goal is not approval.
2. **Reader checks stay on in Release.** `EnsureReadable` and its callers (`Advance`, fixed storage batches, Union
   framing) run in Debug and Release. Generated cursor arithmetic keeps its check before moving the cursor. Collection,
   string and bulk-payload checks stay. Fixed Writer stores and address-only raw kernels keep their separate unchecked
   contracts.
3. **32-bit fixed access.** Only individual unmanaged values of at most four bytes may use typed unaligned access on
   32-bit; larger values and field batches use `LuminPackMarshal.CopyBlockUnaligned` and packed views (IL2CPP).
   Adjacent-field bulk copies need real field-address proofs, exclude volatile fields and keep a field-wise fallback.
   Only `LuminPackMarshal.CopyBlockUnaligned` calls `Unsafe.CopyBlockUnaligned`.
4. **SIMD.** Review scalar, 128/256/512-bit and ARM64 paths; guard by exact ISA features; keep bounded tails and a
   portable fallback; never touch memory outside a validated range. Unavailable hardware needs CI execution.
5. **Wire bytes are a contract.** Names, member order, enum values, null markers, string modes, framing and storage
   views reach persisted data. A wire change needs explicit approval and updated wire fixtures.
6. **Don't remove** storage placeholders or externally usable or generated members based only on call-site searches.
7. **Next generator only.** Generator changes go only to `src/generators/LuminPack.Generator.Next`. The legacy generator
   (`src/generators/LuminPack.Generator`) is frozen and no longer maintained: do not modify it, mirror Next changes into it, or keep
   its parity tests current.

### StructLayout

- **Tagged is the default.** It keeps contiguous unmanaged storage fast across platforms. A block proven to have one
  layout uses headerless native bytes. A multi-model block writes its verified local layout tag and copies its native
  bytes. A reader with the same verified layout copies the block. A reader with a different layout converts it using
  SIMD where supported, with bounded scalar tails and fallback. If the writer cannot match a modeled layout, it uses the
  canonical model. Only multi-model collection blocks use layout tags. Individual multi-model Tagged values write their
  fields in packed order. Single-model Tagged values copy their native bytes. Preserve existing tag meanings when adding
  a model.
- **Packed** gives supported values a portable, padding-free representation in storage declaration order. Apply the
  packed contract recursively through enclosing structs, framework key/value pairs and value tuples. Structs explicitly
  declared `Native` keep their own storage boundary. Packed block copies require a proof that the actual bytes already
  match packed order and width.
- **Native** transfers the entire host representation, including padding, for callers that can guarantee identical layouts
  at both ends. Native blocks use neither a layout tag nor layout conversion.
- Honor type-owned layout declarations. A value that cannot declare `LuminPackOption` on the type, such as a framework or
  external non-LuminPackable type without a LuminPack contract, uses the consuming project's assembly
  `LuminPackOption(StructLayout = ...)`. The project defaults to `Tagged` when the option is omitted.
- Check actual field offsets and strides, malformed input, overlapping reused storage, and both directions of cross-layout
  reads when changing layout handling. Preserve container framing and update exact wire fixtures for approved byte changes.

## Evidence

- **Performance** is LuminPack's time divided by the reference library's, on the same machine, fixture, runtime,
  options and run, with repeated samples, dispersion and allocations. One isolated figure proves nothing; local
  machines are noisy. Published numbers (README charts, docs) come only from CI runs.
- **Reports are honest**: say what ran, what failed and what was not verified.
- Keep scratch output, downloaded artifacts and throwaway probes under `.tmp`.

## Documentation

- README is the cover page; feature documentation lives in `docs`. No release notes, version histories, migration
  notices or experiment reports in README or `docs`.
- Every README, CONTRIBUTING and `docs` page has an English `name.md` and a Chinese `name.cn.md`; update both. Chinese
  editions live under `docs`: root-page translations directly in `docs`, module README translations in
  `docs/modules/<module>.cn.md`. English documents keep their locations. This file is English only.
- When public usage changes, update the guides (both editions) and `skills/luminpack`.

## Commits

- **Commit completed work by default.** After a feature or fix and its relevant verification, commit the task's
  changes without asking. Keep unrelated or unfinished changes (including another agent's uncommitted work) out.
  Ask before pushing unless the owner already authorized that push. Tags and published-history rewrites need explicit
  authorization; an authorized rewrite uses `--force-with-lease` with an explicit expected revision.
- **Messages** follow `type(scope): description` with a lowercase type and scope and an English imperative
  description. Types: `feat`, `fix`, `perf` (never `pref`), `refactor`, `test`, `docs`, `ci`, `build`, `chore`; the
  scope is the component (`core`, `generator`, `benchmarks`, `unity`, `burst`, `repo`, ...). Every commit has a
  substantive English body explaining why, what changed, and the validation and its results, including limitations
  and unverified items. Keep independent changes in separate commits. Details: [CONTRIBUTING.md](CONTRIBUTING.md#commit-conventions).
- **Identity.** Commits made for the owner use `TheLight-233 <2802799687@qq.com>` as both author and committer, with
  no `Co-Authored-By` or other AI attribution. Agent hosts may inject `GIT_COMMITTER_NAME`/`GIT_COMMITTER_EMAIL`,
  which override Git config, so set all four variables on the commit itself and check the result:

  ```bash
  GIT_AUTHOR_NAME=TheLight-233 GIT_AUTHOR_EMAIL=2802799687@qq.com \
  GIT_COMMITTER_NAME=TheLight-233 GIT_COMMITTER_EMAIL=2802799687@qq.com git commit
  git log -1 --format='%an <%ae> | %cn <%ce>'
  ```

## Working with the owner

- The owner writes in Chinese: reply in Chinese. Everything committed stays English except README files and
  `*.cn.md` editions.
- Decide what clearly follows these rules without asking; ask only what is the owner's call (a mechanism or wire
  change, a public API removal, spending CI time on benchmarks).
