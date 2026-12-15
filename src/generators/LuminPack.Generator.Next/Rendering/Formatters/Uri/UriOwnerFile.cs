using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared binary and JSON formatter owner of <c>System.Uri</c>.</summary>
/// <remarks>The binary record stores the original string behind a memberless object header; the JSON form reads and writes
/// the same string directly.</remarks>
internal static class UriOwnerFile
{
    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, GeneratedOperations operations) =>
        SpecialOwnerFile.Render(set, operations, "Uri", "global::System.Uri", true, BinaryWrite, BinaryRead, JsonWrite, JsonRead);

    /// <summary>Handles binary write for <c>UriOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    private static void BinaryWrite(CodeWriter w, SpecialOwnerContext context)
    {
        w.Line("if (value == null)");
        w.Open();
        w.Line("writer.WriteNullObjectHeader();");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line("writer.WriteObjectHeader(0);");
        w.Line("writer.Write<" + context.Profile + ">(value.OriginalString);");
    }

    /// <summary>Handles binary read for <c>UriOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    private static void BinaryRead(CodeWriter w, SpecialOwnerContext context)
    {
        w.Line("if (!reader.TryReadObjectHead())");
        w.Open();
        w.Line("value = null;");
        w.Line("return;");
        w.Close();
        w.Blank();
        const string options = "global::LuminPack.Option.";
        w.Line("var current = (typeof(" + context.Profile + ") == typeof(" + options + "LuminPackUtf16LengthOptions) ||");
        w.Line("    typeof(" + context.Profile + ") == typeof(" + options + "LuminPackUtf8LengthOptions) ||");
        w.Line("    typeof(" + context.Profile + ") == typeof(" + options + "LuminPackDefaultOptions)) &&");
        w.Line("    value?.GetType() == typeof(global::System.Uri) ? value.OriginalString : null;");
        w.Line("var str = reader.Read<" + context.Profile + ">(current);");
        w.Line("value = str == null ? null : new global::System.Uri(str, global::System.UriKind.RelativeOrAbsolute);");
    }

    /// <summary>Handles JSON write for <c>UriOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    private static void JsonWrite(CodeWriter w, SpecialOwnerContext context)
    {
        w.Line("if (value == null)");
        w.Open();
        w.Line("writer.WriteNull<" + context.Profile + ">();");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line("writer.Write<" + context.Profile + ">(value.OriginalString);");
    }

    /// <summary>Handles JSON read for <c>UriOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    private static void JsonRead(CodeWriter w, SpecialOwnerContext context)
    {
        w.Line("if (reader.IsNull())");
        w.Open();
        w.Line("value = null;");
        w.Line("return;");
        w.Close();
        w.Blank();
        const string options = "global::LuminPack.Option.";
        w.Line("string text;");
        w.Line("if ((typeof(" + context.Profile + ") == typeof(" + options + "LuminPackUtf16LengthOptions) ||");
        w.Line("    typeof(" + context.Profile + ") == typeof(" + options + "LuminPackDefaultOptions)) &&");
        w.Line("    value?.GetType() == typeof(global::System.Uri) && reader.CurrentTokenType == " +
            context.JsonReader + ".JsonTokenType.String)");
        w.Indented(() => w.Line("text = ReadRetainedUriText(ref reader, value.OriginalString);"));
        w.Line("else");
        w.Indented(() => w.Line("text = reader.Read<string, " + context.Profile + ">() ?? string.Empty;"));
        w.Line("value = new global::System.Uri(text, global::System.UriKind.RelativeOrAbsolute);");
        w.Blank();
        w.Line(w.MethodImpl("NoInlining"));
        w.Line("static string ReadRetainedUriText(scoped ref " + context.JsonReader + " reader, string text)");
        w.Open();
        w.Line("reader.Read<" + context.Profile + ">(ref text);");
        w.Line("return text;");
        w.Close();
    }
}
