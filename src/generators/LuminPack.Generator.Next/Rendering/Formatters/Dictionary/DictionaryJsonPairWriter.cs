using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits JSON pair framing or the matching scalar entry operation.</summary>
internal sealed class DictionaryJsonPairWriter
{
    private readonly CodeWriter _writer;
    private readonly string _keyOwner;
    private readonly string _valueOwner;
    private readonly string _keyType;
    private readonly string _valueType;
    private readonly bool _integer;
    private readonly bool _utf8Only;
    private readonly bool _scalarSeparators;
    private readonly string _keyName;
    private readonly string _valueName;
    private readonly bool _properties;
    private readonly bool _stringKeyProperty;
    private readonly bool _integerKeyProperty;
    private readonly bool _integerPropertyName;

    /// <summary>Captures the compiled key and value operations.</summary>
    /// <param name="writer">The generated source writer.</param>
    /// <param name="keyOwner">The key's existing JSON formatter.</param>
    /// <param name="valueOwner">The value's existing JSON formatter.</param>
    /// <param name="keyType">The emitted key type.</param>
    /// <param name="valueType">The emitted value type.</param>
    /// <param name="integer">Whether the runtime exposes the scalar entry writer.</param>
    /// <param name="utf8Only">Whether UTF-16 retains the original formatting callback boundaries.</param>
    /// <param name="capturedPair">Whether both members come from an already captured dictionary entry.</param>
    /// <param name="keyName">The entry key or element property.</param>
    /// <param name="valueName">The entry value or priority property.</param>
    /// <param name="properties">Whether each key names an object property.</param>
    /// <param name="stringKeyProperty">Whether Core can combine the already captured string key and scalar value.</param>
    /// <param name="integerKeyProperty">Whether Core accepts a captured integer key and scalar value together.</param>
    /// <param name="integerPropertyName">Whether Core can write the quoted integer key alone.</param>
    internal DictionaryJsonPairWriter(CodeWriter writer, string keyOwner, string valueOwner, string keyType, string valueType, bool integer,
        bool utf8Only = false, bool capturedPair = false, bool properties = false, string keyName = "Key", string valueName = "Value",
        bool stringKeyProperty = false, bool integerKeyProperty = false, bool integerPropertyName = false)
    {
        _writer = writer;
        _keyOwner = keyOwner;
        _valueOwner = valueOwner;
        _keyType = keyType;
        _valueType = valueType;
        _properties = properties;
        _stringKeyProperty = stringKeyProperty && keyType == "string" && valueType is "int" or "string";
        _integerKeyProperty = integerKeyProperty;
        _integerPropertyName = integerPropertyName;
        _integer = integer && GenericFormatterReuse.Real(keyType) == "int" &&
            (GenericFormatterReuse.Real(valueType) is "int" or "long");
        _utf8Only = utf8Only;
        _scalarSeparators = capturedPair && !_integer && UsesScalarSeparator(keyType) && UsesScalarSeparator(valueType);
        _keyName = keyName;
        _valueName = valueName;
    }

    // These concrete owners write exactly one value and always handle its leading comma, including null strings.
    /// <summary>Handles uses scalar separator for <c>DictionaryJsonPairWriter</c>.</summary>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <returns>Whether the input satisfies the uses scalar separator check.</returns>
    private static bool UsesScalarSeparator(string type) => type is "string" or "int" or "uint" or "long" or "ulong";

    /// <summary>Walks verified dictionary entries with the original public loop as a cold fallback.</summary>
    /// <param name="source">The local dictionary reference.</param>
    /// <param name="concrete">The closed dictionary type.</param>
    /// <param name="known">Whether the enclosing dispatch has already proved the exact dictionary type.</param>
    internal void WriteDictionary(string source, string concrete, bool known)
    {
        var w = _writer;
        const string marshal = "global::LuminPack.Code.LuminPackMarshal.";
        w.Line("if (" + (known ? "" : source + ".GetType() == typeof(" + concrete + ") && ") + marshal + "CanScanSparseDictionary() &&");
        w.Line("    " + marshal + "TryGetDenseDictionaryView(" + source + ", out var view) &&");
        w.Line("    view._entries is { } slots && (uint)view._count <= (uint)slots.Length)");
        w.Open();
        w.Line("int used = view._count;");
        w.Line("int version = view._version;");
        w.Line("var original = " + source + ".GetEnumerator();");
        w.Line("int index = 0;");
        w.Line("while (index < used)");
        w.Open();
        w.Line("ref var slot = ref slots[index++];");
        w.Line("if (slot.Next < -1)");
        w.Open();
        // A lone deletion should not pay for checking another four links.
        w.Line("if (index < used && slots[index].Next < -1)");
        w.Open();
        w.Line("index++;");
        w.Line("if (index < used && slots[index].Next < -1)");
        w.Open();
        w.Line("index++;");
        w.Line("while (index <= used - 4 && (slots[index].Next < -1 & slots[index + 1].Next < -1 &");
        w.Line("    slots[index + 2].Next < -1 & slots[index + 3].Next < -1))");
        w.Indented(() => w.Line("index += 4;"));
        w.Close();
        w.Close();
        w.Line("continue;");
        w.Close();
        // Capture both values before a name write can call back into the collection.
        w.Line("var capturedKey = slot.Key;");
        w.Line("var capturedValue = slot.Value;");
        Write("capturedKey", "capturedValue");
        // An insertion invalidates the next MoveNext, even after the last pair. Clear and Remove can
        // leave the version alone, so observe the live end and inspect future links only after the call.
        w.Line("if (view._version != version)");
        w.Indented(() => w.Line("original.MoveNext();"));
        w.Line("if (index >= view._count)");
        w.Indented(() => w.Line("break;"));
        w.Close();
        w.Close();
        w.Line("else");
        w.Indented(() => w.Line("WritePublic(ref writer, " + source + ");"));
        w.Blank();
        w.Line(w.MethodImpl("NoInlining"));
        w.Line("static void WritePublic(scoped ref global::LuminPack.Core.LuminPackJsonWriter writer, " + concrete + " map)");
        w.Open();
        w.Line("foreach (var item in map)");
        w.Open();
        Write("item.Key", "item.Value");
        w.Close();
        w.Close();
    }

    /// <summary>Writes a pair already captured by the original enumeration step.</summary>
    /// <param name="key">The key expression, evaluated as the original formatter takes it.</param>
    /// <param name="value">The value expression, evaluated as the original formatter takes it.</param>
    internal void Write(string key, string value)
    {
        var w = _writer;
        if (_properties)
        {
            if (_stringKeyProperty)
            {
                w.Line("if (!writer.TryWriteStringKeyProperty<TLuminProfile>(" + key + ", " + value + "))");
                w.Open();
            }
            else if (_integerKeyProperty)
            {
                string arguments = _keyType + (_valueType == "string" ? "" : ", " + _valueType);
                w.Line("if (!writer.TryWriteIntegerKeyProperty<TLuminProfile, " + arguments + ">(" + key + ", " + value + "))");
                w.Open();
            }
            if (_keyType == "string")
                w.Line("writer.WritePropertyName<TLuminProfile>(" + key + ");");
            else
            {
                if (_integerPropertyName)
                {
                    w.Line("if (!writer.TryWriteIntegerPropertyName<TLuminProfile, " + _keyType + ">(" + key + "))");
                    w.Open();
                }
                w.Line("if (!writer.IsFirstElement) writer.WriteByteRaw<TLuminProfile>((byte)',');");
                w.Line("writer.WriteByteRaw<TLuminProfile>((byte)'\"');");
                w.Line("writer.SetFirstElement(true);");
                w.Line("var propertyKey = " + key + ";");
                w.Line(_keyOwner + ".Write<TLuminProfile>(ref writer, propertyKey);");
                w.Line("writer.WriteByteRaw<TLuminProfile>((byte)'\"');");
                w.Line("writer.WriteByteRaw<TLuminProfile>((byte)':');");
                w.Line("writer.SetFirstElement(true);");
                if (_integerPropertyName)
                    w.Close();
            }
            w.Line("var propertyValue = " + value + ";");
            w.Line(_valueOwner + ".Write<TLuminProfile>(ref writer, propertyValue);");
            if (!UsesScalarSeparator(_valueType))
                w.Line("writer.SetFirstElement(false);");
            if (_stringKeyProperty || _integerKeyProperty)
                w.Close();
            return;
        }
        w.Line("writer.WriteObjectStart<TLuminProfile>();");
        w.Line("writer.WritePropertyName<TLuminProfile>(\"" + _keyName + "\");");
        if (_integer)
        {
            string memory = w.A("Unsafe");
            if (_utf8Only)
            {
                w.Line("if (default(TLuminProfile).JsonByteCount(1) == 1)");
                w.Open();
            }
            string pairKey = _utf8Only ? "integerKey" : "key";
            string pairValue = _utf8Only ? "integerValue" : "itemValue";
            w.Line("var " + pairKey + " = " + key + ";");
            w.Line("var " + pairValue + " = " + value + ";");
            w.Line("writer.Write<TLuminProfile>(" + Integer(pairKey, _keyType) + ");");
            w.Line("writer.WritePropertyName<TLuminProfile>(\"" + _valueName + "\");");
            w.Line("writer.Write<TLuminProfile>(" + Integer(pairValue, _valueType) + ");");
            w.Line("writer.WriteObjectEnd<TLuminProfile>();");
            if (!_utf8Only)
                return;
            w.Line("continue;");
            w.Close();

            string Integer(string local, string type) => GenericFormatterReuse.IsUnmanagedPlaceholder(type)
                ? memory + ".As<" + type + ", " + GenericFormatterReuse.Real(type) + ">(ref " + local + ")" : local;
        }

        w.Line("var key = " + key + ";");
        w.Line(_keyOwner + ".Write<TLuminProfile>(ref writer, key);");
        if (!_scalarSeparators)
            w.Line("writer.SetFirstElement(false);");
        w.Line("writer.WritePropertyName<TLuminProfile>(\"" + _valueName + "\");");
        w.Line("var itemValue = " + value + ";");
        w.Line(_valueOwner + ".Write<TLuminProfile>(ref writer, itemValue);");
        w.Line("writer.WriteObjectEnd<TLuminProfile>();");
    }
}
