using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders top-first concurrent stacks of strings and generated or forwarded elements.</summary>
/// <remarks>The binary reader fills push slots from the end. A reused object stack still aligns from the bottom.</remarks>
internal static class ConcurrentStackTextOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = new EnumerableOwnerSpec(Write, Read, "staged.Add(item);", Before, After, jsonAddBody: JsonAdd,
        concurrentStackStaging: true, readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec);

    /// <summary>Emits the text write of a nonnull concurrent stack through an isolated operation state.</summary>
    /// <param name="body">The generated statements.</param>
    /// <param name="local">The nonnull stack expression.</param>
    internal static void WriteLines(List<string> body, string local)
    {
        body.Add("int countPosition = operationState.BeginCollection();");
        body.Add("int count = 0;");
        body.Add("foreach (var stackItem in " + local + ")");
        body.Add("{");
        body.Add("operationState.CheckBuffer();");
        body.Add("operationState.Write<TLuminProfile>(stackItem);");
        body.Add("count++;");
        body.Add("}");
        body.Add("operationState.EndCollection(countPosition, count);");
        body.Add("operationState.CheckBuffer();");
    }

    /// <summary>Handles write for <c>ConcurrentStackTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c)
    {
        if (c.Payload != null)
        {
            c.CountedWrite(c.Source("value"));
            return;
        }
        if (c.Forwarded && !c.Text)
        {
            c.StackPayloadWrite("value", true);
            return;
        }
        var lines = new List<string>();
        WriteLines(lines, c.Source("value"));
        foreach (string line in lines)
            c.W.Line(line);
    }

    /// <summary>Handles read for <c>ConcurrentStackTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Read(EnumerableOwnerContext c)
    {
        var w = c.W;
        string push = c.Supports("PushConcurrentStackRange")
            ? "global::LuminPack.Code.LuminPackCollectionAccess.PushConcurrentStackRange(value, pooled, length);"
            : "value.PushRange(pooled, 0, length);";
        if (c.Text)
        {
            ReadStrings(c, push);
            return;
        }
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + c.Sequence + "();"));
        bool seededRefill = c.ConcurrentStackSeed;
        if (seededRefill)
        {
            // Keep object identities aligned from the bottom even when the incoming count changes.
            w.Line("else if (length != 0)");
            w.Open();
            w.Line("var seeded = global::System.Buffers.ArrayPool<" + c.Scalar + ">.Shared.Rent(length);");
            w.Line("try");
            w.Open();
            w.Line("global::LuminPack.Code.LuminPackCollectionAccess.SeedConcurrentStack(value, seeded, length);");
            w.Line("value.Clear();");
            w.Line("var seededItems = new global::System.Span<" + c.Scalar + ">(seeded, 0, length);");
            c.ReadBlock("seededItems", fromTop: true);
            w.Line(push.Replace("pooled", "seeded"));
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("global::System.Buffers.ArrayPool<" + c.Scalar + ">.Shared.Return(seeded, true);");
            w.Close();
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
        w.Blank();
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        w.Blank();
        c.PooledRead(() => w.Line(push), outline: seededRefill, fill: () =>
        {
            w.Line("var items = new global::System.Span<" + c.Scalar + ">(pooled, 0, length);");
            c.ReadBlock("items", foreign: true, fromTop: true);
        });
    }

    /// <summary>Decodes directly into push order and stops comparing strings on the first mismatch.</summary>
    /// <param name="c">The concurrent stack owner.</param>
    /// <param name="push">The single publication of the completed range.</param>
    private static void ReadStrings(EnumerableOwnerContext c, string push)
    {
        var w = c.W;
        bool reuse = c.Supports("ConcurrentTraversal");
        w.Open();
        if (reuse)
        {
            ImmutableInterfaceOwnerFile.TextProbeGuard(w);
            w.Line("using var snapshot = track && value is not null ? " + c.Source("value") + " : default;");
            w.Line("var prior = snapshot;");
        }
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + c.Sequence + "();"));
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
        w.Line("if (length == 0)");
        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        c.PooledRead(() => w.Line(push), fill: () =>
        {
            w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
            w.Line("int position = length;");
            if (reuse)
            {
                w.Line("while (position > 0 && track && prior.MoveNext())");
                w.Open();
                w.Line("string? old = prior.Current;");
                w.Line("string? decoded = operationState.Read<TLuminProfile>(old);");
                w.Line(c.Memory + ".Add(ref first, (nint)(uint)--position) = decoded!;");
                w.Line("track = global::System.Object.ReferenceEquals(old, decoded);");
                w.Close();
            }
            w.Line("while (position > 0)");
            w.Indented(() => w.Line(c.Memory + ".Add(ref first, (nint)(uint)--position) = operationState.Read<TLuminProfile>((string?)null)!;"));
        });
        w.Close();
    }

    /// <summary>Handles before for <c>ConcurrentStackTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Before(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("if (value is null)");
        w.Indented(() => w.Line("value = new " + c.Sequence + "();"));
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
        if (c.Supports("StageConcurrentStack"))
            w.Line("var staged = new global::System.Collections.Generic.List<" + c.Scalar + ">();");
    }

    /// <summary>Handles after for <c>ConcurrentStackTextOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void After(EnumerableOwnerContext c)
    {
        var w = c.W;
        if (c.Supports("StageConcurrentStack"))
        {
            w.Line("global::LuminPack.Code.LuminPackCollectionAccess.PublishConcurrentStack(value, staged.ToArray(), staged.Count, true);");
            return;
        }
        w.Line("var snapshot = global::LuminPack.Code.LuminPackCollectionAccess.RentSnapshot(value, out var count);");
        w.Line("try");
        w.Open();
        w.Line("value.Clear();");
        w.Line(c.Supports("PushConcurrentStackRange")
            ? "if (count != 0) global::LuminPack.Code.LuminPackCollectionAccess.PushConcurrentStackRange(value, snapshot, count);"
            : "if (count != 0) value.PushRange(snapshot, 0, count);");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("global::System.Buffers.ArrayPool<" + c.Scalar + ">.Shared.Return(snapshot, global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + c.Scalar + ">());");
        w.Close();
    }

    /// <summary>Publishes callback-bearing elements immediately and stages only certified framework values.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void JsonAdd(EnumerableOwnerContext c) => c.W.Line(c.Supports("StageConcurrentStack") ? "staged.Add(item);" : "value.Push(item);");
}
