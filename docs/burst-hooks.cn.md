# Core 可选原生内核

[English](burst-hooks.md)

`LuminPack.Core.LuminPackBurst` 只在 `NETSTANDARD2_1` 下编译。新版 .NET 资产既没有这张表，也没有对应的调用点检查，保留原生 SIMD 派发。Core 不依赖 Unity/Burst，也不会自动安装任何后端。可选的 `LuminPack.Burst` 扩展导入 Unity 后，会在场景加载前注册其可用的后端。

设置 `KernelTable.Version = LuminPackBurst.AbiVersion`，填入支持的 Cdecl 指针，其余槽位保持 null，然后调用 `Register`。ABI 版本 11 增加下表中的记录、JSON、批量复制和布局内核。版本 10 支持带填充键值对的打包与解包，以及等宽键值数组的交织与拆分。版本 9 增加已验证的集合存储传输和十进制数字归约。版本 8 包含 DOM 扫描和字面量比较。版本 7 包含 Unicode 转义组、带连字符的 GUID、只读 Boolean 校验、整数绝对值处理和长输入 XXH3 累加。版本 6 新增两个只读 JSON 字符串扫描槽位。版本 5 新增融合 Boolean 字节复制校验槽位。版本 4 保留 UTF-8/UTF-16 JSON 结构容量扫描槽位。版本 3 注册保留紧凑 Latin-1 和预规划布局槽位；版本 2 保留原有槽位。旧版本注册会禁用其版本之后新增的槽位。不要把这个托管结构当作无版本的原生内存块传递。没有兼容后端的平台不注册这张表。缺失的槽位保留原有的标量/平台路径。布局转换返回 0 时，剩余工作交给原有的逐字段代码。

注册会复制并原子地发布一个不可变的表快照。之后修改调用方的表不会产生影响。每次调用都会捕获自己的快照。`Clear()` 停止后续发布；它不会等待正在进行的调用结束，也不会卸载原生代码。在捕获的调用结束之前，原生代码以及任何委托/编译器所有者都必须保持存活。卸载或替换请使用应用控制的静止点。内核不得保留指针、调用托管回调、跨 ABI 抛出异常，或递归调用自己的派发器。

预规划布局后端共享 `LuminKernelPolicy.UseNativeLayout`：少于 512 个元素的批次在创建原生描述符之前保留 Core 原有的字节段或生成的逐字段路径。这只决定原生边界的适用条件；新版 .NET 的直接向量路径保留其原有的完整访问余量。`LuminLayout` 转换器和 `LuminPortable` 打包/解包入口都缓存各自方向的规划。可移植工厂保留原有的四段宽元素适用条件和保守的完整向量余量；通用转换器保留自己原有的三段适用条件。原有的基于偏移的槽位对版本 2 注册仍然可用。

所有槽位都使用 `delegate* unmanaged[Cdecl]`。`int`、`uint` 是有符号/无符号 32 位整数，`char` 是 UTF-16 码元，`byte` 是 8 位。布尔结果为 0/1。参数顺序如下：

| 槽位 | 参数与结果 |
| --- | --- |
| `Copy` | `byte* destination, byte* source, uint bytes -> int`。ABI 版本 2 完成时返回 1，或者不写任何内容返回 0，交回 Core 原有的 `Unsafe.CopyBlockUnaligned` 回退。Core 只在 64 位上派发 16..32 字节；32 位固定存储和更大的范围保留原生块复制。`LuminKernelPolicy` 将共享短复制路径限制在 32 字节以内。 |
| `Equal` | `byte* left, byte* right, uint bytes -> int`。普通的完整字节相等比较；绝不用于认证标签。 |
| `Utf8Encode` | `char* source, int characters, byte* destination, int capacity, int* consumed, int* written, uint flags -> int`。标志 1 允许替换非法输入；标志 2 表示最后一块输入。计数分别为输入字符数/输出字节数。 |
| `Utf8Decode` | `byte* source, int bytes, char* destination, int capacity, int* consumed, int* written, uint flags -> int`。标志相同；计数分别为输入字节数/输出字符数。从 ABI 7 开始，标志位 2（值 4）允许后端在未发布的字符串内暂存向量。只有严格模式的最终块可以使用它。Core 校验完整输入和精确输出长度后才发布结果。普通目标缓冲区不设置此位。 |
| `Utf8Equal` | `byte* source, int bytes, char* candidate, int characters -> int`。只有合法的规范 UTF-8 恰好解码为 candidate 时为真。拒绝超长编码、代理标量、不完整序列和超范围标量。 |
| `AsciiEncode` | `char* source, int characters, byte* destination, uint flags -> int`。容量至少为 `characters`。写入前校验全部输入。拒绝非 ASCII；标志 1 还拒绝 0x20 以下的控制字符、引号和反斜杠。返回假时不写任何内容。不添加引号或终止符。 |
| `Layout` | `byte* source, byte* destination, int count, int sourceStride, int destinationStride, int* sourceOffsets, int* destinationOffsets, int semanticBytes -> int`。偏移对按声明顺序描述语义字节。返回 `[0,count]` 内的完整元素前缀；之后的元素保持不动。后面重叠的字段优先。不访问完整源/目标元素之外的任何字节。 |
| `CountMatch` | `byte* left, byte* right, uint maximum -> uint`。返回 `[0,maximum]` 内的完全相等前缀长度。输入可以重叠且保持只读。 |
| `CopyMatch` | `byte* destination, uint bytes, uint backwardDistance -> void`。正的向后引用和完整输出由解析器校验。按逻辑字节递增顺序展开：短周期需要反复重叠的语义，不能用 memcpy/memmove。 |
| `ChaCha20` | `uint* state, byte* output, int blocks -> void`。16 个状态字保持不变。blocks 为 1/2/4，输出有 `64 * blocks` 字节。连续的块以原有的 32 位回绕语义递增第 12 个字；保持 RFC 字节序。 |
| `Xor` | `byte* output, byte* input, byte* keystream, uint bytes -> void`。完整范围；支持输入与输出完全别名。 |
| `IsLatin1` | `char* source, int characters -> int`。检查整个范围内码元是否都不超过 U+00FF，不写内容。 |
| `NarrowLatin1` | `char* source, byte* destination, int characters -> int`。输出能容纳每个字符。返回 1 表示所有码元都已窄化。返回 0 表示存在无法表示的码元，可能已写出一段窄化前缀，与 Core 现有契约一致；记录写入器会用原始 UTF-16 覆盖该前缀。 |
| `WidenLatin1` | `byte* source, char* destination, int characters -> void`。完整输入和未发布的输出范围；逐字节精确展宽。 |
| `Latin1Equal` | `byte* source, char* candidate, int characters -> int`。长度相同的完整范围；把负载字节与 UTF-16 码元逐一比较，不按 UTF-8 解释。 |
| `LayoutPlanned` | `byte* source, byte* destination, int count, LuminLayoutPlan* plan -> int`。固定的、进程内不可变的描述符包含 Core 预先计算的步长、掩码和完整访问余量。返回 `[0,count]` 内的完整前缀。Core 用原有的字节段处理尾部。版本 2 注册禁用这个追加的槽位。 |
| `JsonArrayHintUtf8` | `byte* source, int bytes, uint flags -> int`。只读输入从数组开始括号之后开始。flags 为 0 时统计外层元素，为 1 时统计仅含标量、字符串或 null 的键值对数组。返回结构数量；无法估算时返回 -1。 |
| `JsonArrayHintUtf16` | `char* source, int characters, uint flags -> int`。完整 UTF-16 码元上的同一合同；Burst 使用 ABI 等价的 `ushort*` 签名。 |
| `CopyBooleans` | `byte* source, byte* destination, int length -> int`。Core 只分派已经校验且至少有 128 字节的区间。内核复制所有字节。每个字节为 0 或 1 时返回 1，存在大于 1 的字节时返回 0。回退时先返回 -1，不写入目标。支持完全原位操作，部分重叠由 Core 在调用前处理。 |
| `JsonLiteralUtf8` | `byte* source, int bytes -> int`。返回第一个双引号、反斜杠或小于 0x20 的字节的下标。全部为普通内容时返回字节数，拒绝处理时返回 -1。 |
| `JsonLiteralUtf16` | `char* source, int characters -> int`。返回值按完整 UTF-16 码元计数。Burst 使用等价的 `ushort*` 签名。 |
| `JsonDocumentUtf8` | `byte* source, int bytes, int* high -> int`。返回首个引号、反斜杠或控制字节的位置，无停止符返回 -1，拒绝返回 -2。可能含有非 ASCII 字节时写入 1，否则写入 0。 |
| `JsonMatchUtf16` | `char* source, char* query, int units -> int`。两个窗口都包含指定数量的码元。返回首个反斜杠的位置或完整匹配长度，不匹配返回 -1，拒绝返回 -2。 |
| `JsonUnicode` | `byte* input, int length, byte* output, int capacity, int step, int* written -> int`。step 为 1 或 2，长度、容量、返回值和写入量均使用相应的 UTF-8 或 UTF-16 码元。每次验证四个转义，共 24 个输入码元。输出不可重叠，每组预留 12 字节或 4 个 UTF-16 码元。只提交完整组，遇到无效组时停止。拒绝时不写入输出，返回值和写入量均为 0。 |
| `JsonGuid` | `byte* input, int length, int step, byte* output -> int`。解析 36 个 UTF-8 或 UTF-16 码元。成功时写入 16 个小端 GUID 字节并返回 1，失败时不写入并返回 0。 |
| `ValidateBooleans` | `byte* input, int length -> int`。只读检查全部字节是否为 0 或 1。是则返回 1，否则返回 0，拒绝时返回 -1。 |
| `IsZeroMagnitude` | `byte* input, int length -> int`。检查整数绝对值的完整四字节组是否全零。结果约定同上。 |
| `ComplementMagnitude` | `byte* input, byte* output, int length -> int`。进位处理结束后，逐位取反剩余的完整四字节组。成功时返回 1，拒绝时不写入并返回 0。输入输出不重叠。 |
| `XxHash3Accumulate` | `byte* input, uint length, byte* secret, ulong* lanes -> int`。仅用于超过 240 字节的输入。读取标准的 192 字节常量表，更新 8 个已初始化的累加器。成功返回 1，拒绝时保留初始值并返回 0。Core 执行最终合并。 |
| `TransferCollection` | `byte* source, byte* destination, int count, int operation -> int`。两个范围必须完整且互不重叠。操作 0 将 16 字节条目的高 8 字节打包，1 反向展开并清零元数据，2 从首个键开始将步长 24 的条目压为 12 字节（末对由 Core 写入），3 从步长 12 的条目偏移 8 处取 4 字节。负值 −1、−2、−4、−8、−16 按对应宽度反转元素。成功返回 1，拒绝返回 0 且不写入。 |
| `JsonDigits` | `byte* input, int length, int point, ulong* result -> int`。整数的 point 为 −1，长度为 16 个 UTF-8 字节或 32 个 UTF-16 字节。带小数点的窗口为 17 个 UTF-8 字节，point 取 0 至 15。小端序下，所有 16 个数字均通过校验后写入无符号值并返回 1。其余情况不写入并返回 0。 |
| `PaddedPairs` | `byte* input, byte* output, int count, int stride, int keyOffset, int keyWidth, int valueOffset, int valueWidth, int expand -> int`。Core 核实真实字段偏移、宽度与范围。存储步长为 4、8 或 16 字节。两个字段互不重叠且有填充。输入与输出必须分离。expand 为 0 时按键、值顺序打包，1 时反向展开。线格式每对占 keyWidth + valueWidth 字节。成功返回 1，拒绝时返回 0 且不写入。 |
| `InterleavedPairs` | `byte* payload, byte* keys, byte* values, int count, int width, int split -> int`。每个字段宽 1、2、4 或 8 字节。payload 长度为 count × 2 × width 字节，与两个数组分离。split 为 0 时将键值交织写入 payload，1 时拆分到互不重叠的数组。返回已完成的键值对数量，拒绝时返回 0 且不写入。Core 处理尾部并更新游标。 |
| `CopyPayload` | `byte* destination, byte* source, uint count, int collection -> int`。复制互不重叠的复用块，集合传 1。完成返回 1，拒绝时返回 0 且不写入。 |
| `Utf16Record` | `ushort* input, int length, byte* output -> int`。每单元预留两字节。返回原始或紧凑记录头，拒绝时返回 0 且不写入。 |
| `MaskedEqual` | `byte* input, byte* expected, byte* mask, int length -> int`。对输入逐字节按位与掩码后比较预期值。相等返回 1，否则返回 0。 |
| `CopyRows` | `int* input, int* output, int count, int delta -> int`。复制 16 字节行，只给首个整数加上位移，返回完成的行数。 |
| `Utf16Equal` | `byte* input, ushort* candidate, int length -> int`。比较等长的原始记录和候选字符串。相等返回 1，否则返回 0。 |
| `JsonEscaped` | `byte* input, int length, int step, int* probe -> int`。从反斜杠开始扫描，步长为 1 或 2 字节。返回已扫描字节数，报告下次探测距离的单元数。Core 校验转义。 |
| `GroupedLayout` | `byte* input, byte* output, int count, int sourceStride, int destinationStride, int* sourceOffsets, int* destinationOffsets, int offsetCount -> int`。用已验证的字节偏移转换至少 512 个元素的分离窗口。返回已完成的元素数，Core 处理尾部。 |
| `PortableLayout` | `byte* input, byte* output, int count, void* descriptor, int unpack -> int`。传入已验证的 LuminLayoutPlan，展开传 1。返回已完成的元素数，Core 处理尾部。 |
| `JsonWriteUtf8` | `ushort* input, int length, byte* output, int capacity -> int`。向独占区域写入不含引号的完整 UTF-8 字符串内容。返回字节数，返回 0 时丢弃试写结果。 |
| `JsonUnescape` | `byte* input, int length, byte* output, int* written -> int`。在等长独占临时区解码不含引号的转义前缀。返回消耗字节数，返回 0 时由 Core 重试。 |
| `Utf16Token` | `ushort* input, int length -> int`。校验 UTF-16 代理对。有效返回 1，非法返回 0，拒绝返回负数。 |
| `Utf16Run` | `ushort* first, int length, ushort* second, int other, byte* output, uint room -> int`。第二段长度为零时写单条记录，否则尝试两条紧凑记录。返回含头部的字节数，拒绝时返回 0 且不写入。 |
| `JsonShortString` | `byte* input, int length, int key -> int`。从起始引号之后开始，键传 1。返回含引号的总长度、首个转义偏移的按位取反值或 0（回退）。 |
| `JsonMixedUtf8` | `byte* input, int length, ushort* output, int capacity, int* written -> int`。返回消耗字节数，包含结束引号，不含起始引号。报告独占临时区写入的 UTF-16 单元数，返回 0 时丢弃结果。 |

两个扫描器都只读取提供的窗口。Core 至少有 128 字节或 64 个 UTF-16 码元时才分派。读取器先扫描 16 个普通单元，避免短字符串因后续文档较长而进入原生调用。写入器可以直接传入完整内容。后端必须报告最早的匹配项。Core 会在返回值越界、指向普通单元或后端拒绝时回退，继续负责 UTF-8 校验、转义处理、结束引号检查及游标推进。

Core 对至少 128 字节的只读 Boolean 和整数绝对值区间尝试原生调用。UTF-8 编解码器按完整块验证连续同宽字符，剩余部分沿用原有的流式状态和错误处理。

底层 reader 辅助方法 `GetArrayLengthHint<TOptions>()`、`GetArrayCapacityHint<TOptions>(minimum)` 和 `GetEntryArrayCapacityHint<TOptions>()` 不修改输入或 reader 状态，并提供默认配置重载。它们仅用于结构容量估算，不验证 JSON、不执行资源限制，也不替代 `CountArrayElements` 或正常解析。调用方必须保留边界检查、错误处理及实际元素数量变化时的扩容回退。键值对专用方法仅适用于标量、字符串和 null 成员；嵌套成员应使用通用方法。容量方法无法估算时返回 0，长度方法返回 -1。`minimum` 的单位是输入码元；负数或超过剩余输入时不扫描。

可移植资产中少于 128 字节的输入保持托管扫描；更大窗口可以通过新增槽位扫描完整、固定的只读输入。结果超出 `[-1, 输入码元数]` 时回退 Core；-1 表示放弃估算。缺少槽位或旧版本注册保持 Core 扫描。新版 .NET 按精确硬件支持使用有界的 128/256/512 位向量，并以 SWAR/标量处理尾部。Burst 将同一 Core 算法投影到 128/256 位及 ARM Neon 原语，不支持的 512 位分支采用受支持的回退。辅助方法本身不会改变生成器的集合构造策略。

UTF 编解码返回 `OperationStatus` 整数：Done 0、DestinationTooSmall 1、NeedMoreData 2、InvalidData 3。只有在尚未消费或写入任何内容、两个计数都为 0 时才可以返回 -1，交回原有的编解码器。流式处理、非法序列的消费、替换和输出容量的语义必须与平台编解码器一致。Done 表示消费了全部源数据。Core 在发布托管游标前校验计数和状态；这种校验无法防止错误的原生内存访问。

托管的输入、输出和布局描述在整个原生调用期间都被固定。ChaCha/XOR 收到的已经是调用方固定的、原生的或栈上的存储。空窗口可能是 null 指针，绝不能解引用。不要假设对齐。Core 保留帧、范围检查、分配/复用、引用状态、构造/回调和发布。布局描述符只在存在布局槽位时才延迟初始化；非法的几何参数会交回原有代码。

边界覆盖原始复制、UTF-16 复制/比较、UTF-8 编码/解码/复用、紧凑 Latin-1 记录、短 ASCII JSON、tagged/packed 结构体集合、LZ 匹配比较/展开以及加密/XOR。新版 .NET 的 BMP/512 位文本辅助方法仅供原生 .NET 路径使用。

未来的后端需要自己检测精确的 CPU 特性：非空指针不代表特性检查。在每个运行时上审查标量、128/256/512 位和 ARM64 行为、有界尾部、非对齐访问、真实重叠和生命周期。固定宽度的算法需要以块为单位的理由。编译和标量 ABI 探针不能验证 Burst 代码生成、IL2CPP 或本地没有的硬件。启用后端之前请遵循 [SIMD 规则](mechanism-contract.cn.md#4-simd)。

`tests/LuminPack.Tests` 的 `Hooks` 测试区（`-p:LuminPackTestArea=Hooks`）在新版宿主中用标量非托管 ABI 探针执行实际的 `netstandard2.1` 资产；它既不是发布的后端，也不是性能测试。新版运行时的单元测试另外检查 Hook 类型不存在。

新建 JSON List/Queue 和顺序包装集合可以在原逐项循环前使用结构容量提示；已有目标保留原复用循环，提示不完整时继续扩容。Capacity 可以变化，额外扫描可能以 CPU 成本换取消除增长数组。数组、哈希集合/字典及 Lookup 字典保持原构造。CountArrayElements 仅为私有深层语法副本租借原生池存储，不修改原 reader 状态；冷池缺失仍可分配。
