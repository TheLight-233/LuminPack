# 🎯 定义类型

[English](defining-types.md) · [返回 README](README.cn.md)

## `[LuminPackable]`

给 `class`、`abstract class`、`struct`、`record`、`record struct` 或 `interface` 标记 `[LuminPackable]`，源代码生成器就会在编译期为它生成二进制和 JSON 读写代码。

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

Union 的根类型、它的所有 case 以及外层包含类型都必须声明为 `partial`，生成器才能生成虚方法派发（否则报 `LuminPack035`）。其他类型也建议声明为 `partial`。

在默认模式下，不含引用字段的 struct 或 record struct（C# 非托管类型）直接按内存复制。这类结构体的存储方式见 [32/64 位结构体布局](options.cn.md#struct-layout)。

在 `[LuminPackOption]` 中设置 `GeneratorType`，以选择 `[LuminPackable]` 类型的数据表示。

| 模式 | 用途 |
| --- | --- |
| `Default`（默认） | 按位置写成员，省去每个字段的标签，适合结构稳定的模型。 |
| `Version` | 按名称识别成员，可以增删、重排、重命名字段。见[版本容忍](versioning.cn.md)。 |
| `Protobuf` | 用 `LuminPackOrder` 显式指定字段号，直接读写 [Protobuf 消息](protobuf.cn.md)。 |
| `Custom` | 使用你手写的静态读写方法。见[自定义格式化器](custom-formatters.cn.md)。 |

如果需要共享对象与循环，可在使用 `Default` 或 `Version` 的类上设置 `[LuminPackOption(TrackReferences = true)]`。见[引用跟踪](versioning.cn.md#reference-tracking)。

## 成员

默认序列化公共实例字段和公共自动属性（包括 setter 为 private 的属性）。计算属性没有存储，不会被序列化。

| 特性 | 作用 |
| --- | --- |
| `[LuminPackIgnore]` | 排除一个公共成员。 |
| `[LuminPackInclude]` | 纳入 private 或 protected 的字段、属性。 |
| `[LuminPackOrder(n)]` | 指定写入顺序。在 Protobuf 模式下，`n` 是必填的字段号。CLR 内存布局保持不变。 |
| `[LuminPackableObject]` | 调用成员类型自己的完整格式化器，而不是把它的成员内联展开。用于 `Custom` 等专用类型的成员。 |
| `[LuminPackCompress]` | 用 LuminPack LZ 压缩支持的非托管数组或 span 成员。 |
| `[LuminPackDelegate]`、`[LuminPackStaticDelegate]`、`[LuminPackSingletonDelegate]` | 把单个成员交给你自己的方法处理，方法可以在实例、静态类型或单例上。 |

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

`Default` 模式按位置写成员：先父类后子类，按声明顺序或 `LuminPackOrder` 顺序。读取方必须使用相同的成员和顺序。一个对象可以有 0 到 249 个成员。

`[LuminPackInclude]` 在每一层嵌套都有效：嵌套类型中标了 `[LuminPackInclude]` 的私有成员会按同样规则纳入。私有成员由生成的代码直接访问，从不使用反射，在 .NET Standard 2.1 和新版 .NET 上都一样。

### 构造

LuminPack 不要求无参构造函数。标了 `[LuminPackConstructor]` 的构造函数（或自动选中的构造函数）的参数名必须与被序列化的成员同名，读取时这些成员作为参数传入。读入已有对象时（见[复用](reuse.cn.md)）根对象完全不会被构造。

Next 可通过序列化存储初始化 C# `required` 字段和自动属性。如果必需成员由选定的构造函数负责，或者新实例需要保留字段读取前的初始值，请由构造函数初始化全部必需成员，并为该构造函数添加 `[SetsRequiredMembers]`。无法安全生成初始化器时，Next 会在对应成员处报告 `LuminPack124`。

标了 `[LuminPackPoolRent]` 的静态方法会在需要实例时代替 `new`。对 `Default` 模式类型的二进制读取，租到的对象随后被原地填充，和读入已有对象完全一样，因此它原本持有的内容（List、子对象、字符串）都会被复用：

```csharp
[LuminPackPoolRent]
public static Player Rent() => PlayerPool.Rent();
```

LuminPack 不会把实例还回你的池；池和归还策略由应用自己负责。

### 回调

下列特性标记二进制读写前后执行的实例方法或静态方法。

```csharp
[LuminPackOnSerializing]   public void BeforeWrite() { }
[LuminPackOnSerialized]    public void AfterWrite() { }
[LuminPackOnDeserializing] public static void BeforeRead() { }
[LuminPackOnDeserialized]  public void AfterRead() { }
```

每个阶段先调用静态回调，再调用实例回调。两组都按基类到派生类的顺序执行。基类虚方法及其重写带有同一回调特性时，每个阶段调用一次。读前实例回调在复用目标或解码成员前已经创建的类实例上执行。新记录需要用解码结果构造时，先执行静态读前回调，构造完成后执行读后回调。启用引用追踪的对象只在首次完整记录上执行回调。

## 大小担保

如果一个类型的完整二进制长度有已知上限，`[LuminPackBounded(maxBytes)]` 让生成代码一次性预留这个上限，并去掉内部所有容量检查。这种元素组成的集合也只预留一次 `count * maxBytes`。

```csharp
[LuminPackable, LuminPackBounded(128)]
public sealed partial class SmallRecord
{
    public int Id;
    public string Label = "";      // 本应用中最多 10 个字符
    public int[] Values = [];      // 本应用中最多 16 个元素
}
```

上限要覆盖记录头和所有嵌套数据，并且在该类型用到的每种字符串选项下都成立。这是你做出的担保：担保错误可能写出缓冲区边界。游标仍按实际长度前进，数据格式不变。没有可靠上限的类型不要使用。

## 内置支持的类型

除 `[LuminPackable]` 类型外，以下类型内置支持二进制和 JSON：

| 类别 | 类型 |
| --- | --- |
| 基础类型 | `sbyte`、`byte`、`short`、`ushort`、`int`、`uint`、`long`、`ulong`、`nint`、`nuint`、`float`、`double`、`decimal`、`bool`、`char`、枚举 |
| .NET 8+ 标量 | `Half`、`Int128`、`UInt128`、`Rune`、`DateOnly`、`TimeOnly` |
| 时间与标识 | `Guid`、`DateTime`、`DateTimeOffset`、`TimeSpan`、`TimeZoneInfo` |
| 数学 | `BigInteger`、`Complex`、`Vector2`、`Vector3`、`Vector4`、`Quaternion`、`Plane`、`Matrix3x2`、`Matrix4x4` |
| 文本与系统 | `string`、`StringBuilder`、`Uri`、`Version`、`Type`、`BitArray`、`CultureInfo` |
| 索引 | `Index`、`Range` |
| 包装类型 | `Nullable<T>`、`Lazy<T>`、`KeyValuePair<K,V>`、`Tuple<...>` 和 `ValueTuple<...>`（1 到 7 项） |
| 内存 | `T[]`、多维数组、`Memory<T>`、`ReadOnlyMemory<T>`、`ArraySegment<T>`、`ReadOnlySequence<T>` |
| 集合 | `List<T>`、`LinkedList<T>`、`Queue<T>`、`Stack<T>`、`HashSet<T>`、`SortedSet<T>`、`PriorityQueue<T,P>`、`Dictionary<K,V>`、`SortedDictionary<K,V>`、`SortedList<K,V>`、`ReadOnlyDictionary<K,V>` |
| 并发集合 | `ConcurrentBag<T>`、`ConcurrentQueue<T>`、`ConcurrentStack<T>`、`ConcurrentDictionary<K,V>`、`BlockingCollection<T>` |
| ObjectModel | `Collection<T>`、`ReadOnlyCollection<T>`、`ObservableCollection<T>`、`ReadOnlyObservableCollection<T>` |
| Immutable 与 Frozen | `ImmutableArray`、`ImmutableList`、`ImmutableQueue`、`ImmutableStack`、`ImmutableDictionary`、`ImmutableHashSet`、`ImmutableSortedDictionary`、`ImmutableSortedSet`、`ReadOnlyCollectionBuilder`、`FrozenDictionary`、`FrozenSet`（.NET 8+） |
| 接口 | `IEnumerable<T>`、`ICollection<T>`、`IReadOnlyCollection<T>`、`IList<T>`、`IReadOnlyList<T>`、`ISet<T>`、`IReadOnlySet<T>`、`IDictionary<K,V>`、`IReadOnlyDictionary<K,V>`、`ILookup<K,V>`、`IGrouping<K,V>` 以及 `IImmutable*` 接口 |

对于具体的 `ConcurrentBag<T>`，Next 按一次 `ToArray()` 快照的逆序写入二进制和 JSON。在同一线程依次加入 `0`、`1`、`2` 时，JSON 为 `[0,1,2]`。在 .NET 上，读取时按顺序加入元素即可重建原快照。多个生产者没有全局插入顺序。通过可枚举接口序列化时遵循相应接口的遍历顺序。

具体类型 `ConcurrentStack<T>` 在二进制和 JSON 中都先写栈顶元素。依次压入 `0`、`1`、`2` 时，JSON 为 `[2,1,0]`。反序列化后第一次弹出得到 `2`。

引擎和 UI 的值类型（Unity、MonoGame、WPF、Avalonia、MAUI、SkiaSharp、System.Drawing、ASP.NET Core）由 [README](README.cn.md#-平台扩展包) 中列出的可选平台包提供。

JSON 中的 `Index` 使用有符号整数。从起点计算的索引直接使用其数值，从末尾计算的索引使用其数值的按位取反，因此 `^0` 表示为 `-1`。`Range` 使用包含两个索引的数组，顺序为起点、终点。

### List 派生类

在基类为闭合 `List<T>` 的普通 `[LuminPackable]` 类上标记 `[LuminPackOption(IncludeCollectionBase = true)]`，即可同时序列化继承的元素与声明的成员。此选项适用于未启用引用追踪的 `GeneratorType.Default` 类。反序列化时可填充已有的派生类实例。

二进制写入在声明成员之后追加基类列表记录。二进制读写两端应使用相同的选项。JSON 将列表元素写入 `$items` 属性。

当前程序集源码中闭合的 `List<T>` 或 `SortedDictionary<TKey, TValue>` 派生类，如果具有可访问的无参构造函数且没有新增实例存储，可以自动使用框架集合格式。显式注册的格式化器优先。
