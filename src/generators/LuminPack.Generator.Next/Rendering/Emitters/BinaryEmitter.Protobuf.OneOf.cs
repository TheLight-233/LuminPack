#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Captures grouped fields once and rejects ambiguous selections before writing any payload.</summary>
    /// <param name="body">Statements for the generated writer or storage comparison.</param>
    /// <param name="model">The containing Protobuf message.</param>
    /// <param name="w">The generated file.</param>
    /// <param name="compare">Whether a conflict should abandon storage reuse.</param>
    private static void CaptureProtoGroups(List<string> body, PayloadRenderModel model, CodeWriter w, bool compare)
    {
        foreach (var group in Enumerable.Range(0, model.Protobuf.Length).Where(i => model.Protobuf[i].Group != null)
                     .GroupBy(i => model.Protobuf[i].Group))
        {
            var present = new List<string>();
            foreach (int i in group)
            {
                string item = "field" + VersionNumber(i);
                RenderMember member = model.Members[i];
                body.Add("var " + item + " = " + (member.Mirrored ? "local." : "value!.") + member.Name + ";");
                present.Add("(" + item + " is null ? 0 : 1)");
            }
            if (present.Count > 1)
            {
                body.Add("if (" + string.Join(" + ", present) + " > 1)");
                body.Add(compare ? "\treturn false;" : "\t" + w.A("LuminPackExceptionHelper") +
                    ".ThrowArgumentException(\"Multiple members of a Protobuf oneof are set.\");");
            }
        }
    }

    /// <summary>Emits a single message field after the Union's exact or virtual dispatch.</summary>
    /// <param name="item">The selected concrete message.</param>
    /// <param name="w">The generated file.</param>
    /// <param name="value">The typed case receiver.</param>
    internal static void WriteOneOfArm(UnionRenderCase item, CodeWriter w, string value)
    {
        var body = new List<string>();
        BeginProtoMessage(body, (uint)item.Id, "child");
        foreach (string line in body)
            w.Line(line);
        w.Line(w.A("LuminPackSerializer") + "." + ProtoOwner(item.Type) + "WriteProtobuf(ref writer, " + value + ");");
        w.Line("writer.EndProtobufLength(child);");
    }

    /// <summary>Publishes bounded root operations and typed branch readers shared by inline and wrapped oneofs.</summary>
    /// <param name="model">The Union declaration and its case numbers.</param>
    /// <param name="w">The generated file.</param>
    /// <param name="constraint">The binary profile constraint.</param>
    /// <param name="inline">The inline attribute.</param>
    internal static void EmitOneOfReader(PayloadRenderModel model, CodeWriter w, string constraint, string inline)
    {
        string type = model.GlobalName + "?";
        EmitProtobufReader(model, w, "(scoped ref LuminPackReader reader, scoped ref " + type + " value)", constraint, inline);
        var read = new List<string>
        {
            type + " selected = merge ? value : null;",
            "while (!message.End)",
            "{",
            "uint tag = message.ReadTag();",
            "switch (tag)",
            "{",
        };
        var match = new List<string>
        {
            "if (value is null) return true;",
            "if (message.End) return false;",
            "switch (message.ReadTag())",
            "{",
        };
        bool retain = model.Net8 && model.Protobuf.All(field => field.CanMatch);
        foreach (UnionRenderCase item in model.UnionCases)
        {
            string number = VersionNumber(item.Id);
            string owner = ProtoOwner(item.Type);
            string tag = ProtoTag((uint)item.Id, 2);
            string seed = !model.Net8 ? "" : retain ? ", merge ? null : value, detach" : ", null, false";
            ReadOneOfArm(read, model.GlobalName, (uint)item.Id, "selected", seed);
            match.Add("case " + tag + ": return value is " + item.Type + " case" + number + " && " +
                owner + "MatchesProtobuf(message.ReadBlock(), case" + number + ");");

            // Only the currently staged case can merge. A previous published case may supply matching
            // storage on the first occurrence, but must never be mutated before the entire read succeeds.
            var arm = new List<string>
            {
                "var child = selected as " + item.Type + ";",
                "bool same = child is not null;",
            };
            if (model.Net8)
                arm.Add("if (selected is null) child = previous as " + item.Type + ";");
            arm.Add(owner + "ReadProtobuf(message, ref child, same" + (model.Net8 ? ", detach" : "") + ");");
            arm.Add("selected = child;");
            Method(w, arm, "ReadCase" + number, false, "", "",
                "(" + ProtoReader + " message, scoped ref " + type + " selected" +
                (model.Net8 ? ", " + type + " previous, bool detach" : "") + ")", inline);
        }
        read.Add("default: message.Skip(tag); break;");
        read.Add("}");
        read.Add("}");
        read.Add("value = selected;");
        string parameters = "(" + ProtoReader + " message, scoped ref " + type + " value, bool merge";
        if (model.Net8)
        {
            match.Add("default: return false;");
            match.Add("}");
            Method(w, match, "MatchesOneOf", false, "", "", "(ref " + ProtoReader + " message, " + type + " value)", null, "bool");
            Method(w, new List<string> { "return MatchesOneOf(ref message, value) && message.End;" },
                "MatchesProtobuf", false, "", "", "(" + ProtoReader + " message, " + type + " value)", inline, "bool");
            Method(w, new List<string> { "ReadProtobuf(message, ref value, merge, !merge && value is not null);" },
                "ReadProtobuf", false, "", "", parameters + ")", inline);
        }
        Method(w, read, "ReadProtobuf", false, "", "", parameters + (model.Net8 ? ", bool detach)" : ")"), null);
    }

    /// <summary>Dispatches from the enclosing tag switch without a second tag read or a synthetic wrapper.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="type">The Union root type.</param>
    /// <param name="number">The branch field number.</param>
    /// <param name="target">The staged choice.</param>
    /// <param name="seed">The optional prior value and detach arguments for a modern reader.</param>
    private static void ReadOneOfArm(List<string> body, string type, uint number, string target, string seed)
    {
        body.Add("case " + ProtoTag(number, 2) + ":");
        body.Add("\t" + ProtoOwner(type) + "ReadCase" + VersionNumber((int)number) + "(message.ReadBlock(), ref " +
            target + seed + ");");
        body.Add("\tbreak;");
    }
}
