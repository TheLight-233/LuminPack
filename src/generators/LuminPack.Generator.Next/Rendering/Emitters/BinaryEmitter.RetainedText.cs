using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Restricts direct retained writes to plain fields with a single built-in string profile.</summary>
    /// <param name="model">The record that owns the field layout.</param>
    /// <returns>Whether the complete record can be written from scalar fields and string snapshots.</returns>
    internal static bool CanReserveTextObject(PayloadRenderModel model) =>
        model.Proven && HasPlainObjectBoundary(model) && model.DeclaredProfile == null &&
        model.Members.All(member => !member.Property && !member.Volatile && !member.Mirrored && member.ScopeProfile == null &&
            (member.Kind == RenderMemberKind.Text || member.IsFixed && !member.Raw));

    /// <summary>Writes a default-profile record directly when the existing buffer can hold its upper bound.</summary>
    /// <param name="model">The proven direct text record.</param>
    /// <returns>The retained entry and its local writer, followed by the caller's ordinary fallback.</returns>
    internal static string RetainedTextObject(PayloadRenderModel model)
    {
        using var w = new CodeWriter(0);
        string memory = w.A("Unsafe");
        string writer = w.A("LuminPackWriter");
        w.Line("if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::System.IntPtr>() == 8 && writerBuffer is not null && TryWriteText(writerBuffer, value)) return;");
        w.Blank();
        if (DirectInlining.Write(model, union: false, sizes: 0))
            w.Line("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
        w.Line("static bool TryWriteText(LuminBufferWriter buffer, %TYPE% value)");
        w.Open();
        w.Line("if (value is null)");
        w.Open();
        w.Line("ref byte marker = ref buffer.TryBeginFixedRoot(1);");
        w.Line("if (" + memory + ".IsNullRef(ref marker)) return false;");
        w.Line("marker = LuminPackCode.NullObject;");
        w.Line("buffer.CompleteWrite(1);");
        w.Line("return true;");
        w.Close();

        // The same reference must supply both the upper bound and the payload, even if the field changes.
        var members = model.Members;
        var terms = new List<string> { "1L" };
        for (int i = 0; i < members.Length; i++)
        {
            if (members[i].IsFixed)
                terms.Add(members[i].Width);
            else
            {
                string local = "text" + i.ToString(CultureInfo.InvariantCulture);
                w.Line("var " + local + " = value." + members[i].Name + ";");
                terms.Add("(4L + (" + local + " is null ? 0L : (long)" + local + ".Length * 2))");
            }
        }
        w.Line("long bound = " + string.Join(" + ", terms) + ";");
        w.Line("if (bound > int.MaxValue) return false;");
        w.Line("ref byte destination = ref buffer.TryBeginFixedRoot((int)bound);");
        w.Line("if (" + memory + ".IsNullRef(ref destination)) return false;");
        w.Line("destination = (byte)" + members.Length.ToString(CultureInfo.InvariantCulture) + ";");
        w.Line("ref byte cursor = ref " + memory + ".Add(ref destination, 1);");
        var stores = new List<string>();
        for (int i = 0; i < members.Length; i++)
        {
            if (members[i].IsFixed)
            {
                int last = RunEnd(members, i);
                WriteFixedPrefix(members, last, w, stores, "value", "cursor", null, i);
                i = last;
            }
            else
            {
                string local = "text" + i.ToString(CultureInfo.InvariantCulture);
                stores.Add("cursor = ref " + memory + ".Add(ref cursor, (nint)(uint)" + writer + ".WriteReservedUtf16Record(ref cursor, " + local + "));");
            }
        }
        JsonEmitter.Lines(w, stores);
        w.Line("buffer.CompleteWrite((int)" + memory + ".ByteOffset(ref destination, ref cursor));");
        w.Line("return true;");
        w.Close();
        return CodeWriter.EscapeKeywordMembers(w.Text).Replace("\r", string.Empty);
    }
}
