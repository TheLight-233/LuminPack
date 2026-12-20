using System.Runtime.CompilerServices;
using LuminPack.Utility;
using LuminPack.Code;
using LuminPack.Core;

namespace LuminPack;

/// <summary>Shared child ownership and ordering for mutable objects and arrays.</summary>
public abstract class LuminJsonContainer : LuminJsonNode
{
    // In sparse mode only visited or replaced children have slots, ordered by source
    // row. Inserting or deleting a child expands this container's direct slots only.
    internal readonly struct Slot
    {
        internal readonly int Row;
        internal readonly string? Key;
        internal readonly LuminJsonNode? Node;

        /// <summary>Records an original child, an edited child or a new entry.</summary>
        /// <param name="row">Original value row, or minus one for a new entry.</param>
        /// <param name="key">An inserted key or a verified name hint for a single sparse child.</param>
        /// <param name="node">A materialized child, when available.</param>
        internal Slot(int row, string? key, LuminJsonNode? node)
        {
            Row = row;
            Key = key;
            Node = node;
        }
    }

    // Most patches follow a single path. Store that one child inline and only
    // allocate an array for a second visit or a structural edit of a wider node.
    private Slot _single;
    private Slot[]? _slots;
    internal int SlotCount { get; private set; }
    internal bool Expanded;
    internal int Version;
    private Dictionary<string, int>? _names;

    /// <summary>Creates an empty container or a lazily editable source view.</summary>
    /// <param name="source">The original container, or an undefined element.</param>
    private protected LuminJsonContainer(LuminJsonElement source) : base(source)
    {
        Expanded = Changed;
    }

    /// <summary>Reacquires an editable slot after any storage growth, within the current logical count.</summary>
    /// <param name="index">The selected ordinal.</param>
    /// <returns>A reference valid until the next structural edit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Slot SlotAt(int index)
    {
        if ((uint)index >= (uint)SlotCount)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        var slots = _slots;
        if (slots is null)
            return ref _single;
        return ref Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(slots), index);
    }

    /// <summary>Inserts one ordered slot, preserving the inline representation until a second child is stored.</summary>
    /// <param name="index">The checked insertion point.</param>
    /// <param name="value">The new slot.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void InsertSlot(int index, Slot value)
    {
        int count = SlotCount;
        if ((uint)index > (uint)count)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        if (count == 0)
        {
            _single = value;
            SlotCount = 1;
            return;
        }
        InsertAdditionalSlot(index, value, count);
    }

    /// <summary>Moves the inline child to ordered storage and grows that storage as needed.</summary>
    /// <param name="index">The checked insertion point.</param>
    /// <param name="value">The new slot.</param>
    /// <param name="count">The nonzero slot count before insertion.</param>
    private void InsertAdditionalSlot(int index, Slot value, int count)
    {
        var slots = _slots;
        if (slots is null)
        {
            slots = new Slot[4];
            // Only new entries carry a key once the single sparse slot is gone.
            LuminPackMarshal.GetNotNullArrayReference(slots) = !Expanded && _single.Key is not null
                ? new Slot(_single.Row, null, _single.Node) : _single;
            _single = default;
            _slots = slots;
        }
        if (count == slots.Length)
        {
            var larger = new Slot[checked(count * 2)];
            slots.AsSpan(0, index).CopyTo(larger);
            slots.AsSpan(index).CopyTo(larger.AsSpan(index + 1));
            _slots = slots = larger;
        }
        else if (index < count)
            slots.AsSpan(index, count - index).CopyTo(slots.AsSpan(index + 1));
        Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(slots), index) = value;
        SlotCount = count + 1;
    }

    /// <summary>Gets the number of direct children, retaining duplicate property names.</summary>
    public int Count => Expanded ? SlotCount : Source.Document.At(Source.Index + 1).ChildCount;

    /// <summary>Removes all children and detaches any materialized nodes.</summary>
    public void Clear()
    {
        if (Count == 0)
            return;
        Source = default;
        for (int i = 0; i < SlotCount; i++)
            if (SlotAt(i).Node is { } child)
                child.Parent = null;
        _slots = null;
        _single = default;
        SlotCount = 0;
        _names = null;
        Expanded = true;
        MarkChanged();
    }

    /// <summary>Removes the child at the specified zero-based ordinal.</summary>
    /// <param name="index">The array item or object property index.</param>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)Count)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        Expand();
        if (SlotAt(index).Node is { } child)
            child.Parent = null;
        int last = SlotCount - 1;
        if (index < last)
            _slots.AsSpan(index + 1, last - index).CopyTo(_slots.AsSpan(index));
        SlotAt(last) = default;
        SlotCount = last;
        if (last == 0)
        {
            Source = default;
            _slots = null;
        }
        _names = null;
        MarkChanged();
    }

    /// <summary>Expands the current container to a list of immediate child references without decoding values.</summary>
    internal void Expand()
    {
        if (Expanded)
            return;
        // Expanded source entries write the original name, including escapes.
        if (_single.Key is not null)
            _single = new Slot(_single.Row, null, _single.Node);
        int count = Count;
        int skipName = this is LuminJsonObject ? 1 : 0;
        int next = Source.Index + 2 + skipName;
        if (count > 1)
        {
            var rows = Source.Document.Rows;
            var children = new Slot[count];
            ref Slot first = ref LuminPackMarshal.GetNotNullArrayReference(children);
            int visited = 0;
            for (int i = 0; i < count; i++)
            {
                Unsafe.Add(ref first, i) = visited < SlotCount && SlotAt(visited).Row == next
                    ? SlotAt(visited++) : new Slot(next, null, null);
                next = LuminJsonDocument.Next(rows, next) + skipName;
            }
            _single = default;
            _slots = children;
        }
        else if (count == 1 && SlotCount == 0)
            _single = new Slot(next, null, null);
        SlotCount = count;
        Expanded = true;
    }

    /// <summary>Finds a decoded property in source or edited order.</summary>
    /// <param name="name">The decoded property name.</param>
    /// <returns>A source value row or dense ordinal, or minus one when absent.</returns>
    internal int FindName(string name)
    {
        if (name is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(name));
        if (!Expanded)
        {
            if (SlotCount == 1 && _single.Key == name)
                return _single.Row;
            int row = Source.Document.FindIndex(Source.Index, name.AsSpan());
            // Enumeration can materialize an earlier duplicate. Remember the
            // name only after lookup has verified the last matching row.
            if (SlotCount == 1 && row == _single.Row && name.Length <= 32)
                _single = new Slot(row, name, _single.Node);
            return row;
        }
        return FindExpandedName(name);
    }

    /// <summary>Finds a decoded name among an expanded object's direct children.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>The last matching slot or minus one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int FindExpandedName(string name)
    {
        if (SlotCount >= 32)
        {
            if (_names is null)
            {
                var names = new Dictionary<string, int>(SlotCount, StringComparer.Ordinal);
                for (int i = 0; i < SlotCount; i++)
                    names[NameOf(SlotAt(i))] = i;
                _names = names;
            }
            return _names.TryGetValue(name, out int found) ? found : -1;
        }
        return FindName(name.AsSpan());
    }

    /// <summary>Resolves a decoded pointer token without creating a lookup string.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>A source value row or dense ordinal, or minus one when absent.</returns>
    internal int FindName(ReadOnlySpan<char> name)
    {
        if (!Expanded)
            return Source.Document.FindIndex(Source.Index, name);
        for (int i = SlotCount - 1; i >= 0; i--)
        {
            var slot = SlotAt(i);
            if (slot.Key is not null ? slot.Key.AsSpan().SequenceEqual(name) :
                Source.Document.StringEquals(slot.Row - 1, name))
                return i;
        }
        return -1;
    }

    /// <summary>Gets the name of a direct property slot.</summary>
    /// <param name="slot">A direct child of an object.</param>
    /// <returns>The decoded name.</returns>
    internal string NameOf(Slot slot) => slot.Key ?? Source.Document.Decode(slot.Row - 1);

    /// <summary>Gets or materializes a single child, preserving reference identity for repeated access.</summary>
    /// <param name="position">A source row or dense index.</param>
    /// <returns>The live child.</returns>
    internal LuminJsonNode Child(int position)
    {
        if (!Expanded && SlotCount == 1 && _single.Row == position)
            return _single.Node!;
        int index = Expanded ? position : SparseIndex(position);
        if (index >= 0 && SlotAt(index).Node is { } existing)
            return existing;
        int row = Expanded ? SlotAt(index).Row : position;
        var node = Wrap(new LuminJsonElement(Source.Document, row));
        Store(index, row, node);
        return node;
    }

    /// <summary>Replaces a child without decoding the original value.</summary>
    /// <param name="position">A source row or dense index.</param>
    /// <param name="value">The new child or a JSON null.</param>
    internal void Replace(int position, LuminJsonNode? value)
    {
        int index = Expanded ? position : SparseIndex(position);
        var old = index >= 0 ? SlotAt(index).Node : null;
        if (old is not null && ReferenceEquals(old, value))
            return;
        var node = CheckChild(value);
        int row = Expanded ? SlotAt(index).Row : position;
        Store(index, row, node);
        if (old is not null)
            old.Parent = null;
        MarkChanged();
    }

    /// <summary>Stores a materialized node at a sparse insertion point or existing slot.</summary>
    /// <param name="index">An ordinal or complemented insertion point.</param>
    /// <param name="row">The original source row.</param>
    /// <param name="node">The attached child.</param>
    private void Store(int index, int row, LuminJsonNode node)
    {
        if (index < 0)
            InsertSlot(~index, new Slot(row, null, node));
        else
            SlotAt(index) = new Slot(row, SlotAt(index).Key, node);
        node.Parent = this;
    }

    /// <summary>Inserts a new child in document order.</summary>
    /// <param name="index">The destination ordinal.</param>
    /// <param name="name">A property name or null for an array.</param>
    /// <param name="value">The inserted value.</param>
    internal void InsertAt(int index, string? name, LuminJsonNode? value)
    {
        if ((uint)index > (uint)Count)
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(index));
        var node = CheckChild(value);
        if (name is not null)
            LuminPackJsonReader.ValidateDocumentText(name.AsSpan());
        Expand();
        InsertSlot(index, new Slot(-1, name, node));
        node.Parent = this;
        if (index != SlotCount - 1)
            _names = null;
        else if (_names is not null && name is not null)
            _names[name] = index;
        MarkChanged();
    }

    /// <summary>Rejects cycles and sharing before mutating either parent.</summary>
    /// <param name="value">The proposed child.</param>
    /// <returns>The node to attach.</returns>
    private LuminJsonNode CheckChild(LuminJsonNode? value)
    {
        if (value is null)
            return LuminJsonValue.CreateNull();
        if (value.Parent is not null)
            LuminPackExceptionHelper.ThrowInvalidOperationException("The JSON node already has a parent.");
        if (value is LuminJsonContainer)
            for (LuminJsonContainer? parent = this; parent is not null; parent = parent.Parent)
                if (ReferenceEquals(parent, value))
                    LuminPackExceptionHelper.ThrowInvalidOperationException("A JSON node cannot contain itself.");
        return value;
    }

    /// <summary>Locates a visited child without scanning unvisited siblings.</summary>
    /// <param name="row">The original value row.</param>
    /// <returns>The ordinal or a complemented insertion position.</returns>
    private int SparseIndex(int row)
    {
        int low = 0;
        int high = SlotCount - 1;
        if (high >= 0)
        {
            int last = SlotAt(high).Row;
            if (last <= row)
                return last == row ? high : ~SlotCount;
            high--;
        }
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int candidate = SlotAt(middle).Row;
            if (candidate == row)
                return middle;
            if (candidate < row)
                low = middle + 1;
            else
                high = middle - 1;
        }
        return ~low;
    }

    /// <summary>Invalidates direct enumeration and marks the affected path for writing.</summary>
    private void MarkChanged()
    {
        Version++;
        for (LuminJsonContainer? current = this; current is not null && !current.Changed; current = current.Parent)
            current.Changed = true;
    }

    /// <summary>Fails if the container changed while traversing its direct children.</summary>
    /// <param name="version">The original version.</param>
    internal void CheckVersion(int version)
    {
        if (Version != version)
            LuminPackExceptionHelper.ThrowInvalidOperationException("The JSON container changed during traversal.");
    }
}
