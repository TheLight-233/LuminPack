using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>ConcurrentBag&lt;string&gt;</c>.</summary>
/// <remarks>Writes freeze one snapshot in sequential Add order before any callbacks. Reads create or clear the bag
/// and then add the elements decoded into a pooled block.</remarks>
internal static class ConcurrentBagTextOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(Write, Read, "value.Add(item);", jsonCount: false,
        readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Handles write for <c>ConcurrentBagTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c) => c.BagSnapshotWrite("value");

    /// <summary>Reuses a bounded snapshot in sequential add order for the built-in string readers.</summary>
    /// <param name="c">The current bag context.</param>
    /// <param name="read">The JSON item loop, or null for a binary block.</param>
    internal static void Refill(EnumerableOwnerContext c, System.Action<System.Action, string>? read)
    {
        var w = c.W;
        const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
        const string profile = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
        w.Line("if (value is not null && value.GetType() == typeof(" + c.Sequence + ") &&");
        w.Line("    (" + profile + "LuminPackDefaultOptions) || " + profile + "LuminPackUtf16LengthOptions) ||");
        w.Line("     " + profile + "LuminPackUtf8LengthOptions)) &&");
        w.Line(read is null ? "    length is >= 16 and <= 4096 && value.Count == length)" : "    value.Count is >= 16 and <= 4096)");
        w.Open();
        w.Line("var history = " + access + "RentConcurrentBagInAddOrder(value, out int saved, out bool rented);");
        w.Line("try");
        w.Open();
        w.Line(read is null ? "if (saved == length)" : "if (saved is >= 16 and <= 4096)");
        w.Open();
        w.Line("value.Clear();");
        w.Line("int filled = 0;");
        if (read is null)
        {
            w.Line("while (filled < saved)");
            w.Open();
            w.Line("string? old = history[filled];");
            w.Line("string? decoded = operationState.Read<TLuminProfile>(old);");
            w.Line("if (!global::System.Object.ReferenceEquals(old, decoded))");
            w.Open();
            w.Line("history[filled++] = decoded!;");
            w.Line("break;");
            w.Close();
            w.Line("filled++;");
            w.Close();
            w.Line("while (filled < saved)");
            w.Indented(() => w.Line("history[filled++] = operationState.Read<TLuminProfile>((string?)null)!;"));
            Publish();
            w.Line("goto operationComplete_RootRead;");
        }
        else if (!c.Supports("BagStagedAppend"))
        {
            read(() =>
            {
                w.Line("if (filled < saved) filled = global::System.Object.ReferenceEquals(history[filled], item) ? filled + 1 : saved;");
                w.Line("value.Add(item);");
            }, "filled < saved ? history[filled] : default!");
            w.Line("return;");
        }
        else
        {
            w.Line("bool matching = true;");
            w.Line("try");
            w.Open();
            read(() =>
            {
                w.Line("if (filled < saved)");
                w.Open();
                w.Line("matching = matching && global::System.Object.ReferenceEquals(history[filled], item);");
                w.Line("history[filled++] = item;");
                w.Close();
                w.Line("else");
                w.Open();
                w.Line("if (filled == saved)");
                w.Open();
                // Mark the staged prefix published before appending any extra JSON items.
                w.Line("filled++;");
                Publish();
                w.Close();
                w.Line("value.Add(item);");
                w.Close();
            }, "matching && filled < saved ? history[filled] : default!");
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("if (filled != 0 && filled <= saved)");
            w.Open();
            w.Line("saved = filled;");
            Publish();
            w.Close();
            w.Close();
            w.Line("return;");
        }
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (rented) global::System.Buffers.ArrayPool<string>.Shared.Return(history, true);");
        w.Close();
        w.Close();

        void Publish()
        {
            w.Line("value.Add(history[0]);");
            if (c.Supports("BagStagedAppend"))
            {
                w.Line("if (!" + access + "TryAppendStagedBag(value, history, saved))");
                w.Indented(() => w.Line("for (int j = 1; j < saved; j++) value.Add(history[j]);"));
            }
            else
                w.Line("for (int j = 1; j < saved; j++) value.Add(history[j]);");
        }
    }

    /// <summary>Handles read for <c>ConcurrentBagTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        bool append = c.Supports("BagStagedAppend");
        bool presize = c.Supports("BagFreshSizing");
        if (c.Text && c.Supports("BagStringRefill"))
            Refill(c, null);
        if (presize)
            w.Line(c.Sequence + "? fresh = null;");
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = " + (presize ? "fresh = " : "") + "new " + c.Sequence + "();"));
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
        w.Blank();
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        w.Blank();
        if (append)
            w.Line("var stagedBag = value;");
        c.PooledRead(() =>
        {
            w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
            ConcurrentBagOwnerFile.AddStagedItems(w, c.Memory, presize, append);
        });
    }
}
