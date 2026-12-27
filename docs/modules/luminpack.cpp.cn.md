# LuminPack C++ Runtime

[English](../../src/ports/cpp/LuminPack.Cpp/README.md)

## 一行读写二进制

独立标量和标准容器通过 `message::serialize(value)` 和 `message::deserialize(bytes)` 指定根契约。`message::serialize(value, output)` 单次写入已有缓冲区，含 Custom 或 RTTI Union 回调时使用这个重载。读取追踪对象时返回持有整张对象图的文档。

```cpp
#include "message.h"
namespace message = luminpack_generated::root_Example_x002eMessage;

// value 的类型为 message::root_value
const auto bytes = luminpack::serialize(value);
auto copy = luminpack::deserialize<message::root_value>(bytes);
```

C++20 运行时使用调用方提供的连续缓冲区读写 LuminPack 二进制，以及 UTF-8 或 UTF-16LE JSON。生成的 codec 包含公开头文件 `<luminpack/luminpack.h>`，链接 `LuminPack::Cpp` 静态库。运行时按硬件能力选择 SIMD 内核。[跨语言契约](../portable-runtime.cn.md)

需要通过其他 JSON 库交换对外 DTO 时，见 [C++ JSON 适配器](../json-compatibility.cn.md#c)，支持 nlohmann/json、RapidJSON、Boost.JSON 和 jsoncons。

## 支持范围

四端共同支持的集合范围包括数组、`List<T>` 和 `Dictionary<TKey,TValue>`。根或字段可以是 `int`、`float`，也可以是 `Dictionary<int,List<float>>` 这样的闭合类型。对元素或值可空的集合，请在导出端 C# 项目中调用该闭合类型的序列化方法，以便清单记录二进制布局。

跨语言契约覆盖按位置编码的记录、声明式 Union 多态、Version 版本描述、记录引用追踪，以及应用提供的 Custom 编解码器。Custom 负载和外部注册的 Union 分支需要在接收端绑定对应回调。自动注册的 Custom JSON 使用 UTF-16。普通记录按值处理，需要保留对象身份或循环引用时，在 C# 契约上启用追踪。

普通递归节点由指针独占所有权，Union 分支可以拥有递归子树。若独占递归节点经 Union 回到独占递归，或经追踪后代闭合这种环，生成器会拒绝。选择 DTO 所有权模型时请参阅下文的递归规则。

## 构建

在仓库根目录运行。CMake 3.30 之前的版本需要使用不含 `#` 的构建输出路径。

```sh
cmake -S src/ports/cpp/LuminPack.Cpp -B .tmp/cpp -DCMAKE_BUILD_TYPE=Release
cmake --build .tmp/cpp --config Release
ctest --test-dir .tmp/cpp -C Release --output-on-failure
```

在另一个 CMake 项目中，可以把本仓库的 C++ 模块加入子目录并链接到应用目标。

```cmake
add_subdirectory(path/to/LuminPack/src/ports/cpp/LuminPack.Cpp luminpack-cpp)
target_link_libraries(my_app PRIVATE LuminPack::Cpp)
```

## 底层游标示例

Codec 按对应 .NET 契约声明的顺序写入成员。下面写入一个 `Int32` 成员和一个采用默认 UTF-16 Length profile 的字符串。

```cpp
#include <luminpack/luminpack.h>

#include <array>
#include <cstdint>

int main()
{
    std::array<std::byte, 64> bytes{};
    luminpack::writer output(bytes);
    luminpack::write_object_header(output, 2);
    output.write<std::int32_t>(42);
    luminpack::write_utf16(output, u"wire");

    luminpack::reader input(output.written());
    if (luminpack::read_object_header(input) != 2)
        return 1;
    const auto id = input.read<std::int32_t>();
    std::array<char16_t, 16> storage{};
    const auto name = luminpack::read_utf16_into(input, storage);
    input.require_end();
    return id == 42 && name == u"wire" ? 0 : 1;
}
```

## 组合 codec

用 `scalar_codec`、`boolean_codec` 和 `enum_codec` 读写定宽值。`list_codec` 适用于采用相同元素表示的一维数组与 List。数值与枚举列表校验完整范围后一次复制。`dictionary_codec` 写入数量及键值序列。内部的无序映射保留键值语义。需要重现另一端的枚举顺序时，向 `write_entries` 传入按目标顺序排列且键唯一的键值序列。

`nullable_codec` 用 `std::optional<T>` 表示带标记的 `Nullable<T>` 字段。定宽 Version 字段的第二个模板参数是描述符给出的总宽度。`nullable_storage_codec` 和 `nullable_list_codec` 用 CLR 的步长和偏移描述原生字典值与连续可空集合。读取先校验整个范围及布尔标记，再转换为 C++ 值。多模型 Tagged 集合接受导出的每个标签，并以规范模型写出。对于 Native 存储，生成代码在编译时核对目标 ABI 的存在标记偏移、载荷偏移和步长，要求它们与导出的 CLR 布局匹配。两端须使用相同的布局。

`pair_codec` 将 .NET 的 `KeyValuePair<TKey, TValue>` 字段或字典值映射为 `std::pair`。二进制按键、值顺序写入，JSON 使用 `{"Key":1,"Value":"one"}`。生成的一维数组和 List 支持逐元素编码、无填充的定宽键值对，以及存储方案匹配的 Packed 键值对。对于定宽数值、字符或枚举组成的多模型 Tagged 键值对，`tagged_pair_list_codec` 接受所有已导出的布局标签，写入时将字段转换到 CLR 的规范模型。

`tuple_codec` 将受支持的 .NET `ValueTuple` 映射为 `std::tuple`。二进制沿用 CLR 的组件顺序，JSON 使用对象，按需写入 `Item1` 至 `Item7`，第八个 `Rest` 组件保留为嵌套元组对象。生成的集合使用导出的 Packed 或 Tagged 布局，或经过证明的声明顺序无填充 CLR 布局。Tagged 读取在发布结果前验证直接和嵌套的布尔字节。codec 用 `std::get` 访问元组组件。

对已证明且带填充的无标签 CLR pair 或 tuple 布局，生成器会发出带显式填充字段的结构体，并在编译期检查 C++ 的偏移和步长。二进制复制保留包括填充在内的完整表示。JSON 沿用 pair 或 tuple 的组件，读取时将额外填充置零。

生成的 `Memory<T>`、`ReadOnlyMemory<T>` 和受支持的 `ReadOnlySequence<T>` 字段用 `std::vector` 持有元素。null 标记读为空 vector。`ArraySegment<T>` 和 `ImmutableArray<T>` 使用 `std::optional<std::vector<T>>`，保留 CLR 默认值的 null 标记。`ReadOnlySequence<T>` 将各段合并为同一个长度记录，对已建模的结构体、pair、tuple 和可空值沿用 CLR 的单元素格式。原始元素槽要求可证明的无标签布局。连续内存和数组视图按导出的布局选择 CLR 块 codec。

字符串 codec 可绑定六种 `string_profile`。Length 与 VarInt 区分 null 和空字符串。Token 使用零码元结束，null 与空字符串使用同一表示。含内嵌零码元的文本应使用长度模式。

用 `record_member` 和 `record_codec` 按 wire 顺序绑定 DTO 字段。Next 生成的二进制 Union 用 `union_codec` 绑定已有的 case hash 和各 case 的 payload codec。应用可通过 `custom_codec` 绑定自己实现的读写函数来复用同一份 wire 契约。成员顺序、标量类型、字符串 profile 和 Tagged 模型顺序均沿用源 wire 契约。

Version rev4 和 rev5 用 `version_member` 与 `version_codec` 绑定生成的字段描述符和旧名称哈希。`read_binary_document` 和 `write_binary_document` 为每份独立文档创建 schema 注册表。同一操作中连续读写多条记录时，给 codec 传入同一个 `version_state`。开始独立记录前调用 `reset()`。写入端顺序查找前八项，在注册第九个 schema 时创建开放寻址索引。

读取存档的 Version rev1 记录时，请重新导出 .NET 契约并生成 C++ 头文件。生成的读取器在解码限定长度的字段载荷前，会校验完整的旧字段名、别名及类型契约。根据模型使用与 rev4 和 rev5 相同的 `read_binary_document` 或 `read_binary_reference_document` 入口。重新写入解码后的值时使用当前的 Version 格式。

多模型 Tagged 数组支持原始字段。用 `sizeof` 和 `offsetof` 描述本地步长和字段偏移。参与原始复制的字段必须接受其对象表示的任意位模式，例如定宽整数。写出本地布局前应初始化会进入 wire 的填充字节。

CLR 矩形数组映射为 `std::optional<rectangular_array<T, Rank>>`，其中 `lengths` 和 `lower_bounds` 是定长数组，`values` 是行主序 vector。Binary 使用零下界和导出的集合块格式。JSON 使用嵌套数组。下界非零或单个文档无法无损展开空形状时，使用 C# 的 `Lengths`、`LowerBounds`、`Values` 对象。两种读取器都校验形状与元素数量是否一致。

生成器沿用 Next 的存储方案绑定递归 Packed 字段以及多模型 Tagged 数组和 List。多模型 Tagged 值独立出现或作为字典值时，使用紧凑字段顺序。非空的多模型 Tagged 集合携带导出模型的从 1 开始的标签。C++ 字段偏移与步长匹配模型时直接复制，否则转换到导出的第一个模型。无需标签的原始结构体可在 CLR 与目标 C++ 的字段偏移和步长一致时走 Native 路径。生成的填充字段让 DTO 复制保留这些原始字节。

跨模型 Tagged 原始块根据导出的偏移构建与 C# 一致的重排和分组转换计划。SIMD 只处理完整窗口，尾部由标量路径处理。异布局读取保留目标填充，同布局复制保留原始字节，写入规范布局时将填充清零。

Reader 在 Release 构建中也会校验输入范围。用 `reader_limits` 限制集合元素数量和解码后的 UTF-16 码元数量。读入缓冲区的操作返回借用目标存储的视图，在使用视图期间保持缓冲区有效。跨布局转换或字符串转换遇到输入输出重叠时，会在覆盖前保留源数据。较大的转换可能需要临时堆存储。

在 x64 和 ARM64 上启用 SIMD 时，UTF-16 Length 写入器会先检查 1–32 个码元的短字符串能否用 Latin-1 表示，再写入紧凑数据。即使目标缓冲区与输入重叠，也只读取传入范围内的码元。SSE2 和 NEON 处理完整的向量分组。在 x64 上，若输入输出不重叠且目标空间足以存放完整原始数据，写入器还有适用于 17–64 个码元的专用路径。

UTF-8 Length 写入使用 C# 的短 ASCII 路径，SSE2 和 NEON 支持 4–16 个码元，AVX2 支持 17–32 个码元。ASCII payload 需要完整放得下，且输入输出 payload 不重叠。通用 x64 Latin-1 内核按 CPU 支持和完整块大小选择 AVX-512BW、AVX2 或 SSE2。ARM64 可以用 NEON 扩展 Latin-1。设置 `LUMINPACK_CPP_MAX_SIMD_BITS` 为 `128`、`256` 或 `512` 可限制 x64 编译的最大向量宽度。设置 `LUMINPACK_CPP_SIMD=OFF` 使用可移植实现。

x64 启用 SIMD 后，UTF-16 Length 读取新字符串和符合条件的列表前缀时，使用 C# 的 4–16 码元 Latin-1 扩展路径。每条记录在解码前检查完整窗口与字符串配额。

UTF-8 字节计数用 AVX-512BW、AVX2、SSE2、NEON 或打包字查找 ASCII 前缀终点。较长的 Unicode 输入由 SSE2 和 NEON 在完整向量内计算额外字节并校验代理对，余下部分交给标量解码器。固定 UTF-8 Length 写入使用 C# 的 AVX-512BW 或 AVX2 长 ASCII 分组，以及连续双字节或三字节 UTF-8 字符的 SIMD 路径。写入器先为完整记录预留空间，再写入 payload。ARM64 用 NEON 缩窄完整 Latin-1 块。三字节 BMP 使用常量重排表，可以在单个 ASCII 分隔符后继续处理下一段。

如果同质探测未命中且字符串以 Latin-1 非 ASCII 字符开头，写入器可使用 C# 的混合 ASCII 与 Latin-1 路径。256 种重排掩码及精确写入宽度都是编译期常量。遇到第一个超出 Latin-1 的码元时恢复通用 UTF-8 编码器。

固定 UTF-8 Length 写入处理完同质前缀后，若剩余至少 64 个码元，就使用 C# 平台转码器的双码元转换。ARM64 对超过 32 个码元的混合输入也使用这条转换路径。ASCII 连续段在可用时使用有界 SSE4.1 或 NEON 窄化，并保留打包的四码元路径。调用方已校验整个字符串并为输出记录预留空间。

固定 UTF-8 Length 读取在两个长度字段相等时尝试有界 ASCII 扩展。短路径在写入前验证每个字节。长串 AVX2 路径在扩展到尚未返回的字符串时同步验证。通用 UTF-8 读取器用有界 AVX2、SSE2、NEON 或打包字检查整个 payload，再扩展 ASCII 或进入 Unicode 解码器。

### 引用跟踪

生成的头文件声明 `root_requires_reference_graph` 时，Binary 用 `read_binary_reference_document<root_binary>(bytes, root_binary_limits, root_binary_reference_depth)` 读取，JSON 用 `read_reference_json_document<root_json, root_json_encoding>(bytes, root_json_options)` 读取。返回的文档通过 `graph` 持有跟踪对象，`value` 是解码后的根值。跟踪类字段是指向图中对象的可空指针，使用这些指针期间需要保留文档。构造图时可用 `reference_graph::make<T>()` 分配跟踪 DTO，再连接返回的指针。写入使用 `write_binary_reference_document` 或 `write_reference_json_document`，每次开始新的标识表。

Default 和 Version 跟踪记录保留直接成员、受支持的集合以及 variant 和 RTTI Union 中的共享实例及环。Binary 的显式对象 ID 随操作与 Version 作用域一同传递。JSON 沿用 `$id` 和 `$ref`。当 .NET 根类型没有声明有限深度时，C++ Binary 图的可移植默认深度为 512。调用方可以向读取入口传入深度上限。

## JSON

用 `read_json_document` 和 `write_json_document` 调用具体的 JSON codec。文档默认使用小端 UTF-16。与 UTF-8 .NET 根类型互通时，将第二个模板参数设为 `json_encoding::utf8`。二进制成员使用的字符串 profile 不会改变 JSON 文档的编码。

```cpp
using Number = luminpack::scalar_codec<std::int32_t>;
using Numbers = luminpack::json_codec<luminpack::list_codec<Number>>;
auto numbers = luminpack::read_json_document<Numbers, luminpack::json_encoding::utf8>(input_bytes);
auto written = luminpack::write_json_document<Numbers, luminpack::json_encoding::utf8>(output_bytes, numbers);
```

用 `json_record_member` 绑定 C# 属性名和旧名称，以 `json_record_codec` 组合 DTO。非空值或 Union case 的对象体使用 `json_record_body`。`json_union_codec` 使用 Next 发出的 `$type` 哈希和 `$value` 包装。`json_custom_codec` 绑定应用自己的 JSON 读写函数。

Reader 校验 JSON 语法和文档边界。`json_read_options::max_depth` 限制对象和数组的嵌套深度，默认为 1024。字符串键或 64 位以内的定宽整数键字典写成 JSON 对象，读取时兼容对象和键值对数组。其他键类型的字典写成由 `{"Key":true,"Value":7}` 这类对象组成的数组。

JSON 读取器先扫描完整的普通文本段，再解码转义或非 ASCII UTF-8。UTF-16 写入器对较长的普通文本段使用同一个有界扫描。x64 按现有 SIMD 宽度上限选择 AVX-512BW、AVX2 或 SSE2。ARM64 启用 SIMD 时使用 NEON。每条路径均用标量处理尾部。UTF-8 写入器还沿用 C# 的短 ASCII 路径，SSE2 和 NEON 处理 4–16 个码元，AVX2 处理 17–32 个码元。它先校验整个范围内的 JSON 转义条件，再提交窄化后的字节。

内置 codec 将无需转义的 Unicode 属性头保存为 UTF-8 和 UTF-16 `constexpr` 数据。顺序读取在校验可读范围后比较完整属性头，匹配才移动游标。空间充足时，生成的写入器一次复制左花括号和首个属性头，后续属性头包含逗号。转义、旧名称、乱序和未知属性由名称解析器处理。若某种编码的候选名总数不超过八个，或各长度分组均不超过四个，生成 codec 使用长度 `switch`。密集分组使用与 C# 相同的零种子 XXH3 `switch`。两种路径都在返回匹配结果前比较完整名称。UTF-8 和 UTF-16 各自选择路径。手写 codec 使用逐项精确匹配。

对符合条件的普通 class，Next 契约还会标记连续可写的 `Int32` 字段。C++ 生成器用有界局部游标匹配属性头和十进制值，每组最多十六个字段，提交已读取的前缀，并从第一个未匹配字段恢复通用读取。

## 生成 C++ DTO 和 codec

使用 Next 的 .NET 项目可以将导出开关提供给编译器：

```xml
<ItemGroup>
  <CompilerVisibleProperty Include="LuminPackExportContract" />
</ItemGroup>
```

在仓库根目录运行构建和独立生成工具，将示例程序集路径和根类型名改为你的项目实际值。

```sh
dotnet build path/to/Contracts.csproj -c Release -p:LuminPackExportContract=true
dotnet run --project tools/LuminPack.Codegen -c Release -- export path/to/Contracts.dll .tmp/contracts.json
dotnet run --project tools/LuminPack.Codegen -c Release -- generate --language cpp .tmp/contracts.json Example.Message .tmp/message.h
```

导出内容取自 Next 实际解析的成员顺序、二进制 profile、布局、Version 描述符和 Union 哈希。工具读取程序集元数据并生成包含 `<luminpack/luminpack.h>` 的头文件。每个生成根类型有自己的命名空间，提供 `root_value`、`root_binary`、`root_json`，以及声明的 JSON 编码和读取限制。`Example.Message` 的命名空间为 `luminpack_generated::root_Example_x002eMessage`。

使用 `generate --language cpp --binary-profile utf8-length` 可以匹配 C# 的显式 Binary 操作，例如 `Serialize<Message, LuminPackUtf8LengthOptions>`。其余内置选项为 `utf8-token`、`utf16-length`、`utf16-token`、`utf8-varint` 和 `utf16-varint`。成员声明的设置优先于所属类型声明的 profile，操作 profile 为继承设置提供默认值。JSON 使用文档声明的选项。显式 profile 会在命名空间后附加后缀，例如 `_binary_utf8_length`，可同时包含默认头文件和其他 profile 的头文件。`--binary-profile` 可以与 `--rtti` 一起使用。

当具体的 C# 序列化调用直接使用封闭泛型，或通过容器间接使用它时，可以导出 Next 已建模的封闭类型。从清单复制准确的 `id` 并用引号包裹，例如 `generate --language cpp .tmp/contracts.json 'Example.Box<string>' .tmp/box.h`。

将生成的 `root_binary_limits` 或 `root_json_options` 传给对应的文档读取入口，就会在解码前检查声明的 `MaxInputBytes`。限制以传入文档的字节数为单位。用于连续读取的游标继续执行集合、字符串和深度检查。

新生成头文件中的 `read_root_binary(bytes)` 遵循托管程序集的 `RequireCompleteBinaryInput` 设置，并使用生成的输入和深度限制。遇到启用引用跟踪的根类型时，返回值拥有整个图文档。通用的 `read_binary_document` 和 `read_binary_reference_document` 入口默认要求完整文档。

对 Next Custom 注册，在包含生成头文件之前提供特化，例如 `luminpack::custom_binding<u"Example.Message">`。特化提供 `binary` codec。如果 .NET 注册包含 JSON，也提供值类型相同的 `json` codec。可以使用 `custom_codec` 和 `json_custom_codec`。wire 字节和 null 表示由应用负责。生成的 Custom JSON 使用自动注册的 UTF-16 profile。仅注册 Binary 时只需提供 `binary` codec。

在 `generate` 中使用 `--rtti`，可为 Next 的精确分派和虚分派层生成 C++ 多态 DTO。精确分派的写入器将 `typeid(value)` 与声明的具体类型逐个比较。虚分派的写入器调用 case 为当前 Binary 配置或 JSON 编码生成的虚槽。同一泛型声明有多个闭合 case 时，Binary 和 JSON 共用编译期 case hash。两层的读取器都按 C# 的规范 case hash 执行 `switch`。直接 case 全是普通类时，Union 槽用 `std::unique_ptr` 持有对象。存在直接跟踪 case 时，Union 的所有槽都借用文档图中的指针，包括普通 case 和注册 case。同一个根和 profile 的 RTTI 与 variant 头文件使用相同命名空间，每种 profile 选择一种表示。

从启用了注册的程序集导出的 RTTI Union 提供 `root_binary::registry`。应用 case 继承自 `registry::base_type`，通过 `registry::register_case<Case, Binding>(tag)` 注册。绑定提供读取 payload 的 `read_binary` 和 `read_json`，以及写入带标签 case 的 `write_binary` 和 `write_json`。JSON 方法支持 UTF-8 和 UTF-16 writer。Binary codec 在调用绑定前写入转义哈希，Binary 绑定可用 `write_registered_union_tag<registry::wide_tags>(output, tag)` 写入标签。JSON 绑定写入数字 `$type`，并用 `$value` 包装应用 payload。C# 与 C++ 使用相同的标签和表示。生成的 case 仍优先按哈希分派。

生成器支持位置类和 Version 类，包括引用跟踪对象图、封闭的类或接口 Union、枚举、定宽标量、文本、一维数组、矩形数组、List、Dictionary，以及具有已生成字段契约的 Packed 和 Tagged 聚合和存储经过验证的顺序布局原始结构体。可空原生类型和枚举也可以用作 Version 字段、数组或 List 元素和字典值。遇到尚未实现的 wire 表示时，生成器会报告对应成员或类型。

对于 `[LuminPackCompress]` 字段，生成器为包含标量、枚举和已验证无标签布局的非托管值的一维数组或 List 使用与 C# 相同的集合格式。默认写入 LUM3 Turbo，读取时支持 LUM3 和 LUM2。写入独立 LUM2 帧时配套使用 `max_compressed_size_lum2` 与 `compress_lum2`。不规则数组保留外层的元素数量，分别压缩受支持的叶层数组。二进制区分 null 与空集合，JSON 沿用普通元素表示。写入非空的压缩字段时，缓冲区须容纳元素数量、压缩帧长度，以及按原始元素字节数计算的 `compression::max_compressed_size`。

标量字段及受支持的集合中的 C# `nint` 和 `nuint` 分别映射为 `std::intptr_t` 和 `std::uintptr_t`。二进制保留 C# 的原生位宽，带长度前缀的 Version 字段也使用这一位宽。二进制互通的两端须同为 32 位或同为 64 位。JSON 使用十进制整数，按 C# 默认行为解析为 64 位整数后转换为原生位宽。

普通递归类用 `std::unique_ptr` 持有每个递归节点，包括 List 和 Dictionary 中的值。外围的非递归类沿用普通值类型。Default 和 Version 的 Binary 与 JSON 表示沿用托管声明。Default 的 Binary 读取器使用根类型声明的递归深度，原生栈保护将递归记录遍历限制为 512 层。

自引用 List 类在 Binary 中使用集合长度，在 JSON 中使用数组。生成的 C++ 节点通过 `items` 向量访问元素。启用引用跟踪时，由图持有节点，JSON 使用 `$id` 和 `$value`。普通递归树可以包含分支无环的 Union 字段。

启用引用跟踪的对象或普通 RTTI Union case 可以通过字段持有普通递归子树。普通递归子树也可以引用非递归的跟踪对象。图文档拥有跟踪对象，递归字段独立拥有各自解码的值。普通递归记录本身也可以作为 Union case：首个节点采用分支负载，其子节点保留普通记录头。自引用 List 作为 Union case 时使用集合长度。递归子树的 Union 后代再次进入拥有型递归，或跟踪对象重新进入递归时，生成器会给出诊断。诊断也覆盖后代独立的输入限制、混合递归图的有限深度，以及隔离 Version 读取的有限深度。

普通 Version 类可以作为生成的 variant 或 RTTI Union case。其二进制载荷与外层文档共享 Version schema 注册表。Binary 和 JSON 读取器接受已知 Version case 内的 null 载荷，返回 null Union 值。

## 验证基准模型

互通测试调用托管基准项目实际使用的 `SimpleClass.Create()` 和 `CharacterSaveData.Create()`。将 .NET 文档和两个生成头文件放在同一目录。

```sh
dotnet run --project tests/LuminPack.Tests.Cpp.Interop -c Release -p:LuminPackExportContract=true -- write .tmp/cpp-models
dotnet run --project tools/LuminPack.Codegen -c Release -- export benchmarks/LuminPack.Benchmark/bin/Release/net10.0/LuminPack.Benchmark.dll .tmp/cpp-models/manifest.json
dotnet run --project tools/LuminPack.Codegen -c Release -- generate --language cpp .tmp/cpp-models/manifest.json LuminPackBenchmark.SimpleClass .tmp/cpp-models/simple-benchmark.hpp
dotnet run --project tools/LuminPack.Codegen -c Release -- generate --language cpp .tmp/cpp-models/manifest.json LuminPackBenchmark.CharacterSaveData .tmp/cpp-models/serialize-benchmark.hpp
```

用 fixture 的绝对路径配置 CMake。测试用生成的 C++ codec 在 .NET 原始 Binary 和 JSON 之间转换，再由 .NET 读取 C++ 输出并与原始模型值对比。

```sh
cmake -S src/ports/cpp/LuminPack.Cpp -B .tmp/cpp -DLUMINPACK_CPP_MODEL_FIXTURES=/absolute/path/to/.tmp/cpp-models
cmake --build .tmp/cpp --config Release
ctest --test-dir .tmp/cpp -C Release -R luminpack_cpp_models --output-on-failure
dotnet run --project tests/LuminPack.Tests.Cpp.Interop -c Release --no-build -- read .tmp/cpp-models/out
```

验证 RTTI 模型时，用 `generate --language cpp --rtti` 生成两个头文件，并把 CMake 的 `LUMINPACK_CPP_RTTI_FIXTURES` 指向这份测试目录。通过 CTest 运行 `luminpack_cpp_rtti` 后，用同一个 .NET 验证器读取它生成的 `out` 目录。

## 对比原生性能

先完成上面的模型互通验证，再用本地的 yalantinglibs 0.5.8 和 RapidJSON `297637bc0a0f00dc504dbc1a47ebdaa577f8ae19` 源码配置独立基准。该 RapidJSON 版本修复了近期 GCC 和 Clang 无法接受的 1.1.0 头文件赋值运算符。.NET 测试数据由默认重载生成。可执行程序用生成的模型与 `struct_pack` 对比二进制性能，并与 RapidJSON 对比 UTF-16 和 UTF-8 JSON。UTF-16 是 LuminPack 的默认 JSON 编码。RapidJSON 适配器用 `Writer` 编码类型化数据，从 RapidJSON DOM 还原相同的 DTO。 [已验证的 RapidJSON 提交](https://github.com/Tencent/rapidjson/tree/297637bc0a0f00dc504dbc1a47ebdaa577f8ae19)

可分别设置额外的依赖路径，加入 Bitsery 5.2.5（`v5.2.5`）、cereal 1.3.2（`v1.3.2`）或 MessagePack-C++ 7.0.0（`cpp-7.0.0`）。Bitsery 使用带检查的缓冲区读取器和紧凑集合长度。cereal 通过内存流使用 `BinaryArchive`。MessagePack-C++ 将记录写成数组，用 BIN 保存模型的 UTF-16LE 文本，再从解析结果还原 DTO。二进制适配器的计时不含字符转码。

UTF-8 可另加 jsoncons 1.3.2（`v1.3.2`）、nlohmann/json 3.12.0（`v3.12.0`）和 simdjson 3.12.3（`v3.12.3`）。jsoncons 使用紧凑流式编码器。nlohmann/json 构造 DOM 后调用 `dump()`，包括分配输出字符串的耗时。两者都通过 DOM 还原 DTO。simdjson 只测读取，复用 DOM 解析器并使用提前填充的输入。适配器计入 UTF-8 与生成 DTO 内 UTF-16 字符串之间的转换耗时。

```sh
cmake -S benchmarks/LuminPack.Benchmark.Cpp -B .tmp/cpp-bench -DCMAKE_BUILD_TYPE=Release \
  -DLUMINPACK_CPP_MODEL_FIXTURES=/absolute/path/to/.tmp/cpp-models \
  -DLUMINPACK_CPP_YALANTINGLIBS=/absolute/path/to/yalantinglibs \
  -DLUMINPACK_CPP_RAPIDJSON=/absolute/path/to/rapidjson \
  -DLUMINPACK_CPP_BITSERY=/absolute/path/to/bitsery \
  -DLUMINPACK_CPP_CEREAL=/absolute/path/to/cereal \
  -DLUMINPACK_CPP_MSGPACK=/absolute/path/to/msgpack-c \
  -DLUMINPACK_CPP_JSONCONS=/absolute/path/to/jsoncons \
  -DLUMINPACK_CPP_NLOHMANN_JSON=/absolute/path/to/nlohmann-json \
  -DLUMINPACK_CPP_SIMDJSON=/absolute/path/to/simdjson
cmake --build .tmp/cpp-bench --config Release
.tmp/cpp-bench/Release/luminpack_cpp_benchmark .tmp/cpp-models > .tmp/cpp-bench/results.csv
```

使用单配置生成器时，在 `.tmp/cpp-bench` 下直接运行可执行程序。基准在计时前校验模型内容，写入复用库所支持的缓冲区，每次读取新建对象。UTF-16 读取共用同一份 .NET 文档，UTF-8 读取共用该文档在计时前转码得到的字节。二进制读取使用同一个模型各自的线格式。CSV 记录负载字节数、七轮计时的中位数和样本变异系数。`ratio_to_reference` 以同一轮、同一模型和方向的耗时为分母，二进制用 `struct_pack`，JSON 用同编码的 RapidJSON。每次操作的分配请求次数和字节数单独采样，覆盖 C++ `new` 和 RapidJSON 分配器适配器。MessagePack-C++ 的 zone 另有 C 堆分配，未计入这两列。

### 对比 GCC 和 Clang

每个编译器使用独立的 CMake 构建目录。使用 Ninja 时，在互通测试和性能基准的配置命令中加上 `-DCMAKE_CXX_COMPILER=g++` 或 `-DCMAKE_CXX_COMPILER=clang++`。GCC 16.2 和 Clang 23.1 已在同一套 Windows x64 MinGW-w64 UCRT 工具链上验证。将工具链的 `bin` 目录加入 `PATH`，供基准和互通测试加载运行时 DLL。固定 CPU 亲和性、依赖版本、测试数据和构建选项。每个编译器运行多次，交错顺序并保留每轮 CSV。

原生基准图表复用主库 README 的渲染器。 [图表脚本](../../benchmarks/LuminPack.Benchmark.Cpp/chart.py)

```sh
python benchmarks/LuminPack.Benchmark.Cpp/chart.py .tmp/cpp-charts \
  --current 'GCC=.tmp/gcc-current-1.csv' \
  --current 'Clang=.tmp/clang-current-1.csv'
```

其余各轮重复传入 `--current`。打开 `index.html` 查看浅色和深色 SVG 图表。条形取各轮中位数的中位数，图中的耗时比以同一轮的 LuminPack 耗时为分母。`summary.csv` 保留耗时比中位数、范围、最高样本变异系数、线格式大小和分配数据。公开的性能图表使用 CI 数据。
