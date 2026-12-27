#nullable disable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Wraps a positional or version-tolerant record with its operation's object identity.</summary>
internal static class CircleBinaryEmitter
{
    /// <summary>Identifies short tracked records whose fields fit the binary inlining budget.</summary>
    /// <param name="model">The tracked class and its binary policy.</param>
    /// <returns>Whether a definition may inline its field operations.</returns>
    internal static bool CompactRecord(PayloadRenderModel model) =>
        model.Net8 && !model.Unity && model.TrackReferences && model.Rejection == null &&
        model.Limits?.Explicit != true && model.Redirect == null && model.Members.Length is > 0 and <= 6 &&
        (!model.Recursive || model.Version == null && model.Members.Count(m => m.TrackedReference) is 1 or 2) &&
        DirectFields(model, allowLinks: model.Recursive) && model.Members.Count(m => m.Kind == RenderMemberKind.Text) <= 2;

    /// <summary>Checks that filling an existing receiver cannot change the slot through user code.</summary>
    /// <param name="model">The tracked declaration.</param>
    /// <returns>Whether built-in codecs can fill the original receiver directly.</returns>
    internal static bool PlainReceiver(PayloadRenderModel model) => DirectFields(model, allowLinks: false);

    /// <summary>Checks direct storage without relaxing the publication rules for nested definitions.</summary>
    /// <param name="model">The tracked declaration.</param>
    /// <param name="allowLinks">Whether tracked members may call their own guarded readers.</param>
    /// <returns>Whether the fields use only the allowed operations.</returns>
    private static bool DirectFields(PayloadRenderModel model, bool allowLinks) =>
        model.DeclaredProfile == null && model.TypeParameters.Length == 0 && !model.HasCallbacks &&
        model.Rent == null && model.Mirror == null && model.ConstructorArguments == null && model.Bounded == null &&
        model.SequenceBase == null && model.CollectionBase == null && model.Protobuf == null &&
        model.Members.All(m => !m.Property && !m.Volatile && !m.Mirrored && !m.Raw && m.ScopeProfile == null &&
            (m.IsFixed || m.Kind == RenderMemberKind.Text || allowLinks && m.TrackedReference));

    /// <summary>Checks whether direct links can refer back to the definition currently being written.</summary>
    /// <param name="model">The reference-tracked record being emitted.</param>
    /// <returns>True when only fixed fields and links to the same guarded writer can occur.</returns>
    internal static bool CanWriteSelfLink(PayloadRenderModel model) =>
        model.Recursive && CompactRecord(model) &&
        model.Members.All(m => m.IsFixed || m.TrackedReference && m.TypeName == model.GlobalName);

    /// <summary>Writes null and back references inline and forwards a first occurrence to its record body.</summary>
    /// <param name="model">The tracked declaration.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="record">The generated first-occurrence write entry.</param>
    /// <returns>The generated reference write statements.</returns>
    internal static List<string> WriteHeader(PayloadRenderModel model, CodeWriter w, string record)
    {
        var body = new List<string> { "var value = input;" };
        body.Add("if (value is null)");
        body.Add("{");
        body.Add("writer.EnsureAdditionalCapacity(1);");
        body.Add("writer.Cursor = " + w.A("LuminPackCode") + ".NullObject;");
        body.Add("writer.Advance(1);");
        body.Add("return;");
        body.Add("}");
        body.Add("");
        // A self link already has the id assigned before this definition. Distinct objects
        // and links to any earlier definition still go through the operation's identity map.
        body.Add(CanWriteSelfLink(model)
            ? "int reference = global::System.Object.ReferenceEquals(value, owner) ? ~ownerId : writer.OptionState.TrackReference(value);"
            : "int reference = writer.OptionState.TrackReference(value);");
        body.Add("if (reference < 0)");
        body.Add("{");
        body.Add("writer.WriteObjectReferenceId((uint)~reference);");
        body.Add("return;");
        body.Add("}");
        body.AddRange(model.WriteBefore);
        body.Add(record + "(ref writer, value, reference);");
        return body;
    }

    /// <summary>Writes the member-count marker and explicit identifier of a first occurrence.</summary>
    /// <param name="model">The declaration that supplies the member-count marker.</param>
    /// <param name="body">The receiving record body.</param>
    /// <param name="room">The capacity needed before reserving the next record segment.</param>
    internal static void PrependNewHeader(PayloadRenderModel model, List<string> body, string room)
    {
        string count = model.Members.Length.ToString(CultureInfo.InvariantCulture);
        body.InsertRange(0, new[]
        {
            "writer.EnsureAdditionalCapacity(" + room + ");",
            "if (global::System.BitConverter.IsLittleEndian && (uint)reference <= 127)",
            "\twriter.Write((ushort)(" + count + " | (reference << 8)));",
            "else",
            "{",
            "writer.WriteObjectHeader(" + count + ");",
            "writer.WriteVarInt((uint)reference);",
            "}",
        });
    }

    /// <summary>Resolves a checked back reference or passes a definition to its out-of-line record reader.</summary>
    /// <param name="model">The expected tracked type.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="record">The generated first-occurrence read entry.</param>
    /// <param name="inlineId">Whether the root consumes the definition id together with the marker.</param>
    /// <returns>The generated reference read statements.</returns>
    internal static List<string> ReadHeader(PayloadRenderModel model, CodeWriter w, string record, bool inlineId = false)
    {
        var body = new List<string>();
        string reference = w.A("LuminPackCode") + ".ReferenceId";
        if (!inlineId)
        {
            body.Add("reader.EnsureReadable(1);");
            body.Add("if (reader.PeekInput(1, out _) == " + reference + ")");
            body.Add("{");
            body.Add("reader.Advance(1);");
            ReadBackReference(model, w, body);
            body.Add("}");
            body.Add(record + "(ref reader, ref value);");
            return body;
        }

        if (model.ReferenceHeader)
        {
            body.Add("byte marker = reader.ReadReferenceHeader(out uint id);");
            body.Add("if (marker == " + reference + ")");
            body.Add("{");
            // Both header paths obtain the reference state before decoding a back reference.
            ReadBackReference(model, w, body, "reader.Options!.GetObjectReference(id)");
            body.Add("}");
            body.Add("if (marker == " + w.A("LuminPackCode") + ".NullObject)");
            body.Add("{");
            body.Add("value = null;");
            body.Add("return;");
            body.Add("}");
            body.Add(record + "(ref reader, ref value, id);");
            return body;
        }

        body.Add("uint id;");
        // Each recursive edge can expand this header again. Decode its marker once and keep the
        // definition call out of line, so only the nonrecursive roots duplicate the compact path.
        if (model.Recursive)
            ReadDefinitionHeader(model, w, body, allowReference: true);
        else
            ReadCompactHeader(model, w, body);
        body.Add(record + "(ref reader, ref value, id);");
        return body;
    }

    /// <summary>Reads a compact id and marker together, falling back to component reads on a miss.</summary>
    /// <param name="model">The expected tracked type.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving read statements with an existing id local.</param>
    private static void ReadCompactHeader(PayloadRenderModel model, CodeWriter w, List<string> body)
    {
        // A compact id occupies exactly one nonnegative signed byte. Keep null, malformed and
        // extended headers on the component reads so a failure consumes only its checked prefix.
        string reference = w.A("LuminPackCode") + ".ReferenceId";
        body.Add("ref byte first = ref reader.PeekInput(2, out bool pair);");
        string next = w.A("Unsafe") + ".Add(ref first, 1)";
        body.Add("if (pair && first <= " + reference + " && " + next + " <= 127 && reader.Options is { } references)");
        body.Add("{");
        body.Add("reader.Advance(2);");
        body.Add("id = " + next + ";");
        body.Add("if (first == " + reference + ")");
        body.Add("{");
        ReadBackReference(model, w, body, "references.GetObjectReference(id)");
        body.Add("}");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        ReadDefinitionHeader(model, w, body, allowReference: true);
        body.Add("}");
    }

    /// <summary>Validates the registered type even if the slot already holds that object.</summary>
    /// <param name="model">The expected tracked type.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving header.</param>
    /// <param name="lookup">The identity lookup for an already decoded id or the component reader.</param>
    private static void ReadBackReference(PayloadRenderModel model, CodeWriter w, List<string> body,
        string lookup = "reader.OptionState.GetObjectReference(reader.ReadVarIntUInt32())")
    {
        body.Add("var resolved = " + w.A("LuminPackInputPolicy") + ".ReadReference<" + model.GlobalName + ">(" + lookup + ");");
        body.Add("if (!global::System.Object.ReferenceEquals(value, resolved)) value = resolved;");
        body.Add("return;");
    }

    /// <summary>Reads one checked marker and its original tagged id in wire order.</summary>
    /// <param name="model">The expected tracked type.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving header or definition reader.</param>
    /// <param name="allowReference">Whether the caller still needs to handle a back reference.</param>
    private static void ReadDefinitionHeader(PayloadRenderModel model, CodeWriter w, List<string> body, bool allowReference)
    {
        body.Add("if (!reader.TryReadObjectHead(out byte marker))");
        body.Add("{");
        body.Add("value = null;");
        body.Add("return;");
        body.Add("}");
        if (allowReference)
        {
            body.Add("if (marker == " + w.A("LuminPackCode") + ".ReferenceId)");
            body.Add("{");
            ReadBackReference(model, w, body);
            body.Add("}");
        }
        body.Add("if (marker > 249)");
        body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowFormatException(\"Invalid object reference header.\");");
        body.Add((allowReference ? "" : "uint ") + "id = reader.ReadVarIntUInt32();");
    }

    /// <summary>Registers an instance before reading members so that a cycle can resolve that instance.</summary>
    /// <param name="model">The modeled read and construction policy.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving first-occurrence read body.</param>
    /// <param name="record">The generated record read entry.</param>
    /// <param name="inlineId">Whether the caller has already decoded the definition id.</param>
    internal static void ReadNewRecord(PayloadRenderModel model, CodeWriter w, List<string> body, string record, bool inlineId = false)
    {
        string exceptions = w.A("LuminPackExceptionHelper");
        if (!inlineId)
            ReadDefinitionHeader(model, w, body, allowReference: false);

        bool fixedWindow = inlineId && model.Version == null && model.FreshResult && CompactRecord(model) &&
            model.Members.All(m => m.IsFixed && (model.Trusted || !m.IsBoolean));
        if (model.Version == null)
        {
            if (fixedWindow)
            {
                // A short payload can still contain a marker. Preserve its original failure
                // position and shell registration by continuing with the component reader.
                body.Add("reader.PeekInput(" + BinaryEmitter.FixedObjectWidth(model) + ", out bool fits);");
                body.Add("if (!fits) reader.EnsureReadable(1);");
                body.Add("if (reader.Cursor == " + w.A("LuminPackCode") + ".NullObject)");
            }
            else if (model.SequenceBase == null)
            {
                body.Add("reader.EnsureReadable(1);");
                body.Add("if (reader.PeekInput(1, out _) == " + w.A("LuminPackCode") + ".NullObject)");
            }
            else
            {
                body.Add("reader.EnsureReadable(4);");
                body.Add("if (" + w.A("LuminPackReader") + ".Read<int>(ref reader.PeekInput(4, out _)) == -1)");
            }
            body.Add("\t" + exceptions + ".ThrowFormatException(\"A reference definition must contain a non-null record.\");");
        }

        int depth = model.Limits?.Depth ?? int.MaxValue;
        bool enterDepth = model.Recursive && depth != int.MaxValue;
        string policy = w.A("LuminPackInputPolicy");
        if (enterDepth)
        {
            body.Add("try");
            body.Add("{");
            body.Add(policy + ".EnterDepth(ref reader, " + depth.ToString(CultureInfo.InvariantCulture) + ");");
        }
        body.Add("var instance = value;");
        body.Add("if (instance is null || !reader.OptionState.ClaimReference(id, instance))");
        body.Add("{");
        if (model.RentByRef)
        {
            body.Add("ref var rented = ref " + model.Rent + ";");
            body.Add("instance = rented;");
        }
        else
            AddNewInstance(body, model, "instance");
        body.Add("reader.OptionState.AddObjectReference(id, instance);");
        body.Add("}");
        // A claimed slot already holds the registered shell. Only use the slot directly when no
        // callback, formatter or custom profile can change it while the record is being filled.
        // Inlined positional bodies use one call site for the new and reused cases.
        if (inlineId && PlainReceiver(model) && (model.Version != null || !CompactRecord(model)))
        {
            body.Add(BinaryEmitter.HasReadProfile(model)
                ? "else if (" + BinaryEmitter.Utf16RecordProfiles(w, "TLuminProfile") + ")"
                : "else");
            body.Add("{");
            body.Add(record + "(ref reader, ref value);");
            body.Add("return;");
            body.Add("}");
        }
        foreach (string callback in model.ReadBefore)
            body.Add(BinaryEmitter.CallbackReceiver(callback, "instance"));
        if (fixedWindow)
            BinaryEmitter.ReadFixedDefinition(model, w, body, record);
        else
            body.Add(record + "(ref reader, ref instance);");
        body.Add("if (!global::System.Object.ReferenceEquals(value, instance)) value = instance;");
        if (enterDepth)
        {
            body.Add("}");
            body.Add("finally");
            body.Add("{");
            body.Add(policy + ".ExitDepth(ref reader);");
            body.Add("}");
        }
    }

    /// <summary>Emits shell construction through the selected pool or constructor.</summary>
    /// <param name="body">The statements preceding reference registration.</param>
    /// <param name="model">The tracked class declaration.</param>
    /// <param name="receiver">The variable receiving the shell.</param>
    internal static void AddNewInstance(List<string> body, PayloadRenderModel model, string receiver)
    {
        if (model.Rent == null && model.ConstructorArguments is { } arguments)
        {
            for (int index = 0; index < arguments.Length; index++)
                if (arguments[index].ByReference)
                    body.Add(arguments[index].BindingType + " " + PayloadEmitter.ConstructorArgumentName(model.TypeParameters, index) + " = default!;");
        }
        body.Add(receiver + " = " + (model.Rent ?? model.ReferenceConstruction) + ";");
    }
}
