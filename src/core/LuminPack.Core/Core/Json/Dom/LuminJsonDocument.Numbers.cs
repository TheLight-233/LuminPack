using System.Runtime.CompilerServices;
using LuminPack.Code;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Checks whether the row stores a decoded numeric token.</summary>
    /// <param name="row">A token or container row.</param>
    /// <returns>Whether the row is a number.</returns>
    internal bool IsNumber(in Row row) => row.IsNumber;

    /// <summary>Checks whether an integer token starts with a minus sign.</summary>
    /// <param name="row">A token or container row.</param>
    /// <returns>Whether the row is a negative integer token.</returns>
    internal bool IsNegative(in Row row) => row.IsNegative;

    /// <summary>Resolves a row that was validated when the element view was created.</summary>
    /// <param name="index">A row index obtained from a validated element view.</param>
    /// <returns>The selected token within the live metadata allocation.</returns>
    /// <remarks>Element views only publish checked row indexes and rows stay immutable until disposal, so the live allocation is the only check repeated here.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref readonly Row RowAtValidated(int index)
    {
        Row[] rows = Rows;
        return ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(rows), index);
    }

    /// <summary>Resolves the link row of a container that was validated when the element view was created.</summary>
    /// <param name="index">A row index obtained from a validated element view.</param>
    /// <param name="expected">The required kind.</param>
    /// <returns>The exclusive subtree end and direct count.</returns>
    /// <remarks>Container views only publish checked row indexes and a continuation row follows every container row until disposal.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Row ContainerAtValidated(int index, LuminJsonValueKind expected)
    {
        Row[] rows = Rows;
        ref Row token = ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(rows), index);
        uint kind = token.Meta >> 29;
        if (!token.Container || kind != (expected == LuminJsonValueKind.Object
            ? (uint)RowKind.Object : (uint)RowKind.Array))
            LuminPackExceptionHelper.ThrowInvalidOperationException(expected == LuminJsonValueKind.Array
                ? "Expected a JSON array." : "Expected a JSON object.");
        return Unsafe.Add(ref token, 1);
    }
}
