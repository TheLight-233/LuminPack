using System.Collections;
using LuminPack.Code;

namespace LuminPack;

/// <summary>An ordered, editable JSON array.</summary>
public sealed class LuminJsonArray : LuminJsonContainer, IEnumerable<LuminJsonNode>
{
    /// <summary>Creates an empty array.</summary>
    public LuminJsonArray() : base(default) { }

    /// <summary>Creates an array over an original subtree.</summary>
    /// <param name="source">The array token.</param>
    internal LuminJsonArray(LuminJsonElement source) : base(source) { }

    /// <inheritdoc/>
    public override LuminJsonValueKind ValueKind => LuminJsonValueKind.Array;

    /// <summary>Appends a value to the array.</summary>
    /// <param name="value">The new value, or null for JSON null.</param>
    public void Add(LuminJsonNode? value) => InsertAt(Count, null, value);

    /// <summary>Inserts an item before the supplied index.</summary>
    /// <param name="index">The zero-based index, including the end of the array.</param>
    /// <param name="value">The value to insert.</param>
    public void Insert(int index, LuminJsonNode? value) => InsertAt(index, null, value);

    /// <summary>Gets a single child by ordinal.</summary>
    /// <param name="index">The item index.</param>
    /// <returns>The live child.</returns>
    internal LuminJsonNode Get(int index) => Child(Position(index));

    /// <summary>Replaces one item without expanding the other array elements.</summary>
    /// <param name="index">The item index.</param>
    /// <param name="value">The new child.</param>
    internal void Set(int index, LuminJsonNode? value) => Replace(Position(index), value);

    /// <summary>Resolves the current representation of an item position.</summary>
    /// <param name="index">The item index.</param>
    /// <returns>A source row or a list ordinal.</returns>
    private int Position(int index)
    {
        if (!Expanded)
            return Source.Document.ArrayItem(Source.Index, index).Index;
        if ((uint)index >= (uint)Count)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        return index;
    }

    /// <summary>Enumerates children in document order.</summary>
    /// <returns>A value-type enumerator.</returns>
    public Enumerator GetEnumerator() => new(this);

    /// <inheritdoc/>
    IEnumerator<LuminJsonNode> IEnumerable<LuminJsonNode>.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Traverses the direct children and checks for concurrent edits.</summary>
    public struct Enumerator : IEnumerator<LuminJsonNode>
    {
        private readonly LuminJsonArray _owner;
        private readonly int _version;
        private int _next;
        private int _index;

        /// <summary>Starts a traversal of the container.</summary>
        /// <param name="owner">The owning container.</param>
        internal Enumerator(LuminJsonArray owner)
        {
            _owner = owner;
            _version = owner.Version;
            _index = -1;
            _next = owner.Source.Index + 2;
            Current = default!;
        }

        /// <inheritdoc/>
        public LuminJsonNode Current { get; private set; }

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
                position = _next;
                _next = LuminJsonDocument.Next(_owner.Source.Document.Rows, position);
            }
            Current = _owner.Child(position);
            return true;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _owner.CheckVersion(_version);
            _index = -1;
            _next = _owner.Source.Index + 2;
            Current = default!;
        }

        /// <inheritdoc/>
        public readonly void Dispose() { }
    }
}
