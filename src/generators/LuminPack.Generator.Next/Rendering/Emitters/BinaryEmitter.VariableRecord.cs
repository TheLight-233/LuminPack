#nullable disable
using System.Collections.Generic;
using System.Globalization;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Checks that a record can be captured, bounded and stored without running user code.</summary>
    /// <param name="model">The concrete positional element or Union case.</param>
    /// <returns>Whether the complete record can be attempted at a collection's local cursor.</returns>
    internal static bool CanWriteVariableRecord(PayloadRenderModel model)
    {
        if (!HasPlainObjectBoundary(model) || model.Unity || model.DeclaredProfile != null || model.StreamRecord ||
            model.MixedRecord || model.Limits?.Explicit == true || !DirectInlining.ReservedStores(model))
            return false;
        bool variable = false;
        foreach (var member in model.Members)
        {
            if (member.Mirrored || member.Volatile || member.Property || member.ScopeProfile != null)
                return false;
            if (member.IsFixed && !member.Raw && member.Size > 0)
                continue;
            // Restrict collection snapshots to native scalar storage already accepted by the record writer.
            if (member.Kind != RenderMemberKind.Text && !member.ReservableSpan &&
                !(member.Kind == RenderMemberKind.Array && !member.FormatterCall && CheckedRawElement(member.Scalar)))
                return false;
            variable = true;
        }
        return variable;
    }

    /// <summary>Writes a complete bounded record or returns a null cursor before its first store.</summary>
    /// <param name="model">A record accepted by the variable window check.</param>
    /// <param name="w">The collection writer.</param>
    /// <param name="tag">The exact Union tag, or null for a positional member count.</param>
    internal static void WriteVariableRecord(PayloadRenderModel model, CodeWriter w, string tag)
    {
        string writer = w.A("LuminPackWriter");
        var members = model.Members;
        var snapshots = ReservedRecordSnapshots(model);
        int bytes = tag == null ? sizeof(byte) : sizeof(uint);
        var terms = new List<string>();
        var stores = new List<string>();
        bool hasSpan = false;
        for (int index = 0; index < members.Length; index++)
        {
            var member = members[index];
            if (member.IsFixed)
            {
                int last = RunEnd(members, index);
                WriteFixedPrefix(members, last, w, stores, "value", "cursor", null, index);
                for (int field = index; field <= last; field++)
                    bytes += members[field].Size;
                index = last;
                continue;
            }
            bytes += sizeof(int);
            string name = snapshots[index];
            if (member.Kind == RenderMemberKind.Text)
            {
                w.Line("string? " + name + " = value." + member.Name + ";");
                terms.Add("(" + name + " is null ? 0L : 2L * " + name + ".Length)");
                stores.Add("cursor = ref writer.WriteReservedRecordString<" + Profile + ">(ref cursor, " + name + ");");
            }
            else
            {
                w.Line("var " + name + " = " + writer + ".Capture(value." + member.Name + ");");
                hasSpan = true;
                terms.Add("PayloadBytes(" + name + ".Elements)");
                stores.Add("cursor = ref " + writer + ".WriteReservedSpanInline(ref cursor, " + name + ".IsNull, " + name + ".Elements);");
            }
        }
        if (hasSpan)
        {
            // RawRecord.Bound uses checked Int32 arithmetic. Let oversized records reach the checked
            // writer after the preceding records have been published, even in a checked consumer.
            w.Line("static long PayloadBytes<T>(global::System.ReadOnlySpan<T> elements) where T : unmanaged =>");
            w.Indented(() => w.Line("(long)elements.Length * " + w.A("Unsafe") + ".SizeOf<T>();"));
        }
        string bound = bytes.ToString(CultureInfo.InvariantCulture) + "L + " + string.Join(" + ", terms);
        w.Line("if (room < " + bound + ") return ref " + w.A("Unsafe") + ".NullRef<byte>();");
        string marker = tag ?? "(byte)" + members.Length.ToString(CultureInfo.InvariantCulture);
        string type = tag == null ? "byte" : "uint";
        w.Line("ref byte cursor = ref " + writer + ".WriteReserved<" + type + ">(ref start, " + marker + ");");
        JsonEmitter.Lines(w, stores);
        w.Line("return ref cursor;");
    }
}
