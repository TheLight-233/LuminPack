using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits JSON-only owners without defining a binary representation for arbitrary JSON.</summary>
internal static class JsonDomOwnerFile
{
    /// <summary>Renders a DOM root or member in the caller's document profile.</summary>
    /// <param name="set">The selected formatter dependencies and aliases.</param>
    /// <param name="operations">Only requested entry directions are emitted.</param>
    /// <param name="name">The public DOM type in the LuminPack namespace.</param>
    /// <returns>The complete formatter source.</returns>
    internal static string Render(SharedFormatterSet set, GeneratedOperations operations, string name)
    {
        string type = "global::LuminPack." + name;
        bool reference = name != "LuminJsonElement";
        return SpecialOwnerFile.Render(set, operations, name, type, reference, RejectBinary, RejectBinary, Write, Read);

        void RejectBinary(CodeWriter w, SpecialOwnerContext context) =>
            w.Line(w.A("LuminPackExceptionHelper") + ".ThrowNotSupportedException(\"" + name + " is a JSON-only type.\");");

        void Write(CodeWriter w, SpecialOwnerContext context)
        {
            if (reference)
            {
                w.Line("if (value is null)");
                w.Open();
                w.Line("writer.WriteNull<" + context.Profile + ">();");
                w.Line("return;");
                w.Close();
            }
            string receiver = name == "LuminJsonDocument" ? "value.RootElement" : "value";
            w.Line(receiver + ".WriteTo<" + context.Profile + ">(ref writer);");
        }

        void Read(CodeWriter w, SpecialOwnerContext context)
        {
            if (reference && name != "LuminJsonDocument")
            {
                w.Line("if (reader.IsNull())");
                w.Open();
                w.Line("value = null!;");
                w.Line("reader.CompleteValue();");
                w.Line("return;");
                w.Close();
            }
            string target = name is "LuminJsonElement" or "LuminJsonDocument" ? type : "global::LuminPack.LuminJsonNode";
            string read = target + ".ReadFrom<" + context.Profile + ">(ref reader)";
            if (target == type)
                w.Line("value = " + read + ";");
            else
            {
                w.Line("var node = " + read + ";");
                w.Line("value = node as " + type + " ?? " + w.A("LuminPackExceptionHelper") +
                    ".ThrowInvalidOperationException<" + type + ">(\"Expected a " + name + " value.\");");
            }
        }
    }
}
