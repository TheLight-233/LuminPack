# LuminPack.ServiceStackText

[简体中文](../../../docs/modules/LuminPack.ServiceStackText.cn.md)

This optional .NET Standard 2.1 adapter reads and writes a public JSON DTO through `ServiceStack.Text.JsonSerializer`. Reference the project from source or build a local NuGet package with `dotnet pack`.

Create a `LuminPackJsonAdapter<TModel, TContract>` with the two typed mappings, then call `Serialize` and `Deserialize` at the document boundary. ServiceStack.Text applies the caller's `JsConfig` settings to the DTO. Its .NET serializer can write `null` elements in POCO collections as `{}`. If the contract requires those elements to remain `null`, verify that shape with the selected serializer.

[JSON compatibility guide and example](https://github.com/TheLight-233/LuminPack/blob/main/docs/json-compatibility.md#net)
