using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Matches decoded frozen items with the wire order that produced a prior BCL result.</summary>
internal static class FrozenOrderEmitter
{
    /// <summary>Gets the candidate only for known callback-free profiles and the same target.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="type">The closed frozen type.</param>
    /// <param name="json">Whether to check the built-in JSON profiles.</param>
    /// <param name="strict">Whether Core exposes the exact built-in strict profile check.</param>
    internal static void Start(CodeWriter w, string type, bool json, bool strict = false)
    {
        if (json)
        {
            const string test = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("bool track = " + test + "LuminPackDefaultOptions) || " + test + "LuminPackUtf16LengthOptions) ||");
            w.Line("    " + test + "LuminPackUtf8LengthOptions) || " + test + "LuminPackUtf8TokenOptions) || " + test + "LuminPackUtf16TokenOptions)" +
                (strict ? " || global::LuminPack.Core.LuminPackJsonReader.IsBuiltInStrictJson<TLuminProfile>();" : ";"));
        }
        else
            ImmutableInterfaceOwnerFile.TextProbeGuard(w);
        string input = json ? "reader" : "operationState";
        w.Line("int frozenStart = " + input + ".Position;");
        w.Line("global::System.ReadOnlySpan<ushort> frozenOrder = default;");
        w.Line("var frozen = track ? LuminFrozenOrder.Find<" + type + ">(value, " + (json ? "-1" : "length") + ", out frozenOrder" +
            ", " + input + ".Buffer.Slice(frozenStart)) : null;");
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
        Replay(w, builder, key, item);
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

    /// <summary>Reads adjacent JSON strings in the checked input order after the first selected token.</summary>
    /// <param name="w">The current set loop.</param>
    internal static void ReadSetLiterals(CodeWriter w)
    {
        w.Line("while (reader.TryReadNextStringLiteral<TLuminProfile>(out var literal))");
        w.Open();
        w.Line("if (matching)");
        w.Open();
        w.Line("if (frozenIndex < frozenOrder.Length && frozen!.Items[frozenOrder[frozenIndex]] is { } seed &&");
        w.Line("    global::System.MemoryExtensions.SequenceEqual<char>(literal, global::System.MemoryExtensions.AsSpan(seed)))");
        w.Open();
        w.Line("frozenIndex++;");
        w.Line("continue;");
        w.Close();
        Replay(w, "staged", "string", null);
        w.Line("matching = false;");
        w.Close();
        w.Line("staged.Add(new string(literal));");
        w.Line("frozenIndex++;");
        w.Close();
    }

    /// <summary>Rents and populates the builder once at the first changed or missing item.</summary>
    /// <param name="w">The formatter body.</param>
    /// <param name="builder">The exclusive construction builder.</param>
    /// <param name="key">The key or element type.</param>
    /// <param name="item">The value type for a dictionary, otherwise null.</param>
    private static void Replay(CodeWriter w, string builder, string key, string? item)
    {
        bool map = item != null;
        string rent = map ? "RentDictionary<" + key + ", " + item + ">" : "RentSet<" + key + ">";
        string capacity = builder == "staged" ? "frozenOrder.Length" : "length";
        w.Line(builder + " = global::LuminPack.Utility.LuminFrozenConstruction." + rent + "(" + capacity + ");");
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
    /// <param name="item">The value type for a dictionary, otherwise null.</param>
    internal static void Finish(CodeWriter w, string builder, string key, string? item = null)
    {
        bool map = item != null;
        bool json = builder == "staged";
        const string runtime = "global::LuminPack.Utility.LuminFrozenConstruction.";
        string family = map ? "FrozenDictionary" : "FrozenSet";
        string keys = map ? "Keys" : "Items";
        string cursor = builder + (map ? ".Keys" : "") + ".GetEnumerator()";
        if (json)
        {
            const string token = "global::LuminPack.Core.LuminPackJsonReader.JsonTokenType.";
            w.Line("bool complete = reader.CurrentTokenType is " + token + "ArrayEnd" + (map ? " or " + token + "ObjectEnd;" : ";"));
        }
        w.Line("if (matching && frozenIndex == frozenOrder.Length" + (json ? " && complete" : "") + ")");
        w.Open();
        w.Line("value = frozen!;");
        w.Close();
        w.Line("else");
        w.Open();
        if (json)
        {
            w.Line("if (matching)");
            w.Open();
            Replay(w, builder, key, item);
            w.Close();
        }
        w.Line("var result = global::System.Collections.Frozen." + family + ".To" + family + "(" + builder + ");");
        string admission = json ? "complete && frozenIndex > 0" : "frozenIndex >= 16";
        w.Line("if (track && " + admission + " && frozenIndex <= 4096 && result.Count == frozenIndex)");
        w.Open();
        string input = json ? "reader" : "operationState";
        w.Line("int frozenBytes = " + input + ".Position - frozenStart;");
        w.Line("int hint = LuminFrozenOrder.Hint(" + input + ".Buffer.Slice(frozenStart, frozenBytes));");
        w.Line("if (LuminFrozenOrder.Admit(result, hint, frozenIndex, frozenBytes))");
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
