using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>Collection&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>The write is the shared wrapper write. The read creates the collection over an exactly sized list, or keeps the
/// items of a reused exact collection like a reused list and clears any other one, then fills the list storage in place, or
/// adds each element when the wrapper holds another list type.</remarks>
internal static class CollectionOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(WrapperTraversal.WriteRoot, Read, "value.Add(item);",
        jsonBefore: c => WrapperTraversal.PrepareJson(c, () =>
        {
            string capacity = WrapperTraversal.JsonCapacity(c);
            string items = capacity.Length == 0 ? "" : "new global::System.Collections.Generic.List<" + c.Scalar + ">(" + capacity + ")";
            c.W.Line("value = new " + c.Sequence + "(" + items + ");");
        }), readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec, inlineRawRead: true);

    /// <summary>Reads the whole list before publishing a new scalar collection wrapper.</summary>
    /// <param name="c">The checked native collection owner.</param>
    internal static void ReadFresh(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("if (value is null)");
        w.Open();
        w.Line("value = ReadNewCollection(ref operationState);");
        w.Line("goto operationComplete_RootRead;");
        w.Blank();
        // Keep allocation and the raw list copy outside the existing-wrapper refill loop.
        w.Line(w.MethodImpl("NoInlining"));
        w.Line("static " + c.Sequence + " ReadNewCollection(scoped ref " + w.A("LuminPackReader") + " state)");
        w.Open();
        w.Line("global::System.Collections.Generic.List<" + c.Scalar + "> fresh = null!;");
        w.Line("state.ReadRawList<" + c.Scalar + ">(ref fresh);");
        w.Line("return fresh is null ? null : new " + c.Sequence + "(fresh);");
        w.Close();
        w.Close();
    }

    /// <summary>Handles read for <c>CollectionOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        string t = c.Scalar;
        string list = "global::System.Collections.Generic.List<" + t + ">";
        string exactList = "typeof(" + list + ")";
        string viewType = "global::LuminPack.Code.CollectionView<" + t + ">";
        bool fixedBacking = c.Supports("FixedCollectionBacking");
        if (c.NullableBlock != null)
        {
            w.Line("if (value is not null && length != 0 && (value.GetType() != typeof(" + c.Sequence + ") ||");
            w.Indented(() => w.Line("global::LuminPack.Code.LuminPackMarshal.As<" + c.Sequence + ", " + viewType +
                ">(ref value).items?.GetType() != " + exactList + "))"));
            w.Open();
            // A foreign backing or derived collection can run callbacks during its clear and insertion operations.
            c.PooledRead(() =>
            {
                ReadFixedBacking(() =>
                {
                    w.Line("var replacementItems = new " + list + "(length);");
                    w.Line("items.CopyTo(global::LuminPack.Code.LuminPackMarshal.GetListSpan(replacementItems, length));");
                    w.Line("value = new " + c.Sequence + "(replacementItems);");
                });
                w.Line("if (value.GetType() != typeof(" + c.Sequence + ")) value.Clear();");
                w.Line("var backing = global::LuminPack.Code.LuminPackMarshal.As<" + c.Sequence + ", " + viewType + ">(ref value).items;");
                w.Line("if (backing?.GetType() == " + exactList + ")");
                w.Indented(() => w.Line("items.CopyTo(global::LuminPack.Code.LuminPackMarshal.GetListSpan((global::System.Collections.Generic.List<" +
                    t + ">)backing!, length));"));
                w.Line("else");
                w.Open();
                w.Line("if (value.Count != 0) value.Clear();");
                w.Line("for (int index = 0; index < length; index++) value.Add(pooled[index]);");
                w.Close();
            });
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        if (!c.ReadsFreshCollection)
        {
            w.Line("if (value is null)");
            w.Indented(() => w.Line("value = new " + c.Sequence + "(new " + list + "(length));"));
        }
        // An exact collection's Clear only clears its list, so the list's items stay as reuse seeds like a reused list;
        // a derived collection keeps its overridden ClearItems.
        w.Line((c.ReadsFreshCollection ? "if" : "else if") + " (length == 0 || value.GetType() != typeof(" + c.Sequence + "))");
        if (fixedBacking)
        {
            w.Open();
            ReadFixedBacking(() => w.Line("value = new " + c.Sequence + "();"), whenEmpty: true);
            w.Line("value.Clear();");
            w.Close();
        }
        else
            w.Indented(() => w.Line("value.Clear();"));
        w.Blank();
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        w.Blank();
        w.Line("var view = global::LuminPack.Code.LuminPackMarshal.As<" + c.Sequence + ", " + viewType + ">(ref value);");
        if (c.NullableBlock != null)
        {
            w.Line("var slots = global::LuminPack.Code.LuminPackMarshal.GetListSpan(view.items!, length);");
            c.ReadBlockInPlace("slots");
            return;
        }
        // An existing wrapper may hold any list; only an exact List matches the storage view.
        w.Line("if (view.items is null || view.items.GetType() != " + exactList + ")");
        w.Open();
        ReadFixedBacking(() => w.Line("value = ReadFixedBackingReplacement(ref operationState, length);"));
        w.Line("if (value.Count != 0)");
        w.Indented(() => w.Line("value.Clear();"));
        if (c.ContiguousLayout)
        {
            c.PooledRead(() => w.Line("for (int index = 0; index < length; index++) value.Add(pooled[index]);"));
        }
        else
        {
            w.Line("int index = 0;");
            w.Line("do");
            w.Open();
            w.Line(t + " item = default;");
            c.ReadElement("item");
            w.Line("value.Add(item);");
            w.Close();
            w.Line("while (++index < length);");
        }
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        if (c.ContiguousLayout)
            w.Open();
        w.Line("var span = global::LuminPack.Code.LuminPackMarshal.GetListSpan(view.items!, length);");
        c.ReadBlockInPlace("span");
        if (c.ContiguousLayout)
            w.Close();

        if (fixedBacking)
        {
            // Keep the separately published replacement decode outside the exact-list reader's native body.
            w.Blank();
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("static " + c.Sequence + " ReadFixedBackingReplacement(scoped ref " + w.A("LuminPackReader") + " operationState, int length)");
            w.Open();
            w.Line("var replacementItems = new " + list + "(length);");
            w.Line("var replacementSpan = global::LuminPack.Code.LuminPackMarshal.GetListSpan(replacementItems, length);");
            c.ReadBlockInPlace("replacementSpan");
            w.Line("return new " + c.Sequence + "(replacementItems);");
            w.Close();
        }

        void ReadFixedBacking(System.Action replace, bool whenEmpty = false)
        {
            if (!fixedBacking)
                return;

            w.Line("if (" + (whenEmpty ? "length == 0 && " : "") +
                "global::LuminPack.Code.LuminPackCollectionAccess.HasFixedCollectionBacking(value))");
            w.Open();
            replace();
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
    }
}
