using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading;

namespace LuminPack.Code;

/// <summary>Retains registered delegates for their payload type's lifetime without rooting collectible payload assemblies.</summary>
/// <remarks>Method-table indexes hold weak references. The conditional table owns each complete entry while its payload type is alive.</remarks>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public sealed class LuminPackFormatterTable
{
    private ConditionalWeakTable<Type, Entry>? _owners;
    private ConcurrentDictionary<nint, WeakReference<Entry>> _entries;

    /// <summary>Shares an empty index until a table publishes its first registration.</summary>
    private static class EmptyIndex
    {
        internal static readonly ConcurrentDictionary<nint, WeakReference<Entry>> Instance = new(concurrencyLevel: 1, capacity: 1);
    }

    /// <summary>Creates an empty formatter table.</summary>
    public LuminPackFormatterTable() => _entries = EmptyIndex.Instance;

    /// <summary>Reserves room for a known set of operations.</summary>
    /// <param name="capacity">The expected number of formatters.</param>
    internal LuminPackFormatterTable(int capacity)
    {
        _owners = new();
        // _owners already serializes all writes. Readers do not take the dictionary's write lock.
        _entries = new(concurrencyLevel: 1, capacity);
    }

    /// <summary>Publishes the generated operations available for a payload in one consuming assembly.</summary>
    /// <typeparam name="T">The exact closed payload type.</typeparam>
    /// <param name="write">The binary writer, when emitted.</param>
    /// <param name="read">The binary reader, when emitted.</param>
    /// <param name="writeJson">The JSON writer, when emitted.</param>
    /// <param name="readJson">The JSON reader, when emitted.</param>
    internal void RegisterGenerated<T>(LuminPackWriteDelegate<T>? write, LuminPackReadDelegate<T>? read,
        LuminPackJsonWriteDelegate<T>? writeJson, LuminPackJsonReadDelegate<T>? readJson)
    {
        TryAdd(typeof(T), new LuminPackFormatter
        {
            WriteValue = write,
            ReadValue = read,
            WriteValueJson = writeJson,
            ReadValueJson = readJson
        });
    }

    /// <summary>Publishes an explicit entry and then invalidates cached lookups.</summary>
    /// <param name="type">The registration's lifetime owner.</param>
    /// <param name="formatter">The validated formatter entry.</param>
    /// <param name="duplicateMessage">The diagnostic for an entry already in this table.</param>
    internal void PublishExplicit(Type type, LuminPackFormatter formatter, string duplicateMessage)
    {
        if (!TryAdd(type, formatter))
            LuminPackExceptionHelper.ThrowArgumentException(duplicateMessage);
        Interlocked.Increment(ref LuminPackCompiledFormatterTables.Revision);
    }

    /// <summary>Publishes one complete registration for a payload type.</summary>
    /// <param name="type">The registration's lifetime owner.</param>
    /// <param name="formatter">The complete immutable registration value.</param>
    /// <returns>False when this type already has a live registration.</returns>
    public bool TryAdd(Type type, LuminPackFormatter formatter)
    {
        var owners = Volatile.Read(ref _owners);
        if (owners is null)
        {
            // All first writers must lock the same owner table before publishing an index.
            var first = new ConditionalWeakTable<Type, Entry>();
            owners = Interlocked.CompareExchange(ref _owners, first, null) ?? first;
        }
        lock (owners)
        {
            if (owners.TryGetValue(type, out _))
                return false;
            var entries = _entries;
            if (ReferenceEquals(entries, EmptyIndex.Instance))
            {
                entries = new();
                Volatile.Write(ref _entries, entries);
            }
            var entry = new Entry(formatter);
            var weak = new WeakReference<Entry>(entry);
            owners.Add(type, entry);
            nint key = 0;
            try
            {
                key = LuminPackMarshal.GetMethodTable(type);
                entries[key] = weak;
            }
            catch (Exception error)
            {
                // A virtual TypeHandle getter can fail or reenter. Release only this registration's reservation.
                if (entries.TryGetValue(key, out var published) && ReferenceEquals(published, weak))
                    entries.TryRemove(key, out _);
                owners.Remove(type);
                LuminPackExceptionHelper.Rethrow(error);
            }
            return true;
        }
    }

    /// <summary>Finds a live registration by its payload method table.</summary>
    /// <param name="key">The payload method table.</param>
    /// <param name="formatter">Receives the complete registration.</param>
    /// <returns>Whether the payload still owns a registration.</returns>
    public bool TryGetValue(nint key, out LuminPackFormatter formatter)
    {
        if (Volatile.Read(ref _entries).TryGetValue(key, out var weak) && weak.TryGetTarget(out var entry))
        {
            formatter = entry.Formatter;
            return true;
        }
        formatter = default;
        return false;
    }

    /// <summary>Finds a live Union case by wire tag.</summary>
    /// <param name="tag">The requested case tag.</param>
    /// <param name="formatter">Receives the complete case registration.</param>
    /// <returns>Whether a live case owns this tag.</returns>
    public bool TryGetTag(int tag, out LuminPackFormatter formatter)
    {
        foreach (var pair in Volatile.Read(ref _entries))
            if (pair.Value.TryGetTarget(out var entry) && entry.Formatter.Tag == tag)
            {
                formatter = entry.Formatter;
                return true;
            }
        formatter = default;
        return false;
    }

    /// <summary>Gets the weak index entry for a just-published registration.</summary>
    /// <param name="type">The registration's lifetime owner.</param>
    /// <returns>The weak reference stored in the method-table index.</returns>
    internal WeakReference<Entry> GetEntryReference(Type type) => Volatile.Read(ref _entries)[LuminPackMarshal.GetMethodTable(type)];

    /// <summary>Stores the complete value behind an ephemeron and weak indexes.</summary>
    internal sealed class Entry
    {
        internal readonly LuminPackFormatter Formatter;

        /// <summary>Freezes the registration value before publication.</summary>
        /// <param name="formatter">The complete registration.</param>
        internal Entry(LuminPackFormatter formatter) => Formatter = formatter;
    }
}
