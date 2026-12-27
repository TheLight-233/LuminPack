#nullable disable
using System.Collections.Generic;
using System.Globalization;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Identifies the checked text window for both the field reader and its inlining budget.</summary>
    /// <param name="model">The positional record with direct fields.</param>
    /// <param name="payload">Whether a Union discriminator already framed the fields.</param>
    /// <returns>The text index, fixed prefix width and optional suffix, or null for the ordinary reader.</returns>
    internal static (int Text, int Width, RenderMember Suffix, bool List)? GetStringWindow(PayloadRenderModel model, bool payload)
    {
        if (model.StringWindow == StringWindowSupport.None || !CanReadTextSlot(model) && (payload || !CanReadListSlot(model)))
            return null;

        // A Boolean in the prefix could fail before the string is read. Preserve its publication boundary.
        var fields = model.Members;
        int text = 0, width = 0;
        while (text < fields.Length && fields[text].IsFixed)
        {
            var member = fields[text++];
            if (member.Raw || member.IsBoolean || member.Size <= 0 || text > 8)
                return null;
            width += member.Size;
        }
        if (width == 0 || width > 256 || text == fields.Length || fields[text].Kind != RenderMemberKind.Text ||
            !payload && (fields.Length > 254 || fields.Length - text > 2))
            return null;

        // The object shortcut finishes the operation. A final list keeps its own checked read, while a
        // final fixed value is covered by this window. The payload rejoins its existing field loop.
        var suffix = !payload && text + 1 < fields.Length ? fields[text + 1] : null;
        bool list = suffix?.ReservableSpan == true &&
            suffix.TypeName.StartsWith("global::System.Collections.Generic.List<", System.StringComparison.Ordinal);
        if (suffix != null && !list && (!suffix.IsFixed || suffix.Raw || suffix.Size <= 0))
            return null;
        return (text, width, suffix, list);
    }

    /// <summary>Tries a fixed prefix and a retained string before the original scalar path.</summary>
    /// <param name="body">The generated read statements.</param>
    /// <param name="model">The positional record with direct fields.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="payload">Whether the caller already consumed a Union discriminator and obtained an instance.</param>
    /// <returns>The last member of a payload fallback to close in the field loop, or -1 for an ordinary body.</returns>
    private static int BeginMatchedStringWindow(List<string> body, PayloadRenderModel model, CodeWriter w, bool payload)
    {
        if (GetStringWindow(model, payload) is not { } window)
            return -1;
        var (text, width, suffix, list) = window;
        var fields = model.Members;
        int tail = list ? 0 : suffix?.Size ?? 0;
        string owner = payload ? "instance" : "prior";
        string memory = w.A("Unsafe");
        string proof = text > 1 ? Proof(w, fields, 0, text - 1, owner, readOnly: false, coreLayout: true) + " && " : "";
        string marker = payload ? "0" : fields.Length.ToString(CultureInfo.InvariantCulture);
        string start = payload ? "textStart" : memory + ".Add(ref textStart, 1)";
        string bytes = width.ToString(CultureInfo.InvariantCulture);
        string tailBytes = tail.ToString(CultureInfo.InvariantCulture);
        if (!payload)
            body.Add("var prior = value;");
        body.Add("ref byte textStart = ref reader.Cursor;");
        bool decode = model.StringWindow is StringWindowSupport.Read or StringWindowSupport.Pair;
        string method = decode ? "TryReadShortStringWindow" : "TryReadMatchedStringWindow";
        body.Add("if (" + (payload ? "" : "prior is not null && ") + proof + "reader." + method + "<" + Profile +
            ">(" + (decode ? "ref " : "") + owner + "." + fields[text].Name + ", " + marker + ", " + bytes + ", " + tailBytes + "))");
        body.Add("{");
        body.Add(w.A("LuminPackMarshal") + ".CopyBlockUnaligned(ref " + Bytes(w, fields[0], owner, false) +
            ", ref " + start + ", " + bytes + "u);");
        if (payload)
        {
            body.Add("}");
            body.Add("else");
            body.Add("{");
            return text;
        }
        if (list)
            AddMemberRead(body, model, suffix, w, "reader", "prior." + suffix.Name);
        else if (suffix != null)
            body.Add("prior." + suffix.Name + " = " + (suffix.IsBoolean && !model.Trusted
                ? w.A("LuminPackInputPolicy") + ".ReadBoolean"
                : w.A("LuminPackReader") + ".Read<" + suffix.Scalar + ">") +
                "(ref " + memory + ".Subtract(ref reader.Cursor, " + tailBytes + "));");
        body.Add("return;");
        body.Add("}");
        return -1;
    }

    /// <summary>Tries two short strings separated by fixed fields and opens the ordinary reader for misses.</summary>
    /// <param name="body">The generated statements after selecting the instance.</param>
    /// <param name="model">The positional record with direct fields.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="fresh">Whether the fallback needs the original instance selection for its fixed runs.</param>
    /// <returns>Whether the caller must close the outlined reader after the field loop.</returns>
    private static bool BeginShortStringPair(List<string> body, PayloadRenderModel model, CodeWriter w, bool fresh)
    {
        var fields = model.Members;
        // Use the existing limit of eight fixed fields across the prefix, middle and suffix.
        if (model.StringWindow != StringWindowSupport.Pair || fields.Length > 10 ||
            GetStringWindow(model, payload: true) is not { } window)
            return false;

        int first = window.Text;
        int prefix = window.Width;
        int second = first + 1;
        while (second < fields.Length && fields[second].IsFixed)
            second++;
        if (second == first + 1 || second == fields.Length || fields[second].Kind != RenderMemberKind.Text ||
            !Measure(first + 1, second, out int middle, out int middleFlag) ||
            !Measure(second + 1, fields.Length, out int suffix, out int suffixFlag))
            return false;

        body.Add("ref byte pairStart = ref reader.Cursor;");
        body.Add("if (reader.TryReadShortStringPair<" + Profile + ">(ref instance." + fields[first].Name +
            ", ref instance." + fields[second].Name + ", " + Number(prefix) + ", " + Number(middle) + ", " +
            Number(suffix) + ", " + Number(middleFlag) + ", " + Number(suffixFlag) + ", out int middleOffset))");
        body.Add("{");
        ReadFixedFields(model, w, body, 0, first - 1, "instance", "pairStart", plain: true);
        body.Add("ref byte middleStart = ref " + w.A("Unsafe") + ".Add(ref pairStart, middleOffset);");
        ReadFixedFields(model, w, body, first + 1, second - 1, "instance", "middleStart", plain: true);
        if (suffix != 0)
        {
            body.Add("ref byte suffixStart = ref " + w.A("Unsafe") + ".Subtract(ref reader.Cursor, " + Number(suffix) + ");");
            ReadFixedFields(model, w, body, second + 1, fields.Length - 1, "instance", "suffixStart", plain: true);
        }
        body.Add("return;");
        body.Add("}");

        // Inlining both decoders forces the JIT to spill the field addresses on ARM64.
        body.Add("ReadRemaining(ref reader, instance" + (fresh ? ", freshInstance" : "") + ");");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static void ReadRemaining(scoped ref " + w.A("LuminPackReader") + " reader, " + model.GlobalName +
            " instance" + (fresh ? ", bool freshInstance" : "") + ")");
        body.Add("{");
        return true;

        bool Measure(int start, int end, out int bytes, out int flag)
        {
            bytes = 0;
            flag = -1;
            for (int i = start; i < end; i++)
            {
                var member = fields[i];
                if (!member.IsFixed || member.Raw || member.Size <= 0 || member.Size > 256 - bytes)
                    return false;
                if (member.IsBoolean && !model.Trusted)
                {
                    if (flag >= 0)
                        return false;
                    flag = bytes;
                }
                bytes += member.Size;
            }
            return true;
        }

        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Groups two consecutive wire string reads with direct field destinations and one compiled profile.</summary>
    /// <param name="body">The receiving method statements.</param>
    /// <param name="model">The enclosing payload facts.</param>
    /// <param name="owner">The local holding the target instance.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="index">The first member's index, advanced past the second member on success.</param>
    /// <returns>Whether both members were emitted.</returns>
    private static bool TryAddStringPairRead(List<string> body, PayloadRenderModel model, string owner, CodeWriter w, ref int index)
    {
        const string utf16Length = "LuminPackUtf16LengthOptions";
        if (!model.StringPairs || model.Redirect != null || model.Limits?.Bounded == true || index + 1 == model.Members.Length)
            return false;
        var first = model.Members[index];
        var second = model.Members[index + 1];
        if (!DirectText(first) || !DirectText(second))
            return false;
        string declared = first.ScopeProfile ?? model.DeclaredProfile;
        if (declared != (second.ScopeProfile ?? model.DeclaredProfile) || declared != null && declared != utf16Length)
            return false;
        body.Add("reader.ReadStringPair<" + ReadProfile(model, w, first) + ">(ref " + owner + "." + first.Name +
            ", ref " + owner + "." + second.Name + ");");
        index++;
        return true;

        static bool DirectText(RenderMember member) => member.Kind == RenderMemberKind.Text && !member.Mirrored && !member.Property;
    }

    /// <summary>Reads a staged or reused member through its existing scalar or concrete static owner contract.</summary>
    /// <param name="body">The receiving method statements.</param>
    /// <param name="model">The enclosing payload facts.</param>
    /// <param name="member">The member's compiled operation.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="state">The reader expression.</param>
    /// <param name="target">The addressable destination expression.</param>
    /// <param name="fresh">Whether the destination is a default-initialized local.</param>
    internal static void AddMemberRead(List<string> body, PayloadRenderModel model, RenderMember member, CodeWriter w,
        string state, string target, bool fresh = false)
    {
        string profile = ReadProfile(model, w, member);
        if (member.Kind == RenderMemberKind.Text)
        {
            body.Add(state + ".Read<" + profile + ">(ref " + target + ");");
            return;
        }
        if (member.IsFixed)
        {
            body.Add(target + " = " + (member.IsBoolean && !model.Trusted
                ? w.A("LuminPackInputPolicy") + ".ReadBoolean(ref " + state + ")"
                : state + ".Read<" + member.Scalar + ">()") + ";");
            return;
        }
        if (member.Kind == RenderMemberKind.Parameter)
        {
            if (!fresh)
                AddParameterReset(body, member, w, state, target);
            body.Add(w.A("LuminPackSerializer") + ".FormatterDispatch.Deserialize" + MemberArguments(member, profile) + "(ref " + state + ", ref " + target + "!);");
            return;
        }
        if (!model.Trusted && member.IsBooleanCollection)
        {
            body.Add(w.A("LuminPackInputPolicy") + ".ReadBooleans(ref " + state + ", ref " + target + "!);");
            return;
        }
        if (!fresh && member.FixedPayloadMemberCount != 0 && member.ScopeProfile == null &&
            model.Redirect == null && model.Limits?.Bounded != true)
        {
            string root = w.A("LuminPackSerializer") + ".LuminRoots_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(member.TypeName));
            body.Add("if (" + w.A("LuminPackInputPolicy") + ".ReadNullMarker(ref " + state + ", " +
                member.FixedPayloadMemberCount.ToString(CultureInfo.InvariantCulture) + "))");
            body.Add("\t" + target + " = default!;");
            body.Add("else");
            body.Add("\t" + root + ".RootReadUnion(ref " + state + ", ref " + target + "!);");
            return;
        }
        // Clear a reused destination before its reader raises deserializing callbacks and consumes the marker.
        if (!fresh && (member.Kind == RenderMemberKind.Object || member.NullObjectGuard))
        {
            body.Add("if (" + state + ".PeekIsNullObject())");
            body.Add("\t" + target + " = default!;");
        }
        AddCollectionCheck(body, member, state);
        body.Add(member.BinaryFormatter + ".Read<" + profile + ">(ref " + state + ", ref " + target + "!);");
    }

    /// <summary>Identifies a checked fixed case whose payload read keeps the object read's storage proof and fallback.</summary>
    /// <param name="child">The nested record's render facts.</param>
    /// <returns>True when only the checked object marker distinguishes the two reads.</returns>
    internal static bool HasEquivalentFixedPayloadRead(PayloadRenderModel child)
    {
        if (!child.ManagedFixedUnionCase || child.Trusted || child.HasCallbacks || child.Rent != null ||
            child.Mirror != null || child.ConstructorArguments != null || child.Version != null ||
            child.TypeParameters.Length != 0 || child.DeclaredProfile != null || child.Recursive || child.Redirect != null ||
            child.Rejection != null || child.Limits?.Bounded == true || child.Members.Length < 2 ||
            child.StreamRecord || child.MixedRecord || !RenderModelFactory.Covered(child))
            return false;

        foreach (var field in child.Members)
            if (!field.IsFixed || field.Mirrored || field.Property || field.Volatile || field.IsBoolean)
                return false;

        return RunEnd(child.Members, 0) == child.Members.Length - 1;
    }
}
