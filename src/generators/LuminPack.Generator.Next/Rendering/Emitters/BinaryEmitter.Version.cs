#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Shares the cold slot delegate among writer-only version owners in one assembly.</summary>
    /// <remarks>The nested type is not named <c>VersionWriter</c>: generated System.Version formatters can introduce a
    /// <c>VersionWriter</c> alias, which a nested type of that name would shadow inside the serializer class.</remarks>
    internal const string WriteOnlyVersionSlot = """
        namespace LuminPack
        {
            public static partial class LuminPackSerializer
            {
                internal static class VersionSlotWriter
                {
                    internal static readonly global::LuminPack.Core.LuminPackVersionSlot Slot = RefuseRead;

                    private static int RefuseRead(uint nameKey, out ulong descriptor)
                    {
                        descriptor = 0;
                        return global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException<int>("The model was generated for writing only.");
                    }
                }
            }
        }
        """;

    private const string VersionCore = "global::LuminPack.Core.";

    /// <summary>Emits the scoped descriptor header and one operation per member.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="withNull">Whether this body owns the null marker.</param>
    /// <returns>The generated write statements.</returns>
    internal static List<string> VersionWriteBody(PayloadRenderModel model, CodeWriter w, bool withNull = true)
    {
        var body = new List<string> { "var value = input;" };
        if (!model.IsStruct && withNull)
        {
            body.Add("if (value is null)");
            body.Add("{");
            body.Add("writer.EnsureAdditionalCapacity(1);");
            body.Add("writer.WriteNullObjectHeader();");
            body.Add("return;");
            body.Add("}");
            body.Add("");
        }
        var schema = model.Version;
        string profile = VersionProfile(model, w);
        string qualifiedSchema = GeneratedHelperNames.Resolve(model.GlobalName, schema.Schema);
        body.Add("writer.WriteVersionRecord<" + profile + ">(" + qualifiedSchema + ".Schema, " +
            qualifiedSchema + ".Descriptors, " + qualifiedSchema + ".Cache);");
        bool[] scoped = model.Members.Select((member, index) => schema.Width(index) == 255 &&
            !member.VersionTextContainer && NeedsVersionWriteScope(member)).ToArray();
        if (schema.Descriptors.Any(word => word >> 56 == 255))
            body.Add("int length;");
        bool emitTextSequence = false;
        bool hasScope = scoped.Any(needsScope => needsScope);
        if (hasScope)
        {
            body.Add("int scope = -1;");
            body.Add("try");
            body.Add("{");
        }
        for (int index = 0; index < model.Members.Length; index++)
        {
            RenderMember member = model.Members[index];
            byte width = schema.Width(index);
            if (width != 255)
            {
                int end = index + 1;
                while (end < model.Members.Length && schema.Width(end) != 255)
                    end++;
                AddVersionFields(model, w, body, index, end);
                index = end - 1;
                continue;
            }
            string field = "value." + member.Name;
            bool tryDenseDictionary = member.VersionDenseDictionary && !scoped[index] && !model.HasCallbacks;
            bool textSequence = member.VersionTextSequence.HasValue && !model.HasCallbacks && model.Mirror == null && model.Bounded == null;
            if (tryDenseDictionary)
            {
                string captured = "versionDictionary" + VersionNumber(index);
                body.Add("var " + captured + " = " + field + ";");
                body.Add("if (!global::LuminPack.Code.LuminPackMarshal.TryWriteVersionDenseRawDictionary(ref writer, " + captured + "))");
                body.Add("{");
                field = captured;
            }
            else if (textSequence)
            {
                emitTextSequence = true;
                string items = "items" + VersionNumber(index);
                string span = member.VersionTextSequence == RenderMemberKind.List
                    ? w.A("LuminPackMarshal") + ".GetListSpan(" + items + ")" : items;
                // A short header window must still reserve the length before invoking the original collection writer.
                string room = "sequenceRoom" + VersionNumber(index);
                body.Add("if (writer.TryGetObjectRecordRoom(" + Utf16RecordProfiles(w, profile) + ", out int " + room + ") && " +
                    field + " is { } " + items + " && " + room + " >= 8 && unchecked((nuint)" + w.A("Unsafe") +
                    ".ByteOffset(ref " + w.A("MemoryMarshal") + ".GetReference(writer.Buffer), ref writer.Cursor)) <= (uint)writer.Buffer.Length)");
                body.Add("{");
                body.Add("WriteTextSequence(ref writer, " + span + ");");
                body.Add("}");
                body.Add("else");
                body.Add("{");
            }
            body.Add("length = writer.ReserveVersionLength();");
            if (scoped[index])
                body.Add("scope = writer.EnterVersionScope();");
            string operation = "Write" + VersionMemberName(member);
            if (member.VersionTextContainer)
            {
                // Only a user codec can register a nested schema while writing these concrete text containers.
                body.Add("if (" + Utf16RecordProfiles(w, profile) + ")");
                body.Add("\t" + operation + "(ref writer, " + field + ");");
                body.Add("else");
                body.Add("\tWriteScopedField" + VersionNumber(index) + "(ref writer, " + field + ");");
            }
            else
                body.Add(operation + "(ref writer, " + field + ");");
            if (scoped[index])
            {
                body.Add("writer.ExitVersionScope(scope);");
                body.Add("scope = -1;");
            }
            body.Add("writer.CompleteVersionLength(length);");
            if (tryDenseDictionary || textSequence)
                body.Add("}");
        }
        if (hasScope)
        {
            body.Add("}");
            body.Add("finally");
            body.Add("{");
            body.Add("if (scope >= 0)");
            body.Add("\twriter.ExitVersionScope(scope);");
            body.Add("}");
        }
        if (withNull)
            ApplyBoundedWrite(model, body);

        body.Add("");
        string writerType = w.A("LuminPackWriter");
        if (emitTextSequence)
            AddVersionTextSequence(w, body, profile);
        bool outlineStrings = OutlineVersionStrings(model);
        if (outlineStrings)
        {
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static void WriteStringField(scoped ref " + writerType + " writer, string? field) => writer.WriteVersionString<" +
                profile + ">(field);");
            body.Add("");
        }
        for (int index = 0; index < model.Members.Length; index++)
        {
            RenderMember member = model.Members[index];
            byte width = schema.Width(index);
            string signature = "static void Write" + VersionMemberName(member) + "(scoped ref " + writerType + " writer, " +
                schema.TempTypes[index] + " field)";
            if (width == 254)
            {
                string write = outlineStrings ? "WriteStringField(ref writer, field);" : "writer.WriteVersionString<" + profile + ">(field);";
                body.Add(signature + " => " + write);
                continue;
            }
            if (width <= 250 && member.IsFixed)
            {
                body.Add(signature + " => writer.Write(in field);");
                continue;
            }
            if (index != 0)
                body.Add("");
            if (member.VersionTextContainer)
            {
                string operation = "Write" + VersionMemberName(member);
                body.Add(w.MethodImpl("NoInlining"));
                body.Add("static void WriteScopedField" + VersionNumber(index) + "(scoped ref " + writerType + " writer, " + schema.TempTypes[index] + " field)");
                body.Add("{");
                body.Add("int scope = writer.EnterVersionScope();");
                body.Add("try");
                body.Add("{");
                body.Add(operation + "(ref writer, field);");
                body.Add("}");
                body.Add("finally");
                body.Add("{");
                body.Add("writer.ExitVersionScope(scope);");
                body.Add("}");
                body.Add("}");
                body.Add("");
            }
            if (width == 255)
                body.Add(w.MethodImpl(member.VersionTextContainer ? "AggressiveInlining" : "NoInlining"));
            body.Add(signature);
            body.Add("{");
            AddMemberWrite(body, model, member, w, "field");
            if (schema.FixedNullable[index])
            {
                body.Add("if (!field.HasValue)");
                body.Add("	writer.PadVersionField(" + VersionNumber(width - 1) + ");");
            }
            body.Add("}");
            body.Add("");
        }
        return body;
    }

    /// <summary>Shares a proven writer window for a run of unframed version fields, keeping the original growing path.</summary>
    /// <param name="model">The versioned payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving operation body.</param>
    /// <param name="first">The first field after the header or a framed field.</param>
    /// <param name="end">The exclusive end before another length prefix.</param>
    private static void AddVersionFields(PayloadRenderModel model, CodeWriter w, List<string> body, int first, int end)
    {
        var schema = model.Version;
        var members = model.Members;
        int textCount = 0;
        int bytes = 0;
        if (model.Net8 && model.Mirror == null && !model.HasCallbacks && end - first > 1)
        {
            for (int index = first; index < end; index++)
            {
                var member = members[index];
                int width = schema.Width(index);
                if (member.Property || member.Volatile || member.ScopeProfile != null ||
                    !(width == 254 && member.Kind == RenderMemberKind.Text ||
                      width <= 250 && (member.IsFixed || schema.FixedNullable[index] && member.NativeNullablePayload != null)))
                {
                    textCount = 0;
                    break;
                }
                if (width == 254)
                    textCount++;
                else
                    bytes += width;
            }
        }
        if (textCount != 0)
        {
            string parameters = "(scoped ref " + w.A("LuminPackWriter") + " writer, " +
                (model.IsStruct ? "scoped in " : "") + model.GlobalName + " value)";
            string fallback = "WriteVersionFields" + VersionNumber(first);
            body.Add("{");
            // Several inlined text codecs can exhaust the JIT budget before the next framed field.
            // Give that field its own budget while keeping the snapshots and the reservation together.
            bool outline = textCount >= 3 && textCount <= VersionWindowInlineLimit && end < members.Length;
            if (outline)
            {
                string name = "WriteFieldRun" + VersionNumber(first);
                body.Add(name + "(ref writer, value);");
                body.Add(w.MethodImpl("NoInlining"));
                body.Add("static void " + name + parameters);
                body.Add("{");
            }
            AddVersionWindow(model, w, body, first, end, bytes, textCount);
            body.Add("else");
            body.Add("\t" + fallback + "(ref writer, value);");
            if (outline)
                body.Add("}");
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static void " + fallback + parameters);
            body.Add("{");
        }

        // A short window or a different codec must publish fields and run any user code in the original order.
        for (int index = first; index < end;)
        {
            int next = index + 1;
            if (schema.Width(index) <= 250 && members[index].IsFixed)
            {
                int reservation = schema.Width(index);
                while (next < end && schema.Width(next) <= 250 && members[next].IsFixed)
                    reservation += schema.Width(next++);
                body.Add("writer.EnsureAdditionalCapacity(" + VersionNumber(reservation) + ");");
            }
            for (; index < next; index++)
                body.Add("Write" + VersionMemberName(members[index]) + "(ref writer, value." + members[index].Name + ");");
        }
        if (textCount != 0)
        {
            body.Add("}");
            body.Add("}");
        }
    }

    /// <summary>Writes a framed text sequence after proving room for its length and count.</summary>
    /// <param name="w">The writer that resolves runtime aliases.</param>
    /// <param name="body">The generated versioned write body.</param>
    /// <param name="profile">The selected built-in UTF-16 length profile.</param>
    private static void AddVersionTextSequence(CodeWriter w, List<string> body, string profile)
    {
        body.Add(w.MethodImpl("AggressiveInlining"));
        body.Add("static void WriteTextSequence(scoped ref " + w.A("LuminPackWriter") + " state, scoped global::System.ReadOnlySpan<string?> slots)");
        body.Add("{");
        body.Add("int position = state.Position;");
        body.Add("state.Advance(4);");
        body.Add("state.Write(slots.Length);");
        body.Add("state.WriteStrings<" + profile + ">(slots);");
        body.Add("state.CheckBuffer();");
        body.Add("state.CompleteVersionLength(position);");
        body.Add("}");
        body.Add("");
    }

    /// <summary>Builds the exact-owner short record with the original definition as its fallback.</summary>
    /// <param name="model">A direct tracked record with scalar or UTF-16 fields.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="fallback">The complete existing definition writer.</param>
    /// <returns>The short writer and its fallback call.</returns>
    private static List<string> TrackedVersionWriteBody(PayloadRenderModel model, CodeWriter w, string fallback)
    {
        var body = new List<string> { "var value = input;" };
        int texts = model.Members.Count(m => m.Kind == RenderMemberKind.Text);
        int bytes = model.Members.Where(m => m.IsFixed).Sum(m => m.Size);
        AddVersionWindow(model, w, body, 0, model.Members.Length, bytes, texts,
            GeneratedHelperNames.Resolve(model.GlobalName, model.Version.Schema));
        body.Add("else");
        body.Add("\t" + fallback + "(ref writer, input, reference);");
        return body;
    }

    /// <summary>Captures the text snapshots, proves the complete run and emits its reserved stores.</summary>
    /// <param name="model">The versioned payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving operation body.</param>
    /// <param name="first">The first field of the eligible run.</param>
    /// <param name="end">The exclusive end of the run.</param>
    /// <param name="bytes">The sum of the fixed descriptor widths.</param>
    /// <param name="textCount">The number of string fields in the run.</param>
    /// <param name="trackedSchema">The generated descriptor owner for a complete tracked definition, or null for a field run.</param>
    private static void AddVersionWindow(PayloadRenderModel model, CodeWriter w, List<string> body, int first, int end, int bytes, int textCount,
        string trackedSchema = null)
    {
        var schema = model.Version;
        var members = model.Members;
        string profile = VersionProfile(model, w);
        string writer = w.A("LuminPackWriter");
        bool shareText = textCount > VersionWindowInlineLimit;
        if (shareText)
        {
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static ref byte WriteText(scoped ref " + writer + " state, ref byte destination, string? text) => " +
                "ref state.WriteReservedRecordString<" + profile + ">(ref destination, text);");
        }

        var widths = new List<string> { VersionNumber(bytes + sizeof(int) * textCount) + "L" };
        var guards = new List<string> { Utf16RecordProfiles(w, profile) };
        for (int index = first; index < end; index++)
        {
            // Native stores must match the descriptor on the consuming target.
            if (schema.FixedNullable[index] || members[index].Raw)
            {
                string type = schema.FixedNullable[index] ? members[index].NativeNullablePayload : members[index].Scalar;
                int width = schema.Width(index) - (schema.FixedNullable[index] ? 1 : 0);
                guards.Add(w.A("Unsafe") + ".SizeOf<" + type + ">() == " + VersionNumber(width));
            }
            if (schema.Width(index) != 254)
                continue;
            string capture = "text" + VersionNumber(index);
            body.Add("string? " + capture + " = value." + members[index].Name + ";");
            widths.Add("(" + capture + " is null ? 0L : 2L * " + capture + ".Length)");
        }
        string guard = string.Join(" && ", guards.Distinct(StringComparer.Ordinal));
        string widthExpression = string.Join(" + ", widths);
        if (trackedSchema == null)
            body.Add("if (writer.TryGetObjectRecordRoom(" + guard + ", out int room) && room >= " + widthExpression + ")");
        else
            body.Add("if (" + guard + " && writer.TryWriteTrackedUtf16Version(" + VersionNumber(members.Length) +
                ", (uint)reference, " + trackedSchema + ".Schema, " + trackedSchema + ".Cache, " + widthExpression + "))");
        body.Add("{");
        body.Add("ref byte cursor = ref writer.Cursor;");
        if (trackedSchema != null && textCount == 0)
            WriteFixedPrefix(members, end - 1, w, body, "value", "cursor", null);
        else
        {
            for (int index = first; index < end; index++)
            {
                var member = members[index];
                if (schema.Width(index) == 254)
                    body.Add("cursor = ref " + (shareText ? "WriteText(ref writer, " : "writer.WriteReservedRecordString<" + profile + ">(") +
                        "ref cursor, text" + VersionNumber(index) + ");");
                else if (schema.FixedNullable[index])
                {
                    string type = member.NativeNullablePayload;
                    string capture = "optional" + VersionNumber(index);
                    body.Add("var " + capture + " = value." + member.Name + ";");
                    body.Add("cursor = ref " + writer + ".WriteReservedNullable<" + type + ">(ref cursor, " + capture + ");");
                    body.Add("if (!" + capture + ".HasValue)");
                    body.Add("\tcursor = ref " + writer + ".WriteReserved<" + type + ">(ref cursor, default(" + type + "));");
                }
                else
                    body.Add("cursor = ref " + writer + ".WriteReserved<" + member.Scalar + ">(ref cursor, value." + member.Name + ");");
            }
        }
        body.Add("writer.Cursor = ref cursor;");
        body.Add("}");
    }

    /// <summary>Identifies field operations whose body might register a versioned schema.</summary>
    /// <param name="member">The field operation selected by the renderer.</param>
    /// <returns>Whether the length prefix must also cover a writer registry scope.</returns>
    private static bool NeedsVersionWriteScope(RenderMember member)
    {
        if (member.Property && !member.Mirrored)
            return true;
        // A custom string profile or a forwarded formatter can call another serializer through the same writer.
        if (member.Dictionary != null)
            return member.Dictionary.KeyText || member.Dictionary.ValueText;
        if (member.IsFixed || member.OriginalSpanReservation || member.ReservableSpan && member.ScopeProfile == null)
            return false;
        if (member.Kind is RenderMemberKind.Array or RenderMemberKind.List && member.Nested == null)
            return !CheckedRawElement(member.Scalar) && member.Scalar != "global::System.DateTime";
        return true;
    }

    private const int VersionStringOutlineThreshold = 5;
    // A proven window expands just the reserved codec, without the growth paths of individual version fields.
    private const int VersionWindowInlineLimit = 8;

    /// <summary>Keeps repeated string codec expansion inside one closed method for larger records.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <returns>Whether at least five members use unframed string records.</returns>
    private static bool OutlineVersionStrings(PayloadRenderModel model) =>
        model.Version.Descriptors.Count(word => word >> 56 == 254) >= VersionStringOutlineThreshold;

    /// <summary>Selects the inline hint for a small fixed version-tolerant record.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <returns>Whether to request root inlining.</returns>
    internal static bool VersionWriteInline(PayloadRenderModel model) =>
        model.Members.Length <= 4 && model.Version.Descriptors.All(word => word >> 56 <= 250);

    /// <summary>Stages versioned members before applying constructor, pooling or reuse semantics.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="withNull">Whether this body accepts the null marker.</param>
    /// <param name="pair">The known exact alternate family of an ordinary receiver.</param>
    /// <param name="exact">Whether a validated header has already selected this payload.</param>
    /// <returns>The generated read statements.</returns>
    internal static List<string> VersionReadBody(PayloadRenderModel model, CodeWriter w, bool withNull = true,
        GeneratedVersionPairs.Family pair = null, bool exact = false)
    {
        var members = model.Members;
        var schema = model.Version;
        string profile = VersionProfile(model, w);
        string qualifiedSchema = GeneratedHelperNames.Resolve(model.GlobalName, schema.Schema);
        string fieldsType = qualifiedSchema + ".Fields";
        var temps = Enumerable.Range(0, members.Length).Select(index => "fields.F" + VersionNumber(index)).ToArray();
        var body = new List<string>();
        if (!exact)
        {
            body.Add("var record = reader.ReadVersionRecord<" + profile + ">(" + qualifiedSchema + ".Schema, " +
                qualifiedSchema + ".Descriptors, " + qualifiedSchema + (pair == null ? ".Cache);" : ".Compatible.Cache);"));
            body.Add("if (record.IsNull)");
            body.Add("{");
            if (withNull)
            {
                body.Add("value = default;");
                body.Add("return;");
            }
            else
                body.Add(w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"A tracked record body cannot be null.\");");
            body.Add("}");
            body.Add("");
        }
        bool reusePrefix = !exact && pair == null && AppendVersionReuse(model, w, body, profile);
        bool prepareReceiver = withNull && !model.IsStruct && model.ConstructorArguments == null && model.Rent == null &&
            Array.Exists(model.ReadBefore, IsInstanceCallback);
        if (prepareReceiver)
        {
            // The new receiver stays unpublished while the versioned reader stages the member values.
            body.Add(model.GlobalName + "? freshReceiver = null;");
            body.Add("if (value is null)");
            body.Add("{");
            body.Add("freshReceiver = " + model.ReferenceConstruction + ";");
            AppendInstanceCallbacks(body, model.ReadBefore, "freshReceiver");
            body.Add("}");
        }
        body.Add(fieldsType + " fields = default;");
        if (members.Any(member => !member.IsFixed))
        {
            string seedOwner = model.IsStruct ? "value" : "value!";
            if (!model.IsStruct)
            {
                body.Add("if (value is not null)");
                body.Add("{");
            }
            if (members.Any(member => !member.IsFixed && member.Mirrored))
                body.Add("ref var seed = ref LuminPackMarshal.As<" + model.GlobalName + ", " + model.Mirror + ">(ref " + seedOwner + ");");
            for (int index = 0; index < members.Length; index++)
                if (!members[index].IsFixed)
                    body.Add(temps[index] + " = " + (members[index].Mirrored ? "seed" : seedOwner) + "." + members[index].Name + ";");
            if (!model.IsStruct)
                body.Add("}");
        }

        if (!exact)
        {
            body.Add("if (record.Map is { } map)");
            if (pair != null)
            {
                body.Add("{");
                AppendAlternateVersionRead(model, w, pair, body);
                body.Add("ReadMapped(ref reader, ref fields, map, legacy: false);");
                body.Add("}");
            }
            else
                body.Add("	ReadMapped(ref reader, ref fields, map, legacy: false);");
            body.Add("else if (record.IsLegacy)");
            body.Add("	ReadMapped(ref reader, ref fields, reader.ReadLegacyVersionRecord<" + profile + ">(" +
                qualifiedSchema + ".Legacy.Fields), legacy: true);");
        }
        if (members.Length != 0)
        {
            if (!exact)
            {
                body.Add("else");
                body.Add("{");
            }
            for (int index = 0; index < members.Length; index++)
            {
                int next = AppendFixedVersionRun(model, w, body, fieldsType, index);
                if (next > index)
                    index = next - 1;
                else if (schema.Width(index) == 255)
                    body.Add("ReadFramed(ref reader, ref fields, " + VersionNumber(index) + ");");
                else
                    body.Add("Read" + VersionMemberName(members[index]) + "(ref reader, ref fields" +
                        (schema.FixedNullable[index] ? ", legacy: false);" : ");"));
            }
            if (!exact)
                body.Add("}");
        }
        body.Add("");
        AddVersionPublication(model, body, temps, registered: !withNull, prepareReceiver);
        if (!exact)
            AppendMappedRead(model, w, body, fieldsType, profile, temps);
        else if (schema.Descriptors.Any(word => word >> 56 == 255))
            AppendVersionReadSlots(model, w, body, fieldsType, framed: true);
        if (members.Length != 0)
            body.Add("");
        bool outlineStrings = OutlineVersionStrings(model);
        if (outlineStrings)
        {
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static void ReadStringField<TStringProfile>(scoped ref " + w.A("LuminPackReader") +
                " reader, scoped ref string? field) where TStringProfile : struct, " + w.A("ILuminPackOptions") +
                " => reader.Read<TStringProfile>(ref field);");
            body.Add("");
        }
        for (int index = 0; index < members.Length; index++)
            AppendVersionFieldRead(model, w, body, fieldsType, index, temps[index], outlineStrings);
        if (reusePrefix)
            body.Add("}");
        return body;
    }

    /// <summary>Checks whether a plain field can use its scalar codec at the descriptor width.</summary>
    /// <param name="model">The receiving version contract.</param>
    /// <param name="index">The field's position in the descriptor table.</param>
    /// <returns>Whether a checked scalar load supplies the complete field.</returns>
    private static bool IsVersionScalar(PayloadRenderModel model, int index) =>
        model.Members[index] is { IsFixed: true, Raw: false, Volatile: false, Property: false, Mirrored: false,
            IsBoolean: false, ScopeProfile: null, Size: > 0 } member &&
        model.Version.Width(index) == member.Size && !model.Version.FixedNullable[index];

    /// <summary>Finds a positional run whose descriptor widths match the scalar storage reads.</summary>
    /// <param name="model">The receiving version contract.</param>
    /// <param name="first">The first candidate field.</param>
    /// <param name="width">The total byte width of the scanned scalars.</param>
    /// <returns>The first unconsumed index, or the original index for a short run.</returns>
    private static int VersionScalarRun(PayloadRenderModel model, int first, out int width)
    {
        width = 0;
        int end = first;
        while (end < model.Members.Length && IsVersionScalar(model, end))
            width += model.Members[end++].Size;
        // Shorter runs do not amortize the non-throwing probe and the checked advance.
        return end - first >= 3 ? end : first;
    }

    /// <summary>Stages each scalar from a complete, previously checked input range.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The generated read statements.</param>
    /// <param name="members">The ordered version fields.</param>
    /// <param name="first">The first field in the range.</param>
    /// <param name="end">The exclusive upper field index.</param>
    /// <param name="target">The staging field prefix or local declaration prefix.</param>
    private static void AppendVersionScalarLoads(CodeWriter w, List<string> body, RenderMember[] members, int first, int end,
        string target)
    {
        int offset = 0;
        for (int i = first; i < end; i++)
        {
            string source = offset == 0 ? "start" : w.A("Unsafe") + ".Add(ref start, " + VersionNumber(offset) + ")";
            body.Add(target + VersionNumber(i) + " = " + w.A("LuminPackReader") + ".Read<" + members[i].Scalar + ">(ref " + source + ");");
            offset += members[i].Size;
        }
    }

    /// <summary>Stages a checked scalar prefix and its remaining scalar or string fields before publication.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The generated read statements.</param>
    /// <param name="members">The ordered fields.</param>
    /// <param name="profile">The built-in string codec.</param>
    /// <param name="count">The number of scalar fields covered by the checked prefix.</param>
    private static void AppendStagedVersionFields(CodeWriter w, List<string> body, RenderMember[] members, string profile, int count)
    {
        // Built-in reads cannot replace the input. Keep the checked prefix live and stage every value
        // before the first receiver store, including when the input and destination overlap.
        for (int i = count; i < members.Length; i++)
        {
            if (members[i].IsFixed)
                body.Add("var staged" + VersionNumber(i) + " = reader.Read<" + members[i].Scalar + ">();");
            else
                body.Add("string? staged" + VersionNumber(i) + " = reader.Read<" + profile + ">(receiver." + members[i].Name + ");");
        }
        AppendVersionScalarLoads(w, body, members, 0, count, "var staged");
        for (int i = 0; i < members.Length; i++)
        {
            string slot = "receiver." + members[i].Name;
            string staged = "staged" + VersionNumber(i);
            string assignment = slot + " = " + staged + "!;";
            body.Add(members[i].IsFixed ? assignment : "if (!global::System.Object.ReferenceEquals(" + slot + ", " + staged + ")) " + assignment);
        }
    }

    /// <summary>Checks the fields that can be consumed without nested scopes or observable user code.</summary>
    /// <param name="model">The receiving record.</param>
    /// <returns>Whether the isolated state reader can try the short positional form.</returns>
    private static bool CanReadTrackedVersion(PayloadRenderModel model) =>
        model.Version?.TrackedWindow == true && HasDirectVersionFields(model);

    /// <summary>Checks that every field has the same direct representation as its descriptor.</summary>
    /// <param name="model">The tracked version contract.</param>
    /// <returns>Whether the record can use an exact, active schema.</returns>
    private static bool HasDirectVersionFields(PayloadRenderModel model)
    {
        if (model.Recursive || model.Rejection != null ||
            model.Limits?.Explicit == true || model.Redirect != null || !CircleBinaryEmitter.PlainReceiver(model) ||
            model.Members.Length is 0 or > VersionWindowInlineLimit || OutlineVersionStrings(model))
            return false;
        for (int i = 0; i < model.Members.Length; ++i)
            if (model.Members[i].Kind == RenderMemberKind.Text ? model.Version.Width(i) != 254 : !IsVersionScalar(model, i))
                return false;
        return true;
    }

    /// <summary>Uses an exact active registration to read a short definition with an isolated cursor.</summary>
    /// <param name="model">The eligible tracked class.</param>
    /// <param name="w">The source writer.</param>
    /// <returns>The checked read, with the caller retaining the complete fallback on a miss.</returns>
    private static List<string> TrackedVersionWindow(PayloadRenderModel model, CodeWriter w)
    {
        string schema = GeneratedHelperNames.Resolve(model.GlobalName, model.Version.Schema);
        int count = 0, width = 0;
        while (count < model.Members.Length && model.Members[count].IsFixed)
            width += model.Members[count++].Size;

        // No nested record can register a schema on this path. Keep the cursor local until every field succeeds.
        var body = new List<string>
        {
            "if (!" + Utf16RecordProfiles(w, Profile) + ") return false;",
            "var reader = state;"
        };
        if (!model.FreshResult)
            body.Add("if (value is not { } receiver) return false;");
        body.Add("if (!reader.TryReadTrackedVersion(" + schema + ".Cache, " + VersionNumber(width) + ", out uint number)) return false;");
        body.Add("var references = state.Options!;");
        if (model.FreshResult)
        {
            body.Add("var receiver = value;");
            body.Add("if (receiver is null || !references.ClaimReference(number, receiver))");
            body.Add("{");
            CircleBinaryEmitter.AddNewInstance(body, model, "receiver");
            body.Add("references.AddObjectReference(number, receiver);");
            body.Add("}");
        }
        else
            body.Add("if (!references.ClaimReference(number, receiver)) return false;");
        if (count != 0)
            body.Add("ref byte start = ref " + w.A("Unsafe") + ".Subtract(ref reader.Cursor, " + VersionNumber(width) + ");");
        AppendStagedVersionFields(w, body, model.Members, Profile, count);
        if (model.FreshResult)
            body.Add("if (!global::System.Object.ReferenceEquals(value, receiver)) value = receiver;");
        body.Add("state.Cursor = ref reader.Cursor;");
        body.Add("return true;");
        return body;
    }

    /// <summary>Reuses a plain receiver without passing its staged scalar values through the mapped reader.</summary>
    /// <param name="model">The receiving class.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The generated read statements after the validated version header.</param>
    /// <param name="profile">The selected record profile.</param>
    /// <returns>Whether the remaining body is enclosed in a separate fallback method.</returns>
    private static bool AppendVersionReuse(PayloadRenderModel model, CodeWriter w, List<string> body, string profile)
    {
        if (!model.Net8 || model.IsStruct || model.HasCallbacks || model.Rent != null || model.ConstructorArguments != null ||
            model.Mirror != null || model.Bounded != null || model.Limits?.Explicit == true || model.Redirect != null ||
            model.TypeParameters.Length != 0 || OutlineVersionStrings(model))
            return false;

        var members = model.Members;
        int count = VersionScalarRun(model, 0, out int width);
        // A tracked definition already has a registered receiver. Small records can stage individual
        // fields in locals even when text interrupts the scalar prefix. Keep the usual budget for wider readers.
        bool shortRecord = model.TrackReferences && members.Length is > 0 and <= VersionWindowInlineLimit;
        if (count == 0 && !shortRecord)
            return false;
        for (int i = count; i < members.Length; i++)
        {
            if (shortRecord && IsVersionScalar(model, i))
                continue;
            if (members[i] is not { Kind: RenderMemberKind.Text, Property: false, Volatile: false, Mirrored: false,
                ScopeProfile: null } || model.Version.Width(i) != 254)
                return false;
        }

        body.Add("if (record.Map is null && !record.IsLegacy && value is { } receiver && " + Utf16RecordProfiles(w, profile) + ")");
        body.Add("{");
        if (count != 0)
        {
            body.Add("ref byte start = ref reader.PeekInput(" + VersionNumber(width) + ", out bool available);");
            body.Add("if (available)");
            body.Add("{");
            body.Add("reader.Advance(" + VersionNumber(width) + ");");
        }
        AppendStagedVersionFields(w, body, members, profile, count);
        body.Add("return;");
        if (count != 0)
            body.Add("}");
        body.Add("}");
        body.Add("ReadOther(ref reader, ref value, record);");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void ReadOther(scoped ref " + w.A("LuminPackReader") + " reader, scoped ref " +
            model.GlobalName + "? value, " + VersionCore + "LuminPackVersionRecord record)");
        body.Add("{");
        return true;
    }

    /// <summary>Reads a complete run of known-width staged scalar fields in the positional schema.</summary>
    /// <param name="model">The receiving payload and its descriptors.</param>
    /// <param name="w">The writer that resolves runtime aliases.</param>
    /// <param name="body">The positional read statements.</param>
    /// <param name="fieldsType">The type that stages values until every member has succeeded.</param>
    /// <param name="first">The first candidate scalar.</param>
    /// <returns>The first untouched member, or the original index when there is no eligible run.</returns>
    private static int AppendFixedVersionRun(PayloadRenderModel model, CodeWriter w, List<string> body, string fieldsType, int first)
    {
        if (!model.Net8 || model.Bounded != null || model.Limits?.Explicit == true || model.Redirect != null)
            return first;
        var members = model.Members;
        int end = VersionScalarRun(model, first, out int width);
        if (end == first)
            return first;
        string reader = w.A("LuminPackReader");
        // Preserve the individual failure position and exception when a complete run is unavailable.
        string fallback = "ReadTruncatedFields" + VersionNumber(first);
        body.Add("{");
        body.Add("ref byte start = ref reader.PeekInput(" + VersionNumber(width) + ", out bool complete);");
        body.Add("if (complete)");
        body.Add("{");
        body.Add("reader.Advance(" + VersionNumber(width) + ");");
        AppendVersionScalarLoads(w, body, members, first, end, "fields.F");
        body.Add("}");
        body.Add("else");
        body.Add("\t" + fallback + "(ref reader, ref fields);");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void " + fallback + "(scoped ref " + reader + " reader, scoped ref " + fieldsType + " fields)");
        body.Add("{");
        for (int i = first; i < end; i++)
            body.Add("Read" + VersionMemberName(members[i]) + "(ref reader, ref fields);");
        body.Add("}");
        body.Add("}");
        return end;
    }

    /// <summary>Emits the common mapped loop for descriptor and legacy records.</summary>
    /// <param name="model">The reading payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving root statements.</param>
    /// <param name="fieldsType">The fully qualified staged state type.</param>
    /// <param name="profile">The record's compiled profile.</param>
    /// <param name="temps">The staged member expressions.</param>
    private static void AppendMappedRead(PayloadRenderModel model, CodeWriter w, List<string> body, string fieldsType,
        string profile, string[] temps)
    {
        var schema = model.Version;
        string stringLimit = model.Limits?.String is int limit && limit != int.MaxValue ? ", " + VersionNumber(limit) : string.Empty;
        body.Add("");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void ReadMapped(scoped ref " + w.A("LuminPackReader") + " reader, scoped ref " + fieldsType +
            " fields, " + VersionCore + "LuminPackDescriptorMap map, bool legacy)");
        body.Add("{");
        body.Add("if (legacy)");
        body.Add("\tReadLegacyFields(ref reader, ref fields, map);");
        body.Add("else");
        body.Add("{");
        body.Add("for (int index = 0; index < map.Count; index++)");
        body.Add("{");
        body.Add("int slot = map.GetSlot(index);");
        bool framed = schema.Descriptors.Any(word => word >> 56 == 255);
        // A mapped slot has already matched the complete descriptor, including its width. Only unknown
        // fields need the sender's width table. Keep the legacy path separately scoped for every field.
        body.Add("switch (slot)");
        body.Add("{");
        for (int index = 0; index < model.Members.Length; index++)
        {
            if (schema.Width(index) != 255)
                body.Add("case " + VersionNumber(index) + ": Read" + VersionMemberName(model.Members[index]) +
                    "(ref reader, ref fields" + (schema.FixedNullable[index] ? ", legacy: false); break;" : "); break;"));
        }
        if (framed)
        {
            for (int index = 0; index < model.Members.Length; index++)
                if (schema.Width(index) == 255)
                    body.Add("case " + VersionNumber(index) + ":");
            body.Add("\tReadFramed(ref reader, ref fields, slot);");
            body.Add("\tbreak;");
        }
        body.Add("default: reader.SkipVersionField<" + profile + ">(map.GetWidth(index)" + stringLimit + "); break;");
        body.Add("}");
        body.Add("}");
        body.Add("}");
        for (int index = 0; index < model.Members.Length; index++)
        {
            if (model.Members[index].IsFixed)
                continue;
            body.Add("if (!map.IsPresent(" + VersionNumber(index) + "))");
            body.Add("	" + temps[index] + " = default!;");
        }
        body.Add("}");
        string signature = "(scoped ref " + w.A("LuminPackReader") + " reader, scoped ref " + fieldsType + " fields";
        body.Add("");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void ReadLegacyFields" + signature + ", " + VersionCore + "LuminPackDescriptorMap map)");
        body.Add("{");
        body.Add("for (int index = 0; index < map.Count; index++)");
        body.Add("{");
        body.Add("int slot = map.GetSlot(index), length = map.GetLegacyLength(index);");
        body.Add("if (slot < 0)");
        body.Add("\treader.Advance(length);");
        body.Add("else");
        body.Add("\tReadScopedSlot(ref reader, ref fields, slot, reader.EnterLegacyVersionField(length), legacy: true);");
        body.Add("}");
        body.Add("}");
        AppendVersionReadSlots(model, w, body, fieldsType, framed);
    }

    /// <summary>Emits the checked field dispatcher for scoped reads.</summary>
    /// <param name="model">The receiving root.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The root's generated body.</param>
    /// <param name="fieldsType">The typed receiving field state.</param>
    /// <param name="framed">Whether the root has a framed field.</param>
    private static void AppendVersionReadSlots(PayloadRenderModel model, CodeWriter w, List<string> body, string fieldsType, bool framed)
    {
        var schema = model.Version;
        string signature = "(scoped ref " + w.A("LuminPackReader") + " reader, scoped ref " + fieldsType + " fields";
        if (framed)
        {
            body.Add("");
            body.Add("static void ReadFramed" + signature + ", int slot) =>");
            body.Add("\tReadScopedSlot(ref reader, ref fields, slot, reader.EnterVersionField(), legacy: false);");
        }
        body.Add("");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void ReadScopedSlot" + signature + ", int slot, " + VersionCore + "LuminPackVersionFieldScope scope, bool legacy)");
        body.Add("{");
        body.Add("try");
        body.Add("{");
        body.Add("ReadSlot(ref reader, ref fields, slot, legacy);");
        body.Add("reader.ValidateVersionFieldEnd(scope);");
        body.Add("}");
        body.Add("finally");
        body.Add("{");
        body.Add("reader.ExitVersionField(scope);");
        body.Add("}");
        body.Add("}");
        body.Add("");
        body.Add("static void ReadSlot" + signature + ", int slot, bool legacy)");
        body.Add("{");
        if (model.Members.Length != 0)
        {
            body.Add("switch (slot)");
            body.Add("{");
            for (int index = 0; index < model.Members.Length; index++)
            {
                body.Add("case " + VersionNumber(index) + ": Read" + VersionMemberName(model.Members[index]) +
                    "(ref reader, ref fields" + (schema.FixedNullable[index] ? ", legacy); return;" : "); return;"));
            }
            body.Add("}");
        }
        body.Add("}");
    }

    /// <summary>Emits the staged member operation shared by positional and mapped reads.</summary>
    /// <param name="model">The reading payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving root statements.</param>
    /// <param name="fieldsType">The fully qualified staged state type.</param>
    /// <param name="index">The member's slot.</param>
    /// <param name="target">The staged field expression.</param>
    /// <param name="outlineStrings">Whether direct string reads share an outlined codec call.</param>
    private static void AppendVersionFieldRead(PayloadRenderModel model, CodeWriter w, List<string> body, string fieldsType,
        int index, string target, bool outlineStrings)
    {
        var member = model.Members[index];
        var schema = model.Version;
        byte width = schema.Width(index);
        bool padded = schema.FixedNullable[index];
        string signature = "static void Read" + VersionMemberName(member) + "(scoped ref " + w.A("LuminPackReader") +
            " reader, scoped ref " + fieldsType + " fields" + (padded ? ", bool legacy" : "") + ")";
        if (outlineStrings && width == 254)
        {
            body.Add(signature + " => ReadStringField<" + ReadProfile(model, w, member) + ">(ref reader, ref " + target + ");");
            return;
        }
        var read = new List<string>();
        AddMemberRead(read, model, member, w, "reader", target);
        // The input-limit projection can insert a preflight statement before a compressed read.
        if (!padded && read.Count == 1 && read[0].IndexOf(RenderMember.CompressedOwner) < 0)
        {
            body.Add(signature + " => " + read[0]);
            return;
        }
        body.Add("");
        body.Add(signature);
        body.Add("{");
        body.AddRange(read);
        if (padded)
        {
            body.Add("if (!legacy && !" + target + ".HasValue)");
            body.Add("	reader.Advance(" + VersionNumber(width - 1) + ");");
        }
        body.Add("}");
    }

    /// <summary>Publishes the staged fields into the selected constructor, rented instance or reused instance.</summary>
    /// <param name="model">The reading payload.</param>
    /// <param name="body">The receiving statements.</param>
    /// <param name="temps">The staged member expressions.</param>
    /// <param name="registered">Whether the instance was already registered for reference tracking.</param>
    /// <param name="prepareReceiver">Whether the new receiver may already hold the before-read callbacks' state.</param>
    private static void AddVersionPublication(PayloadRenderModel model, List<string> body, string[] temps, bool registered,
        bool prepareReceiver)
    {
        var members = model.Members;
        bool mirroredMembers = model.Members.Any(member => member.Mirrored);
        if (model.IsStruct)
        {
            if (model.Rent != null)
            {
                body.Add("value = " + (model.RentByRef ? "ref " : string.Empty) + model.Rent + ";");
                for (int index = 0; index < members.Length; index++)
                    if (!members[index].Mirrored)
                        body.Add("value." + members[index].Name + " = " + temps[index] + "!;");
            }
            else
                AddVersionConstruction(model, body, temps);
            if (mirroredMembers)
            {
                body.Add("ref var local = ref LuminPackMarshal.As<" + model.GlobalName + ", " + model.Mirror + ">(ref value);");
                for (int index = 0; index < members.Length; index++)
                    if (members[index].Mirrored && (model.Rent != null || model.ConstructorMembers == null || !model.ConstructorMembers.Contains(members[index].Name)))
                        body.Add("local." + members[index].Name + " = " + temps[index] + "!;");
            }
            return;
        }
        body.Add(prepareReceiver ? "var completedInstance = freshReceiver ?? value;" : "var completedInstance = value;");
        if (registered)
        {
            PublishExisting();
            return;
        }
        body.Add(prepareReceiver ? "if (completedInstance is null)" : "if (value is null)");
        body.Add("{");
        if (model.Rent != null)
        {
            // A rented instance is populated field by field, mirrored members through the layout mirror.
            body.Add("value = " + model.Rent + ";");
            body.Add("// Populate every field on the pooled instance.");
            if (mirroredMembers)
                body.Add("ref var local = ref " + "LuminPackMarshal" + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
            for (int index = 0; index < members.Length; index++)
                body.Add((members[index].Mirrored ? "local." : "value!.") + members[index].Name + " = " + temps[index] + "!;");
        }
        else
        {
            AddVersionConstruction(model, body, temps);
            if (mirroredMembers)
            {
                body.Add("// Assign private fields.");
                body.Add("ref var local = ref " + "LuminPackMarshal" + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
                for (int index = 0; index < members.Length; index++)
                    if (members[index].Mirrored && (model.ConstructorMembers == null || !model.ConstructorMembers.Contains(members[index].Name)))
                        body.Add("local." + members[index].Name + " = " + temps[index] + "!;");
            }
        }
        body.Add("completedInstance = value;");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        PublishExisting();
        if (prepareReceiver)
            body.Add("if (freshReceiver is not null) value = completedInstance;");
        body.Add("}");

        void PublishExisting()
        {
            if (mirroredMembers)
                body.Add("ref var reuseLocal = ref LuminPackMarshal.As<" + model.GlobalName + ", " + model.Mirror + ">(ref completedInstance!);");
            for (int index = 0; index < members.Length; index++)
                body.Add((members[index].Mirrored ? "reuseLocal." : "completedInstance!.") + members[index].Name + " = " + temps[index] + "!;");
        }
    }


    /// <summary>Spells the fresh construction of a version-tolerant value from its staged fields.</summary>
    /// <param name="model">The render model.</param>
    /// <param name="body">The receiving statements.</param>
    /// <param name="temps">The temporary local of each member.</param>
    private static void AddVersionConstruction(PayloadRenderModel model, List<string> body, string[] temps)
    {
        PayloadEmitter.AddStagedConstruction(body, model, member => temps[Array.IndexOf(model.Members, member)] + "!");
    }

    /// <summary>Emits version-tolerant value roots through their non-nullable state and schema contracts.</summary>
    /// <param name="model">The render model.</param>
    /// <param name="w">The writer.</param>
    /// <param name="operations">The operations the project calls.</param>
    internal static void EmitVersionStruct(PayloadRenderModel model, CodeWriter w, GeneratedOperations operations)
        => EmitStruct(model, w, operations);


    /// <summary>The maximum header length used by a measured versioned record.</summary>
    /// <param name="model">The measured version-tolerant model.</param>
    /// <returns>The complete descriptor header length.</returns>
    private static string VersionHeaderLength(PayloadRenderModel model) => VersionNumber(11 + 8 * model.Members.Length);

    /// <summary>Emits the descriptor table, slot lookup, staged read state and cold revision-1 schema.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="writes">Whether the owner retains binary writing.</param>
    /// <param name="reads">Whether compatibility and staging are required.</param>
    private static void VersionSchemaClass(PayloadRenderModel model, CodeWriter w, bool writes, bool reads)
    {
        var schema = model.Version;
        var pair = reads ? GeneratedVersionPairs.For(model.GlobalName) : null;
        string sharedLegacy = pair?.SharedLegacyName();
        bool mixedContracts = schema.Dynamic && Array.IndexOf(schema.RuntimeContracts, false) >= 0;
        static string RuntimeField(int index) => "RuntimeField" + VersionNumber(index);
        string qualifiedSchema = GeneratedHelperNames.Resolve(model.GlobalName, schema.Schema);
        w.Line("internal static class " + VersionSchemaModel.UnqualifiedName(qualifiedSchema));
        if (model.TypeConstraintText.Length != 0)
            w.Indented(() => w.Line(model.TypeConstraintText));
        w.Open();
        if (schema.Dynamic)
        {
            // Construct only the metadata needed for closed generic descriptors before initializing their bytes.
            if (mixedContracts)
                for (int index = 0; index < schema.RuntimeContracts.Length; index++)
                    if (schema.RuntimeContracts[index])
                        w.Line("private static readonly " + VersionCore + "LuminPackVersionField " + RuntimeField(index) +
                            " = " + schema.FieldEntries[index] + ";");
            w.Line("private static readonly byte[] DescriptorBytes = CreateDescriptors();");
            w.Line("internal static global::System.ReadOnlySpan<byte> Descriptors => DescriptorBytes;");
            w.Line("internal static readonly ulong Schema = " + VersionCore + "LuminPackVersionRecord.ComputeSchema(Descriptors);");
            w.Blank();
            w.Line("private static byte[] CreateDescriptors()");
            w.Open();
            w.Line("byte[] bytes = new byte[" + VersionNumber(schema.Descriptors.Length * 8) + "];");
            for (int index = 0; index < schema.Descriptors.Length; index++)
            {
                string descriptor = VersionDescriptor(schema.Descriptors[index]);
                if (schema.RuntimeContracts[index])
                {
                    string field = mixedContracts ? RuntimeField(index) : "Legacy.Fields[" + VersionNumber(index) + "]";
                    descriptor = field + ".Describe(" + VersionKey(schema.NameKeys[index][0]) + ", " + VersionNumber(schema.Width(index)) + ")";
                }
                w.Line(VersionCore + "LuminPackWriter.Write(ref bytes[" + VersionNumber(index * 8) +
                    "], NormalizeDescriptorStorage(" + descriptor + "));");
            }
            w.Line("return bytes;");
            w.Close();
            w.Blank();
            w.Line("private static ulong NormalizeDescriptorStorage(ulong value) => global::System.BitConverter.IsLittleEndian ? value : global::System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(value);");
        }
        else
        {
            ulong hash = unchecked((14695981039346656037UL ^ (uint)schema.Descriptors.Length) * 1099511628211UL);
            var bytes = new byte[schema.Descriptors.Length * 8];
            for (int index = 0; index < bytes.Length; index++)
            {
                byte value = (byte)(schema.Descriptors[index / 8] >> (index % 8 * 8));
                bytes[index] = value;
                hash = unchecked((hash ^ value) * 1099511628211UL);
            }
            w.Line("internal const ulong Schema = " + VersionDescriptor(hash) + ";");
            string values = string.Join(", ", bytes.Select(value => value.ToString(CultureInfo.InvariantCulture)));
            w.Line(model.ConstantSpans
                ? "internal static global::System.ReadOnlySpan<byte> Descriptors => [" + values + "];"
                : "internal static readonly byte[] Descriptors = new byte[] { " + values + " };");
        }

        if (writes && !reads)
            w.Line("internal static readonly " + VersionCore + "LuminPackVersionMapCache Cache = new " +
                VersionCore + "LuminPackVersionMapCache(global::LuminPack.LuminPackSerializer.VersionSlotWriter.Slot);");
        else
        {
            w.Line("internal static readonly " + VersionCore + "LuminPackVersionMapCache Cache = new " +
                VersionCore + "LuminPackVersionMapCache(SlotOf);");
            if (pair != null)
                EmitVersionPairCache(model, w, pair, qualifiedSchema);
            w.Blank();
            w.Line("private static int SlotOf(uint nameKey, out ulong descriptor)");
            w.Open();
            if (schema.Descriptors.Length == 0)
            {
                w.Line("descriptor = 0;");
                w.Line("return -1;");
            }
            else
            {
                w.Line("var (slot, typeWidth) = nameKey switch");
                w.Open();
                for (int index = 0; index < schema.Descriptors.Length; index++)
                {
                    ulong upper = schema.Descriptors[index] & 0xFFFFFFFF00000000UL;
                    string expected = schema.RuntimeContracts[index]
                        ? "NormalizeDescriptorStorage(" + VersionCore + "LuminPackReader.Read<ulong>(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(Descriptors.Slice(" +
                            VersionNumber(index * 8) + ", sizeof(ulong))))) & 0xFFFFFFFF00000000UL"
                        : VersionDescriptor(upper);
                    foreach (uint key in schema.NameKeys[index])
                        w.Line(VersionKey(key) + " => (" + VersionNumber(index) + ", " + expected + "),");
                }
                w.Line("_ => (-1, 0UL),");
                w.Close(";");
                w.Line("descriptor = typeWidth | nameKey;");
                w.Line("return slot;");
            }
            w.Close();
        }

        if (reads)
        {
            w.Blank();
            w.Line("internal struct Fields");
            w.Open();
            for (int index = 0; index < schema.TempTypes.Length; index++)
                w.Line("internal " + schema.TempTypes[index] + " F" + VersionNumber(index) + ";");
            w.Close();
        }
        if (reads || (schema.Dynamic && !mixedContracts))
        {
            w.Blank();
            w.Line("internal static class Legacy");
            w.Open();
            w.Line("internal static readonly " + VersionCore + "LuminPackVersionField[] Fields = new " + VersionCore + "LuminPackVersionField[]");
            w.Open();
            for (int index = 0; index < schema.FieldEntries.Length; index++)
                w.Line((sharedLegacy != null && pair.SharedLegacyFields[index] != null ? sharedLegacy + ".F" + VersionNumber(index) :
                    mixedContracts && schema.RuntimeContracts[index] ? RuntimeField(index) : schema.FieldEntries[index]) + ",");
            w.Close(";");
            w.Close();
        }
        w.Close();
        if (sharedLegacy != null && model.TypeParameters.Length != 0)
        {
            w.Blank();
            w.Line("private static class " + sharedLegacy);
            w.Open();
            for (int index = 0; index < pair.SharedLegacyFields.Length; index++)
                if (pair.SharedLegacyFields[index] is { } field)
                    w.Line("internal static readonly " + VersionCore + "LuminPackVersionField F" + VersionNumber(index) + " = " + field + ";");
            w.Close();
        }
    }

    /// <summary>Restores the advancing operation's shared registration if an isolated cursor fails.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="operation">The call into the isolated instance's binary root.</param>
    /// <param name="versioned">Whether the root publishes version schemas.</param>
    /// <param name="read">Whether the child state holds a reader's registrations.</param>
    private static void EmitIsolatedVersionOperation(CodeWriter w, string operation, bool versioned, bool read)
    {
        if (!versioned)
        {
            w.Line(operation);
            return;
        }
        w.Line("int scope = isolated.EnterVersionScope();");
        w.Line("bool completed = false;");
        w.Line("try");
        w.Open();
        w.Line(operation);
        w.Line("completed = true;");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (!completed)");
        w.Indented(() => w.Line(read ? "isolated.RollbackVersionScope(scope);" : "isolated.ExitVersionScope(scope);"));
        w.Close();
    }

    /// <summary>Spells the codec the record header and its inherited string members share.</summary>
    /// <param name="model">The version-tolerant payload.</param>
    /// <param name="w">The source writer.</param>
    /// <returns>The codec type.</returns>
    private static string VersionProfile(PayloadRenderModel model, CodeWriter w) =>
        model.DeclaredProfile == null ? Profile : ScopedProfile(w, model.DeclaredProfile);

    /// <summary>Spells the identifier suffix shared by a member's read and write helpers.</summary>
    /// <param name="member">The named field or property.</param>
    /// <returns>A helper name suffix.</returns>
    private static string VersionMemberName(RenderMember member) => "Member" + member.Name.TrimStart('@');

    /// <summary>Formats an integer literal independently of the build machine's culture.</summary>
    /// <param name="value">The integer value.</param>
    /// <returns>The C# integer literal.</returns>
    private static string VersionNumber(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formats a name key with a fixed width for easy comparison against a descriptor.</summary>
    /// <param name="key">The hash of a member name.</param>
    /// <returns>The hexadecimal uint literal.</returns>
    private static string VersionKey(uint key) => "0x" + key.ToString("X8", CultureInfo.InvariantCulture) + "U";

    /// <summary>Formats a descriptor or schema word.</summary>
    /// <param name="value">The descriptor or the schema hash.</param>
    /// <returns>The hexadecimal ulong literal.</returns>
    private static string VersionDescriptor(ulong value) => "0x" + value.ToString("X16", CultureInfo.InvariantCulture) + "UL";
}
