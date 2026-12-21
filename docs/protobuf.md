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
| `map<K, V>` | `Dictionary<K, V>` | Keys use the default encoding of integer, Boolean or string types. The field encoding applies to the value |

The reader accepts combined packed and expanded segments. Repeated values append, duplicate map keys and singular scalars take the last value, and duplicate embedded messages merge. Absent fields reset to their protocol defaults even on a reused root. Missing implicit strings, bytes and repeated values become empty. Use non-null collection elements. On writes the binary string profile is always UTF-8 with a byte length. [Encoding guide](https://protobuf.dev/programming-guides/encoding/) · [Field presence](https://protobuf.dev/programming-guides/field_presence/)

## Message boundaries and compatibility

- Provide exactly one message per input, including for advancing or `ref` reads. The root consumes the entire remaining input. An empty input represents the default message. A null root cannot be written. Preserve existing transport framing, including gRPC headers, outside the serializer.
- Use concrete non-generic messages without inheritance. Mark every nested message with the same mode. Put repeated messages in a numbered field of a wrapper message. Reference tracking, Union dispatch, compression attributes and `LuminPackBounded` cannot be combined with this mode.
- Unknown fields are skipped and discarded. A relay that must retain newer fields should keep the original bytes. There is no automatic `oneof` selection, proto2 required-field validation, extension handling or `.proto` import. Verify both directions with data from the existing endpoint.
- [Input limits](security.md) on the root bound input bytes, collection counts, string lengths and message depth. The root counts as depth one. Packed segments share their field's element limit.
- `SerializeJson` and `DeserializeJson` retain LuminPack JSON rules. The portable LuminPack binary contract exporter omits Protobuf messages. Switching an existing LuminPack model to this option changes its binary representation. Keep a separate declaration for data persisted in the original format.
