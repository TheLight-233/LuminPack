#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    private const string ProtoReader = "global::LuminPack.Core.LuminPackProtobufReader";

    /// <summary>Publishes the ordinary facade roots and separate bounded merge calls for embedded messages.</summary>
    /// <param name="model">The concrete Protobuf message.</param>
    /// <param name="w">The binary file writer.</param>
    /// <param name="writes">Whether the writer is reachable.</param>
    /// <param name="reads">Whether the reader is reachable.</param>
    private static void EmitProtobufRoots(PayloadRenderModel model, CodeWriter w, bool writes, bool reads)
    {
        string type = model.GlobalName + (model.IsStruct ? "" : "?");
        string write = "(scoped ref LuminPackWriter writer, " + (model.IsStruct ? "scoped in " : "") + type + " input)";
        string read = "(scoped ref LuminPackReader reader, scoped ref " + type + " value)";
        string inline = w.MethodImpl("AggressiveInlining");
        string constraint = "where TLuminProfile : struct, " + w.A("ILuminPackOptions");
        if (writes)
        {
            w.Suppressed = false;
            Method(w, new List<string> { "WriteProtobuf(ref writer, input);" }, "RootWrite", true, "<TLuminProfile>", constraint, write, inline);
            Method(w, new List<string> { "WriteProtobuf(ref writer, input);" }, "RootWriteUnion", true, "<TLuminProfile>", constraint, write, inline);
            Method(w, ProtobufWriteBody(model, w), "WriteProtobuf", false, "", "", write, null);
        }
        if (reads)
        {
            w.Suppressed = false;
            var limits = model.Limits ?? InputLimits.Unbounded;
            var body = new List<string>
            {
                "var bytes = reader.Buffer.Slice(reader.Position);",
                "global::LuminPack.Security.LuminPackInputPolicy.CheckInput(bytes.Length, " + VersionNumber(limits.Input) + ");",
                "var message = new " + ProtoReader + "(bytes, " + VersionNumber(limits.Collection) + ", " +
                    VersionNumber(limits.String) + ", " + VersionNumber(limits.Depth) + ");",
                "ReadProtobuf(message, ref value, false);",
                "reader.Advance(bytes.Length);",
            };
            Method(w, body, "RootRead", true, "<TLuminProfile>", constraint, read, inline);
            Method(w, new List<string> { "RootRead<TLuminProfile>(ref reader, ref value);" },
                "RootReadUnion", true, "<TLuminProfile>", constraint, read, inline);
            Method(w, ProtobufReadBody(model, w), "ReadProtobuf", false, "", "",
                "(" + ProtoReader + " message, scoped ref " + type + " value, bool merge)", null);
        }
        w.Suppressed = false;
    }

    /// <summary>Computes the constant tag spelling for a field and wire type.</summary>
    /// <param name="number">The validated field number.</param>
    /// <param name="wire">The three-bit wire type.</param>
    /// <returns>The unsigned tag literal.</returns>
    private static string ProtoTag(uint number, uint wire) => ((number << 3) | wire).ToString(CultureInfo.InvariantCulture) + "u";

    /// <summary>Maps a scalar encoding to its Protobuf wire type.</summary>
    /// <param name="kind">The selected encoding.</param>
    /// <returns>The low three bits of the key.</returns>
    private static uint ProtoWire(ProtobufKind kind) => kind switch
    {
        ProtobufKind.Double or ProtobufKind.Fixed64 => 1,
        ProtobufKind.String or ProtobufKind.Bytes or ProtobufKind.Message or ProtobufKind.Struct => 2,
        ProtobufKind.Float or ProtobufKind.Fixed32 => 5,
        _ => 0,
    };

    /// <summary>Names a nested message's generated owner using the same ambiguous-name scope as its declaration.</summary>
    /// <param name="type">The fully qualified CLR name.</param>
    /// <returns>The owner prefix.</returns>
    private static string ProtoOwner(string type) => "LuminRoots_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(type)) + ".";

    /// <summary>Identifies arrays and lists with a direct packed segment path on this target.</summary>
    /// <param name="model">The target framework and message contract.</param>
    /// <param name="field">The repeated scalar field.</param>
    /// <returns>Whether to emit a block path in addition to the portable loop.</returns>
    private static bool ProtoBlock(PayloadRenderModel model, ProtobufField field) =>
        field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List &&
        (ProtoWire(field.Kind) is 1 or 5
            ? model.Net8 || field.Cardinality == ProtobufCardinality.Array
            : model.Net8 && field.Kind is ProtobufKind.Int32 or ProtobufKind.UInt32 or ProtobufKind.SInt32);

    /// <summary>Identifies arrays that can read the first segment into their final storage.</summary>
    /// <param name="model">The target framework and message contract.</param>
    /// <param name="field">The explicit field contract.</param>
    /// <returns>Whether a deferred accumulator is needed for further occurrences.</returns>
    private static bool ProtoBlockArray(PayloadRenderModel model, ProtobufField field) =>
        field.Cardinality == ProtobufCardinality.Array && ProtoBlock(model, field);

    /// <summary>Emits direct scalar writes, repeated loops, and length-delimited child calls.</summary>
    /// <param name="model">The message contract.</param>
    /// <param name="w">The source writer.</param>
    /// <returns>The writer statements.</returns>
    private static List<string> ProtobufWriteBody(PayloadRenderModel model, CodeWriter w)
    {
        var body = new List<string>();
        if (model.Recursive || model.IsStruct && model.Protobuf.Any(field => field.Kind is ProtobufKind.Struct or ProtobufKind.Message))
        {
            body.Add(w.A("LuminPackExceptionHelper") + ".EnsureSufficientStack();");
            body.Add("writer.CheckBuffer();");
        }
        if (!model.IsStruct)
        {
            body.Add("if (input is null)");
            body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowArgumentNullException(nameof(input));");
        }
        body.Add("var value = input;");
        body.AddRange(model.WriteBefore);
        if (model.Members.Any(m => m.Mirrored))
            body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
        for (int i = 0; i < model.Members.Length; i++)
        {
            RenderMember member = model.Members[i];
            ProtobufField field = model.Protobuf[i];
            string item = "field" + VersionNumber(i);
            body.Add("var " + item + " = " + (member.Mirrored ? "local." : "value!.") + member.Name + ";");
            if (field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List or ProtobufCardinality.Map)
            {
                string count = field.Cardinality == ProtobufCardinality.Array ? ".Length" : ".Count";
                body.Add("if (" + item + " is not null && " + item + count + " != 0)");
                body.Add("{");
                if (field.Packed)
                    body.Add("writer.WriteProtobufVarint(" + ProtoTag(field.Number, 2) + ");");
                bool bulk = field.Packed && ProtoBlock(model, field);
                if (bulk)
                {
                    string span = field.Cardinality == ProtobufCardinality.List
                        ? w.A("LuminPackMarshal") + ".GetListSpan(" + item + ")" : item + ".AsSpan()";
                    if (ProtoWire(field.Kind) == 0)
                    {
                        if (field.Kind == ProtobufKind.UInt32)
                            span = "global::System.Runtime.InteropServices.MemoryMarshal.Cast<uint, int>(" + span + ")";
                        body.Add("if (!writer.TryWriteProtobufPacked32(" + span + ", " + (field.Kind == ProtobufKind.SInt32 ? "true" : "false") + "))");
                    }
                    else
                    {
                        body.Add("if (global::System.BitConverter.IsLittleEndian)");
                        body.Add("{");
                        body.Add("writer.WriteProtobufBytes(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(" + span + "));");
                        body.Add("}");
                        body.Add("else");
                    }
                    body.Add("{");
                }
                if (field.Packed)
                    body.Add("int packed = writer.BeginProtobufLength();");
                body.Add("foreach (var element in " + item + ")");
                body.Add("{");
                if (field.Kind is ProtobufKind.Message or ProtobufKind.String or ProtobufKind.Bytes)
                {
                    string element = field.Cardinality == ProtobufCardinality.Map ? "element.Value" : "element";
                    body.Add("if (" + element + " is null)");
                    body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowArgumentException(\"A Protobuf collection cannot contain null.\");");
                }
                if (field.Cardinality == ProtobufCardinality.Map)
                {
                    body.Add("writer.WriteProtobufVarint(" + ProtoTag(field.Number, 2) + ");");
                    body.Add("int entry = writer.BeginProtobufLength();");
                    WriteProtoValue(body, field.KeyKind, field.KeyType, "element.Key", 1);
                    WriteProtoValue(body, field.Kind, field.Type, "element.Value", 2);
                    body.Add("writer.EndProtobufLength(entry);");
                }
                else
                    WriteProtoValue(body, field.Kind, field.Type, "element", field.Packed ? 0 : field.Number);
                body.Add("}");
                if (field.Packed)
                    body.Add("writer.EndProtobufLength(packed);");
                if (bulk)
                    body.Add("}");
                body.Add("}");
                continue;
            }
            string condition = field.Cardinality switch
            {
                ProtobufCardinality.Nullable => item + ".HasValue",
                ProtobufCardinality.Optional => item + " is not null",
                _ => field.Kind switch
                {
                    ProtobufKind.String or ProtobufKind.Bytes => item + " is not null && " + item + ".Length != 0",
                    ProtobufKind.Message => item + " is not null",
                    ProtobufKind.Struct => null,
                    ProtobufKind.Bool => item,
                    ProtobufKind.Float => "global::System.BitConverter.SingleToInt32Bits(" + item + ") != 0",
                    ProtobufKind.Double => "global::System.BitConverter.DoubleToInt64Bits(" + item + ") != 0",
                    _ => item + " != 0",
                },
            };
            if (condition != null)
                body.Add("if (" + condition + ")");
            body.Add("{");
            WriteProtoValue(body, field.Kind, field.Type, field.Cardinality == ProtobufCardinality.Nullable ? item + ".Value" : item, field.Number);
            body.Add("}");
        }
        body.AddRange(model.WriteAfter);
        return body;
    }

    /// <summary>Writes an explicitly present value, including default values inside packed blocks and maps.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="kind">The encoding.</param>
    /// <param name="type">The fully qualified element type.</param>
    /// <param name="value">The captured value expression.</param>
    /// <param name="number">The field number, or zero inside a packed block.</param>
    private static void WriteProtoValue(List<string> body, ProtobufKind kind, string type, string value, uint number)
    {
        bool paired = number is > 0 and < 16 && ProtoWire(kind) == 0;
        if (number != 0 && !paired)
            body.Add("writer.WriteProtobufVarint(" + ProtoTag(number, ProtoWire(kind)) + ");");
        if (kind is ProtobufKind.Message or ProtobufKind.Struct)
        {
            body.Add("int child = writer.BeginProtobufLength();");
            body.Add(ProtoOwner(type) + "WriteProtobuf(ref writer, " + value + ");");
            body.Add("writer.EndProtobufLength(child);");
            return;
        }
        string varint = paired ? "Field(" + VersionNumber((int)number << 3) + ", " : "Varint(";
        string operation = kind switch
        {
            ProtobufKind.String => "String(" + value + ")",
            ProtobufKind.Bytes => "Bytes(" + value + ")",
            ProtobufKind.Float => "Fixed32(unchecked((uint)global::System.BitConverter.SingleToInt32Bits(" + value + ")))",
            ProtobufKind.Double => "Fixed64(unchecked((ulong)global::System.BitConverter.DoubleToInt64Bits(" + value + ")))",
            ProtobufKind.Fixed32 => "Fixed32(unchecked((uint)" + value + "))",
            ProtobufKind.Fixed64 => "Fixed64(unchecked((ulong)" + value + "))",
            ProtobufKind.Bool => varint + value + " ? 1u : 0u)",
            ProtobufKind.SInt32 => varint + "unchecked((uint)((" + value + " << 1) ^ (" + value + " >> 31))))",
            ProtobufKind.SInt64 => varint + "unchecked((ulong)((" + value + " << 1) ^ (" + value + " >> 63))))",
            _ => varint + "unchecked((ulong)" + value + "))",
        };
        body.Add("writer.WriteProtobuf" + operation + ";");
    }

    /// <summary>Stages one complete message before publishing its values through the standard construction path.</summary>
    /// <param name="model">The message contract.</param>
    /// <param name="w">The source writer.</param>
    /// <returns>The checked reader statements.</returns>
    private static List<string> ProtobufReadBody(PayloadRenderModel model, CodeWriter w)
    {
        var body = new List<string>();
        if (model.Recursive || model.IsStruct && model.Protobuf.Any(field => field.Kind is ProtobufKind.Struct or ProtobufKind.Message))
            body.Add(w.A("LuminPackExceptionHelper") + ".EnsureSufficientStack();");
        body.AddRange(model.ReadBefore);
        bool prepare = !model.IsStruct && model.ConstructorArguments == null && model.Rent == null &&
            Array.Exists(model.ReadBefore, IsInstanceCallback);
        if (prepare)
        {
            body.Add(model.GlobalName + "? freshReceiver = null;");
            body.Add("if (value is null)");
            body.Add("{");
            body.Add("freshReceiver = " + PayloadEmitter.ParameterlessConstruction(model) + ";");
            AppendInstanceCallbacks(body, model.ReadBefore, "freshReceiver");
            body.Add("}");
        }

        string[] temps = new string[model.Protobuf.Length];
        for (int i = 0; i < temps.Length; i++)
        {
            ProtobufField field = model.Protobuf[i];
            string type = field.Type;
            string initial = ProtoDefault(field.Kind);
            string name = "field" + VersionNumber(i);
            temps[i] = name;
            switch (field.Cardinality)
            {
                case ProtobufCardinality.Array:
                case ProtobufCardinality.List:
                    type = "global::System.Collections.Generic.List<" + type + ">";
                    initial = "new " + type + "()";
                    if (ProtoBlockArray(model, field))
                    {
                        body.Add(field.Type + "[]? " + name + "Block = null;");
                        type += "?";
                        initial = "null";
                        temps[i] = "(" + name + "?.ToArray() ?? " + name + "Block ?? global::System.Array.Empty<" + field.Type + ">())";
                    }
                    else if (field.Cardinality == ProtobufCardinality.Array)
                        temps[i] += ".ToArray()";
                    break;
                case ProtobufCardinality.Map:
                    type = "global::System.Collections.Generic.Dictionary<" + field.KeyType + ", " + type + ">";
                    initial = "new " + type + "()";
                    break;
                case ProtobufCardinality.Optional:
                case ProtobufCardinality.Nullable:
                    type += "?";
                    initial = "null";
                    break;
                default:
                    if (field.Kind == ProtobufKind.Message)
                        type += "?";
                    break;
            }
            body.Add(type + " " + name + " = " + initial + ";");
        }
        if (temps.Length > 0)
        {
            // Only a second occurrence of the same embedded message merges. A ref root replaces missing fields.
            body.Add(model.IsStruct ? "if (merge)" : "if (merge && value is not null)");
            body.Add("{");
            if (model.Members.Any(m => m.Mirrored))
                body.Add("ref var seed = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
            for (int i = 0; i < temps.Length; i++)
            {
                RenderMember member = model.Members[i];
                string source = (member.Mirrored ? "seed." : "value!.") + member.Name;
                string target = "field" + VersionNumber(i);
                if (ProtoBlockArray(model, model.Protobuf[i]))
                    body.Add(target + "Block = " + source + ";");
                else if (model.Protobuf[i].Cardinality == ProtobufCardinality.Array)
                    body.Add("if (" + source + " is not null) " + target + ".AddRange(" + source + ");");
                else if (model.Protobuf[i].Cardinality is ProtobufCardinality.Map or ProtobufCardinality.List ||
                    model.Protobuf[i].Cardinality == ProtobufCardinality.Singular && model.Protobuf[i].Kind is ProtobufKind.String or ProtobufKind.Bytes)
                    body.Add(target + " = " + source + " ?? " + target + ";");
                else
                    body.Add(target + " = " + source + "!;");
            }
            body.Add("}");
        }
        body.Add("while (!message.End)");
        body.Add("{");
        body.Add("uint tag = message.ReadTag();");
        body.Add("switch (tag)");
        body.Add("{");
        for (int i = 0; i < temps.Length; i++)
        {
            ProtobufField field = model.Protobuf[i];
            string target = "field" + VersionNumber(i);
            uint wire = ProtoWire(field.Kind);
            bool repeated = field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List;
            if (repeated && wire != 2)
            {
                body.Add("case " + ProtoTag(field.Number, 2) + ":");
                body.Add("{");
                bool array = field.Cardinality == ProtobufCardinality.Array;
                string first = array ? target + " is null && " + target + "Block is null" : target + ".Count == 0";
                if (wire is 1 or 5 && ProtoBlock(model, field))
                {
                    body.Add("if (global::System.BitConverter.IsLittleEndian && " + first + ")");
                    body.Add("{");
                    if (array)
                    {
                        string width = wire == 5 ? "4" : "8";
                        body.Add("var block = message.ReadPackedBytes(" + width + ");");
                        body.Add(target + "Block = new " + field.Type + "[block.Length / " + width + "];");
                        body.Add("block.CopyTo(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(" + target + "Block.AsSpan()));");
                    }
                    else
                        body.Add("message.ReadPackedFixedList(" + target + ");");
                    body.Add("break;");
                    body.Add("}");
                }
                body.Add("var packed = message.ReadBlock(true);");
                if (wire == 0 && ProtoBlock(model, field))
                {
                    string store = array ? "null, out " + target + "Block" : target + ", out _";
                    body.Add("if (" + first + " && packed.TryReadPacked32<" + field.Type + ">(" + store + ", " +
                        (field.Kind == ProtobufKind.SInt32 ? "true" : "false") + "))");
                    body.Add("\tbreak;");
                }
                if (ProtoBlockArray(model, field))
                    PrepareProtoSegments(body, field, target);
                body.Add("while (!packed.End)");
                body.Add("{");
                body.Add("message.CheckAppend(" + target + ".Count);");
                body.Add(target + ".Add(" + ReadProtoScalar(field.Kind, field.Type, "packed") + ");");
                body.Add("}");
                body.Add("break;");
                body.Add("}");
            }
            body.Add("case " + ProtoTag(field.Number, field.Cardinality == ProtobufCardinality.Map ? 2 : wire) + ":");
            body.Add("{");
            if (field.Cardinality == ProtobufCardinality.Map)
                ReadProtoMap(body, field, target);
            else if (repeated)
            {
                if (ProtoBlockArray(model, field))
                    PrepareProtoSegments(body, field, target);
                body.Add("message.CheckAppend(" + target + ".Count);");
                if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
                {
                    body.Add(field.Type + (field.Kind == ProtobufKind.Message ? "?" : "") + " element = default;");
                    body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref element, false);");
                    body.Add(target + ".Add(element!);");
                }
                else
                    body.Add(target + ".Add(" + ReadProtoScalar(field.Kind, field.Type, "message") + ");");
            }
            else if (field.Kind == ProtobufKind.Struct && field.Cardinality == ProtobufCardinality.Nullable)
            {
                body.Add("var child = " + target + ".GetValueOrDefault();");
                body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref child, " + target + ".HasValue);");
                body.Add(target + " = child;");
            }
            else if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
                body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref " + target + ", true);");
            else
                body.Add(target + " = " + ReadProtoScalar(field.Kind, field.Type, "message") + ";");
            body.Add("break;");
            body.Add("}");
        }
        body.Add("default: message.Skip(tag); break;");
        body.Add("}");
        body.Add("}");
        AddVersionPublication(model, body, temps, registered: false, prepareReceiver: prepare);
        foreach (string callback in model.ReadAfter)
            body.Add(CallbackReceiver(callback, model.IsStruct ? "value" : "completedInstance"));
        return body;
    }

    /// <summary>Promotes the first packed array to an accumulator only when another segment follows.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="field">The array contract.</param>
    /// <param name="target">The accumulator name.</param>
    private static void PrepareProtoSegments(List<string> body, ProtobufField field, string target) =>
        body.Add(target + " ??= new global::System.Collections.Generic.List<" + field.Type + ">(" +
            target + "Block ?? global::System.Array.Empty<" + field.Type + ">());");

    /// <summary>Reads a synthetic map entry and applies the last value for a duplicate key.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="field">The map's value and key contracts.</param>
    /// <param name="target">The staged dictionary.</param>
    private static void ReadProtoMap(List<string> body, ProtobufField field, string target)
    {
        body.Add("var entry = message.ReadBlock();");
        body.Add(field.KeyType + " key = " + ProtoDefault(field.KeyKind) + ";");
        body.Add(field.Type + (field.Kind == ProtobufKind.Message ? "?" : "") + " item = " + ProtoDefault(field.Kind) + ";");
        body.Add("while (!entry.End)");
        body.Add("{");
        body.Add("uint part = entry.ReadTag();");
        body.Add("if (part == " + ProtoTag(1, ProtoWire(field.KeyKind)) + ")");
        body.Add("\tkey = " + ReadProtoScalar(field.KeyKind, field.KeyType, "entry") + ";");
        body.Add("else if (part == " + ProtoTag(2, ProtoWire(field.Kind)) + ")");
        if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
            body.Add("\t" + ProtoOwner(field.Type) + "ReadProtobuf(entry.ReadBlock(), ref item, true);");
        else
            body.Add("\titem = " + ReadProtoScalar(field.Kind, field.Type, "entry") + ";");
        body.Add("else");
        body.Add("\tentry.Skip(part);");
        body.Add("}");
        body.Add("if (!" + target + ".ContainsKey(key))");
        body.Add("\tmessage.CheckAppend(" + target + ".Count);");
        if (field.Kind == ProtobufKind.Message)
        {
            body.Add("if (item is null)");
            body.Add("\t" + ProtoOwner(field.Type) + "ReadProtobuf(default, ref item, false);");
        }
        body.Add(target + "[key] = item!;");
    }

    /// <summary>Spells a proto3 implicit default for a fresh field.</summary>
    /// <param name="kind">The value type.</param>
    /// <returns>The initializer expression.</returns>
    private static string ProtoDefault(ProtobufKind kind) => kind switch
    {
        ProtobufKind.String => "string.Empty",
        ProtobufKind.Bytes => "global::System.Array.Empty<byte>()",
        _ => "default",
    };

    /// <summary>Decodes a scalar from a bounded message, packed block or map entry.</summary>
    /// <param name="kind">The field encoding.</param>
    /// <param name="type">The target type spelling.</param>
    /// <param name="reader">The containing reader variable.</param>
    /// <returns>The scalar expression.</returns>
    private static string ReadProtoScalar(ProtobufKind kind, string type, string reader) => kind switch
    {
        ProtobufKind.String => reader + ".ReadString()",
        ProtobufKind.Bytes => reader + ".ReadBytes()",
        ProtobufKind.Bool => reader + ".ReadVarint() != 0",
        ProtobufKind.Float => "global::System.BitConverter.Int32BitsToSingle(unchecked((int)" + reader + ".ReadFixed32()))",
        ProtobufKind.Double => "global::System.BitConverter.Int64BitsToDouble(unchecked((long)" + reader + ".ReadFixed64()))",
        ProtobufKind.Fixed32 => "unchecked((" + type + ")" + reader + ".ReadFixed32())",
        ProtobufKind.Fixed64 => "unchecked((" + type + ")" + reader + ".ReadFixed64())",
        ProtobufKind.SInt32 => reader + ".ReadZigZag32()",
        ProtobufKind.SInt64 => reader + ".ReadZigZag()",
        _ => "unchecked((" + type + ")" + reader + ".ReadVarint())",
    };
}
