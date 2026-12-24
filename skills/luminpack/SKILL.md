---
name: luminpack
description: Write code using LuminPack Binary and JSON on .NET, Unity, C++, Java, Go, and TypeScript. Covers [LuminPackable] models, the generated LuminPackSerializer API, cross-language contracts, ref reuse, Unions, version tolerance, reference tracking, compile-time profiles, layouts, Custom formatters, and registration.
---

# Using LuminPack

The .NET source generator creates Binary and JSON formatters at compile time. It targets `netstandard2.1` (Unity Mono/IL2CPP) and .NET 8 to .NET 11, and works under NativeAOT. Export the generated wire contract to use the same models from C++, Java, Go, or TypeScript.

This skill is about using the library. It does not describe how to maintain the LuminPack repository.

For raw LZAV format-4 blocks in C#, use `LuminCompressor.Lzav` and keep the exact original byte count separately. The default codec and compressed members use LUM2. See [compression](../../docs/compression.md).

For standalone C++ LUM2 frames, use `luminpack::compression` with non-overlapping caller-owned spans. Allocate with `max_compressed_size` or `decompressed_size` before calling `compress` or `decompress`.

Enable `LuminPackExportContract` in the Next model build. Run `LuminPack.Codegen export` on the assembly and `LuminPack.Codegen generate --language <cpp|java|go|typescript>` on the resulting manifest. Java and the dynamic Go API use records keyed by .NET member name. For eligible closed Go records, prefer the generated concrete model and its Binary or UTF-8 JSON encode/decode functions. Use the schema loader for tracked, versioned or Custom contracts. TypeScript emits model types and uses `bigint` for 64-bit integers. Use `LuminPack.Codegen project` for a runtime-loadable JSON contract in Java, Go, or TypeScript. Match the Binary profile and JSON encoding across endpoints. [Cross-language contracts](../../docs/portable-runtime.md)

For eligible acyclic UTF-16 Length records, project the root with `LuminPack.Codegen project`. Run `tools/portable-direct/generate.py rust` for Rust structs and enums or `tools/portable-direct/build_python.py` for a compiled CPython dict/list codec. Use `serialize` and `deserialize` on the generated root module. Java and TypeScript use the same operation names on their generated class or module. In Go use `SerializeMessage` and `DeserializeMessage` for the Message root. C++ can infer an eligible generated model for `luminpack::serialize(value)`; select the root namespace for scalar and container types and pass an output span for Custom or RTTI Union callbacks. For tracked, versioned, Custom, recursive or runtime-registered contracts, build a shared model library per root with CMake in `src/ports/cpp/LuminPack.Native` using `LUMINPACK_MANIFEST` and `LUMINPACK_ROOT`. Load it through `Codec`, decode once and reuse an output buffer. Supply Custom bindings as a C++ header. Both ports also read and write ordinary binary int32 and float32 Array/List roots directly.

Use matching Codegen and runtime versions for generated Go and TypeScript bindings. The loaders automatically bind fixed-offset binary operations for matching raw structs containing only Int32 and Single members.

Portable JSON writers use the C# number format for supported scalar types, including XJB conversion for `float` and `double`. Custom JSON callbacks own the text they emit.

For a TypeScript fixed-width numeric array or List, pass the matching TypedArray to use a checked Binary block copy on little-endian platforms. For example, write a C# `int[]` field using `Int32Array`. The usual array representation remains available. [TypeScript runtime](../../src/ports/typescript/LuminPack.TypeScript/README.md)

For C++ interoperability, include the public runtime header and link the CMake target. Generate supported codecs from the shared contract or compose a codec matching the exported member order and profiles. Nullable primitives and enums map to `std::optional`. Bind the exact Version width or CLR storage model when the wire uses padding or a contiguous block. Use document entry points to share Version schema registrations across nested codecs. For JSON, select UTF-8 or UTF-16 at the document entry and bind properties using the exported names. [C++ runtime](../../src/ports/cpp/LuminPack.Cpp/README.md)

Use a fresh export and generated C++ header to read archived Version revision-1 Binary records. The reader validates complete legacy names and type contracts. Re-encoding sends the decoded value in the current Version format.

Match a C# built-in Binary operation profile with `--binary-profile`, for example `--binary-profile utf8-length` for `LuminPackUtf8LengthOptions`. Member and type declarations retain precedence. Explicitly profiled C++ roots use a namespace suffix such as `_binary_utf8_length`. JSON keeps its own document settings.

Use a newly generated root's `read_root_binary` to apply the managed `RequireCompleteBinaryInput` policy, its input limits, and its graph ownership when required.

Generate a modeled closed generic root with its exact manifest `id` in quotes, for example `'Example.Box<string>'`. A concrete C# serialization call can reach that type directly or through a container.

Ordinary recursive C++ records own each recursive node with `std::unique_ptr`, including List and Dictionary elements. A tracked object or ordinary RTTI Union case can own an ordinary recursive subtree through a field. The subtree can refer to acyclic tracked descendants owned by the graph document. Use the generated root codec to apply the supported recursion context and the declared Default Binary depth.

Use `generate --language cpp --rtti` to project Next's exact and virtual Union dispatch tiers. Exact writers compare concrete RTTI types. Virtual writers call a generated slot for the active Binary profile or JSON encoding and share compile-time hashes for closed generic cases. Readers switch on the C# wire hash. A Union with all ordinary direct cases uses `std::unique_ptr`. A Union with a direct tracked case uses pointers borrowed from the reference graph for all cases.

For an RTTI Union exported with registration enabled, register an application case derived from `root_binary::registry::base_type` using `root_binary::registry::register_case<Case, Binding>(tag)`. Supply Binary and JSON payload readers and tagged writers. The Binary codec writes the escape hash, then the binding writes the tag with `write_registered_union_tag<root_binary::registry::wide_tags>` and its payload. The JSON binding writes the numeric `$type` and application payload in the `$value` envelope. Match the C# runtime registration's tag and wire representation.

Model a self-referential List as a nested list, or as a record with a `$value` list when tracking references. Generated C++ nodes expose `items` and borrow tracked pointers from the graph document.

For standalone primitive Array, List, and Dictionary roots with nullable elements or values, include a closed serializer call for the exact collection in the contract-exporting assembly. Regenerate the manifest and bindings to pick up its physical nullable layout. Derived List records with `IncludeCollectionBase` expose their elements as `$items` (`collection_items` in generated C++).

Pass generated `root_binary_limits` or `root_json_options` to the corresponding C++ document reader to enforce the root's declared `MaxInputBytes` before decoding.

If a generated C++ root sets `root_requires_reference_graph`, use `read_binary_reference_document` or `read_reference_json_document` and retain the returned document while using its borrowed tracked pointers. Pass `root_binary_reference_depth` for Binary reads. Use the matching reference write entry for each independent document.

Generated rectangular arrays carry rank-sized lengths and lower bounds plus a row-major vector. Match the vector size to the shape. Use zero lower bounds for Binary. JSON uses nested rows, retaining shape metadata for nonzero bounds and empty shapes that cannot be expanded losslessly in a single document.

For an exported C# Custom registration, bind the application-owned Binary payload and supply matching JSON callbacks if the automatic registration exposes JSON. Its JSON profile is UTF-16. In C++, define `luminpack::custom_binding<u"Namespace.Type">` before the generated header. Registered Union case callbacks separately support the selected JSON encoding and use app tags outside the generated case reservations.

Use `json_record_member` for named C++ DTO properties. The stock reader and writer share the `constexpr` heads of ordinary ASCII names and keep the name parser available for aliases and reordered fields. C++ codegen selects a length or seed-zero XXH3 switch independently for UTF-8 and UTF-16 and checks complete names in both cases. Use a fresh Next export to enable its verified ordered Int32 runs in generated C++ codecs. Hand-written codecs use direct comparisons.

For C++ struct interchange, generate from Next's storage plan. Packed values and standalone values from multi-model Tagged contracts use the packed field order. Nonempty multi-model Tagged arrays and lists carry a layout tag. Match the target's C++ size and offsets to the exported CLR model before copying Native bytes, including padding.

Use `pair_codec` for .NET `KeyValuePair<TKey, TValue>` fields and dictionary values represented as `std::pair`. It writes the key and value in order, and JSON uses `{"Key":1,"Value":"one"}`. Generated pair arrays and lists use element-wise encoding, proven unpadded fixed-width storage, a matching Packed plan, or an exported multi-model Tagged plan for supported scalars. Tagged pair collections accept each exported tag and write the canonical model.

Use `tuple_codec` for supported .NET `ValueTuple` represented as `std::tuple`. JSON names the components `Item1` through `Item7`. Eight-argument tuples retain a nested eighth `Rest` component. Generated tuple collections use the exported layout proof.

For a proven padded headerless CLR pair or tuple, use its generated aggregate. The explicit padding fields preserve raw Binary bytes across copies. JSON uses the logical components.

Generated `Memory<T>`, `ReadOnlyMemory<T>`, and supported `ReadOnlySequence<T>` decode into owning vectors. Generated `ArraySegment<T>` and `ImmutableArray<T>` use optional vectors to preserve the difference between the default value and an empty collection.

Generated C++ native integers use `std::intptr_t` and `std::uintptr_t`. Binary requires matching native widths in .NET and C++ for both positional and Version records. JSON uses the default .NET 64-bit integer parse followed by conversion to the target native width.

Use `[LuminPackCompress]` on supported raw array or List fields in C# to generate their C++ Binary compression codecs. Forwarded jagged vectors use LUM2 for their raw leaves. C++ must reserve space for the count, frame length, and `compression::max_compressed_size` of the raw storage. JSON uses the normal collection codec.

Generated Native nullable slots require one exported CLR model that matches the target ABI's flag offset, payload offset and stride. Use the same layout at both endpoints, including when the process architectures differ.

Generated models do not require a runtime plan or formatter witness supplied by the caller. Operation plans are internal source-generator data; they do not add a runtime API or dispatch layer.

JSON property-name lookup is generated automatically: sparse length groups use exact comparisons, and dense groups use a shared seed-zero hash followed by exact comparison. Generated hash calls use `XxHash3.Hash64(ref byte, uint)` over a validated range, without pointers or pinning. Do not persist these internal hashes; rebuild generated consumers with the matching Core after an algorithm change. See [JSON name lookup](../../docs/json-name-lookup.md).

Internal binary writes can share named static member kernels while keeping their existing wire layout and member profiles. Selection is automatic; do not introduce a generation-mode setting, require `default(TPlan)`, or call these internal helpers from user code. Keep using `LuminPackSerializer` and the supported Writer/Reader APIs.

`LuminPackSourceGenerator` publishes the binary facade, shared support and each `[LuminPackable]` model's binary code. `LuminPackJsonGenerator` publishes the JSON facade and each model's JSON code. `LuminPackFormatterGenerator` publishes framework and closed generic formatters for both formats, dispatch and storage views. Files are named `LuminPackGen.<Namespace>.<Name>.g.cs`, with the generic arity in place of the arguments (``LuminPackGen.System.Collections.Generic.List`1.g.cs``). Built-in scalar formatters share `LuminPackGen.System.g.cs` and arrays share `LuminPackGen.Array.g.cs`. Applications and Unity predefined assemblies without friend access retain only the operations reached per payload and its dependencies. Libraries retain all four for their discovered model graphs. Import referenced models in the consumer with `[assembly: LuminPackable(typeof(ExternalModel))]`. Use `LuminPackGeneratorOptions` with `ForceGenerateSerialize`, `ForceGenerateDeserialize`, `ForceGenerateSerializeJson`, or `ForceGenerateDeserializeJson` to retain a module for every discovered payload when source calls cannot describe the requirement. Runtime-selected generic calls still use typed registration.

When a project explicitly selects the Next generator, its single incremental pipeline groups output under the legacy generator names for binary, JSON and formatters. Closed facade calls bind directly to static roots through interceptors. A source generic wrapper with an open payload can use built-in, Custom or emitted closed-type operations. The facade initializes Custom registrations on first use. Assemblies without Custom registrations or closed Union tag reservations can materialize their private lookup tables on the first fallback. Explicit registrations take precedence and cover opaque types or operations outside the generated set. Assembly markers select referenced payloads and can name open generic definitions or exact closed types. Imported generic Unions with explicitly declared closed cases write through the declaring assembly's compiled slots. Register additional Union cases through `LuminPackSerializer.Register<TUnion, TMember>(tag, Write, Read, WriteJson, ReadJson)`. Core's hidden `LuminPackUnionFormatter<TUnion>` owns the shared table; Next roots do not publish per-root Register methods. Continue using public serializer entry points rather than generated writer aliases or framing markers. See [Next generator](../../docs/generator-next.md).

For repository builds using Next, `-p:LuminPackReportGeneratorOutput=true -p:EmitCompilerGeneratedFiles=true` writes a comment-only output report with the final source size and selected operation counts. See [Next output accounting](../../docs/next-generator-prototype.md#output-accounting).

The `LuminPack` NuGet package loads the model-based `LuminPack.SourceGenerator.dll` analyzer automatically. Rider can show all generated files under one `LuminPack.SourceGenerator.LuminPackSourceGenerator` node. See [Next generator](../../docs/generator-next.md) for the installation check and output paths.

## Protobuf messages

To keep an existing proto3 endpoint, select `[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]` on each message. Use `[LuminPackOrder(1)]` for field 1 and keep all original numbers. Match `sint32` and `sint64` with `ProtobufEncoding = LuminPackProtobufEncoding.ZigZag` on the order attribute, and fixed-width integers with `LuminPackProtobufEncoding.Fixed`. Use nullable scalars for explicit presence. Pass exactly one message to the existing `Serialize` and `Deserialize` APIs. Preserve transport framing separately. For maps, set `ProtobufKeyEncoding` independently of the value encoding. To forward unknown fields, add one writable `LuminPackProtobufUnknownFields` member without an order to each class or struct that needs retention. Otherwise the reader skips them. Check the [field mappings and limits](../../docs/protobuf.md) before switching a model.

For [message-valued oneofs](../../docs/protobuf.md#message-valued-oneofs), use a Protobuf Union interface or stateless abstract class and concrete Protobuf classes. An unnumbered member emits the selected field directly. A numbered member wraps the choice as a message, including each repeated element. Automatic case numbers start at 1 in ordinal order of fully qualified names. Pin deployed numbers with `[LuminPackUnion(n, typeof(Case))]` on the root to avoid renumbering after model edits. For [scalar or mixed oneofs](../../docs/protobuf.md#scalar-and-mixed-oneofs), give each branch its own field number and the same `ProtobufOneOf = "body"` on the order attribute. Use nullable value types and null for inactive branches. Set at most one member per group. Selected default values are present on the wire.

For frequent Protobuf writes, reuse a `LuminBufferWriter` with `Serialize(value, output)`. Consume the borrowed bytes before calling `output.Reset()` for the next message. The `byte[]` overload allocates the returned array. A `ref` read can reuse unchanged strings, bytes and packed scalar storage. On .NET 8 and later it can also retain matching plain messages, repeated elements and maps in matching order. Unchanged children may remain shared with previous references. Use a fresh read when independent ownership matters. Changed fields and duplicate segments can allocate.

## Quick start

```csharp
using LuminPack;
using LuminPack.Attribute;

[LuminPackable]
public partial class Person
{
    public int Age { get; set; }
    public string Name { get; set; } = "";
}

byte[] bytes = LuminPackSerializer.Serialize(person);
Person copy = null!;
LuminPackSerializer.Deserialize(bytes, ref copy);          // reuses copy if it is not null
Person other = LuminPackSerializer.Deserialize<Person>(bytes);

string json = LuminPackSerializer.SerializeJson(person);
Person fromJson = LuminPackSerializer.DeserializeJson<Person>(json);
LuminPackSerializer.DeserializeJson(json, ref fromJson);  // reuses the existing JSON graph
```

On Windows x86, use the binary `Deserialize(bytes, ref value)` overload for standalone `float` or `double` values when the signaling NaN bit must be preserved across the call.

`LuminPackSerializer` is generated into the consuming assembly (namespace `LuminPack`). For 2.0, use the single `LuminPack` package or reference `src/core/LuminPack.Core` and `src/generators/LuminPack.Generator.Next` (as an analyzer) from source. See [Getting started](../../docs/getting-started.md#installation) for the package version and project references.

IDE quick actions are bundled in `LuminPack.Generator`, which comes automatically with `LuminPack`; no additional package is needed. They fix supported generator diagnostics such as missing packable markers, Union partial declarations, invalid attributes and accessibility. Constructor diagnostics offer an explicit choice; other mechanical fixes support Fix All. Review edits that change modifiers. See [IDE code fixes](../../docs/code-fixes.md) for supported IDs and loading requirements.

## Dynamic JSON

Use [the JSON DOM](../../docs/json-dom.md) for a variable subtree or an unknown schema. Keep fixed models on the generated typed path. Use `using var doc = LuminJsonDocument.Parse(input)` for reads. For UTF-8 memory that stays alive and unchanged until disposal, `ParseBorrowed` avoids copying. Use `TryGetStringUtf8` for a borrowed decoded span, even for escaped UTF-8 strings. Clone any element that escapes the document lifetime. For edits use `LuminJsonNode.Parse` or `element.ToNode()`.

For flat arrays of known numbers, use `element.EnumerateInt32Array()` or `element.EnumerateDoubleArray()` in a `foreach` loop. These iterators apply the scalar getter rules and share the element lifetime. For heterogeneous arrays, use `EnumerateArray()` with per-item `TryGet` calls.

For sequential UTF-8 messages use `using var parser = new LuminJsonParser();` and `var root = parser.ParseBorrowed(message);`. Use one parser per consumer. Finish reading and clone retained subtrees before the next call. A failed parse also invalidates earlier views and spans.

To replace a value on UTF-8 output use `root.WriteTo(output, new LuminJsonEdit(target, 17))`. Multiple edits must be disjoint and in document order. The original tree stays unchanged. Use `LuminJsonNode` when you need to insert or remove properties or array items.

For dynamic scalar values on elements or nodes, use the matching `TryGet` method, such as `TryGetInt64(out long id)`. Check `NumberKind` only if the JSON numeric category matters. Keep `ValueKind` for distinguishing a missing property from an explicit null.

Use `LuminJsonElement` as a generated JSON field to keep raw values, or `LuminJsonNode` for editable ones. With `using LuminPack;`, `element.Deserialize<T>()` binds the selected subtree through Next. DOM types have no binary format. Keep them out of binary contracts.

## Rules that matter

- In Next, declare class/interface Union roots with more than 32 generated cases, their cases and their containing types partial (LuminPack035). Smaller Unions use exact type comparisons; in Unity projects, every case uses an `is Case` type pattern ordered derived-first, so non-sealed cases also match derived subtypes. On .NET 11, mark a C# union declaration [LuminPackable]. Compiler Union structs keep their ordinal representation.
- The default `Default` mode is positional: members in declaration order (or `[LuminPackOrder]`), parents first, 0 to 249 members. Both ends need the same members in the same order. Removing, reordering or retyping members breaks old data; use `Version` for evolving schemas.
- `Version` matches members by case-sensitive name key and requires compatible type and width descriptors. It skips unknown members and defaults missing ones, including on reuse reads. Keep every previous name with `[LuminPackOldName("Old")]` in chronological order. Keys must be unique across the model and inherited members. `[LuminPackOrder]` is optional and only affects write order.
- An eligible generic `Version` class can read either exact revision 4/5 Binary contract when Next emits both the statically bound and registered open generic readers for the same closed type in the receiving assembly. Both writers keep their existing bytes, and revision 1 retains its original checks. See [generic Binary records](../../docs/versioning.md#generic-binary-records) for the eligibility limits.
- Use `[LuminPackOption(TrackReferences = true)]` on a concrete class for binary and JSON object identity and cycles. It works with both `Default` and `Version` and applies only to the annotated class. Convert stored slot-format data using its original reader. See [version tolerance and reference tracking](../../docs/versioning.md).
- Binary and JSON are separate protocols. Never mix their outputs.
- A .NET JSON `char` holds one UTF-16 code unit, including a single escaped surrogate. The empty string reads as U+0000. Use `string` for supplementary characters and longer text.
- For public JSON consumed by another library, supply an explicit DTO and typed mappings in both directions. Consult the [JSON compatibility guide](../../docs/json-compatibility.md) for the .NET, Java, C++, Go, JavaScript/TypeScript, Rust, and Python adapters. Use source-generated `JsonTypeInfo<TContract>` with System.Text.Json when the application uses NativeAOT.
- Enable only the public JSON adapter the application uses. In C++, include the adapter's specific header. In Go, use the optional `adapters/gojson` module for `goccy/go-json`.
- For Unity with C# 9 and `netstandard2.1`, import exactly one `LuminPack.SourceGenerator.dll` labelled `RoslynAnalyzer`. Check the bundled compiler version. Use `tools/roslyn3.8/` from the package on Roslyn 3.8 through 4.2 and `analyzers/dotnet/cs/` on 4.3 or newer. Both use the same IL postprocessor. The compatibility symbol is internal to the generator build.

- Optional Unity native-owner codecs remain binary-only. For precompiled `LuminPack.Unity` builds against Unity 6000.2 or later, pass `-p:DefineConstants=UNITY_6000_2_OR_NEWER` to enable public Span key APIs; Unity source integration supplies it automatically. Retained output and warmed scratch pools avoid temporary managed allocations for modern curve/gradient writes and reuse reads. Earlier engines still allocate key arrays for curve reads and gradient operations; pool misses can allocate on modern engines. See [Unity version limits](../../docs/unity.md#native-owner-scratch-and-unity-versions).
- Default strings are UTF-16 with length prefixes. Reader and writer must use the same options (attribute declarations or explicit profile).
- Use `[assembly: LuminPackOption(FramedGroupings = true)]` at both binary endpoints to round-trip `IGrouping` keys whose encoded first byte is `FF`, including groups in `ILookup`. The default preserves the key-first wire layout. JSON preserves null-key groups without this setting.
- Binary is little-endian. Raw unmanaged structs are copied with padding unless `StructLayout` says otherwise.
- With `Tagged` or `Packed`, `DateTimeOffset` uses 8 UTC tick bytes and 2 signed offset-minute bytes. This propagates through enclosing unmanaged structs. Avoid `Native` for timestamps shared between Unity and .NET.
- To detect snapshot changes, save the `ulong` from [`LuminPackSerializer.BinaryHash<Sample[]>(record)`](../../docs/options.md#binary-hash) and reuse the record buffer. Use the exact closed root and the same declared profile each time. Hashes skip padding but preserve field bits, entry order and reference identity. They can collide.
- Next class/interface Unions use 32-bit FNV-1a hashes of canonical case names. Binary writes four little-endian bytes and JSON writes the unsigned decimal hash as `$type`. Explicitly registered cases use numeric tags. WideTag controls their binary tag width. Names are part of both schemas. See [polymorphism](../../docs/polymorphism.md).
- There is **no runtime options object**. Options are `[LuminPackOption(...)]` declarations or an explicit payload and profile, such as `Serialize<Message, LuminPackUtf8LengthOptions>(value)`.
- `LuminBufferWriter` is an `IBufferWriter<byte>` over an `ArrayPool<byte>` rental. Writes append at its current cursor. Call `Reset()` between independent records to clear the written count, cursor, and both operation states while keeping capacity. Use `ResetWrittenCount()` to reset the count and cursor while preserving both operation states. Dispose a directly constructed writer or return a rented one to its pool. Borrowed spans expire on growth, storage release or pool return.
- Use an application-owned pool for model instances rented through `[LuminPackPoolRent]`. The generic `ObjectPool<T>` and its policy are internal to Core. See [pool ownership and retention](../../docs/pooling.md).
- On the modern interceptor backend, closed calls (`Serialize(value)`, `Serialize<T>`, `Deserialize<T>` and `<T, TOptions>`) bind existing concrete Roots. Safely relocatable static source wrappers can be specialized at closed calls. Opaque implementations, runtime-selected targets and unsupported wrappers use explicit/Custom registration; missing operations throw `LuminPackException`. No runtime Plan or reflection factory is introduced; only registered fallback retains delegates. Older Roslyn hosts and `LuminPackUseInterceptors=false` use the packaged IL postprocessor when `LuminPackUseIlRewriting` is enabled. Unity installs the shared rewriter through `Unity.LuminPack.CodeGen` and `LUMINPACK_IL_REWRITE` (see `docs/unity.md`); never add the define without the processor. With both integrations disabled, ordinary default calls retain concrete overloads and explicit profiles require registered fallback. IL rewriting runs before runtime/AOT, preserves portable symbols, validates exact stack types and requires the original key for signed assemblies. See [generation and fallback boundaries](../../docs/generation-modes.md#static-interception). Intercepted Roots retain declaration options; fallback document policies use assembly defaults or the explicit profile.
- `Register` APIs take typed delegates. Pass method groups directly (`Register<T>(Write, Read)`), without `&`, an `unsafe` block or `AllowUnsafeBlocks`. Registration is available unless explicitly disabled. Delegate registrations follow the payload type's lifetime; captured targets remain alive with that registration. Platform and Unity module registration follows the same rule; `PlatformRegistration.Add<T>(Write, Read, codec)` takes method groups without address-of operators.
- Do not use or regenerate `Sizeof` or `CalculateOffset`. Internal concrete `MeasureRecord` helpers only size supported direct allocating writes; there is no generic size fallback or registration slot.
- With built-in profiles, Next binary reads into an exact unobserved `ObservableCollection<T>` may reuse plain objects and their raw lists by position. Use a null target when earlier objects must stay unchanged.
- Next can keep matching strings in list-backed wrappers and unobserved observable collections. Observed collections retain their public notifications. Binary `ReadOnlyObservableCollection<string>` reads may share strings while keeping independent storage.
- Reuse is not transactional: a failed read can leave members already updated.
- On probed modern CoreCLR layouts, Next binary reads can refill a same-length nonempty array directly behind an exact `ReadOnlyCollection<T>` of supported raw scalars. Aliases to the wrapper and array see the updated values after the collection check. Pass a null target to keep a separate snapshot.
- On probed 64-bit CoreCLR layouts, Next binary reads can update exact `ReadOnlyDictionary<string, int>` and `ReadOnlyDictionary<string, string>` values with the built-in UTF-16 length profile when 1 to 4,096 ordered keys match the exact default-comparer backing dictionary. Existing aliases see the values after a successful dictionary read. Pass a null target to read a separate dictionary.
- On modern .NET, Next can reuse equal strings from same-length, array-backed `ReadOnlyMemory<string>` and `ReadOnlySequence<string>` inputs. Built-in binary and JSON profiles check one to 16 initial strings before seeding the rest. The result owns a separate backing array. An equal `ImmutableArray<string>` may keep its existing storage.
- On probed layouts, Next binary reads can reuse matching keys in exact default-comparer `SortedList<string, int>` and `SortedList<string, long>` targets with 1 to 4,096 entries and the same incoming count under a built-in profile. The reader still clears the list and publishes each completed pair in sequence.
- On supported .NET 10 and 11 runtimes, a Next binary `FrozenSet<T>` reuse read can retain a previously verified immutable raw set when its complete item bytes and order match the incoming record. The verification is local to the current thread and element type.
- Frozen text sets and maps with text and integral entries may share a previously verified result after every decoded entry matches in the recorded input order. JSON also covers integral sets and pairs. A frozen dictionary of raw scalars may reuse a complete binary payload match. Pass the prior result by `ref` on the same thread. Treat identity as an optimization because a live match and a bounded record are required.
- Binary sorted sets and dictionaries may reuse nodes on supported 64-bit runtimes when the count and built-in order qualify. A string key can be retained, but a mutable set element is rebuilt.
- Next binary reads refill an exact default-comparer `HashSet<T>` target (also behind `ISet<T>`/`IReadOnlySet<T>`) in place, keeping its storage; custom-comparer and derived sets are replaced. Dense string sets may keep matching strings, with independent JSON results for set interfaces. Reused `ConcurrentQueue<T>` targets are drained and refilled so their last segment is kept.
- For binary and JSON, Next writes a concrete `ConcurrentBag<T>` in reverse `ToArray()` order so sequential additions can reconstruct its snapshot. Refills of a concrete string bag or queue can keep a matched prefix of strings. Multiple producers have no global insertion order. Use a queue when FIFO order matters.
- A concrete `ConcurrentStack<T>` stores its top element first in binary and JSON. Read in pop order. A reused binary stack aligns existing object instances from the bottom when its count changes.
- The default binary UTF-16 length reader reuses a zero-based `string[,]` when both dimensions match. Aliases observe completed slots even if a later record fails its bounds or string quota. Other string profiles allocate a new matrix.
- With Next on .NET 8 or later, a binary `T[,]` of ordinary objects updates an exact zero-based destination of the same shape in row-major order, reusing each existing element like arrays and lists do. `[LuminPackOption(ReuseRectangularArraySlots = false)]` on the element class restores replacement. Slots sharing one mutable object observe the last record read into it. A failed read can expose the completed prefix. See [object matrix reuse](../../docs/reuse.md#binary-object-matrix-reuse).
- With Next on .NET 8 or later, a statically bound binary span read by `ref` can reuse a standalone, zero-based nullable rectangular array when its shape matches and its storage is disjoint from the complete input. Trusted fixed `Native` and `Tagged` blocks are validated before existing aliases observe the new slots. See [nullable matrix reuse](../../docs/reuse.md#binary-nullable-matrix-reuse).
- Binary and JSON reads can reuse the current framework instance for a repeated canonical culture name on validated .NET 10 and 11 CoreCLR runtimes. Each thread retains one name of at most 85 characters and at most one read-only culture. Only an ASCII name confirmed in the framework's name cache is admitted. A weak reference to that cache detects `CultureInfo.ClearCachedData()`; a miss uses `CultureInfo.GetCultureInfo`.
- On supported modern targets, an exact binary dictionary with its default comparer can refill existing slots when its fixed-width key uses callback-free framework equality and the value formatter supports safe in-place reading. Matching keys retain the destination order. A failed read can expose the completed prefix. User-defined key behavior, custom comparers and unsupported value formatters use staged reconstruction. Empty destinations with callback-free keys can use the checked bulk rebuild for raw pairs.
- JSON maps with non-null framework string keys or fixed-width integer keys through 64 bits use properties. Other maps use `Key` and `Value` objects in an array. A priority queue writes `Element` and `Priority` objects in heap order. `Lazy<T>` writes the evaluated value directly unless the inner value is null. See [JSON shapes](../../docs/formats.md#json).
- A JSON `ReadOnlyDictionary<K,V>` read produces an independent wrapper and backing dictionary. Matching immutable strings can still be shared. A `PriorityQueue<string, TPriority>` with a default numeric comparer can reuse strings in heap order. On failure, previously completed queue pairs remain visible.
- JSON `ref` reads reuse objects, list elements, exact same-length arrays, dictionary values matched by key, mutable array slices, exact Union cases and tracked references. Unchanged decoded strings retain identity. JSON `null` clears the target; omitted members reset to `default` on an existing object. After parsing JSON into a concrete `ImmutableSortedSet<T>`, .NET 10 and later can link a balanced frozen tree from two or more strictly ascending elements. Enums and non-generic comparable CoreLib value types use their default ordering. Strings must be non-null and use an ordinary current culture. User comparisons, duplicates, unordered input and unavailable tree bindings use the builder.

## Where to look

- Aggregate generated filenames expose the namespace/type or declaration before a stable suffix (`LuminPackSerializer.Namespace.Type.<suffix>.g.cs`, `LuminPack.Formatter.*`, `LuminPack.LocalLayouts.*`). Search the readable prefix when inspecting generator output; the suffix disambiguates identities and is not a public API.

- Concrete overload XML remarks include a **Generated implementation** link when the model or built-in formatter has a recognized binary or JSON Root. This covers closed generic models, collections and compound values. Raw unmanaged reads without a separate Root, Custom formatter entry points and generic type-selected fallback APIs keep their existing paths.
- [English overview](../../README.md) and [Chinese overview](../../docs/README.cn.md). All Chinese editions live under `docs`; module translations are in `docs/modules`.
- [API reference](references/api.md): every entry point, profiles, buffers, registration, Custom formatters, low-level API, helpers.
- [Attribute catalog](references/attributes.md): every attribute and option with examples.

## Common tasks

| Task | Use |
| --- | --- |
| Allocation-free repeated reads | `Deserialize(bytes, ref existing)` |
| Reuse an existing JSON graph | `DeserializeJson(json, ref existing)`; UTF-8/UTF-16, concrete/generic and text/span/buffer entries |
| Polymorphism | `[LuminPackable]` interface/abstract root; cases collected automatically or `[LuminPackUnion(tag, typeof(Case))]` |
| Opt in derived classes | `[LuminPackable, LuminPackOption(IncludeDerivedTypes = true)]` on the base class |
| Type from another assembly | `[assembly: LuminPackable(typeof(Lib.Model))]` (also open generics, also Union roots) |
| Options for an imported type | `[assembly: LuminPackOption(typeof(Lib.Model), ...)]` alongside the assembly marker for that type |
| Schema evolution | `[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]` |
| Shared objects or cycles | `[LuminPackOption(TrackReferences = true)]` on the class, with `[LuminPackable]` or `[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]` |
| Same bytes on 32-bit and 64-bit | `[LuminPackOption(StructLayout = LuminPackStructLayout.Packed)]` on the struct or assembly |
| UTF-8 strings | `[LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)]` or the `LuminPackUtf8LengthOptions` profile |
| Hostile input | Checked reads are the default; add `[LuminPackOption(MaxInputBytes = ..., MaxCollectionLength = ..., MaxDepth = ...)]` limits on the root type or assembly |
| Require a complete binary record | `[assembly: LuminPackOption(RequireCompleteBinaryInput = true)]` rejects trailing bytes at value-returning binary document reads; use `ref` or advancing reads for concatenated records |
| Trusted data only | `[LuminPackOption(UntrustedData = false)]` selects trusted reads. A supported input limit overrides it in the same scope. |
| Hand-written format | `[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Custom)]` with static `Serialize`/`Deserialize` |
| Generated code selection | Automatic: declared model graphs plus statically required operations; no generation mode setting |
| Pool instances | `[LuminPackPoolRent] static T Rent()` |

For ordinary objects with `[LuminPackPoolRent]`, binary and JSON reads without `ref` also rent first and then reuse the rented instance's existing graph. Supplying a non-null target by `ref` skips the rent.

## Pitfalls

- For collections of small strings, opt in with `[LuminPackOption(StringRecording = LuminPackStringRecording.VarInt)]` on the member/type/assembly, or use `LuminPackUtf16VarIntOptions` / `LuminPackUtf8VarIntOptions` as the operation profile. Both endpoints must match. This saves header bytes at a possible throughput cost; fixed `Length` remains the default. UTF-16 retains compact Latin-1, UTF-8 retains both length counts, and null stays distinct from empty. Collection count headers and JSON do not change. See [options](../../docs/options.md).

- Don't pass `null!` targets expecting reuse; reuse needs an existing instance.
- Runtime-selected types and opaque calls require registered fallback. Generation is automatic; legacy mode settings are ignored.
- For a payload containing a C# `file`-local type, call `LuminPackSerializer.Register<T>` for the required operations from the file that declares the type.
- Don't use `$type`, `$value`, `$id`, `$ref` as JSON member names.
- `NaN`/infinity cannot be written to JSON.
- `DateOnly`, `TimeOnly`, `Int128` and `UInt128` use JSON strings: round-trip dates/times and invariant decimal integers. Modern Core assets expose typed `LuminPackJsonWriter.Write` / `Write<TOptions>` overloads that avoid intermediate strings. Generated code selects them from the referenced Core API; older assets automatically retain their text conversion fallback.
- `Index` writes a JSON integer. From-end indexes use the bitwise complement of the value, so `^0` is `-1`. `Range` writes an array of its start and end indexes.
- Apply `[LuminPackOption(IncludeCollectionBase = true)]` to an ordinary `[LuminPackable]` class with a closed `List<T>` base to include inherited elements after the declared binary members or in the JSON `$items` property. Select the same option at both binary endpoints.
- A closed source subclass of `List<T>` or `SortedDictionary<TKey, TValue>` can use its base formatter when it has an accessible parameterless constructor and adds no instance storage. Explicitly registered formatters take precedence.
- Under NativeAOT, reading a non-null `System.Type` throws `PlatformNotSupportedException`.
- A `Custom` type used as a member of another model needs `[LuminPackableObject]` on that member.
- `[LuminPackBounded(n)]` is a promise; a wrong bound can write past the buffer.

- Binary and JSON reader/writer `Options` are properties. Readers constructed from a buffer bind its reader state; writers prefer explicit state to the associated buffer state. Use `OptionState` when an initialized context is required.
- For low-level JSON writing of a `StringBuilder`, use `WriteStringBuilder` or `WriteStringBuilder<TOptions>`. The operation snapshots the complete value before output callbacks can mutate it. Generated serializers select this API automatically when the referenced runtime exposes it.
- The matching reader methods are `ReadStringBuilder(ref value)` and `ReadStringBuilder<TOptions>(ref value)`. They retain fresh capacity and publication behavior and reuse an existing builder after complete token decoding. UTF-8 and UTF-16 reads avoid intermediate strings; fresh reads still allocate the builder and its character storage. UTF-8 scratch can allocate on a pool miss.
- JSON `System.Version` operations preserve null and the omission of build or revision components. `ReadVersion()` and `ReadVersion<TOptions>()` produce fresh values for non-null tokens. On modern .NET, a generated reader under a built-in trusted profile may keep an existing immutable `Version` if every component of a plain dotted decimal string matches. Other forms use the framework parser.
- Generated binary BigInteger reads use the available `LuminPackMarshal.ReadBigInteger(ReadOnlySpan<byte>, out BigInteger)` helper after validating the payload. It preserves signed little-endian bytes and avoids negative sign-trimming temporary arrays using bounded or pooled scratch; older runtime references retain the BCL constructor. The helper does not advance a reader. Pool misses and the BCL fallback near the signed bit-count limit can allocate temporary storage.
- Low-level JSON arbitrary-precision operations are `WriteBigInteger(value)` / `WriteBigInteger<TOptions>(value)` and `ReadBigInteger()` / `ReadBigInteger<TOptions>()`. They preserve invariant quoted decimal text and BCL null/invalid-text failures. Retained-buffer writes avoid temporary managed allocations after pool warmup; reads retain BCL parsing behavior and can still allocate runtime-specific temporaries for very large values. A pool miss or creating the output buffer can allocate.

## Low-level structural JSON sizing

`LuminPackJsonReader.GetArrayLengthHint<TOptions>()` reads a structural count after `ArrayStart`, returning -1 when unavailable. `GetArrayCapacityHint<TOptions>(minimum)` and `GetEntryArrayCapacityHint<TOptions>()` return nonnegative capacity hints. They do not validate syntax or replace ordinary reads and bounds checks; preserve growth fallback. Entry hints require scalar/string/null pair members. Core and optional Burst share the scanner. Burst ABI 4 adds these optional slots while accepting older tables. See [native kernel contracts](../../docs/burst-hooks.md).

The optional Burst ABI 6 and later JSON literal scanners run automatically on eligible `netstandard2.1` reader and writer windows of at least 128 bytes. Keep using ordinary JSON APIs. Core handles validation and escaping, and falls back when a slot is absent or declines.

Burst ABI 11 adds optional pinned windows for UTF-16 records and tokens, JSON escapes, mixed UTF-8, DOM patterns and rows, bulk copies and grouped or portable layouts. Keep speculative output private, validation and cursor publication in Core, and the existing fallback when a slot declines. Use the Burst generator's `--verify --inventory path.tsv` to check SIMD coverage.

Burst ABI 10 supports padded tree pairs and separate equal-width key and value arrays. Keep the actual field layout, bounds, overlap checks and scalar tail in Core. The Unity backend maps unaligned storage through its copy primitives.

Burst ABI 9 adds optional sixteen-digit JSON reduction and transfers for dense dictionary entries, dense hash sets and reversed bag segments. Register the backend once. Core verifies storage, keeps collection ownership and falls back automatically for older tables or missing slots.

Burst ABI 7 also accelerates grouped Unicode escapes, dashed GUIDs, read-only Boolean checks, BigInteger magnitudes and long XXH3 inputs. Keep Core and the projected Burst package in sync. Older tables retain their supported slots. Modern .NET browser-wasm uses Core’s Vector128 and PackedSimd dispatch directly. ABI 8 adds bounded UTF-8 DOM scanning and UTF-16 literal matching. On WebGL and 32-bit targets, let the compiled Burst probe select the backend. Mask 16 means native word and scalar execution without mapped SIMD. A managed callback returns zero. Keep SWAR fallbacks in Core and project them alongside vector paths.

The optional Burst ABI 5 Boolean kernel accelerates checked binary `bool[]` and `List<bool>` reads on `netstandard2.1` with at least 128 bytes of payload. Ordinary serializer calls use it automatically when the Unity Burst backend registers a supported kernel. Older tables and unavailable SIMD use the Core fallback.

Fresh JSON sequence readers can use the sizing hint to avoid backing-array growth; fresh Capacity can differ and the extra scan can cost CPU. Reuse and callbacks retain their original order. Hash collections and arrays keep their existing construction. Deep CountArrayElements lookahead uses an exclusive native pool lease; ordinary deep reader state and cold pool misses can still allocate.
