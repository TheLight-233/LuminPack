using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Reads JSON map entries after opening the array of pairs.</summary>
internal static class DictionaryJsonArrayReader
{
    /// <summary>Decodes each pair and skips unrelated entries and any extra array elements.</summary>
    /// <param name="w">The generated formatter writer.</param>
    /// <param name="keyOwner">The key reader.</param>
    /// <param name="valueOwner">The value reader.</param>
    /// <param name="key">The key type spelling.</param>
    /// <param name="value">The value type spelling.</param>
    /// <param name="jsonReader">The JSON reader type spelling.</param>
    /// <param name="store">The statement committing this pair.</param>
    /// <param name="seedValue">An optional seed applied only when a value token is present.</param>
    /// <param name="beforeStore">An optional emitter preparing storage for this pair.</param>
    /// <param name="seedKey">An optional seed applied only when an entry key is present.</param>
    internal static void Emit(CodeWriter w, string keyOwner, string valueOwner, string key, string value, string jsonReader,
        string store, string? seedValue = null, System.Action<CodeWriter>? beforeStore = null, string? seedKey = null)
    {
        w.Line("while (reader.Read<TLuminProfile>())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Line("    break;");
        // An entry that is not an array is skipped whole, which keeps the outer array boundary.
        w.Line("if (reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayStart)");
        w.Open();
        w.Line("reader.Skip<TLuminProfile>();");
        w.Line("continue;");
        w.Close();
        w.Blank();
        w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
        w.Line(key + " key = default !;");
        w.Line(value + " itemValue = default !;");
        w.Line("if (reader.Read<TLuminProfile>() && reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Open();
        if (seedKey != null)
            w.Line(seedKey);
        w.Line(keyOwner + ".Read<TLuminProfile>(ref reader, ref key);");
        w.Line("if (reader.Read<TLuminProfile>() && reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Open();
        if (seedValue != null)
            w.Line(seedValue);
        w.Line(valueOwner + ".Read<TLuminProfile>(ref reader, ref itemValue);");
        // A missing value has already consumed the entry end; drain only after an actual value.
        w.Line("while (reader.Read<TLuminProfile>())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Line("    break;");
        w.Line("reader.Skip<TLuminProfile>();");
        w.Close();
        w.Close();
        w.Close();
        beforeStore?.Invoke(w);
        w.Line(store);
        w.Close();
    }
}
