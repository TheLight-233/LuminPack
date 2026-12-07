# 🚀 Getting Started

[Chinese](getting-started.cn.md) · [Back to README](../README.md)

## Installation

### .NET

LuminPack supports `netstandard2.1`, `net8.0`, `net9.0`, `net10.0` and `net11.0`.

> [!IMPORTANT]
> LuminPack 2.0 is not on NuGet yet; the [`LuminPack`](https://www.nuget.org/packages/LuminPack) package there is the 1.x line with a different API. Until 2.0 is published, use the [source references](#from-source) below, or build local candidate packages as described in [Releasing](releasing.md#build-a-candidate-locally).

Once 2.0 RC1 is published, add the single `LuminPack` package. It includes the runtime, Next source generator, IDE fixes and IL rewriting tools.

```shell
dotnet add package LuminPack --version 2.0.0-rc.1
```

```xml
<ItemGroup>
  <PackageReference Include="LuminPack" Version="2.0.0-rc.1" />
</ItemGroup>
```

### Unity

See [Unity, IL2CPP and NativeAOT](unity.md).

### From source

```xml
<ItemGroup>
  <ProjectReference Include="path/to/LuminPack/src/core/LuminPack.Core/LuminPack.Core.csproj" />
  <ProjectReference Include="path/to/LuminPack/src/generators/LuminPack.Generator.Next/LuminPack.Generator.Next.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

## First type

```csharp
using LuminPack;
using LuminPack.Attribute;

[LuminPackable]
public partial class Person
{
    public int Age { get; set; }
    public string Name { get; set; } = "";
}
```

The generator emits a `LuminPackSerializer` class into your assembly with overloads for `Person`:

```csharp
var person = new Person { Age = 18, Name = "Light" };

// Binary
byte[] bytes = LuminPackSerializer.Serialize(person);
Person copy = null!;
LuminPackSerializer.Deserialize(bytes, ref copy);     // concrete overload, reuses copy when it exists
Person other = null!;
LuminPackSerializer.Deserialize(bytes, ref other);

// JSON
string json = LuminPackSerializer.SerializeJson(person);
Person fromJson = null!;
LuminPackSerializer.DeserializeJson(json, ref fromJson);
```

On supported modern compilers, `Serialize(person)`, `Deserialize(bytes, ref copy)` and closed explicit generic calls such as `Deserialize<Person>(bytes)` are intercepted into the type's existing concrete code. Safely relocatable static `Save<T>` wrappers can also be specialized at closed calls. An explicit profile uses `Serialize<Person, TOptions>(person)`. Opaque calls require explicit or Custom formatter [registration](custom-formatters.md#runtime-registration); missing registrations throw `LuminPackException`. Older compiler hosts use the packaged IL postprocessor to bind the same static entries; Unity requires its matching editor integration. See [static interception and compatibility boundaries](generation-modes.md#static-interception).

The XML remarks of concrete model overloads and built-in overloads with an execution root include a **Generated implementation** link to the binary or JSON `Root` method. Follow that link in your IDE to inspect the implementation without stepping through forwarding methods. Closed generic models, collections and compound values are supported when their formatter has a root. Raw unmanaged binary reads may call the runtime directly and therefore have no separate `RootRead`; Custom formatters keep their user-defined entry points. Generic type-selected fallback APIs have no single concrete root to link to.

Generated roots use four-space indentation and role-based local names such as `cursor` and `nameSnapshot1`. Cursor record groups label the fields they process with ordinary `// Fields:` and `// Field:` comments. Compiler-owned locals are renamed after their bindings are known; your own field names are preserved, including names beginning with underscores.

Read methods that take `ref` return the number of bytes (or characters) consumed.

## Entry points

| Input / output | Binary | JSON |
| --- | --- | --- |
| `byte[]` / `string` | `Serialize(value)` | `SerializeJson(value)` |
| `ReadOnlySpan<byte>`, `ReadOnlySequence<byte>` | `Deserialize(span, ref value)` | `DeserializeJson(span, ref value)`; also `ReadOnlySpan<char>` and `string` |
| `LuminBufferWriter` | `Serialize(value, buffer)`, `Deserialize(buffer, ref value)` | `SerializeJson(value, buffer)`, `DeserializeJson(buffer, ref value)` |
| `IBufferWriter<byte>` | `Serialize(value, bufferWriter)` | `SerializeJson(value, bufferWriter)` |
| `Stream` | `SerializeAsync(stream, value)`, `DeserializeAsync<T>(stream)` | |

Every entry also has a form with an option profile, for example `Serialize<Person, LuminPackUtf8LengthOptions>(value)`; see [Options](options.md).

Streams stay owned by the caller and are not closed. Asynchronous reads buffer the complete input; framing consecutive messages is up to your protocol.

```csharp
await LuminPackSerializer.SerializeAsync(stream, person, cancellationToken);
Person result = await LuminPackSerializer.DeserializeAsync<Person>(stream, cancellationToken: cancellationToken);
```

<a id="reusing-a-buffer"></a>
## Reusing a buffer

Overloads that take a `LuminBufferWriter` append at its current cursor and share reference identities and version schema registrations. Call `Reset()` before writing an independent record in the same buffer, including a version-tolerant record that will be read on its own.

```csharp
using var output = new LuminPack.Utility.LuminBufferWriter(true);
LuminPackSerializer.Serialize(person, output);
int firstEnd = output.CurrentIndex;
LuminPackSerializer.Serialize(person, output);   // output.GetSpan() holds both records

output.Reset();                                  // clear written count and operation states, keep capacity
LuminPackSerializer.Serialize(person, output);
```

| Method | Effect |
| --- | --- |
| `Reset()` | Resets the written count and live cursor, clears both operation states, including reference and schema registrations, and keeps capacity. |
| `ResetWrittenCount()` | Resets the written count and live cursor while retaining capacity, reference identities and schema registrations in both states. Use it after flushing a chunk to continue the same operation. |

Use `ResetAndRelease()` to clear both states and return the current array while keeping the writer usable. When finished, call `Dispose()` on a directly constructed writer or call `LuminBufferWriterPool.Return(writer)` for a rented one.

- After a write throws, the written bytes and reference state remain. Call `Reset()` before the next independent write.
- To restart writing while keeping the read state, call `output.ResetWrittenCount()` followed by `output.WriterState.ResetOperationState()`.
- Copy and compression methods ending in `AndReset` reset the written count and cursor after success and preserve both operation states.
- Appended JSON documents get no separator; track their boundaries yourself.
- The `byte[]`, `string`, stream and `IBufferWriter<byte>` overloads manage their own buffers and state.

## Compression

`LuminCompressor` (in `LuminPack.Utility`) compresses any byte span with the LuminPack LZ frame format, and `[LuminPackCompress]` compresses individual unmanaged array members:

```csharp
byte[] packed = LuminCompressor.Compress(bytes);
byte[] unpacked = LuminCompressor.Decompress(packed);
```

The codec uses `LUM2` frames with compact length extensions. See [compression](compression.md) for buffer sizing, wire encoding and validation.

## Next steps

- [Defining types](defining-types.md): members, ordering, constructors, callbacks, supported types.
- [Polymorphism](polymorphism.md) and [version tolerance](versioning.md).
- [Reuse and zero allocation](reuse.md).
