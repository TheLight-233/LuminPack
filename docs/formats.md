# 📐 Wire Formats

[Chinese](formats.cn.md) · [Back to README](../README.md)

Binary and JSON are two separate protocols. Never pass `Serialize` output to `DeserializeJson`, or the reverse.

## Binary

The layouts below describe the native LuminPack protocol. [`GeneratorType.Protobuf`](protobuf.md) reads and writes a single Protobuf message at the root.

All values are little-endian.

Binary `float` and `double` preserve their IEEE 754 bits in storage. On Windows x86, returning a standalone floating-point value through the CLR calling convention can quiet a signaling NaN. Use `LuminPackSerializer.Deserialize(bytes, ref value)` when the signaling bit must survive a binary round trip.

### Unmanaged values

A struct without references is stored as its raw memory, padding included, unless its `StructLayout` option says otherwise (see [32/64-bit struct layouts](options.md#struct-layout)).

Under `Tagged` and `Packed`, each `DateTimeOffset` occupies 10 bytes. The first eight bytes are signed UTC ticks (`Int64`), followed by the signed UTC offset in minutes (`Int16`). Arrays and lists keep their count header and use this representation for each element. The reader rejects offsets outside ±14 hours and values whose UTC or local ticks fall outside the `DateTime` range. Explicit `Native` storage requires identical runtime layouts.

[`BinaryHash<T>(record)`](options.md#binary-hash) hashes one snapshot in field order. It skips struct padding and layout tags while retaining field bits, encoded strings and entry order.

### Object

`(byte memberCount, [values...])`

The member count is 0 to 249. `255` means `null`. Values follow in member order.

### Version-tolerant object

| Record | Bytes |
| --- | --- |
| Full | `251, 0x40 + profile, byte count, u64 schema, u64 descriptors[count], payloads` |
| Short | `251, 0x50 + profile, canonical unsigned base-128 ordinal, payloads` |
| Null | `255` |

In a full record, each descriptor holds a name key, a type-contract hash and a width code. Codes 0–250 give the exact byte width, 254 uses the record's string framing, and 255 gives a payload prefixed by an unsigned four-byte length. A short record refers to an earlier descriptor table that is visible in its current scope. Readers also accept revision 1, which stores every payload length before the payloads. See [version tolerance](versioning.md#binary-framing).

### Reference-tracked object

| Record | Bytes |
| --- | --- |
| First occurrence | `byte memberCount, VarInt referenceId, positional or version-tolerant body` |
| Back reference | `250, VarInt referenceId` |
| Null | `255` |

The first marker gives the writer's member count (0–249). It is followed by the explicit reference id and a record of the selected format. A version-tolerant body can be a full or short record.

### String

Length mode, UTF-16: `(int header, payload)`. `-1` is `null`, `0` is `""`. A positive even header is the byte count of the UTF-16 code units that follow. When every character is at most U+00FF, a compact form is written instead: the odd header `(length << 1) | 1` followed by one Latin-1 byte per character. In both forms the character count is `header >> 1`, and readers accept both.

Length mode, UTF-8: `(int utf8ByteCount, int utf16Length, utf8Bytes)`. `utf16Length` may be `-1` when unknown.

Opt-in `VarInt` mode replaces each length field with canonical unsigned base-128 of `header + 1` (one to five bytes), preserving the payload. Zero is null; one is an empty length. UTF-16 keeps its Latin-1 discriminator before this mapping; UTF-8 writes both counts, using two zero headers for null and two one headers for empty. UTF-8 variable records require an exact nonnegative character count for a non-null string. Both endpoints must select `VarInt`; fixed length remains the default and collection counts stay fixed. Version-tolerant records use profile tags 4 for UTF-8 VarInt and 5 for UTF-16 VarInt.

Token mode ends each string with U+0000. Both `null` and `""` read back as `""`. The .NET writer throws `ArgumentException` if the value contains U+0000. Use Length or VarInt on both endpoints for text containing that character.

### Union

Next writes a four-byte name hash for each generated class or interface case. Zero means null. A registered case starts with `0xFFFFFFFF` followed by the delegate's numeric tag and payload. See [polymorphism](polymorphism.md).

C# `union` declarations use `(byte tag, value)` for indices 0 to 249 and `(250, ushort tag, value)` for wider indices. `255` means null.

### Collection

`(int count, [values...])`. `-1` means `null`.

### Tuple

`(values...)`. A fixed-size sequence of non-null values; `KeyValuePair<K,V>` and `ValueTuple<...>` use it.

### Nullable wrappers

`Nullable<T>` scalars, reference `Tuple`, `Lazy`, `Version`, `Uri`, `CultureInfo`, `TimeZoneInfo` and `Type` write a non-null marker before their payload; `null` is the single byte `255`.

A binary `TimeZoneInfo` record with marker `0` carries the sender’s complete serialized snapshot. Marker `1` carries the system zone identifier as a string in the current profile. The Next writer selects marker `1` for `TimeZoneInfo.Utc` and exact system catalog instances. On .NET 8 and later the current `TimeZoneInfo.Local` instance also qualifies when its identifier, base offset, rules and names match the catalog entry. Custom zones preserve the full snapshot, including custom names and rules for a catalog ID. The receiver resolves a system identifier using its own rules. A missing identifier raises `TimeZoneNotFoundException`. Use a reader with marker `1` support to consume these records. JSON carries the complete snapshot.

## JSON

The default text encoding is UTF-16; select UTF-8 with `[LuminPackOption(StringEncoding = LuminPackStringEncoding.UTF8)]` on the root type. Both ends must use the same encoding.

[JSON DOM](json-dom.md) fields embed the selected JSON value directly. An element preserves the original number spelling, escapes, property order and duplicate names. DOM types are JSON-only.

| C# value | JSON |
| --- | --- |
| `null` | `null` |
| Integers, floating point, `decimal` | number |
| `bool` | `true` / `false` |
| `string` | JSON string with standard escapes |
| `char` | One UTF-16 code unit. The .NET reader accepts a single `\uXXXX` escape even for a surrogate, reads `""` as U+0000 and rejects multiple units. Use `string` for supplementary characters. |
| `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan` and similar | string |
| `[LuminPackable]` object | object; property names are the C# member names |
| Arrays and sequential collections | `[1, 2, 3]` |
| Multidimensional arrays | `[[1,2],[3,4]]` |
| `KeyValuePair<K,V>` | `{"Key":"one","Value":1}` |
| String-keyed framework dictionaries | `{"one":1,"two":2}`. Readers also accept an array of `Key` and `Value` objects. |
| Dictionaries keyed by `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long` or `ulong` | `{"5":true,"-7":false}`. An empty map is `{}`. |
| Dictionaries with other key types | `[{"Key":true,"Value":7}]` |
| `Tuple`, `ValueTuple` | `{"Item1":7,"Item2":"text"}`. The eighth CLR component is a nested `Rest` object. |
| `PriorityQueue<TElement,TPriority>` | `[{"Element":"task","Priority":3}]` in heap enumeration order |
| `Lazy<T>` | The evaluated value, such as `7` or `"text"`. A missing instance is `null`. |
| Class or interface Union | `{"$type": hash, "$value": {...}}` for a generated case. Registered cases use numeric tags. See [polymorphism](polymorphism.md#json). |
| Reference tracking | `$id` on the first occurrence, `{"$ref": id}` afterwards |

- Integer property names use decimal ASCII digits and an optional minus for negative keys. The reader checks the declared range and rejects aliases such as `+1`, `01` and `-0`. Pair arrays are also accepted. A string key such as `"01"` stays a string.
- A map's property names use the JSON string escaping rules, and duplicate keys follow its insertion or replacement behavior. A string-keyed interface or read-only wrapper whose underlying map cannot be identified can still emit pairs, preserving keys such as `null` from a custom implementation. Lists of key/value pairs preserve duplicate keys and order, for example `[{"Key":"a","Value":1},{"Key":"a","Value":2}]`.
- Property order does not matter. Readers skip unknown properties. Missing ordinary record members keep their defaults. Pairs, tuples and priority entries require all their named components.
- A rectangular array has one level of nesting per dimension. Each sibling row must have the same shape. `[[],[]]` represents a 2 × 0 matrix. Nonzero lower bounds, an empty axis hiding later lengths, or empty rows whose delimiters exceed the UTF-16 document size use the shape object, for example `{"Lengths":[0,3],"LowerBounds":[0,0],"Values":[]}`. Values are in row-major order.
- A present `Lazy<string>` containing null writes `{"Value":null}`. For nested scalar wrappers, `{"$lazyNull":2}` means the second wrapper holds null. A structured payload can itself have a `Value` or `$lazyNull` property, so its null marker is a JSON string such as `"$lazy:null:1"`. Depth starts at one. A string payload with that text is an ordinary string. A default `ArraySegment<T>` or `ImmutableArray<T>` inside a lazy value also needs the null marker. An initialized empty collection writes `[]`.
- `NaN` and infinities are not valid JSON numbers: writing them throws, and out-of-range numbers such as `1e999` are rejected on read.
- Reading enforces `MaxJsonDepth` (1024 by default). Enable `ValidateJsonSyntax` for JSON from outside sources.
- `$type`, `$value`, `$id` and `$ref` are reserved names.
- The binary multidimensional format supports only zero lower bounds. NativeAOT cannot create arrays with non-zero lower bounds, so reading such JSON there throws `PlatformNotSupportedException`.

To exchange a public JSON contract with another serializer, project the LuminPack model onto a DTO using a [JSON compatibility adapter](json-compatibility.md).
