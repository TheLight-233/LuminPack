# Next generator

[Chinese](generator-next.cn.md)

`src/generators/LuminPack.Generator.Next` is the model-based generator bundled in the `LuminPack` NuGet package. The benchmark and runtime test projects select it with `-p:LuminPackGenerator=Next` and retain a legacy selection for source comparisons.

To test NuGet installation, [build a candidate](releasing.md#build-a-candidate-locally) and install `LuminPack` from the local feed. The package loads Next automatically. The candidate validation runs `.github/scripts/verify-next-package.ps1` to exercise compiler interception, IL rewriting and registered fallback.

## Compiler hosts

NuGet loads the incremental build for Roslyn 4.3 and later by default. For a C# 9 host with Roslyn 3.8 through 4.2 and the `netstandard2.1` runtime, explicitly select the classic build in `tools/roslyn3.8/`. [Unity installation](unity.md#unity) covers manual import.

To build the classic analyzer from source, run `dotnet build src/generators/LuminPack.Generator.Next/Roslyn38 -c Release`. The DLL is under `Roslyn38/bin/Release/netstandard2.0/`. The analyzer project defines `LUMINPACK_ROSLYN_38` when compiling Next. Consumers do not define it.

Roslyn 3.8 runs `ISourceGenerator` once per compilation. Next adds its fixed facade declarations to a temporary compilation to bind calls, then uses the same model analysis, operation selection and rendering as the incremental build. Classic file hints double underscores and encode generic arity with an underscore because the host rejects backticks. These names have no effect on wire data.

## Output layout

The analyzer uses `LuminPack.SourceGenerator.dll` so IDE hosts can load it alongside the legacy `LuminPack.Generator.dll` in the same solution. Its entry type is `LuminPack.SourceGenerator.LuminPackSourceGenerator`. One incremental generator shares analysis across three output directories on Roslyn 4.6 and later:

| Directory | Contents |
| --- | --- |
| `LuminPack.SourceGenerator.LuminPackSourceGenerator` | Binary facade, payload algorithms, Union dispatch and intercepted entries. |
| `LuminPack.SourceGenerator.LuminPackJsonGenerator` | JSON facade, payload algorithms and JSON Union dispatch. |
| `LuminPack.SourceGenerator.LuminPackFormatterGenerator` | Shared framework formatters, compiled profiles and registration support. |

Older Roslyn hosts use flat names with the same category prefixes, such as `LuminPack.SourceGenerator.LuminPackJsonGenerator.LuminPackGen.Model.g.cs`. Rider can list all three families of files directly under the single generator node. To inspect the directories on disk, build the consuming project with `dotnet build -p:EmitCompilerGeneratedFiles=true` and open the Next generator's output under `obj/<configuration>/<targetframework>/generated`.

Filenames follow the established generator's `LuminPackGen.<Namespace>.<Name>.g.cs` convention. Generic arguments become their declaration's arity. Built-in scalars share `LuminPackGen.System.g.cs`, arrays share `LuminPackGen.Array.g.cs`, and closed constructions of a framework generic definition share one file.

Closed document calls with a common boundary share a generic entry. The entry binds a stateless binary or JSON reader or writer through the formatter interface. The closed formatter supplies the implementation. Next reuses an existing interface method when it calls the exact root and emits a missing method on the same partial struct. A separate binding handles conflicting semantics, such as consuming the first JSON token or reading into an existing object slot. Specialized exact-size and raw writers retain their direct entries.

Core algorithms precede necessary adapters. Empty generated extension containers and their empty namespace fragments are omitted. File-local aliases identify static writer and reader owners. JSON operations have a `Json` suffix. Pure generated forwarding methods, including `WritePolymorphismValue` and `DeserializeUnion`, are removed after their callers are redirected. Compiler interception and typed delegate adapters retain their required signatures. Generated implementation names are not application entry points.

Closed calls to `LuminPackSerializer` bind directly to the generated static roots. The compiler or installed IL postprocessor uses one interceptor per observed payload and facade signature, with a shared interceptor for explicit profiles of that signature. A document interceptor also owns its input checks, buffering and state lifetime. The public facade carries the generated XML documentation.

A source generic method whose serializer call uses an open payload type runs its original body. With registration enabled, the facade still initializes on first use and publishes any local Custom formatters and closed Union tag reservations. In assemblies without those actions, the first generic fallback lookup builds its private table of closed formatter operations and initializes any Core built-in table it needs. This covers discovered collection types such as `Dictionary<int, string>` and Core's scalar and string formatters. Explicit registrations take precedence. Types or operations outside the generated set still need explicit registration. Use both type arguments to select an explicit profile.

Next normally shares the binary code for ordinary records and Union payloads through Core's stateless `LuminPackObjectFraming` and `LuminPackPayloadFraming` type arguments. For Unity targets without .NET 8 support, Next emits separate methods from the same field operations because IL2CPP can leave the framing type comparisons in the object loop. Both forms preserve the respective null markers, headers, reservations, checked reads and publication boundaries. Wrappers that copy reader or writer state remain separate where failures must preserve the caller's cursor.

On the same Unity targets, the binary `List<string>` writer checks the compiled profile once per closed type. For a short list with a built-in UTF-16 length profile, it checks each string’s raw size against the remaining space before writing the record. When a record might require growth, the span writer takes over from that element. Larger lists and other profiles use the span writer for the entire list.

In Unity, binary writers that combine text with bulk storage fields decide once per closed profile whether to reserve space for those fields together. Ordinary objects and Union payloads share that decision. The writer still reads field values and evaluates custom options for each record.

Unity's generic fallback checks explicit registrations on every call. The consuming assembly stores its generated delegates in a fixed table. After that table is available, each closed payload and profile pair resolves its index once. Later calls read the selected operation from the same table. Payloads absent from the table still consult Core's built-in formatters when available.

Next writes up to 32 Union cases through an exact type comparison chain to concrete payload writers, including generic cases. In Unity projects, every case uses an `is Case` type pattern instead of `GetType() == typeof(Case)`, with derived cases ordered before their bases (so non-sealed cases also match derived subtypes), avoiding IL2CPP's non-inlined type lookups. Larger Unions pass the compiled options through virtual slots and retain the generic case cache. Binary readers use a checked four-byte type-name hash and a case switch.

Binary and JSON Union readers reuse a class instance only when its runtime type exactly matches the selected case. In Unity, a successful `as Case` cast proves this for a sealed class. An unsealed class still requires an exact type check, even when the Union lists no derived cases. This prevents the reader from reusing an instance of an unlisted subtype.

On Unity targets with span cursors, Next reads a binary Union tag from a checked four-byte window and advances from the captured address. A standalone tag write reserves four bytes before capturing its destination, so buffer growth cannot invalidate the address. Both operations publish the cursor before dispatch. Fixed field runs also reuse the captured address after checking their full width.

## Owner structs and shared generic formatters

Generated formatter owners are field-free `readonly` structs with static operations. Core declares one interface per operation: `ILuminPackWriter<T>`, `ILuminPackReader<T>`, `ILuminPackJsonWriter<T>` and `ILuminPackJsonReader<T>`. Their members are instance members on every target, and shared code calls them as `default(TFormatter).Write<TOptions>(...)`. The call binds to the exact owner of each instantiation without boxing or dispatch, and the empty receiver disappears once the forwarder is inlined. Static abstract members are not used: NativeAOT cannot compile static virtual calls in generic code shared over reference-type elements.

Closed instantiations of every registered sequence and keyed family (for example `List<T>`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, `SortedSet<T>`, `ImmutableArray<T>`, `IList<T>`, `Dictionary<TKey, TValue>`, `SortedDictionary<TKey, TValue>`, `ConcurrentDictionary<TKey, TValue>`) and arrays share one generic owner per family, array rank and element-category combination. A raw element uses the family's scalar template and any other element its general element template, as the closed publisher does. Each argument is classified:

| Category | Rule | Generic form |
| --- | --- | --- |
| Unmanaged | The closed owner copies its storage (raw scalars, plain unmanaged structs, `Native` layouts) | Type parameter with `unmanaged`; JSON operations add a strategy parameter |
| String | `string` | Stays literal; the string kernel is unchanged |
| Element | Any other non-polymorphic element with its own formatter, including `Tagged` and `Packed` structs and arrays | Type parameter and a `struct` strategy parameter implemented by the element owner |

`Dictionary<int, int>` and `Dictionary<long, double>` share `DictionaryOfUnmanagedAndUnmanagedFormatter<TKey, TValue, ...>`, `Dictionary<int, string>` uses `DictionaryOfUnmanagedAndStringFormatter<TKey, ...>`, and `Dictionary<string, SimpleClass>` uses `DictionaryOfStringAndElementFormatter<TValue, TValueFormatter>`. Nested collections are elements: `Dictionary<int, List<string>>` passes the `List<string>` owner as its strategy.

A collection owns only its container structure; the element's layout and encoding stay in the element's own owner:

- A `Tagged` or `Packed` element of a contiguous collection keeps its block transfer. Core's `ILuminPackBlockWriter<T>` and `ILuminPackBlockReader<T>` expose the block width, validation, write and read, and the element owner implements them with the closed transfer: the layout descriptors, the vectorized prefix and the scalar tail. `List<TagA>` and `TagB[]` therefore share `ListOfLayoutFormatter<T, TFormatter>` and `ArrayOfLayoutFormatter<T, TFormatter>`. A template that spells a layout's packed width keeps it in the shared render, so different widths get different shared owners.
- A nested array is an element whose strategy is the inner array's owner, which is itself shared. `int[][]` and `long[][]` share `ArrayOfElement2Formatter<T, TFormatter, TCompressedFormatter>`. The compressed roots of an array or list of arrays call a second strategy, `IntArrayCompressedFormatter`, which forwards to the inner array's compressed entries.
- A rectangular array shares the row-major template of its rank: `int[,]` and `long[,]` use `Array2DOfUnmanagedFormatter<T, TFormatter>`, and `SimpleClass[,,]` uses `Array3DOfElementFormatter<T, TFormatter>`. Raw blocks, layout blocks and element loops keep their closed rules.

Union, interface, `object`, Boolean and nullable elements keep their specialized closed owners, so polymorphic dispatch and Boolean validation are unchanged. Laid-out elements are shared only when Core declares the block interfaces.

The generic owner is rendered by the family's own template with placeholder type names, so its algorithm is the closed algorithm. Closed owners share it only when their placeholder renders and operation sets are identical; differing renders receive numbered names. A closed owner keeps its state extensions, and its roots become forwarders that publication resolves to a file alias such as `using DictionaryOfIntAndIntWriter = ...DictionaryOfUnmanagedAndUnmanagedFormatter<int, int, IntFormatter, IntFormatter>;`. Call sites keep their spelling. Strategy members, published in `LuminPackGen.FormatterStrategies.g.cs`, make exactly the element call the closed owner made. Owners whose entries or extensions need roots the shared owner lacks and families that forward to another closed owner, such as `IDictionary<TKey, TValue>`, stay closed. A shape used by only one closed owner also stays closed.

Every root of a shared owner is `NoInlining`. One call into a collection keeps the caller's inline budget for the element calls inside its loop; an inlined collection root would copy the loop into each parent and leave the element calls uninlined. Strategy forwarders and payload record writes remain inlining candidates.

For local binary Unions with checked fixed-case blocks or a small set of class readers, a reused list reads its slots in one outlined loop. The loop initializes an isolated reader once and publishes each successful element before starting the next. A checked fixed block only publishes its cursor, even when other cases have variable payloads. Registered and variable readers publish the full state. A dense dictionary with the default comparer can traverse matching keys and exact fixed-case objects in storage order. It checks the key and discriminator without consuming either, proves the destination field layout, and checks the full payload before copying it. The first mismatch resumes the existing slot refill at the same key.

A dense dictionary with raw keys and local fixed Union values can use the same cursor writers as a fixed Union sequence. The writer first proves that the count header and every pair fit in the current window, using the widest tagged case for each value. It keeps a local cursor through the loop and publishes it once after checking for dictionary mutations. An unknown type ends the prefix before its key. The ordinary loop resumes there with a copy of the writer state so a registered formatter can observe the prefix and grow the buffer. Short windows, oversized cases and sparse storage retain their existing paths.

## Importing referenced payloads

Use `[assembly: LuminPackable(typeof(Box<>))]` in the consuming assembly to generate owners for closed `Box<T>` constructions reached by serializer calls or members. Use `typeof(Box<int>)` to select one construction. Marked records inherit the consuming assembly's options and apply their own type and member options. Reference metadata that omits required automatic-property storage reports `LuminPack112`. Reference the implementation assembly when the generated owner needs that storage.

An imported marker whose constructor is unavailable reports `LuminPack113`. Recompile the declaring assembly with the current LuminPack attributes so the generator can recover the type's selected format.

Imported storage names must be representable as C# identifiers. The generator reports `LuminPack125` when a marked type has storage it cannot name.

For a marked generic Union defined in a Next-generated library with explicitly declared closed cases, the consumer uses the same canonical hashes and dispatch tier as the defining assembly. Both open and exact root markers work for these Unions.

An annotated reference member with `[LuminPackableObject]` uses its complete generated or registered formatter. An interface
member can use a manually registered formatter even when the interface has no `[LuminPackable]` declaration.

## Registering external Union cases

Register through the serializer:

```csharp
LuminPackSerializer.Register<IMessage, ExternalMessage>(
    77, WriteMessage, ReadMessage, WriteMessageJson, ReadMessageJson);
```

The binary writer takes `ref LuminPackWriter, ref IMessage`; the binary reader takes `ref LuminPackReader, ref IMessage`. JSON delegates use the corresponding JSON state. All four operations are required. Writers publish the complete Union tag/envelope; readers consume the case payload at the existing dispatch boundary.

The member must implement or derive from the root. Tags must fit in `UInt16`; generated tags, duplicate tags and duplicate member registrations are rejected. Core's hidden `LuminPackUnionFormatter<TUnion>` owns the shared table and generated tag reservations, so roots no longer publish individual registration APIs. Ordinary custom formatter registration continues to use the existing typed `LuminPackSerializer.Register<T>` overloads.

## Incremental behavior and verification

Declarations use Roslyn's attribute-indexed incremental provider. Assembly settings and bound serializer calls enter as separate value-compared inputs. Driver-owned snapshots retain compiler-free model facts, declarations and final files; an unchanged document reuses its parsed method references and exact operation dependencies. The publication pass consumes source-writer declaration offsets instead of creating a second compilation or binding generated code.

Transient source construction uses exclusive, bounded array-pool leases. Span operations fill and copy validated character ranges; statement alignment also rents its temporary integer table. Success, failure and cancellation dispose the leases. Oversized buffers are not retained in the pool, and published strings own their character storage. The final strings, normalized models and Roslyn syntax still allocate; the generator is not allocation-free. Publication hot loops use explicit iteration instead of LINQ pipelines.

```text
dotnet run --project src/generators/LuminPack.Generator.Next/benchmarks/GeneratorBenchmarks -c Release -- --verify-publication
dotnet run --project src/generators/LuminPack.Generator.Next/benchmarks/GeneratorBenchmarks -c Release -- --types 256 --runs 9 --warmups 8 --old-dll <reference-generator.dll> --old-mode off
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --verify-roundtrip
dotnet run --project benchmarks/LuminPack.Benchmark -c Release -- --verify-fixtures
```

The reference DLL can be an earlier Next build or the legacy generator. A comparison warms both generators, alternates their execution order and prints every timing sample alongside the median, full range and median allocations. Use --reference-first to reverse the initial order. Use --verify-equivalence with a frozen build of the same output architecture to compare filenames, source text and diagnostics after full generation, comment/member edits, deletion and restoration. Compare complete generation and both incremental edits, generated text, allocations, wire fixtures and runtime measurements. Source reduction alone does not establish runtime or generator performance.
