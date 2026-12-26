using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Matches decoded frozen items with the wire order that produced a prior BCL result.</summary>
internal static class FrozenOrderEmitter
{
    /// <summary>Gets the candidate only for known callback-free profiles and the same target.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="type">The closed frozen type.</param>
    /// <param name="json">Whether to check the built-in JSON profiles.</param>
    internal static void Start(CodeWriter w, string type, bool json)
    {
        if (json)
        {
            const string test = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("bool track = " + test + "LuminPackDefaultOptions) || " + test + "LuminPackUtf16LengthOptions) ||");
            w.Line("    " + test + "LuminPackUtf8LengthOptions) || " + test + "LuminPackUtf8TokenOptions) || " + test + "LuminPackUtf16TokenOptions);");
        }
        else
            ImmutableInterfaceOwnerFile.TextProbeGuard(w);
        if (!json)
            w.Line("int frozenStart = operationState.Position;");
        w.Line("global::System.ReadOnlySpan<ushort> frozenOrder = default;");
        w.Line("var frozen = track ? LuminFrozenOrder.Find<" + type + ">(value, " + (json ? "-1" : "length") + ", out frozenOrder" +
            (json ? "" : ", operationState.Buffer.Slice(frozenStart)") + ") : null;");
        w.Line("bool matching = frozen is not null;");
        w.Line("int frozenIndex = 0;");
    }

    /// <summary>Gets the next immutable string only while order and count agree.</summary>
    /// <param name="field">The public array to match.</param>
    /// <returns>The initial string for the existing element reader.</returns>
    internal static string Seed(string field) =>
        "matching && frozenIndex < frozenOrder.Length ? frozen!." + field + "[frozenOrder[frozenIndex]] : default!";

    /// <summary>Compares a decoded value or pair without using the collection's comparer.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="key">The key or element type.</param>
    /// <param name="item">The dictionary value type, or null for sets.</param>
    /// <param name="builder">The exclusive construction builder.</param>
    internal static void Compare(CodeWriter w, string key, string? item = null, string builder = "staged")
    {
        w.Line("if (matching && (frozenIndex >= frozenOrder.Length || !(" + (item == null ?
            Same(key, "item", "Items") : Same(key, "key", "Keys") + " && " + Same(item, "itemValue", "Values")) + ")))");
        w.Open();
        if (builder != "staged")
        {
            string rent = item == null ? "RentSet<" + key + ">" : "RentDictionary<" + key + ", " + item + ">";
            w.Line(builder + " = global::LuminPack.Utility.LuminFrozenConstruction." + rent + "(length);");
        }
        Replay(w, builder, item != null);
        w.Line("matching = false;");
        w.Close();
        w.Line("frozenIndex++;");

        static string Same(string type, string local, string field)
        {
            string other = "frozen!." + field + "[frozenOrder[frozenIndex]]";
            return type == "string" ? "global::System.Object.ReferenceEquals(" + local + ", " + other + ")" :
                "global::System.Collections.Generic.EqualityComparer<" + type + ">.Default.Equals(" + local + ", " + other + ")";
        }
    }

    /// <summary>Populates the builder once at the first changed or missing item.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="builder">The exclusive construction builder.</param>
    /// <param name="map">Whether the owner is a dictionary.</param>
    private static void Replay(CodeWriter w, string builder, bool map)
    {
        w.Line("for (int prior = 0; prior < frozenIndex; prior++)");
        w.Open();
        w.Line("int at = frozenOrder[prior];");
        w.Line(builder + (map ? ".Add(frozen!.Keys[at]!, frozen.Values[at]);" : ".Add(frozen!.Items[at]);"));
        w.Close();
    }

    /// <summary>Publishes only after all entries have been decoded and validated.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="builder">The exclusive builder.</param>
    /// <param name="key">The key or element type.</param>
    /// <param name="map">Whether the owner is a dictionary.</param>
    internal static void Finish(CodeWriter w, string builder, string key, bool map)
    {
        const string runtime = "global::LuminPack.Utility.LuminFrozenConstruction.";
        string family = map ? "FrozenDictionary" : "FrozenSet";
        string keys = map ? "Keys" : "Items";
        string cursor = builder + (map ? ".Keys" : "") + ".GetEnumerator()";
        w.Line("if (matching && frozenIndex == frozenOrder.Length)");
        w.Open();
        w.Line("value = frozen!;");
        w.Close();
        w.Line("else");
        w.Open();
        if (builder == "staged")
        {
            w.Line("if (matching)");
            w.Open();
            Replay(w, builder, map);
            w.Close();
        }
        w.Line("var result = global::System.Collections.Frozen." + family + ".To" + family + "(" + builder + ");");
        w.Line("if (track && frozenIndex >= 16 && frozenIndex <= 4096 && result.Count == frozenIndex)");
        w.Open();
        if (builder == "staged")
        {
            w.Line("var firstEntry = " + builder + ".GetEnumerator();");
            w.Line("firstEntry.MoveNext();");
            w.Line("int hint = " + (map ? "global::System.HashCode.Combine(firstEntry.Current.Key, firstEntry.Current.Value)" :
                "global::System.Collections.Generic.EqualityComparer<" + key + ">.Default.GetHashCode(firstEntry.Current!)") + ";");
        }
        else
        {
            w.Line("int frozenBytes = operationState.Position - frozenStart;");
            w.Line("int hint = LuminFrozenOrder.Hint(operationState.Buffer.Slice(frozenStart, frozenBytes));");
        }
        w.Line(builder == "staged" ? "if (LuminFrozenOrder.Admit(result, hint))" :
            "if (LuminFrozenOrder.Admit(result, hint, value is null ? frozenIndex : 0, frozenBytes))");
        w.Open();
        w.Line("var positions = " + runtime + "RentDictionary<" + key + ", int>(frozenIndex);");
        w.Line("try");
        w.Open();
        w.Line("LuminFrozenOrder.Remember(result, result." + keys + ".AsSpan(), " + cursor + ", positions);");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(runtime + "ReturnDictionary(positions);");
        w.Close();
        w.Close();
        w.Close();
        w.Line("value = result;");
        w.Close();
    }
}
