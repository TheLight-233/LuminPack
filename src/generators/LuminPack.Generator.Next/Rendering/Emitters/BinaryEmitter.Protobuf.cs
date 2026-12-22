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
            bool small = model.Net8 && model.IsStruct && model.Protobuf.Length is > 0 and <= 4 &&
                !model.HasCallbacks && model.Protobuf.All(field => field.CanReserve && ProtoWire(field.Kind) is 1 or 5);
            Method(w, ProtobufWriteBody(model, w), "WriteProtobuf", false, "", "", write, small ? inline : null);
        }
        if (reads)
        {
            w.Suppressed = false;
            EmitProtobufReader(model, w, read, constraint, inline);
            if (model.Net8)
            {
                for (int i = 0; i < model.Protobuf.Length; i++)
                {
                    ProtobufField field = model.Protobuf[i];
                    if (field.Cardinality == ProtobufCardinality.Map && field.CanMatch)
                        Method(w, MatchProtoMapBody(field), "MatchesMap" + VersionNumber(i), false, "", "",
                            "(ref " + ProtoReader + " message, " + ProtoContainerType(field) + " previous, bool readFirstTag)", null, "bool");
                }
                Method(w, MatchProtobufBody(model, w), "MatchesProtobuf", false, "", "",
                    "(" + ProtoReader + " message, " + type + " value)", null, "bool");
            }
            // An ordinary call may publish into value. A detached call borrows value only to compare
            // fields and must create a private receiver before publishing any changed members.
            string parameters = "(" + ProtoReader + " message, scoped ref " + type + " value, bool merge";
            if (model.Net8)
                Method(w, new List<string> { "ReadProtobuf(message, ref value, merge, false);" },
                    "ReadProtobuf", false, "", "", parameters + ")", inline);
            string signature = parameters + (model.Net8 ? ", bool detach)" : ")");
            if (model.ProtobufUnknown != null)
            {
                // A root or a repeated element owns one isolated block. A singular child may also
                // receive the parent cursor so adjacent blocks can share the same staged storage.
                Method(w, new List<string>
                {
                    ProtoReader + " parent = default;",
                    "ReadProtobuf(message, ref value, ref parent, 0u, merge" + (model.Net8 ? ", detach" : "") + ");",
                }, "ReadProtobuf", false, "", "", signature, inline);
                signature = "(" + ProtoReader + " message, scoped ref " + type + " value, scoped ref " + ProtoReader +
                    " parent, uint parentTag, bool merge" + (model.Net8 ? ", bool detach = false)" : ")");
                Method(w, CountProtobufUnknown(model), "CountUnknown", false, "", "",
                    "(" + ProtoReader + " scan, " + ProtoReader + " parent, uint parentTag)", w.MethodImpl("NoInlining"), "int");
            }
            Method(w, ProtobufReadBody(model, w), "ReadProtobuf", false, "", "", signature, null);
        }
        w.Suppressed = false;
    }

    /// <summary>Bounds a concrete or polymorphic message by the remaining input and the root limits.</summary>
    /// <param name="model">The declared message.</param>
    /// <param name="w">The generated file.</param>
    /// <param name="read">The reader parameters.</param>
    /// <param name="constraint">The profile constraint.</param>
    /// <param name="inline">The inline attribute.</param>
    private static void EmitProtobufReader(PayloadRenderModel model, CodeWriter w, string read, string constraint, string inline)
    {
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
        (ProtoWire(field.Kind) is 1 or 5 || field.Kind == ProtobufKind.Bool
            ? model.Net8 || field.Cardinality == ProtobufCardinality.Array
            : model.Net8 && field.Kind is ProtobufKind.Int32 or ProtobufKind.UInt32 or ProtobufKind.SInt32);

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
        CaptureProtoGroups(body, model, w, compare: false);
        for (int i = 0; i < model.Members.Length; i++)
        {
            int end = i;
            int bound = 0;
            while (model.Net8 && end < model.Members.Length && model.Protobuf[end].CanReserve)
            {
                int width = ProtoScalarBound(model.Protobuf[end]);
                if (width == 0)
                    break;
                bound = checked(bound + width);
                end++;
            }
            if (end - i < 2)
            {
                WriteField(i, false);
                continue;
            }
            // Only scalar loads and stores occur between the proof and the cursor publication.
            // A short window follows the ordinary exact-width path, including growth and errors.
            body.Add("if (global::System.BitConverter.IsLittleEndian && writer.RecordRoom() >= " + VersionNumber(bound) +
                " && writer.Position >= 0)");
            body.Add("{");
            body.Add("ref byte cursor = ref writer.Cursor;");
            for (int j = i; j < end; j++)
                WriteField(j, true);
            body.Add("writer.CommitRecords(ref cursor);");
            body.Add("}");
            string slow = "WriteScalarRun" + VersionNumber(i);
            body.Add("else");
            body.Add("\t" + slow + "(ref writer, value!);");
            body.Add(w.MethodImpl("NoInlining"));
            body.Add("static void " + slow + "(scoped ref LuminPackWriter writer, " + model.GlobalName + " value)");
            body.Add("{");
            if (Array.FindIndex(model.Members, i, end - i, member => member.Mirrored) >= 0)
                body.Add("ref var local = ref " + w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!);");
            for (int j = i; j < end; j++)
                WriteField(j, false);
            body.Add("}");
            i = end - 1;
        }
        if (model.ProtobufUnknown != null)
            body.Add("writer.WriteProtobufUnknownFields(value!." + model.ProtobufUnknown + ");");
        body.AddRange(model.WriteAfter);
        return body;

        void WriteField(int i, bool reserved)
        {
            RenderMember member = model.Members[i];
            ProtobufField field = model.Protobuf[i];
            string item = "field" + VersionNumber(i);
            if (field.Group == null)
                body.Add("var " + item + " = " + (member.Mirrored ? "local." : "value!.") + member.Name + ";");
            if (field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List or ProtobufCardinality.Map)
            {
                WriteProtoCollection(body, w, model, field, item);
                return;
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
            string data = field.Cardinality == ProtobufCardinality.Nullable ? item + ".Value" : item;
            if (field.Cardinality == ProtobufCardinality.Inline)
                body.Add(ProtoOwner(field.Type) + "WriteProtobuf(ref writer, " + data + ");");
            else if (reserved)
                StoreProtoScalar(body, w, field, data);
            else
                WriteProtoValue(body, field.Kind, field.Type, data, field.Number, field.OneOf);
            body.Add("}");
        }
    }

    /// <summary>Encodes the leading bytes of a multi-byte key at generation time.</summary>
    /// <param name="field">The numbered field contract.</param>
    /// <param name="prefix">The leading continuation bytes as a little-endian word.</param>
    /// <param name="last">The final key byte to combine with the scalar.</param>
    /// <returns>The number of key bytes preceding the final byte.</returns>
    private static int ProtoTagPrefix(ProtobufField field, out uint prefix, out uint last)
    {
        last = (field.Number << 3) | ProtoWire(field.Kind);
        prefix = 0;
        int count = 0;
        while (last >= 128)
        {
            prefix |= (128u | (last & 127u)) << (8 * count++);
            last >>= 7;
        }
        return count;
    }

    /// <summary>Bounds the complete scalar record, including every byte of its key.</summary>
    /// <param name="field">A scalar field eligible for a shared reservation.</param>
    /// <returns>The maximum key and value width in bytes, or zero for an unsupported encoding.</returns>
    private static int ProtoScalarBound(ProtobufField field)
    {
        int width = field.Kind switch
        {
            ProtobufKind.Bool => 1,
            ProtobufKind.Fixed32 or ProtobufKind.Float => 4,
            ProtobufKind.Fixed64 or ProtobufKind.Double => 8,
            ProtobufKind.UInt32 or ProtobufKind.SInt32 => 5,
            // Negative int32 and enum values are sign-extended to ten bytes.
            ProtobufKind.Int32 or ProtobufKind.Int64 or ProtobufKind.UInt64 or ProtobufKind.SInt64 or ProtobufKind.Enum => 10,
            _ => 0,
        };
        return width == 0 ? 0 : ProtoTagPrefix(field, out _, out _) + 1 + width;
    }

    /// <summary>Writes one present scalar inside a reserved little-endian run.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="field">The checked scalar contract.</param>
    /// <param name="value">The captured value expression.</param>
    private static void StoreProtoScalar(List<string> body, CodeWriter w, ProtobufField field, string value)
    {
        int count = ProtoTagPrefix(field, out uint prefix, out uint last);
        string owner = w.A("LuminPackWriter");
        string write = "cursor = ref " + owner + ".WriteReserved(ref cursor, ";
        if (count == 4)
            body.Add(write + prefix.ToString(CultureInfo.InvariantCulture) + "u);");
        else
        {
            if (count >= 2)
                body.Add(write + "(ushort)" + VersionNumber((int)(prefix & 65535)) + ");");
            if ((count & 1) != 0)
                body.Add(write + "(byte)" + VersionNumber((int)(prefix >> (8 * (count - 1)))) + ");");
        }
        string tag = VersionNumber((int)last);
        if (ProtoWire(field.Kind) is 1 or 5)
        {
            body.Add(write + "(byte)" + tag + ");");
            body.Add(write + value + ");");
        }
        else
            body.Add("cursor = ref " + owner + ".StoreProtobufField(ref cursor, " + tag + ", " +
                ProtoVarintBits(field.Kind, value) + ");");
    }

    /// <summary>Applies the same scalar conversion in reserved runs and individually checked writes.</summary>
    /// <param name="kind">The integer or Boolean encoding.</param>
    /// <param name="value">The captured member expression.</param>
    /// <returns>An expression for the unsigned wire bits.</returns>
    private static string ProtoVarintBits(ProtobufKind kind, string value) => kind switch
    {
        ProtobufKind.Bool => value + " ? 1u : 0u",
        ProtobufKind.SInt32 => "unchecked((uint)((" + value + " << 1) ^ (" + value + " >> 31)))",
        ProtobufKind.SInt64 => "unchecked((ulong)((" + value + " << 1) ^ (" + value + " >> 63)))",
        _ => "unchecked((ulong)" + value + ")",
    };

    /// <summary>Uses checked collection storage when elements cannot call user code during iteration.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="model">The target framework and message contract.</param>
    /// <param name="field">The repeated field contract.</param>
    /// <param name="item">The captured collection.</param>
    private static void WriteProtoCollection(List<string> body, CodeWriter w, PayloadRenderModel model,
        ProtobufField field, string item)
    {
        string count = field.Cardinality == ProtobufCardinality.Array ? ".Length" : ".Count";
        body.Add("if (" + item + " is not null && " + item + count + " != 0)");
        body.Add("{");
        bool scalar = field.Kind is not (ProtobufKind.Message or ProtobufKind.Struct);
        if (field.Cardinality == ProtobufCardinality.Map)
        {
            if (scalar)
            {
                body.Add("int count = " + item + ".Count;");
                body.Add("if (" + w.A("LuminPackMarshal") + ".TryGetDenseDictionaryView(" + item + ", out var view) &&");
                body.Add("\tview._count == count && view._freeCount == 0 && view._entries is { } entries && entries.Length >= count)");
                body.Add("{");
                body.Add("int version = view._version;");
                body.Add("ref var first = ref " + w.A("LuminPackMarshal") + ".GetNotNullArrayReference(entries);");
                body.Add("for (int i = 0; i < count; i++)");
                body.Add("{");
                body.Add("ref var element = ref " + w.A("Unsafe") + ".Add(ref first, i);");
                WriteProtoEntry(body, w, field);
                body.Add("}");
                body.Add("if (view._version != version || view._count != count || view._freeCount != 0)");
                body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowCollectionModifiedDuringSerialization();");
                body.Add("}");
                body.Add("else");
                body.Add("\tWriteSparse(ref writer, " + item + ");");
                body.Add(w.MethodImpl("NoInlining"));
                body.Add("static void WriteSparse(ref " + w.A("LuminPackWriter") + " writer, global::System.Collections.Generic.Dictionary<" +
                    field.KeyType + ", " + field.Type + "> source)");
                body.Add("{");
            }
            body.Add("foreach (var element in " + (scalar ? "source" : item) + ")");
            body.Add("{");
            WriteProtoEntry(body, w, field);
            body.Add("}");
            if (scalar)
                body.Add("}");
            body.Add("}");
            return;
        }

        bool listSpan = model.Net8 && (scalar || field.OneOf != null && field.CanMatch) && field.Cardinality == ProtobufCardinality.List;
        if (listSpan)
            body.Add("var elements = " + w.A("LuminPackMarshal") + ".GetListSpan(" + item + ");");
        bool fixedWidth = ProtoWire(field.Kind) is 1 or 5;
        bool taggedBlock = field.Packed && fixedWidth && field.Number < 16;
        if (field.Packed && !taggedBlock)
            body.Add("writer.WriteProtobufVarint(" + ProtoTag(field.Number, 2) + ");");
        bool bulk = fixedWidth || field.Packed && (field.Kind == ProtobufKind.Bool || ProtoBlock(model, field));
        if (bulk)
        {
            bool probeList = !model.Net8 && field.Cardinality == ProtobufCardinality.List;
            string span = listSpan || probeList ? "elements" : item + ".AsSpan()";
            string probe = probeList ? w.A("LuminPackMarshal") + ".TryGetListSpan(" + item + ", out var elements)" : "";
            if (field.Kind == ProtobufKind.Bool)
                body.Add("if (" + (probeList ? "!" + probe + " || " : "") + "!writer.TryWriteProtobufBooleans(" + span + "))");
            else if (ProtoWire(field.Kind) == 0)
            {
                string typeArgument = field.TypedPacked ? "<" + field.Type + ">" : "";
                if (!field.TypedPacked && field.Kind == ProtobufKind.UInt32)
                    span = "global::System.Runtime.InteropServices.MemoryMarshal.Cast<uint, int>(" + span + ")";
                body.Add("if (!writer.TryWriteProtobufPacked32" + typeArgument + "(" + span + ", " +
                    (field.Kind == ProtobufKind.SInt32 ? "true" : "false") + "))");
            }
            else
            {
                body.Add("if (global::System.BitConverter.IsLittleEndian" + (probeList ? " && " + probe : "") + ")");
                body.Add("{");
                if (!field.Packed)
                {
                    string key = ProtoTag(field.Number, ProtoWire(field.Kind));
                    body.Add("writer.WriteProtobufExpanded<" + field.Type + ">(" + key + ", " + span + ");");
                }
                else
                {
                    string tag = taggedBlock ? VersionNumber((int)(field.Number << 3) | 2) + ", " : "";
                    body.Add("writer.WriteProtobufBytes(" + tag + "global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(" + span + "));");
                }
                body.Add("}");
                body.Add("else");
            }
            body.Add("{");
        }
        if (taggedBlock)
            body.Add("writer.WriteProtobufVarint(" + ProtoTag(field.Number, 2) + ");");
        if (field.Packed)
            body.Add("int packed = writer.BeginProtobufLength();");
        body.Add("foreach (var element in " + (listSpan ? "elements" : item) + ")");
        body.Add("{");
        CheckProtoElement(body, w, field, "element");
        WriteProtoValue(body, field.Kind, field.Type, "element", field.Packed ? 0 : field.Number, field.OneOf);
        body.Add("}");
        if (field.Packed)
            body.Add("writer.EndProtobufLength(packed);");
        if (bulk)
            body.Add("}");
        body.Add("}");
    }

    /// <summary>Rejects null elements before emitting any part of an element.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="field">The repeated field contract.</param>
    /// <param name="value">The element expression.</param>
    private static void CheckProtoElement(List<string> body, CodeWriter w, ProtobufField field, string value)
    {
        if (field.OneOf == null && field.Kind is ProtobufKind.Message or ProtobufKind.String or ProtobufKind.Bytes)
        {
            body.Add("if (" + value + " is null)");
            body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowArgumentException(\"A Protobuf collection cannot contain null.\");");
        }
    }

    /// <summary>Emits the synthetic entry message shared by dense and enumerated map writes.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="field">The map contract.</param>
    private static void WriteProtoEntry(List<string> body, CodeWriter w, ProtobufField field)
    {
        CheckProtoElement(body, w, field, "element.Value");
        BeginProtoMessage(body, field.Number, "entry");
        WriteProtoValue(body, field.KeyKind, field.KeyType, "element.Key", 1);
        WriteProtoValue(body, field.Kind, field.Type, "element.Value", 2);
        body.Add("writer.EndProtobufLength(entry);");
    }

    /// <summary>Reserves a nested length together with its key when the key fits a byte.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="number">The field number of the message or map.</param>
    /// <param name="local">The generated length offset variable.</param>
    private static void BeginProtoMessage(List<string> body, uint number, string local)
    {
        if (number >= 16)
            body.Add("writer.WriteProtobufVarint(" + ProtoTag(number, 2) + ");");
        string tag = number is > 0 and < 16 ? VersionNumber((int)(number << 3) | 2) : "";
        body.Add("int " + local + " = writer.BeginProtobufLength(" + tag + ");");
    }

    /// <summary>Writes an explicitly present value, including default values inside packed blocks and maps.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="kind">The encoding.</param>
    /// <param name="type">The fully qualified element type.</param>
    /// <param name="value">The captured value expression.</param>
    /// <param name="number">The field number, or zero inside a packed block.</param>
    /// <param name="oneOf">The available branch tags when the field wraps a oneof.</param>
    private static void WriteProtoValue(List<string> body, ProtobufKind kind, string type, string value, uint number, uint[] oneOf = null)
    {
        if (number is > 0 and < 16 && oneOf is { Length: > 0 } && oneOf.All(tag => tag < 16))
        {
            body.Add(ProtoOwner(type) + "WriteWrappedProtobuf(ref writer, " + VersionNumber((int)(number << 3) | 2) + ", " + value + ");");
            return;
        }
        if (kind is ProtobufKind.Message or ProtobufKind.Struct)
        {
            BeginProtoMessage(body, number, "child");
            body.Add(ProtoOwner(type) + "WriteProtobuf(ref writer, " + value + ");");
            body.Add("writer.EndProtobufLength(child);");
            return;
        }
        uint wire = ProtoWire(kind);
        bool paired = number is > 0 and < 16;
        if (number != 0 && !paired)
            body.Add("writer.WriteProtobufVarint(" + ProtoTag(number, wire) + ");");
        string tag = paired ? VersionNumber((int)((number << 3) | wire)) + ", " : "";
        string varint = paired ? "Field(" + tag : "Varint(";
        string operation = kind switch
        {
            ProtobufKind.String => "String(" + tag + value + ")",
            ProtobufKind.Bytes => "Bytes(" + tag + value + ")",
            ProtobufKind.Float => "Fixed32(" + tag + "unchecked((uint)global::System.BitConverter.SingleToInt32Bits(" + value + ")))",
            ProtobufKind.Double => "Fixed64(" + tag + "unchecked((ulong)global::System.BitConverter.DoubleToInt64Bits(" + value + ")))",
            ProtobufKind.Fixed32 => "Fixed32(" + tag + "unchecked((uint)" + value + "))",
            ProtobufKind.Fixed64 => "Fixed64(" + tag + "unchecked((ulong)" + value + "))",
            _ => varint + ProtoVarintBits(kind, value) + ")",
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
        if (model.Net8 && !model.IsStruct && !ProtoStagedComparison(model))
            body.Add("if (detach && !merge && MatchesProtobuf(message, value)) return;");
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

        // The first occurrence may borrow a previous child. A later occurrence must merge the staged
        // child, which can still share mutable descendants with the original receiver.
        if (model.Net8 && model.Protobuf.Any(f => f.SeedStruct || f.CanMatch && f.Kind == ProtobufKind.Message &&
            f.Cardinality is ProtobufCardinality.Singular or ProtobufCardinality.Inline))
            body.Add("bool borrowChildren = merge ? detach : " + (model.IsStruct ? "true" : "value is not null") + ";");
        // Keep one discriminator per group. Only a message that is still active may merge a later segment.
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in model.Protobuf)
            if (field.Group != null && !groups.ContainsKey(field.Group))
            {
                string selected = "choice" + VersionNumber(groups.Count);
                groups.Add(field.Group, selected);
                body.Add("int " + selected + " = -1;");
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
                    type += "[]?";
                    initial = "null";
                    body.Add("int " + name + "Count = 0;");
                    temps[i] = "(" + name + " ?? global::System.Array.Empty<" + field.Type + ">())";
                    break;
                case ProtobufCardinality.List:
                case ProtobufCardinality.Map:
                    type = ProtoContainerType(field) + "?";
                    initial = "null";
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
            if (model.Net8 && TrackProtoStorage(field))
                body.Add("bool " + name + "Retained = false;");
            if (model.Net8 && field.SeedStruct && field.Cardinality == ProtobufCardinality.Singular)
                body.Add("bool " + name + "Seen = false;");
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
                ProtobufField field = model.Protobuf[i];
                if (model.Net8 && TrackProtoStorage(field))
                    body.Add(target + "Retained = detach;");
                if (field.Cardinality == ProtobufCardinality.Array)
                {
                    body.Add(target + " = " + source + ";");
                    body.Add(target + "Count = " + target + "?.Length ?? 0;");
                }
                else if (field.Cardinality is ProtobufCardinality.Map or ProtobufCardinality.List ||
                    field.Cardinality == ProtobufCardinality.Singular && field.Kind is ProtobufKind.String or ProtobufKind.Bytes)
                    body.Add(target + " = " + source + " ?? " + target + ";");
                else
                    body.Add(target + " = " + source + "!;");
                if (field.Group != null)
                    body.Add("if (" + target + " is not null) " + groups[field.Group] + " = " + VersionNumber(i) + ";");
            }
            body.Add("}");
        }
        if (model.ProtobufUnknown != null)
            body.Add("var unknown = new global::LuminPack.LuminPackProtobufUnknownFields.Builder(" +
                (model.IsStruct ? "" : "value is null ? default : ") + "value!." + model.ProtobufUnknown + ", merge);");
        body.Add(model.ProtobufUnknown == null ? "while (!message.End)" :
            "while (!message.End || message.NextSegment(ref parent, parentTag))");
        body.Add("{");
        if (model.ProtobufUnknown != null)
            body.Add("var beforeTag = message;");
        body.Add("uint tag = message.ReadTag();");
        body.Add("switch (tag)");
        body.Add("{");
        for (int i = 0; i < temps.Length; i++)
        {
            ProtobufField field = model.Protobuf[i];
            string target = "field" + VersionNumber(i);
            if (field.Cardinality == ProtobufCardinality.Inline)
            {
                string seed = !model.Net8 ? "" : field.CanMatch
                    ? ", merge ? null : " + PreviousProtoMember(model, w, i) + ", borrowChildren"
                    : ", null, false";
                foreach (uint number in field.OneOf)
                    ReadOneOfArm(body, field.Type, number, target, seed);
                continue;
            }
            uint wire = ProtoWire(field.Kind);
            bool repeated = field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List;
            if (repeated && wire != 2)
                ReadProtoPacked(body, w, model, i, target, wire);
            body.Add("case " + ProtoTag(field.Number, field.Cardinality == ProtobufCardinality.Map ? 2 : wire) + ":");
            body.Add("{");
            string siblings = field.MergeSegments ? "ref message, tag, " : "";
            if (field.Group != null)
            {
                string selected = groups[field.Group];
                if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
                    body.Add("if (" + selected + " != " + VersionNumber(i) + ") " + target + " = null;");
                body.Add(selected + " = " + VersionNumber(i) + ";");
            }
            if (field.Cardinality == ProtobufCardinality.Map)
            {
                if (model.Net8 && field.CanMatch)
                {
                    body.Add("if (" + target + " is null && !merge && (" + PreviousProtoMember(model, w, i) +
                        ") is { Count: > 0 } previous && MatchesMap" + VersionNumber(i) + "(ref message, previous, false))");
                    body.Add("{");
                    body.Add(target + " = previous;");
                    body.Add(target + "Retained = true;");
                    body.Add("break;");
                    body.Add("}");
                    DetachProtoCollection(body, field, target);
                }
                ReadProtoMap(body, w, model, field, target);
            }
            else if (repeated)
            {
                bool retain = model.Net8 && field.CanMatch && !field.Packed;
                if (retain)
                    RetainProtoElements(body, model, w, i, target);
                if (field.Cardinality == ProtobufCardinality.Array)
                    PrepareProtoArray(body, field, target, wire);
                else
                {
                    if (model.Net8 && TrackProtoStorage(field))
                        DetachProtoCollection(body, field, target);
                    if (retain && wire == 2)
                        ReadFreshProtoList(body, w, field, target);
                    else
                        body.Add(target + " ??= new " + ProtoContainerType(field) + "(message.CountConsecutive(tag));");
                    body.Add("message.CheckAppend(" + target + ".Count);");
                }
                string element = ReadProtoScalar(field.Kind, field.Type, "message");
                if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
                {
                    body.Add(field.Type + (field.Kind == ProtobufKind.Message ? "?" : "") + " element = default;");
                    body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref element, false);");
                    element = "element!";
                }
                body.Add(ProtoAppend(field, target, element));
            }
            else if (model.Net8 && (field.SeedStruct || field.CanMatch && field.Kind == ProtobufKind.Message))
            {
                bool nullable = field.Cardinality == ProtobufCardinality.Nullable;
                string absent = field.Kind == ProtobufKind.Message || nullable ? target + " is null" : "!" + target + "Seen";
                body.Add("bool prior = borrowChildren && !merge && " + absent + ";");
                body.Add("if (prior) " + target + " = " + PreviousProtoMember(model, w, i, knownReceiver: true) + ";");
                if (nullable)
                    body.Add("var child = " + target + ".GetValueOrDefault();");
                else if (field.SeedStruct)
                    body.Add(target + "Seen = true;");
                body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref " +
                    (nullable ? "child" : target) + ", " + siblings + "!prior, borrowChildren);");
                if (nullable)
                    body.Add(target + " = child;");
            }
            else if (field.Kind == ProtobufKind.Struct && field.Cardinality == ProtobufCardinality.Nullable)
            {
                body.Add("var child = " + target + ".GetValueOrDefault();");
                body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref child, " + siblings + target + ".HasValue" +
                    (model.Net8 && field.CanMatch ? ", merge && detach" : "") + ");");
                body.Add(target + " = child;");
            }
            else if (field.Kind is ProtobufKind.Message or ProtobufKind.Struct)
                body.Add(ProtoOwner(field.Type) + "ReadProtobuf(message.ReadBlock(), ref " + target + ", " + siblings + "true" +
                    (model.Net8 && field.CanMatch ? ", merge && detach" : "") + ");");
            else if (field.Kind is ProtobufKind.String or ProtobufKind.Bytes)
                body.Add(target + " = message.Read" + field.Kind + "(" + PreviousProtoMember(model, w, i) + ");");
            else
                body.Add(target + " = " + ReadProtoScalar(field.Kind, field.Type, "message") + ";");
            body.Add("break;");
            body.Add("}");
        }
        if (model.ProtobufUnknown == null)
            body.Add("default: message.Skip(tag); break;");
        else
        {
            body.Add("default:");
            body.Add("{");
            body.Add("if (unknown.NeedsSize) unknown.SetSize(CountUnknown(beforeTag, parent, parentTag));");
            body.Add("beforeTag.ReadUnknown(ref unknown);");
            body.Add("message = beforeTag;");
            body.Add("break;");
            body.Add("}");
        }
        body.Add("}");
        body.Add("}");
        for (int i = 0; i < temps.Length; i++)
        {
            ProtobufField field = model.Protobuf[i];
            string target = "field" + VersionNumber(i);
            if (field.Group != null)
                body.Add("if (" + groups[field.Group] + " != " + VersionNumber(i) + ") " + target + " = null;");
            if (field.Cardinality == ProtobufCardinality.Array)
            {
                // Never publish an unfilled tail if the input changed during a child callback.
                body.Add("if (" + target + " is not null && " + target + "Count != " + target + ".Length)");
                body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"Incomplete Protobuf array.\");");
            }
            else if (field.Cardinality is ProtobufCardinality.List or ProtobufCardinality.Map)
            {
                string existing = "empty" + VersionNumber(i);
                string comparer = field.Cardinality == ProtobufCardinality.Map
                    ? " && global::System.Object.ReferenceEquals(" + existing + ".Comparer, global::System.Collections.Generic.EqualityComparer<" + field.KeyType + ">.Default)"
                    : "";
                body.Add(target + " ??= (" + PreviousProtoMember(model, w, i) + ") is { Count: 0 } " + existing +
                    comparer + " ? " + existing + " : new " + ProtoContainerType(field) + "();");
            }
        }
        if (model.ProtobufUnknown != null)
            body.Add("var retainedFields = unknown.Complete();");
        if (ProtoStagedComparison(model))
            CompareStagedProtobuf(body, model, w);
        if (model.Net8 && !model.IsStruct)
            body.Add("if (detach) value = null;");
        AddVersionPublication(model, body, temps, registered: false, prepareReceiver: prepare);
        if (model.ProtobufUnknown != null)
            body.Add("value!." + model.ProtobufUnknown + " = retainedFields;");
        foreach (string callback in model.ReadAfter)
            body.Add(CallbackReceiver(callback, model.IsStruct ? "value" : "completedInstance"));
        return body;
    }

    /// <summary>Sizes the unknown suffix on a private cursor only when an unknown tag occurs.</summary>
    /// <param name="model">The enclosing schema, including flattened oneof numbers.</param>
    /// <returns>The checked size scan for the remaining segments.</returns>
    private static List<string> CountProtobufUnknown(PayloadRenderModel model)
    {
        var body = new List<string>();
        body.Add("int count = 0;");
        body.Add("while (!scan.End || scan.NextSegment(ref parent, parentTag))");
        body.Add("{");
        body.Add("int start = scan.RemainingLength;");
        body.Add("uint key = scan.ReadTag();");
        body.Add("scan.Skip(key);");
        if (model.Protobuf.Length != 0)
        {
            body.Add("switch (key)");
            body.Add("{");
            foreach (ProtobufField field in model.Protobuf)
            {
                if (field.Cardinality == ProtobufCardinality.Inline)
                {
                    foreach (uint number in field.OneOf)
                        body.Add("case " + ProtoTag(number, 2) + ":");
                    continue;
                }
                uint wire = field.Cardinality == ProtobufCardinality.Map ? 2 : ProtoWire(field.Kind);
                body.Add("case " + ProtoTag(field.Number, wire) + ":");
                if (wire != 2 && field.Cardinality is ProtobufCardinality.Array or ProtobufCardinality.List)
                    body.Add("case " + ProtoTag(field.Number, 2) + ":");
            }
            body.Add("\tcontinue;");
            body.Add("}");
        }
        body.Add("count += start - scan.RemainingLength;");
        body.Add("}");
        body.Add("return count;");
        return body;
    }

    /// <summary>Reads prior storage through the same auto-property mirror as the writer.</summary>
    /// <param name="model">The message contract.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="index">The field's declaration index.</param>
    /// <param name="knownReceiver">Whether an enclosing guard already proved the receiver exists.</param>
    /// <returns>The previous field, or null for a missing receiver.</returns>
    private static string PreviousProtoMember(PayloadRenderModel model, CodeWriter w, int index, bool knownReceiver = false)
    {
        RenderMember member = model.Members[index];
        string source = member.Mirrored
            ? w.A("LuminPackMarshal") + ".As<" + model.GlobalName + ", " + model.Mirror + ">(ref value!)."
            : "value!.";
        return (model.IsStruct || knownReceiver ? "" : "value is null ? null : ") + source + member.Name;
    }

    /// <summary>Names a concrete mutable accumulator.</summary>
    /// <param name="field">The repeated or map contract.</param>
    /// <returns>The fully qualified generic type.</returns>
    private static string ProtoContainerType(ProtobufField field) => "global::System.Collections.Generic." +
        (field.Cardinality == ProtobufCardinality.List ? "List<" : "Dictionary<" + field.KeyType + ", ") + field.Type + ">";

    /// <summary>Allocates an expanded array on the first field or when another segment follows.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="field">The array contract.</param>
    /// <param name="target">The staged field.</param>
    /// <param name="wire">The unpacked wire type.</param>
    private static void PrepareProtoArray(List<string> body, ProtobufField field, string target, uint wire)
    {
        body.Add("if (" + target + " is null || " + target + "Count == " + target + ".Length)");
        body.Add("\t" + target + " = message.GrowRepeatedArray<" + field.Type + ">(" + target + ", tag, " + VersionNumber((int)wire) + ");");
    }

    /// <summary>Stores one decoded value in its staged array or list.</summary>
    /// <param name="field">The repeated contract.</param>
    /// <param name="target">The staged field.</param>
    /// <param name="value">The decoded element.</param>
    /// <returns>The append statement.</returns>
    private static string ProtoAppend(ProtobufField field, string target, string value) =>
        field.Cardinality == ProtobufCardinality.Array ? target + "[" + target + "Count++] = " + value + ";" :
            target + ".Add(" + value + ");";

    /// <summary>Stages an append to retained collection storage without modifying a published instance.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="field">The repeated or map contract.</param>
    /// <param name="target">The staged collection.</param>
    private static void DetachProtoCollection(List<string> body, ProtobufField field, string target)
    {
        body.Add("if (" + target + "Retained && " + target + " is not null)");
        body.Add("{");
        body.Add(target + " = new " + ProtoContainerType(field) + "(" + target + "!);");
        body.Add(target + "Retained = false;");
        body.Add("}");
    }

    /// <summary>Decodes a packed segment directly into its final array or pre-sized list.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="model">The message contract.</param>
    /// <param name="index">The repeated field's declaration index.</param>
    /// <param name="target">The staged field.</param>
    /// <param name="wire">The unpacked wire type.</param>
    private static void ReadProtoPacked(List<string> body, CodeWriter w, PayloadRenderModel model,
        int index, string target, uint wire)
    {
        ProtobufField field = model.Protobuf[index];
        body.Add("case " + ProtoTag(field.Number, 2) + ":");
        body.Add("{");
        bool array = field.Cardinality == ProtobufCardinality.Array;
        if (array || model.Net8)
        {
            string span = array ? "previous" : w.A("LuminPackMarshal") + ".GetListSpan(previous)";
            body.Add("if (" + target + " is null && !merge && (" + PreviousProtoMember(model, w, index) + ") is { } previous &&");
            body.Add("\tmessage.TryRetainPacked<" + field.Type + ">(" + span + ", " + (wire == 0 ? "false" : "true") + ", " +
                (field.Kind == ProtobufKind.SInt32 || field.Kind == ProtobufKind.SInt64 ? "true" : "false") + "))");
            body.Add("{");
            body.Add(target + " = previous;");
            body.Add(target + (array ? "Count = previous.Length;" : "Retained = true;"));
            body.Add("break;");
            body.Add("}");
            if (!array)
                DetachProtoCollection(body, field, target);
        }
        if (!array)
            body.Add(target + " ??= new " + ProtoContainerType(field) + "();");
        string first = array ? target + " is null" : target + ".Count == 0";
        if (wire is 1 or 5 && ProtoBlock(model, field))
        {
            body.Add("if (global::System.BitConverter.IsLittleEndian && " + first + ")");
            body.Add("{");
            if (array)
            {
                body.Add(target + " = message.ReadPackedFixedArray<" + field.Type + ">();");
                body.Add(target + "Count = " + target + ".Length;");
            }
            else
                body.Add("message.ReadPackedFixedList(" + target + ");");
            body.Add("break;");
            body.Add("}");
        }
        if (array)
        {
            body.Add("if (" + target + " is not null && " + target + "Count == " + target + ".Length)");
            body.Add("\t" + target + " = message.GrowRepeatedArray(" + target + ", tag, " + VersionNumber((int)wire) + ");");
        }
        body.Add("var packed = message.ReadBlock(true);");
        body.Add("if (packed.End) break;");
        if (wire == 0 && ProtoBlock(model, field))
        {
            string store = array ? "null, out " + target : target + ", out _";
            string operation = field.Kind == ProtobufKind.Bool ? "TryReadPackedBooleans(" + store + ")" :
                "TryReadPacked32<" + field.Type + ">(" + store + ", " + (field.Kind == ProtobufKind.SInt32 ? "true" : "false") + ")";
            body.Add("if (" + first + " && packed." + operation + ")");
            body.Add("{");
            if (array)
                body.Add(target + "Count = " + target + "!.Length;");
            body.Add("break;");
            body.Add("}");
        }
        string count = "packed.CountPackedElements(" + (wire == 0 ? "0" : wire == 5 ? "4" : "8") + ")";
        if (array)
            body.Add(target + " ??= " + w.A("LuminPackMarshal") + ".AllocateUninitializedArray<" + field.Type + ">(" + count + ");");
        else
        {
            body.Add("if (" + target + ".Capacity == 0)");
            body.Add("\t" + target + ".Capacity = " + count + ";");
        }
        body.Add("while (!packed.End)");
        body.Add("{");
        if (!array)
            body.Add("message.CheckAppend(" + target + ".Count);");
        body.Add(ProtoAppend(field, target, ReadProtoScalar(field.Kind, field.Type, "packed")));
        body.Add("}");
        body.Add("break;");
        body.Add("}");
    }

    /// <summary>Populates fresh dictionary storage for the first run, then appends through the indexer.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="model">The target framework and message contract.</param>
    /// <param name="field">The map's value and key contracts.</param>
    /// <param name="target">The staged dictionary.</param>
    private static void ReadProtoMap(List<string> body, CodeWriter w, PayloadRenderModel model, ProtobufField field, string target)
    {
        // As with JSON, cap speculative capacity because every key in a long run could be the same.
        body.Add("if (" + target + " is null)");
        body.Add("{");
        body.Add("int count = message.CountConsecutive(tag, 1536);");
        body.Add(target + " = new " + ProtoContainerType(field) + "(count);");
        if (model.Net8 && field.Kind is not (ProtobufKind.Message or ProtobufKind.Struct))
        {
            body.Add("if (count > 1 && " + w.A("LuminPackMarshal") + ".TryGetDenseDictionaryView(" + target + ", out var view) &&");
            body.Add("\tview._entries is { } entries && entries.Length >= count)");
            body.Add("{");
            body.Add("ref var first = ref " + w.A("LuminPackMarshal") + ".GetNotNullArrayReference(entries);");
            body.Add("for (int i = 0; i < count; i++)");
            body.Add("{");
            body.Add("if (i != 0 && message.ReadTag() != tag)");
            body.Add("\t" + w.A("LuminPackExceptionHelper") + ".ThrowInvalidDataException(\"Invalid Protobuf map run.\");");
            ReadProtoMapEntry(body, field);
            body.Add("ref var slot = ref " + w.A("Unsafe") + ".Add(ref first, i);");
            body.Add("slot.Key = key;");
            body.Add("slot.Value = item;");
            body.Add("}");
            body.Add("if (!" + w.A("LuminPackMarshal") + ".TryRebuildFreshDictionaryBuckets(view, count))");
            body.Add("{");
            // Buckets can be partial on collision or duplicate. Count is still zero. An indexer
            // insertion can only write at or before its source slot, so later pairs stay intact.
            body.Add("view._buckets.AsSpan().Clear();");
            body.Add("for (int i = 0; i < count; i++)");
            body.Add("\t" + target + "[entries[i].Key] = entries[i].Value!;");
            body.Add("entries.AsSpan(" + target + ".Count, count - " + target + ".Count).Clear();");
            body.Add("}");
            body.Add("break;");
            body.Add("}");
        }
        body.Add("}");
        body.Add("{");
        ReadProtoMapEntry(body, field);
        body.Add("message.CheckMapAppend(" + target + ", key);");
        if (field.Kind == ProtobufKind.Message)
        {
            body.Add("if (item is null)");
            body.Add("\t" + ProtoOwner(field.Type) + "ReadProtobuf(default, ref item, false);");
        }
        body.Add(target + "[key] = item!;");
        body.Add("}");
    }

    /// <summary>Decodes one entry, including omitted keys and values, in its bounded message.</summary>
    /// <param name="body">The receiving statements.</param>
    /// <param name="field">The map's value and key contracts.</param>
    private static void ReadProtoMapEntry(List<string> body, ProtobufField field)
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
