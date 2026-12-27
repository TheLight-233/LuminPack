using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits the object form of a JSON dictionary with string or integral keys.</summary>
internal static class DictionaryJsonPropertyReader
{
    /// <summary>Checks whether a key has a lossless JSON property representation.</summary>
    /// <param name="key">The closed key or shared formatter placeholder.</param>
    /// <returns>Whether to emit an object for a map with these keys.</returns>
    internal static bool Supports(string key) => GenericFormatterReuse.Real(key) is
        "string" or "byte" or "sbyte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong";

    /// <summary>Starts the private backing dictionary for an interface or read-only wrapper.</summary>
    /// <param name="context">The property owner's type and optional reader operations.</param>
    internal static void BeginBacking(PairedDictionaryContext context)
    {
        string capacity = context.Supports("JsonObjectCapacity") ? "reader.GetObjectCapacityHint<TLuminProfile>(64)" : "";
        if (context.Supports("JsonIntegerPrefix"))
        {
            context.W.Line("int propertyCapacity = reader.GetObjectCapacityHint<TLuminProfile>(23);");
            capacity = "propertyCapacity";
        }
        context.W.Line("var staged = new global::System.Collections.Generic.Dictionary<" + context.Key + ", " +
            context.Value + ">(" + capacity + ");");
    }

    /// <summary>Consumes the opening delimiter and selects the first property or the empty object's terminator.</summary>
    /// <param name="w">The generated source writer.</param>
    internal static void SelectFirst(CodeWriter w)
    {
        w.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
        ReadNext(w);
    }

    /// <summary>Reads each property through the existing key and value owners before storing it.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="keyOwner">The JSON string owner.</param>
    /// <param name="valueOwner">The JSON value owner.</param>
    /// <param name="valueType">The emitted type of one value.</param>
    /// <param name="jsonReader">The emitted name of the JSON reader.</param>
    /// <param name="store">The statements that store the decoded key and value.</param>
    /// <param name="seedKey">An optional expression providing a string to reuse.</param>
    /// <param name="seedValue">An optional statement seeding the value from the existing destination.</param>
    /// <param name="beforeStore">An optional emitter preparing storage for the decoded entry.</param>
    /// <param name="firstPropertySelected">Whether the first property token has already been selected.</param>
    /// <param name="matchScalar">Whether a concurrent key lookup supplies both the key and scalar seed.</param>
    /// <param name="keyType">The declared dictionary key or its shared placeholder.</param>
    /// <param name="integerPrefix">Optional destination and duplicate policy for a fresh integer prefix.</param>
    /// <param name="compactIntegers">Whether a literal integer name can select the value directly.</param>
    /// <param name="integerNames">Whether canonical literal integers can be decoded directly.</param>
    /// <param name="sharedKey">Whether the property loop can use the checked runtime reader.</param>
    /// <param name="priorText">An independent old string value expression for a complete text property read.</param>
    /// <param name="compact">Whether a fresh key can be decoded together with the value head.</param>
    internal static void Emit(CodeWriter w, string keyOwner, string valueOwner, string valueType, string jsonReader,
        string store, string? seedKey = null, string? seedValue = null, System.Action<CodeWriter>? beforeStore = null,
        bool firstPropertySelected = false, bool matchScalar = false, bool compact = false, string keyType = "string", bool integerNames = false,
        bool sharedKey = false, string? priorText = null, bool compactIntegers = false, string? integerPrefix = null)
    {
        const string exception = "global::LuminPack.Code.LuminPackExceptionHelper";
        string tokens = jsonReader + ".JsonTokenType.";
        if (!compact && keyType == "string" && !matchScalar && (sharedKey || priorText != null))
        {
            if (firstPropertySelected)
                w.Line("bool propertySelected = true;");
            else
                w.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
            string args = "<TLuminProfile>(ref reader, " + (seedKey ?? "null") + ", " +
                (firstPropertySelected ? "propertySelected" : "false");
            const string marshal = "global::LuminPack.Code.LuminPackMarshal.";
            if (priorText == null)
                w.Line("while (" + marshal + "ReadJsonDictionaryKey" + args + ", out string key))");
            else
                w.Line("while (" + marshal + "ReadJsonTextProperty" + args + ", " + priorText +
                    ", out string key, out string itemValue))");
            w.Open();
            if (firstPropertySelected)
                w.Line("propertySelected = false;");
            ReadAndStore(readValue: priorText == null);
            w.Close();
            return;
        }
        bool combined = compact || compactIntegers;
        if (combined)
        {
            if (firstPropertySelected)
                w.Line("bool propertySelected = true;");
            else
                w.Line("reader.TryConsumeObjectStart<TLuminProfile>();");
            if (integerPrefix != null)
            {
                w.Line("if (propertyCapacity > 0)");
                w.Indented(() => w.Line("global::LuminPack.Code.LuminPackMarshal.ReadJsonIntegerPrefix<TLuminProfile, " +
                    keyType + ", " + valueType + ">(ref reader, " + integerPrefix + ");"));
            }
            w.Line("while (true)");
            w.Open();
            if (compactIntegers)
            {
                string selected = firstPropertySelected ? "propertySelected" : "false";
                w.Line("if (!reader.TryReadIntegerProperty<TLuminProfile, " + GenericFormatterReuse.Real(keyType) +
                    ">(" + selected + ", out var number))");
            }
            else
                w.Line("if (!reader.TryReadCompactProperty<TLuminProfile>(out string key))");
            w.Open();
            if (firstPropertySelected)
            {
                w.Line("if (!propertySelected)");
                w.Open();
            }
            ReadNext(w);
            if (firstPropertySelected)
                w.Close();
            w.Line("if (reader.CurrentTokenType == " + tokens + "ObjectEnd) break;");
        }
        else
        {
            if (!firstPropertySelected)
                SelectFirst(w);
            w.Line("while (reader.CurrentTokenType != " + tokens + "ObjectEnd)");
            w.Open();
        }
        w.Line("if (reader.CurrentTokenType != " + tokens + "String)");
        w.Indented(() => w.Line(exception + ".ThrowFormatException(\"Expected a JSON dictionary property name.\");"));
        if (keyType != "string")
        {
            string scalar = GenericFormatterReuse.Real(keyType);
            if (integerNames)
            {
                string result = compactIntegers ? "number" : "var number";
                w.Line("if (!reader.TryReadIntegerPropertyName<TLuminProfile, " + scalar + ">(out " + result + "))");
                w.Open();
            }
            w.Line("string name = reader.Read<string, TLuminProfile>();");
            w.Line("if (!" + scalar + ".TryParse(name, global::System.Globalization.NumberStyles.AllowLeadingSign,");
            w.Line("    global::System.Globalization.CultureInfo.InvariantCulture, out " + (integerNames || compactIntegers ? "" : "var ") + "number) ||");
            w.Line("    name[0] == '+' || name[name.Length - 1] == '\\0' || (name.Length > 1 && name[0] == '0') ||");
            w.Line("    (name[0] == '-' && name[1] == '0'))");
            w.Indented(() => w.Line(exception + ".ThrowFormatException(\"Invalid integer dictionary key.\");"));
            if (integerNames)
                w.Close();
        }
        else if (matchScalar)
            w.Line("string key = keyRefill.ReadJsonKey<TLuminProfile>(ref reader, out var previousValue);");
        else
        {
            if (!compact)
                w.Line("string key = " + (seedKey ?? "default!") + ";");
            w.Line(keyOwner + ".Read<TLuminProfile>(ref reader, ref key);");
        }
        w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType is " + tokens + "ObjectEnd or " + tokens + "ArrayEnd)");
        w.Indented(() => w.Line(exception + ".ThrowFormatException(\"Expected a value for the JSON dictionary property.\");"));
        if (combined)
        {
            w.Close();
            if (firstPropertySelected)
                w.Line("propertySelected = false;");
        }
        if (keyType != "string")
        {
            string scalar = GenericFormatterReuse.Real(keyType);
            string decoded = scalar == keyType ? "number" :
                w.A("Unsafe") + ".As<" + scalar + ", " + keyType + ">(ref number)";
            w.Line(keyType + " key = " + decoded + ";");
        }
        ReadAndStore(readValue: true);
        if (!combined)
            ReadNext(w);
        w.Close();

        void ReadAndStore(bool readValue)
        {
            if (readValue)
            {
                w.Line(valueType + " itemValue = default!;");
                if (seedValue != null)
                    w.Line(seedValue);
                w.Line(valueOwner + ".Read<TLuminProfile>(ref reader, ref itemValue);");
            }
            beforeStore?.Invoke(w);
            w.Line(store);
        }
    }

    /// <summary>Selects the next token and rejects a missing object terminator.</summary>
    /// <param name="w">The generated source writer.</param>
    private static void ReadNext(CodeWriter w)
    {
        w.Line("if (!reader.Read<TLuminProfile>())");
        w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowFormatException(\"Expected the end of the JSON dictionary object.\");"));
    }
}
