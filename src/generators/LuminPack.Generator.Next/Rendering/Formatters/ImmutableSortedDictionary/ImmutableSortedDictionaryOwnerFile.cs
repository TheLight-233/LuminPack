using LuminPack.SourceGenerator.Next.Rendering.Emitters;
namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ImmutableSortedDictionary&lt;TKey, TValue&gt;</c> of raw scalar or string entries.</summary>
/// <remarks>The write is the sorted dictionary's tree copy. The read returns the empty instance for an empty payload, otherwise
/// stages the pairs in a pooled array and builds the dictionary through <c>CreateImmutableSortedDictionary</c>, which links
/// strictly ascending keys in one pass and uses the builder for any other input. The JSON read stages entries in a builder.</remarks>
internal static class ImmutableSortedDictionaryOwnerFile
{
    private static readonly PairedDictionarySpec Spec = new PairedDictionarySpec(c => c.TreeWrite(), Read, "staged[key] = itemValue;",
        c => ImmutableBuilderLifetime.Begin(c.W, "SortedDictionary", c.Key + ", " + c.Value, c.Supports("ImmutableBuilder"), "staged"),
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
        ImmutableBuilderLifetime.End(c.W, "SortedDictionary", c.Supports("ImmutableBuilder"), "staged");
    }

    /// <summary>Handles read for <c>ImmutableSortedDictionaryOwnerFile</c>.</summary>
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
        if (c.RawPairReadStorage && c.Supports("ImmutableScalarPayload"))
        {
            ImmutableDictionaryOwnerFile.ReadScalarPairs(c, sorted: true);
            return;
        }
        if (ImmutableDictionaryTextRead.Supports(c, sorted: true))
        {
            ImmutableDictionaryTextRead.Emit(c, sorted: true);
            return;
        }
        c.ReadPairs(() => w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableSortedDictionary(pairs, length);"),
            knownNonEmpty: c.UsesRawOrStringEntries);
    }
}
