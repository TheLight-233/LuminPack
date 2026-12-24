using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Checks immutable text pairs in framework enumeration order without retaining the staging lease.</summary>
internal static class ImmutableDictionaryTextRead
{
    /// <summary>Checks that both sides have an intrinsic equality operation and direct element readers.</summary>
    /// <param name="c">The closed dictionary context.</param>
    /// <param name="sorted">Whether the destination uses sorted storage.</param>
    /// <returns>Whether to compare staged entries with a previous immutable dictionary.</returns>
    internal static bool Supports(PairedDictionaryContext c, bool sorted) =>
        c.UsesRawOrStringEntries && c.Supports("ImmutableTextPairs") &&
        c.Supports(sorted ? "CopyImmutableSortedTree" : "CopyImmutableHashTree");

    /// <summary>Emits the checked prefix, the normal suffix and publication after the complete read.</summary>
    /// <param name="c">The closed dictionary context.</param>
    /// <param name="sorted">Whether the destination uses sorted storage.</param>
    /// <param name="throughInterface">Whether a custom profile or a short record keeps the interface builder.</param>
    internal static void Emit(PairedDictionaryContext c, bool sorted, bool throughInterface = false)
    {
        var w = c.W;
        string family = sorted ? "ImmutableSortedDictionary" : "ImmutableDictionary";
        string concrete = "global::System.Collections.Immutable." + family + "<" + c.Key + ", " + c.Value + ">";
        string weak = "LuminImmutableCandidate<" + concrete + ">.Last";
        const string tree = "global::LuminPack.Utility.LuminTreeStorage";
        const string generic = "global::System.Collections.Generic.";
        const string culture = "global::System.Globalization.CultureInfo";
        string order = generic + (sorted ? "Comparer<" : "EqualityComparer<") + c.Key + ">.Default";
        bool compareOrder = sorted && c.Key == "string";
        bool shortKeys = !sorted && !throughInterface && c.Key == "string" && c.Supports("SeedImmutableStringKeys");

        ImmutableInterfaceOwnerFile.TextProbeGuard(w, minimum: sorted ? 16 : 8);
        if (compareOrder)
            w.Line("track = track && " + culture + ".CurrentCulture.GetType() == typeof(" + culture + ");");
        if (throughInterface)
        {
            w.Line("if (track)");
            w.Open();
        }
        w.Line("var candidate = value as " + concrete + ";");
        w.Line("if (track && value is null) " + weak + ".TryGetTarget(out candidate);");
        c.ReadPairs(() =>
        {
            if (!sorted && c.Key == "string" && c.Supports("SeededImmutableDictionary"))
                w.Line("var completed = " + tree + ".CreateSeededImmutableDictionary(pairs, length, seedKeys ? candidate : null);");
            else
                w.Line("var completed = " + tree + ".Create" + family + "(pairs, length);");
            w.Line("if (track) " + weak + ".SetTarget(completed);");
            w.Line("value = completed;");
        }, knownNonEmpty: true, readInt32Value: true, seedStringKeys: c.Key == "string",
            useStaging: !sorted && c.Supports("CollectionStaging"), readPrefix: () =>
        {
            w.Line("bool seedKeys = candidate is not null && candidate.Count == length &&");
            w.Line("    global::System.Object.ReferenceEquals(candidate.KeyComparer, " + order + ") &&");
            w.Line("    " + (shortKeys ? "(track || operationState.CanReuseEnumeratedStringKey<TLuminProfile>(candidate.KeyComparer))" : "track") + ";");
            w.Line("if (seedKeys)");
            w.Open();
            w.Line(tree + ".CopyTo(candidate!, pairs);");
            w.Line("if (track && global::System.Object.ReferenceEquals(candidate!.ValueComparer, " + generic + "EqualityComparer<" + c.Value + ">.Default))");
            w.Open();
            w.Line("bool same = true;");
            w.Line("do");
            w.Open();
            w.Line("ref var slot = ref " + c.Memory + ".Add(ref first, (nint)(uint)index);");
            w.Line(c.Key + " key = slot.Key;");
            w.Line(c.Value + " item = slot.Value;");
            c.ReadMember(c.Key, "key", readInt32: true);
            c.ReadMember(c.Value, "item", readInt32: true);
            w.Line("if (" + Different(c.Key, "key", "Key") + " || " + Different(c.Value, "item", "Value") + ")");
            w.Open();
            w.Line("slot = new " + c.Pair + "(key!, item);");
            w.Line("index++;");
            w.Line("same = false;");
            w.Line("break;");
            w.Close();
            w.Close();
            w.Line("while (++index < length);");
            if (compareOrder)
                VerifyOrder(w, order);
            w.Line("if (same)");
            w.Open();
            w.Line("value = candidate;");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
            w.Close();
            w.Close();
        });
        if (throughInterface)
        {
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }

        static string Different(string type, string local, string field) => type == "string" ?
            "!global::System.Object.ReferenceEquals(" + local + ", slot." + field + ")" :
            GenericFormatterReuse.IsUnmanagedPlaceholder(type) ?
                "!global::System.Collections.Generic.EqualityComparer<" + type + ">.Default.Equals(" + local + ", slot." + field + ")" :
                local + " != slot." + field;
    }

    /// <summary>Rechecks string key order because the current culture can differ from the construction culture.</summary>
    /// <param name="w">The destination formatter writer.</param>
    /// <param name="order">The default comparer for the key type.</param>
    /// <param name="count">The number of decoded pairs.</param>
    internal static void VerifyOrder(CodeWriter w, string order, string count = "length")
    {
        w.Line("if (same)");
        w.Open();
        w.Line("var comparer = " + order + ";");
        w.Line("for (int j = 1; j < " + count + "; j++)");
        w.Open();
        w.Line("if (comparer.Compare(pairs[j - 1].Key, pairs[j].Key) >= 0)");
        w.Open();
        w.Line("same = false;");
        w.Line("break;");
        w.Close();
        w.Close();
        w.Close();
    }
}
