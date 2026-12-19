using System;
using System.Linq;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Reads fixed framework member names without allocating a string for each property.</summary>
internal static class JsonNamedFields
{
    /// <summary>Decodes a complete object and dispatches its fields independently of order.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="names">The required ASCII names in constructor order.</param>
    /// <param name="read">Emits one member read at the selected value token.</param>
    internal static void Read(CodeWriter w, string reader, string[] names, Action<int> read)
    {
        const string error = "global::LuminPack.Code.LuminPackExceptionHelper.ThrowFormatException";
        string token = reader + ".JsonTokenType.";
        w.Line("if (reader.CurrentTokenType != " + token + "ObjectStart) " + error + "(\"Expected a JSON object.\");");
        w.Line("int fields = 0;");
        w.Line("while (reader.Read<TLuminProfile>())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + token + "ObjectEnd) break;");
        w.Line("if (reader.CurrentTokenType != " + token + "String) " + error + "(\"Expected a property name.\");");
        w.Line("int field;");
        w.Line("if (default(TLuminProfile).JsonByteCount(1) == 1)");
        Match("Utf8");
        w.Line("else");
        Match("Utf16");
        w.Line("reader.CompleteValue();");
        w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType is " + token + "ObjectEnd or " + token + "ArrayEnd)");
        w.Indented(() => w.Line(error + "(\"Expected a property value.\");"));
        w.Line("switch (field)");
        w.Open();
        for (int i = 0; i < names.Length; ++i)
        {
            w.Line("case " + (1 << i) + ":");
            w.Open();
            read(i);
            w.Line("break;");
            w.Close();
        }
        w.Line("default: reader.Skip<TLuminProfile>(); break;");
        w.Close();
        w.Line("fields |= field;");
        w.Close();
        w.Line("if (reader.CurrentTokenType != " + token + "ObjectEnd || fields != " + ((1 << names.Length) - 1) + ")");
        w.Indented(() => w.Line(error + "(\"Incomplete JSON object. Expected " + string.Join(", ", names) + ".\");"));

        void Match(string encoding)
        {
            w.Open();
            w.Line("var name = reader.ReadString" + encoding + "<TLuminProfile>();");
            w.Line("field = " + string.Join(" : ", names.Select((name, i) => "name.Length == " + name.Length +
                string.Concat(name.Select((ch, j) => " && name[" + j + "] == '" + ch + "'")) + " ? " + (1 << i))) + " : 0;");
            w.Close();
        }
    }
}
