#nullable disable
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Applies <c>GeneratedExecutionPolicy</c>'s sixteen-call root budget to covered binary roots.</summary>
/// <remarks>The policy counts the invocations of the expanded operation template before the cursor and storage projections
/// rewrite it. These counts follow that template's statements for the covered shapes: the null marker, member snapshots and
/// string bounds, the reservation and header advance, one store or load per lone fixed member or variable member, and for a
/// run of fixed members its contiguity proof, block copy and field-wise fallback.</remarks>
internal static class DirectInlining
{
    private const int Limit = 16;

    /// <summary>Identifies a compact positional body composed of inline scalar and string operations.</summary>
    /// <param name="model">The candidate record.</param>
    /// <param name="read">Whether the reader's inlining budget applies.</param>
    /// <returns>Whether the corresponding operation and its state accesses are eligible to inline.</returns>
    internal static bool FlatRecord(PayloadRenderModel model, bool read) =>
        RenderModelFactory.Covered(model) && !model.TrackReferences && !model.Recursive && !model.UnionRoot &&
        model.SequenceBase == null && model.Bounded == null && model.Rejection == null && model.Redirect == null &&
        model.Limits?.Bounded != true && model.TypeParameters.Length == 0 &&
        model.Members.All(member => !member.Volatile && !member.Property && member.ScopeProfile == null &&
            (member.Kind == RenderMemberKind.Text || member.IsFixed && !member.Raw)) &&
        (read ? Read(model, 0) : Write(model, union: false, sizes: 0));

    /// <summary>Whether a root write keeps its aggressive inlining hint.</summary>
    /// <param name="model">The covered type.</param>
    /// <param name="union">Whether the root is the Union payload write.</param>
    /// <param name="sizes">The runtime-size calls of raw struct widths in the body.</param>
    /// <returns>Whether the input satisfies the write check.</returns>
    internal static bool Write(PayloadRenderModel model, bool union, int sizes)
    {
        var members = model.Members;
        // A mirrored type also calls the mirror view of the read-only input: LuminPackMarshal.As and Unsafe.AsRef.
        int mirror = model.Mirror == null ? 0 : 2;
        // A bounded root reserves its complete guarantee, then asserts and commits at every exit.
        int bounded = model.Bounded == null ? 0 : 3;
        if (members.All(member => member.IsFixed))
            return mirror + (union ? 1 : 2) + Group(members.Length) + sizes + bounded <= Limit;
        int count = mirror + (union ? 0 : 2);
        count += members.Count(member => !member.IsFixed);   // snapshot capture or string bound
        count += members.Count(member => !member.IsFixed);   // reserved record store
        count += 2;                                          // reservation and commit
        foreach (int run in Runs(model))
            count += run == 1 ? 1 : Group(run);
        return count + sizes + bounded <= Limit;
    }

    /// <summary>Bounds the stores in a compact element kernel whose caller already owns its reservation.</summary>
    /// <param name="model">The positional fields, without nested operations or callbacks.</param>
    /// <returns>Whether the header, captures, fixed address checks and fallback stores fit the inline budget.</returns>
    internal static bool ReservedStores(PayloadRenderModel model)
    {
        // Unlike a root this body has no growth, publication or null handling. A fixed run uses a shared
        // first address, one proof per following field, a block copy and a scalar fallback.
        // A text snapshot is a field load and its bound uses Length directly. Only the reserved write
        // is a call. Sequence captures and nullable operations still need both slots.
        int count = 2 + model.Members.Sum(member => member.IsFixed ? 0 : member.Kind == RenderMemberKind.Text ? 1 : 2);
        foreach (int run in Runs(model))
            count += run == 1 ? 1 : 3 + 2 * run;
        return count <= Limit;
    }

    /// <summary>Whether a mixed record's write root keeps its aggressive inlining hint. The record expands its inline objects
    /// in place, so their member runs are counted as part of its own body.</summary>
    /// <param name="model">The covered type.</param>
    /// <param name="union">Whether the root is the Union payload write, whose leading header is not reserved.</param>
    /// <returns>Whether the input satisfies the mixed write check.</returns>
    internal static bool MixedWrite(PayloadRenderModel model, bool union) => MixedCost(model) - (union ? 1 : 0) <= Limit;

    /// <summary>Counts a mixed record's expanded write: the reservation and commit, the mirror view of a mirrored type, each
    /// variable member's snapshot and store, each fixed run, each inline object's marker and expanded body, and each string
    /// list's expanded null header and profiled span store.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <returns>The resulting <c>int</c>.</returns>
    private static int MixedCost(PayloadRenderModel model)
    {
        var members = model.Members;
        int count = 2;
        if (members.Any(member => member.Mirrored))
            count += 2;
        for (int index = 0; index < members.Length; index++)
        {
            var member = members[index];
            if (member.Kind == RenderMemberKind.Object)
            {
                count += 1 + MixedCost(member.Nested);
                continue;
            }
            if (member.Kind == RenderMemberKind.List && member.Scalar == "string")
            {
                count += 10;
                continue;
            }
            // An element list expands the null header, the span store and the element's own expanded record body.
            if (member.Kind == RenderMemberKind.List && member.Nested != null)
            {
                count += 10 + MixedCost(member.Nested) - 2;
                continue;
            }
            if (member.Kind == RenderMemberKind.Array && member.FormatterCall)
            {
                count += 1;
                continue;
            }
            if (member.Kind == RenderMemberKind.Fixed)
            {
                int run = 1;
                while (index + run < members.Length && members[index + run].IsFixed)
                    run++;
                count += run == 1 ? 1 : Group(run);
                index += run - 1;
                continue;
            }
            count += 2;
        }
        return count;
    }

    /// <summary>Whether a portable struct's write root keeps its aggressive inlining hint.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <returns>Whether the input satisfies the portable write check.</returns>
    internal static bool PortableWrite(PayloadRenderModel model) => PortableCount(model, write: true) <= Limit;

    /// <summary>Whether a packed standalone root's enumerated storage operations fit the direct write budget.</summary>
    /// <param name="layout">The existing fixed storage transfer tree.</param>
    /// <returns>Whether the generated stores can inline inside a retained root.</returns>
    internal static bool PortableStorageWrite(FormatterStorageModel layout) => StorageWriteCalls(layout) <= Limit;

    /// <summary>Counts the view accesses, offsets and stores in a packed storage transfer.</summary>
    /// <param name="layout">A fixed storage aggregate or scalar leaf.</param>
    /// <returns>The number of operations in the generated transfer.</returns>
    private static int StorageWriteCalls(FormatterStorageModel layout) =>
        !layout.Aggregate ? 2 : (layout.Direct ? 0 : 2) + layout.Fields.Sum(field => StorageWriteCalls(field.Storage));

    /// <summary>Whether a portable struct's read root keeps its aggressive inlining hint.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <returns>Whether the input satisfies the portable read check.</returns>
    internal static bool PortableRead(PayloadRenderModel model) => PortableCount(model, write: false) <= Limit;

    /// <summary>Counts a portable struct operation's template calls: the span index and reference, the advance, the view
    /// (marshal and address) per branch, and per field its offset and transfer in each branch; a read also checks the span and the advance.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="write">Whether to emit the write operation.</param>
    /// <returns>The resulting <c>int</c>.</returns>
    private static int PortableCount(PayloadRenderModel model, bool write)
        => write ? 7 + 4 * model.PortableView.Leaves.Length : 7 + 2 * model.PortableView.Leaves.Length;

    /// <summary>Whether a constructed read keeps its aggressive inlining hint: the null marker, the existing-instance call,
    /// one decode per member and the mirror views of both construction branches.</summary>
    /// <param name="model">The covered type.</param>
    /// <returns>Whether the input satisfies the constructed read check.</returns>
    internal static bool ConstructedRead(PayloadRenderModel model)
        => 2 + model.Members.Length + (model.Mirror == null ? 0 : 2) <= Limit;

    /// <summary>Whether a root read keeps its aggressive inlining hint.</summary>
    /// <param name="model">The covered type.</param>
    /// <param name="sizes">The runtime-size calls of raw struct widths in the body.</param>
    /// <param name="framed">Whether the budget applies to the record reader itself, including its checked text window.</param>
    /// <returns>Whether the input satisfies the read check.</returns>
    internal static bool Read(PayloadRenderModel model, int sizes, bool framed = false)
    {
        int count = 1 + sizes + model.Members.Count(member => !member.IsFixed);
        // A mirrored type also calls the mirror view, and a mirrored string compares the decoded instance.
        if (model.Mirror != null)
            count += 1 + model.Members.Count(member => member.Mirrored && member.Kind == RenderMemberKind.Text);
        int first = 0;
        foreach (int run in Runs(model))
        {
            while (!model.Members[first].IsFixed)
                first++;
            // In one constant-width class run the offsets fold away. Charge the instance selection,
            // bounds check and block copy, plus a field proof and fallback load per member.
            // Only the framed reader can fold a checked text prefix. Keep the original budget
            // for copying the reader into a collection loop or expanding a child into its parent.
            bool fixedObject = sizes == 0 && (run == model.Members.Length
                ? BinaryEmitter.CanReserveFixedObject(model)
                : framed && first == 0 && run > 1 &&
                  BinaryEmitter.GetStringWindow(model, payload: false) is { List: false } window && window.Text == run);
            count += run == 1 ? 1 : fixedObject ? 3 + 2 * run : 5 * run + 1;
            // A run whose Booleans fit no batch mask checks each Boolean after the block read.
            if (run > 1 && !BinaryEmitter.HasBatchMask(model.Members, first, first + run - 1))
                count += model.Members.Skip(first).Take(run).Count(member => member.IsBoolean);
            first += run;
        }
        return count <= Limit;
    }

    /// <summary>Whether an all-fixed Union read keeps its aggressive inlining hint.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="sizes">The sizes supplied to <c>FixedUnionRead</c>.</param>
    /// <returns>Whether the input satisfies the fixed union read check.</returns>
    internal static bool FixedUnionRead(PayloadRenderModel model, int sizes) => 2 * model.Members.Length + 1 + sizes <= Limit;

    /// <summary>Counts a fixed-run write: its proof, block copy, field-wise stores and cursor advance.</summary>
    /// <param name="fields">The fields supplied to <c>Group</c>.</param>
    /// <returns>The resulting <c>int</c>.</returns>
    private static int Group(int fields) => 7 * fields - 1;

    /// <summary>Lists the lengths of consecutive fixed member runs.</summary>
    /// <param name="model">The normalized model for this contract.</param>
    /// <returns>The resulting <c>System.Collections.Generic.IEnumerable&lt;int&gt;</c>.</returns>
    private static System.Collections.Generic.IEnumerable<int> Runs(PayloadRenderModel model)
    {
        var members = model.Members;
        for (int index = 0; index < members.Length; index++)
        {
            if (!members[index].IsFixed)
                continue;
            int last = index;
            while (last + 1 < members.Length && members[last + 1].IsFixed)
                last++;
            yield return last - index + 1;
            index = last;
        }
    }
}

