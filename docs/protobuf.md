# Protobuf binary messages

[Chinese](protobuf.cn.md) · [Defining types](defining-types.md) · [Options](options.md)

Use `GeneratorType.Protobuf` when the other endpoint already speaks Protobuf. Next generates binary operations directly from an ordinary C# message declaration. Keep the original `.proto` as the authority for field numbers, scalar encodings and presence. The application needs no Protobuf runtime or second model.

For this proto3 message,

```proto
syntax = "proto3";
message Move {
  uint32 entity_id = 1;
  uint32 tick = 2;
  sint32 dx = 3;
  sint32 dy = 4;
  optional int32 facing = 5;
  bool moving = 6;
}
```

declare the corresponding fields and call the existing serializer.

```csharp
using LuminPack;
using LuminPack.Attribute;

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Move
{
    [LuminPackOrder(1)] public uint EntityId { get; set; }
    [LuminPackOrder(2)] public uint Tick;
    [LuminPackOrder(3, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dx;
    [LuminPackOrder(4, ProtobufEncoding = LuminPackProtobufEncoding.ZigZag)] public int Dy;
    [LuminPackOrder(5)] public int? Facing;
    [LuminPackOrder(6)] public bool Moving;
}

public static class Example
{
    public static Move Decode(byte[] bytes) => LuminPackSerializer.Deserialize<Move>(bytes)!;

    public static byte[] Encode() => LuminPackSerializer.Serialize(
        new Move { EntityId = 150, Dx = -2, Facing = 0 });
}
```

The example emits `08 96 01 18 03 28 00`. Field 5 is present with value zero. Assigning `null` omits that field. A receiver may send fields in any order. Compare decoded values across implementations because [Protobuf serialization is not canonical](https://protobuf.dev/programming-guides/serialization-not-canonical/).

## Reusing output and field storage

`Serialize(value)` returns an owned `byte[]`. To avoid allocating a result array for every message, [reuse a buffer](getting-started.md#reusing-a-buffer) and call `LuminPackSerializer.Serialize(value, output)`. Consume `output.GetSpan()` before calling `output.Reset()` for the next independent message. The span borrows the writer's storage. Keep the writer alive and unchanged until the consumer finishes. Initial setup, capacity growth and user callbacks can allocate.

`LuminPackSerializer.Deserialize(bytes, ref value)` can retain matching strings, byte arrays and packed numeric or Boolean fields. On .NET 8 and later it can also keep unchanged embedded messages, references inside value types, unpacked numeric and Boolean collections, repeated messages, strings and byte arrays, and maps with matching entries in iteration order. For example, updating the tick in a snapshot can keep the entity list. Changing one entity can replace the list and that entity while retaining its unchanged neighbors.

Reuse is an optimization. It checks the incoming fields on each read and can share unchanged objects with earlier references. Treat those objects as shared while you hold both results. Use a fresh read for an independent graph. Nested types with callbacks, custom construction, pool rentals or recursive storage keep their ordinary reads. Reordered fields, additional segments and changed values may need new storage. Missing fields still take their Protobuf defaults.

## Field contracts

In this mode `LuminPackOrder(n)` means exactly field number `n`. Use unique numbers from 1 to 536870911, excluding 19000 through 19999. Keep gaps and never reuse deleted numbers. Missing or conflicting numbers and unsupported contracts produce `LuminPack126`. Member names do not appear on the wire.

| Protobuf field | C# storage | Additional setting on `LuminPackOrder` |
| --- | --- | --- |
| `int32`, `int64`, `uint32`, `uint64` | `int`, `long`, `uint`, `ulong` | Default varint |
| `sint32`, `sint64` | `int`, `long` | `ProtobufEncoding = LuminPackProtobufEncoding.ZigZag` |
| `sfixed32`, `sfixed64`, `fixed32`, `fixed64` | `int`, `long`, `uint`, `ulong` | `ProtobufEncoding = LuminPackProtobufEncoding.Fixed` |
| `bool`, `float`, `double`, enum | `bool`, `float`, `double`, enum backed by `int` | Use the original enum numbers |
| `string`, `bytes` | `string`, `byte[]` | Use `ProtobufOptional = true` and nullable storage to distinguish absent from empty |
| `optional` value | `int?`, `bool?`, other supported nullable values | `null` means absent |
| Message | Another Protobuf class or struct | Use a class or nullable struct to represent absence |
| `repeated` | One-dimensional array or `List<T>` | Packable scalars default to packed. Set `ProtobufPacked = false` for expanded output |
| `map<K, V>` | `Dictionary<K, V>` | Integer keys use `ProtobufKeyEncoding`. Boolean and string keys use their ordinary encoding. `ProtobufEncoding` applies to the value |

The reader accepts combined packed and expanded segments. Repeated values append, duplicate map keys and singular scalars take the last value, and duplicate embedded messages merge. Absent fields reset to their protocol defaults even on a reused root. Missing implicit strings, bytes and repeated values become empty. Use non-null collection elements except for empty oneof wrappers. On writes the binary string profile is always UTF-8 with a byte length. [Encoding guide](https://protobuf.dev/programming-guides/encoding/) · [Field presence](https://protobuf.dev/programming-guides/field_presence/)

## Message-valued oneofs

Use a [Union](polymorphism.md) interface or stateless abstract class for a [proto3 oneof](https://protobuf.dev/programming-guides/proto3/#oneof). Select Protobuf mode on the root and each concrete message class. Next discovers the cases in the assembly. No case attributes are required when the automatically assigned numbers match the schema.

```proto
message Start { int32 id = 1; }
message Stop {}
message Command { oneof action { Start start = 1; Stop stop = 2; } }
message Packet {
  oneof action { Start start = 1; Stop stop = 2; }
  Command next = 3;
  repeated Command history = 4;
}
```

```csharp
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public interface ICommand { }

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Start : ICommand
{
    [LuminPackOrder(1)] public int Id;
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Stop : ICommand { }

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Packet
{
    public ICommand? Action { get; set; }
    [LuminPackOrder(3)] public ICommand? Next;
    [LuminPackOrder(4)] public List<ICommand?> History = new();
}
```

- An unnumbered `Action` puts the selected case directly in `Packet`. Its case numbers must be unique across the entire message. An unset choice emits nothing. A selected empty `Stop` emits `12 00`.
- Numbering `Next` wraps the same choice in a length-delimited `Command`. A selected `Stop` emits `1A 02 12 00`. Each `History` element has its own wrapper. Use `Serialize<ICommand>(value)` and `Deserialize<ICommand>(bytes)` for a standalone `Command`. Serializing a concrete `Start` directly emits just the `Start` body.
- A wrapper with no known case decodes to `null`. A null choice in a repeated field writes an empty wrapper and preserves the element position. In a singular field `null` omits the wrapper. Use an explicit wrapper class with an unnumbered Union member if the distinction between absent and present-but-empty matters.
- Repeated occurrences of the same message case merge. A different recognized case clears the previous case. Unknown fields leave the current case intact.

Automatic assignment sorts fully qualified case names in ordinal order, starting at 1 and skipping explicitly assigned numbers. Adding or renaming a class can change these numbers. **For a deployed schema, pin the numbers** with attributes such as `[LuminPackUnion(7, typeof(Start))]` on the Union root. The attribute accepts a 16-bit tag. Zero and 19000 through 19999 are invalid in Protobuf mode. The writer uses exact runtime type checks up to 32 cases and virtual dispatch above 32, where participants must be `partial`. The reader switches on Protobuf field tags. The binary representation contains no native Union hash.

## Scalar and mixed oneofs

Give each branch its original field number and the same `ProtobufOneOf` name. This works for scalars, enums, strings, bytes, concrete messages and nullable message structs. It also supports branch numbers above the 16-bit Union range. The name groups members at generation time and adds no bytes.

```proto
message Envelope {
  oneof body { int32 id = 1; string text = 2; Move move = 3; }
  map<sint32, fixed64> counts = 4;
}
```

```csharp
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
public sealed class Envelope
{
    [LuminPackOrder(1, ProtobufOneOf = "body")] public int? Id;
    [LuminPackOrder(2, ProtobufOneOf = "body")] public string? Text;
    [LuminPackOrder(3, ProtobufOneOf = "body")] public Move? Move;

    [LuminPackOrder(4, ProtobufKeyEncoding = LuminPackProtobufEncoding.ZigZag,
                       ProtobufEncoding = LuminPackProtobufEncoding.Fixed)]
    public Dictionary<int, ulong> Counts = new();

    public LuminPackProtobufUnknownFields Unknown { get; set; }
}
```

Use `null` for an inactive branch. With empty counts, `new Envelope { Id = 0 }` emits `08 00` and `new Envelope { Text = "" }` emits `12 00`. Set at most one branch per group. The writer throws `ArgumentException` for conflicting values. The last recognized branch wins on input. Repeating an active message branch merges its fields. Switching away from it and back starts a fresh message. A branch cannot be a map or repeated field, or specify `ProtobufOptional`.

## Retaining unknown fields

By default the reader skips unknown fields. To [forward newer fields](https://protobuf.dev/programming-guides/proto3/#unknown-fields), declare one accessible writable field or auto-property of type `LuminPackProtobufUnknownFields` on each class or struct that needs to retain them. Omit `LuminPackOrder`. This member is separate from the numbered fields and excluded from generated JSON. For a standalone Union, put the storage on an explicit wrapper class with an unnumbered Union member so that it can also forward messages with no recognized case.

- No unknown fields means no allocation for retention. When needed the reader owns a copy independent of the input. `Unknown.Length` counts the bytes, and `Unknown.Bytes` exposes a read-only span. Assign `default` to discard them.
- A replacement read clears missing fields. Merged messages append their unknown records in encounter order. The writer appends these records after the known fields, preserving the original tags, lengths and payloads. This can change overall field order. Keep the original input if exact ordering matters, especially when an older relay edits a oneof with newer branches it cannot recognize.
- Use the storage only with the same message schema. Unknown enum numbers stay in the enum member. An unexpected wire type for a known field is treated as an unknown record. Malformed input still fails validation.

## Message boundaries and compatibility

- Provide exactly one message per input, including for advancing or `ref` reads. The root consumes the entire remaining input. An empty input represents the default message. A concrete message root cannot be null. Preserve existing transport framing, including gRPC headers, outside the serializer.
- Use non-generic messages. Inheritance is limited to the oneof pattern above. Mark every nested message with the same mode. Put repeated messages in a numbered field of a wrapper message. Reference tracking, compression attributes and `LuminPackBounded` cannot be combined with this mode.
- Model well-known types as ordinary messages with their original fields, including wrapper types and `Any`. Keep type URL resolution in the application. There is no proto2 required-field validation, extension handling or `.proto` import. Verify both directions with data from the existing endpoint.
- [Input limits](security.md) on the root bound input bytes, collection counts, string lengths and message depth. The root counts as depth one. Packed segments share their field's element limit.
- `SerializeJson` and `DeserializeJson` retain LuminPack JSON rules. The portable LuminPack binary contract exporter omits Protobuf messages. Switching an existing LuminPack model to this option changes its binary representation. Keep a separate declaration for data persisted in the original format.
