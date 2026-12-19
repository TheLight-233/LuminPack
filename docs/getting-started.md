# 🚀 Getting Started

[Chinese](getting-started.cn.md) · [Back to README](../README.md)

## Installation

### .NET

LuminPack supports `netstandard2.1`, `net8.0`, `net9.0`, `net10.0` and `net11.0`.

[LuminPack 2.0.0-rc.4 on NuGet](https://www.nuget.org/packages/LuminPack/2.0.0-rc.4) includes the runtime, Next source generator, IDE code fixes and IL rewriter. Enable **Include prerelease** in your IDE or use the command or package reference below.

```shell
dotnet add package LuminPack --version 2.0.0-rc.4
```

```xml
<ItemGroup>
  <PackageReference Include="LuminPack" Version="2.0.0-rc.4" />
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

Import `LuminPack` at the call site to use the same model for binary and JSON.

```csharp
var person = new Person { Age = 18, Name = "Light" };

byte[] bytes = LuminPackSerializer.Serialize(person);
Person copy = LuminPackSerializer.Deserialize<Person>(bytes);

string json = LuminPackSerializer.SerializeJson(person);
Person fromJson = LuminPackSerializer.DeserializeJson<Person>(json);

LuminPackSerializer.Deserialize(bytes, ref copy);
```

When the payload type is known at compile time, Next can bind the call to generated code through compiler interception or the packaged IL postprocessor. See [static interception](generation-modes.md#static-interception) and [runtime registration](custom-formatters.md#runtime-registration).

Read methods that take `ref` return the number of bytes (or characters) consumed.

For dynamic fields or a partial read, use the [JSON DOM](json-dom.md). With Core and Next from source you can call `document.RootElement["payload"].Deserialize<Person>()` on a selected subtree.

## Entry points

| Input / output | Binary | JSON |
| --- | --- | --- |
| `byte[]` / `string` | `Serialize(value)` | `SerializeJson(value)` |
| `ReadOnlySpan<byte>`, `ReadOnlySequence<byte>` | `Deserialize(span, ref value)` | `DeserializeJson(span, ref value)`; also `ReadOnlySpan<char>` and `string` |
| `LuminBufferWriter` | `Serialize(value, buffer)`, `Deserialize(buffer, ref value)` | `SerializeJson(value, buffer)`, `DeserializeJson(buffer, ref value)` |
| `IBufferWriter<byte>` | `Serialize(value, bufferWriter)` | `SerializeJson(value, bufferWriter)` |
| `Stream` | `SerializeAsync(stream, value)`, `DeserializeAsync<T>(stream)` | |

Every entry also has a form with an option profile, for example `Serialize<Person, LuminPackUtf8LengthOptions>(value)`; see [Options](options.md).

For snapshot change detection, save the 64-bit result of [`BinaryHash<T>(record)`](options.md#binary-hash). It skips struct padding. This API requires [Core and Next from source](#from-source) and is unavailable in NuGet RC.4.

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
