namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Publishes complete integer runs to list-backed framework wrappers.</summary>
internal static class WrapperJsonIntegerReader
{
    private const string Access = "global::LuminPack.Code.LuminPackCollectionAccess.";
    private const string Marshal = "global::LuminPack.Code.LuminPackMarshal.";

    /// <summary>Checks the receiver before attempting a staged read, preserving all user insertion boundaries.</summary>
    /// <param name="c">The generated wrapper owner.</param>
    /// <param name="definition">The open framework type name.</param>
    /// <param name="localSlots">Private integer slots available before renting a buffer.</param>
    internal static void Emit(EnumerableOwnerContext c, string? definition, int localSlots)
    {
        var w = c.W;
        string list = "global::System.Collections.Generic.List<" + c.Scalar + ">";
        const string mutable = "(value is null || priorItems is not null) && ";
        switch (definition)
        {
            case "System.Collections.ObjectModel.Collection" when c.Supports("WrapperJsonStorage"):
                // Storage discovery may unwrap several layers. Only the direct exact list accepts a refill.
                w.Line(list + "? priorItems = null;");
                w.Line("if (value is not null && value.GetType() == typeof(" + c.Sequence + ") &&");
                w.Line("    " + Access + "GetSequenceStorage<" + c.Scalar + ">(value) is " + list + " wrapperList &&");
                w.Line("    global::System.Object.ReferenceEquals(wrapperList, " + Marshal + "As<" + c.Sequence +
                    ", global::LuminPack.Code.CollectionView<" + c.Scalar + ">>(ref value).items))");
                w.Indented(() => w.Line("priorItems = wrapperList;"));
                JsonIntegerRunReader.Lease(w, c.Scalar, () =>
                {
                    w.Line("if (value is null)");
                    w.Indented(() => w.Line("value = new " + c.Sequence + "(priorItems = new " + list + "(runCount));"));
                    w.Line("else");
                    w.Indented(() => w.Line("priorItems!.Clear();"));
                    Copy("priorItems!");
                }, mutable, localSlots: localSlots);
                break;
            case "System.Collections.ObjectModel.ObservableCollection" when c.Supports("UnobservedObservableList"):
                w.Line("var priorItems = value is null ? null : " + Access + "GetUnobservedObservableList(value);");
                JsonIntegerRunReader.Lease(w, c.Scalar, () =>
                {
                    w.Line("if (value is null)");
                    w.Open();
                    w.Line("value = new " + c.Sequence + "();");
                    w.Line("priorItems = " + Access + "GetUnobservedObservableList(value);");
                    w.Close();
                    w.Line("else");
                    w.Indented(() => w.Line("priorItems!.Clear();"));
                    w.Line("if (priorItems is not null)");
                    w.Indented(() => Copy("priorItems"));
                    w.Line("else");
                    w.Indented(() => w.Line("foreach (var element in run) value.Add(element);"));
                }, mutable, localSlots: localSlots);
                break;
            case "System.Collections.ObjectModel.ReadOnlyCollection":
                JsonIntegerRunReader.Lease(w, c.Scalar, () =>
                {
                    w.Line("var runItems = new " + list + "(runCount);");
                    Copy("runItems");
                    w.Line("value = new " + c.Sequence + "(runItems);");
                }, localSlots: localSlots);
                break;
            case "System.Collections.ObjectModel.ReadOnlyObservableCollection" when c.Supports("WrapperJsonStorage"):
                JsonIntegerRunReader.Lease(w, c.Scalar, () =>
                {
                    w.Line("var runItems = new global::System.Collections.ObjectModel.ObservableCollection<" + c.Scalar + ">();");
                    w.Line("if (" + Access + "GetSequenceStorage<" + c.Scalar + ">(runItems) is " + list + " runList)");
                    w.Indented(() => Copy("runList"));
                    w.Line("else");
                    w.Indented(() => w.Line("foreach (var element in run) runItems.Add(element);"));
                    w.Line("value = new " + c.Sequence + "(runItems);");
                }, localSlots: localSlots);
                break;
            case "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder":
                JsonIntegerRunReader.Lease(w, c.Scalar, () =>
                {
                    w.Line("if (value is null)");
                    w.Indented(() => w.Line("value = new " + c.Sequence + "(runCount);"));
                    w.Line("else");
                    w.Open();
                    w.Line("value.Clear();");
                    w.Line("if (value.Capacity < runCount) value.Capacity = runCount;");
                    w.Close();
                    w.Line("foreach (var element in run) value.Add(element);");
                }, localSlots: localSlots);
                break;
        }

        void Copy(string items) => w.Line("run.CopyTo(" + Marshal + "GetListSpan(" + items + ", runCount));");
    }
}
