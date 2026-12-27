#nullable disable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Recognizes callback-free positional class records whose complete wire width is known.</summary>
    /// <param name="model">The candidate class record.</param>
    /// <returns>Whether the write may reserve and publish its record once.</returns>
    internal static bool CanReserveFixedObject(PayloadRenderModel model) =>
        model.Protobuf == null && model.Net8 && !model.IsStruct && model.TypeParameters.Length == 0 && !model.UnionRoot && !model.TrackReferences &&
        model.Rejection == null && model.Version == null && model.Bounded == null && model.Mirror == null &&
        !model.HasCallbacks && model.Rent == null && model.CollectionBase == null && model.Members.Length != 0 &&
        model.Members.All(member => member.IsFixed && !member.Volatile && !member.Mirrored && !member.Property);

    /// <summary>Checks the record boundary shared by nullable roots and their nested class fields.</summary>
    /// <param name="model">The candidate positional object.</param>
    /// <returns>Whether the record may be written without observing any writer state.</returns>
    private static bool HasPlainObjectBoundary(PayloadRenderModel model) =>
        model.Protobuf == null && model.Net8 && !model.IsStruct && model.TypeParameters.Length == 0 && !model.UnionRoot && !model.TrackReferences &&
        !model.Recursive && model.Rejection == null && model.Version == null && model.Bounded == null && model.Mirror == null &&
        model.SequenceBase == null && model.CollectionBase == null && model.Redirect == null && !model.HasCallbacks && model.Rent == null;

    /// <summary>Proves a field-only record can share one window for all nullable values and class fields.</summary>
    /// <param name="model">The positional object at the start of the window.</param>
    /// <returns>Whether every store has a finite upper bound and at least one field has variable width.</returns>
    internal static bool CanReserveBoundedNullableObject(PayloadRenderModel model)
    {
        if (!HasPlainObjectBoundary(model))
            return false;
        bool variable = false;
        long known = 1;
        foreach (var member in model.Members)
        {
            if (member.Volatile || member.Mirrored || member.Property)
                return false;
            if (member.IsFixed)
            {
                known += member.Size;
                continue;
            }
            variable = true;
            if (member.NativeNullablePayload != null)
            {
                known++;
                continue;
            }
            int width = NestedFieldBound(member);
            if (width == 0)
                return false;
            known += width;
        }
        // Runtime-sized unmanaged and nullable fields still participate in the checked root bound.
        return variable && known <= int.MaxValue;
    }

    /// <summary>Counts a nested record's marker and largest field payload without inspecting the input.</summary>
    /// <param name="member">The field in the parent record.</param>
    /// <returns>The maximum constant width, or zero for a field that needs its ordinary writer.</returns>
    private static int NestedFieldBound(RenderMember member)
    {
        if (member.Volatile || member.Mirrored || member.Property || member.ScopeProfile != null)
            return 0;
        if (member.IsFixed)
            return member.Raw ? 0 : member.Size;
        if (member.Kind != RenderMemberKind.Object)
            return 0;
        var child = member.Nested;
        if (!HasPlainObjectBoundary(child) || child.MemberWrite || child.DeclaredProfile != null ||
            !CanCallStreamMemberWriter(child) || HasWriteProfile(child))
            return 0;
        long width = 1;
        foreach (var field in child.Members)
        {
            int part = NestedFieldBound(field);
            if (part == 0)
                return 0;
            width += part;
        }
        return width <= int.MaxValue ? (int)width : 0;
    }

    /// <summary>Recognizes a constant-width prefix followed by a single native nullable field.</summary>
    /// <param name="model">The bounded positional record.</param>
    /// <returns>Whether the final field alone determines the difference from the maximum width.</returns>
    private static bool HasNullableTail(PayloadRenderModel model) =>
        model.Members[model.Members.Length - 1].NativeNullablePayload != null &&
        model.Members.Take(model.Members.Length - 1).All(member => member.IsFixed && !member.Raw);

    /// <summary>Writes the original positional record into a window that fits every nullable presence pattern.</summary>
    /// <param name="model">The proven nullable record.</param>
    /// <param name="w">The generated source writer.</param>
    /// <returns>The bounded writer's source statements.</returns>
    private static List<string> BoundedNullableStores(PayloadRenderModel model, CodeWriter w)
    {
        string unsafeType = w.A("Unsafe");
        string writer = w.A("LuminPackWriter");
        string memberCount = model.Members.Length.ToString(CultureInfo.InvariantCulture);
        var body = new List<string>
        {
            "destination = (byte)" + memberCount + ";",
            "ref byte cursor = ref " + unsafeType + ".Add(ref destination, 1);",
        };
        for (int index = 0; index < model.Members.Length; index++)
        {
            var member = model.Members[index];
            if (member.Kind == RenderMemberKind.Object)
            {
                // Snapshot each reference once. A null child occupies only its marker.
                string root = BinaryRoot(w, member.Nested);
                string item = "child" + index.ToString(CultureInfo.InvariantCulture);
                body.Add("var " + item + " = value." + member.Name + ";");
                body.Add("if (" + item + " is null)");
                body.Add("{");
                body.Add("cursor = (byte)255;");
                body.Add("cursor = ref " + unsafeType + ".Add(ref cursor, 1);");
                body.Add("}");
                body.Add("else");
                body.Add("{");
                if (CanReserveFixedObject(member.Nested))
                {
                    body.Add(root + "WriteFixedRoot(ref cursor, " + item + ");");
                    body.Add("cursor = ref " + unsafeType + ".Add(ref cursor, " + root + "FixedRootWidth());");
                }
                else
                    body.Add("cursor = ref " + unsafeType + ".Add(ref cursor, " + root + "WriteBoundedNullableRoot(ref cursor, " + item + "));");
                body.Add("}");
                continue;
            }
            int last = member.IsFixed ? RunEnd(model.Members, index) : index;
            if (last > index)
            {
                WriteFixedPrefix(model.Members, last, w, body, "value", "cursor", null, index);
                index = last;
                continue;
            }
            if (index == model.Members.Length - 1 && HasNullableTail(model))
            {
                // Share the captured presence bit between the exact store and the width. The next
                // record can advance without subtracting and then re-adding the starting cursor.
                string type = member.NativeNullablePayload;
                body.Add("var tail = value." + member.Name + ";");
                body.Add(writer + ".WriteReservedNullable<" + type + ">(ref cursor, tail);");
                body.Add("return NullableRootBound() - (tail.HasValue ? 0 : " + unsafeType + ".SizeOf<" + type + ">());");
                return body;
            }
            string store = member.NativeNullablePayload is { } nullable
                ? "WriteReservedNullable<" + nullable + ">(ref cursor, value." + member.Name + ")"
                : "WriteReserved(ref cursor, in value." + member.Name + ")";
            body.Add("cursor = ref " + writer + "." + store + ";");
        }
        body.Add("return (int)" + unsafeType + ".ByteOffset(ref destination, ref cursor);");
        return body;
    }

    /// <summary>Writes one fixed class through a single checked reservation and cursor publication.</summary>
    /// <param name="model">The class record.</param>
    /// <param name="w">The generated source writer.</param>
    /// <returns>The write statements.</returns>
    private static List<string> ReservedFixedObject(PayloadRenderModel model, CodeWriter w)
    {
        var body = new List<string>
        {
            "var value = input;",
            "ref byte cursor = ref writer.Cursor;",
            "if (value is null)",
            "{",
            "cursor = ref writer.ReserveRecord(ref cursor, 1);",
            "cursor = (byte)255;",
            "writer.Cursor = ref " + w.A("Unsafe") + ".Add(ref cursor, 1);",
            "return;",
            "}",
            "cursor = ref writer.ReserveRecord(ref cursor, FixedRootWidth());",
            "WriteFixedRoot(ref cursor, value);",
        };
        body.Add("cursor = ref " + w.A("Unsafe") + ".Add(ref cursor, FixedRootWidth());");
        body.Add("writer.Cursor = ref cursor;");
        return body;
    }

    /// <summary>Publishes both positional markers, the definition id and fixed fields in one cursor update.</summary>
    /// <param name="model">A tracked positional record with only direct fixed fields.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="room">The existing bound for the reference header and complete positional record.</param>
    /// <returns>The reserved definition stores.</returns>
    private static List<string> FixedReferenceWriteBody(PayloadRenderModel model, CodeWriter w, string room)
    {
        var body = new List<string>
        {
            "writer.EnsureAdditionalCapacity(" + room + ");",
            "ref byte cursor = ref writer.Cursor;"
        };
        WriteFixedDefinition(model, w, body, "input");
        body.Add("writer.Cursor = ref cursor;");
        return body;
    }

    /// <summary>Stores an assigned reference id and its fixed positional record at the reserved cursor.</summary>
    /// <param name="model">The direct, nonrecursive tracked class.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The statements to append to.</param>
    /// <param name="value">The non-null instance already registered as reference.</param>
    internal static void WriteFixedDefinition(PayloadRenderModel model, CodeWriter w, List<string> body, string value)
    {
        string count = model.Members.Length.ToString(CultureInfo.InvariantCulture);
        body.Add("cursor = (byte)" + count + ";");
        body.Add("cursor = ref " + w.A("LuminPackWriter") + ".StoreVarInt(ref " + w.A("Unsafe") + ".Add(ref cursor, 1), (uint)reference);");
        WriteFixedObject(model, w, body, value, "cursor", count);
    }

    /// <summary>Loads a complete positional definition or calls the ordinary reader for partial or malformed input.</summary>
    /// <param name="model">The compact tracked record without custom construction or field validation.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="body">The definition statements after shell registration.</param>
    /// <param name="record">The ordinary checked record reader.</param>
    internal static void ReadFixedDefinition(PayloadRenderModel model, CodeWriter w, List<string> body, string record)
    {
        var members = model.Members;
        int last = members.Length - 1;
        string width = Width(members, 0, last);
        string memory = w.A("Unsafe");
        // Registration can initialize the type. Check the member count afterwards, just as
        // the ordinary record reader does, before loading anything from the checked window.
        body.Add("if (fits && reader.Cursor == " + members.Length.ToString(CultureInfo.InvariantCulture) + ")");
        body.Add("{");
        body.Add("ref byte cursor = ref " + memory + ".Add(ref reader.Cursor, 1);");
        body.Add("reader.Cursor = ref " + memory + ".Add(ref cursor, " + width + ");");
        if (last > 0)
        {
            body.Add("if (" + Proof(w, members, 0, last, "instance", readOnly: false, coreLayout: true) + ")");
            body.Add("\t" + w.A("LuminPackMarshal") + ".CopyBlockUnaligned(ref " +
                Bytes(w, members[0], "instance", readOnly: false) + ", ref cursor, (uint)(" + width + "));");
            body.Add("else");
            body.Add("{");
        }
        ReadFixedFields(model, w, body, 0, last, "instance", "cursor", plain: false);
        if (last > 0)
            body.Add("}");
        body.Add("}");
        body.Add("else");
        body.Add("\t" + record + "(ref reader, ref instance);");
    }

    /// <summary>Returns the complete non-null record width, including its member marker.</summary>
    /// <param name="model">The fixed class record.</param>
    /// <returns>The generated checked width.</returns>
    internal static string FixedObjectWidth(PayloadRenderModel model) =>
        "checked(1 + " + Width(model.Members, 0, model.Members.Length - 1) + ")";

    /// <summary>Loads the fields of a validated run at their individual wire offsets.</summary>
    /// <param name="model">The record and its Boolean policy.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">Receives the field assignments.</param>
    /// <param name="first">The first field of the run.</param>
    /// <param name="last">The final field of the run.</param>
    /// <param name="owner">The destination instance.</param>
    /// <param name="cursor">The first payload byte of the run.</param>
    /// <param name="plain">Whether the payload template supplies its own Unsafe alias.</param>
    internal static void ReadFixedFields(PayloadRenderModel model, CodeWriter w, List<string> body, int first, int last,
        string owner, string cursor, bool plain)
    {
        string offset = "0";
        for (int index = first; index <= last; index++)
        {
            var field = model.Members[index];
            string read = field.IsBoolean && !model.Trusted
                ? w.A("LuminPackInputPolicy") + ".ReadBoolean"
                : w.A("LuminPackReader") + ".Read<" + (field.IsBoolean ? "bool" : field.Scalar) + ">";
            body.Add(owner + "." + field.Name + " = " + read + "(ref " + At(w, cursor, offset, plain) + ");");
            offset = Add(offset, field.Width);
        }
    }

    /// <summary>Stores a complete non-null fixed class at a cursor with reserved room.</summary>
    /// <param name="model">The fixed class record.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="body">The receiving statement list.</param>
    /// <param name="value">The non-null class instance.</param>
    /// <param name="cursor">The cursor over proven writable storage.</param>
    /// <param name="count">The one-byte member marker.</param>
    internal static void WriteFixedObject(PayloadRenderModel model, CodeWriter w, List<string> body, string value, string cursor, string count)
        => WriteFixedPrefix(model.Members, model.Members.Length - 1, w, body, value, cursor, count);

    /// <summary>Stores a fixed field run and its optional positional header through a local cursor.</summary>
    /// <param name="members">The complete ordered members.</param>
    /// <param name="last">The last field before a variable or observable member.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="body">The receiving write statements.</param>
    /// <param name="value">The expression holding the object.</param>
    /// <param name="cursor">The writable destination cursor.</param>
    /// <param name="count">The one-byte member marker, or null for a payload without an object header.</param>
    /// <param name="first">The first field of the run.</param>
    private static void WriteFixedPrefix(RenderMember[] members, int last, CodeWriter w, List<string> body, string value, string cursor, string count,
        int first = 0)
    {
        string width = Width(members, first, last);
        string unsafeType = w.A("Unsafe");
        if (count != null)
        {
            body.Add(cursor + " = (byte)" + count + ";");
            body.Add(cursor + " = ref " + unsafeType + ".Add(ref " + cursor + ", 1);");
        }
        if (last > first)
        {
            body.Add("{");
            body.Add("ref byte prefixSource = ref " + Bytes(w, members[first], value, readOnly: true) + ";");
            body.Add("if (" + Proof(w, members, first, last, value, readOnly: true, coreLayout: true, firstAddress: "prefixSource") + ")");
            body.Add("\t" + w.A("LuminPackMarshal") + ".CopyBlockUnaligned(ref " + cursor + ", ref prefixSource, (uint)(" + width + "));");
            body.Add("else");
            body.Add("{");
        }
        AddScalarStores(w, members, first, last, cursor, body, value);
        if (last > first)
        {
            body.Add("}");
            body.Add("}");
        }
        body.Add(cursor + " = ref " + unsafeType + ".Add(ref " + cursor + ", " + width + ");");
    }
}
