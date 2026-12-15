using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
/// <summary>Preserves JSON key and value reuse until all replacement entries have been decoded.</summary>
internal static class DictionaryJsonReuseEmitter
{
    /// <summary>Emits the existing-destination branch before the family's fresh JSON read.</summary>
    /// <param name = "w">The generated source writer.</param>
    /// <param name = "key">The key used by this operation.</param>
    /// <param name = "value">The value used by this operation.</param>
    /// <param name = "keyOwner">The key owner used by this operation.</param>
    /// <param name = "valueOwner">The value owner used by this operation.</param>
    /// <param name = "store">The store used by this operation.</param>
    /// <param name = "jsonReader">The json reader used by this operation.</param>
    /// <param name="sortedList">The exact sorted-list type when the runtime can traverse its validated storage.</param>
    /// <param name="exactSnapshot">The exact runtime type and its existing value traversal, if available.</param>
    /// <param name="boundedSnapshot">Whether enumeration can observe later inserts or removals.</param>
    /// <param name="stringProperties">Whether this family accepts the object form for string keys.</param>
    /// <param name="stagedConcurrent">Whether the runtime can publish this concrete string-keyed concurrent dictionary.</param>
    /// <param name="compactScalarLease">Whether built-in profiles and the default comparer can stage only incoming scalar entries.</param>
    /// <param name="matchScalars">Whether exact concurrent scalar maps can use order-independent key matching.</param>
    /// <param name="sortedTree">The exact sorted dictionary when a verified tree can be republished.</param>
    /// <param name="stableKeys">Whether this exact mutable dictionary can retain its dense string key storage.</param>
    /// <param name="orderedPairs">Whether key and value reading use only intrinsic codecs.</param>
    /// <param name="appendSorted">Whether the sorted list can use its checked append.</param>
    internal static void Emit(CodeWriter w, string key, string value, string keyOwner, string valueOwner, string store, string jsonReader,
        string? sortedList = null, (string Type, string Source)? exactSnapshot = null,
        bool boundedSnapshot = false, bool stringProperties = false, bool stagedConcurrent = false, bool compactScalarLease = false,
        bool matchScalars = false, string? sortedTree = null, bool orderedPairs = false, bool appendSorted = false,
        bool stableKeys = false)
    {
        string pair = "global::System.Collections.Generic.KeyValuePair<" + key + ", " + value + ">";
        string pool = "global::System.Buffers.ArrayPool<" + pair + ">.Shared";
        string clear = "global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + pair + ">()";
        w.Line("if (value is not null)");
        w.Open();
        if (stringProperties)
        {
            w.Line("bool objectForm = reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectStart;");
            w.Line("int length = 16;");
            w.Line("if (objectForm)");
            w.Open();
            DictionaryJsonPropertyReader.SelectFirst(w);
            w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectEnd)");
            w.Open();
            w.Line("value.Clear();");
            w.Line("return;");
            w.Close();
            w.Close();
            w.Line("else");
            w.Open();
        }
        w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
        w.Line((stringProperties ? "" : "int ") + "length = reader.CountArrayElements<TLuminProfile>();");
        w.Line("if (length == 0)");
        w.Open();
        w.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
        w.Line("value.Clear();");
        w.Line("return;");
        w.Close();
        if (stringProperties)
            w.Close();
        string capacity = "global::System.Math.Max(length, oldCount)";
        if (compactScalarLease)
        {
            // A custom comparer or profile can extend the input after the count during decoding.
            w.Line("int capacity = value.Count;");
            w.Line("if (capacity <= length || (" + jsonReader + ".CanStageCollection<TLuminProfile>(includeTokens: true) &&");
            w.Line("    global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.EqualityComparer<" + key + ">.Default)))");
            w.Indented(() => w.Line("capacity = length;"));
            capacity = "capacity";
        }
        else
        {
            w.Line("int oldCount = value.Count;");
        }
        if (matchScalars && stringProperties)
        {
            w.Line("if (objectForm && oldCount > 64 && " + jsonReader + ".CanStageCollection<TLuminProfile>(includeTokens: true) &&");
            w.Line("    global::LuminPack.Code.LuminPackCollectionAccess.TryBeginConcurrentDictionaryKeyRefill(value, oldCount, out var keyRefill))");
            w.Open();
            w.Line("try");
            w.Open();
            DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, value, jsonReader,
                "keyRefill.StageScalar(key, itemValue, previousValue);", seedValue: "itemValue = previousValue;",
                firstPropertySelected: true, matchScalar: true);
            w.Line("keyRefill.Complete();");
            w.Line("return;");
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("keyRefill.Dispose();");
            w.Close();
            w.Close();
        }
        const string tree = "global::LuminPack.Utility.LuminTreeStorage.";
        bool ordered = orderedPairs && (stableKeys || sortedTree != null || sortedList != null && appendSorted);
        string lookup = "value.TryGetValue(key, out itemValue);";
        if (ordered)
        {
            w.Line("bool orderedKeys = " + jsonReader + ".CanStageCollection<TLuminProfile>() &&");
            if (stableKeys)
            {
                w.Line("    (global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.EqualityComparer<string>.Default) ||");
                w.Line("     global::System.Object.ReferenceEquals(value.Comparer, global::System.StringComparer.Ordinal));");
            }
            else if (sortedTree != null)
            {
                w.Line("    value.GetType() == typeof(" + sortedTree + ") &&");
                if (key == "string")
                    w.Line("    global::System.Globalization.CultureInfo.CurrentCulture.GetType() == typeof(global::System.Globalization.CultureInfo) &&");
                w.Line("    global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.Comparer<" + key + ">.Default);");
            }
            else
                w.Line("    global::LuminPack.Code.LuminPackCollectionAccess.CanAppendSortedListOrdered(value);");
            if (value == "string")
            {
                string matches = key == "string" ? "global::System.Object.ReferenceEquals(key, entries[count].Key)" :
                    "global::System.Collections.Generic.EqualityComparer<" + key + ">.Default.Equals(key, entries[count].Key)";
                lookup = "if (orderedKeys && count < oldCount && " + matches + ") itemValue = entries[count].Value; else " + lookup;
            }
            else
                lookup = "if (!orderedKeys" + (key == "string" ? " || key is null" : "") + ") " + lookup;
        }
        w.Line("var entries = " + pool + ".Rent(" + capacity + ");");
        w.Line("int count = 0;");
        w.Line("try");
        w.Open();
        const string firstEntry = "ref var firstEntry = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(entries);";
        if (!stringProperties)
            w.Line(firstEntry);
        const string unsafeType = "global::System.Runtime.CompilerServices.Unsafe";
        if (sortedTree != null && (key == "string" || ordered && value == "string"))
        {
            w.Line((key == "string" ? "" : "if (orderedKeys) ") + tree + "CopyTo(value, global::System.MemoryExtensions.AsSpan(entries, 0, oldCount));");
        }
        else if (key == "string" || sortedList != null && ordered && value == "string")
        {
            if (sortedList != null)
            {
                const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
                w.Line("if (value.GetType() == typeof(" + sortedList + ") && " + access +
                    "TryGetSortedListTraversal(value, out var oldKeys, out var oldValues, out int oldVersion))");
                w.Open();
                w.Line("for (int oldIndex = 0; oldIndex < oldKeys.Length; oldIndex++)");
                w.Open();
                w.Line(access + "CheckSortedListTraversalVersion(value, oldVersion);");
                w.Line("entries[oldIndex] = new " + pair + "(oldKeys[oldIndex], oldValues[oldIndex]);");
                w.Close();
                w.Line(access + "CheckSortedListTraversalVersion(value, oldVersion);");
                w.Close();
                w.Line("else");
                w.Open();
            }
            w.Line("int oldIndex = 0;");
            if (boundedSnapshot)
            {
                w.Line("if (oldCount != 0)");
                w.Open();
            }
            if (exactSnapshot is { } snapshot)
            {
                w.Line("if (value.GetType() == typeof(" + snapshot.Type + "))");
                w.Indented(() => CopyOldEntries(snapshot.Source));
                w.Line("else");
                w.Indented(() => CopyOldEntries("value"));
            }
            else
                CopyOldEntries("value");
            if (boundedSnapshot)
            {
                w.Close();
                w.Line("oldCount = oldIndex;");
            }
            if (sortedList != null)
                w.Close();

            void CopyOldEntries(string source)
            {
                if (!boundedSnapshot)
                {
                    w.Line("foreach (var entry in " + source + ") entries[oldIndex++] = entry;");
                    return;
                }
                w.Line("foreach (var entry in " + source + ")");
                w.Open();
                w.Line("entries[oldIndex++] = entry;");
                w.Line("if (oldIndex == oldCount) break;");
                w.Close();
            }
        }

        if (stringProperties)
        {
            w.Line("if (objectForm)");
            w.Open();
            DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, value, jsonReader,
                "entries[count++] = new " + pair + "(key, itemValue);",
                "count < oldCount ? entries[count].Key : default!",
                lookup, writer =>
                {
                    writer.Line("if (count == entries.Length)");
                    writer.Open();
                    writer.Line("var larger = " + pool + ".Rent(checked(count * 2));");
                    writer.Line("global::System.Array.Copy(entries, larger, count);");
                    writer.Line(pool + ".Return(entries, " + clear + ");");
                    writer.Line("entries = larger;");
                    writer.Close();
                }, firstPropertySelected: true);
            w.Close();
            w.Line("else");
            w.Open();
        }
        w.Line("while (reader.Read<TLuminProfile>())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd) break;");
        w.Line("if (reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayStart)");
        w.Open();
        w.Line("reader.Skip<TLuminProfile>();");
        w.Line("continue;");
        w.Close();
        w.Line(key + " key = default!;");
        w.Line(value + " itemValue = default!;");
        w.Line("if (reader.Read<TLuminProfile>() && reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Open();
        if (key == "string")
            w.Line("key = count < oldCount ? entries[count].Key : default!;");
        w.Line(keyOwner + ".Read<TLuminProfile>(ref reader, ref key);");
        w.Line("if (reader.Read<TLuminProfile>() && reader.CurrentTokenType != " + jsonReader + ".JsonTokenType.ArrayEnd)");
        w.Open();
        w.Line(lookup);
        w.Line(valueOwner + ".Read<TLuminProfile>(ref reader, ref itemValue);");
        w.Line("while (reader.Read<TLuminProfile>())");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd) break;");
        w.Line("reader.Skip<TLuminProfile>();");
        w.Close();
        w.Close();
        w.Close();
        w.Line("entries[count++] = new " + pair + "(key!, itemValue);");
        w.Close();
        if (stringProperties)
        {
            w.Close();
            w.Line(firstEntry);
        }
        if (stableKeys)
        {
            w.Line("if (count == oldCount && global::LuminPack.Code.LuminPackMarshal.TryCommitStableStringKeys(value, entries, count))");
            w.Indented(() => w.Line("return;"));
        }
        if (stagedConcurrent)
        {
            w.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryPublishStagedStringDictionary(value, entries, count))");
            w.Indented(() => w.Line("return;"));
        }
        if (sortedTree != null)
        {
            w.Line("if (count >= 8 && value.GetType() == typeof(" + sortedTree + ") &&");
            if (key == "string")
                w.Line("    global::System.Globalization.CultureInfo.CurrentCulture.GetType() == typeof(global::System.Globalization.CultureInfo) &&");
            w.Line("    global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.Comparer<" + key + ">.Default))");
            w.Open();
            w.Line("var retained = " + tree + "ClearSortedDictionary(value, count);");
            w.Line(tree + "RefillSortedDictionary(value, entries, count, retained);");
            w.Line("return;");
            w.Close();
        }
        w.Line("value.Clear();");
        w.Line("if (count != 0)");
        w.Open();
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line("var entry = " + unsafeType + ".Add(ref firstEntry, (nint)(uint)index);");
        w.Line("var key = entry.Key;");
        w.Line("var itemValue = entry.Value;");
        if (ordered && sortedList != null)
            w.Line("if (!orderedKeys || !global::LuminPack.Code.LuminPackCollectionAccess.TryAppendSortedListOrdered(value, key!, itemValue, true)) " + store);
        else
            w.Line(store);
        w.Close();
        w.Line("while (++index < count);");
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(pool + ".Return(entries, " + clear + ");");
        w.Close();
        w.Line("return;");
        w.Close();
    }
}
