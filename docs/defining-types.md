# 🎯 Defining Types

[Chinese](defining-types.cn.md) · [Back to README](../README.md)

## `[LuminPackable]`

Mark a `class`, `abstract class`, `struct`, `record`, `record struct` or `interface` with `[LuminPackable]`. The source generator then emits its binary and JSON operations at compile time.

```csharp
using LuminPack.Attribute;

[LuminPackable]
public partial class Player
{
    public int Id;
    public string Name { get; set; } = "";
    public List<int> Scores = new();
}
```

Union roots and their cases, together with every containing type, must be `partial` so that virtual dispatch can be generated (diagnostic `LuminPack035`). Declaring other types `partial` is recommended.

In Default mode, a struct or record struct that contains no references (a C# unmanaged type) is copied directly from memory. See [32/64-bit struct layouts](options.md#struct-layout) for the storage choices of such structs.

Set `GeneratorType` in `[LuminPackOption]` to select the representation of a `[LuminPackable]` type.

| Mode | Use |
| --- | --- |
| `Default` (default) | Positional members with no per-field tags. Use it for stable models. |
| `Version` | Members identified by name; fields can be added, removed, reordered and renamed. See [Version tolerance](versioning.md). |
| `Protobuf` | Read and write [Protobuf messages](protobuf.md) using explicit `LuminPackOrder` field numbers. |
| `Custom` | Your own static read/write methods. See [Custom formatters](custom-formatters.md). |

For shared objects and cycles, set `[LuminPackOption(TrackReferences = true)]` on a class in `Default` or `Version` mode. See [reference tracking](versioning.md#reference-tracking).

## Members

By default, public instance fields and public auto-properties (including those with a private setter) are serialized. Computed properties have no storage and are never serialized.

| Attribute | Effect |
| --- | --- |
| `[LuminPackIgnore]` | Excludes a public member. |
| `[LuminPackInclude]` | Includes a private or protected field or property. |
| `[LuminPackOrder(n)]` | Sets the write order. In Protobuf mode, `n` is the required field number. The CLR layout stays unchanged. |
| `[LuminPackableObject]` | Calls the member type's own complete formatter instead of inlining its members. Use it for `Custom` and other specialized members. |
| `[LuminPackCompress]` | Compresses a supported unmanaged array or span member with LuminPack LZ. |
| `[LuminPackDelegate]`, `[LuminPackStaticDelegate]`, `[LuminPackSingletonDelegate]` | Routes one member through your own method on an instance, a static type, or a singleton. |

```csharp
[LuminPackable]
public partial class Inventory
{
    [LuminPackInclude] private int _version;
    [LuminPackIgnore] public int CachedTotal;

    [LuminPackOrder(1)] public string Owner = "";
    [LuminPackOrder(0)] public long Id;
}
```

The `Default` mode writes members by position, parents before children, in declaration order or `LuminPackOrder` order. A reader must use the same members in the same order. An object can have 0 to 249 members.

`[LuminPackInclude]` works at every nesting level: private members of a nested type marked `[LuminPackInclude]` are picked up the same way. Private members are accessed by generated code, never by reflection, on .NET Standard 2.1 and modern .NET alike.

### Construction

LuminPack does not require a parameterless constructor. A constructor marked `[LuminPackConstructor]`, or otherwise the selected constructor, must name its parameters after serialized members; those members are passed to it. Deserialization into an existing object (see [Reuse](reuse.md)) does not construct the root at all.

Next can initialize C# `required` fields and auto-properties from serialized storage. If the selected constructor owns a required member, or a fresh instance needs an initial value that must survive until the first field read, have the constructor initialize all required members and mark it with `[SetsRequiredMembers]`. Next reports `LuminPack124` at the affected member when it cannot generate the initializer safely.

A static method marked `[LuminPackPoolRent]` replaces `new` whenever an instance is needed. In binary reads of `Default`-mode types the rented object is then filled in place, exactly like a read into an existing object, so anything it already holds (lists, child objects, strings) is reused:

```csharp
[LuminPackPoolRent]
public static Player Rent() => PlayerPool.Rent();
```

LuminPack never returns instances to your pool; your application owns the pool and its return policy.

### Callbacks

These attributes mark instance or static methods that run around binary reads and writes.

```csharp
[LuminPackOnSerializing]   public void BeforeWrite() { }
[LuminPackOnSerialized]    public void AfterWrite() { }
[LuminPackOnDeserializing] public static void BeforeRead() { }
[LuminPackOnDeserialized]  public void AfterRead() { }
```

At each phase, static callbacks run first, then instance callbacks. Each group runs from the base type to the derived type. A virtual callback runs once, even when its override is also attributed. A before-read instance callback runs on a reused target or on a new class instance available before decoding its members. A fresh record constructed from decoded arguments receives the static before-read callbacks and the after-read callbacks. Reference-tracked objects run callbacks on their first full record.

## Size guarantees

When the complete binary size of a type has a known upper bound, `[LuminPackBounded(maxBytes)]` lets the generated code reserve that bound once and drop every inner capacity check. A collection of such elements reserves `count * maxBytes` once.

```csharp
[LuminPackable, LuminPackBounded(128)]
public sealed partial class SmallRecord
{
    public int Id;
    public string Label = "";      // at most 10 characters in this application
    public int[] Values = [];      // at most 16 elements in this application
}
```

The bound covers headers and all nested data under every string option the type is used with. It is your guarantee: a wrong bound can write past the buffer. The cursor still advances by the actual size, and the wire format is unchanged. Do not use it for types without a reliable limit.

## Supported types

Besides `[LuminPackable]` types, these are built in, for binary and JSON:

| Category | Types |
| --- | --- |
| Primitives | `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `nint`, `nuint`, `float`, `double`, `decimal`, `bool`, `char`, enums |
| .NET 8+ scalars | `Half`, `Int128`, `UInt128`, `Rune`, `DateOnly`, `TimeOnly` |
| Time and identity | `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `TimeZoneInfo` |
| Numerics | `BigInteger`, `Complex`, `Vector2`, `Vector3`, `Vector4`, `Quaternion`, `Plane`, `Matrix3x2`, `Matrix4x4` |
| Text and system | `string`, `StringBuilder`, `Uri`, `Version`, `Type`, `BitArray`, `CultureInfo` |
| Indexing | `Index`, `Range` |
| Wrappers | `Nullable<T>`, `Lazy<T>`, `KeyValuePair<K,V>`, `Tuple<...>` and `ValueTuple<...>` (1 to 7 items) |
| Memory | `T[]`, multidimensional arrays, `Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, `ReadOnlySequence<T>` |
| Collections | `List<T>`, `LinkedList<T>`, `Queue<T>`, `Stack<T>`, `HashSet<T>`, `SortedSet<T>`, `PriorityQueue<T,P>`, `Dictionary<K,V>`, `SortedDictionary<K,V>`, `SortedList<K,V>`, `ReadOnlyDictionary<K,V>` |
| Concurrent | `ConcurrentBag<T>`, `ConcurrentQueue<T>`, `ConcurrentStack<T>`, `ConcurrentDictionary<K,V>`, `BlockingCollection<T>` |
| Object model | `Collection<T>`, `ReadOnlyCollection<T>`, `ObservableCollection<T>`, `ReadOnlyObservableCollection<T>` |
| Immutable and frozen | `ImmutableArray`, `ImmutableList`, `ImmutableQueue`, `ImmutableStack`, `ImmutableDictionary`, `ImmutableHashSet`, `ImmutableSortedDictionary`, `ImmutableSortedSet`, `ReadOnlyCollectionBuilder`, `FrozenDictionary`, `FrozenSet` (.NET 8+) |
| Interfaces | `IEnumerable<T>`, `ICollection<T>`, `IReadOnlyCollection<T>`, `IList<T>`, `IReadOnlyList<T>`, `ISet<T>`, `IReadOnlySet<T>`, `IDictionary<K,V>`, `IReadOnlyDictionary<K,V>`, `ILookup<K,V>`, `IGrouping<K,V>` and the `IImmutable*` interfaces |

For a concrete `ConcurrentBag<T>`, Next writes the reverse of a single `ToArray()` snapshot in binary and JSON. A bag filled on one thread with `0`, `1`, `2` writes `[0,1,2]` in JSON. Adding the decoded elements in sequence reconstructs the snapshot on .NET. Multiple producers have no global insertion order. Serializing through an enumerable interface follows that interface's traversal.

A concrete `ConcurrentStack<T>` stores its top element first in both binary and JSON. Pushing `0`, `1`, `2` produces `[2,1,0]` in JSON. The next pop after deserialization returns `2`.

Engine and UI value types (Unity, MonoGame, WPF, Avalonia, MAUI, SkiaSharp, System.Drawing, ASP.NET Core) are provided by the optional platform packages listed in the [README](../README.md#-platform-packages).

In JSON, `Index` uses a signed integer. An index from the start uses its value and an index from the end uses the bitwise complement of its value, so `^0` is `-1`. A `Range` uses a two-element array of these indexes in start and end order.

### List subclasses

Apply `[LuminPackOption(IncludeCollectionBase = true)]` to an ordinary `[LuminPackable]` class with a closed `List<T>` base to serialize its elements alongside its declared members. This option is for `GeneratorType.Default` without reference tracking. Reads refill the existing derived instance when one is available.

Binary writes append the base list record after the declared members. Use the same option at both binary endpoints. JSON writes the elements in the `$items` property.

A closed `List<T>` or `SortedDictionary<TKey, TValue>` subclass defined in your source can use the framework collection format automatically if it has an accessible parameterless constructor and adds no instance storage. An explicitly registered formatter takes precedence.
