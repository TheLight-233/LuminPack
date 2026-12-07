# LuminPack.ServiceStackText

[English](../../src/adapters/LuminPack.ServiceStackText/README.md)

这是可选的 .NET Standard 2.1 适配器，由 `ServiceStack.Text.JsonSerializer` 读写对外 JSON DTO。可以引用源码项目，也可以用 `dotnet pack` 生成本地 NuGet 包。

给 `LuminPackJsonAdapter<TModel, TContract>` 传入两个类型化映射，在文档边界调用 `Serialize` 和 `Deserialize`。ServiceStack.Text 会把调用方的 `JsConfig` 设置应用到 DTO。其 .NET 序列化器可能把 POCO 集合中的 `null` 元素写成 `{}`。若契约要求保留这些 `null`，请用选定的序列化器验证实际格式。

[JSON 兼容指南与示例](../json-compatibility.cn.md#net)
