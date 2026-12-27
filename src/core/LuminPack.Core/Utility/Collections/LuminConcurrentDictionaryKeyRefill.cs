#if NET9_0_OR_GREATER
using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Starts an order-independent refill of an ordinal string dictionary.</summary>
    /// <param name="map">The existing dictionary.</param>
    /// <param name="count">The validated pair count.</param>
    /// <param name="refill">The refill state to release after reading.</param>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <returns>Whether the dictionary supports lookup by decoded key.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryBeginConcurrentDictionaryKeyRefill<TValue>(ConcurrentDictionary<string, TValue> map, int count,
        out ConcurrentDictionaryKeyRefill<TValue> refill)
    {
        // A value type containing references cannot use the raw staging contract.
        if (typeof(TValue).IsValueType && RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() ||
            (typeof(TValue).IsValueType || typeof(TValue) == typeof(string)) && map.GetType() != typeof(ConcurrentDictionary<string, TValue>))
        {
            refill = default;
            return false;
        }

        var comparer = map.Comparer;
        if (map.Count == count &&
            (ReferenceEquals(comparer, EqualityComparer<string>.Default) || ReferenceEquals(comparer, StringComparer.Ordinal)) &&
            map.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup))
        {
            refill = new(map, lookup, count);
            return true;
        }

        refill = default;
        return false;
    }
}

/// <summary>Refills an existing string-keyed dictionary while staging the record for a possible set change.</summary>
/// <typeparam name="TValue">The dictionary value type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct ConcurrentDictionaryKeyRefill<TValue> : IDisposable
{
    [ThreadStatic]
    private static HashSet<string>? _cachedKeys;

    private readonly ConcurrentDictionary<string, TValue> _map;
    private readonly ConcurrentDictionary<string, TValue>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly HashSet<string> _keys;
    private readonly int _count;
    private KeyValuePair<string, TValue>[]? _pairs;
    private int _written;
    private bool _sameKeys;
    private bool _freshKeys;

    /// <summary>Rents the staging storage and the duplicate detector for this read.</summary>
    /// <param name="map">The target dictionary.</param>
    /// <param name="lookup">Its alternate string-key lookup.</param>
    /// <param name="count">The validated pair count.</param>
    internal ConcurrentDictionaryKeyRefill(ConcurrentDictionary<string, TValue> map,
        ConcurrentDictionary<string, TValue>.AlternateLookup<ReadOnlySpan<char>> lookup, int count)
    {
        _map = map;
        _lookup = lookup;
        _count = count;
        _keys = _cachedKeys ?? new HashSet<string>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        _cachedKeys = null;
        _keys.EnsureCapacity(count);
        _pairs = ArrayPool<KeyValuePair<string, TValue>>.Shared.Rent(count);
        _written = 0;
        _sameKeys = true;
        _freshKeys = false;
    }

    /// <summary>Reads a key and finds its prior value when this is the key's first occurrence.</summary>
    /// <param name="reader">The reader positioned at the fixed UTF-16 key record.</param>
    /// <param name="previous">The candidate value for reuse.</param>
    /// <returns>The decoded key or the existing equal key instance.</returns>
    public string ReadKey(scoped ref LuminPackReader reader, out TValue previous)
    {
        return MatchBinaryKey(ref reader, out previous, deferNull: false);
    }

    /// <summary>Looks up the next direct scalar key until the input first differs from the destination.</summary>
    /// <param name="reader">The reader positioned at a fixed UTF-16 key.</param>
    /// <param name="previous">The old scalar value, when available.</param>
    /// <returns>The decoded key. A null key is rejected after its value is decoded.</returns>
    public string ReadScalarKey(scoped ref LuminPackReader reader, out TValue previous)
    {
        if (_freshKeys)
        {
            previous = default!;
            return reader.Read<LuminPackUtf16LengthOptions>((string?)null)!;
        }
        return MatchBinaryKey(ref reader, out previous, deferNull: true);
    }

    /// <summary>Finds a binary key once and records a missing or repeated key.</summary>
    /// <param name="reader">The reader positioned at a fixed UTF-16 key.</param>
    /// <param name="previous">The old value, when available.</param>
    /// <param name="deferNull">Whether null keys are diagnosed after decoding the value.</param>
    /// <returns>The existing key or the decoded name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string MatchBinaryKey(scoped ref LuminPackReader reader, out TValue previous, bool deferNull)
    {
        string key = reader.ReadConcurrentDictionaryKey(_lookup, out bool found, out previous, deferNull);
        if (!found || !_keys.Add(key))
        {
            _sameKeys = false;
            previous = default!;
        }
        return key;
    }

    /// <summary>Matches an unescaped JSON property name against the current ordinal key set.</summary>
    /// <typeparam name="TOptions">The selected built-in document profile.</typeparam>
    /// <param name="reader">The reader positioned on a string property.</param>
    /// <param name="previous">The existing scalar for the first occurrence of a matching key.</param>
    /// <returns>The stored key or a newly materialized property name.</returns>
    public string ReadJsonKey<TOptions>(scoped ref LuminPackJsonReader reader, out TValue previous)
        where TOptions : struct, ILuminPackOptions
    {
        string result = default(TOptions).JsonByteCount(1) == 1
            ? MatchUtf8Key(reader.ReadStringUtf8<TOptions>(), out previous)
            : MatchKey(reader.ReadStringUtf16<TOptions>(), out previous);
        reader.CompleteValue();
        return result;
    }

    /// <summary>Stages complete literal properties using the same key lookup and prior values as the token loop.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="reader">The reader on the first name. Returns on the next selected name or the object terminator.</param>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void StageJsonPrefix<TOptions>(scoped ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions
    {
        if (!LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true) ||
            !LuminPackMarshal.CanReadJsonScalarMap<TValue, TOptions>())
            return;
        bool selected = true;
        Span<char> scratch = default(TOptions).JsonByteCount(1) == 1 ? stackalloc char[128] : default;
        if (typeof(TValue) == typeof(string) && default(TOptions).JsonByteCount(1) == 2)
        {
            while (reader.TryGetUtf16Pair<TOptions>(selected, out var name, out var payload, out int width))
            {
                string key = MatchKey(name, out var previous);
                string seed = Unsafe.As<TValue, string>(ref previous);
                string value = seed is not null && payload.SequenceEqual(seed.AsSpan()) ? seed : new string(payload);
                reader.Advance(width);
                reader.CompleteValue();
                StageScalar(key, Unsafe.As<string, TValue>(ref value), previous);
                selected = false;
            }
        }
        else if (typeof(TValue) == typeof(string))
        {
            while (reader.TryGetAsciiPair<TOptions>(selected, out var name, out var payload, out int width))
            {
                string key = MatchAsciiKey(scratch, name, out var previous);
                string value = LuminPackJsonReader.MatchAsciiString(payload, Unsafe.As<TValue, string>(ref previous));
                reader.Advance(width);
                reader.CompleteValue();
                StageScalar(key, Unsafe.As<string, TValue>(ref value), previous);
                selected = false;
            }
        }
        else
        {
            while (reader.TryReadLookupProperty<TOptions>(selected, out var text))
            {
                string key = default(TOptions).JsonByteCount(1) == 1
                    ? MatchAsciiKey(scratch, text, out var previous)
                    : MatchKey(MemoryMarshal.Cast<byte, char>(text), out previous);
                var value = LuminPackMarshal.ReadJsonMapValue<TValue, TOptions>(ref reader, previous);
                StageScalar(key, value, previous);
                selected = false;
            }
        }
        // Leave a failed first probe on its already selected name. After any success the
        // ordinary reader still owns the separator and selects the next token exactly once.
        if (!selected && !reader.Read<TOptions>())
            LuminPackExceptionHelper.ThrowFormatException("Expected the end of the JSON dictionary object.");
    }

    /// <summary>Widens a checked ASCII name into the current operation buffer for the ordinal lookup.</summary>
    /// <param name="scratch">The temporary character window shared by this prefix.</param>
    /// <param name="bytes">The verified name.</param>
    /// <param name="previous">The previous value when the name matches.</param>
    /// <returns>The canonical key when found or a new string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string MatchAsciiKey(scoped Span<char> scratch, ReadOnlySpan<byte> bytes, out TValue previous)
    {
        if (bytes.Length > scratch.Length || System.Text.Ascii.ToUtf16(bytes, scratch, out int written) != OperationStatus.Done)
            return MatchUtf8Key(bytes, out previous);
        return MatchKey(scratch.Slice(0, written), out previous);
    }

    /// <summary>Decodes a UTF-8 property using the same replacement behavior as the string reader.</summary>
    /// <param name="bytes">The unescaped property text.</param>
    /// <param name="previous">The matching scalar, when available.</param>
    /// <returns>The stored or decoded key.</returns>
    [SkipLocalsInit]
    private string MatchUtf8Key(ReadOnlySpan<byte> bytes, out TValue previous)
    {
        // Each UTF-8 input byte produces at most one UTF-16 code unit.
        if (bytes.Length <= 128)
        {
            Span<char> text = stackalloc char[128];
            int written = Encoding.UTF8.GetChars(bytes, text);
            return MatchKey(text[..written], out previous);
        }
        var buffer = ArrayPool<char>.Shared.Rent(bytes.Length);
        try
        {
            int written = Encoding.UTF8.GetChars(bytes, buffer);
            return MatchKey(buffer.AsSpan(0, written), out previous);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>Matches a JSON property once, regardless of the target's enumeration order.</summary>
    /// <param name="text">The complete property name.</param>
    /// <param name="previous">The matching scalar, when available.</param>
    /// <returns>The stored or decoded key.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string MatchKey(scoped ReadOnlySpan<char> text, out TValue previous)
    {
        if (_lookup.TryGetValue(text, out string? key, out previous!) && (!_sameKeys || _keys.Add(key)))
            return key;
        _sameKeys = false;
        previous = default!;
        return key ?? new string(text);
    }

    /// <summary>Stages a callback-free value. Binary reads can skip further lookups after the first change.</summary>
    /// <param name="key">The nonnull decoded key.</param>
    /// <param name="value">The decoded value.</param>
    /// <param name="previous">The old value from the key lookup.</param>
    public void StageScalar(string key, TValue value, TValue previous)
    {
        if (key is null)
            LuminPackExceptionHelper.ThrowArgumentNullException("key");
        var pairs = _pairs!;
        if (_written == pairs.Length)
            pairs = Grow(pairs);
        pairs[_written++] = new(key, value);
        if (!_sameKeys || !ConcurrentDictionaryRefill<string, TValue>.SameValue(ref value, ref previous))
        {
            _sameKeys = false;
            _freshKeys = true;
        }
    }

    /// <summary>Extends a full JSON lease without retaining the replaced reference slots.</summary>
    /// <param name="pairs">The full lease.</param>
    /// <returns>The larger active lease.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private KeyValuePair<string, TValue>[] Grow(KeyValuePair<string, TValue>[] pairs)
    {
        var larger = ArrayPool<KeyValuePair<string, TValue>>.Shared.Rent(checked(_written * 2));
        Array.Copy(pairs, larger, _written);
        _pairs = larger;
        ArrayPool<KeyValuePair<string, TValue>>.Shared.Return(pairs, clearArray: true);
        return larger;
    }

    /// <summary>Stages one pair and publishes a changed value while all keys still match.</summary>
    /// <param name="key">The decoded key.</param>
    /// <param name="value">The decoded value.</param>
    /// <param name="previous">The value supplied by <see cref="ReadKey"/>.</param>
    public void Store(string key, TValue value, TValue previous)
    {
        _pairs![_written++] = new(key, value);
        if (_sameKeys && !ConcurrentDictionaryRefill<string, TValue>.SameValue(ref value, ref previous))
            _map[key] = value;
    }

    /// <summary>Keeps a complete match or replaces the table with the staged entries.</summary>
    public void Complete()
    {
        if (_sameKeys && _written == _count && _map.Count == _count)
            return;

        var pairs = _pairs!;
        if (LuminPackCollectionAccess.TryRefillStagedConcurrentDictionary(_map, pairs, _written))
            return;

        RestorePrefix();
    }

    /// <summary>Replays only complete pairs to preserve the scalar failure prefix and first-key semantics.</summary>
    public void RestorePrefix()
    {
        if (_pairs is not { } pairs)
            return;
        _map.Clear();
        for (int i = 0; i < _written; i++)
            _map.TryAdd(pairs[i].Key, pairs[i].Value);
    }

    /// <summary>Returns operation-local staging even when decoding fails.</summary>
    public void Dispose()
    {
        if (_pairs is not { } pairs)
            return;

        _pairs = null;
        _keys.Clear();
        if (_count <= 4096)
            _cachedKeys = _keys;
        ArrayPool<KeyValuePair<string, TValue>>.Shared.Return(pairs, clearArray: true);
    }
}
#endif
