# 压缩

[English](compression.md)

`LuminPack.Utility.LuminCompressor` 用于压缩字节跨度。`[LuminPackCompress]` 对非托管数组成员使用相同的编解码器。压缩功能独立于二进制和 JSON 序列化器。

```csharp
byte[] compressed = LuminCompressor.Compress(input);
byte[] restored = LuminCompressor.Decompress(compressed);

byte[] storage = new byte[LuminCompressor.GetMaxCompressedSize(input.Length)];
int written = LuminCompressor.Compress(input, storage);
int originalLength = LuminCompressor.GetDecompressedSize(storage.AsSpan(0, written));
byte[] output = new byte[originalLength];
LuminCompressor.Decompress(storage.AsSpan(0, written), output);
```

跨度重载使用调用者提供且互不重叠的输入和输出。即使实际结果较小，压缩目标也必须满足完整的最大容量要求。解压目标必须容纳声明的输出长度，返回值是实际写入字节数。`LuminBufferWriter` 重载允许输入和输出为同一个 writer：先暂存结果，再替换原内容。

`GetMaxCompressedSize(0)` 返回 8。非空输入的容量上界为 `8 + length + (length >> 7) + 16`；负数及超过 2,130,836,464 的长度会抛出 `ArgumentOutOfRangeException`。该上界覆盖字面量扩展和序列开销，包括不可压缩数据。

C++ 通过 `<luminpack/compression.h>` 和 `luminpack::compression` 提供相同的帧格式。调用 `max_compressed_size(input.size())` 分配目标缓冲区，再按 `compress(input, destination)` 返回的字节数截取压缩帧。`decompressed_size(frame)` 给出 `decompress(frame, destination)` 所需的目标容量。输入和输出是调用方提供且互不重叠的跨度。解码损坏的帧时，目标缓冲区可能保留已解码的前缀。

## 帧格式

所有多字节定长整数采用小端序。帧以 ASCII `LUM2` 和非负 `Int32` 原始长度开头。空输入仅包含这八字节头部。解码器仅接受 `LUM2` 标识。

非空帧包含以下序列：

| 字段 | 编码 |
| --- | --- |
| Token | 高半字节：字面量长度，最大记录为 15。低半字节：匹配长度减 4，最大记录为 15。 |
| 字面量扩展 | 高半字节为 15 时存在，解码值加到 15 上。 |
| 字面量 | 恰好为解码后的字面量长度。 |
| 匹配距离 | 非零 `UInt16`，不能超过已产生的输出字节数。 |
| 匹配扩展 | 低半字节为 15 时存在，解码值加到 19 上。 |

小于 255 的扩展值占一个字节。否则先写入 `FF`，再将扩展值减 255 编码为规范的无符号 base-128 整数：每字节低七位存放数据，低位组在前，最高位表示后面还有字节。半字节饱和时必须写入扩展，包括零值。值必须能表示为非负 `Int32`；冗余的末尾零组、未终止的编码以及溢出均被拒绝。例如，扩展值 128、254、255、383 分别编码为 `80`、`FE`、`FF 00`、`FF 80 01`。

最后一个序列的匹配半字节为零，仅包含字面量及其可选扩展，不跟随匹配距离。解码器要求存在结束序列，且实际输出长度与头部声明完全相同。

## 匹配与执行

.NET 编码器采用 64 KiB 窗口、每线程复用且不清零的低 16 位位置表、跳步扫描、向后扩展和单步懒匹配。每线程最多保留 32,768 个表项（64 KiB）。预热后的跨度操作不需要托管分配。

主哈希使用五字节，前四字节相同而第五字节不同的片段可以分别保留候选位置。当前输入使用至少 4,096 个表项时，逐字节扫描的前 32 次探测若未命中，还会在同一张表里查询四字节哈希。进入跳步扫描后，直到下一次匹配都只查询主哈希。编码器先验证每个候选位置的模距离，再读取并比较前四字节。同一输入可以因匹配选择不同而生成不同的有效帧。

懒匹配会检查下一字节处的候选。确认回溯距离和剩余输入合法后，编码器比较候选的前四个字节，以及以超过当前匹配长度的第一个字节为终点的四个字节。后一个窗口覆盖了当前匹配首次不相等的位置，因此也能排除回溯距离相同的候选。如果当前匹配已到达输入上限，候选就不可能更长。

在现代 64 位 .NET 上，剩余范围足够时，编码器先依次比较三组 8 字节数据，用异或和尾随零计数定位首个不同字节。较长的匹配从尚未比较的位置继续。SIMD 扩展每组比较四个完整的 128、256 或 512 位向量。在小端 ARM64 上，窄化右移指令将 16 个比较结果各压缩为 4 位。将掩码取反后，尾随零位数除以 4 就是首个不同字节的位置。硬件条件决定可用指令，标量和便携路径保留有界尾部及 32 位块复制规则。

对于含匹配的序列，编码器用固定宽度的 8 或 16 字节复制处理不超过 16 字节的字面量。在小端平台上，如果字面量不超过 8 字节、匹配长度为 4–273 字节，编码器会用一次 32 位写入存放回溯距离和可选的单字节长度扩展。匹配探测的预留范围保证输入可读。回溯距离、末尾令牌和最后五个字面量保证输出空间足够，编码器完成帧时会覆盖多写的字节。

解码器先校验整个序列，再写入字面量和匹配内容。当字面量不超过八字节且输入充足时，两次四字节复制可覆盖全部字面量和部分已验证的匹配区。匹配展开时会先覆盖这些多写的字节，再读取它们。在现代 64 位 .NET 上，源区与目标区不重叠且长度不超过 32 字节的匹配采用有界的首尾复制。

回溯距离为 2–7 字节、匹配长度为 8–63 字节时，解码器先按顺序复制两次，每次两个字节，得到四个已初始化的字节。随后用原始周期的整数倍作为回溯距离，每次复制 4 或 8 字节。每次复制只读取已初始化的字节，写入不越过匹配末尾。

在支持 128 位 SIMD 的小端 64 位 .NET 上，解码器在寄存器中展开短周期，以 16 字节内最大的整周期倍数为步长重复写入向量。这条路径适用于回溯距离 2–7 字节、匹配长度 64–1,024 字节的片段，以及回溯距离 8–16 字节、匹配长度 256–1,024 字节的片段。最后一个向量恰好结束在匹配末尾。其他长重叠匹配采用互不重叠、逐次加宽的复制。`netstandard2.1` 仍可使用原生 Burst 匹配钩子。

## 验证

解码器在访问前检查字面量输入和输出范围、匹配距离、扩展规范性、输出长度和结束帧结构。`GetDecompressedSize` 验证头部，并在声明的输出超过帧体长度 255 倍时检查完整序列结构。`Decompress` 对普通帧执行完整的序列验证。跨度解码失败时，目标中可能已写入有效前缀。

对于超过该膨胀比的帧，自动分配的解压、`LuminBufferWriter` 解压和压缩集合读取均将单帧输出限制为 64 MiB。C++、Go、Java 和 TypeScript 的集合读取器也在分配解码存储前执行此限额。Python 和 Rust 绑定使用 C++ 读取器。声明的集合长度限额独立限制元素数量。处理更大的独立帧时，先按应用资源预算验证大小，再将调用方自备的目标传给 .NET 跨度重载或 C++ `decompress`。

## 在 C# 中使用独立的 LZAV 数据块

当读写双方约定使用 [LZAV 7.2](https://github.com/avaneev/lzav/blob/5a60cfd78e6f6dd8347a905d520b8d03ff5ea2f4/lzav.h) 格式 4 的原始数据块时，调用 `LuminCompressor.Lzav`。默认的 `LuminCompressor` 方法和 `[LuminPackCompress]` 仍使用 LUM2。读取数据块时需要显式选择编解码器。

请在数据块外单独保存原始长度。LZAV 数据块不含原始长度、魔数或校验和。若长度来自外部，先按应用的资源预算检查上限，再分配内存。输入跨度和输出跨度不能重叠。

```csharp
int originalLength = input.Length;
byte[] buffer = new byte[LuminCompressor.Lzav.GetMaxCompressedSize(originalLength)];
int written = LuminCompressor.Lzav.Compress(input, buffer);

byte[] restored = new byte[originalLength];
LuminCompressor.Lzav.Decompress(buffer.AsSpan(0, written), restored);
```

压缩时提供完整的容量上界，只保存返回长度内的字节。解压时传入完整的压缩块，输出跨度长度必须恰好等于原始长度。空输入压缩后为零字节，解压时使用空的输出跨度。数据块无效或输出长度不匹配时会抛出 `InvalidDataException`。失败后请丢弃目标缓冲区中的内容。

移植的默认编码器对小于 256 KiB 的输入使用 5 字节最小匹配长度，从 256 KiB 起使用 6 字节。小型哈希表最多占用 8 KiB 栈空间，较大的表从池中租用，上限为 1 MiB。解码器支持格式 4 中相应的十六进制前缀 `45` 和 `46`，检查回溯距离、长度扩展、末尾字面量和短块填充。[MIT 许可证](lzav-LICENSE.txt) 随 NuGet 包分发，路径为 `licenses/lzav-LICENSE.txt`。
