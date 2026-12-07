using System.Collections.Generic;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Maps an exact state operation to its published, stateless formatter implementation.</summary>
internal sealed class DocumentStrategies
{
    private readonly Dictionary<(string Target, bool Json), string> _formatters = new();

    private readonly HashSet<(string Formatter, bool Json, bool Write)> _implemented = new();

    /// <summary>Records a stateless formatter that implements the exact root operation.</summary>
    /// <param name="target">The root method with its options argument.</param>
    /// <param name="json">Whether the operation uses JSON state.</param>
    /// <param name="formatter">The closed formatter name.</param>
    /// <param name="write">Whether the operation writes.</param>
    /// <param name="direct">Whether the implementation forwards without slot-specific handling.</param>
    internal void Add(string target, bool json, string formatter, bool write, bool direct)
    {
        _implemented.Add((formatter, json, write));
        if (direct)
            _formatters.Add((target, json), formatter);
    }

    /// <summary>Checks whether a formatter already owns this interface implementation.</summary>
    /// <param name="formatter">The closed formatter name.</param>
    /// <param name="json">Whether the interface uses JSON state.</param>
    /// <param name="write">Whether the interface writes.</param>
    /// <returns>Whether a new implementation would conflict with an existing one.</returns>
    internal bool Implements(string formatter, bool json, bool write) => _implemented.Contains((formatter, json, write));

    /// <summary>Finds a previously published formatter implementation.</summary>
    /// <param name="target">The exact document root method.</param>
    /// <param name="json">Whether the document uses JSON state.</param>
    /// <returns>The formatter type, or null when the document needs a dedicated binding.</returns>
    internal string? Find(string target, bool json) =>
        _formatters.TryGetValue((target, json), out string? formatter) ? formatter : null;
}
