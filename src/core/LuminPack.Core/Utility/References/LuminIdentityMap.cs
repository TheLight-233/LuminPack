using System.Runtime.CompilerServices;
using LuminPack.Code;

namespace LuminPack.Utility;

/// <summary>Maps object identities to reference identifiers for one serialization operation.</summary>
/// <remarks>
/// Keys are compared by reference and hashed with <see cref="RuntimeHelpers.GetHashCode(object)"/>, so lookups make no
/// interface calls and never run application equality. Open addressing with linear probing keeps a lookup in one or two
/// cache lines; the table is cleared in place and keeps its capacity between operations.
/// </remarks>
internal sealed class LuminIdentityMap
{
    private const int MinCapacity = 16;
    private ReferenceSlot[] _keys;
    private uint[]? _values;
    private int _count;

    /// <summary>Allocates a power-of-two table with room for the known first identities at half load.</summary>
    /// <param name="initialCount">The number of identities known when the map is first needed.</param>
    /// <param name="storeIds">Whether the caller reads an identifier for each identity.</param>
    internal LuminIdentityMap(int initialCount = 0, bool storeIds = true)
    {
        int capacity = (int)LuminPackMarshal.RoundUpToPowerOf2((uint)Math.Max(MinCapacity / 2, initialCount) * 2);
        _keys = new ReferenceSlot[capacity];
        if (storeIds)
            _values = new uint[capacity];
    }

    /// <summary>Gets the number of registered identities.</summary>
    internal int Count => _count;

    /// <summary>Finds an existing writer id, or assigns the next id before returning the new reference.</summary>
    /// <param name="key">The object identity.</param>
    /// <param name="nextId">The writer's next available sequential id.</param>
    /// <returns>The new id or the complement of an existing id.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Track(object key, ref uint nextId)
    {
        if (TryLocate(key, out int index))
            return ~(int)_values![index];
        if (nextId > int.MaxValue)
            LuminPackExceptionHelper.ThrowMessage("Too many tracked references in one operation.");
        if (_count >= _keys.Length >> 1)
            index = GrowAndFindSlot(key);
        AddKey(index, key);
        uint id = nextId++;
        _values![index] = id;
        return (int)id;
    }

    /// <summary>Finds an existing identity or makes room for one without publishing it.</summary>
    /// <param name="key">The identity to locate.</param>
    /// <param name="exists">Whether the identity is present.</param>
    /// <returns>The slot valid until this map is next changed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int PrepareSlot(object key, out bool exists)
    {
        exists = TryLocate(key, out int index);
        return !exists && _count >= _keys.Length >> 1 ? GrowAndFindSlot(key) : index;
    }

    /// <summary>Locates an identity or its first free slot without publishing or growing the table.</summary>
    /// <param name="key">The identity to probe.</param>
    /// <param name="index">The matching or empty slot in the current table.</param>
    /// <returns>Whether the identity has already been registered.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryLocate(object key, out int index)
    {
        var keys = _keys;
        int mask = keys.Length - 1;
        index = Slot(key, mask);
        while (true)
        {
            object? current = Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(keys), (nint)(uint)index).Value;
            if (ReferenceEquals(current, key))
                return true;
            if (current is null)
                return false;
            index = (index + 1) & mask;
        }
    }

    /// <summary>Publishes an identity in a previously prepared empty slot.</summary>
    /// <param name="index">The unoccupied slot.</param>
    /// <param name="key">The identity to publish.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddKey(int index, object key)
    {
        Unsafe.Add(ref LuminPackMarshal.GetNotNullArrayReference(_keys), (nint)(uint)index).Value = key;
        _count++;
    }

    /// <summary>Records an identity in a reader's presence index.</summary>
    /// <param name="key">The identity to record.</param>
    internal void TryAddKey(object key)
    {
        int index = PrepareSlot(key, out bool exists);
        if (!exists)
            AddKey(index, key);
    }

    /// <summary>Registers an identity unless it is already present.</summary>
    /// <param name="key">The object identity.</param>
    /// <param name="value">The identifier.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void TryAdd(object key, uint value)
    {
        int index = PrepareSlot(key, out bool exists);
        if (exists)
            return;
        AddKey(index, key);
        _values![index] = value;
    }

    /// <summary>Checks whether an identity is registered.</summary>
    /// <param name="key">The object identity.</param>
    /// <returns>Whether the identity is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Contains(object key) => TryLocate(key, out _);

    /// <summary>Removes every identity while keeping the capacity.</summary>
    internal void Clear()
    {
        if (_count == 0)
            return;
        // A table grown by one large graph would make every later small operation clear it completely.
        if (_keys.Length > 4096 && _count <= _keys.Length >> 4)
        {
            var keys = new ReferenceSlot[MinCapacity];
            var values = _values is null ? null : new uint[MinCapacity];
            _keys = keys;
            _values = values;
        }
        else
            Array.Clear(_keys, 0, _keys.Length);
        _count = 0;
    }

    /// <summary>Selects a slot in the power-of-two identity table.</summary>
    /// <param name="key">The object identity.</param>
    /// <param name="mask">The table size minus one.</param>
    /// <returns>The first probe index.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Slot(object key, int mask)
    {
        int hash = RuntimeHelpers.GetHashCode(key);
#if NET8_0_OR_GREATER
        return hash & mask;
#else
        return (int)((uint)hash * 0x9E3779B9u >> 7) & mask;
#endif
    }

    /// <summary>Doubles the table and finds an empty slot for the new identity.</summary>
    /// <param name="key">The new object identity.</param>
    /// <returns>The new identity's empty slot.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int GrowAndFindSlot(object key)
    {
        var keys = _keys;
        var values = _values;
        int capacity = keys.Length * 2;
        var newKeys = new ReferenceSlot[capacity];
        var newValues = values is null ? null : new uint[capacity];
        int mask = capacity - 1;
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].Value is not { } existing)
                continue;
            int index = Slot(existing, mask);
            while (newKeys[index].Value is not null)
                index = (index + 1) & mask;
            newKeys[index].Value = existing;
            if (values is not null)
                newValues![index] = values[i];
        }
        int slot = Slot(key, mask);
        while (newKeys[slot].Value is not null)
            slot = (slot + 1) & mask;
        _keys = newKeys;
        _values = newValues;
        return slot;
    }
}
