using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ObservableCollection&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>The write is the shared wrapper write. The read can fill a fresh or unobserved backing list in place. An observed
/// or derived destination is populated through the public insertion operation.</remarks>
internal static class ObservableCollectionOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(WrapperTraversal.WriteRoot, Read, "value.Add(item);",
        jsonBefore: c => WrapperTraversal.PrepareJson(c, () =>
        {
            c.W.Line("value = new " + c.Sequence + "();");
            WrapperTraversal.SizeObservableJson(c, "value");
        }),
        jsonAddBody: c => WrapperTraversal.AppendObservable(c, "value"), readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec, inlineRawRead: true);

    /// <summary>Handles read for <c>ObservableCollectionOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        string t = c.Scalar;
        if (c.Text && c.Supports("UnobservedObservableList"))
            WrapperTraversal.ReadObservableStrings(c, mutable: true);
        var slot = c.ObservableSlot();
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + c.Sequence + "();"));
        w.Line("else");
        w.Open();
        // Only an exact, unobserved list receiving a raw block can skip the public clear.
        // Still clear the list itself to invalidate existing enumerators before the refill.
        bool clearList = !c.Counted && !c.ContiguousLayout && !c.NativeNullableElement &&
            t != "bool" && c.Supports("UnobservedObservableList");
        if (c.Supports("UnobservedObservableList"))
            ReadObserved(c, clearList);
        if (c.NullableBlock != null)
        {
            w.Line("if (length != 0)");
            w.Open();
            // Clear can invoke user code. Transfer the validated input into the lease before that callback boundary.
            c.PooledRead(() =>
            {
                w.Line("value.Clear();");
                w.Line("var reusedView = global::LuminPack.Code.LuminPackMarshal.As<" + c.Sequence +
                    ", global::LuminPack.Code.ObservableCollectionView<" + t + ">>(ref value);");
                w.Line("items.CopyTo(global::LuminPack.Code.LuminPackMarshal.GetListSpan(reusedView.items!, length));");
            });
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        if (clearList)
            w.Line("unobservedItems.Clear();");
        else if (slot != null && BinaryEmitter.HasReadProfile(slot))
        {
            // A custom profile may invoke user code during decoding. Keep its cleared slots.
            ImmutableInterfaceOwnerFile.TextProbeGuard(w, minimum: 1);
            w.Line("if (!track) value.Clear();");
        }
        else
            w.Line(slot != null ? "if (length == 0) value.Clear();" : "value.Clear();");
        w.Close();
        w.Blank();
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        w.Blank();
        w.Line("var view = global::LuminPack.Code.LuminPackMarshal.As<" + c.Sequence + ", global::LuminPack.Code.ObservableCollectionView<" + t + ">>(ref value);");
        if (!c.Counted && !c.ContiguousLayout && t != "bool" && c.Supports("ReadInitialListBlock"))
        {
            w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryReadInitialListBlock(ref operationState, view.items!, length))");
            w.Open();
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("var span = global::LuminPack.Code.LuminPackMarshal.GetListSpan(view.items!, length);");
        // Both the observed path and the direct span can declare packed or tagged transfer locals.
        if (c.ContiguousLayout)
            w.Open();
        if (c.Text && c.Supports("ReadObservableStrings"))
        {
            w.Line("if (typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf16LengthOptions) ||");
            w.Line("    typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackDefaultOptions))");
            w.Open();
            w.Line("operationState.ReadStrings<TLuminProfile>(span);");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        if (slot == null)
            WrapperTraversal.ReadSpan(c, "span");
        else
            ReadRecords(c, slot);
        if (c.ContiguousLayout)
            w.Close();
    }

    /// <summary>Refills verified ordinary object slots and drops the unfinished tail on failure.</summary>
    /// <param name="c">The binary observable collection context.</param>
    /// <param name="slot">The concrete record owning the checked null marker.</param>
    private static void ReadRecords(EnumerableOwnerContext c, PayloadRenderModel slot)
    {
        var w = c.W;
        string profile = BinaryEmitter.HasReadProfile(slot) ? "<TLuminProfile>" : "";
        w.Line("ref var first = ref " + c.Marshal + ".GetReference(span);");
        w.Line("int filled = 0;");
        w.Line("try");
        w.Open();
        w.Line("do");
        w.Open();
        w.Line("global::LuminPack.LuminPackSerializer.LuminRoots_" + slot.Readable + ".RootReadSlot" + profile +
            "(ref operationState, ref " + c.Memory + ".Add(ref first, (nint)(uint)filled));");
        w.Close();
        w.Line("while (++filled < length);");
        w.Close();
        w.Line("catch (global::System.Exception error)");
        w.Open();
        w.Line("span.Slice(filled).Clear();");
        w.Line("global::LuminPack.Code.LuminPackExceptionHelper.Rethrow(error);");
        w.Close();
    }

    /// <summary>Reads into an observed or derived destination using the framework's notification and reentrancy rules.</summary>
    /// <param name="c">The binary owner context.</param>
    /// <param name="clearList">Whether to bind the exact backing list for a direct clear.</param>
    private static void ReadObserved(EnumerableOwnerContext c, bool clearList)
    {
        var w = c.W;
        w.Line(clearList
            ? "if (global::LuminPack.Code.LuminPackCollectionAccess.GetUnobservedObservableList(value) is not { } unobservedItems)"
            : "if (length != 0 && global::LuminPack.Code.LuminPackCollectionAccess.GetUnobservedObservableList(value) is null)");
        w.Open();
        if (c.ContiguousLayout || c.NativeNullableElement)
        {
            c.PooledRead(() =>
            {
                w.Line("value.Clear();");
                w.Line("foreach (var item in items) value.Add(item);");
            });
        }
        else
        {
            w.Line("value.Clear();");
            w.Line("for (int remaining = length; remaining != 0; remaining--)");
            w.Open();
            w.Line(c.Scalar + " item = default!;");
            c.ReadElement("item", fresh: true);
            w.Line("value.Add(item);");
            w.Close();
        }
        w.Line("goto operationComplete_RootRead;");
        w.Close();
    }
}
