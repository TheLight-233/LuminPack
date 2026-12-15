using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>SortedSet&lt;string&gt;</c>.</summary>
/// <remarks>The ordered tree kernel stores raw unmanaged elements only, so the write counts the in-order enumeration as it writes
/// each string; the read creates the set or clears the reused one and adds each string read into a pooled block.</remarks>
internal static class SortedSetTextOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(Write, Read, "value.Add(item);",
        readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Stages an ordered JSON string set, preserving the parsed prefix on failure.</summary>
    /// <param name="c">The exact string set context.</param>
    /// <param name="read">The established JSON item loop and its optional prior string.</param>
    internal static void ReadJson(EnumerableOwnerContext c, System.Action<System.Action, string> read)
    {
        var w = c.W;
        const string tree = "global::LuminPack.Utility.LuminTreeStorage.";
        const string pool = "global::LuminPack.Utility.LuminStaging<string>";
        w.Line("if (global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>())");
        w.Open();
        w.Line("int expected = value is { Count: >= 16 and <= 4096 } ? value.Count : reader.GetArrayCapacityHint<TLuminProfile>(128);");
        w.Line("if (expected is >= 16 and <= 4096)");
        w.Open();
        w.Line("bool fresh = value is null;");
        w.Line("value ??= new " + c.Sequence + "();");
        w.Line("if (" + tree + "CanRebuildSortedSet(value))");
        w.Open();
        w.Line("var prior = fresh ? default : " + tree + "ClearSortedSet(value, expected);");
        w.Line("var items = " + pool + ".Rent(expected);");
        w.Line("int filled = 0;");
        w.Line("bool streaming = false;");
        w.Line("try");
        w.Open();
        w.Line("bool seeded = prior.TryCopyTo(items, expected);");
        w.Line("try");
        w.Open();
        read(() =>
        {
            w.Line("if (filled < expected)");
            w.Indented(() => w.Line("items[filled++] = item;"));
            w.Line("else");
            w.Open();
            w.Line("if (!streaming)");
            w.Open();
            w.Line("streaming = true;");
            Publish();
            w.Close();
            w.Line("value.Add(item);");
            w.Close();
        }, "seeded && filled < expected ? items[filled] : default!");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (!streaming && filled != 0)");
        w.Open();
        Publish();
        w.Close();
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(pool + ".Return(items, expected);");
        w.Close();
        w.Line("return;");
        w.Close();
        w.Close();
        w.Close();

        void Publish()
        {
            w.Line("if (!" + tree + "TryRefillSortedSet(value, items, filled, prior))");
            w.Indented(() => w.Line("for (int i = 0; i < filled; i++) value.Add(items[i]);"));
        }
    }

    /// <summary>Handles write for <c>SortedSetTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c)
    {
        if (!c.Counted)
            c.W.Line("global::LuminPack.Utility.LuminTreeStorage.WriteRaw(ref operationState, value);");
        else if (c.Forwarded)
            c.TreeSnapshotWrite("value");
        else
            c.CountedWrite("value");
    }

    /// <summary>Handles read for <c>SortedSetTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    internal static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        const string tree = "global::LuminPack.Utility.LuminTreeStorage";
        w.Line("if (value is null)");
        w.Open();
        c.PooledRead(() => w.Line(c.Supports("BuildSortedSet") ?
            "value = " + tree + ".CreateSortedSet(pooled, length);" :
            "value = new " + c.Sequence + "(new global::System.ArraySegment<" + c.Scalar + ">(pooled, 0, length));"));
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        if (c.Supports("RebuildSortedSet"))
        {
            w.Line("if (" + tree + ".CanRebuildSortedSet(value))");
            w.Open();
            bool retain = c.Supports("RetainSortedNodes");
            w.Line(retain ? "var retained = " + tree + ".ClearSortedSet(value, length);" : "value.Clear();");
            c.PooledRead(() =>
            {
                w.Line(retain ? "if (!" + tree + ".TryRefillSortedSet(value, pooled, length, retained))" :
                    "if (!" + tree + ".TryRebuildSortedSet(value, pooled, length))");
                AddPrefix("length");
            }, c.ContiguousLayout ? null : () => AddPrefix("completed"), readPrefix: retain && c.Text ? ReadStringPrefix : null);
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("value.Clear();");
        if (c.ContiguousLayout)
        {
            // The fallback keeps its rented storage in its own block, because the branches above declare the same local.
            w.Open();
            c.PooledRead(() => AddPrefix("length"));
            w.Close();
            return;
        }
        w.Line("if (length != 0)");
        w.Open();
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line(c.Scalar + " item = default!;");
        c.ReadElement("item");
        w.Line("value.Add(item);");
        w.Close();
        w.Line("while (++index < length);");
        w.Close();

        void ReadStringPrefix()
        {
            const string profile = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("if ((" + profile + "LuminPackUtf16LengthOptions) || " + profile + "LuminPackDefaultOptions) ||");
            w.Line("    " + profile + "LuminPackUtf8LengthOptions)) && retained.TryCopyTo(pooled, 1))");
            w.Open();
            w.Line("do");
            w.Open();
            w.Line("string? old = pooled[completed];");
            w.Line("string? next = operationState.Read<TLuminProfile>(old);");
            w.Line("if (!global::System.Object.ReferenceEquals(old, next))");
            w.Open();
            w.Line("pooled[completed++] = next!;");
            w.Line("break;");
            w.Close();
            w.Line("if (completed == 0 && !retained.TryCopyTo(pooled, length))");
            w.Open();
            w.Line("completed++;");
            w.Line("break;");
            w.Close();
            w.Close();
            w.Line("while (++completed < length);");
            w.Close();
        }

        void AddPrefix(string count)
        {
            w.Open();
            w.Line("if (" + count + " != 0)");
            w.Open();
            w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
            w.Line("int prefix = 0;");
            w.Line("do");
            w.Open();
            w.Line("value.Add(" + c.Memory + ".Add(ref first, (nint)(uint)prefix));");
            w.Close();
            w.Line("while (++prefix < " + count + ");");
            w.Close();
            w.Close();
        }
    }
}
