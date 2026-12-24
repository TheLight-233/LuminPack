# ♻️ Reuse & Zero Allocation

[Chinese](reuse.cn.md) · [Back to README](../README.md)

## Reading into existing objects

Pass an existing target by `ref` and a binary read fills the graph you already have:

```csharp
var target = new Message();
LuminPackSerializer.Deserialize(payload, ref target);
LuminPackSerializer.Deserialize(nextPayload, ref target);   // same objects again
```

What is kept:

| Shape | Behavior |
| --- | --- |
| Objects | The root keeps its identity. Non-null nested objects, auto-property storage and constructor-bound members are filled in place. A missing child uses its constructor or `[LuminPackPoolRent]` method. |
| Arrays | Kept when the exact array type and length match. |
| Binary `ReadOnlyCollection<T>` | Next can refill an exact wrapper over a same-length, nonempty `T[]` of supported raw scalars on probed modern CoreCLR layouts. The wrapper and its backing array both show the updated values after the collection payload is checked. Pass a null target to get a separate wrapper and backing array. |
| Binary `ReadOnlyCollection<T>` of strings or objects | With Next, an exact wrapper over an exact `T[]` of the incoming length is filled in place, reusing its elements like a list; aliases to the wrapper and array see the new elements. Other wrappers and lengths are replaced. |
| Binary `Collection<T>`, `ReadOnlyCollectionBuilder<T>` | With Next, an exact `Collection<T>` over an exact `List<T>`, and a `ReadOnlyCollectionBuilder<T>` of strings or objects, keep their storage and reuse existing elements like a list. A derived `Collection<T>` is cleared through its own `ClearItems`. |
| Binary `ObservableCollection<T>` of objects | With Next and a built-in profile, an exact unobserved collection can reuse plain objects and their raw lists by position. Existing references see updates. Pass a null target for independent storage. Listeners and derived collections keep the public reset and add operations. |
| String wrappers with Next | JSON can keep matching string objects in a direct list-backed `Collection<string>` or a `ReadOnlyCollectionBuilder<string>`. An `ObservableCollection<string>` without listeners may reuse a matching prefix in both formats. Binary `ReadOnlyObservableCollection<string>` reads can share strings while giving the new wrapper its own collection. |
| Binary `string[,]` | The default UTF-16 length reader (`LuminPackUtf16LengthOptions`) fills an existing matrix when both dimensions match and both lower bounds are zero. Other profiles and shapes allocate a matrix. Aliases see updates in row-major order. If a record is truncated or exceeds a string limit, only previously decoded slots have been updated. |
| `List<T>` | Keeps its capacity and existing elements; grows when needed and clears removed references when it shrinks. |
| Binary `LinkedList<T>` | With Next, reads each element into the existing node in order, then appends or removes nodes for the new count. |
| `Dictionary<K,V>` | Keeps its comparer and reuses values by matching incoming keys; removed keys disappear after a successful read. |
| Binary `ReadOnlyDictionary<string, int>` and `ReadOnlyDictionary<string, string>` | Next can update the values of an exact wrapper over an exact default-comparer dictionary on supported 64-bit CoreCLR layouts. This applies to 1 to 4,096 keys that match in enumeration order with the built-in UTF-16 length profile. Aliases to the wrapper and backing dictionary see the values after the dictionary read succeeds. Pass a null target to read a separate dictionary. |
| Binary `ReadOnlyDictionary<K,V>` | Otherwise, with Next, the exact `Dictionary<K,V>` behind an exact wrapper is read like a reused dictionary and the wrapper is kept; aliases to the backing dictionary see the update. Other backings are replaced with a new wrapper. |
| `SortedList<K,V>` | Reuses eligible values at the same position when callback-free keys match. String keys use ordinal equality. |
| Binary and JSON `SortedSet<T>` and `SortedDictionary<K,V>` | On supported 64-bit runtimes Next may reuse the nodes of an exact default-comparer tree with at least eight items when the count matches and incoming keys are strictly ordered. Matching strings can keep their references. JSON set reads retain successfully decoded entries on failure. Existing JSON dictionaries and sorted lists stage entries before clearing and preserve value lookup by key if the order changes. A comparer, key or element with user-defined ordering keeps the ordinary path. |
| Binary `SortedList<string, int>` and `SortedList<string, long>` | Next can retain matching string key references in an exact default-comparer list with the same count, from 1 to 4,096 entries, under built-in string profiles on supported runtime layouts. Reuse still clears the list and publishes each complete pair as it reads it. |
| Sequence interfaces (`IEnumerable<T>`, `ICollection<T>`, `IList<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>`) | Reuse an exact `List<T>` or `T[]` behind them, for string, scalar and ordinary object elements. |
| `IDictionary<K,V>`, `IReadOnlyDictionary<K,V>` | Reuse an exact `Dictionary<K,V>` behind them. |
| `HashSet<T>`, `ISet<T>`, `IReadOnlySet<T>` | Next binary reads refill an exact default-comparer `HashSet<T>` in place, growing only when needed. Derived sets and custom comparers keep their replacement path. With built-in length profiles, dense string sets can retain a matched prefix. JSON still publishes an independent set for the interfaces and refills a concrete target. |
| JSON `ReadOnlyDictionary<K,V>` | Always returns a new wrapper and dictionary on success. Next can use an existing exact dictionary as a source of matching strings without modifying the old backing. |
| `PriorityQueue<string, TPriority>` | A supported default numeric heap can reuse strings at the same position in heap enumeration order. An item is enqueued only after reading the complete pair. Unread slots release their references even if the read fails. |
| `ConcurrentQueue<T>` | With Next, the queue is emptied with framework dequeues and refilled, so its last segment is reused instead of a new growth chain. |
| `ConcurrentQueue<string>`, `ConcurrentBag<string>` | With Next and built-in length profiles, matching strings in a bounded prefix may survive a refill. Existing snapshots keep their contents. Failed queue reads and JSON bag reads can leave the completed prefix. A binary bag stays empty on a string decoding failure after clearing. |
| `ConcurrentDictionary<K,V>` | Next can match equal-sized binary records in enumeration order and reuse objects by key. On .NET 9 and later an exact default or ordinal string-key map with more than 64 entries can also match direct scalars or strings by key in fixed UTF-16 length records and built-in JSON objects. A complete match keeps the table. A changed record retains the dictionary and its comparer. Concurrent readers may observe the previous table until publication. |
| Binary `ConcurrentStack<T>` of objects | Next captures the existing objects, clears the stack, reads from the top with object identities aligned from the bottom, then pushes the completed range once. |
| `ConcurrentStack<string>` | Built-in profiles can reuse matching strings from the top of the previous stack in binary and JSON. Each refill builds fresh nodes. |
| Binary `Queue<T>` and `Stack<T>` of strings or objects | With Next, the existing items become seeds: unchanged strings and existing objects are read in place and the backing array is reused. A failed read leaves the collection empty. |
| `Memory<T>`, `ArraySegment<T>` | Reuse array-backed storage of the same length, keeping offset and count. |
| `ReadOnlyMemory<string>` and `ReadOnlySequence<string>` | On modern .NET, built-in binary and JSON string readers can reuse matching strings from an equal-length array slice. They check a prefix of one to 16 items before seeding the rest. Each result owns its backing array. |
| Immutable sets of scalars or strings | Kept when the incoming contents are identical. |
| Immutable dictionaries containing strings | Built-in binary profiles can retain a matching default-comparer map after checking each pair. Pair a string with another string, a character or an integer. Sorted string keys must remain ordered under the current culture. |
| Immutable JSON dictionaries | Trusted built-in profiles may retain a matching map of 16 to 4,096 entries with string, character or integral keys and values. The last value for a repeated key wins. |
| Immutable string lists, queues and stacks, including their interfaces | Built-in binary and trusted UTF-16 JSON profiles may return an existing framework instance after decoding every item and checking the length and contents. A weak reference can supply a candidate even without a destination. |
| Binary `FrozenSet<T>` of supported raw scalars | Next can retain a set after verifying that a prior reuse read on the current thread produced the exact incoming item bytes and order. This optimization applies on supported .NET 10 and 11 runtimes. |
| Frozen sets and dictionaries of text or integral values | Next can reuse a prior framework result after matching 16 to 4,096 decoded entries in their original input order on the same thread. Binary needs at least one string side for this comparison. Raw scalar binary dictionaries can instead match a complete recorded payload of up to 32 KiB. A supplied target must be the previously verified result. |
| Strings | An unchanged string keeps its reference, in every string profile. |
| Union | Only a case of the exact same type is reused; another tag constructs the new case. |
| Version-tolerant objects | Reused, with missing members reset to `default`. |
| Reference-tracked objects | Reused while preserving incoming shared references and cycles. |

On supported modern targets, an exact binary dictionary with its default comparer can refill existing slots when its fixed-width key uses callback-free framework equality and the value formatter supports safe in-place reading. Matching keys retain the destination order. A failed read can expose the completed prefix. User-defined key behavior, custom comparers and unsupported value formatters use staged reconstruction. Empty destinations with callback-free keys can use the checked bulk rebuild for raw pairs.

Derived, covariant and unknown collection implementations are replaced, not inspected. `SortedSet<T>` of mutable reference objects is always rebuilt, because mutating an element that user code re-inserted could corrupt the tree.

When the objects, collection storage and strings already match, repeated reads reach **0 bytes of managed allocation** after warm-up. New objects, larger storage, different array lengths, changed strings, immutable framework values and user callbacks still allocate.

### Rules to know

- Reuse is not transactional. If a read fails, or a callback throws, members already read stay updated.
- An ordinary `null` object record leaves a supplied root untouched. Specialized modes and collections follow their own null rules.
- If two members of your target share one instance, both reads fill that same instance. Declare `[LuminPackOption(TrackReferences = true)]` when the incoming identities must be reconstructed.

## Binary object matrix reuse

With the Next generator on .NET 8 or later, a binary `T[,]` of ordinary objects reuses the existing objects of its destination matrix. To replace the matrix on every read instead, set `ReuseRectangularArraySlots = false` on the element class.

```csharp
[LuminPackable, LuminPackOption(ReuseRectangularArraySlots = false)]
public sealed partial class Cell
{
    public List<int> Samples = new();
}
```

Pass the existing matrix by `ref`, or keep it in an object passed by `ref`. The reader checks the shape and count before updating slots in row-major order. The destination must have the exact array type, the incoming dimensions and two zero lower bounds. Aliases can see the completed prefix if a later slot fails. As with arrays and lists, slots that share one mutable object observe the last record read into it, so give each slot its own mutable objects, including nested collections. Multiple slots can share immutable values such as strings.

The option applies to ordinary object element types with no inherited payload storage, selected constructor, callbacks or pool rent. The original replacement path handles other array ranks, new destinations and targets that fail the shape or type checks. This option applies only to binary reads.

## Binary nullable matrix reuse

With Next on .NET 8 or later, a statically bound `Deserialize(ReadOnlySpan<byte>, ref value)` call can reuse a standalone nullable rectangular array in trusted reads with fixed `Native` or `Tagged` storage. The target needs the same dimensions, zero lower bounds and storage disjoint from the complete input span. The reader validates the block before updating the slots. All existing aliases see the new values, including slots set to null, after a successful read.

## JSON reads

JSON accepts the same `ref` usage:

```csharp
var target = new Message();
LuminPackSerializer.DeserializeJson(json, ref target);
LuminPackSerializer.DeserializeJson(nextJson, ref target);
```

The concrete and generic overloads accept a `string`, `ReadOnlySpan<char>`, `ReadOnlySpan<byte>` or `LuminBufferWriter`. They reuse existing objects, including private storage and constructor-bound members, nested objects, list elements, exact arrays of the same length, and dictionary values matched by incoming keys. Sequence interfaces reuse exact `List<T>` or array storage; dictionary interfaces reuse an exact `Dictionary<K,V>`. Mutable array-backed `Memory<T>` and `ArraySegment<T>` retain their slices when lengths match. An existing pooled instance is filled without another rent. Union cases reuse only an exact matching case, and reference-tracked objects reconstruct incoming shared references and cycles.

Binary and JSON reads can reuse the current framework instance for a repeated canonical culture name on validated .NET 10 and 11 CoreCLR runtimes. Each thread retains one name of at most 85 characters and at most one read-only culture. Only an ASCII name confirmed in the framework's name cache is admitted. A weak reference to that cache detects `CultureInfo.ClearCachedData()`; a miss uses `CultureInfo.GetCultureInfo`.

Unchanged strings keep their references after JSON decoding, including escaped text, in UTF-8 and UTF-16. Matching object, list, array and string graphs can be read without managed allocations after warm-up; text transcoding, changed strings, different shapes, deep grammar storage and user code may allocate. After parsing JSON into a concrete `ImmutableSortedSet<T>`, .NET 10 and later can link a balanced frozen tree from two or more strictly ascending elements. Enums and non-generic comparable CoreLib value types use their default ordering. Strings must be non-null and use an ordinary current culture. User comparisons, duplicates, unordered input and unavailable tree bindings use the builder.

JSON `null` clears the supplied reference. Missing object members reset to `default` on an existing target. Fresh reads retain their constructor selection and existing missing-member behavior. Lists remove trailing elements, and dictionaries remove old keys after reading the incoming entries. Reuse is not transactional: nested objects and storage already visited can remain changed after a failure. Encoding, syntax validation and document-end checks still apply to the whole document.

## Instance pools

A static method marked `[LuminPackPoolRent]` supplies new instances instead of `new`:

```csharp
[LuminPackable]
public partial class Bullet
{
    public float X, Y;

    [LuminPackPoolRent]
    public static Bullet Rent() => BulletPool.Rent();
}
```

For ordinary (`Object` mode) types, both binary and JSON reads rent an instance whenever a new one is needed, then enter the same reuse path used by `ref` reads. This includes the APIs without `ref`, such as `Deserialize<T>(payload)` and `DeserializeJson<T>(json)` after explicit/Custom registration, as well as missing child objects. Anything the rented object still holds (lists, children, strings) is reused, so a warm pool with matching storage can give allocation-free reads without an explicit `ref` target too.

LuminPack only rents. Returning instances is your application's job. Passing an already rented instance by `ref` reuses it without renting another one.

## Output buffers

`LuminBufferWriter` stores its data in a pooled managed array. Always dispose it, or return a rented one to its pool:

```csharp
using var buffer = new LuminBufferWriter(true);
LuminPackSerializer.Serialize(value, buffer);
ReadOnlySpan<byte> bytes = buffer.GetSpan();
```

Writes into a buffer you own append at its cursor; see [Getting started](getting-started.md#reusing-a-buffer) for the reset methods. The `byte[]`, `string`, stream and `IBufferWriter<byte>` overloads manage their own pooled buffers.
