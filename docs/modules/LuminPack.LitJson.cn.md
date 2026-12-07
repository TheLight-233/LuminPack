# LuminPack.LitJson

[English](../../src/adapters/LuminPack.LitJson/README.md)

这是可选的 .NET Standard 2.1 适配器，由 LitJSON 的 `JsonMapper` 读写对外 JSON DTO。可以引用源码项目，也可以用 `dotnet pack` 生成本地 NuGet 包。

给 `LuminPackJsonAdapter<TModel, TContract>` 传入两个类型化映射，在文档边界调用 `Serialize` 和 `Deserialize`。LitJSON 的文档写入器要求根 DTO 为对象或数组，适配器也支持引用类型模型的根级 `null`。读取器接收一份使用双引号字符串的文档。

[JSON 兼容指南与示例](../json-compatibility.cn.md#net)
