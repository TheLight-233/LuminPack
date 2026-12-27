using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Shares optional JSON string reads between concrete and interface collection owners.</summary>
internal static class JsonStringRunReader
{
    /// <summary>Selects checked lookahead with a verified prefix when the owner has exact string slots.</summary>
    /// <param name="match">Whether the runtime supplies the prefix reader.</param>
    /// <param name="prior">The available string array or span.</param>
    /// <returns>The array count expression, declaring a matched prefix on the specialized path.</returns>
    internal static string CountArray(bool match, string prior) => match
        ? "reader.CountAndMatchStringArray<TLuminProfile>(" + prior + ", out int matched)"
        : "reader.CountArrayElements<TLuminProfile>()";

    /// <summary>Uses the existing array slots after the caller has proved the array type and count.</summary>
    /// <param name="w">The source writer inside the indexed loop.</param>
    /// <param name="slots">The span expression starting at the first unread element.</param>
    internal static void ArraySlots(CodeWriter w, string slots)
    {
        w.Line("int taken = reader.ReadExistingStringRun<TLuminProfile>(" + slots + ");");
        // The loop increment accounts for the last completed slot.
        w.Line("if (taken != 0) { index += taken - 1; continue; }");
    }

    /// <summary>Uses the exact list operation available for the existing prefix or appended suffix.</summary>
    /// <param name="w">The source writer inside the token loop.</param>
    /// <param name="profile">The current profile type parameter.</param>
    /// <param name="list">The exact list destination.</param>
    /// <param name="fresh">Whether the runtime accepts fresh string appends.</param>
    /// <param name="existing">Whether the runtime accepts indexed string replacements.</param>
    internal static void ListSlots(CodeWriter w, string profile, string list, bool fresh, bool existing)
    {
        if (fresh)
        {
            w.Line("if (count == " + list + ".Count)");
            w.Open();
            w.Line("int taken = reader.ReadFreshStringRun<" + profile + ">(" + list + ");");
            w.Line("if (taken != 0) { count += taken; continue; }");
            w.Close();
        }
        if (existing)
        {
            w.Line(fresh ? "else" : "if (count < " + list + ".Count)");
            w.Open();
            w.Line("int taken = reader.ReadExistingStringRun<" + profile + ">(" + list + ", count);");
            w.Line("if (taken != 0) { count += taken; continue; }");
            w.Close();
        }
    }

    /// <summary>Decodes one literal at a time so the caller can insert it before selecting another token.</summary>
    /// <param name="w">The source writer at the beginning of the element loop.</param>
    /// <param name="reader">The active JSON reader type.</param>
    /// <param name="owner">The ordinary string element formatter.</param>
    /// <param name="seed">The previous string, evaluated only after selecting an element.</param>
    internal static void ReadLiteral(CodeWriter w, string reader, string owner, string seed)
    {
        SelectLiteral(w, reader);
        ReadSelectedLiteral(w, owner, seed);
    }

    /// <summary>Selects the next complete literal or leaves a normal element token for its formatter.</summary>
    /// <param name="w">The source writer inside the array loop.</param>
    /// <param name="reader">The active JSON reader type.</param>
    /// <param name="batch">An optional condition for selecting an initialized or fresh run instead.</param>
    internal static void SelectLiteral(CodeWriter w, string reader, string? batch = null)
    {
        if (batch != null)
        {
            w.Line("global::System.ReadOnlySpan<char> literal = default;");
            w.Line("bool direct = !(" + batch + ") && reader.TryReadNextStringLiteral<TLuminProfile>(out literal);");
        }
        else
            w.Line("bool direct = reader.TryReadNextStringLiteral<TLuminProfile>(out var literal);");
        w.Line("if (!direct)");
        w.Open();
        w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd)");
        w.Indented(() => w.Line("break;"));
        w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd)");
        w.Indented(() => w.Line("continue;"));
        w.Close();
    }

    /// <summary>Retains an equal seed for an already selected literal or calls the ordinary formatter.</summary>
    /// <param name="w">The source writer inside the array loop.</param>
    /// <param name="owner">The generated string reader.</param>
    /// <param name="seed">The verified initialized string expression.</param>
    internal static void ReadSelectedLiteral(CodeWriter w, string owner, string seed)
    {
        w.Line("string item = " + seed + ";");
        w.Line("if (direct)");
        w.Open();
        w.Line("if (item is null || !global::System.MemoryExtensions.SequenceEqual<char>(literal, global::System.MemoryExtensions.AsSpan(item)))");
        w.Indented(() => w.Line("item = new string(literal);"));
        w.Close();
        w.Line("else");
        w.Indented(() => w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);"));
    }
}
