using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ReadOnlyDictionary&lt;TKey, TValue&gt;</c> of raw scalar or string entries.</summary>
/// <remarks>The write counts the enumeration of the wrapper as it writes. The read forwards to the concrete dictionary owner,
/// so the wrapped dictionary is built by its direct entry and bucket construction, and wraps the result; the JSON read stages
/// the entries in a dictionary the wrapper then holds.</remarks>
internal static class ReadOnlyDictionaryOwnerFile
{
    private static readonly PairedDictionarySpec Spec = CreateSpec(Read);
    private static readonly PairedDictionarySpec CheckedSpec = CreateSpec(ReadFresh);

    /// <summary>Shares the unchanged write and JSON bodies for both binary read projections.</summary>
    /// <param name="read">The selected binary read body.</param>
    /// <returns>The complete dictionary formatter specification.</returns>
    private static PairedDictionarySpec CreateSpec(System.Action<PairedDictionaryContext> read) =>
        new PairedDictionarySpec(Write, read, "staged.Add(key!, itemValue);",
        c => c.W.Line("var staged = new global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">(" +
            (c.Supports("JsonObjectCapacity") ? "reader.GetObjectCapacityHint<TLuminProfile>(64)" : "") + ");"),
        c => c.W.Line("value = new " + c.Dictionary + "(staged);"), readsHeader: true);

    /// <summary>Passes an exact verified backing to its concrete writer for standard string records.</summary>
    /// <param name="c">The generated wrapper context.</param>
    private static void Write(PairedDictionaryContext c)
    {
        if (c.UsesRawOrStringEntries && (c.Key == "string" || c.Value == "string") && c.Key != "bool" && c.Value != "bool" &&
            c.Supports("ReadOnlyTypedDictionaryStorage"))
            c.ForwardTextDictionary("global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(value)");
        c.CountedWrite(allowMixedPairs: true, unwrapReferenceDictionary: c.Supports("ReadOnlyStringDictionaryStorage"),
            unwrapRawDictionary: c.Supports("BoundedReadOnlyRawPairs"), unwrapTypedDictionary: c.Supports("ReadOnlyTypedDictionaryStorage"));
    }

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Renders the existing fresh wrapper read for projection of the enclosing input limits.</summary>
    /// <param name="set">The required owners and extension container.</param>
    /// <param name="fact">The exact closed wrapper owner.</param>
    /// <returns>The original checked-copy source body.</returns>
    internal static string RenderInputRead(SharedFormatterSet set, DictionaryOwnerFact fact) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, GeneratedOperations.BinaryRead, CheckedSpec);

    /// <summary>Spells the concrete dictionary a wrapper forwards to.</summary>
    /// <param name="fact">The wrapper fact.</param>
    /// <returns>The concrete dictionary spelling.</returns>
    internal static string Concrete(DictionaryOwnerFact fact) =>
        "global::System.Collections.Generic.Dictionary<" + fact.Key + ", " + fact.Value + ">";

    /// <summary>Seeds immutable strings from an exact backing while constructing an independent JSON dictionary.</summary>
    /// <param name="c">The scalar dictionary owner.</param>
    /// <param name="keyOwner">The key reader.</param>
    /// <param name="valueOwner">The value reader.</param>
    /// <param name="reader">The JSON reader type spelling.</param>
    internal static void ReadJsonStrings(PairedDictionaryContext c, string keyOwner, string valueOwner, string reader)
    {
        var w = c.W;
        bool properties = DictionaryJsonPropertyReader.Supports(c.Key);
        const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
        const string generic = "global::System.Collections.Generic.";
        w.Line("if (value is not null && reader.CurrentTokenType == " + reader + ".JsonTokenType." +
            (properties ? "ObjectStart" : "ArrayStart") + " &&");
        w.Line("    " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true) &&");
        w.Line("    " + access + "GetReadOnlyDictionaryStorage(value) is { Count: >= 8 and <= 4096 } previous &&");
        w.Line("    global::System.Object.ReferenceEquals(previous.Comparer, " + generic + "EqualityComparer<" + c.Key + ">.Default))");
        w.Open();
        w.Line("var slots = previous.GetEnumerator();");
        w.Line("var result = new " + generic + "Dictionary<" + c.Key + ", " + c.Value + ">();");
        const string add = "result.Add(key!, itemValue);";
        if (c.Key == "string")
            DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, c.Value, reader, add,
                seedKey: "result.Count < previous.Count && slots.MoveNext() ? slots.Current.Key : default!",
                seedValue: c.Value == "string" ? "if (result.Count < previous.Count) itemValue = slots.Current.Value;" : null,
                beforeStore: output => output.Line("if (result.Count == 0 && global::System.Object.ReferenceEquals(key, slots.Current.Key)) result.EnsureCapacity(previous.Count);"),
                sharedKey: c.Supports("JsonDictionaryKey"),
                priorText: c.Value == "string" && c.Supports("JsonTextProperty") ? "result.Count < previous.Count ? slots.Current.Value : null" : null);
        else
        {
            const string seed = "if (slots.MoveNext()) itemValue = slots.Current.Value;";
            void Reserve(CodeWriter output) => output.Line("if (result.Count == 0 && " + generic + "EqualityComparer<" + c.Key +
                ">.Default.Equals(key, slots.Current.Key)) result.EnsureCapacity(previous.Count);");
            if (properties)
                DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, c.Value, reader, add,
                    seedValue: seed, beforeStore: Reserve, keyType: c.Key,
                    compactIntegers: c.Supports("JsonCompactIntegerProperties"),
                    integerNames: c.Supports("JsonIntegerProperties"));
            else
            {
                w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                DictionaryJsonArrayReader.Emit(w, keyOwner, valueOwner, c.Key, c.Value, reader, add, seed, Reserve);
            }
        }
        w.Line("value = new " + c.Dictionary + "(result);");
        w.Line("return;");
        w.Close();
    }

    /// <summary>Handles read for <c>ReadOnlyDictionaryOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(PairedDictionaryContext c)
    {
        if (c.Supports("StableReadOnlyDictionaryRead"))
        {
            c.W.Line("if (value is not null && global::LuminPack.Code.LuminPackCollectionAccess.TryReadStableReadOnlyDictionary<" +
                c.Value + ", TLuminProfile>(ref operationState, value))");
            c.W.Indented(() => c.W.Line("goto operationComplete_RootRead;"));
        }
        if (c.ReadOnlyDictionaryRefill)
            ReadInPlace(c);
        else
            ReadFresh(c);
    }

    /// <summary>Reads into the exact dictionary behind an existing wrapper, reusing its entries like a reused dictionary.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void ReadInPlace(PairedDictionaryContext c)
    {
        var w = c.W;
        string concrete = "global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">";
        string owner = "global::LuminPack.Binary_" + c.Extension + "_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(concrete));
        w.Line(concrete + "? dictionary = global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(value);");
        w.Line("var existingDictionary = dictionary;");
        w.Line(owner + ".Read<TLuminProfile>(ref operationState, ref dictionary);");
        // The wrapper is kept when the backing dictionary was reused.
        w.Line("if (dictionary is null)");
        w.Indented(() => w.Line("value = null;"));
        w.Line("else if (!object.ReferenceEquals(dictionary, existingDictionary))");
        w.Indented(() => w.Line("value = new " + c.Dictionary + "(dictionary);"));
    }

    /// <summary>Reads through the original fresh concrete owner and wraps the published result.</summary>
    /// <param name="c">The closed formatter context.</param>
    private static void ReadFresh(PairedDictionaryContext c)
    {
        var w = c.W;
        string concrete = "global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">";
        string owner = "global::LuminPack.Binary_" + c.Extension + "_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(concrete));
        w.Line(concrete + "? dictionary = null;");
        w.Line(owner + ".Read<TLuminProfile>(ref operationState, ref dictionary);");
        w.Line("value = dictionary is null ? null : new " + c.Dictionary + "(dictionary);");
    }
}
