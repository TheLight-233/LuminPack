using LuminPack.SourceGenerator.Next.Rendering.Emitters;
namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ImmutableDictionary&lt;TKey, TValue&gt;</c> of raw scalar or string entries.</summary>
/// <remarks>The write copies the hash-tree pairs once before writing them. The read returns the empty instance for an empty
/// payload, otherwise stages the pairs in a pooled array and builds the dictionary through <c>CreateImmutableDictionary</c>,
/// which links distinct key hash codes in one pass and uses the builder for any other input. The JSON read stages entries in a
/// builder.</remarks>
internal static class ImmutableDictionaryOwnerFile
{
    private static readonly PairedDictionarySpec Spec = new PairedDictionarySpec(c => c.TreeWrite(), Read, "staged[key] = itemValue;",
        c => ImmutableBuilderLifetime.Begin(c.W, "Dictionary", c.Key + ", " + c.Value, c.Supports("ImmutableBuilder"), "staged"),
        AfterJson, outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Publishes JSON entries and returns an optional immutable builder lease.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void AfterJson(PairedDictionaryContext c)
    {
        c.W.Line("value = staged.ToImmutable();");
        ImmutableBuilderLifetime.End(c.W, "Dictionary", c.Supports("ImmutableBuilder"), "staged");
    }

    /// <summary>Shares checked raw pair reads and immutable construction across concrete and interface declarations.</summary>
    /// <param name="c">The closed dictionary owner.</param>
    /// <param name="sorted">Whether to construct a sorted dictionary.</param>
    internal static void ReadScalarPairs(PairedDictionaryContext c, bool sorted)
    {
        var w = c.W;
        string family = sorted ? "ImmutableSortedDictionary" : "ImmutableDictionary";
        string concrete = "global::System.Collections.Immutable." + family + "<" + c.Key + ", " + c.Value + ">";
        w.Line("if (LuminImmutablePayload.TryRead<" + concrete + ">(ref operationState, value, checked(length * (" +
            c.Memory + ".SizeOf<" + c.Key + ">() + " + c.Memory + ".SizeOf<" + c.Value + ">())), out var same))");
        w.Open();
        w.Line("value = same;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        c.ReadPairs(() =>
        {
            w.Line("value = global::LuminPack.Utility.LuminTreeStorage.Create" + family + "(pairs, length);");
            w.Line("LuminImmutablePayload.RecordPairs(value, pairs, length);");
        }, knownNonEmpty: true);
    }

    /// <summary>Handles read for <c>ImmutableDictionaryOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(PairedDictionaryContext c)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = " + c.Dictionary + ".Empty;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        if (c.Supports("ImmutableStringDictionaryReader"))
        {
            w.Line("value = global::LuminPack.Utility.LuminTreeStorage.ReadImmutableStringDictionary<" + c.Value +
                ", MapValueReader, TLuminProfile>(ref operationState, length, true);");
            return;
        }
        if (c.Supports("ImmutableDictionaryBuilderFallback"))
        {
            // A concrete map has always decoded the complete payload before checking duplicate keys.
            c.ReadPairs(() =>
            {
                bool rent = c.Supports("ImmutableBuilder");
                ImmutableBuilderLifetime.Begin(w, "Dictionary", c.Key + ", " + c.Value, rent, "builder");
                w.Line("for (int i = 0; i < length; i++) builder.Add(pairs[i].Key, pairs[i].Value);");
                w.Line("value = builder.ToImmutable();");
                ImmutableBuilderLifetime.End(w, "Dictionary", rent, "builder");
            }, knownNonEmpty: true);
            return;
        }
        if (c.RawPairReadStorage && c.Supports("ImmutableScalarPayload"))
        {
            ReadScalarPairs(c, sorted: false);
            return;
        }
        if (ImmutableDictionaryTextRead.Supports(c, sorted: false))
        {
            ImmutableDictionaryTextRead.Emit(c, sorted: false);
            return;
        }
        bool seedKeys = c.Key == "string" && c.Supports("SeedImmutableStringKeys");
        c.ReadPairs(() => w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableDictionary(pairs, length);"),
            knownNonEmpty: c.UsesRawOrStringEntries, readInt32Value: seedKeys, seedStringKeys: seedKeys);
    }
}
