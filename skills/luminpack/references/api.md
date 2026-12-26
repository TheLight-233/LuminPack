# LuminPack API reference

## Generated serializer

The generator emits `LuminPack.LuminPackSerializer` into each consuming assembly. Modern compilers bind generic signatures (`<T>` and `<T, TOptions>`) and intercept closed calls into existing concrete implementations; inference keeps ordinary `Serialize(value)` usage. Explicit profiles use both type arguments. Older hosts use build-time IL substitution into the same concrete entries when the package or Unity postprocessor is installed. `TOptions` is a stateless profile struct (see Options).

Generated XML documents these directly callable facade APIs. Internal roots, state forwarders, dispatch slots and layout helpers omit XML; this does not remove their methods or change serialization behavior.

```csharp
// Binary
byte[] Serialize(in T value);
void   Serialize(in T value, LuminBufferWriter writerBuffer);       // appends at the cursor
void   Serialize(in T value, IBufferWriter<byte> bufferWriter);
int    Deserialize(ReadOnlySpan<byte> buffer, ref T value);        // returns bytes consumed
int    Deserialize(ReadOnlySequence<byte> buffer, ref T value);
int    Deserialize(LuminBufferWriter bufferWriter, ref T value);
T      Deserialize<T>(ReadOnlySpan<byte> buffer);                  // also ReadOnlySequence, LuminBufferWriter
ulong  BinaryHash<T>(ReadOnlySpan<byte> record);

// JSON
string SerializeJson(T value);
void   SerializeJson(T value, LuminBufferWriter writerBuffer);
void   SerializeJson(T value, IBufferWriter<byte> bufferWriter);
int    DeserializeJson(string buffer, ref T value);                // also ReadOnlySpan<char>, ReadOnlySpan<byte>, LuminBufferWriter
T      DeserializeJson<T>(string buffer);

// Streams (the caller owns and closes the stream; reads buffer the whole input)
ValueTask    SerializeAsync(Stream stream, T value, CancellationToken cancellationToken = default);
ValueTask<T> DeserializeAsync(Stream stream, T value, CancellationToken cancellationToken = default);
ValueTask<T> DeserializeAsync<T>(Stream stream, CancellationToken cancellationToken = default);

// Profile calls, for example:
byte[] bytes = LuminPackSerializer.Serialize<Message, LuminPackUtf8LengthOptions>(message);
int consumed = LuminPackSerializer.Deserialize<Message, LuminPackUtf8LengthOptions>(bytes, ref message);
```

With Next, use `ulong previous = LuminPackSerializer.BinaryHash<Dictionary<string, Sample[]>>(record);` for a [snapshot hash](../../../docs/options.md#binary-hash). Use a direct call with the exact closed root and one complete record. Keep the hash and reuse the buffer. Compare only hashes of the same declared type and binary profile. A changed hash proves the records differ. Matching hashes can collide.

Next hashes stored field bits in order, skipping padding and normalizing known tagged layouts. Strings, entry order, generated Union cases, reference IDs, version descriptors and decoded compressed fields participate. Under Tagged and Packed, `DateTimeOffset` includes UTC ticks and the offset in minutes. Decompress a whole-record envelope first. Invalid framing, unknown fields or cases and trailing bytes throw `InvalidDataException`. Open generic calls, custom formatters and unproven layouts throw `NotSupportedException`.

Intercepted calls and legacy concrete overloads call the type's generated code directly. With Next, generic fallback uses explicit registrations first, then automatically registered built-in, Custom and emitted closed-type operations. First use of the facade initializes registration. The original generator uses explicit and Custom registrations for generic fallback. Generation automatically retains declared model graphs and used convenience families. With both compiler and IL integration disabled, explicit generic payload calls use registered fallback; use concrete `Deserialize(bytes, ref value)` for direct roots. See [static interception](../../../docs/generation-modes.md#static-interception) for wrapper and compiler boundaries.

Binary and JSON `ref` overloads fill compatible existing storage. JSON reuses object graphs, lists, exact same-length arrays, dictionary values matched by key, mutable array slices, exact Union cases and tracked identities; unchanged decoded strings retain their references. JSON `null` clears a reference and omitted members reset to `default` on an existing object. Reuse is not transactional. Immutable collection formatters retain their existing construction behavior.

For ordinary types marked with `[LuminPackPoolRent]`, even the APIs without `ref` (`Deserialize<T>` and `DeserializeJson<T>`) rent an instance and read through its existing graph using reuse. An existing non-null `ref` target is reused without renting again.

## JSON DOM

Use `LuminJsonDocument.Parse` for a disposable, read-only document over a string, a character span, UTF-8 bytes or a segmented UTF-8 sequence. Byte input is copied unless you explicitly borrow stable `ReadOnlyMemory<byte>` with `ParseBorrowed`. The default depth limit is 1024. The root, subtrees, iterators and spans share the document lifetime. `element.Clone()` and `LuminJsonElement.Parse` return independently owned elements.

For flat arrays of known numbers, use `element.EnumerateInt32Array()` or `element.EnumerateDoubleArray()` in a `foreach` loop. These iterators apply the scalar getter rules and share the element lifetime. For heterogeneous arrays, use `EnumerateArray()` with per-item `TryGet` calls.

For sequential UTF-8 messages use `using var parser = new LuminJsonParser();` and `var root = parser.ParseBorrowed(message);`. Use one parser per consumer. Finish reading and clone retained subtrees before the next call. A failed parse also invalidates earlier views and spans.

To replace a value on UTF-8 output use `root.WriteTo(output, new LuminJsonEdit(target, 17))`. Multiple edits must be disjoint and in document order. The original tree stays unchanged. Use `LuminJsonNode` when you need to insert or remove properties or array items.

Use `element.GetProperty("name"u8)`, `TryGetProperty`, array indexers, `EnumerateObject`, `EnumerateArray` or `GetPointer("/rows/0")`. Lookup selects the last duplicate. Inspect `ValueKind` to distinguish a missing property from JSON null. Compare strings with `ValueEquals`. Borrow the decoded bytes of any UTF-8 string with `TryGetStringUtf8`, including escaped strings. For UTF-16, `TryGetStringUtf16` borrows plain strings. Use `CopyString` for caller-owned storage or `GetRawUtf8` and `GetRawUtf16` for original spelling in the input encoding.

Elements and nodes expose `TryGetInt32`, `TryGetUInt32`, `TryGetInt64`, `TryGetUInt64`, `TryGetSingle`, `TryGetDouble`, `TryGetDecimal`, `TryGetBoolean` and `TryGetString` with a typed `out` result. Mismatches, overflow, missing elements and JSON null return false and the default result. Disposal still throws. A decoded empty string succeeds. Use `GetRawText()` for the element's original JSON and `ToJsonString()` for a node's current JSON.

`NumberKind` is `LuminJsonNumberKind.Undefined` for nonnumbers. Parsed integers in the combined Int64/UInt64 range are `Integer`, including `-0`. Fractions, exponents and larger integers are `Floating`. Use the signed or unsigned Try method to check a specific range. Decimal nodes follow their serialized spelling. Newly assigned Single and Double nodes remain `Floating` even when an integer read succeeds. Snapshots follow the emitted JSON.

`LuminJsonNode.Parse` and `element.ToNode()` create editable trees. Use `AsObject()` or `AsArray()` for structural edits. A null assignment stores JSON null. Use `Remove` or `RemoveAt` to delete. Each node can have one parent. Use `DeepClone()` for a separate tree and `ToElement()` for a read-only snapshot. Either representation supports `WriteTo(IBufferWriter<byte>)` for UTF-8 and `WriteTo<TOptions>(ref writer)` inside a document.

Next generates `element.Deserialize<T>()` and `element.Deserialize<T, TOptions>()` for subtree reads. A DOM field emits an embedded JSON value. Binary calls that reach a DOM formatter throw `NotSupportedException`. See [JSON DOM](../../../docs/json-dom.md).

## Options

```csharp
using LuminPack.Attribute;
using LuminPack.Option;

[assembly: LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)]   // assembly default

[LuminPackable]
[LuminPackOption(MaxJsonDepth = 64, ValidateJsonSyntax = true)]              // type scope
public partial class Message
{
    [LuminPackOption(StringRecording = LuminPackStringRecording.Token)]      // member scope (binary)
    public string Label = "";
}
```

| Property | Default | Notes |
| --- | --- | --- |
| `StringEncoding` | `UTF16` | Per member in binary; per document (root type) in JSON. |
| `StringRecording` | `Length` | `Token` rejects embedded U+0000 and reads `null` as `""`. Use Length or VarInt for arbitrary text. |
| `MaxJsonDepth` | 1024 | ≤ 0 disables. |
| `ValidateJsonSyntax` | false | Enable for external JSON. |
| `StandardFormat` | `"G"` | Constant for Custom/formatted kernels. |
| `TrackReferences` | false | Annotated class in Default or Version mode only. Preserves reference identity in binary and JSON. |
| `StructLayout` | `Tagged` | Assembly or struct only: `Tagged`, `Packed`, `Native`. |
| `UntrustedData` | true | Checked binary reads on the ordinary wire format for objects, version tolerance, reference tracking and Unions. `false` selects trusted reads. Each declared `MaxInputBytes`, `MaxCollectionLength`, `MaxStringLength` or `MaxDepth` limit enables checked reads and strict JSON, overriding inherited trusted settings and `false` in the same scope. `UntrustedData = true` also enables strict JSON. `MaxDecompressedBytes`, `MaxAllocationBytes`, `MaxObjectCount` and `MaxReadWork` are obsolete. Input-selected types (`object`, `System.Type`) fail closed under checked reads. |

Inheritable properties override the enclosing scope when explicitly set. Built-in profiles: `LuminPackDefaultOptions` (UTF-16 length), `LuminPackUtf8LengthOptions`, `LuminPackUtf8TokenOptions`, `LuminPackUtf16LengthOptions`, `LuminPackUtf16TokenOptions`, `LuminPackUtf8VarIntOptions` and `LuminPackUtf16VarIntOptions`. Compose a custom profile as `LuminPackOptions<LuminPackUtf8VarIntStrings, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>`. Direct implementations of `ILuminPackOptions` forward `ILuminPackStringCodec` members, including `Skip(ref reader, maxStringLength)`, to the selected string codec. The compiler code fix generates missing forwarders.

Custom JSON profiles forward scalar and code-unit operations to their string codec. Use the same strict or trusted grammar for token reads, grammar tracking and UTF-8 validation, and call LuminPackJsonPolicy.CheckDepth(depth, MaxJsonDepth) after entering each container. Fixed, declared-fallback and composed profiles select these policies once for the document.

A custom `ILuminPackDepthOptions` can inherit the default bound check from its Value property or implement both `Value` and `CheckJsonDepth(int depth)`.

`StringSerializer.Serialize<TOptions>(ReadOnlySpan<char>, Span<byte>, out int charsRead, out int bytesWritten, bool replaceInvalidSequences = true, bool isFinalBlock = true)` and the matching `Deserialize<TOptions>` transcode text without headers and return `OperationStatus`.

## Buffers

```csharp
using var output = new LuminBufferWriter(true);     // LuminPack.Utility; pooled managed storage, must be disposed
LuminPackSerializer.Serialize(a, output);
LuminPackSerializer.Serialize(b, output);           // appended after a, shares reference state
ReadOnlySpan<byte> written = output.GetSpan();
output.Reset();                                     // reset count and both operation states, keep capacity
```

- `Reset()` resets the written count and live cursor and clears the reader and writer operation states. The array rental stays with the writer.
- `ResetWrittenCount()` resets the written count and live cursor while preserving the operation states and storage.
- `LoadSequence` accepts reordered slices of memory obtained from the same writer's `IBufferWriter<byte>.GetMemory` during the current lease. Keep custom memory managers independent of the destination and discard borrowed views after the load.
- `ResetAndRelease()` also returns the current array rental and leaves the writer usable. Dispose a directly constructed writer or call `LuminBufferWriterPool.Return(writer)` when finished with a rented writer. A disposed writer cannot reacquire storage.
- After a failed write, call `Reset()` before the next independent write.
- Appended JSON documents have no separator.

## Registration

Accepts typed delegates independently of `AllowUnsafeBlocks`; disable with `[assembly: LuminPackGeneratorOptions(LuminPackRegisterMode.Disabled)]`.

```csharp
static void Write(ref LuminPackWriter writer, in Legacy value) { writer.Write(value.Id); }
static void Read(ref LuminPackReader reader, ref Legacy value) { value = new Legacy(); reader.Read(ref value.Id); }

LuminPackSerializer.Register<Legacy>(Write, Read);
```

| Overload | Methods |
| --- | --- |
| `Register<T>(write, read)` | binary |
| `Register<T>(write, read, writeJson, readJson)` | + JSON |
| `Register<T, TOptions>(...)` | same, for one closed profile |

Signatures: `(ref LuminPackWriter, in T)`, `(ref LuminPackReader, ref T)`, `(ref LuminPackJsonWriter, in T)`, `(ref LuminPackJsonReader, ref T)`. Duplicate registration throws `ArgumentException`. Conditional weak tables own delegates for their payload type's lifetime, with weak MethodTable indexes. Collectible payload assemblies can unload. Delegate targets remain alive while registered; registering plugin code for a noncollectible payload keeps that code alive.

### Union cases the generator cannot see

The root's generated `Register<TCase>(ushort tag, write, read, writeJson, readJson)` takes methods written against the **root** type:

```csharp
static void Write(ref LuminPackWriter writer, ref Lib.IShape value)
{
    writer.WriteUnionHeader(10);                                  // same tag as Register
    writer.WritePolymorphismValue(LuminPackMarshal.As<Lib.IShape, Hexagon>(ref value));
}
static void Read(ref LuminPackReader reader, ref Lib.IShape value)
{
    Hexagon item = default!;
    reader.ReadPolymorphismValue(ref item);
    value = LuminPackMarshal.As<Hexagon, Lib.IShape>(ref item!);
}
// WriteJson writes {"$type":10,"$value":...}; ReadJson reads the value.

Lib.IShape.Register<Hexagon>(10, Write, Read, WriteJson, ReadJson);
```

All four methods are required; tags must not collide with generated cases (`WriteWideUnionHeader` for wide tags). Prefer `[assembly: LuminPackable(typeof(Lib.IShape))]` with local `partial` cases, which needs no registration.

## Custom formatters

```csharp
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Custom)]
public sealed class MyVector
{
    public float X, Y, Z;
    public static void Serialize(ref LuminPackWriter writer, in MyVector value)
    { writer.WriteValue(value.X); writer.WriteValue(value.Y); writer.WriteValue(value.Z); }
    public static void Deserialize(ref LuminPackReader reader, ref MyVector value)
    { value ??= new MyVector(); reader.ReadValue(ref value.X); reader.ReadValue(ref value.Y); reader.ReadValue(ref value.Z); }
    // Optional pair: SerializeJson(ref LuminPackJsonWriter, in T) + DeserializeJson(ref LuminPackJsonReader, ref T)
}
```

The generator validates the methods (LuminPack100–108) and registers them automatically. Methods must be `static` and `public`/`internal`. Default JSON registration is UTF-16; UTF-8 documents need a closed-profile registration. Mark members of a Custom type with `[LuminPackableObject]`.

## Low-level API (`LuminPack.Core`)

- `LuminPackWriter`: `WriteValue(...)`, `Write<TOptions>(string)`, unmanaged values/spans, null markers, object and Union headers.
- `LuminPackReader`: `ReadValue(ref ...)`, `Read<TOptions>(ref string)`, spans, headers, `EnsureReadable(count)`.
- `LuminPackJsonWriter` / `LuminPackJsonReader`: tokens, property names, values.
- `LuminPackMarshal` (`LuminPack.Code`): `As<TFrom,TTo>`, collection storage access, `CopyBlockUnaligned`.

Readers and writers advance a managed cursor (`ref byte` on modern .NET and a one-element `Span<byte>` on netstandard2.1). Use `MemoryMarshal.GetReference(state.Cursor)` to access the netstandard2.1 cursor after checking the complete range. `LuminBufferWriter` pins its own pooled array for the rental to preserve alignment. For raw span storage use `LuminPackMarshal.GetUnderlyingReference` and pass it by reference to block operations.

## Helpers

- `LuminCompressor` (`LuminPack.Utility`): `Compress(ReadOnlySpan<byte>)`, `Decompress(ReadOnlySpan<byte>)`, span and `LuminBufferWriter` overloads; `LUM2` LZ frames with short length bytes and escaped canonical base-128 remainders. If the declared output exceeds 255 times the frame body size, automatic decompression and compressed collection reads enforce a 64 MiB output limit per frame. For caller-owned spans, use `GetMaxCompressedSize` for compression and check the result of `GetDecompressedSize` against the application's output budget before allocating for decompression. See [compression](../../../docs/compression.md).
- `LuminCompressor.Lzav` handles standalone LZAV format-4 blocks with disjoint spans. Allocate `GetMaxCompressedSize(input.Length)`, keep the byte count returned by `Compress`, and record the original size separately. Validate the original size before allocating and pass that exact destination length to `Decompress`.

## Formats

- Binary objects use `(byte memberCount 0..249, values...)` with `255` for null. Collections use `(int count, values...)` with `-1` for null. Next class and interface Unions write a four-byte case name hash with zero for null. C# `union` declarations use `(byte tag, value)` or `(250, ushort tag, value)` with `255` for null.
- Version-tolerant full record: `(251, form, count, u64 schema, descriptors..., payloads...)`. A short record uses `(251, form, canonical unsigned base-128 ordinal, payloads...)`. The high nibble of `form` is revision 4 or 5 and bits 0–2 give the string profile. Width 255 payloads have a four-byte length and a nested schema scope. Width 254 is a string in the record's profile. See [version tolerance](../../../docs/versioning.md#binary-framing).
- Reference tracking adds the first-occurrence header `(memberCount, VarInt id)` before the selected record body. A back reference is `(250, VarInt id)`.
- Binary `TimeZoneInfo` uses the receiving catalog for UTC, system instances and verified matching `TimeZoneInfo.Local` instances on .NET 8 and later. Ensure the ID exists on the receiver. Custom zones and JSON carry complete snapshots.
- UTF-16 strings: `(int header, payload)`; `-1` null, `0` empty, odd header = compact Latin-1. UTF-8: `(int byteCount, int utf16Length, bytes)`.
- JSON records use named properties. Framework string keys and fixed-width integer keys through 64 bits use object properties (`{"42":7}`, canonical decimal within the key type). Other keys and unknown string-key map implementations use arrays of `{"Key":true,"Value":7}` entries. Pair lists preserve order and duplicates. Priority queues use `Element` and `Priority`. Tuples use `Item1` through `Item7` and nested `Rest`.
- Sequences use arrays. Rectangular arrays use nested rows, except for nonzero bounds or empty shapes that cannot be expanded losslessly in one document. Those cases use `Lengths`, `LowerBounds` and `Values`. `Lazy<T>` writes its value directly, preserving an inner null separately from a null instance. Portable models support `ValueTuple`. Use records or record sequences for cross-language projections of .NET `Tuple`, `Lazy` and `PriorityQueue`. Generated class and interface Union cases use `{"$type":hash,"$value":{...}}`. References use `$id` and `$ref`. See [JSON formats](../../../docs/formats.md#json).
