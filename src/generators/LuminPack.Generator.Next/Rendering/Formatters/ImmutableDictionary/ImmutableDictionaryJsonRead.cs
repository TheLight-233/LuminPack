using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Stages trusted JSON properties with intrinsic keys and values before linking immutable trees.</summary>
internal static class ImmutableDictionaryJsonRead
{
    /// <summary>Reads an intrinsic-key map, retaining the normal builder for other representations.</summary>
    /// <param name="c">The closed dictionary context.</param>
    /// <param name="keyOwner">The string property owner.</param>
    /// <param name="valueOwner">The value owner or strategy.</param>
    /// <param name="reader">The JSON reader spelling.</param>
    internal static void Emit(PairedDictionaryContext c, string keyOwner, string valueOwner, string reader)
    {
        const string ns = "global::System.Collections.Immutable.";
        bool sorted = c.Dictionary.StartsWith(ns + "ImmutableSortedDictionary<", System.StringComparison.Ordinal);
        bool properties = DictionaryJsonPropertyReader.Supports(c.Key);
        bool textKeys = c.Key == "string";
        string minimum = textKeys ? "1" : "16";
        if (!c.UsesRawOrStringEntries || !c.Supports(sorted ? "CopyImmutableSortedTree" : "CopyImmutableHashTree"))
            return;

        var w = c.W;
        string family = sorted ? "ImmutableSortedDictionary" : "ImmutableDictionary";
        string concrete = ns + family + "<" + c.Key + ", " + c.Value + ">";
        string weak = "LuminImmutableCandidate<" + concrete + ">.Last";
        const string tree = "global::LuminPack.Utility.LuminTreeStorage";
        const string generic = "global::System.Collections.Generic.";
        const string culture = "global::System.Globalization.CultureInfo";
        string comparer = generic + (sorted ? "Comparer" : "EqualityComparer") + "<" + c.Key + ">.Default";
        string pool = "global::LuminPack.Utility.LuminStaging<" + c.Pair + ">";
        string token = reader + ".JsonTokenType.";
        w.Line("if (reader.CurrentTokenType == " + token + (properties ? "ObjectStart &&" : "ArrayStart &&"));
        w.Line("    " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true)" +
            (sorted && c.Key == "string" ? " && " + culture + ".CurrentCulture.GetType() == typeof(" + culture + ")" : "") + ")");
        w.Open();
        if (properties)
        {
            DictionaryJsonPropertyReader.SelectFirst(w);
            w.Line("if (reader.CurrentTokenType == " + token + "ObjectEnd)");
            w.Open();
            w.Line("value = " + concrete + ".Empty;");
            w.Line("return;");
            w.Close();
        }
        else
            w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
        w.Line("var candidate = value as " + concrete + ";");
        w.Line("if (value is null) " + weak + ".TryGetTarget(out candidate);");
        w.Line("bool same = candidate is { Count: >= " + minimum + " and <= 4096 } &&");
        w.Line("    global::System.Object.ReferenceEquals(candidate.KeyComparer, " + comparer + ") &&");
        w.Line("    global::System.Object.ReferenceEquals(candidate.ValueComparer, " + generic + "EqualityComparer<" + c.Value + ">.Default);");
        w.Line("int count = 0;");
        w.Line("int seeded = same ? candidate!.Count : 0;");
        if (textKeys)
            w.Line("int edited = -1;");
        w.Line("var pairs = " + pool + ".Rent(same ? seeded : 16);");
        w.Line("try");
        w.Open();
        w.Line("if (same) " + tree + ".CopyTo(candidate!, pairs);");
        string? seedValue = c.Value == "string" ? "if (same && count < seeded) itemValue = pairs[count].Value;" : null;
        if (properties)
            DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, c.Value, reader, "count++;",
                seedKey: "count < seeded ? pairs[count].Key : default!", seedValue: seedValue, beforeStore: Store, firstPropertySelected: true, keyType: c.Key,
                compactIntegers: c.Supports("JsonCompactIntegerProperties"),
                integerNames: c.Supports("JsonIntegerProperties"), sharedKey: c.Supports("JsonDictionaryKey"),
                priorText: c.Value == "string" && c.Supports("JsonTextProperty") ? "same && count < seeded ? pairs[count].Value : null" : null);
        else
            DictionaryJsonArrayReader.Emit(w, keyOwner, valueOwner, c.Key, c.Value, reader, "count++;", seedValue, Store);
        w.Line("same &= count == seeded" + (properties ? "" : " && reader.CurrentTokenType == " + token + "ArrayEnd") + ";");
        if (sorted && c.Key == "string")
            ImmutableDictionaryTextRead.VerifyOrder(w, comparer, "count");
        w.Line(textKeys ? "if (same && edited < 0)" : "if (same)");
        w.Open();
        w.Line("value = candidate!;");
        w.Line("return;");
        w.Close();
        string create = tree + ".CreateJson" + family + "(pairs, count)";
        if (textKeys)
        {
            // SetItem is safe only after the final count, key order, comparers and complete input have matched.
            w.Line("var result = same ? candidate!.SetItem(pairs[edited].Key, pairs[edited].Value) :");
            if (!sorted && c.Supports("SeededJsonImmutableDictionary"))
                // An edit identifies an equal key prefix. A changed first key cannot reuse the stored hashes.
                w.Line("    edited >= 0 && count == seeded ? " + tree + ".CreateSeededJsonImmutableDictionary(pairs, count, candidate) :");
            w.Line("    " + create + ";");
        }
        else
            w.Line("var result = " + create + ";");
        w.Line("if (count >= " + minimum + " && count <= 4096" + (properties ? "" : " && reader.CurrentTokenType == " + token + "ArrayEnd") +
            ") " + weak + ".SetTarget(result);");
        w.Line("value = result;");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(pool + ".Return(pairs, global::System.Math.Max(count, seeded));");
        w.Close();
        w.Line("return;");
        w.Close();

        void Store(CodeWriter output)
        {
            output.Line("if (count == pairs.Length)");
            output.Open();
            output.Line("var larger = " + pool + ".Rent(checked(count * 2));");
            output.Line("global::System.Array.Copy(pairs, larger, count);");
            output.Line(pool + ".Return(pairs, count);");
            output.Line("pairs = larger;");
            output.Close();
            string keyChanged = "!same || count >= seeded || " + Differs(c.Key, "key", "Key");
            string valueChanged = Differs(c.Value, "itemValue", "Value");
            string assign = "pairs[count] = new " + c.Pair + "(key!, itemValue);";
            output.Line("if (" + keyChanged + (textKeys ? "" : " || " + valueChanged) + ")");
            output.Open();
            output.Line(assign);
            output.Line("same = false;");
            output.Close();
            if (textKeys)
            {
                output.Line("else if (" + valueChanged + ")");
                output.Open();
                output.Line(assign);
                output.Line("if (edited < 0 && seeded >= " + (sorted ? "64" : "8") + ") edited = count;");
                output.Line("else same = false;");
                output.Close();
            }
        }

        static string Differs(string type, string local, string field) => type == "string" ?
            "!global::System.Object.ReferenceEquals(" + local + ", pairs[count]." + field + ")" :
            "!" + generic + "EqualityComparer<" + type + ">.Default.Equals(" + local + ", pairs[count]." + field + ")";
    }
}
