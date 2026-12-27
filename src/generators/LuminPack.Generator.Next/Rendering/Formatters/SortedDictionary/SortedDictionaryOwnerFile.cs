using LuminPack.SourceGenerator.Next.Rendering.Emitters;
namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>SortedDictionary&lt;TKey, TValue&gt;</c> of raw scalar or string entries.</summary>
/// <remarks>The write copies the in-order pairs once through the tree storage helper before writing them. The read stages the
/// pairs in a pooled array and fills the cleared or new dictionary through <c>FillSortedDictionary</c>, which links strictly
/// ascending keys under the default comparer in one pass and adds any other input pair by pair.</remarks>
internal static class SortedDictionaryOwnerFile
{
    private static readonly PairedDictionarySpec Spec = new PairedDictionarySpec(c => c.TreeWrite(), Read,
        "value.Add(key, itemValue);", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Stages the initial run of increasing keys while preserving the fresh dictionary's first failing Add.</summary>
    /// <param name="c">The callback-free dictionary owner.</param>
    /// <param name="keyOwner">The original key reader.</param>
    /// <param name="valueOwner">The original value reader.</param>
    /// <param name="reader">The JSON reader type spelling.</param>
    internal static void ReadFreshJson(PairedDictionaryContext c, string keyOwner, string valueOwner, string reader)
    {
        var w = c.W;
        bool properties = DictionaryJsonPropertyReader.Supports(c.Key);
        const string tree = "global::LuminPack.Utility.LuminTreeStorage.";
        const string culture = "global::System.Globalization.CultureInfo";
        string pool = "global::LuminPack.Utility.LuminStaging<" + c.Pair + ">";
        string comparer = "global::System.Collections.Generic.Comparer<" + c.Key + ">.Default";
        w.Line("if (value is null && reader.CurrentTokenType == " + reader + ".JsonTokenType." +
            (properties ? "ObjectStart" : "ArrayStart") + " &&");
        w.Line("    " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true)" +
            (c.Key == "string" ? " && " + culture + ".CurrentCulture.GetType() == typeof(" + culture + ")" : "") + ")");
        w.Open();
        w.Line("value = new " + c.Dictionary + "();");
        if (properties)
        {
            DictionaryJsonPropertyReader.SelectFirst(w);
            w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd)");
            w.Indented(() => w.Line("return;"));
        }
        else
            w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
        w.Line("var pairs = " + pool + ".Rent(16);");
        w.Line("int count = 0;");
        w.Line("bool streaming = false;");
        w.Line("try");
        w.Open();
        w.Line("try");
        w.Open();
        const string add = "if (streaming) value.Add(key!, itemValue);";
        if (properties)
            DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, c.Value, reader, add,
                beforeStore: Store, firstPropertySelected: true, keyType: c.Key,
                compactIntegers: c.Supports("JsonCompactIntegerProperties"),
                integerNames: c.Supports("JsonIntegerProperties"), sharedKey: c.Supports("JsonDictionaryKey"),
                priorText: c.Value == "string" && c.Supports("JsonTextProperty") ? "null" : null);
        else
            DictionaryJsonArrayReader.Emit(w, keyOwner, valueOwner, c.Key, c.Value, reader, add, beforeStore: Store);
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (!streaming && count != 0)");
        w.Indented(() => w.Line(tree + "RefillSortedDictionary(value, pairs, count, default);"));
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(pool + ".Return(pairs, count);");
        w.Close();
        w.Line("return;");
        w.Close();

        void Store(CodeWriter output)
        {
            output.Line("if (!streaming)");
            output.Open();
            output.Line("if (count < 4096 && (count == 0 || " + comparer + ".Compare(pairs[count - 1].Key, key) < 0))");
            output.Open();
            output.Line("if (count == pairs.Length)");
            output.Open();
            output.Line("var larger = " + pool + ".Rent(count * 2);");
            output.Line("global::System.Array.Copy(pairs, larger, count);");
            output.Line(pool + ".Return(pairs, count);");
            output.Line("pairs = larger;");
            output.Close();
            output.Line("pairs[count++] = new " + c.Pair + "(key!, itemValue);");
            output.Close();
            output.Line("else");
            output.Open();
            output.Line("streaming = true;");
            output.Line(tree + "RefillSortedDictionary(value, pairs, count, default);");
            output.Close();
            output.Close();
        }
    }

    /// <summary>Handles read for <c>SortedDictionaryOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(PairedDictionaryContext c)
    {
        var w = c.W;
        const string tree = "global::LuminPack.Utility.LuminTreeStorage";
        bool retain = c.Supports("RetainSortedNodes");
        if (retain)
            w.Line(tree + ".SortedRefill retained = default;");
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + c.Dictionary + "();"));
        w.Line("else");
        w.Indented(() => w.Line(retain ? "retained = " + tree + ".ClearSortedDictionary(value, length);" : "value.Clear();"));
        w.Blank();
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        w.Blank();
        c.ReadPairs(() => w.Line(retain ? tree + ".RefillSortedDictionary(value, pairs, length, retained);" :
            tree + ".FillSortedDictionary(value, pairs, length);"),
            knownNonEmpty: true, readInt32Value: c.Key == "string",
            readPrefix: retain && (c.Key == "string" || c.Value == "string") ? ReadStringPrefix : null);

        void ReadStringPrefix()
        {
            const string profile = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("if ((" + profile + "LuminPackUtf16LengthOptions) || " + profile + "LuminPackDefaultOptions) ||");
            w.Line("    " + profile + "LuminPackUtf8LengthOptions)) && retained.TryCopyTo(pairs, 1))");
            w.Open();
            w.Line("do");
            w.Open();
            w.Line("ref var old = ref " + c.Memory + ".Add(ref first, (nint)(uint)index);");
            w.Line(c.Key + " priorKey = " + (c.Key == "string" ? "old.Key" : "default!") + ";");
            w.Line(c.Value + " priorValue = " + (c.Value == "string" ? "old.Value" : "default!") + ";");
            c.ReadMember(c.Key, "priorKey", fresh: c.Key != "string");
            c.ReadMember(c.Value, "priorValue", fresh: c.Value != "string", readInt32: c.Key == "string");
            string matching = c.Key == "string" ? "global::System.Object.ReferenceEquals(old.Key, priorKey)" : "";
            if (c.Value == "string")
                matching += (matching.Length == 0 ? "" : " && ") + "global::System.Object.ReferenceEquals(old.Value, priorValue)";
            w.Line("bool matching = " + matching + ";");
            w.Line("if (index == 0 && matching) matching = retained.TryCopyTo(pairs, length);");
            w.Line("old = new " + c.Pair + "(priorKey!, priorValue);");
            w.Line("index++;");
            w.Line("if (!matching) break;");
            w.Close();
            w.Line("while (index < length);");
            w.Close();
        }
    }
}
