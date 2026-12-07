using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;

namespace LuminPack.Core;

/// <summary>Retains validated incoming descriptor mappings for one generated receiving model.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class LuminPackVersionMapCache
{
    private const int MaximumMaps = 8;
    private readonly object _lookup;
    private Entry[]? _entries;
    private byte[]? _modelDescriptors;

    /// <summary>Creates the descriptor cache for one model.</summary>
    /// <param name="slotOf">The generated exact descriptor lookup.</param>
    public LuminPackVersionMapCache(LuminPackVersionSlot slotOf) => _lookup = slotOf;

    /// <summary>Creates a descriptor cache that also accepts one exact emitted alternate contract.</summary>
    /// <param name="slotOf">The generated exact primary descriptor lookup.</param>
    /// <param name="alternate">The optional exact alternate descriptor match.</param>
    public LuminPackVersionMapCache(LuminPackVersionSlot slotOf, LuminPackVersionMatch? alternate) =>
        _lookup = alternate is null ? slotOf : new PairedLookup(slotOf, alternate);

    /// <summary>Retains a stable copy of the owner model's immutable table for ordinal lookups.</summary>
    /// <param name="descriptors">The receiving model's descriptor bytes.</param>
    /// <returns>The shared immutable descriptor copy.</returns>
    internal byte[] GetModelDescriptors(ReadOnlySpan<byte> descriptors)
    {
        var copy = Volatile.Read(ref _modelDescriptors);
        if (copy is not null)
            return copy;
        copy = descriptors.ToArray();
        return Interlocked.CompareExchange(ref _modelDescriptors, copy, null) ?? copy;
    }

    /// <summary>Finds or builds the checked map for an incoming schema.</summary>
    /// <param name="schema">The incoming schema identity.</param>
    /// <param name="descriptors">The incoming descriptor bytes.</param>
    /// <returns>The validated map and its owned descriptor bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal (LuminPackDescriptorMap Map, byte[] Descriptors) Resolve(ulong schema, ReadOnlySpan<byte> descriptors)
        => ResolveCore(schema, descriptors, null);

    /// <summary>Resolves a schema from a descriptor snapshot already owned by the active registry.</summary>
    /// <param name="schema">The incoming schema identity.</param>
    /// <param name="descriptors">The earlier immutable descriptor snapshot.</param>
    /// <returns>The validated map and the retained descriptor snapshot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal (LuminPackDescriptorMap Map, byte[] Descriptors) ResolveOwned(ulong schema, byte[] descriptors)
        => ResolveCore(schema, descriptors, descriptors);

    /// <summary>Looks up a validated map and resolves new schemas with optional owned descriptors.</summary>
    /// <param name="schema">The incoming schema identity.</param>
    /// <param name="descriptors">The incoming descriptor bytes.</param>
    /// <param name="owned">The same bytes when the operation already owns an immutable array.</param>
    /// <returns>The validated map and its owned descriptor bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private (LuminPackDescriptorMap Map, byte[] Descriptors) ResolveCore(ulong schema, ReadOnlySpan<byte> descriptors, byte[]? owned)
    {
        var entries = Volatile.Read(ref _entries);
        var match = Find(entries, schema, descriptors);
        return match is null ? ResolveMissing(entries, schema, descriptors, owned) : (match.Map, match.Descriptors);
    }

    /// <summary>Validates an uncached table and publishes its entry if the cache has space.</summary>
    /// <param name="entries">The previously observed cache entries.</param>
    /// <param name="schema">The incoming schema identity.</param>
    /// <param name="descriptors">The incoming descriptor bytes.</param>
    /// <returns>The published or newly computed map and its owned descriptor bytes.</returns>
    /// <param name="owned">The immutable array when the operation already owns these bytes.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private (LuminPackDescriptorMap Map, byte[] Descriptors) ResolveMissing(Entry[]? entries, ulong schema,
        ReadOnlySpan<byte> descriptors, byte[]? owned)
    {
        if (LuminPackVersionRecord.ComputeSchema(descriptors) != schema)
            LuminPackExceptionHelper.ThrowFormatException("Invalid version-tolerant schema identity.");

        owned ??= descriptors.ToArray();
        var pair = _lookup as PairedLookup;
        var map = pair?.Alternate(schema, descriptors) == true
            ? LuminPackDescriptorMap.ExactAlternate
            : descriptors.IsEmpty
                ? new LuminPackDescriptorMap(Array.Empty<byte>(), Array.Empty<byte>(), default)
                : BuildMap(descriptors, pair?.SlotOf ?? (LuminPackVersionSlot)_lookup);
        Entry? entry = null;
        while ((entries?.Length ?? 0) < MaximumMaps)
        {
            int count = entries?.Length ?? 0;
            var next = new Entry[count + 1];
            entries?.CopyTo(next, 0);
            next[count] = entry ??= new Entry(schema, owned, map);
            var observed = Interlocked.CompareExchange(ref _entries, next, entries);
            if (ReferenceEquals(observed, entries))
                break;
            var winner = Find(observed, schema, descriptors);
            if (winner is not null)
                return (winner.Map, winner.Descriptors);
            entries = observed;
        }
        return (map, owned);
    }

    /// <summary>Looks up a schema and confirms the complete descriptor table on a hit.</summary>
    /// <param name="entries">The currently published cache entries.</param>
    /// <param name="schema">The incoming schema identity.</param>
    /// <param name="descriptors">The incoming descriptor bytes.</param>
    /// <returns>The exact matching entry, or null.</returns>
    private static Entry? Find(Entry[]? entries, ulong schema, ReadOnlySpan<byte> descriptors)
    {
        if (entries is not null)
            foreach (var entry in entries)
                if (entry.Schema == schema && descriptors.SequenceEqual(entry.Descriptors))
                    return entry;
        return null;
    }

    /// <summary>Validates incoming names and widths and resolves their receiving slots.</summary>
    /// <param name="descriptors">The complete incoming descriptor bytes.</param>
    /// <returns>The map and presence mask for this receiving model.</returns>
    /// <param name="slotOf">The generated primary descriptor lookup.</param>
    private static LuminPackDescriptorMap BuildMap(ReadOnlySpan<byte> descriptors, LuminPackVersionSlot slotOf)
    {
        int count = descriptors.Length / sizeof(ulong);
        var widths = new byte[count];
        var slots = new byte[count];
        var present = new VersionPresence();
        // ComputeSchema limits the table to 249 fields. One-based ordinals fit in a byte.
        // Zero marks a free bucket, even when a member's name key is zero.
        const int Mask = 511;
        Span<byte> ordinals = stackalloc byte[Mask + 1];
        ordinals.Clear();
        for (int index = 0; index < count; index++)
        {
            ulong descriptor = LuminPackReader.Read<ulong>(
                ref MemoryMarshal.GetReference(descriptors.Slice(index * sizeof(ulong), sizeof(ulong))));
            uint nameKey = (uint)descriptor;
            byte width = (byte)(descriptor >> 56);
            if (width is > 250 and < 254)
                LuminPackExceptionHelper.ThrowFormatException("Invalid version-tolerant width code.");

            int bucket = (int)(unchecked(nameKey * 0x9E3779B9u) >> 23);
            for (int previous; (previous = ordinals[bucket]) != 0; bucket = (bucket + 1) & Mask)
            {
                uint previousKey = BinaryPrimitives.ReadUInt32LittleEndian(descriptors.Slice((previous - 1) * sizeof(ulong)));
                if (nameKey == previousKey)
                    LuminPackExceptionHelper.ThrowFormatException("Duplicate version-tolerant member identity.");
            }
            ordinals[bucket] = (byte)(index + 1);

            int slot = slotOf(nameKey, out ulong expected);
            if (slot >= 0)
            {
                if (descriptor != expected)
                    LuminPackExceptionHelper.ThrowFormatException("The version-tolerant member type or binary profile has changed.");
                if (!present.Add(slot))
                    LuminPackExceptionHelper.ThrowFormatException("Duplicate version-tolerant member identity.");
            }
            slots[index] = (byte)slot;
            widths[index] = width;
        }
        return new LuminPackDescriptorMap(slots, widths, present);
    }

    private sealed class PairedLookup(LuminPackVersionSlot slotOf, LuminPackVersionMatch alternate)
    {
        internal readonly LuminPackVersionSlot SlotOf = slotOf;
        internal readonly LuminPackVersionMatch Alternate = alternate;
    }

    internal sealed class Entry(ulong schema, byte[] descriptors, LuminPackDescriptorMap map)
    {
        internal readonly ulong Schema = schema;
        internal readonly byte[] Descriptors = descriptors;
        internal readonly LuminPackDescriptorMap Map = map;
    }
}
