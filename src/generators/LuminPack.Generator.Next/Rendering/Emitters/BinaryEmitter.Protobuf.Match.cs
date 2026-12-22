#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Indicates which fields must detach previously published storage before a duplicate is merged.</summary>
    /// <param name="field">The field's declared storage.</param>
    /// <returns>Whether the reader tracks the shared state of this field.</returns>
    private static bool TrackProtoStorage(ProtobufField field) => field.Cardinality switch
    {
        ProtobufCardinality.List => ProtoWire(field.Kind) != 2 || field.CanMatch,
        ProtobufCardinality.Map => field.CanMatch,
        _ => false,
    };

    /// <summary>Whether all staged fields are scalar values with no observable equality behavior.</summary>
    /// <param name="model">The message being generated.</param>
    /// <returns>Whether a changed element can be decoded and compared in one traversal.</returns>
    private static bool ProtoStagedComparison(PayloadRenderModel model) => model.Net8 && !model.IsStruct &&
        model.ProtobufUnknown == null && !model.HasCallbacks && model.Rent == null && model.ConstructorArguments == null && model.Protobuf.All(field =>
            field.CanMatch && (field.Cardinality is ProtobufCardinality.Singular or ProtobufCardinality.Nullable) &&
            ProtoWire(field.Kind) != 2);

    /// <summary>Compares a borrowed scalar message to the already decoded fields before creating a replacement.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="model">The message being generated.</param>
    /// <param name="w">The generated source writer.</param>
    private static void CompareStagedProtobuf(List<string> body, PayloadRenderModel model, CodeWriter w)
    {
        body.Add("if (detach && !merge && value is not null && value.GetType() == typeof(" + model.GlobalName + "))");
        body.Add("{");
        if (model.Members.Any(m => m.Mirrored))
            body.Add("ref var prior = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
        var tests = new List<string>();
        for (int i = 0; i < model.Protobuf.Length; i++)
        {
            var field = model.Protobuf[i];
            var member = model.Members[i];
            string left = (member.Mirrored ? "prior." : "value!.") + member.Name;
            string right = "field" + VersionNumber(i);
            if (field.Cardinality == ProtobufCardinality.Nullable)
            {
                tests.Add(left + ".HasValue == " + right + ".HasValue");
                left += ".GetValueOrDefault()";
                right += ".GetValueOrDefault()";
            }
            tests.Add(SameProtoScalar(field.Kind, left, right));
        }
        body.Add(tests.Count == 0 ? "return;" : "if (" + string.Join(" && ", tests) + ") return;");
        body.Add("}");
    }

    /// <summary>Compares values after applying the field's wire conversion, including all floating-point bits.</summary>
    /// <param name="kind">The scalar encoding.</param>
    /// <param name="left">The candidate expression.</param>
    /// <param name="right">The decoded expression.</param>
    /// <returns>A primitive equality test without user-defined comparison.</returns>
    private static string SameProtoScalar(ProtobufKind kind, string left, string right)
    {
        string bits = kind == ProtobufKind.Float ? "global::System.BitConverter.SingleToInt32Bits" :
            kind == ProtobufKind.Double ? "global::System.BitConverter.DoubleToInt64Bits" : null;
        return bits == null ? left + " == (" + right + ")" : bits + "(" + left + ") == " + bits + "(" + right + ")";
    }

    /// <summary>Tests one checked value against previous field storage without allocating a replacement.</summary>
    /// <param name="field">The message or scalar contract.</param>
    /// <param name="value">The candidate expression.</param>
    /// <param name="reader">The private reader cursor.</param>
    /// <returns>A complete comparison expression.</returns>
    private static string MatchProtoValue(ProtobufField field, string value, string reader) => field.Kind switch
    {
        ProtobufKind.String or ProtobufKind.Bytes => reader + ".Matches" + field.Kind + "(" + value + ")",
        ProtobufKind.Struct or ProtobufKind.Message => ProtoOwner(field.Type) + "MatchesProtobuf(" + reader + ".ReadBlock(), " + value + ")",
        _ => SameProtoScalar(field.Kind, value, ReadProtoScalar(field.Kind, field.Type, reader)),
    };

    /// <summary>Compares an ordered message on an isolated cursor. Unknown, split or duplicate fields use the normal reader.</summary>
    /// <param name="model">The message declaration.</param>
    /// <param name="w">The source writer.</param>
    /// <returns>The checks for a complete match, with no writes to caller storage.</returns>
    private static List<string> MatchProtobufBody(PayloadRenderModel model, CodeWriter w)
    {
        if (model.HasCallbacks || model.Rent != null || model.ConstructorArguments != null || model.Protobuf.Any(field => !field.CanMatch))
            return new List<string> { "return false;" };

        var body = new List<string>();
        if (model.Recursive || model.IsStruct && model.Protobuf.Any(field => field.Kind is ProtobufKind.Struct or ProtobufKind.Message))
            body.Add(w.A("LuminPackExceptionHelper") + ".EnsureSufficientStack();");
        if (!model.IsStruct)
            body.Add("if (value is null || value.GetType() != typeof(" + model.GlobalName + ")) return false;");
        if (model.Members.Any(m => m.Mirrored))
            body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
        CaptureProtoGroups(body, model, w, compare: true);
        for (int i = 0; i < model.Members.Length; i++)
        {
            RenderMember member = model.Members[i];
            ProtobufField field = model.Protobuf[i];
            string value = "field" + VersionNumber(i);
            if (field.Group == null)
                body.Add("var " + value + " = " + (member.Mirrored ? "local." : "value!.") + member.Name + ";");
            if (field.Cardinality == ProtobufCardinality.Inline)
            {
                body.Add("if (!" + ProtoOwner(field.Type) + "MatchesOneOf(ref message, " + value + ")) return false;");
                continue;
            }
            if (field.Cardinality == ProtobufCardinality.Map)
            {
                body.Add("if (" + value + " is null || !MatchesMap" + VersionNumber(i) + "(ref message, " + value + ", true)) return false;");
                continue;
            }
            bool sequence = field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List;
            uint wire = ProtoWire(field.Kind);
            string present = "message.TryReadTag(" + ProtoTag(field.Number, field.Packed ? 2 : wire) + ")";
            if (sequence)
            {
                bool array = field.Cardinality == ProtobufCardinality.Array;
                string container = array ? field.Type + "[]" : ProtoContainerType(field);
                string span = array ? value : w.A("LuminPackMarshal") + ".GetListSpan(" + value + ")";
                body.Add("if (" + value + " is null || " + value + ".GetType() != typeof(" + container + ")) return false;");
                if (field.Packed)
                {
                    body.Add("if (" + value + (array ? ".Length" : ".Count") + " != 0 && (!" + present +
                        " || !message.TryRetainPacked<" + field.Type + ">(" + span + ", " + (wire != 0 ? "true" : "false") + ", " +
                        (field.Kind is ProtobufKind.SInt32 or ProtobufKind.SInt64 ? "true" : "false") + "))) return false;");
                }
                else
                {
                    body.Add("{");
                    body.Add("var items = " + span + ";");
                    body.Add("for (int j = 0; j < items.Length; j++)");
                    body.Add("{");
                    body.Add("if (!" + present + ") return false;");
                    body.Add("message.CheckAppend(j);");
                    body.Add("if (!(" + MatchProtoValue(field, "items[j]", "message") + ")) return false;");
                    body.Add("}");
                    body.Add("}");
                }
                continue;
            }

            bool nullable = field.Cardinality == ProtobufCardinality.Nullable;
            string actual = nullable ? value + ".GetValueOrDefault()" : value;
            string compare = MatchProtoValue(field, actual, "message");
            if (nullable || field.Cardinality == ProtobufCardinality.Optional || field.Kind == ProtobufKind.Message)
            {
                string has = nullable ? value + ".HasValue" : value + " is not null";
                body.Add("if (" + has + " && (!" + present + " || !(" + compare + "))) return false;");
            }
            else if (field.Kind == ProtobufKind.Struct)
                body.Add("if (!" + present + " || !(" + compare + ")) return false;");
            else
            {
                string absent = field.Kind is ProtobufKind.String or ProtobufKind.Bytes ? value + " is { Length: 0 }" :
                    SameProtoScalar(field.Kind, value, "default");
                body.Add("if (" + present + " ? !(" + compare + ") : !(" + absent + ")) return false;");
            }
        }
        if (model.ProtobufUnknown != null)
        {
            // A copied unknown-field set might be from another schema or a more permissive depth limit.
            body.Add("var retained = value!." + model.ProtobufUnknown + ";");
            body.Add("if (retained.Length != 0) return message.MatchesUnknown(retained) &&");
            body.Add("\tCountUnknown(message, default, 0u) == retained.Length;");
        }
        body.Add("return message.End;");
        return body;
    }

    /// <summary>Fills the first run directly in fresh list storage after checking its length.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="field">The callback-free element contract.</param>
    /// <param name="target">The staged list.</param>
    private static void ReadFreshProtoList(List<string> body, CodeWriter w, ProtobufField field, string target)
    {
        // A short run is cheaper through Add. CountConsecutive caps capacity at the collection
        // limit. Further occurrences still check the accumulated count in the ordinary loop.
        body.Add("if (" + target + " is null)");
        body.Add("{");
        body.Add("int count = message.CountConsecutive(tag);");
        body.Add(target + " = new " + ProtoContainerType(field) + "(count);");
        body.Add("if (count > 2)");
        body.Add("{");
        body.Add("var slots = " + w.A("LuminPackMarshal") + ".GetListSpan(" + target + ", count);");
        body.Add("for (int j = 0; j < slots.Length; j++)");
        body.Add("{");
        body.Add("if (j != 0 && message.ReadTag() != tag)");
        body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"Invalid Protobuf field run.\");");
        if (field.Kind is ProtobufKind.Struct or ProtobufKind.Message)
            body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref slots[j], false);");
        else
            body.Add("slots[j] = " + ReadProtoScalar(field.Kind, field.Type, "message") + ";");
        body.Add("}");
        body.Add("break;");
        body.Add("}");
        body.Add("}");
    }

    /// <summary>Retains each matching element and copies the prefix only on the first differing value.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="model">The containing message.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="index">The field index.</param>
    /// <param name="target">The staged list or array.</param>
    private static void RetainProtoElements(List<string> body, PayloadRenderModel model, CodeWriter w, int index, string target)
    {
        ProtobufField field = model.Protobuf[index];
        bool array = field.Cardinality == ProtobufCardinality.Array;
        string container = array ? field.Type + "[]" : ProtoContainerType(field);
        string tag = ProtoTag(field.Number, ProtoWire(field.Kind));
        string marshal = w.A("LuminPackMarshal");
        body.Add("if (" + target + " is null && !merge && (" + PreviousProtoMember(model, w, index) +
            ") is { " + (array ? "Length" : "Count") + ": > 0 } previous && previous.GetType() == typeof(" + container + "))");
        body.Add("{");
        body.Add(target + " = ReadRun(ref message, previous);");
        body.Add(target + (array ? "Count = " + target + ".Length;" :
            "Retained = global::System.Object.ReferenceEquals(" + target + ", previous);"));
        body.Add("break;");
        body.Add("}");
        body.Add("static " + container + " ReadRun(ref " + ProtoReader + " message, " + container + " previous)");
        body.Add("{");
        body.Add(container + "? result = null;");
        body.Add("var items = " + (array ? "previous" : marshal + ".GetListSpan(previous)") + ";");
        body.Add("int count = message.CountConsecutive(" + tag + ");");
        // The tag has already been consumed. A zero hint means either a missing value
        // or an exhausted limit. Neither permits returning the old collection.
        body.Add("if (count == 0) " + w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"Invalid Protobuf field run.\");");
        body.Add("for (int i = 0; i < count; i++)");
        body.Add("{");
        body.Add("if (i != 0 && message.ReadTag() != " + tag + ")");
        body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"Invalid Protobuf field run.\");");
        if (field.Kind == ProtobufKind.Message)
        {
            body.Add("var prior = i < items.Length ? items[i] : null;");
            body.Add(field.Type + "? candidate = prior;");
            body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref candidate, false, true);");
            body.Add("bool same = global::System.Object.ReferenceEquals(candidate, prior);");
        }
        else if (field.Kind == ProtobufKind.Struct)
        {
            body.Add("var child = message.ReadBlock();");
            body.Add("bool same = i < items.Length && " + ProtoOwner(field.Type) + "MatchesProtobuf(child, items[i]);");
        }
        else if (field.Kind is ProtobufKind.String or ProtobufKind.Bytes)
        {
            body.Add("var candidate = message.Read" + field.Kind + "(i < items.Length ? items[i] : null);");
            body.Add("bool same = i < items.Length && global::System.Object.ReferenceEquals(candidate, items[i]);");
        }
        else
        {
            body.Add("var candidate = " + ReadProtoScalar(field.Kind, field.Type, "message") + ";");
            body.Add("bool same = i < items.Length && " + SameProtoScalar(field.Kind, "items[i]", "candidate") + ";");
        }
        body.Add("if (result is null)");
        body.Add("{");
        body.Add("if (same && count == items.Length) continue;");
        body.Add("result = " + (array ? marshal + ".AllocateUninitializedArray<" + field.Type + ">(count);" :
            "new " + container + "(count);"));
        body.Add("if (i > 0)");
        body.Add("\t" + (array ? "global::System.Array.Copy(previous, result, i);" :
            "items.Slice(0, i).CopyTo(" + marshal + ".GetListSpan(result, i));"));
        body.Add("}");
        if (field.Kind == ProtobufKind.Struct)
        {
            body.Add(field.Type + " candidate = i < items.Length ? items[i] : default;");
            body.Add("if (!same) " + ProtoOwner(field.Type) + "ReadProtobuf(child, ref candidate, false);");
        }
        body.Add(array ? "result[i] = candidate!;" : "result.Add(candidate!);");
        body.Add("}");
        body.Add("return result ?? previous;");
        body.Add("}");
    }

    /// <summary>Compares each key and value in order under the default comparer, without mutating the old map.</summary>
    /// <param name="field">The map field's key and item types.</param>
    /// <returns>Checks that advance the outer reader only when the complete map matches.</returns>
    private static List<string> MatchProtoMapBody(ProtobufField field)
    {
        string key = field.KeyKind == ProtobufKind.String ? "entry.MatchesString(pair.Key)" :
            SameProtoScalar(field.KeyKind, "pair.Key", ReadProtoScalar(field.KeyKind, field.KeyType, "entry"));
        string missingKey = field.KeyKind == ProtobufKind.String ? "pair.Key is { Length: 0 }" : "pair.Key == default";
        string missingValue = field.Kind switch
        {
            ProtobufKind.String or ProtobufKind.Bytes => "pair.Value is { Length: 0 }",
            ProtobufKind.Message or ProtobufKind.Struct => "false",
            _ => SameProtoScalar(field.Kind, "pair.Value", "default"),
        };
        return new List<string>
        {
            "if (previous.GetType() != typeof(" + ProtoContainerType(field) + ") ||",
            "\t!global::System.Object.ReferenceEquals(previous.Comparer, global::System.Collections.Generic.EqualityComparer<" +
                field.KeyType + ">.Default)) return false;",
            "var scan = message;",
            "int matched = 0;",
            "foreach (var pair in previous)",
            "{",
            "if ((readFirstTag || matched != 0) && !scan.TryReadTag(" + ProtoTag(field.Number, 2) + ")) return false;",
            "var entry = scan.ReadBlock();",
            "if (!(entry.TryReadTag(" + ProtoTag(1, ProtoWire(field.KeyKind)) + ") ? " + key + " : " + missingKey + ")) return false;",
            "if (!(entry.TryReadTag(" + ProtoTag(2, ProtoWire(field.Kind)) + ") ? " +
                MatchProtoValue(field, "pair.Value", "entry") + " : " + missingValue + ") || !entry.End) return false;",
            // A duplicate key is legal even at the limit. Count it only after proving a distinct, matching key.
            "scan.CheckAppend(matched++);",
            "}",
            "message = scan;",
            "return true;",
        };
    }
}
