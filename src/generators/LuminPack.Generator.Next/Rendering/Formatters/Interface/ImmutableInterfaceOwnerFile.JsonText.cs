using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

internal static partial class ImmutableInterfaceOwnerFile
{
    /// <summary>Chooses an exact immutable candidate without forcing a queue reversal.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="concrete">The framework type of a completed read.</param>
    /// <param name="weak">The weak candidate shared by concrete and interface readers.</param>
    private static void BeginJsonText(EnumerableOwnerContext c, string family, string concrete, string weak)
    {
        var w = c.W;
        const string reader = "global::LuminPack.Core.LuminPackJsonReader";
        string strict = c.Supports("StrictJsonTextCandidate") ? " || " + reader + ".IsBuiltInStrictJson<TLuminProfile>()" : "";
        w.Line("bool track = " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true)" + strict + ";");
        w.Line("var candidate = track ? value as " + concrete + " : null;");
        w.Line("if (track && value is null) " + weak + ".TryGetTarget(out candidate);");
        if (family is "ImmutableHashSet" or "ImmutableSortedSet")
        {
            string comparer = family == "ImmutableHashSet" ? "EqualityComparer" : "Comparer";
            w.Line("int initialized = 0, seeded = 0;");
            w.Line("bool same = candidate is { Count: > 0 and <= 4096 } &&");
            w.Indented(() => w.Line("global::System.Object.ReferenceEquals(candidate.KeyComparer, global::System.Collections.Generic." + comparer + "<string>.Default);"));
            return;
        }
        if (family == "ImmutableList")
        {
            w.Line("int seeded = 0;");
            w.Line("int edited = -1;");
            w.Line("bool same = candidate is { Count: > 0 and <= 4096 };");
            return;
        }

        if (family == "ImmutableQueue")
        {
            w.Line(Namespace + "ImmutableStack<string>? remaining = null;");
            w.Line("if (candidate is not null && global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(");
            w.Line("    candidate, out var front, out var back, out _) && back!.IsEmpty)");
            w.Indented(() => w.Line("remaining = front;"));
        }
        else
            w.Line("var remaining = candidate;");
        w.Line("bool same = remaining is not null;");
        w.Line("var replay = remaining;");
        w.Line("var suffix = remaining;");
        w.Line("int prefix = 0;");
    }

    /// <summary>Reads against the candidate before the shared staging loop grows or appends.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="owner">The ordinary string formatter.</param>
    /// <param name="pool">The staging owner for initialized references.</param>
    private static void BeginJsonTextLoop(EnumerableOwnerContext c, string family, string reader, string owner, string pool)
    {
        var w = c.W;
        bool list = family == "ImmutableList";
        bool literal = c.Supports("ReadJsonStringLiteral");
        string? batch = !literal || !c.Supports("ReadJsonTextSuffix") ? null :
            list ? "!same && count < capacity" : "remaining is null && count < capacity";
        w.Line("while (true)");
        w.Open();
        if (list && c.Supports("MatchJsonSpan"))
        {
            w.Line("if (same && count < seeded)");
            w.Indented(() => w.Line("count += reader.ReadMatchingStringRun<TLuminProfile>(new global::System.ReadOnlySpan<string>(items!, count, seeded - count));"));
        }
        if (!list && c.Supports("MatchJsonStack"))
        {
            w.Line("if (same && count > 0 && remaining is { IsEmpty: false })");
            w.Indented(() => w.Line("count += reader.ReadMatchingStackRun<TLuminProfile>(ref remaining);"));
        }
        if (literal)
            JsonStringRunReader.SelectLiteral(w, reader, batch);
        else
        {
            w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd) break;");
            w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd) continue;");
        }
        if (batch != null)
            ReadJsonSuffix(w, batch, list);
        if (list)
            w.Line("string? prior = count < seeded ? items![count] : same && count < candidate!.Count ? candidate[count] : null;");
        else
        {
            w.Line("string? prior = null;");
            w.Line("if (remaining is { IsEmpty: false })");
            w.Open();
            w.Line("prior = remaining.Peek();");
            w.Line("remaining = remaining.Pop();");
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("remaining = null;");
            w.Line("same = false;");
            w.Close();
        }
        if (literal)
            JsonStringRunReader.ReadSelectedLiteral(w, owner, "prior!");
        else
        {
            w.Line("string item = prior!;");
            w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
        }
        if (list)
            StageJsonListItem(w, pool);
        else
        {
            w.Line("if (!global::System.Object.ReferenceEquals(prior, item))");
            w.Open();
            // Two immediate differences make probing the entire chain expensive on unrelated inputs.
            w.Line("if (count == 1 && prefix == 1) remaining = null;");
            w.Line("same = false;");
            w.Line("suffix = remaining;");
            w.Line("prefix = count + 1;");
            w.Close();
            w.Line("if (same) { count++; continue; }");
            w.Line("if (items is null && count > 0)");
            w.Open();
            ReplayJsonPrefix(w, pool, true);
            w.Close();
        }
    }

    /// <summary>Checks the previous set in enumeration order, then stages the first differing suffix.</summary>
    /// <param name="c">The closed default-comparer set owner.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="owner">The ordinary string formatter.</param>
    /// <param name="pool">The staging owner for initialized references.</param>
    private static void BeginJsonSetLoop(EnumerableOwnerContext c, string reader, string owner, string pool)
    {
        var w = c.W;
        w.Line("if (same)");
        w.Open();
        w.Line("initialized = seeded = candidate!.Count;");
        w.Line("items = " + pool + ".Rent(seeded);");
        w.Line("capacity = items.Length;");
        w.Line("first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
        w.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(candidate, items);");
        // Probe only the initial window. Repeated misses on escaped strings should not rescan the entire set.
        w.Line("if (seeded > 4)");
        w.Indented(() => w.Line("count = reader.ReadMatchingStringRun<TLuminProfile>(new global::System.ReadOnlySpan<string>(items, 0, seeded));"));
        w.Close();
        w.Line("while (true)");
        w.Open();
        w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd) break;");
        w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd) continue;");
        ReadJsonSuffix(w, "!same && count < capacity", list: true);
        w.Line("string? prior = count < seeded ? items![count] : null;");
        w.Line("string item = prior!;");
        w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
        w.Line("if (same && count < seeded && global::System.Object.ReferenceEquals(prior, item)) { count++; continue; }");
        w.Line("same = false;");
        // An unrelated first entry often means a different hash order. Keep the original clear boundary.
        w.Line("if (count == 0) seeded = 0;");
    }

    /// <summary>Verifies the complete candidate and the current default ordering before sharing a set.</summary>
    /// <param name="w">The writer after staging all input tokens.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="sorted">Whether the set relies on the current culture.</param>
    private static void FinishJsonSet(CodeWriter w, string reader, bool sorted)
    {
        w.Line("bool complete = reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd;");
        w.Line("if (same && complete && count == seeded)");
        w.Open();
        if (sorted)
        {
            w.Line("var comparison = global::System.Globalization.CultureInfo.CurrentCulture.CompareInfo;");
            w.Line("for (int i = 1; i < count; i++)");
            w.Indented(() => w.Line("if (comparison.Compare(items![i - 1], items[i]) >= 0) { same = false; break; }"));
            w.Line("if (same) { value = candidate!; return; }");
        }
        else
        {
            w.Line("value = candidate!;");
            w.Line("return;");
        }
        w.Close();
        w.Line("bool remember = track && complete && count <= 4096 && (value is null || count >= 16);");
    }

    /// <summary>Decodes a changed sequence after a single edit or chain reuse is no longer possible.</summary>
    /// <param name="w">The source writer inside the selected token loop.</param>
    /// <param name="batch">The condition for a bounded run in the current staging lease.</param>
    /// <param name="list">Whether the lease may still contain initialized slots.</param>
    private static void ReadJsonSuffix(CodeWriter w, string batch, bool list)
    {
        w.Line("if (" + batch + ")");
        w.Open();
        w.Line("int taken;");
        if (list)
        {
            w.Line("if (count < seeded)");
            w.Indented(() => w.Line("taken = reader.ReadExistingStringRun<TLuminProfile>(new global::System.Span<string>(items!, count, seeded - count));"));
            w.Line("else");
            w.Open();
        }
        // A strict decoder may throw after filling part of the run. Clear every exposed slot on failure.
        w.Line("int saved = count;");
        w.Line("count = capacity;");
        w.Line("taken = reader.ReadFreshStringRun<TLuminProfile>(new global::System.Span<string>(items!, saved, capacity - saved));");
        w.Line("count = saved;");
        if (list)
            w.Close();
        w.Line("if (taken != 0) { count += taken; continue; }");
        w.Close();
    }

    /// <summary>Copies a bounded tree only after observing a matching first or second element.</summary>
    /// <param name="w">The source writer after one element has been decoded.</param>
    /// <param name="pool">The staging owner for initialized references.</param>
    private static void StageJsonListItem(CodeWriter w, string pool)
    {
        w.Line("if (!global::System.Object.ReferenceEquals(prior, item))");
        w.Open();
        w.Line("if (edited < 0) edited = count;");
        w.Line("else same = false;");
        w.Close();
        w.Line("else if (same && count < candidate!.Count)");
        w.Open();
        w.Line("if (seeded == 0)");
        w.Open();
        w.Line("if (count == 0)");
        w.Open();
        w.Line("items = " + pool + ".Rent(candidate.Count);");
        w.Line("capacity = items.Length;");
        w.Line("first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
        w.Close();
        // The first value may have changed. A later copy must not undo that edit.
        w.Line("string? saved = count > 0 ? items![0] : null;");
        w.Line("seeded = candidate.Count;");
        w.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(candidate, items!);");
        w.Line("if (count > 0) items![0] = saved!;");
        w.Close();
        w.Line("count++;");
        w.Line("continue;");
        w.Close();
        w.Line("else if (count < seeded) { count++; continue; }");
    }

    /// <summary>Stages only the verified prefix when a chain changes or closes early.</summary>
    /// <param name="w">The source writer at the first difference or end of input.</param>
    /// <param name="pool">The staging owner for initialized references.</param>
    /// <param name="append">Whether the next decoded element needs another slot.</param>
    private static void ReplayJsonPrefix(CodeWriter w, string pool, bool append)
    {
        w.Line("items = " + pool + ".Rent(" + (append ? "checked(count + 1)" : "count") + ");");
        if (append)
            w.Line("capacity = items.Length;");
        w.Line("first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
        w.Line("for (int i = 0; i < count; i++)");
        w.Open();
        w.Line("items[i] = replay!.Peek();");
        w.Line("replay = replay.Pop();");
        w.Close();
    }

    /// <summary>Publishes only complete matches and retains a verified suffix when possible.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="reader">The JSON reader type.</param>
    /// <param name="pool">The staging owner for initialized references.</param>
    /// <param name="weak">The weak candidate slot for this framework type.</param>
    private static void FinishJsonText(EnumerableOwnerContext c, string family, string reader, string pool, string weak)
    {
        var w = c.W;
        bool list = family == "ImmutableList";
        string end = "reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd";
        string exact = list ? "(edited < 0 || count > 1) && count == candidate!.Count" : "remaining!.IsEmpty";
        w.Line("bool remember = track && (count >= 16 || value is null);");
        w.Line("if (same && " + exact + " && " + end + ")");
        w.Open();
        if (list)
        {
            w.Line("if (edited >= 0)");
            w.Open();
            w.Line("var updated = candidate!.SetItem(edited, items![edited]);");
            w.Line("value = updated;");
            w.Line("if (remember) " + weak + ".SetTarget(updated);");
            w.Line("return;");
            w.Close();
        }
        w.Line("value = candidate!;");
        w.Line("return;");
        w.Close();
        if (list)
            return;

        w.Line("if (items is null)");
        w.Open();
        ReplayJsonPrefix(w, pool, false);
        w.Close();
        if (family == "ImmutableStack" || c.Supports("ImmutableTextQueueConstruction"))
            w.Line("bool share = remaining is { IsEmpty: true } && suffix is { IsEmpty: false } && prefix > 0 && " + end + ";");
    }
}
