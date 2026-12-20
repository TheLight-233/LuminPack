using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LuminPack.Code;

namespace LuminPack;

/// <summary>An ordered JSON object. Lookups and replacements select the last matching property.</summary>
public sealed class LuminJsonObject : LuminJsonContainer, IEnumerable<KeyValuePair<string, LuminJsonNode>>
{
    /// <summary>Creates an empty object.</summary>
    public LuminJsonObject() : base(default) { }

    /// <summary>Creates an object over an original subtree.</summary>
    /// <param name="source">The object token.</param>
    internal LuminJsonObject(LuminJsonElement source) : base(source) { }

    /// <inheritdoc/>
    public override LuminJsonValueKind ValueKind => LuminJsonValueKind.Object;

    /// <summary>Appends a named property, including a repeated name.</summary>
    /// <param name="name">The decoded name.</param>
    /// <param name="value">The property value, or null for JSON null.</param>
    public void Add(string name, LuminJsonNode? value)
    {
        if (name is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(name));
        InsertAt(Count, name, value);
    }

    /// <summary>Tests whether a named property exists.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>Whether at least one property has that name.</returns>
    public bool ContainsKey(string name) => FindName(name) >= 0;

    /// <summary>Locates the last property with the specified name.</summary>
    /// <param name="name">The decoded name.</param>
    /// <param name="value">The node, including a JSON null node, or null for a missing property.</param>
    /// <returns>Whether a matching property exists.</returns>
    public bool TryGetPropertyValue(string name, [NotNullWhen(true)] out LuminJsonNode? value)
    {
        int index = FindName(name);
        value = index < 0 ? null : Child(index);
        return value is not null;
    }

    /// <summary>Removes the last matching property, revealing any earlier duplicate.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>Whether a property was removed.</returns>
    public bool Remove(string name)
    {
        int index = FindName(name);
        if (index < 0)
            return false;
        if (!Expanded)
        {
            Expand();
            index = FindName(name);
        }
        RemoveAt(index);
        return true;
    }

    /// <summary>Gets a live property value by name.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>The last matching node.</returns>
    internal LuminJsonNode Get(string name) => TryGetPropertyValue(name, out var value)
        ? value : LuminPackExceptionHelper.ThrowKeyNotFoundException<LuminJsonNode>();

    /// <summary>Sets the last matching property or appends a new property.</summary>
    /// <param name="name">The decoded name.</param>
    /// <param name="value">The property value.</param>
    internal void Set(string name, LuminJsonNode? value)
    {
        int index = FindName(name);
        if (index < 0)
            Add(name, value);
        else
            Replace(index, value);
    }

    /// <summary>Enumerates children in document order.</summary>
    /// <returns>A value-type enumerator.</returns>
    public Enumerator GetEnumerator() => new(this);

    /// <inheritdoc/>
    IEnumerator<KeyValuePair<string, LuminJsonNode>> IEnumerable<KeyValuePair<string, LuminJsonNode>>.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Traverses the direct children and checks for concurrent edits.</summary>
    public struct Enumerator : IEnumerator<KeyValuePair<string, LuminJsonNode>>
    {
        private readonly LuminJsonObject _owner;
        private readonly int _version;
        private int _next;
        private int _index;

        /// <summary>Starts a traversal of the container.</summary>
        /// <param name="owner">The owning container.</param>
        internal Enumerator(LuminJsonObject owner)
        {
            _owner = owner;
            _version = owner.Version;
            _index = -1;
            _next = owner.Source.Index + 1;
            Current = default!;
        }

        /// <inheritdoc/>
        public KeyValuePair<string, LuminJsonNode> Current { get; private set; }

        /// <inheritdoc/>
        readonly object IEnumerator.Current => Current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            _owner.CheckVersion(_version);
            if (++_index >= _owner.Count)
                return false;
            int position = _index;
            if (!_owner.Expanded)
            {
                position = _next + 1;
                _next = LuminJsonDocument.Next(_owner.Source.Document.Rows, position);
            }
            string name = _owner.Expanded ? _owner.NameOf(_owner.SlotAt(position)) : _owner.Source.Document.Decode(position - 1);
            Current = new KeyValuePair<string, LuminJsonNode>(name, _owner.Child(position));
            return true;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _owner.CheckVersion(_version);
            _index = -1;
            _next = _owner.Source.Index + 1;
            Current = default!;
        }

        /// <inheritdoc/>
        public readonly void Dispose() { }
    }
}
