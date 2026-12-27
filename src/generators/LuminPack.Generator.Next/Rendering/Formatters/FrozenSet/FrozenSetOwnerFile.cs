using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>FrozenSet&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>Raw writes store the item array as one block. Reads preserve the empty instance and freeze a private hash-set
/// builder after all elements are read. Fixed callback-free elements can fill the builder directly from checked input.</remarks>
internal static class FrozenSetOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = CreateSpec(allowPrepared: true);

    /// <summary>Selects the individual string reads for an enclosing checked owner.</summary>
    /// <param name="allowPrepared">Whether a batch can read the strings directly.</param>
    /// <returns>The formatter specification for the requested input policy.</returns>
    private static EnumerableOwnerSpec CreateSpec(bool allowPrepared) =>
        new EnumerableOwnerSpec(Write, c => Read(c, allowPrepared), "staged.Add(item);",
            BeforeJson, AfterJson, readInlining: "NoInlining", outlineJson: true, jsonEmptyBeforeStaging: true);

    /// <summary>Exposes individual string reads to the enclosing root's quota projection.</summary>
    /// <param name="set">The shared owner catalog.</param>
    /// <param name="fact">The closed frozen set.</param>
    /// <returns>The projectable binary read body.</returns>
    internal static string RenderInputRead(SharedFormatterSet set, SequenceOwnerFact fact) =>
        EnumerableOwnerTemplate.Render(set, fact, GeneratedOperations.BinaryRead, CreateSpec(allowPrepared: false));

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Handles write for <c>FrozenSetOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c)
    {
        if (c.Text && c.Supports("WriteFrozenStrings"))
        {
            c.W.Line("int countPosition = operationState.BeginCollection();");
            c.W.Line("var items = value.Items.AsSpan();");
            c.W.Line("operationState.WriteStrings<TLuminProfile>(items);");
            c.W.Line("operationState.EndCollection(countPosition, items.Length);");
            c.W.Line("operationState.CheckBuffer();");
            return;
        }
        if (c.Payload != null || c.Forwarded)
        {
            c.CountedWrite("value");
            return;
        }
        var lines = new List<string>();
        InterfaceTraversal.WriteFrozen(lines, c.Scalar, "value");
        foreach (string line in lines)
            c.W.Line(line);
    }

    /// <summary>Handles read for <c>FrozenSetOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="allowPrepared">Whether to permit the batch reader for unrestricted strings.</param>
    private static void Read(EnumerableOwnerContext c, bool allowPrepared)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = " + c.Sequence + ".Empty;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        bool rented = c.Supports("RentFrozenSet");
        bool raw = !c.Counted && c.Supports("ReadFrozenRawSetItems");
        if (raw && rented && c.Supports("ReturnRawFrozenSet") && c.Supports("ReadRawFrozenSetReuse"))
        {
            w.Line("global::LuminPack.Utility.LuminFrozenConstruction.ReadRawSetReuse(ref operationState, ref value, length);");
            w.Line("goto operationComplete_RootRead;");
            return;
        }
        bool ordered = c.Text && c.Supports("FrozenOrder");
        if (ordered)
            FrozenOrderEmitter.Start(w, c.Sequence, json: false);
        w.Line(rented ? "var hashSet = " + (ordered ? "matching ? null : " : "") + "global::LuminPack.Utility.LuminFrozenConstruction.RentSet<" + c.Scalar + ">(length);" :
            "var hashSet = new global::System.Collections.Generic.HashSet<" + c.Scalar + ">(length);");
        if (rented)
        {
            w.Line("try");
            w.Open();
        }
        if (ordered)
        {
            bool prepared = allowPrepared && c.Supports("ReadPreparedFrozenStrings");
            if (prepared)
            {
                w.Line("if (!matching && length >= 8 && global::LuminPack.Code.LuminPackMarshal.TryReadPreparedStringSet<TLuminProfile>(ref operationState, hashSet, length))");
                w.Line("    frozenIndex = length;");
                w.Line("else");
                w.Open();
            }
            w.Line("do");
            w.Open();
            w.Line("string item = " + FrozenOrderEmitter.Seed("Items") + ";");
            c.ReadElement("item");
            FrozenOrderEmitter.Compare(w, c.Scalar, builder: "hashSet");
            w.Line("if (!matching) hashSet.Add(item);");
            w.Close();
            w.Line("while (frozenIndex < length);");
            if (prepared)
                w.Close();
            FrozenOrderEmitter.Finish(w, "hashSet", c.Scalar);
        }
        else if (raw)
        {
            w.Line("global::LuminPack.Utility.LuminFrozenConstruction.AddRawSetItems(ref operationState, hashSet, length);");
            w.Line("value = global::System.Collections.Frozen.FrozenSet.ToFrozenSet(hashSet);");
        }
        else
        {
            c.PooledRead(() =>
            {
                w.Blank();
                w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
                w.Line("int index = 0;");
                w.Line("do");
                w.Open();
                w.Line("hashSet.Add(" + c.Memory + ".Add(ref first, (nint)(uint)index));");
                w.Close();
                w.Line("while (++index < length);");
                w.Line("value = global::System.Collections.Frozen.FrozenSet.ToFrozenSet(hashSet);");
            });
        }
        if (rented)
        {
            w.Close();
            w.Line("finally");
            w.Open();
            if (ordered)
                w.Line("if (hashSet is not null)");
            w.Line(raw && c.Supports("ReturnRawFrozenSet")
                ? "global::LuminPack.Utility.LuminFrozenConstruction.ReturnRawSet(hashSet, length);"
                : "global::LuminPack.Utility.LuminFrozenConstruction.ReturnSet(hashSet);");
            w.Close();
        }
    }

    /// <summary>Rents the JSON set builder when the ownership API is available.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void BeforeJson(EnumerableOwnerContext c)
    {
        bool ordered = c.Supports("FrozenOrder");
        if (ordered)
            FrozenOrderEmitter.Start(c.W, c.Sequence, json: true, strict: c.Supports("StrictJsonTextCandidate"));
        c.W.Line(c.Supports("RentFrozenSet") ?
            "var staged = " + (ordered ? "matching ? null! : " : "") + "global::LuminPack.Utility.LuminFrozenConstruction.RentSet<" + c.Scalar + ">(0);" :
            "var staged = new global::System.Collections.Generic.HashSet<" + c.Scalar + ">();");
        if (c.Supports("RentFrozenSet"))
        {
            c.W.Line("try");
            c.W.Open();
        }
    }

    /// <summary>Freezes the elements and returns a leased builder on every exit.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void AfterJson(EnumerableOwnerContext c)
    {
        if (c.Supports("FrozenOrder"))
            FrozenOrderEmitter.Finish(c.W, "staged", c.Scalar);
        else
            c.W.Line("value = global::System.Collections.Frozen.FrozenSet.ToFrozenSet(staged);");
        if (!c.Supports("RentFrozenSet"))
            return;
        c.W.Close();
        c.W.Line("finally");
        c.W.Open();
        c.W.Line((c.Supports("FrozenOrder") ? "if (staged is not null) " : "") +
            "global::LuminPack.Utility.LuminFrozenConstruction.ReturnSet(staged);");
        c.W.Close();
    }
}
