# JSON DOM

[Chinese](json-dom.cn.md) · [Back to README](../README.md)

Use the DOM when a message has a known envelope and a variable payload, when you only need a few fields, or when you need to edit a document while retaining unknown properties. For a known schema, `LuminPackSerializer.DeserializeJson<T>` can read the model directly.

[Reference Core and Next from source](getting-started.md#from-source) and import `LuminPack`. Core provides the document and mutable tree. Next supplies typed subtree reads and model fields. The DOM has no binary representation.

## Read selected values

```csharp
using LuminPack;

using var document = LuminJsonDocument.Parse(
    """{"items":[{"id":7,"label":"first"},{"id":9,"label":"second"}]}""");

LuminJsonElement items = document.RootElement["items"];
int firstId = items[0]["id"].GetInt32();
bool found = items[1]["label"].ValueEquals("second"u8);

foreach (var item in items.EnumerateArray())
{
    if (item.TryGetProperty("id"u8, out var id))
        Console.WriteLine(id.GetInt32());
}

LuminJsonElement saved = document.RootElement.GetPointer("/items/1").Clone();
```

Each element is a value-type view over the original input and an index. Array length and property count are available through `GetArrayLength()` and `GetPropertyCount()`. Use `EnumerateArray()` or `EnumerateObject()` for one pass. Their `foreach` enumerators are structs. A property exposes `Name`, `NameElement`, `NameEquals` and `Value`.

The UTF-8 parser decodes escaped property names and string values as it builds the index. Plain text refers to the original input. Escaped text uses a shared buffer owned by the document. Both forms retain the original JSON spelling and leave borrowed input unchanged.

Numbers are decoded while the document is indexed: integer tokens keep their unsigned magnitude and sign, and other numeric tokens keep their double value, so scalar reads do not parse the source token again. Raw text, cloning and unchanged edits still come from the original spelling. Single-precision and decimal reads of a floating token use the original token to preserve its rounding and scale. Inputs larger than 536,870,911 code units are rejected with `FormatException`.

Property names use ordinal comparison after escape decoding. Enumeration preserves order and duplicate names. A lookup selects the last match. A missing key makes `TryGetProperty` return false with an undefined element. An explicit `null` produces `LuminJsonValueKind.Null` and `GetString()` returns null. Access with the wrong kind throws. Use `ValueKind` before reading mixed data.

`GetPointer` and `TryGetPointer` use plain JSON Pointer syntax. An empty path selects the current value. Encode `/` in a name as `~1` and `~` as `~0`. Array indices start at zero and have no leading zeroes. URI fragments and append markers are unsupported.

## Input and lifetime

| Entry | Input ownership | Result |
| --- | --- | --- |
| `LuminJsonDocument.Parse(string)` | Retains the immutable UTF-16 source | Dispose the document |
| `LuminJsonDocument.Parse(ReadOnlySpan<char>)` | Copies the window to a string | Dispose the document |
| `LuminJsonDocument.Parse(ReadOnlySpan<byte>)` or `Parse(in ReadOnlySequence<byte>)` | Copies UTF-8 to private pooled storage | Dispose the document |
| `LuminJsonDocument.ParseBorrowed(ReadOnlyMemory<byte>)` | Reads the supplied UTF-8 window in place | Keep it alive and unchanged until disposal |
| `LuminJsonElement.Parse(...)` or `LuminJsonNode.Parse(...)` | Retains a string or copies UTF-8 into owned storage | No disposal required |

A read-only document supports simultaneous readers. Finish all reads before calling `Dispose()`, including any use of borrowed spans and enumerators. Copying a `LuminJsonElement` copies the view. Use `Clone()` to keep a subtree independently or `ToNode()` to edit a private copy.

Parsing validates a single complete value, including separators, escapes, UTF-8, UTF-16 surrogate pairs and finite number range. The default maximum nesting depth is 1024. Pass `maxDepth` to choose a bound. A nonpositive value disables the depth bound. Enforce a suitable input size limit before parsing external data. See [input safety](security.md).

### Parse successive UTF-8 messages

Use `LuminJsonParser` in a sequential consumer to reuse the index and decoded text storage. Every call to `ParseBorrowed` invalidates earlier elements, properties, enumerators and borrowed spans, even when the new parse fails. Keep the input alive and unchanged until the next call or disposal. Finish reading first, and call `Clone()` on any subtree that must survive. Give each concurrent consumer its own parser.

For messages up to 256 bytes, the parser can retain structural information for up to four layouts, including property names. It verifies the structure and reparses every scalar, falling back to the full parser when needed. It never reads the previous input buffer on a new call. Disposal clears retained names. Avoid reentering or disposing the parser from an input callback.

```csharp
using var parser = new LuminJsonParser();
foreach (ReadOnlyMemory<byte> message in messages)
{
    var root = parser.ParseBorrowed(message);
    if (root.TryGetProperty("id"u8, out var id) && id.TryGetInt32(out int number))
        Console.WriteLine(number);
}
```

## Walk numeric arrays

For a flat array of known numbers, use `EnumerateInt32Array()` or `EnumerateDoubleArray()` to read values in source order without building a temporary array. Each item follows the conversion rules of `GetInt32()` or `GetDouble()`. Non-numeric items, out-of-range integer conversions and nested containers cause an exception. For uncertain types, use `EnumerateArray()` with the element's `TryGet` methods.

```csharp
using var doc = LuminJsonDocument.Parse("[1.5,2,-3.25]"u8);
double total = 0;
foreach (double value in doc.RootElement.EnumerateDoubleArray())
    total += value;
```

## Read scalars with uncertain types

Both `LuminJsonElement` and `LuminJsonNode` provide `TryGetInt32`, `TryGetUInt32`, `TryGetInt64`, `TryGetUInt64`, `TryGetSingle`, `TryGetDouble`, `TryGetDecimal`, `TryGetBoolean` and `TryGetString`. Each takes an `out` parameter of the corresponding type. A missing element, JSON null, a different kind or an out-of-range number returns `false` and the default value. Access after document disposal still throws `ObjectDisposedException`.

```csharp
using LuminPack;

using var doc = LuminJsonDocument.Parse("""{"id":18446744073709551615,"enabled":false}"""u8);
var root = doc.RootElement;
if (root.TryGetProperty("id"u8, out var id) && id.TryGetUInt64(out ulong key))
    Console.WriteLine(key);
if (root["enabled"].TryGetBoolean(out bool enabled))
    Console.WriteLine(enabled);
```

A JSON `false` or an empty string is a successful read. `TryGetString(out string? value)` decodes escapes and returns `false` with `null` for JSON null. `GetString()` still returns `null` in that case. Numeric reads follow the corresponding `Get` method, including rounding and underflow. For example, `5e-324` reads as `double.Epsilon` or as zero in single precision.

Use `NumberKind` when the distinction between integer and floating syntax matters. When only the target range matters, call the desired `TryGet` method directly.

| `LuminJsonNumberKind` | Parsed value |
| --- | --- |
| `Undefined` | Missing or nonnumeric |
| `Integer` | Integer syntax from `-9223372036854775808` through `18446744073709551615`, including `-0`. At least one of `TryGetInt64` and `TryGetUInt64` succeeds. |
| `Floating` | Other numbers, including `1.0`, `1e2`, `-0.0` and `18446744073709551616`. Neither integer read succeeds. |

`TryGetDouble` accepts both numeric categories and can round large integers. New or replaced integer nodes are `Integer`. A `decimal` follows its JSON spelling and the same range limits, so `1m` is `Integer` and `1.00m` is `Floating`. New `float` and `double` nodes retain `Floating` even when they write an integer token. For example, `LuminJsonValue.Create(1.0d)` writes `1` and permits `TryGetInt64`. Its `ToElement()` snapshot and `DeepClone()` classify the resulting token as `Integer`.

## Avoid intermediate strings

- Prefer `GetProperty("id"u8)` on UTF-8 input and `GetProperty("id")` on UTF-16 input. Both accept spans. `NameEquals` and `ValueEquals` compare decoded content.
- For UTF-8 input, `TryGetStringUtf8` borrows the decoded, unquoted bytes of any string, including empty and escaped strings. For UTF-16 input, `TryGetStringUtf16` borrows unescaped strings. `CopyString(Span<byte>)` and `CopyString(Span<char>)` copy or transcode into a sufficiently large destination and return the number of units written.
- `GetRawUtf8()` and `GetRawUtf16()` borrow the original token in the document's encoding, including quotes, escapes and internal whitespace. `GetRawText()` and `ToUtf8Bytes()` return independent results. Surrounding document whitespace is excluded.
- Read numbers with `GetInt32`, `GetUInt32`, `GetInt64`, `GetUInt64`, `GetSingle`, `GetDouble` or `GetDecimal`. Integer access requires integer syntax and a value in range. Decimal access reads the original digits.
- `WriteTo(IBufferWriter<byte>)` emits a UTF-8 value. Inside an existing JSON writer, use `WriteTo<TOptions>(ref writer)` with the enclosing profile so the writer maintains encoding and separators.

## Edit a document

### Replace selected values on output

Use `LuminJsonEdit` when the structure stays intact. It names an existing value and supplies a new scalar or a subtree. The writer copies the unchanged ranges, including whitespace and number spelling. The source stays read-only. Keep the target, any replacement elements and their owners alive until the write finishes. Write to a destination independent of those inputs.

```csharp
using System.Buffers;
using LuminPack;

using var doc = LuminJsonDocument.Parse("""{ "id":1, "items":[{"id":2}], "active":true }"""u8);
var root = doc.RootElement;
var output = new ArrayBufferWriter<byte>();
var id = root.GetProperty("items"u8)[0].GetProperty("id"u8);
root.WriteTo(output, new LuminJsonEdit(id, 17));

output.Clear();
root.WriteTo(output, [
    new LuminJsonEdit(id, 18),
    new LuminJsonEdit(root.GetProperty("active"u8), false)
]);
```

Pass multiple edits as a `ReadOnlySpan<LuminJsonEdit>` in source order. Targets must be disjoint values in the selected subtree. Duplicate targets, ancestor and descendant pairs, property names and targets from other documents are rejected.

### Modify a node tree

```csharp
using LuminPack;

var tree = LuminJsonNode.Parse("""{ "items": [ {"id":1} ], "cost":1.00e2 }""");
tree["items"][0]["id"] = 2;
tree["items"].AsArray().Add(new LuminJsonObject { ["id"] = 3 });
tree["note"] = null;
tree.AsObject().Remove("note");

string json = tree.ToJsonString();
LuminJsonElement snapshot = tree.ToElement();
```

Use `element.GetRawText()` for the original JSON spelling of a defined element, including a string's quotes and escapes. Use `node.ToJsonString()` for the tree's current JSON. To send either form directly to a UTF-8 destination, use `WriteTo(IBufferWriter<byte>)`. Check for a missing element first. An undefined element has no JSON spelling.

Parsed trees create child nodes on demand. Replacements can copy unchanged ranges directly, preserving the original number spelling, escapes and spacing. Insertions and removals rebuild the affected container's punctuation. Untouched subtrees retain their original text.

Assignment replaces the last matching property or appends a new one. `Add` appends even a duplicate, and `Remove` deletes the last match. A null assignment stores JSON null. A node can have only one parent. Remove it before moving it or use `DeepClone()`. Mutable trees require caller synchronization. `ToElement()` returns a snapshot independent of later edits.

## Combine generated models and dynamic JSON

```csharp
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;

var envelope = LuminPackSerializer.DeserializeJson<Envelope, LuminPackUtf8LengthOptions>(
    """{"Kind":"score","Data":{"Points":9001}}"""u8);
Score score = envelope.Data.Deserialize<Score, LuminPackUtf8LengthOptions>();
string forwarded = LuminPackSerializer.SerializeJson(envelope);

[LuminPackable]
public partial class Envelope
{
    public string Kind = "";
    public LuminJsonElement Data;
}

[LuminPackable]
public partial class Score
{
    public int Points;
}
```

`element.Deserialize<T>()` uses the target's declared profile. `element.Deserialize<T, TOptions>()` supplies a profile explicitly. Matching encodings read the indexed slice directly. A different encoding converts only the selected value. Normal generated input limits, registration and static binding apply. Keep `using LuminPack;` in scope for the generated extension.

A generated `LuminJsonElement` field owns its selected value independently of the reader buffer. Use `LuminJsonNode` for editable fields, or `LuminJsonObject`, `LuminJsonArray`, `LuminJsonContainer` and `LuminJsonValue` for a restricted shape. A JSON null read into a node reference becomes a C# null. `LuminJsonNode.Parse("null")` creates a null node. A `LuminJsonDocument` field also owns its input and should be disposed. Initialize element fields before writing. A default element is undefined.

The generated JSON writer emits these values directly without surrounding string quotes. A binary operation that reaches a DOM formatter throws `NotSupportedException`. Use a separate binary model if a protocol also needs a binary representation.
