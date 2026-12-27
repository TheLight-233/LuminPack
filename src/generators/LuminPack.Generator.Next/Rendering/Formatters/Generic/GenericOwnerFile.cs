using System;
using System.Linq;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the standalone owners of the closed generic framework types: key and value pairs, nullable values, lazy
/// values and tuples whose arguments are raw scalars or strings.</summary>
/// <remarks>The binary members mirror the legacy emitters. A key and value pair stores its key then its value; a nullable value and
/// a lazy value store a memberless object header (or the null object header) followed by the value; a reference tuple stores an
/// object header carrying its item count, and a value tuple stores its items in order, each through the raw scalar store or the
/// profile's string store. The JSON forms use the shared element owners.</remarks>
internal static class GenericOwnerFile
{
    /// <summary>Renders the owner of a closed generic identity.</summary>
    /// <param name="identity">The normalized identity.</param>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source, or an empty string when the identity is not supported.</returns>
    internal static string Render(string identity, SharedFormatterSet set, GeneratedOperations operations)
    {
        if (!GenericIdentity.TryParse(identity, out string definition, out string[] args))
            return string.Empty;
        string declared = "global::" + identity;
        string shortName = ReadableTypeName.Of(identity);
        string extension = set.Extension!;
        switch (definition)
        {
            case GenericIdentity.KeyValuePair:
                return SpecialOwnerFile.Render(set, operations, shortName, declared, false,
                    (w, c) => PairWrite(w, c, args), (w, c) => PairRead(w, c, args, declared),
                    (w, c) => PairJsonWrite(w, c, args, extension), (w, c) => PairJsonRead(w, c, args, declared, extension));
            case GenericIdentity.Nullable:
                return SpecialOwnerFile.Render(set, operations, shortName, declared, false,
                    (w, c) => w.Line("writer.WriteNullable<" + args[0] + ">(value);"),
                    (w, c) => ValueRead(w, c, args[0], "value = item;", "value = null;", nullable: true),
                    (w, c) => ValueJsonWrite(w, c, args[0], "!value.HasValue", "value.Value", extension, false),
                    (w, c) => ValueJsonRead(w, c, args[0], "value = null;", "value = item;", "value.GetValueOrDefault()", extension));
            case GenericIdentity.Lazy:
                return SpecialOwnerFile.Render(set, operations, shortName, declared, true,
                    (w, c) => ValueWrite(w, c, args[0], "value is not null", "value.Value"),
                    (w, c) => ValueRead(w, c, args[0], "value = new " + declared + "(item);", "value = null;"),
                    (w, c) => ValueJsonWrite(w, c, args[0], "value is null", "value.Value", extension, true),
                    (w, c) => LazyJsonRead(w, c, args[0], declared, extension));
            case GenericIdentity.Grouping:
            case GenericIdentity.Lookup:
                return GroupingOwnerFile.Render(definition, args, declared, shortName, set, operations);
            case GenericIdentity.Memory:
            case GenericIdentity.ReadOnlyMemory:
            case GenericIdentity.ArraySegment:
            case GenericIdentity.ReadOnlySequence:
                return MemoryOwnerFile.Render(definition, args[0], declared, shortName, set, operations);
            default:
                return SpecialOwnerFile.Render(set, operations, shortName, declared, definition == GenericIdentity.Tuple,
                    (w, c) => TupleWrite(w, c, args, definition == GenericIdentity.Tuple),
                    (w, c) => TupleRead(w, c, args, declared, definition == GenericIdentity.Tuple),
                    (w, c) => TupleJsonWrite(w, c, args, definition == GenericIdentity.Tuple, extension),
                    (w, c) => TupleJsonRead(w, c, args, declared, definition == GenericIdentity.Tuple, extension));
        }
    }

    /// <summary>Handles owner for <c>GenericOwnerFile</c>.</summary>
    /// <param name="extension">The generated extension container name.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <returns>The resulting text.</returns>
    internal static string Owner(string extension, string type) => "global::LuminPack." + GeneratedNames.Owner(extension, type);

    // Writes one item through the raw scalar store or the profile's string store.
    /// <summary>Writes item.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="local">The local supplied to <c>WriteItem</c>.</param>
    internal static void WriteItem(CodeWriter w, SpecialOwnerContext c, string type, string local)
    {
        if (type == "string")
            w.Line("writer.Write<" + c.Profile + ">(" + local + ");");
        else
        {
            w.Line("writer.CheckBuffer();");
            w.Line("writer.Write(in " + local + ");");
        }
    }

    // Reads one item into an assignable local.
    /// <summary>Reads item.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="local">The local supplied to <c>ReadItem</c>.</param>
    internal static void ReadItem(CodeWriter w, SpecialOwnerContext c, string type, string local)
    {
        if (type == "string")
            w.Line("reader.Read<" + c.Profile + ">(ref " + local + ");");
        else
            w.Line("reader.Read(ref global::System.Runtime.CompilerServices.Unsafe.As<" + type + ", byte>(ref " + local + "), global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + type + ">());");
    }

    /// <summary>Handles declare for <c>GenericOwnerFile</c>.</summary>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="local">The local supplied to <c>Declare</c>.</param>
    /// <returns>The resulting text.</returns>
    internal static string Declare(string type, string local) =>
        type == "string" ? "string? " + local + " = null;" : type + " " + local + " = default;";

    /// <summary>Emits a mutable reference to the value storage of a modern .NET nullable.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="type">The nullable's underlying value type.</param>
    /// <param name="destination">The destination nullable storage.</param>
    internal static void NullablePayload(CodeWriter w, string type, string destination) =>
        w.Line("ref " + type + " payload = ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in " +
            "global::System.Nullable.GetValueRefOrDefaultRef(in " + destination + "));");

    /// <summary>Publishes the validated payload through the runtime's leading nullable presence field.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="type">The nullable's underlying value type.</param>
    /// <param name="destination">The nullable storage with its payload already populated.</param>
    internal static void PublishNullable(CodeWriter w, string type, string destination) =>
        w.Line("global::System.Runtime.CompilerServices.Unsafe.As<global::System.Nullable<" + type +
            ">, bool>(ref " + destination + ") = true;");

    /// <summary>Handles pair write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    private static void PairWrite(CodeWriter w, SpecialOwnerContext c, string[] args)
    {
        w.Line(args[0] + " key = value.Key;");
        WriteItem(w, c, args[0], "key");
        w.Line(args[1] + " itemValue = value.Value;");
        WriteItem(w, c, args[1], "itemValue");
    }

    /// <summary>Handles pair read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="declared">The declared supplied to <c>PairRead</c>.</param>
    private static void PairRead(CodeWriter w, SpecialOwnerContext c, string[] args, string declared)
    {
        w.Line(Declare(args[0], "key"));
        w.Line(Declare(args[1], "itemValue"));
        ReadItem(w, c, args[0], "key");
        ReadItem(w, c, args[1], "itemValue");
        w.Line("value = new " + declared + "(key" + (args[0] == "string" ? "!" : "") + ", itemValue" + (args[1] == "string" ? "!" : "") + ");");
    }

    /// <summary>Handles pair JSON write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void PairJsonWrite(CodeWriter w, SpecialOwnerContext c, string[] args, string extension)
    {
        w.Line("writer.WriteObjectStart<TLuminProfile>();");
        w.Line("writer.WritePropertyName<TLuminProfile>(\"Key\");");
        w.Line(args[0] + " key = value.Key;");
        w.Line(Owner(extension, args[0]) + ".Write<TLuminProfile>(ref writer, key);");
        w.Line("writer.SetFirstElement(false);");
        w.Line("writer.WritePropertyName<TLuminProfile>(\"Value\");");
        w.Line(args[1] + " itemValue = value.Value;");
        w.Line(Owner(extension, args[1]) + ".Write<TLuminProfile>(ref writer, itemValue);");
        w.Line("writer.WriteObjectEnd<TLuminProfile>();");
    }

    /// <summary>Handles pair JSON read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="declared">The declared supplied to <c>PairJsonRead</c>.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void PairJsonRead(CodeWriter w, SpecialOwnerContext c, string[] args, string declared, string extension)
    {
        w.Line(Declare(args[0], "key"));
        w.Line(Declare(args[1], "itemValue"));
        JsonNamedFields.Read(w, c.JsonReader, new[] { "Key", "Value" }, i =>
            w.Line(Owner(extension, args[i]) + ".Read<TLuminProfile>(ref reader, ref " + (i == 0 ? "key" : "itemValue") + ");"), ordered: c.NamedJsonFields);
        w.Line("value = new " + declared + "(key" + (args[0] == "string" ? "!" : "") + ", itemValue" + (args[1] == "string" ? "!" : "") + ");");
    }

    // A nullable or lazy value: the null object header, or a memberless object header and the value.
    /// <summary>Handles value write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="present">The present supplied to <c>ValueWrite</c>.</param>
    /// <param name="access">The access supplied to <c>ValueWrite</c>.</param>
    private static void ValueWrite(CodeWriter w, SpecialOwnerContext c, string type, string present, string access)
    {
        w.Line("if (!(" + present + "))");
        w.Open();
        w.Line("writer.WriteNullObjectHeader();");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line("writer.WriteObjectHeader(0);");
        w.Line(type + " item = " + access + ";");
        WriteItem(w, c, type, "item");
    }

    /// <summary>Handles value read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="assign">The assign supplied to <c>ValueRead</c>.</param>
    /// <param name="none">The none supplied to <c>ValueRead</c>.</param>
    /// <param name="nullable">Whether the payload can populate an existing nullable storage slot on modern .NET.</param>
    private static void ValueRead(CodeWriter w, SpecialOwnerContext c, string type, string assign, string none, bool nullable = false)
    {
        w.Line("if (!reader.TryReadObjectHead())");
        w.Open();
        w.Line(none);
        w.Line("return;");
        w.Close();
        w.Blank();
        if (nullable)
        {
            w.Line("value = reader.Read<" + type + ">();");
            return;
        }
        w.Line(Declare(type, "item"));
        ReadItem(w, c, type, "item");
        w.Line(type == "string" ? assign.Replace("(item)", "(item!)").Replace("= item;", "= item!;") : assign);
    }

    /// <summary>Handles value JSON write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="absent">The absent supplied to <c>ValueJsonWrite</c>.</param>
    /// <param name="access">The access supplied to <c>ValueJsonWrite</c>.</param>
    /// <param name="extension">The generated extension container name.</param>
    /// <param name="lazy">Whether to enable lazy for this operation.</param>
    private static void ValueJsonWrite(CodeWriter w, SpecialOwnerContext c, string type, string absent, string access, string extension,
        bool lazy)
    {
        w.Line("if (" + absent + ")");
        w.Open();
        w.Line("writer.WriteNull<" + c.Profile + ">();");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line(type + " item = " + access + ";");
        if (lazy && type == "string")
            WriteLazyNull(w, "item");
        w.Line(Owner(extension, type) + ".Write<" + c.Profile + ">(ref writer, item);");
    }

    /// <summary>Distinguishes a null scalar payload from a missing Lazy instance.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="item">The captured payload.</param>
    internal static void WriteLazyNull(CodeWriter w, string item)
    {
        w.Line("if ((object?)" + item + " is null)");
        w.Open();
        w.Line("writer.WriteObjectStart<TLuminProfile>();");
        w.Line("writer.WritePropertyName<TLuminProfile>(\"Value\");");
        w.Line("writer.WriteNull<TLuminProfile>();");
        w.Line("writer.WriteObjectEnd<TLuminProfile>();");
        w.Line("return;");
        w.Close();
    }

    /// <summary>Handles value JSON read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="none">The none supplied to <c>ValueJsonRead</c>.</param>
    /// <param name="assign">The assign supplied to <c>ValueJsonRead</c>.</param>
    /// <param name="seed">The deterministic seed for constructing the fixture data.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void ValueJsonRead(CodeWriter w, SpecialOwnerContext c, string type, string none, string assign, string seed,
        string extension)
    {
        w.Line("if (reader.IsNull())");
        w.Open();
        w.Line(none);
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line(type + " item = " + seed + ";");
        w.Line(Owner(extension, type) + ".Read<" + c.Profile + ">(ref reader, ref item);");
        w.Line(assign);
    }

    /// <summary>Handles lazy JSON read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="declared">The declared supplied to <c>LazyJsonRead</c>.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void LazyJsonRead(CodeWriter w, SpecialOwnerContext c, string type, string declared, string extension)
    {
        w.Line("if (reader.IsNull())");
        w.Open();
        w.Line("value = null;");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line(Declare(type, "item"));
        ReadLazyScalar(w, c.JsonReader, () => w.Line(Owner(extension, type) + ".Read<TLuminProfile>(ref reader, ref item);"));
        w.Line("value = new " + declared + "(" + (type == "string" ? "item!" : "item") + ");");
    }

    /// <summary>Reads a scalar directly, reserving the object form for a present null.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="read">The scalar read.</param>
    internal static void ReadLazyScalar(CodeWriter w, string reader, Action read)
    {
        w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectStart)");
        w.Open();
        JsonNamedFields.Read(w, reader, new[] { "Value" }, _ => read());
        w.Close();
        w.Line("else");
        w.Indented(read);
    }

    /// <summary>Handles item name for <c>GenericOwnerFile</c>.</summary>
    /// <param name="index">The zero-based item index.</param>
    /// <returns>The resulting text.</returns>
    private static string ItemName(int index) => "Item" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Handles tuple write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="reference">Whether to enable reference for this operation.</param>
    private static void TupleWrite(CodeWriter w, SpecialOwnerContext c, string[] args, bool reference)
    {
        if (reference)
        {
            w.Line("if (value is null)");
            w.Open();
            w.Line("writer.WriteNullObjectHeader();");
            w.Line("return;");
            w.Close();
            w.Blank();
            w.Line("writer.WriteObjectHeader(" + args.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ");");
        }
        for (int index = 0; index < args.Length; index++)
        {
            w.Line(args[index] + " item" + index + " = value." + ItemName(index) + ";");
            WriteItem(w, c, args[index], "item" + index);
        }
    }

    /// <summary>Handles tuple read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="declared">The declared supplied to <c>TupleRead</c>.</param>
    /// <param name="reference">Whether to enable reference for this operation.</param>
    private static void TupleRead(CodeWriter w, SpecialOwnerContext c, string[] args, string declared, bool reference)
    {
        if (reference)
        {
            w.Line("if (!reader.TryReadObjectHead())");
            w.Open();
            w.Line("value = null;");
            w.Line("return;");
            w.Close();
            w.Blank();
        }
        for (int index = 0; index < args.Length; index++)
        {
            w.Line(Declare(args[index], "item" + index));
            ReadItem(w, c, args[index], "item" + index);
        }
        w.Line("value = new " + declared + "(" + Items(args) + ");");
    }

    /// <summary>Handles items for <c>GenericOwnerFile</c>.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The resulting text.</returns>
    private static string Items(string[] args)
    {
        var items = new string[args.Length];
        for (int index = 0; index < args.Length; index++)
            items[index] = "item" + index + (args[index] == "string" ? "!" : "");
        return string.Join(", ", items);
    }

    /// <summary>Handles tuple JSON write for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="reference">Whether to enable reference for this operation.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void TupleJsonWrite(CodeWriter w, SpecialOwnerContext c, string[] args, bool reference, string extension)
    {
        if (reference)
        {
            w.Line("if (value is null)");
            w.Open();
            w.Line("writer.WriteNull<" + c.Profile + ">();");
            w.Line("return;");
            w.Close();
            w.Blank();
        }
        w.Line("writer.WriteObjectStart<TLuminProfile>();");
        for (int index = 0; index < args.Length; index++)
        {
            if (index > 0)
                w.Line("writer.SetFirstElement(false);");
            w.Line("writer.WritePropertyName<TLuminProfile>(\"" + ItemName(index) + "\");");
            w.Line(args[index] + " item" + index + " = value." + ItemName(index) + ";");
            w.Line(Owner(extension, args[index]) + ".Write<" + c.Profile + ">(ref writer, item" + index + ");");
        }
        w.Line("writer.WriteObjectEnd<" + c.Profile + ">();");
    }

    /// <summary>Handles tuple JSON read for <c>GenericOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="declared">The declared supplied to <c>TupleJsonRead</c>.</param>
    /// <param name="reference">Whether to enable reference for this operation.</param>
    /// <param name="extension">The generated extension container name.</param>
    private static void TupleJsonRead(CodeWriter w, SpecialOwnerContext c, string[] args, string declared, bool reference, string extension)
    {
        if (reference)
        {
            w.Line("if (reader.IsNull())");
            w.Open();
            w.Line("value = null;");
            w.Line("return;");
            w.Close();
            w.Blank();
        }
        for (int index = 0; index < args.Length; index++)
            w.Line(Declare(args[index], "item" + index));
        JsonNamedFields.Read(w, c.JsonReader, Enumerable.Range(0, args.Length).Select(ItemName).ToArray(), i =>
            w.Line(Owner(extension, args[i]) + ".Read<TLuminProfile>(ref reader, ref item" + i + ");"), ordered: c.NamedJsonFields);
        w.Line("value = new " + declared + "(" + Items(args) + ");");
    }
}
