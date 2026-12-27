using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits the staged JSON read used by callback-free concurrent stacks.</summary>
internal static class ConcurrentStackJsonReader
{
    /// <summary>Stages decoded elements and publishes the same prefix on read failure.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="stack">The concrete stack spelling.</param>
    /// <param name="element">The element type spelling.</param>
    /// <param name="owner">The JSON element formatter.</param>
    /// <param name="reader">The JSON reader type name.</param>
    /// <param name="clear">Whether the returned array can hold references.</param>
    /// <param name="seedText">Whether a captured traversal can supply existing strings.</param>
    /// <param name="publishRange">Whether the checked publication helper is available.</param>
    /// <param name="stageIntegers">Whether the checked integer array reader is available.</param>
    /// <param name="matchTail">Whether the runtime can compare and publish a complete matching text stack.</param>
    /// <param name="freshRun">Whether the reader can decode adjacent fresh strings into a staging span.</param>
    internal static void Emit(CodeWriter w, string stack, string element, string owner, string reader, bool clear, bool seedText = false,
        bool publishRange = true, bool stageIntegers = false, bool matchTail = false, bool freshRun = false)
    {
        string pool = "global::System.Buffers.ArrayPool<" + element + ">.Shared";
        string returnItems = pool + ".Return(items, " + (clear ? "true" : "false") + ");";
        const string publish = "global::LuminPack.Code.LuminPackCollectionAccess.PublishConcurrentStack";
        if (seedText)
        {
            w.Line("bool compare = value is not null && " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true);");
            w.Line("using var snapshot = compare");
            w.Line("    ? global::LuminPack.Code.LuminPackCollectionAccess.EnumerateConcurrentStack(value!) : default;");
            if (!matchTail)
                w.Line("var prior = snapshot;");
        }
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + stack + "();"));
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
        w.Blank();
        if (stageIntegers && publishRange)
            JsonIntegerRunReader.Lease(w, element, () => w.Line(publish + "(value, runBuffer, runCount, true);"));
        w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd)");
        w.Open();
        // A concurrent push between the two original clear calls must still be cleared on success.
        w.Line("value.Clear();");
        w.Line("return;");
        w.Close();
        w.Blank();
        if (matchTail && seedText)
        {
            w.Line("ReadItems(ref reader, ref value, in snapshot, compare);");
            w.Blank();
            w.Line("static void ReadItems(scoped ref " + reader + " reader, scoped ref " + stack + " value,");
            w.Line("    in global::LuminPack.Code.LuminPackCollectionAccess.ConcurrentStackTraversal<string> snapshot, bool compare)");
            w.Open();
            w.Line("var prior = snapshot;");
            w.Line("int matched = 0;");
            w.Line("string first = default!;");
            w.Line("bool selected = " + reader + ".CanStageCollection<TLuminProfile>(includeTokens: true) && reader.CurrentTokenType != " + reader + ".JsonTokenType.ObjectEnd;");
            w.Line("if (selected)");
            w.Open();
            w.Line("compare = compare && prior.MoveNext();");
            w.Line("if (compare)");
            w.Indented(() => w.Line("first = prior.Current;"));
            w.Line(owner + ".Read<TLuminProfile>(ref reader, ref first);");
            w.Line("compare = compare && global::System.Object.ReferenceEquals(first, prior.Current);");
            w.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryReadConcurrentStackTail<TLuminProfile>(ref reader, value, in snapshot, first, out matched))");
            w.Indented(() => w.Line("return;"));
            w.Close();
            w.Line("var items = " + pool + ".Rent(global::System.Math.Max(16, matched + 1));");
        }
        else
            w.Line("var items = " + pool + ".Rent(16);");
        w.Line("int count = 0;");
        w.Line("try");
        w.Open();
        w.Line("try");
        w.Open();
        if (seedText)
        {
            w.Line("bool pending = true;");
            if (matchTail)
            {
                // Replay every consumed value before the next token can throw and expose the completed prefix.
                w.Line("if (selected)");
                w.Open();
                w.Line("items[count++] = first;");
                w.Line("while (count <= matched)");
                w.Open();
                w.Line("prior.MoveNext();");
                w.Line("items[count++] = prior.Current;");
                w.Close();
                w.Line("pending = reader.Read<TLuminProfile>();");
                w.Close();
            }
            w.Line("while (" + (matchTail ? "pending && " : "") + "compare && reader.CurrentTokenType != " + reader + ".JsonTokenType.ArrayEnd &&");
            w.Line("    reader.CurrentTokenType != " + reader + ".JsonTokenType.ObjectEnd && prior.MoveNext())");
            w.Open();
            w.Line("string item = prior.Current;");
            w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
            Stage();
            w.Line("compare = global::System.Object.ReferenceEquals(item, prior.Current);");
            w.Line("pending = reader.Read<TLuminProfile>();");
            w.Line("if (!pending)");
            w.Indented(() => w.Line("break;"));
            w.Close();
            w.Line("if (pending)");
            w.Open();
        }
        w.Line("do");
        w.Open();
        w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd)");
        w.Indented(() => w.Line("break;"));
        w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd)");
        w.Indented(() => w.Line("continue;"));
        if (freshRun)
        {
            w.Line("if (count < items.Length)");
            w.Open();
            w.Line("int taken = reader.ReadFreshStringRun<TLuminProfile>(new global::System.Span<string>(items, count, items.Length - count));");
            w.Line("if (taken != 0)");
            w.Open();
            w.Line("count += taken;");
            w.Line("continue;");
            w.Close();
            w.Close();
        }
        w.Line(element + " item = default!;");
        w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
        Stage();
        w.Close();
        w.Line("while (reader.Read<TLuminProfile>());");
        if (seedText)
            w.Close();
        w.Close();
        w.Line("catch (global::System.Exception error)");
        w.Open();
        if (publishRange)
            w.Line(publish + "(value, items, count, false);");
        else
            w.Line("if (count != 0) value.PushRange(items, 0, count);");
        w.Line("global::LuminPack.Code.LuminPackExceptionHelper.Rethrow(error);");
        w.Close();
        if (publishRange)
            w.Line(publish + "(value, items, count, true);");
        else
        {
            w.Line("global::System.Array.Reverse(items, 0, count);");
            w.Line("value.Clear();");
            w.Line("if (count != 0) value.PushRange(items, 0, count);");
        }
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(returnItems);
        w.Close();

        if (matchTail && seedText)
            w.Close();

        void Stage()
        {
            w.Line("if (count == items.Length)");
            w.Open();
            w.Line("var larger = " + pool + ".Rent(checked(count * 2));");
            w.Line("global::System.Array.Copy(items, larger, count);");
            w.Line(returnItems);
            w.Line("items = larger;");
            w.Close();
            w.Line("global::System.Runtime.CompilerServices.Unsafe.Add(ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items), (nint)(uint)count++) = item;");
        }
    }
}
