using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ReadOnlyObservableCollection&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>The write is the shared wrapper write. The read fills the exactly sized list of a new observable collection in place
/// and wraps it; the JSON read stages its elements in that observable collection.</remarks>
internal static class ReadOnlyObservableCollectionOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(WrapperTraversal.WriteRoot, Read, "staged.Add(item);",
        PrepareJson,
        c => c.W.Line("value = new " + c.Sequence + "(staged);"),
        jsonAddBody: c => WrapperTraversal.AppendObservable(c, "staged"), readInlining: "NoInlining", outlineJson: true,
        jsonObservableBacking: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec, inlineRawRead: true);

    /// <summary>Handles prepare JSON for <c>ReadOnlyObservableCollectionOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void PrepareJson(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("var staged = new global::System.Collections.ObjectModel.ObservableCollection<" + c.Scalar + ">();");
        if (c.Counted || !c.Supports("WrapperJsonStorage"))
        {
            WrapperTraversal.SizeObservableJson(c, "staged");
            return;
        }

        string capacity = WrapperTraversal.JsonCapacity(c);
        if (capacity.Length != 0)
            w.Line("int capacity = " + capacity + ";");
        // The exact observable stays private until the read-only wrapper is created after the loop.
        w.Line("var backing = global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<" + c.Scalar +
            ">(staged) as global::System.Collections.Generic.List<" + c.Scalar + ">;");
        if (capacity.Length != 0)
        {
            w.Line("if (capacity > 0 && backing is not null)");
            w.Indented(() => w.Line("backing.Capacity = capacity;"));
        }
    }

    /// <summary>Handles read for <c>ReadOnlyObservableCollectionOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        string t = c.Scalar;
        string observable = "global::System.Collections.ObjectModel.ObservableCollection<" + t + ">";
        w.Line("var observable = new " + observable + "();");
        w.Line("var view = global::LuminPack.Code.LuminPackMarshal.As<" + observable + ", global::LuminPack.Code.ObservableCollectionView<" + t + ">>(ref observable);");
        if (!c.Counted && !c.ContiguousLayout && t != "bool" && c.Supports("ReadInitialListBlock"))
        {
            w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryReadInitialListBlock(ref operationState, view.items!, length))");
            w.Open();
            w.Line("value = new " + c.Sequence + "(observable);");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("var span = global::LuminPack.Code.LuminPackMarshal.GetListSpan(view.items!, length);");
        if (c.Text && c.Supports("WrapperJsonStorage"))
            WrapperTraversal.ReadObservableStrings(c, mutable: false);
        w.Line("if (length != 0)");
        w.Open();
        WrapperTraversal.ReadSpan(c, "span");
        w.Close();
        w.Line("value = new " + c.Sequence + "(observable);");
    }
}
