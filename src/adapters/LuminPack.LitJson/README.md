# LuminPack.LitJson

[简体中文](../../../docs/modules/LuminPack.LitJson.cn.md)

This optional .NET Standard 2.1 adapter reads and writes a public JSON DTO through LitJSON's `JsonMapper`. Reference the project from source or build a local NuGet package with `dotnet pack`.

Create a `LuminPackJsonAdapter<TModel, TContract>` with the two typed mappings, then call `Serialize` and `Deserialize` at the document boundary. Use an object or array DTO at the root for LitJSON's document writer. The adapter also handles a `null` root for reference models. The reader expects a single document with double-quoted strings.

[JSON compatibility guide and example](https://github.com/TheLight-233/LuminPack/blob/main/docs/json-compatibility.md#net)
