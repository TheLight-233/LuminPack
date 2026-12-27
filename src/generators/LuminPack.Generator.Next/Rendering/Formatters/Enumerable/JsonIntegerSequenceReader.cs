using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Publishes verified integer runs into mutable collections and their standard interfaces.</summary>
internal static class JsonIntegerSequenceReader
{
    private const string Access = "global::LuminPack.Code.LuminPackCollectionAccess.";

    /// <summary>Selects storage only for a callback-free framework element.</summary>
    /// <param name="set">The formatter contracts.</param>
    /// <param name="c">The collection owner.</param>
    /// <param name="kind">The collection family.</param>
    /// <param name="sequenceInterface">Whether an exact array or list can be reused.</param>
    /// <param name="setInterface">Whether to construct an independent set.</param>
    internal static void Emit(SharedFormatterSet set, EnumerableOwnerContext c, CollectionKind kind, bool sequenceInterface, bool setInterface)
    {
        string element = c.Scalar;
        string type = c.Sequence;
        if (!JsonIntegerRunReader.Supports(set, type, element))
            return;
        var w = c.W;
        int localSlots = JsonIntegerRunReader.LocalSlots(set, type, element);
        string exact = "(value is null || value.GetType() == typeof(" + type + ")) && ";
        if (kind == CollectionKind.Wrapper)
            WrapperJsonIntegerReader.Emit(c, set.FindFormatter(type)?.Definition, localSlots);
        else if (sequenceInterface)
            JsonIntegerRunReader.Lease(w, element, () => Interface(w, element, c.Supports("JsonListCommit")), localSlots: localSlots);
        else if (setInterface || kind == CollectionKind.HashSet)
        {
            string guard = setInterface ? "" : "(value is null || (value.GetType() == typeof(" + type +
                ") && global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.EqualityComparer<" +
                element + ">.Default))) && ";
            JsonIntegerRunReader.Lease(w, element, () => Set(w, element, setInterface), guard, localSlots: localSlots);
        }
        else if (kind == CollectionKind.Queue && c.QueueRefill)
            JsonIntegerRunReader.Lease(w, element, () => Queue(w, type), exact, localSlots: localSlots);
        else if (kind == CollectionKind.Linked && LinkedListOwnerFile.CanReuseJsonNodes(c))
            JsonIntegerRunReader.Lease(w, element, () => Linked(w, type), exact, localSlots: localSlots);
    }

    /// <summary>Refills exact mutable storage and replaces other implementations with a list.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="element">The element type.</param>
    /// <param name="commitList">Whether the runtime can commit directly to the list backing.</param>
    private static void Interface(CodeWriter w, string element, bool commitList)
    {
        string list = "global::System.Collections.Generic.List<" + element + ">";
        w.Line("if (value is " + element + "[] runArray && runArray.Length == runCount && runArray.GetType() == typeof(" + element + "[]))");
        w.Indented(() => w.Line("run.CopyTo(runArray);"));
        w.Line("else");
        if (commitList)
        {
            w.Indented(() => w.Line("value = global::LuminPack.Code.LuminPackMarshal.CommitJsonList(value as " + list + ", run);"));
            return;
        }
        w.Open();
        w.Line("var runList = value as " + list + ";");
        w.Line("if (runList is null || runList.GetType() != typeof(" + list + "))");
        w.Indented(() => w.Line("runList = new " + list + "(runCount);"));
        w.Line("run.CopyTo(global::LuminPack.Code.LuminPackMarshal.GetListSpan(runList, runCount));");
        w.Line("value = runList;");
        w.Close();
    }

    /// <summary>Uses ordinary insertion to retain duplicate and version semantics.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="element">The element type.</param>
    /// <param name="independent">Whether the interface requires a new instance.</param>
    private static void Set(CodeWriter w, string element, bool independent)
    {
        string create = "new global::System.Collections.Generic.HashSet<" + element + ">(runCount <= 4096 ? runCount : 0)";
        if (independent)
            w.Line("var runSet = " + create + ";");
        else
        {
            w.Line("if (value is null) value = " + create + ";");
            w.Line("else value.Clear();");
            w.Line("var runSet = value;");
        }
        w.Line("foreach (var item in run) runSet.Add(item);");
        if (independent)
            w.Line("value = runSet;");
    }

    /// <summary>Restores dequeue order in a validated queue or falls back to enqueue.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="type">The exact queue type.</param>
    private static void Queue(CodeWriter w, string type)
    {
        w.Line("if (value is null) value = new " + type + "(runCount);");
        w.Line("else value.Clear();");
        w.Line("var runSlots = " + Access + "PrepareQueueRefill(value, runCount);");
        w.Line("if (!runSlots.IsEmpty)");
        w.Open();
        w.Line("run.CopyTo(runSlots);");
        w.Line(Access + "CompleteQueueRefill(value, runCount);");
        w.Close();
        w.Line("else");
        w.Indented(() => w.Line("foreach (var item in run) value.Enqueue(item);"));
    }

    /// <summary>Preserves reusable nodes and invalidates any enumerator held before the refill.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="type">The exact list type.</param>
    private static void Linked(CodeWriter w, string type)
    {
        w.Line("value ??= new " + type + "();");
        w.Line("var runNode = value.First;");
        w.Line("if (runNode is not null)");
        w.Open();
        w.Line("value.Remove(runNode);");
        w.Line("value.AddFirst(runNode);");
        w.Close();
        w.Line("foreach (var item in run)");
        w.Open();
        w.Line("if (runNode is null) value.AddLast(item);");
        w.Line("else");
        w.Open();
        w.Line("runNode.Value = item;");
        w.Line("runNode = runNode.Next;");
        w.Close();
        w.Close();
        w.Line("while (value.Count > runCount) value.RemoveLast();");
    }
}
