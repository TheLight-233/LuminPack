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
}
