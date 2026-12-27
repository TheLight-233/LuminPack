#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Writes a covered type's JSON roots, entries, extensions and name tables in their final published form.</summary>
/// <remarks>Property heads use the fused integer writer or the generated literal stores of the original emitter, reads use the
/// ordered-property fast path with length- or hash-dispatched name lookups, and floating-point reads move into non-inlined
/// local functions under the same budget as <c>JsonScalarLoopProjection</c>.</remarks>
internal static class JsonEmitter
{
    private const string Profile = "TLuminProfile";
    private const int MaximumLiteralBytes = 16;
    private const int MaximumInt32WriteFields = 16;
    /// <summary>The local function for reading ordinary string members.</summary>
    internal const string ReadTextSlot = "luminReadJsonText";

    /// <summary>Whether a member's read temporary takes a nullable annotation: a value-type framework member or type parameter keeps
    /// its own type, because the annotation would make it a <c>Nullable&lt;T&gt;</c>.</summary>
    /// <param name="member">The member.</param>
    /// <returns>Whether the temporary is declared with <c>?</c>.</returns>
    private static bool NullableTemp(RenderMember member) => !member.IsFixed &&
        !(member.Kind is RenderMemberKind.Parameter or RenderMemberKind.Special && !member.ReferencePayload);

    /// <summary>Emits the complete JSON file body.</summary>
    /// <param name="model">The covered type.</param>
    /// <param name="w">The file writer.</param>
    /// <param name="operations">The operations selected for emission.</param>
    internal static void Emit(PayloadRenderModel model, CodeWriter w, GeneratedOperations operations)
    {
        bool writes = (operations & GeneratedOperations.JsonWrite) != 0;
        bool reads = (operations & GeneratedOperations.JsonRead) != 0;
        string type = model.GlobalName, readable = model.Readable, container = "LuminRoots_" + readable;
        string jsonWriter = w.A("LuminPackJsonWriter"), jsonReader = w.A("LuminPackJsonReader"), options = w.A("ILuminPackOptions");
        string serializer = w.A("LuminPackSerializer"), standard = model.DeclaredProfile != null ? w.A(model.DeclaredProfile) : w.A("LuminPackUtf16LengthOptions");
        string constraint = "where TLuminProfile : struct, " + options;
        // Every method of a generic definition repeats its type parameters first, then the operation's profile.
        string Arguments(params string[] extra) => model.TypeArguments(extra);
        string TypeConstraint() => model.TypeConstraintText;
        string ConstraintLine(bool profile) => profile
            ? (TypeConstraint().Length == 0 ? constraint : TypeConstraint() + " " + constraint)
            : TypeConstraint();
        string OptionsConstraint() => TypeConstraint().Length == 0
            ? "where TOptions : struct, " + options : TypeConstraint() + " where TOptions : struct, " + options;
        string inline = w.MethodImpl("AggressiveInlining");
        string helper = "global::LuminPack.Generated." + model.Extension + "." + model.JsonHelper + model.TypeParameterList;
        // A struct is passed by reference without a null annotation.
        string nullable = model.IsStruct ? string.Empty : "?", input = model.IsStruct ? "scoped in " : string.Empty, pass = model.IsStruct ? "in " : string.Empty;

        w.Line("namespace LuminPack");
        w.Open();
        w.Line("public static partial class LuminPackSerializer");
        w.Open();
        w.Line("internal static partial class " + container);
        w.Open();
        w.Suppressed = !writes;
        w.Line(w.Preserve);
        w.Line("internal static void RootWriteJson" + Arguments(Profile) + "(scoped ref " + jsonWriter + " writer, " + input + type + nullable + " input)");
        w.Indented(() => w.Line(ConstraintLine(true)));
        w.Open();
        if (model.Rejection != null)
            w.Line(BinaryEmitter.RejectUnsupported(model.Rejection));
        else
        {
            // A recursive payload's root operations start with the stack guard.
            if (model.Recursive)
                w.Line(w.A("LuminPackExceptionHelper") + ".EnsureSufficientStack();");
            var names = new JsonTable();
            var writeBody = model.SequenceBase != null ? SequenceWriteBody(model, w) : WriteBody(model, w, helper, names);
            Lines(w, writeBody);
        }
        w.Close();
        w.Blank();
        w.Suppressed = !reads;
        w.Line(w.Preserve);
        w.Line("internal static void RootReadJson" + Arguments(Profile) + "(scoped ref " + jsonReader + " reader, scoped ref " + type + nullable + " value)");
        w.Indented(() => w.Line(ConstraintLine(true)));
        w.Open();
        if (model.Rejection != null)
            w.Line(BinaryEmitter.RejectUnsupported(model.Rejection));
        else
        {
            if (model.Recursive)
                w.Line(w.A("LuminPackExceptionHelper") + ".EnsureSufficientStack();");
            if (model.SequenceBase != null)
                SequenceReadBody(model, w);
            else
                ReadBody(model, w, helper);
        }
        w.Close();
        w.Suppressed = false;
        w.Close();
        w.Blank();
        w.Suppressed = !writes;
        Entry("SerializeJson", "(scoped ref " + jsonWriter + " writer, scoped in " + type + nullable + " input)", "RootWriteJson", "ref writer, " + pass + "input");
        w.Suppressed = !reads;
        Entry("DeserializeJson", "(scoped ref " + jsonReader + " reader, scoped ref " + type + nullable + " value)", "RootReadJson", "ref reader, ref value");
        w.Suppressed = false;
        w.Close();
        w.Blank();

        w.Line("internal static partial class " + model.Owner);
        w.Open();
        w.Suppressed = !writes;
        w.Line(inline);
        string write = "internal static void Write" + Arguments() + "(this ref " + jsonWriter + " state, in " + type + nullable + " value)";
        string writeCall = serializer + "." + container + ".RootWriteJson" + model.TypeArguments(standard) + "(ref state, " + pass + "value);";
        if (TypeConstraint().Length == 0)
            w.Line(write + " => " + writeCall);
        else
        {
            w.Line(write);
            w.Indented(() => w.Line(TypeConstraint() + " => " + writeCall));
        }
        w.Line(inline);
        w.Line("internal static void Write" + Arguments("TOptions") + "(this ref " + jsonWriter + " state, in " + type + nullable + " value)");
        w.Indented(() => w.Line(OptionsConstraint() + " => " + serializer + "." + container + ".RootWriteJson" + model.TypeArguments("TOptions") +
            "(ref state, " + pass + "value);"));
        w.Suppressed = !reads;
        foreach (string profile in new[] { standard, "TOptions" })
        {
            bool profiled = profile == "TOptions";
            w.Line(inline);
            w.Line("internal static void Read" + (profiled ? Arguments(profile) : Arguments()) + "(this ref " + jsonReader + " state, ref " + type + nullable + " value)");
            if (profiled)
                w.Indented(() => w.Line(OptionsConstraint()));
            else if (TypeConstraint().Length != 0)
                w.Indented(() => w.Line(TypeConstraint()));
            w.Open();
            w.Line("if (state.CurrentTokenType == " + jsonReader + ".JsonTokenType.None && !state.Read<" + profile + ">())");
            w.Indented(() => w.Line(w.A("LuminPackExceptionHelper") + ".ThrowFormatException(\"JSON input does not contain a value.\");"));
            w.Line(serializer + "." + container + ".RootReadJson" + model.TypeArguments(profile) + "(ref state, ref value);");
            w.Line("state.CompleteValue();");
            w.Close();
            w.Blank();
        }
        w.Suppressed = false;
        w.Close();
        w.Close();
        w.Blank();

        w.Line("namespace LuminPack.Generated");
        w.Open();
        w.Line("internal static partial class " + model.Extension);
        w.Open();
        w.Line("internal static class " + model.JsonHelper + Arguments());
        if (TypeConstraint().Length != 0)
            w.Indented(() => w.Line(TypeConstraint()));
        w.Open();
        NameTables(model, w, reads);
        w.Close();
        w.Close();
        w.Close();

        void Entry(string prefix, string parameters, string root, string arguments)
        {
            string name = prefix + (model.UniqueEntries ? "_" + readable : string.Empty);
            w.Line(w.Preserve);
            w.Line(inline);
            string standardSignature = "internal static void " + name + Arguments() + parameters;
            string standardCall = container + "." + root + model.TypeArguments(standard) + "(" + arguments + ");";
            if (TypeConstraint().Length == 0)
                w.Line(standardSignature + " => " + standardCall);
            else
            {
                w.Line(standardSignature);
                w.Indented(() => w.Line(TypeConstraint() + " => " + standardCall));
            }
            w.Blank();
            w.Line(w.Preserve);
            w.Line(inline);
            w.Line("internal static void " + name + Arguments(Profile) + parameters);
            w.Indented(() => w.Line(ConstraintLine(true) + " => " + container + "." + root + model.TypeArguments(Profile) + "(" + arguments + ");"));
            w.Blank();
        }
    }

    /// <summary>Spells a member's table entry, as the JSON name layout does.</summary>
    /// <param name="member">The member being analyzed or emitted.</param>
    /// <returns>The resulting text.</returns>
    private static string Member(RenderMember member) => JsonNames.MemberSuffix(member.Name);

    /// <summary>Encodes a little-endian 64-bit word of a literal's first or last eight bytes.</summary>
    /// <param name="bytes">The bytes supplied to <c>Words</c>.</param>
    /// <returns>The resulting <c>(string First, string Last)</c>.</returns>
    private static (string First, string Last) Words(ReadOnlySpan<byte> bytes)
    {
        ulong first = 0, last = 0;
        for (int i = 0; i < 8; i++)
        {
            first |= (ulong)bytes[i] << (i * 8);
            last |= (ulong)bytes[bytes.Length - 8 + i] << (i * 8);
        }
        return ("0x" + first.ToString("X16", CultureInfo.InvariantCulture) + "UL", "0x" + last.ToString("X16", CultureInfo.InvariantCulture) + "UL");
    }

    /// <summary>The complete property head of a member, including its leading brace or separator.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="index">The zero-based item index.</param>
    /// <returns>The resulting text.</returns>
    private static string Head(PayloadRenderModel model, int index) => (index == 0 ? "{" : ",") + "\"" + model.Members[index].Name + "\":";

    /// <summary>Determines whether the generated body combines a native-word property head with an integer.</summary>
    /// <param name="model">The normalized JSON render model.</param>
    /// <param name="member">The member whose value follows the head.</param>
    /// <param name="utf8Bytes">The encoded width of the complete property head.</param>
    /// <returns>Whether the managed UTF-8 branch uses the generated integer writer.</returns>
    private static bool UsesGeneratedInteger(PayloadRenderModel model, RenderMember member, int utf8Bytes) =>
        model.Net8 && !member.Mirrored && member.FieldType is ScalarKind.Int or ScalarKind.UInt or ScalarKind.Long or ScalarKind.ULong &&
        utf8Bytes is >= 8 and <= MaximumLiteralBytes;

    /// <summary>Finds members whose managed UTF-8 branch combines the property head and integer.</summary>
    /// <param name="model">The normalized JSON render model.</param>
    /// <returns>The eligible field ordinals as flags, or null when no field uses the fast path.</returns>
    internal static bool[]? FindGeneratedIntegerProperties(PayloadRenderModel model)
    {
        if (!model.Net8)
            return null;

        var properties = Enumerable.Range(0, model.Members.Length)
            .Select(index => UsesGeneratedInteger(model, model.Members[index], Encoding.UTF8.GetByteCount(Head(model, index))))
            .ToArray();
        return properties.Any(static eligible => eligible) ? properties : null;
    }

    /// <summary>Names the locals and exit labels of one JSON write method.</summary>
    /// <remarks>An inline object copies the child's whole write body into the parent method, so every repeated role takes the
    /// occurrence count as a suffix and every copied return becomes a jump to a label placed where the copy closes.</remarks>
    private sealed class JsonTable
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        /// <summary>The next occurrence of a role-named local.</summary>
        /// <param name="role">The role supplied to <c>Next</c>.</param>
        /// <returns>The resulting text.</returns>
        internal string Next(string role)
        {
            int count = _counts.TryGetValue(role, out int seen) ? seen + 1 : 1;
            _counts[role] = count;
            return count == 1 ? role : role + count.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Opens the checked group and its ordinary field-by-field fallback.</summary>
    /// <param name="body">The emitted writer statements.</param>
    /// <param name="model">The containing record.</param>
    /// <param name="writer">The JSON writer type name.</param>
    /// <param name="names">The enclosing method's local names.</param>
    /// <param name="helper">The generated property head table.</param>
    /// <param name="value">The current record variable.</param>
    /// <param name="isUtf8">The document encoding flag.</param>
    /// <param name="first">The first field in this group.</param>
    /// <param name="end">The exclusive upper bound of this group.</param>
    private static void BeginInt32WriteGroup(List<string> body, PayloadRenderModel model, string writer, JsonTable names,
        string helper, string value, string isUtf8, int first, int end)
    {
        int capacity = (end - first) * 11;
        for (int field = first; field < end; field++)
            capacity += Encoding.UTF8.GetByteCount(Head(model, field));
        string window = names.Next("luminJsonWindow");
        string used = names.Next("luminJsonSize");
        body.Add("if (" + isUtf8 + " && writer.TryGetGeneratedInt32Window<" + Profile + ">(" +
            capacity.ToString(CultureInfo.InvariantCulture) + ", out var " + window + "))");
        body.Add("{");
        body.Add("int " + used + " = 0;");
        for (int field = first; field < end; field++)
        {
            var item = model.Members[field];
            string head = helper + ".Utf8Head." + Member(item);
            body.Add(used + " += " + writer + ".WriteGeneratedInt32(" + window + ".Slice(" + used + "), " +
                head + ", " + value + "." + item.Name + ");");
        }
        body.Add("writer.Advance(" + used + ");");
        body.Add("writer.SetFirstElement(false);");
        body.Add("}");
        body.Add("else");
        body.Add("{");
    }

    /// <summary>Builds the JSON write body.</summary>
    /// <param name="model">The record whose members are written.</param>
    /// <param name="w">The file writer.</param>
    /// <param name="helper">The JSON name-table helper of the record.</param>
    /// <param name="names">The shared local names of the enclosing root method, or null for a standalone body.</param>
    /// <param name="inputName">The already named input parameter of an inline object copy, or null.</param>
    /// <param name="exit">The placeholder an inline object copy jumps to instead of returning, or null for a root.</param>
    /// <returns>The resulting <c>List&lt;string&gt;</c>.</returns>
    private static List<string> WriteBody(PayloadRenderModel model, CodeWriter w, string helper, JsonTable names = null,
        string inputName = null, string exit = null)
    {
        names ??= new JsonTable();
        string value = names.Next("value"), input = inputName ?? names.Next("input"), isUtf8 = names.Next("isUtf8");
        var body = new List<string>();
        body.Add("var " + value + " = " + input + ";");
        if (!model.IsStruct)
        {
            body.Add("if (" + value + " == null)");
            body.Add("{");
            body.Add("writer.WriteNull<" + Profile + ">();");
            body.Add(exit == null ? "return;" : "goto " + exit + ";");
            body.Add("}");
            body.Add("");
        }
        if (model.Members.Length == 0 && model.CollectionBase == null)
        {
            body.Add("writer.WriteObjectStart<" + Profile + ">();");
            body.Add("writer.WriteObjectEnd<" + Profile + ">();");
            return body;
        }
        // A mirrored type's storage is reached through its layout mirror.
        if (model.Mirror != null && model.Members.Any(member => member.Mirrored))
            body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref " + value +
                (model.IsStruct ? ");" : "!);"));
        body.Add("if (!writer.IsFirstElement)");
        body.Add("\twriter.WriteByteRaw<" + Profile + ">((byte)',');");
        body.Add("bool " + isUtf8 + " = default(" + Profile + ").JsonByteCount(1) == 1;");
        string utf16Heads = null;
        int utf16Offset = 0;
        if (!model.Utf8Literals && model.Members.Length != 0)
        {
            do
                utf16Heads = names.Next("utf16Heads");
            while (model.TypeParameters.Any(parameter => parameter.TrimStart('@') == utf16Heads));

            // The generated offsets cover the exact concatenation of complete property heads.
            string mergedHeads = string.Concat(Enumerable.Range(0, model.Members.Length).Select(i => Head(model, i)));
            body.Add("global::System.ReadOnlySpan<char> " + utf16Heads + " = " + isUtf8 +
                " ? default : global::System.MemoryExtensions.AsSpan(" + SymbolDisplay.FormatLiteral(mergedHeads, true) + ");");
        }
        byte[] literalBytes = null;
        // Use the same direct, nonvolatile fields as the checked reader.
        // Leave the ordinary statements in place so short windows can grow
        // or switch output segments at exactly the same field as before.
        var runs = model.GeneratedInt32Writes && model.Utf8Literals ? FindGeneratedInt32Runs(model) : null;
        int runEnd = 0, fallbackEnd = -1;
        for (int index = 0; index < model.Members.Length; index++)
        {
            if (index == fallbackEnd)
                body.Add("}");
            if (runs != null && runs[index] > 0)
                runEnd = index + runs[index];
            if (index >= fallbackEnd && index < runEnd)
            {
                fallbackEnd = Math.Min(index + MaximumInt32WriteFields, runEnd);
                BeginInt32WriteGroup(body, model, w.A("LuminPackJsonWriter"), names, helper, value, isUtf8, index, fallbackEnd);
            }

            var member = model.Members[index];
            // The braces or comma, quotes and colon add four ASCII code units to the name.
            string head = model.Net8 && member.Name.Length <= MaximumLiteralBytes - 4 ? Head(model, index) : null;
            string utf8 = helper + ".Utf8Head." + Member(member);
            string utf16 = helper + ".Utf16Head." + Member(member);
            if (utf16Heads != null)
            {
                int length = member.Name.Length + 4;
                utf16 = utf16Heads + ".Slice(" + utf16Offset.ToString(CultureInfo.InvariantCulture) + ", " +
                    length.ToString(CultureInfo.InvariantCulture) + ")";
                utf16Offset += length;
            }
            body.Add("// Field: " + member.Name);
            string owner = member.Mirrored ? "local" : value;
            ReadOnlySpan<byte> utf8Bytes = EncodeLiteral(head, Encoding.UTF8, ref literalBytes);
            // The fused head-and-integer write applies to a directly named field only.
            if (UsesGeneratedInteger(model, member, utf8Bytes.Length))
            {
                var (first, last) = Words(utf8Bytes);
                body.Add("if (" + isUtf8 + " && global::System.BitConverter.IsLittleEndian)");
                body.Add("\twriter.WriteGeneratedInteger<" + Profile + ">(" + first + ", " + last + ", " + utf8Bytes.Length.ToString(CultureInfo.InvariantCulture) +
                    ", " + owner + "." + member.Name + ");");
                body.Add("else");
                body.Add("{");
                body.Add("if (" + isUtf8 + ")");
                body.Add("\twriter.WriteRaw(" + utf8 + ");");
                body.Add("else");
                if (Literal(body, utf16, EncodeLiteral(head, Encoding.Unicode, ref literalBytes)))
                    body.Add("");
                body.Add("writer.SetFirstElement(true);");
                body.Add("writer.Write<" + Profile + ">(" + owner + "." + member.Name + ");");
                body.Add("}");
                body.Add("");
                continue;
            }
            body.Add("if (" + isUtf8 + ")");
            Literal(body, utf8, utf8Bytes);
            body.Add("else");
            bool block = Literal(body, utf16, EncodeLiteral(head, Encoding.Unicode, ref literalBytes));
            if (block)
                body.Add("");
            body.Add("writer.SetFirstElement(true);");
            // A type-parameter member is written by the generic serializer from a copy, without a null branch.
            if (member.Kind == RenderMemberKind.Parameter)
            {
                string temp = names.Next("temp");
                body.Add("var " + temp + " = " + owner + "." + member.Name + ";");
                body.Add(w.A("LuminPackSerializer") + ".FormatterDispatch.SerializeJson<" + member.Scalar + ", " + Profile + ">(ref writer, in " + temp + ");");
                body.Add("");
                continue;
            }
            if (member.Raw)
            {
                // The struct formatter writes the copied value without a null branch.
                string temp = names.Next("temp");
                body.Add("var " + temp + " = " + owner + "." + member.Name + ";");
                body.Add(member.Formatter + ".Write<" + Profile + ">(ref writer, " + temp + ");");
                body.Add("");
                continue;
            }
            if (member.Kind is RenderMemberKind.CultureInfo or RenderMemberKind.Special or RenderMemberKind.ForwardedCollection or RenderMemberKind.Sequence)
            {
                // The owner frames the null value itself, so the member copies its storage and calls the owner directly.
                string temp = names.Next("temp");
                body.Add("var " + temp + " = " + owner + "." + member.Name + ";");
                body.Add(member.Formatter + ".Write<" + Profile + ">(ref writer, " + temp + ");");
                body.Add("");
                continue;
            }
            if (member.IsFixed)
            {
                body.Add("writer.Write<" + Profile + ">(" + (member.Underlying != null ? "(" + member.Underlying + ")" : string.Empty) + owner + "." + member.Name + ");");
                continue;
            }
            body.Add("if (" + owner + "." + member.Name + " == null)");
            body.Add("{");
            body.Add("writer.WriteNull<" + Profile + ">();");
            body.Add("}");
            body.Add("else");
            body.Add("{");
            if (member.Kind == RenderMemberKind.Text)
                body.Add("writer.Write<" + Profile + ">(" + owner + "." + member.Name + ");");
            else
            {
                string temp = names.Next("temp");
                body.Add("var " + temp + " = " + owner + "." + member.Name + ";");
                body.Add(member.Formatter + ".Write<" + Profile + ">(ref writer, " + temp + ");");
            }
            body.Add("}");
            body.Add("");
        }
        if (fallbackEnd == model.Members.Length)
            body.Add("}");
        if (model.CollectionBase != null)
        {
            if (model.Members.Length == 0)
                body.Add("writer.WriteObjectStart<" + Profile + ">();");
            body.Add("writer.WritePropertyName<" + Profile + ">(\"$items\");");
            body.Add(model.CollectionBaseOwner + ".Write<" + Profile + ">(ref writer, (" + model.CollectionBase + ")" + value + ");");
        }
        body.Add("writer.WriteObjectEnd<" + Profile + ">();");
        return body;
    }

    /// <summary>Expands one sequence element's JSON write body in place, as the sequence owner writes it.</summary>
    /// <param name="element">The element's render model.</param>
    /// <param name="local">The loop local holding the element.</param>
    /// <param name="exit">The exit label the element's null branch jumps to.</param>
    /// <param name="w">The file writer.</param>
    /// <returns>The expanded element lines.</returns>
    internal static List<string> SequenceElementWrite(PayloadRenderModel element, string local, string exit, CodeWriter w)
    {
        // The root method already holds the collection value and the operation input, so the element copies take input2
        // and value2, while its own UTF-8 flag keeps the plain name inside the nested block.
        var names = new JsonTable();
        names.Next("value");
        names.Next("input");
        string temp = names.Next("temp"), input = names.Next("input");
        var body = new List<string>
        {
            "var " + temp + " = " + local + ";",
            "{",
            "ref readonly " + element.GlobalName + " " + input + " = ref " + temp + ";",
        };
        string helper = "global::LuminPack.Generated." + element.Extension + "." + element.JsonHelper;
        body.AddRange(WriteBody(element, w, helper, names, inputName: input, exit: exit));
        body.Add(exit + ":");
        body.Add(";");
        body.Add("}");
        return body;
    }

    /// <summary>The reused value's member access: a struct read through its selected constructor reaches it without the
    /// null-forgiving operator.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <returns>The resulting text.</returns>
    private static string Value(PayloadRenderModel model) => model.IsStruct ? "value." : "value!.";

    /// <summary>Encodes a short property head into the body's reusable literal buffer when it fits the native stores.</summary>
    /// <param name="head">The complete property head, or null when the raw span is used.</param>
    /// <param name="encoding">The encoding for this branch.</param>
    /// <param name="buffer">The reusable destination, allocated on the first eligible head.</param>
    /// <returns>The encoded head, or an empty span when the raw span is used.</returns>
    private static ReadOnlySpan<byte> EncodeLiteral(string head, Encoding encoding, ref byte[] buffer)
    {
        if (head == null || encoding.GetByteCount(head) is < 8 or > MaximumLiteralBytes)
            return default;

        buffer ??= new byte[MaximumLiteralBytes];
        int length = encoding.GetBytes(head, 0, head.Length, buffer, 0);
        return buffer.AsSpan(0, length);
    }

    /// <summary>Writes a property head using native literal stores when available, with its raw span as fallback.</summary>
    /// <param name="body">The statements in the generated operation body.</param>
    /// <param name="raw">The raw span expression.</param>
    /// <param name="bytes">The encoded head when it fits the native stores, otherwise empty.</param>
    /// <returns>Whether the head was written as a braced block.</returns>
    private static bool Literal(List<string> body, string raw, ReadOnlySpan<byte> bytes)
    {
        if (!bytes.IsEmpty)
        {
            var (first, last) = Words(bytes);
            body.Add("{");
            body.Add("if (global::System.BitConverter.IsLittleEndian)");
            body.Add("\twriter.WriteGeneratedLiteral(" + first + ", " + last + ", " + bytes.Length.ToString(CultureInfo.InvariantCulture) + ");");
            body.Add("else");
            body.Add("\twriter.WriteRaw(" + raw + ");");
            body.Add("}");
            return true;
        }
        body.Add("\twriter.WriteRaw(" + raw + ");");
        return false;
    }

    /// <summary>Builds the JSON write body of a list-derived payload.</summary>
    /// <param name="model">The record whose payload is its list base.</param>
    /// <param name="w">The generated source writer.</param>
    /// <returns>The body lines.</returns>
    /// <param name="input">The input expression, or <c>input</c> for a standalone root that also writes null.</param>
    internal static List<string> SequenceWriteBody(PayloadRenderModel model, CodeWriter w, string input = null)
    {
        string element = "global::LuminPack." + model.Owner;
        var body = new List<string>();
        if (input == null)
        {
            input = "input";
            body.AddRange(new[]
            {
                "if (input is null)",
                "{",
                "\twriter.WriteNull<" + Profile + ">();",
                "\treturn;",
                "}",
            });
        }
        body.AddRange(new[]
        {
            "writer.WriteArrayStart<" + Profile + ">();",
            "var span = " + w.A("LuminPackMarshal") + ".GetListSpan(" + input + ");",
            "if (!span.IsEmpty)",
            "{",
            "\tref var first = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(span);",
            "\tint index = 0;",
            "\tdo",
            "\t{",
            "\t\tif (index != 0)",
            "\t\t\twriter.WriteByteRaw<" + Profile + ">((byte)',');",
            "\t\twriter.SetFirstElement(true);",
            "\t\t" + element + ".Write<" + Profile + ">(ref writer, in global::System.Runtime.CompilerServices.Unsafe.Add(ref first, (nint)(uint)index));",
            "\t}",
            "\twhile (++index < span.Length);",
            "}",
            "writer.WriteArrayEnd<" + Profile + ">();",
        });
        return body;
    }

    /// <summary>Emits the JSON read body of a list-derived payload, keeping the incoming derived instance.</summary>
    /// <param name="model">The record whose payload is its list base.</param>
    /// <param name="w">The generated source writer.</param>
    private static void SequenceReadBody(PayloadRenderModel model, CodeWriter w)
    {
        string jsonReader = w.A("LuminPackJsonReader");
        string element = "global::LuminPack." + model.Owner;
        w.Line("if (reader.IsNull())");
        w.Open();
        w.Line("value = null;");
        w.Line("return;");
        w.Close();
        w.Line("reader.TryConsumeArrayStart<" + Profile + ">();");
        w.Line("value ??= " + PayloadEmitter.ParameterlessConstruction(model) + ";");
        w.Line("int count = 0;");
        w.Line("while (reader.Read<" + Profile + ">())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Indented(() => w.Line("break;"));
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectEnd)");
        w.Indented(() => w.Line("continue;"));
        w.Line("var item = count < value.Count ? value[count] : default;");
        w.Line(element + ".Read<" + Profile + ">(ref reader, ref item);");
        w.Line("if (count < value.Count)");
        w.Indented(() => w.Line("value[count] = item;"));
        w.Line("else");
        w.Indented(() => w.Line("value.Add(item);"));
        w.Line("count++;");
        w.Close();
        w.Line("if (count < value.Count)");
        w.Line("    value.RemoveRange(count, value.Count - count);");
    }

    /// <summary>Finds the directly writable Int32 runs used by the generated JSON read body.</summary>
    /// <param name="model">The normalized JSON render model.</param>
    /// <returns>The run lengths by start ordinal, or null for an ordinary read.</returns>
    internal static int[]? FindGeneratedInt32Runs(PayloadRenderModel model) =>
        model.GeneratedInt32Runs && model.FreshResult && !model.IsStruct && !model.HasCallbacks && model.Version == null &&
        model.TypeParameters.Length == 0 && model.Rent == null
            ? GeneratedJsonInt32Runs.Find(model.Members.Length, index => model.Members[index] is
                { Kind: RenderMemberKind.Fixed, FieldType: ScalarKind.Int, Mirrored: false, Volatile: false })
            : null;

    /// <summary>Builds the JSON read body.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="helper">The helper supplied to <c>ReadBody</c>.</param>
    private static void ReadBody(PayloadRenderModel model, CodeWriter w, string helper)
    {
        var members = model.Members;
        var locals = PayloadEmitter.MemberLocals(members);
        string jsonReader = w.A("LuminPackJsonReader");
        bool fresh = model.FreshResult;
        bool constructFreshStruct = model.ManagedStruct && model.ConstructorArguments != null;
        bool packed = members.Length is >= 4 and <= 32;
        bool shareText = ShareTextReads(model);
        var runs = FindGeneratedInt32Runs(model);
        // Keep the integer cursor runs intact and bound the number of extra comparisons in large models.
        bool adjacent = model.FollowingJsonProperty && model.Utf8Literals && runs == null && members.Length <= 32;
        bool closeObject = adjacent && model.JsonObjectEnd && members.Length != 0 && model.CollectionBase == null;
        var body = new List<string>();
        if (model.IsStruct)
        {
            // A struct reuses its existing storage when any reference member is already set. A type parameter may hold a
            // reference, so its check keeps a runtime value-type test.
            var referenced = members.Where(member => member.Kind is RenderMemberKind.Text or RenderMemberKind.Object or
                RenderMemberKind.Array or RenderMemberKind.List || member.ReferencePayload ||
                member.Kind == RenderMemberKind.Parameter && !member.ValueTypeParameter).ToArray();
            string reuse = referenced.Length == 0 ? "false" : string.Join(" || ", referenced.Select(member =>
                (member.Kind == RenderMemberKind.Parameter && member.BareParameter && !member.ValueTypeParameter
                    ? "(!typeof(" + member.Scalar + ").IsValueType && (object? )"
                    : string.Empty) +
                (member.Mirrored ? "LuminPackMarshal.As<" + model.GlobalName + ", " + model.Mirror + ">(ref value)." : "value.") +
                member.Name + " is not null" +
                (member.Kind == RenderMemberKind.Parameter && member.BareParameter && !member.ValueTypeParameter ? ")" : string.Empty)));
            body.Add("bool reuseExisting = " + reuse + ";");
        }
        else
        {
            body.Add("if (reader.IsNull())");
            body.Add("{");
            body.Add("value = null;");
            body.Add("return;");
            body.Add("}");
            body.Add("");
            // A pooled type rents its instance before deciding whether it is reused, as the original read does.
            if (model.Rent != null)
            {
                body.Add("if (value is null)");
                body.Add("\tvalue = " + model.Rent + ";");
            }
            body.Add("bool reuseExisting = value is not null;");
        }
        var mirroredMembers = members.Where(member => member.Mirrored).ToArray();
        if (fresh)
        {
            // In fresh struct reads with a selected constructor, result stages direct fields only. Every property is
            // mirrored and already has a temporary, so staging never invokes an accessor on an unconstructed value.
            body.Add("var result = reuseExisting ? value! : " +
                (constructFreshStruct ? "default" : PayloadEmitter.ParameterlessConstruction(model)) + ";");
            // A mirrored member decodes into a temporary and reaches the result through the layout mirror afterwards.
            if (mirroredMembers.Length != 0)
            {
                body.Add("// Temp vars");
                foreach (var member in mirroredMembers)
                    body.Add(member.TypeName + (NullableTemp(member) ? "?" : string.Empty) + " " + locals[member.Name] + "Temp = default;");
            }
            if (packed)
                body.Add("uint seenFields = 0;");
            else
                foreach (var member in members.Where(member => !member.Mirrored))
                    body.Add("bool " + locals[member.Name] + "Seen = false;");
        }
        else
        {
            body.Add("// Temp vars");
            foreach (var member in members)
                body.Add(member.TypeName + (NullableTemp(member) ? "?" : string.Empty) + " " + locals[member.Name] + "Temp = default;");
            if (model.Mirror != null && members.Any(member => member.Mirrored))
                body.Add("ref var reuseLocal = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref " +
                    (model.IsStruct ? "value" : "value!") + ");");
        }
        if (model.CollectionBase != null)
        {
            body.Add(model.CollectionBase + "? luminCollectionBaseItems = " + (fresh ? "result" : "value") + ";");
            body.Add("bool luminCollectionBaseSeen = false;");
        }
        body.Add("reader.TryConsumeObjectStart<" + Profile + ">();");
        body.Add("bool isUtf8 = default(" + Profile + ").JsonByteCount(1) == 1;");
        body.Add("int nextPropertyIndex = 0;");
        AppendRun(body, 0);
        body.Add("while (true)");
        body.Add("{");
        body.Add("int propertyIndex = nextPropertyIndex;");
        string ordered = helper + ".TryReadOrderedJsonProperty<" + Profile + ">(ref reader, propertyIndex)";
        if (adjacent && members.Length > 1)
        {
            // Keep the first name's length constant where ordered objects enter the field loop.
            string first = Member(members[0]);
            ordered = "(propertyIndex == 0 ? reader.TryReadPropertyName<" + Profile + ">(" + helper + ".Utf8." + first +
                ", " + helper + ".Utf16." + first + ") : " + ordered + ")";
        }
        body.Add("if (!" + ordered + ")");
        body.Add("{");
        body.Add("if (!reader.Read<" + Profile + ">() || reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectEnd)");
        body.Add("\tbreak;");
        body.Add("if (reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.String)");
        body.Add("{");
        body.Add("reader.Skip<" + Profile + ">();");
        body.Add("continue;");
        body.Add("}");
        body.Add("");
        body.Add("propertyIndex = isUtf8 ? " + helper + ".GetJsonPropertyIndexUtf8(reader.ReadStringUtf8<" + Profile + ">()) : " + helper +
            ".GetJsonPropertyIndexUtf16(reader.ReadStringUtf16<" + Profile + ">());");
        body.Add("if (!reader.Read<" + Profile + ">())");
        body.Add("\tbreak;");
        body.Add("}");
        body.Add("");
        body.Add("nextPropertyIndex = propertyIndex + 1;");
        body.Add("switch (propertyIndex)");
        body.Add("{");

        // Floating-point read sites move into one non-inlined local function per scalar when the body is large.
        int floating = members.Count(member => member.IsFloating);
        var scalarHelpers = new List<(string Scalar, string Name, string State)>();
        var reads = new Dictionary<string, string>();
        var caseLines = new List<string>();
        for (int index = 0; index < members.Length; index++)
        {
            var member = members[index];
            string target = fresh && !member.Mirrored ? "result." + member.Name : locals[member.Name] + "Temp";
            caseLines.Add("case " + index.ToString(CultureInfo.InvariantCulture) + ":");
            caseLines.Add("{");
            if (fresh)
            {
                if (member.Mirrored)
                {
                    caseLines.Add("if (reuseExisting)");
                    caseLines.Add("\t" + target + " = LuminPackMarshal.As<" + model.GlobalName + ", " + model.Mirror + ">(ref result)." + member.Name + ";");
                }
                else
                    caseLines.Add(Mark(index));
            }
            else
            {
                caseLines.Add("if (reuseExisting)");
                caseLines.Add("\t" + target + " = " + (model.Mirror == null || !model.Members.Any(member => member.Mirrored) ? Value(model) : "reuseLocal.") + member.Name + ";");
            }
            if (member.Kind == RenderMemberKind.Parameter)
            {
                // A type-parameter member is read by the generic serializer, which owns its null handling.
                caseLines.Add(w.A("LuminPackSerializer") + ".FormatterDispatch.DeserializeJson<" + member.Scalar + ", " + Profile + ">(ref reader, ref " + target + ");");
            }
            else if (member.Raw)
            {
                caseLines.Add(member.Formatter + ".Read<" + Profile + ">(ref reader, ref " + target + ");");
            }
            else if (member.Kind is RenderMemberKind.CultureInfo or RenderMemberKind.Special or RenderMemberKind.ForwardedCollection or RenderMemberKind.Sequence)
            {
                caseLines.Add(member.Formatter + ".Read<" + Profile + ">(ref reader, ref " + target + ");");
            }
            else if (member.IsFixed)
            {
                string options = member.IsBoolean ? w.A("LuminPackDefaultOptions") : Profile;
                caseLines.Add(target + " = " + (member.IsFloating ? "\u0001" + member.Scalar + "\u0001" : member.Underlying != null
                    ? "(" + member.Scalar + ")reader.Read<" + member.Underlying + ", " + options + ">()" : "reader.Read<" + member.Scalar + ", " + options + ">()") + ";");
            }
            else if (shareText && member.Kind == RenderMemberKind.Text)
            {
                caseLines.Add("if (!" + ReadTextSlot + "(ref reader, ref " + target + "))");
                caseLines.Add("\t" + target + " = null;");
            }
            else
            {
                caseLines.Add("if (reader.IsNull())");
                caseLines.Add("{");
                caseLines.Add(target + " = null;");
                caseLines.Add("}");
                caseLines.Add("else");
                caseLines.Add("{");
                caseLines.Add(member.Kind == RenderMemberKind.Text ? "reader.Read<" + Profile + ">(ref " + target + ");"
                    : member.Formatter + ".Read<" + Profile + ">(ref reader, ref " + target + ");");
                caseLines.Add("}");
                caseLines.Add("");
            }
            AppendRun(caseLines, index + 1);
            if (adjacent && index + 1 < members.Length)
            {
                // A full match enters the ordinary field body, including reuse and presence tracking.
                // A miss leaves the loop's expected index and the reader at the next separator.
                string next = Member(members[index + 1]);
                caseLines.Add("if (reader.TryReadFollowingProperty<" + Profile + ">(" + helper + ".Utf8Head." + next +
                    ", " + helper + ".Utf16Head." + next + "))");
                caseLines.Add("{");
                caseLines.Add("nextPropertyIndex = " + (index + 2).ToString(CultureInfo.InvariantCulture) + ";");
                caseLines.Add("goto case " + (index + 1).ToString(CultureInfo.InvariantCulture) + ";");
                caseLines.Add("}");
            }
            else if (closeObject)
            {
                // Only the final declared field reaches this branch. A duplicate, unknown
                // or reordered property leaves the separator for the ordinary lookup.
                caseLines.Add("if (reader.TryReadObjectEnd<" + Profile + ">()) goto luminJsonObjectComplete;");
            }
            caseLines.Add("break;");
            caseLines.Add("}");
            caseLines.Add("");
        }
        if (model.CollectionBase != null)
        {
            caseLines.Add("case " + members.Length.ToString(CultureInfo.InvariantCulture) + ":");
            caseLines.Add("{");
            caseLines.Add("if (reader.IsNull())");
            caseLines.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowInvalidCollection();");
            caseLines.Add(model.CollectionBaseOwner + ".Read<" + Profile + ">(ref reader, ref luminCollectionBaseItems!);");
            caseLines.Add("luminCollectionBaseSeen = true;");
            caseLines.Add("break;");
            caseLines.Add("}");
        }
        caseLines.Add("default:");
        caseLines.Add("\treader.Skip<" + Profile + ">();");
        caseLines.Add("\tbreak;");
        body.AddRange(caseLines);
        body.Add("}");
        body.Add("}");
        if (closeObject)
            body.Add("luminJsonObjectComplete: ;");
        body.Add("");
        if (fresh)
        {
            for (int index = 0; index < members.Length; index++)
            {
                if (members[index].Mirrored)
                    continue;
                body.Add("if (" + (packed ? "(seenFields & " + (1u << index).ToString(CultureInfo.InvariantCulture) + "u) == 0" : "!" + locals[members[index].Name] + "Seen") + ")");
                body.Add("\tresult." + members[index].Name + " = default !;");
            }
            if (constructFreshStruct)
            {
                // Keep reading reused fields through the original copy. Only a fresh value needs the selected constructor.
                body.Add("if (!reuseExisting)");
                body.Add("{");
                PayloadEmitter.AddStagedConstruction(body, model, member => member.Mirrored ?
                    locals[member.Name] + "Temp!" : "result." + member.Name + "!");
                AssignResultMirror(mirroredMembers.Where(member => !model.ConstructorMembers.Contains(member.Name)).ToArray());
                body.Add("}");
                body.Add("else");
                body.Add("{");
            }
            body.Add("value = result;");
            AssignResultMirror(mirroredMembers);
            if (constructFreshStruct)
                body.Add("}");
        }
        else
        {
            body.Add("if (!reuseExisting)");
            body.Add("{");
            if (model.Rent != null)
            {
                // A pooled type populates the rented instance field by field, mirrored members through the layout mirror.
                body.Add("value = " + (model.RentByRef ? "ref " : string.Empty) + model.Rent + ";");
                body.Add("// Populate every field on the pooled instance.");
                bool mirroredStorage = members.Any(member => member.Mirrored);
                if (model.Mirror != null && mirroredStorage)
                    body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref " +
                        (model.IsStruct ? "value" : "value!") + ");");
                foreach (var member in members)
                    body.Add((mirroredStorage && member.Mirrored ? "local." : Value(model)) + member.Name + " = " + locals[member.Name] + "Temp!;");
            }
            else
                PayloadEmitter.AddStagedConstruction(body, model, member => locals[member.Name] + "Temp!");
            if (model.Rent == null && model.Mirror != null && members.Any(member => member.Mirrored))
            {
                // A selected constructor already set its own mirrored members, so only the rest are assigned afterwards.
                var mirrored = members.Where(member => member.Mirrored &&
                    (model.ConstructorMembers == null || !model.ConstructorMembers.Contains(member.Name))).ToArray();
                if (mirrored.Length != 0)
                {
                    body.Add("// Assign private fields.");
                    body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref " +
                        (model.IsStruct ? "value" : "value!") + ");");
                    foreach (var member in mirrored)
                        body.Add("local." + member.Name + " = " + locals[member.Name] + "Temp!;");
                }
            }
            body.Add("}");
            body.Add("else");
            body.Add("{");
            foreach (var member in members)
                body.Add((model.Mirror == null || !members.Any(member => member.Mirrored) ? Value(model) : "reuseLocal.") + member.Name + " = " + locals[member.Name] + "Temp!;");
            body.Add("}");
        }

        if (model.CollectionBase != null)
        {
            body.Add("if (luminCollectionBaseSeen)");
            body.Add("{");
            BinaryEmitter.AddCollectionBaseRefill(body, model.CollectionBase, w);
            body.Add("}");
        }

        // The projection isolates floating-point parsers only when there are several sites in a large body.
        var measured = body.Select(line =>
        {
            int start = line.IndexOf('');
            return start < 0 ? line : line.Substring(0, start) + "reader.Read<double, TLuminProfile>()" + line.Substring(line.IndexOf('', start + 1) + 1);
        });
        bool isolate = floating > 1 && InvocationCounter.Count(measured) > 16;
        string jsonReaderType = jsonReader;
        for (int index = 0; index < body.Count; index++)
        {
            string line = body[index];
            int start = line.IndexOf('\u0001');
            if (start < 0)
                continue;
            int end = line.IndexOf('\u0001', start + 1);
            string scalar = line.Substring(start + 1, end - start - 1);
            string replacement;
            if (isolate)
            {
                if (!reads.TryGetValue(scalar, out replacement))
                {
                    string suffix = new string('_', scalarHelpers.Count);
                    string name = "luminReadJsonScalar" + suffix;
                    scalarHelpers.Add((scalar, name, "luminJsonScalarState" + suffix));
                    reads.Add(scalar, replacement = name + "(ref reader)");
                }
            }
            else
                replacement = "reader.Read<" + scalar + ", " + Profile + ">()";
            body[index] = line.Substring(0, start) + replacement + line.Substring(end + 1);
        }
        foreach (var (scalar, name, state) in scalarHelpers)
        {
            // Helpers were block-bodied before presentation: each follows a closing brace, the first unless after a statement.
            if (name != scalarHelpers[0].Name || body[body.Count - 1] == "}")
                body.Add("");
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static " + scalar + " " + name + "(ref " + jsonReaderType + " " + state + ") => " + state + ".Read<" + scalar + ", " + Profile + ">();");
        }
        if (shareText)
            AddTextReader(body, w, jsonReader, Profile);
        string Mark(int index) => packed ? "seenFields |= " + (1u << index).ToString(CultureInfo.InvariantCulture) + "u;" : locals[members[index].Name] + "Seen = true;";

        void AppendRun(List<string> lines, int first)
        {
            if (runs != null && first < runs.Length && runs[first] != 0)
                GeneratedJsonInt32Runs.Emit(lines.Add, first, runs[first], index => members[index].Name,
                    index => "result." + members[index].Name, Mark, "<" + Profile + ">");
        }

        void AssignResultMirror(RenderMember[] assigned)
        {
            if (assigned.Length == 0)
                return;
            body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value);");
            foreach (RenderMember member in assigned)
                body.Add("local." + member.Name + " = " + locals[member.Name] + "Temp!;");
        }
        Lines(w, body);
    }

    /// <summary>Whether enough string slots share token handling to outline the repeated instructions.</summary>
    /// <param name="model">The projected JSON reader and its type parameters.</param>
    /// <returns>Whether to emit a shared local reader.</returns>
    internal static bool ShareTextReads(PayloadRenderModel model)
    {
        const int minimum = 8;
        if (model.Members.Length < minimum)
            return false;
        foreach (string parameter in model.TypeParameters)
            if (parameter.TrimStart('@') is ReadTextSlot or "textReader" or "text")
                return false;
        int count = 0;
        foreach (RenderMember member in model.Members)
            if (member.Kind == RenderMemberKind.Text && ++count == minimum)
                return true;
        return false;
    }

    /// <summary>Emits the shared read while leaving null tokens and null stores to their original call sites.</summary>
    /// <param name="body">The enclosing generated read body.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="reader">The reader type used by the formatter.</param>
    /// <param name="profile">The compiled validation profile.</param>
    internal static void AddTextReader(List<string> body, CodeWriter w, string reader, string profile)
    {
        body.Add("");
        body.Add(w.MethodImpl("AggressiveInlining"));
        body.Add("static bool " + ReadTextSlot + "(ref " + reader + " textReader, ref string? text)");
        body.Add("{");
        body.Add("if (textReader.IsNull())");
        body.Add("\treturn false;");
        body.Add("textReader.Read<" + profile + ">(ref text!);");
        body.Add("return true;");
        body.Add("}");
    }

    /// <summary>Writes body lines: an empty string is a blank line, braces open and close blocks, and a tab indents one line.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="body">The statements in the generated operation body.</param>
    internal static void Lines(CodeWriter w, List<string> body)
    {
        foreach (string line in body)
        {
            if (line.Length == 0)
                w.Blank();
            else if (line == "}")
                w.Close();
            else if (line == "};")
                w.Close(";");
            else if (line == "{")
                w.Open();
            else
                w.Line(line);
        }
    }

    /// <summary>Names the expected property spans without shadowing payload type parameters.</summary>
    /// <param name="model">The generic context enclosing the name table.</param>
    /// <returns>The UTF-8 and UTF-16 local identifiers.</returns>
    internal static (string Utf8, string Utf16) OrderedNameLocals(PayloadRenderModel model)
    {
        var reserved = new HashSet<string>(model.TypeParameters.Select(name => name.TrimStart('@')), StringComparer.Ordinal);
        return (Available("expectedNameUtf8"), Available("expectedNameUtf16"));

        string Available(string name)
        {
            while (reserved.Contains(name))
                name += "_";
            return name;
        }
    }

    /// <summary>Writes the nested name tables, the name lookups and the ordered-property reader.</summary>
    /// <param name="model">The covered type.</param>
    /// <param name="w">The file writer.</param>
    /// <param name="reads">Whether the read-only lookups and the ordered-property reader are written.</param>
    private static void NameTables(PayloadRenderModel model, CodeWriter w, bool reads)
    {
        var members = model.Members;
        var names = AcceptedNames(model);
        string method = w.MethodImpl("AggressiveInlining");
        // A memberless record has no name tables at all.
        if (members.Length != 0)
        {
            w.Line("internal static class Utf8");
            w.Open();
            for (int index = 0; index < members.Length; index++)
                w.Line(Utf8NameTableEntry(names[index].Suffix, names[index].Utf8, model.Utf8Literals));
            w.Close();
            w.Blank();
            w.Line("internal static class Utf16");
            w.Open();
            for (int index = 0; index < members.Length; index++)
            {
                var name = names[index];
                w.Line(Utf16NameSpanEntry(name.Suffix, name.Name));
            }
            w.Close();
            w.Blank();
        }
        foreach (bool utf8 in members.Length == 0 ? new bool[0] : new[] { true, false })
        {
            if (!utf8 && !model.Utf8Literals)
                continue;

            w.Line("internal static class " + (utf8 ? "Utf8Head" : "Utf16Head"));
            w.Open();
            for (int index = 0; index < members.Length; index++)
            {
                var name = names[index];
                if (utf8 && !model.Utf8Literals)
                {
                    // Without UTF-8 string literals the heads are arrays of the punctuation and the name's bytes.
                    string first = index == 0 ? "'{'" : "','";
                    w.Line("internal static readonly byte[] " + name.Suffix + " = new byte[] { (byte)" + first + ", (byte)'\"', " +
                        string.Join(", ", name.Utf8.Select(item => item.ToString(CultureInfo.InvariantCulture))) + ", (byte)'\"', (byte)':' };");
                    continue;
                }
                string literal = SymbolDisplay.FormatLiteral(Head(model, index), true);
                // The publication layout expands an attributed accessor written on the head's line.
                w.Line("internal static global::System.ReadOnlySpan<" + (utf8 ? "byte" : "char") + "> " + name.Suffix + " {" + method);
                w.Line("get => " + (utf8 ? literal + "u8" : "global::System.MemoryExtensions.AsSpan(" + literal + ")") + "; }");
            }
            w.Close();
            w.Blank();
        }
        if (names.Length > members.Length)
        {
            // Former member names, which reads accept beside the current names.
            w.Line("internal static class LuminPackOldNames");
            w.Open();
            foreach (bool utf8 in new[] { true, false })
            {
                w.Line("internal static class " + (utf8 ? "Utf8" : "Utf16"));
                w.Open();
                for (int index = members.Length; index < names.Length; index++)
                {
                    var alias = names[index];
                    w.Line(utf8
                        ? Utf8NameTableEntry(alias.Suffix, alias.Utf8, model.Utf8Literals)
                        : Utf16NameSpanEntry(alias.Suffix, alias.Name));
                }
                w.Close();
                if (utf8)
                    w.Blank();
            }
            w.Close();
            w.Blank();
        }
        w.Suppressed = !reads;
        foreach (bool utf8 in new[] { true, false })
        {
            Lookup(model, w, names, utf8);
            w.Blank();
        }
        string reader = w.A("LuminPackJsonReader");
        w.Line("internal static bool TryReadOrderedJsonProperty(ref " + reader + " reader, int index) => TryReadOrderedJsonProperty<" +
            w.A("LuminPackUtf16LengthOptions") + ">(ref reader, index);");
        w.Blank();
        w.Line("internal static bool TryReadOrderedJsonProperty<" + Profile + ">(ref " + reader + " reader, int index)");
        if (members.Length == 0)
        {
            // A memberless record never matches an ordered property.
            w.Indented(() => w.Line("where TLuminProfile : struct, " + w.A("ILuminPackOptions") + " => false;"));
            w.Suppressed = false;
            return;
        }
        w.Indented(() => w.Line("where TLuminProfile : struct, " + w.A("ILuminPackOptions")));
        var (utf8Local, utf16Local) = OrderedNameLocals(model);
        var body = new List<string>
        {
            (model.Utf8Literals ? "global::System.ReadOnlySpan<byte> " : "byte[] ") + utf8Local + ";",
            "global::System.ReadOnlySpan<char> " + utf16Local + ";",
            "switch (index)",
            "{",
        };
        for (int index = 0; index < members.Length; index++)
        {
            body.Add("case " + index.ToString(CultureInfo.InvariantCulture) + ":");
            body.Add("\t" + utf8Local + " = Utf8." + names[index].Suffix + ";");
            body.Add("\t" + utf16Local + " = Utf16." + names[index].Suffix + ";");
            body.Add("\tbreak;");
        }
        body.Add("default:");
        body.Add("\treturn false;");
        body.Add("}");
        body.Add("");
        body.Add("return reader.TryReadPropertyName<" + Profile + ">(" + utf8Local + ", " + utf16Local + ");");
        w.Open();
        Lines(w, body);
        w.Close();
        w.Suppressed = false;
    }

    /// <summary>Collects the current and former names in lookup order for the tables and comparison switches.</summary>
    /// <param name="model">The model whose JSON names are rendered.</param>
    /// <returns>Independently encoded names for this rendered source.</returns>
    private static JsonNames.AcceptedName[] AcceptedNames(PayloadRenderModel model)
    {
        var members = model.Members;
        var oldNames = model.Version?.OldNames;
        int count = members.Length;
        if (oldNames != null)
            for (int index = 0; index < members.Length; index++)
                count += oldNames[index].Length;
        if (count == 0)
            return Array.Empty<JsonNames.AcceptedName>();

        var names = new JsonNames.AcceptedName[count];
        int next = members.Length;
        for (int index = 0; index < members.Length; index++)
        {
            names[index] = new JsonNames.AcceptedName(members[index].Name, index, Member(members[index]));
            if (oldNames == null || oldNames[index].Length == 0)
                continue;

            string stem = "Alias_" + index.ToString(CultureInfo.InvariantCulture) + "_";
            for (int alias = 0; alias < oldNames[index].Length; alias++)
                names[next++] = new JsonNames.AcceptedName(oldNames[index][alias], index,
                    stem + alias.ToString(CultureInfo.InvariantCulture), separateTable: true);
        }
        return names;
    }

    /// <summary>Spells one UTF-8 name constant with the same encoded contents on every target.</summary>
    /// <param name="field">The generated table member identifier.</param>
    /// <param name="nameBytes">The UTF-8 bytes of the property name or accepted alias.</param>
    /// <param name="span">Whether the consumer uses the modern literal representation.</param>
    /// <returns>The complete declaration of the name.</returns>
    internal static string Utf8NameTableEntry(string field, byte[] nameBytes, bool span)
    {
        string declaration = span
            ? "internal static global::System.ReadOnlySpan<byte> " + field + " =>"
            : "internal static readonly byte[] " + field + " =";
        string bytes = string.Join(", ", nameBytes.Select(value => value.ToString(CultureInfo.InvariantCulture)));
        return declaration + " new byte[] { " + bytes + " };";
    }

    /// <summary>Spells a read-only UTF-16 property name.</summary>
    /// <param name="field">The generated table member identifier.</param>
    /// <param name="name">The property name or accepted alias.</param>
    /// <returns>The complete span declaration.</returns>
    internal static string Utf16NameSpanEntry(string field, string name) =>
        "internal static global::System.ReadOnlySpan<char> " + field + " => " +
        "global::System.MemoryExtensions.AsSpan(" + SymbolDisplay.FormatLiteral(name, true) + ");";

    /// <summary>Writes a length switch for small tables or sparse length buckets, otherwise a hash switch.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="names">The accepted names shared with the name tables.</param>
    /// <param name="utf8">Whether to enable utf8 for this operation.</param>
    private static void Lookup(PayloadRenderModel model, CodeWriter w, JsonNames.AcceptedName[] names, bool utf8)
    {
        if (w.Suppressed)
            return;

        var members = model.Members;
        string element = utf8 ? "byte" : "char";
        w.Line("internal static int GetJsonPropertyIndex" + (utf8 ? "Utf8" : "Utf16") + "(global::System.ReadOnlySpan<" + element + "> name)");
        w.Open();
        if (model.CollectionBase != null)
        {
            const string items = "$items";
            w.Line("if (name.Length == " + items.Length.ToString(CultureInfo.InvariantCulture) + " && " +
                string.Join(" && ", items.Select((unit, index) => "name[" + index.ToString(CultureInfo.InvariantCulture) + "] == " +
                    (utf8 ? "(byte)" : string.Empty) + "'" + unit + "'")) + ")");
            w.IndentedLine("return " + members.Length.ToString(CultureInfo.InvariantCulture) + ";");
        }
        if (members.Length != 0)
        {
            JsonNames.WriteLookupSwitch(w, names, utf8);
            w.Blank();
        }
        w.Line("return -1;");
        w.Close();
    }
}

