using System;
using System.Linq;
using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
/// <summary>Preserves the existing framework scalar JSON representations.</summary>
internal static class FrameworkScalarBody
{
    private static readonly HashSet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "global::System.IntPtr",
        "global::System.UIntPtr",
        "global::System.Guid",
        "global::System.DateTime",
        "global::System.DateTimeOffset",
        "global::System.TimeSpan",
        "global::System.Half",
        "global::System.Int128",
        "global::System.UInt128",
        "global::System.DateOnly",
        "global::System.TimeOnly",
        "global::System.Index",
        "global::System.Range",
        "global::System.Text.Rune",
        "global::System.Numerics.Complex",
        "global::System.Numerics.Plane",
        "global::System.Numerics.Quaternion",
        "global::System.Numerics.Matrix3x2",
        "global::System.Numerics.Matrix4x4",
        "global::System.Numerics.Vector2",
        "global::System.Numerics.Vector3",
        "global::System.Numerics.Vector4",
        "global::System.Runtime.InteropServices.GCHandle",
    };
    /// <summary>Recognizes an established fixed framework scalar.</summary>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <returns>Whether the requested contract or capability is available.</returns>
    internal static bool Contains(string type) => Types.Contains(type);
    /// <summary>Emits a scalar body with the caller's compiled JSON profile.</summary>
    /// <param name = "writer">The source writer or operation writer.</param>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "write">Whether to emit the write operation.</param>
    /// <param name="quotedScalarReader">The quoted scalar types the referenced Core can read directly.</param>
    internal static void Emit(CodeWriter writer, FormatterModel model, bool write, QuotedScalarSupport quotedScalarReader = QuotedScalarSupport.None)
    {
        if (write)
            EmitWrite(model, writer);
        else
            EmitRead(model, writer, quotedScalarReader);
    }

    /// <summary>Matches fixed property names from their decoded token storage.</summary>
    /// <param name="data">The formatter's runtime capabilities.</param>
    /// <param name="writer">The output receiving generated statements.</param>
    /// <param name="first">The first ASCII property name.</param>
    /// <param name="second">The second ASCII property name.</param>
    private static void AppendPropertyChoice(FormatterModel data, CodeWriter writer, string first, string second)
    {
        if (data.Supports("CanReadJsonStringChoice"))
        {
            // The span conversion of a constant byte array is emitted as static data by Roslyn.
            string Bytes(string name) => "new byte[] { " + string.Join(", ", name.Select(character =>
                ((int)character).ToString(System.Globalization.CultureInfo.InvariantCulture))) + " }";
            writer.Line("int propertyChoice = reader.ReadStringChoice<TLuminProfile>(" + Bytes(first) + ", \"" + first + "\".AsSpan(), " +
                Bytes(second) + ", \"" + second + "\".AsSpan());");
            writer.Line("reader.CompleteValue();");
            return;
        }

        writer.Line("string propertyName = reader.Read<string, TLuminProfile>();");
        writer.Line("int propertyChoice = propertyName == \"" + first + "\" ? 1 : propertyName == \"" + second + "\" ? 2 : 0;");
    }

    /// <summary>Appends JSON writing statements for unmanaged values.</summary>
    /// <param name = "data">The metadata describing the serializable type.</param>
    /// <param name = "writer">The builder receiving generated source code.</param>
    private static void EmitWrite(FormatterModel data, CodeWriter writer)
    {
        switch (data.Type)
        {
            case "sbyte" or "global::System.SByte":
            case "byte" or "global::System.Byte":
            case "short" or "global::System.Int16":
            case "ushort" or "global::System.UInt16":
            case "int" or "global::System.Int32":
            case "uint" or "global::System.UInt32":
            case "long" or "global::System.Int64":
            case "ulong" or "global::System.UInt64":
            case "float" or "global::System.Single":
            case "double" or "global::System.Double":
            case "decimal" or "global::System.Decimal":
            case "char" or "global::System.Char":
            case "bool" or "global::System.Boolean":
            case "global::System.Guid":
            case "global::System.DateTime":
            case "global::System.DateTimeOffset":
            case "global::System.TimeSpan":
                writer.Line("writer.Write<TLuminProfile>(value);");
                break;
            case "nint" or "global::System.IntPtr":
                writer.Line("writer.Write<TLuminProfile>(value.ToInt64());");
                break;
            case "nuint" or "global::System.UIntPtr":
                writer.Line("writer.Write<TLuminProfile>(value.ToUInt64());");
                break;
            case "global::System.Index":
                writer.Line("writer.Write<TLuminProfile>(value.IsFromEnd ? ~value.Value : value.Value);");
                break;
            case "global::System.Range":
                writer.Line("var start = value.Start;");
                writer.Line("var end = value.End;");
                writer.Line("writer.WriteArrayStart<TLuminProfile>();");
                writer.Line("writer.Write<TLuminProfile>(start.IsFromEnd ? ~start.Value : start.Value);");
                writer.Line("writer.Write<TLuminProfile>(end.IsFromEnd ? ~end.Value : end.Value);");
                writer.Line("writer.WriteArrayEnd<TLuminProfile>();");
                break;
            // The referenced Core asset, not the consumer's framework symbols, selects these overloads.
            case "global::System.DateOnly":
            case "global::System.TimeOnly":
                writer.Line(data.FormattedJson ? "writer.Write<TLuminProfile>(value);" : "writer.Write<TLuminProfile>(value.ToString(\"O\"));");
                break;
            case "global::System.Int128":
            case "global::System.UInt128":
                writer.Line(data.FormattedJson ? "writer.Write<TLuminProfile>(value);" : "writer.Write<TLuminProfile>(value.ToString(global::System.Globalization.CultureInfo.InvariantCulture));");
                break;
            case "global::System.Half":
                writer.Line("writer.Write<TLuminProfile>((float)value);");
                break;
            case "global::System.Text.Rune":
                writer.Line("writer.Write<TLuminProfile>(value.Value);");
                break;
            case "global::System.Numerics.Complex":
                writer.Line("writer.WriteObjectStart<TLuminProfile>();");
                writer.Line("writer.WritePropertyName<TLuminProfile>(\"Real\");");
                writer.Line("writer.Write<TLuminProfile>(value.Real);");
                writer.Line("writer.WritePropertyName<TLuminProfile>(\"Imaginary\");");
                writer.Line("writer.Write<TLuminProfile>(value.Imaginary);");
                writer.Line("writer.WriteObjectEnd<TLuminProfile>();");
                break;
            case "global::System.Numerics.Plane":
                writer.Line("writer.WriteObjectStart<TLuminProfile>();");
                writer.Line("writer.WritePropertyName<TLuminProfile>(\"Normal\");");
                writer.Line("writer.WriteArrayStart<TLuminProfile>();");
                writer.Line("writer.Write<TLuminProfile>(value.Normal.X);");
                writer.Line("writer.Write<TLuminProfile>(value.Normal.Y);");
                writer.Line("writer.Write<TLuminProfile>(value.Normal.Z);");
                writer.Line("writer.WriteArrayEnd<TLuminProfile>();");
                writer.Line("writer.WritePropertyName<TLuminProfile>(\"D\");");
                writer.Line("writer.Write<TLuminProfile>(value.D);");
                writer.Line("writer.WriteObjectEnd<TLuminProfile>();");
                break;
            case "global::System.Numerics.Quaternion":
                AppendQuaternionWrite(writer);
                break;
            case "global::System.Numerics.Matrix3x2":
                AppendFloatArrayWrite(writer, "value.M11", "value.M12", "value.M21", "value.M22", "value.M31", "value.M32");
                break;
            case "global::System.Numerics.Matrix4x4":
                AppendFloatArrayWrite(writer, "value.M11", "value.M12", "value.M13", "value.M14", "value.M21", "value.M22", "value.M23", "value.M24", "value.M31", "value.M32", "value.M33", "value.M34", "value.M41", "value.M42", "value.M43", "value.M44");
                break;
            case "global::System.Numerics.Vector2":
                AppendFloatArrayWrite(writer, "value.X", "value.Y");
                break;
            case "global::System.Numerics.Vector3":
                AppendFloatArrayWrite(writer, "value.X", "value.Y", "value.Z");
                break;
            case "global::System.Numerics.Vector4":
                AppendFloatArrayWrite(writer, "value.X", "value.Y", "value.Z", "value.W");
                break;
            default:
                writer.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowNotSupportedException(\"No JSON formatter is available for " + data.Type + "\");");
                break;
        }
    }

    /// <summary>Appends JSON reading statements for unmanaged values.</summary>
    /// <param name = "data">The metadata describing the serializable type.</param>
    /// <param name = "writer">The builder receiving generated source code.</param>
    /// <param name="quotedScalarReader">The quoted scalar types the referenced Core can read directly.</param>
    private static void EmitRead(FormatterModel data, CodeWriter writer, QuotedScalarSupport quotedScalarReader)
    {
        string? primitive = data.Type switch
        {
            "sbyte" or "global::System.SByte" => "sbyte",
            "byte" or "global::System.Byte" => "byte",
            "short" or "global::System.Int16" => "short",
            "ushort" or "global::System.UInt16" => "ushort",
            "int" or "global::System.Int32" => "int",
            "uint" or "global::System.UInt32" => "uint",
            "long" or "global::System.Int64" => "long",
            "ulong" or "global::System.UInt64" => "ulong",
            "float" or "global::System.Single" => "float",
            "double" or "global::System.Double" => "double",
            "decimal" or "global::System.Decimal" => "decimal",
            "char" or "global::System.Char" => "char",
            _ => null
        };
        if (primitive is not null)
        {
            writer.Line("value = reader.Read<" + primitive + ", TLuminProfile>();");
            return;
        }

        switch (data.Type)
        {
            case "bool" or "global::System.Boolean":
                writer.Line("value = reader.Read<bool, global::LuminPack.Option.LuminPackDefaultOptions>();");
                break;
            case "nint" or "global::System.IntPtr":
                writer.Line("value = (global::System.IntPtr)reader.Read<long, TLuminProfile>();");
                break;
            case "nuint" or "global::System.UIntPtr":
                writer.Line("value = (global::System.UIntPtr)reader.Read<ulong, TLuminProfile>();");
                break;
            case "global::System.Guid":
            case "global::System.DateTime":
            case "global::System.DateTimeOffset":
            case "global::System.TimeSpan":
            case "global::System.TimeOnly":
            case "global::System.Int128":
            case "global::System.UInt128":
                writer.Line("value = " + QuotedScalarRead(data.Type, quotedScalarReader) + ";");
                break;
            case "global::System.Half":
                writer.Line(data.Supports("CanReadJsonHalf") ? "value = reader.ReadHalf<TLuminProfile>();" : "value = (global::System.Half)reader.Read<float, TLuminProfile>();");
                break;
            case "global::System.DateOnly":
                AppendDateOnlyRead(writer, data);
                break;
            case "global::System.Text.Rune":
                writer.Line("value = new global::System.Text.Rune(reader.Read<int, TLuminProfile>());");
                break;
            case "global::System.Index":
                writer.Line("int index = reader.Read<int, TLuminProfile>();");
                writer.Line("value = new global::System.Index(index < 0 ? ~index : index, index < 0);");
                break;
            case "global::System.Range":
                writer.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                writer.Line("int start = reader.Read<int, TLuminProfile>();");
                writer.Line("int end = reader.Read<int, TLuminProfile>();");
                writer.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
                writer.Line("value = new global::System.Range(new global::System.Index(start < 0 ? ~start : start, start < 0),");
                writer.Line("new global::System.Index(end < 0 ? ~end : end, end < 0));");
                break;
            case "global::System.Numerics.Complex":
                writer.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
                writer.Line("double real = 0, imaginary = 0;");
                writer.Line("while (reader.Read<TLuminProfile>() && reader.CurrentTokenType != global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.ObjectEnd)");
                writer.Line("{");
                writer.Line("if (reader.CurrentTokenType == global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.String)");
                writer.Line("{");
                AppendPropertyChoice(data, writer, "Real", "Imaginary");
                writer.Line("reader.Read<TLuminProfile>();");
                writer.Line("if (propertyChoice == 1) real = reader.Read<double, TLuminProfile>();");
                writer.Line("else if (propertyChoice == 2) imaginary = reader.Read<double, TLuminProfile>();");
                writer.Line("else reader.Skip<TLuminProfile>();");
                writer.Line("}");
                writer.Line("}");
                writer.Line("value = new global::System.Numerics.Complex(real, imaginary);");
                break;
            case "global::System.Numerics.Plane":
                writer.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
                writer.Line("global::System.Numerics.Vector3 normal = default;");
                writer.Line("float d = 0;");
                writer.Line("while (reader.Read<TLuminProfile>() && reader.CurrentTokenType != global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.ObjectEnd)");
                writer.Line("{");
                writer.Line("if (reader.CurrentTokenType == global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.String)");
                writer.Line("{");
                AppendPropertyChoice(data, writer, "Normal", "D");
                writer.Line("reader.Read<TLuminProfile>();");
                writer.Line("if (propertyChoice == 1)");
                writer.Line("{");
                writer.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                writer.Line("normal = new global::System.Numerics.Vector3(reader.ReadNextFloatValue<TLuminProfile>(), reader.ReadNextFloatValue<TLuminProfile>(), reader.ReadNextFloatValue<TLuminProfile>());");
                writer.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
                writer.Line("}");
                writer.Line("else if (propertyChoice == 2) d = reader.Read<float, TLuminProfile>();");
                writer.Line("else reader.Skip<TLuminProfile>();");
                writer.Line("}");
                writer.Line("}");
                writer.Line("value = new global::System.Numerics.Plane(normal, d);");
                break;
            case "global::System.Numerics.Quaternion":
                AppendQuaternionRead(writer);
                break;
            case "global::System.Numerics.Matrix3x2":
                AppendFloatArrayRead(writer, "global::System.Numerics.Matrix3x2", 6);
                break;
            case "global::System.Numerics.Matrix4x4":
                AppendFloatArrayRead(writer, "global::System.Numerics.Matrix4x4", 16);
                break;
            case "global::System.Numerics.Vector2":
                AppendFloatArrayRead(writer, "global::System.Numerics.Vector2", 2);
                break;
            case "global::System.Numerics.Vector3":
                AppendFloatArrayRead(writer, "global::System.Numerics.Vector3", 3);
                break;
            case "global::System.Numerics.Vector4":
                AppendFloatArrayRead(writer, "global::System.Numerics.Vector4", 4);
                break;
            default:
                writer.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowNotSupportedException(\"No JSON formatter is available for " + data.Type + "\");");
                break;
        }
    }

    /// <summary>Checks which scalar types use the shared quoted text reader.</summary>
    /// <param name="type">The emitted framework type.</param>
    /// <returns>Whether the type has a shared parser.</returns>
    internal static bool IsQuotedScalar(string type) => IsCommonQuotedScalar(type) ||
        type is "global::System.TimeOnly" or "global::System.Int128" or "global::System.UInt128";

    /// <summary>Recognizes quoted framework scalars present on portable targets.</summary>
    /// <param name="type">The emitted framework type.</param>
    /// <returns>Whether the common reader can parse the type.</returns>
    private static bool IsCommonQuotedScalar(string type) => type is
        "global::System.Guid" or "global::System.TimeSpan" or "global::System.DateTime" or "global::System.DateTimeOffset";

    /// <summary>Selects the shared parser or the original string parser for older runtime references.</summary>
    /// <param name="type">The framework type with equivalent string and span parsers.</param>
    /// <param name="support">The quoted scalar types the referenced Core can read directly.</param>
    /// <returns>The generated read expression.</returns>
    internal static string QuotedScalarRead(string type, QuotedScalarSupport support)
    {
        if (support == QuotedScalarSupport.All)
            return "reader.ReadQuotedScalar<" + type + ", TLuminProfile>()";
        if (support == QuotedScalarSupport.Common && IsCommonQuotedScalar(type))
            return "reader.ReadCommonQuotedScalar<" + type + ", TLuminProfile>()";
        string arguments = type switch
        {
            "global::System.DateTime" or "global::System.DateTimeOffset" => ", null, global::System.Globalization.DateTimeStyles.RoundtripKind",
            "global::System.Int128" or "global::System.UInt128" => ", global::System.Globalization.CultureInfo.InvariantCulture",
            _ => ""
        };
        return type + ".Parse(reader.Read<string, TLuminProfile>()!" + arguments + ")";
    }

    /// <summary>Dispatches a selected date through the profile's scalar operation.</summary>
    /// <param name="writer">The generated JSON statements.</param>
    /// <param name="data">The formatter's runtime capabilities.</param>
    private static void AppendDateOnlyRead(CodeWriter writer, FormatterModel data)
    {
        writer.Line("if (reader.CurrentTokenType != global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.String)");
        writer.Line("{");
        writer.Line("value = global::System.DateOnly.ParseExact(reader.Read<string, TLuminProfile>(), \"O\", global::System.Globalization.CultureInfo.InvariantCulture);");
        writer.Line("return;");
        writer.Line("}");
        if (data.FormattedJson)
            writer.Line("value = default(TLuminProfile).ReadJsonValue<ReadDateOnlyOperation<TLuminProfile>, global::System.DateOnly>(ref reader);");
        else
            AppendSelectedDateOnlyParse(writer, data.Supports("ParseRoundTripDate"), returnResult: false);
    }

    /// <summary>Parses the selected date directly from decoded token storage.</summary>
    /// <param name="writer">The generated support declarations.</param>
    /// <param name="sharedParser">Whether the referenced Core exposes the bounded date parser.</param>
    internal static void EmitDateOnlyReadOperation(CodeWriter writer, bool sharedParser)
    {
        writer.Line("private readonly struct ReadDateOnlyOperation<TLuminProfile> : global::LuminPack.Option.ILuminPackJsonReadOperation<global::System.DateOnly>");
        writer.Line("    where TLuminProfile : struct, global::LuminPack.Option.ILuminPackOptions");
        writer.Open();
        writer.Line("public global::System.DateOnly Read<TCodeUnit>(scoped ref global::LuminPack.Core.LuminPackJsonReader reader) where TCodeUnit : unmanaged");
        writer.Open();
        AppendSelectedDateOnlyParse(writer, sharedParser, returnResult: true);
        writer.Close();
        writer.Close();
    }

    /// <summary>Emits the existing invariant span parser for a selected date token.</summary>
    /// <param name="writer">The generated JSON statements.</param>
    /// <param name="sharedParser">Whether the referenced Core exposes the bounded date parser.</param>
    /// <param name="returnResult">Whether to return the value or assign the formatter's target.</param>
    private static void AppendSelectedDateOnlyParse(CodeWriter writer, bool sharedParser, bool returnResult)
    {
        const string parser = "global::LuminPack.Core.LuminPackJsonReader.ParseRoundTripDate";
        string result = returnResult ? "return " : "value = ";
        writer.Line("if (default(TLuminProfile).JsonByteCount(1) == sizeof(char))");
        writer.Line("{");
        writer.Line("var text = reader.ReadStringUtf16<TLuminProfile>();");
        writer.Line("reader.CompleteValue();");
        writer.Line(result + (sharedParser ? parser + "(text);" :
            "global::System.DateOnly.ParseExact(text, \"O\", global::System.Globalization.CultureInfo.InvariantCulture);"));
        if (!returnResult)
            writer.Line("return;");
        writer.Line("}");
        writer.Line("var utf8 = reader.ReadStringUtf8<TLuminProfile>();");
        writer.Line("reader.CompleteValue();");
        writer.Line("if (utf8.Length == 10 && (utf8[0] | utf8[1] | utf8[2] | utf8[3] | utf8[4] | utf8[5] | utf8[6] | utf8[7] | utf8[8] | utf8[9]) <= 127)");
        writer.Line("{");
        writer.Line("global::System.Span<char> characters = stackalloc char[10];");
        writer.Line("for (int i = 0; i < characters.Length; i++) characters[i] = (char)utf8[i];");
        writer.Line(result + (sharedParser ? parser + "(characters);" :
            "global::System.DateOnly.ParseExact(characters, \"O\", global::System.Globalization.CultureInfo.InvariantCulture);"));
        if (!returnResult)
            writer.Line("return;");
        writer.Line("}");
        writer.Line(result + "global::System.DateOnly.ParseExact(global::System.Text.Encoding.UTF8.GetString(utf8), \"O\", global::System.Globalization.CultureInfo.InvariantCulture);");
    }

    /// <summary>Appends JSON writing statements for unmanaged values.</summary>
    /// <param name = "writer">The builder receiving generated source code.</param>
    private static void AppendQuaternionWrite(CodeWriter writer)
    {
        writer.Line("writer.WriteObjectStart<TLuminProfile>();");
        writer.Line("writer.WritePropertyName<TLuminProfile>(\"X\");");
        writer.Line("writer.Write<TLuminProfile>(value.X);");
        writer.Line("writer.WritePropertyName<TLuminProfile>(\"Y\");");
        writer.Line("writer.Write<TLuminProfile>(value.Y);");
        writer.Line("writer.WritePropertyName<TLuminProfile>(\"Z\");");
        writer.Line("writer.Write<TLuminProfile>(value.Z);");
        writer.Line("writer.WritePropertyName<TLuminProfile>(\"W\");");
        writer.Line("writer.Write<TLuminProfile>(value.W);");
        writer.Line("writer.WriteObjectEnd<TLuminProfile>();");
    }

    /// <summary>Appends JSON writing statements for unmanaged values.</summary>
    /// <param name = "writer">The builder receiving generated source code.</param>
    /// <param name = "expressions">The expressions used by this operation.</param>
    private static void AppendFloatArrayWrite(CodeWriter writer, params string[] expressions)
    {
        writer.Line("writer.WriteArrayStart<TLuminProfile>();");
        foreach (string expression in expressions)
        {
            writer.Line("writer.Write<TLuminProfile>(" + expression + ");");
        }

        writer.Line("writer.WriteArrayEnd<TLuminProfile>();");
    }

    /// <summary>Appends JSON reading statements for unmanaged values.</summary>
    /// <param name = "writer">The builder receiving generated source code.</param>
    private static void AppendQuaternionRead(CodeWriter writer)
    {
        writer.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
        writer.Line("float x = 0, y = 0, z = 0, w = 0;");
        // Custom profiles decode names through their string operation, as the registered reader does.
        const string options = "global::LuminPack.Option.";
        string[] standardProfiles =
        {
            options + "LuminPackDefaultOptions", options + "LuminPackUtf8LengthOptions", options + "LuminPackUtf16LengthOptions",
            options + "LuminPackUtf8TokenOptions", options + "LuminPackUtf16TokenOptions",
            options + "LuminPackUtf8VarIntOptions", options + "LuminPackUtf16VarIntOptions",
            StrictLengthProfile("LuminPackUtf8LengthOptions"), StrictLengthProfile("LuminPackUtf16LengthOptions")
        };

        string StrictLengthProfile(string encoding) => options + "LuminPackOptions<" + options + encoding + ", " +
            options + "LuminPackGeneralFormat, " + options + "LuminPackDefaultDepth, " + options + "LuminPackStrictJson>";

        writer.Line("bool useSpanNames =");
        for (int i = 0; i < standardProfiles.Length; i++)
        {
            string profile = standardProfiles[i];
            writer.Line("    typeof(TLuminProfile) == typeof(" + profile + ") ||");
            writer.Line("    typeof(TLuminProfile) == typeof(" + options + "LuminPackFixedOptions<" + profile + ">)" +
                        (i + 1 == standardProfiles.Length ? ";" : " ||"));
        }

        writer.Line("while (reader.Read<TLuminProfile>() && reader.CurrentTokenType != global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.ObjectEnd)");
        writer.Line("{");
        writer.Line("if (reader.CurrentTokenType == global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.String)");
        writer.Line("{");
        writer.Line("char propertyName;");
        writer.Line("if (useSpanNames)");
        writer.Line("{");
        writer.Line("if (default(TLuminProfile).JsonByteCount(1) == 1)");
        writer.Line("{");
        writer.Line("var name = reader.ReadStringUtf8<TLuminProfile>();");
        writer.Line("propertyName = name.Length == 1 ? (char)name[0] : default(char);");
        writer.Line("}");
        writer.Line("else");
        writer.Line("{");
        writer.Line("var name = reader.ReadStringUtf16<TLuminProfile>();");
        writer.Line("propertyName = name.Length == 1 ? name[0] : default(char);");
        writer.Line("}");
        writer.Line("reader.CompleteValue();");
        writer.Line("}");
        writer.Line("else");
        writer.Line("{");
        writer.Line("string? name = reader.Read<string, TLuminProfile>();");
        writer.Line("propertyName = name is { Length: 1 } ? name[0] : default(char);");
        writer.Line("}");
        writer.Line("reader.Read<TLuminProfile>();");
        writer.Line("if (propertyName == 'X') x = reader.Read<float, TLuminProfile>();");
        writer.Line("else if (propertyName == 'Y') y = reader.Read<float, TLuminProfile>();");
        writer.Line("else if (propertyName == 'Z') z = reader.Read<float, TLuminProfile>();");
        writer.Line("else if (propertyName == 'W') w = reader.Read<float, TLuminProfile>();");
        writer.Line("else reader.Skip<TLuminProfile>();");
        writer.Line("}");
        writer.Line("}");
        writer.Line("value = new global::System.Numerics.Quaternion(x, y, z, w);");
    }

    /// <summary>Appends JSON reading statements for unmanaged values.</summary>
    /// <param name = "writer">The builder receiving generated source code.</param>
    /// <param name = "typeName">The C# type name to use in generated source.</param>
    /// <param name = "count">The number of entries involved in the operation.</param>
    private static void AppendFloatArrayRead(CodeWriter writer, string typeName, int count)
    {
        writer.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
        for (int i = 0; i < count; i++)
        {
            writer.Line("var v" + i + " = reader.ReadNextFloatValue<TLuminProfile>();");
        }

        writer.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
        writer.Line("value = new " + typeName + "(" + string.Join(", ", Enumerable.Range(0, count).Select(i => "v" + i)) + ");");
    }
}
