#if NET8_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Consumes an immediate object terminator after the final generated field.</summary>
    /// <typeparam name="TOptions">The document's compiled JSON profile.</typeparam>
    /// <returns>True on a checked object end, or false with the reader unchanged.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadObjectEnd<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        bool strict = IsBuiltInStrictJson<TOptions>();
        if ((!strict && !CanStageCollection<TOptions>(includeTokens: true)) ||
            (strict && GrammarState != JsonStateAfterValue) ||
            !TryReadCurrentChar<TOptions>(out char head) || head != '}' || Depth <= 0 || !IsCurrentContainerObject())
            return false;

        Advance(default(TOptions).JsonByteCount(1));
        CloseContainer(true);
        CurrentTokenType = JsonTokenType.ObjectEnd;
        return true;
    }

    /// <summary>Matches a complete generated framework field head and selects its value without decoding the name.</summary>
    /// <typeparam name="TOptions">The fixed document profile.</typeparam>
    /// <param name="utf8Head">A quoted UTF-8 field name and colon, including the comma on later fields.</param>
    /// <param name="utf16Head">The corresponding generated UTF-16 literal.</param>
    /// <returns>True with a selected value, or false with the original cursor and grammar state.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadNamedField<TOptions>(ReadOnlySpan<byte> utf8Head, ReadOnlySpan<char> utf16Head)
        where TOptions : struct, ILuminPackOptions
    {
        if (!LuminPackMarshal.ConstantStringProfile<TOptions>() && !IsBuiltInStrictJson<TOptions>())
            return false;
        int step = default(TOptions).JsonByteCount(1);
        bool utf8 = step == 1;
        ReadOnlySpan<byte> head = utf8 ? utf8Head : MemoryMarshal.AsBytes(utf16Head);
        long remaining = (long)Remaining;
        if (head.Length < 3 * step || (ulong)remaining > (uint)Buffer.Length || remaining - head.Length < step ||
            !MemoryMarshal.CreateReadOnlySpan(ref Current, head.Length).SequenceEqual(head))
            return false;

        // A truncated or malformed value must still go through the original name and colon transitions.
        if (!IsCompactValueHead((char)LoadPlainNumberCodeUnit(ref Current, head.Length, step)))
            return false;
        bool first = utf8 ? utf8Head[0] == '"' : utf16Head[0] == '"';
        if (first && CurrentTokenType != JsonTokenType.ObjectStart)
            return false;
        if (utf8 ? utf8Head[^1] != ':' || utf8Head[^2] != '"' || !first && (utf8Head[0] != ',' || utf8Head[1] != '"')
                 : utf16Head[^1] != ':' || utf16Head[^2] != '"' || !first && (utf16Head[0] != ',' || utf16Head[1] != '"'))
            return false;
        if (default(TOptions).TracksJsonGrammar())
        {
            if (Depth <= 0 || !IsCurrentContainerObject() || (first ? !IsNameState(GrammarState) : GrammarState != JsonStateAfterValue))
                return false;
            GrammarState = JsonStateValue;
        }
        CompleteValue();
        return SelectPropertyValue<TOptions>(Position + head.Length);
    }

    /// <summary>Reads a selected canonical integer property without allocating its string representation.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="TKey">The exact fixed-width integer key type.</typeparam>
    /// <param name="key">The checked property key, or the default value on a miss.</param>
    /// <returns>True after the closing quote, or false with the original token and position intact.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadIntegerPropertyName<TOptions, TKey>(out TKey key)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        key = default;
        bool strict = IsBuiltInStrictJson<TOptions>();
        if (!LuminPackMarshal.IsFixedInteger<TKey>() || (!strict && !CanStageCollection<TOptions>(includeTokens: true)) ||
            CurrentTokenType != JsonTokenType.String || Depth <= 0 || !IsCurrentContainerObject() ||
            (strict && GrammarState != JsonStateColon) || !HasArrayCapacityInput<TOptions>(3))
            return false;

        if (!TryScanIntegerName<TOptions, TKey>(Position, out key, out int end))
            return false;
        Position = end;
        CompleteValue();
        return true;
    }

    /// <summary>Reads an integer property and selects its value when both delimiters are adjacent.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <typeparam name="TKey">The exact fixed-width integer key type.</typeparam>
    /// <param name="selected">Whether the first name token was already selected.</param>
    /// <param name="key">The checked integer name, or the default value on a miss.</param>
    /// <returns>True with a selected value, or false without changing the input cursor or grammar.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryReadIntegerProperty<TOptions, TKey>(bool selected, out TKey key)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        key = default;
        bool strict = IsBuiltInStrictJson<TOptions>();
        if (!LuminPackMarshal.IsFixedInteger<TKey>() || (!strict && !CanStageCollection<TOptions>(includeTokens: true)) ||
            Depth <= 0 || !IsCurrentContainerObject() || !HasArrayCapacityInput<TOptions>(5))
            return false;
        int position = Position;
        int step = default(TOptions).JsonByteCount(1);
        ref byte source = ref MemoryMarshal.GetReference(Buffer);
        if (selected)
        {
            if (CurrentTokenType != JsonTokenType.String || (strict && GrammarState != JsonStateColon))
                return false;
        }
        else if (CurrentTokenType == JsonTokenType.ObjectStart)
        {
            if (strict && GrammarState != JsonStateNameOrEnd)
                return false;
        }
        else
        {
            if ((strict && GrammarState != JsonStateAfterValue) || LoadPlainNumberCodeUnit(ref source, position, step) != ',')
                return false;
            position += step;
        }
        if (!TryScanIntegerName<TOptions, TKey>(position, out var number, out int end) || end > Buffer.Length - 2 * step ||
            LoadPlainNumberCodeUnit(ref source, end, step) != ':')
            return false;
        char head = (char)LoadPlainNumberCodeUnit(ref source, end + step, step);
        if (head == '"' || (uint)(head - '0') <= 9u || head == '-')
        {
            key = number;
            Position = end + step;
            CurrentTokenType = head == '"' ? JsonTokenType.String : JsonTokenType.Number;
            if (strict)
                GrammarState = JsonStateAfterValue;
            return true;
        }
        if (!IsCompactValueHead(head))
            return false;
        key = number;
        CompleteValue();
        if (strict)
            GrammarState = JsonStateValue;
        return SelectPropertyValue<TOptions>(end + step);
    }

    /// <summary>Scans a quoted canonical decimal key with at least three input units available.</summary>
    /// <typeparam name="TOptions">The admitted document profile.</typeparam>
    /// <typeparam name="TKey">The admitted integer key type.</typeparam>
    /// <param name="position">The candidate opening quote.</param>
    /// <param name="key">The checked integer, or the default value on a miss.</param>
    /// <param name="end">The byte offset following the closing quote on success.</param>
    /// <returns>Whether the complete name represents a single in-range decimal integer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryScanIntegerName<TOptions, TKey>(int position, out TKey key, out int end)
        where TOptions : struct, ILuminPackOptions where TKey : unmanaged
    {
        int step = default(TOptions).JsonByteCount(1);
        key = default;
        end = 0;
        int last = Buffer.Length - step;
        ref byte source = ref MemoryMarshal.GetReference(Buffer);
        if (LoadPlainNumberCodeUnit(ref source, position, step) != '"')
            return false;
        position += step;
        int unit = LoadPlainNumberCodeUnit(ref source, position, step);
        bool signed = typeof(TKey) == typeof(int) || typeof(TKey) == typeof(long) ||
            typeof(TKey) == typeof(short) || typeof(TKey) == typeof(sbyte);
        bool negative = unit == '-';
        if (negative)
        {
            if (!signed)
                return false;
            position += step;
            unit = LoadPlainNumberCodeUnit(ref source, position, step);
        }

        uint first = (uint)(unit - '0');
        if (first > 9 || (first == 0 && negative))
            return false;
        ulong magnitude = first;
        int start = position;
        // One delimiter after at most ten or nineteen digits. Only UInt64 can use a twentieth digit.
        // Keep the byte distance to the end, including a possible incomplete UTF-16 unit.
        int digits = Unsafe.SizeOf<TKey>() <= 4 ? 10 : 19;
        int limit = position + Math.Min(last - position, digits * step);
        if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian)
        {
            while (position < limit - 4 * step)
            {
                // After removing the ASCII bias, both d and d + 6 must fit in a nibble in every lane.
                // Reduce four validated digits to pairs in UTF-8 or multiply by the four place values in UTF-16.
                ref byte block = ref Unsafe.Add(ref source, position + step);
                uint group;
                if (step == 1)
                {
                    uint bytes = Unsafe.ReadUnaligned<uint>(ref block) ^ 0x30303030u;
                    if (((bytes | unchecked(bytes + 0x06060606u)) & 0xf0f0f0f0u) != 0)
                        break;
                    uint pairs = (bytes * 10 + (bytes >> 8)) & 0x00ff00ffu;
                    group = unchecked(pairs * 0x00640001u) >> 16;
                }
                else
                {
                    ulong words = Unsafe.ReadUnaligned<ulong>(ref block) ^ 0x0030_0030_0030_0030UL;
                    if (((words | unchecked(words + 0x0006_0006_0006_0006UL)) & 0xfff0_fff0_fff0_fff0UL) != 0)
                        break;
                    group = (uint)(unchecked(words * 0x03e8_0064_000a_0001UL) >> 48);
                }
                magnitude = magnitude * 10000 + group;
                position += 4 * step;
            }
        }
        while (true)
        {
            if (position > limit - step)
                return false;
            position += step;
            unit = LoadPlainNumberCodeUnit(ref source, position, step);
            uint digit = (uint)(unit - '0');
            if (digit > 9)
                break;
            if (position == limit)
            {
                if (typeof(TKey) != typeof(ulong) || position > last - step || magnitude > ulong.MaxValue / 10 ||
                    (magnitude == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10))
                    return false;
                magnitude = magnitude * 10 + digit;
                position += step;
                unit = LoadPlainNumberCodeUnit(ref source, position, step);
                break;
            }
            magnitude = magnitude * 10 + digit;
        }
        if (first == 0 && position != start + step)
            return false;

        ulong maximum = (signed ? (ulong)long.MaxValue : ulong.MaxValue) >> (8 * (8 - Unsafe.SizeOf<TKey>()));
        if (unit != '"' || magnitude > maximum + (negative ? 1UL : 0UL))
            return false;
        StoreIntegerBits(ref key, negative ? unchecked(0UL - magnitude) : magnitude);
        end = position + step;
        return true;
    }

    /// <summary>Reads a literal property name and selects its value on a built-in object profile.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The fresh key on success.</param>
    /// <returns>False to resume ordinary tokenization at the original cursor.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadCompactProperty<TOptions>(out string key) where TOptions : struct, ILuminPackOptions =>
        TryReadSeededProperty<TOptions>(null, out key, requireValueHead: false);

    /// <summary>Checks an entire property name before retaining a key at the same position.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="seed">The prior key, or null for a fresh name.</param>
    /// <param name="key">The validated property name when the value head was selected.</param>
    /// <param name="requireValueHead">Whether a missing value must be diagnosed by the original colon reader.</param>
    /// <returns>Whether the property and value head were consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadSeededProperty<TOptions>(string? seed, out string key, bool requireValueHead = true)
        where TOptions : struct, ILuminPackOptions
    {
        key = null!;
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            (!IsBuiltInStrictJson<TOptions>() && !CanStageCollection<TOptions>(includeTokens: true)) ||
            Depth <= 0 || !IsCurrentContainerObject())
            return false;
        if (default(TOptions).JsonByteCount(1) == sizeof(char))
            return TryReadCompactUtf16Property<TOptions>(seed, out key);

        if (!TryGetAsciiPropertyHead<TOptions>(false, requireValueHead, out var source, out int end))
            return false;
        key = MatchAsciiString(source, seed);
        CompleteValue();
        if (IsBuiltInStrictJson<TOptions>())
            GrammarState = JsonStateValue;
        return SelectPropertyValue<TOptions>(end);
    }

    /// <summary>Checks a literal ASCII name and colon without allocating a string or moving the cursor.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="selected">Whether the first name token has already been selected.</param>
    /// <param name="requireValueHead">Whether the first value code unit must be recognized by the compact reader.</param>
    /// <param name="text">The unquoted ASCII name on success.</param>
    /// <param name="end">The absolute byte offset of the first value code unit on success.</param>
    /// <returns>Whether the complete property head was verified.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsciiPropertyHead<TOptions>(bool selected, bool requireValueHead, out ReadOnlySpan<byte> text, out int end)
        where TOptions : struct, ILuminPackOptions
    {
        text = default;
        end = 0;
        // Follow the key-to-colon transition of yyjson's read_root_minify.
        // A miss must leave the separator for the normal grammar reader.
        int index = Position;
        if ((uint)index >= (uint)Buffer.Length)
            return false;
        if (selected)
        {
            if (CurrentTokenType != JsonTokenType.String || IsBuiltInStrictJson<TOptions>() && GrammarState != JsonStateColon)
                return false;
        }
        else if (IsBuiltInStrictJson<TOptions>() ? GrammarState == JsonStateAfterValue : CurrentTokenType != JsonTokenType.ObjectStart)
        {
            if (Buffer[index++] != ',')
                return false;
        }
        else if (IsBuiltInStrictJson<TOptions>() && GrammarState != JsonStateNameOrEnd)
            return false;
        if (index < Buffer.Length && Buffer[index] <= 0x20)
            index = SkipUtf8Indentation(Buffer, index);
        if (index == Buffer.Length || Buffer[index] != '"')
            return false;

        var source = Buffer.Slice(index + 1);
        int size;
        // The final candidate at index 15 must still have its colon
        // and at least one byte for selecting the next value.
        bool hasBlock = source.Length >= 18;
        if (hasBlock && (size = FirstAsciiStop(ref MemoryMarshal.GetReference(source))) < 16)
        {
            ref byte name = ref MemoryMarshal.GetReference(source);
            if (Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref name, size)) != 0x3a22)
                return false;
        }
        else if ((size = ReadLongAsciiProperty(source, hasBlock ? 16 : 0)) < 0)
            return false;
        end = index + size + 3;
        if (Buffer[end] == ' ')
            end++;
        if ((requireValueHead || !IsBuiltInStrictJson<TOptions>()) && (end >= Buffer.Length || !IsCompactValueHead((char)Buffer[end])))
            return false;
        text = source.Slice(0, size);
        return true;
    }

    /// <summary>Selects a scalar value and exposes the name for an alternate lookup against the original map.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="selected">Whether the first name token has already been selected.</param>
    /// <param name="text">The unquoted ASCII or UTF-16 name in the input buffer.</param>
    /// <returns>Whether the value token is selected, leaving the cursor unchanged on a miss.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadLookupProperty<TOptions>(bool selected, out ReadOnlySpan<byte> text)
        where TOptions : struct, ILuminPackOptions
    {
        text = default;
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            !CanStageCollection<TOptions>(includeTokens: true) || Depth <= 0 || !IsCurrentContainerObject())
            return false;
        int end;
        if (default(TOptions).JsonByteCount(1) == 1)
        {
            if (!TryGetAsciiPropertyHead<TOptions>(selected, true, out text, out end))
                return false;
        }
        else
        {
            if (!TryGetUtf16PropertyHead<TOptions>(out var name, out int relative, out _, selected))
                return false;
            text = MemoryMarshal.AsBytes(name);
            end = Position + relative * sizeof(char);
        }
        CompleteValue();
        return SelectPropertyValue<TOptions>(end);
    }

    /// <summary>Checks an ASCII property name and string value before either string is materialized.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="selected">Whether the first name token has already been selected.</param>
    /// <param name="name">The checked name bytes.</param>
    /// <param name="value">The checked value bytes.</param>
    /// <param name="width">The complete property width in bytes, including any leading separator.</param>
    /// <returns>Whether both strings and the separator were verified without advancing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetAsciiPair<TOptions>(bool selected, out ReadOnlySpan<byte> name, out ReadOnlySpan<byte> value, out int width)
        where TOptions : struct, ILuminPackOptions
    {
        name = value = default;
        width = 0;
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            !CanStageCollection<TOptions>(includeTokens: true) || default(TOptions).JsonByteCount(1) != 1 ||
            Depth <= 0 || !IsCurrentContainerObject() ||
            !TryGetAsciiPropertyHead<TOptions>(selected, true, out name, out int end) || Buffer[end] != '"')
            return false;
        ReadOnlySpan<byte> tail = Buffer.Slice(end + 1);
        int length = FindUtf8StringSpecial(tail, out bool ascii);
        if (length < 0 || tail[length] != '"' || (!ascii && !System.Text.Ascii.IsValid(tail.Slice(0, length))))
            return false;
        value = tail.Slice(0, length);
        width = end + length + 2 - Position;
        return true;
    }

    /// <summary>Reuses a matching ASCII string or widens the verified bytes into a new string.</summary>
    /// <param name="text">The literal ASCII bytes.</param>
    /// <param name="previous">The candidate from a previous entry.</param>
    /// <returns>The complete string for this entry.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string MatchAsciiString(ReadOnlySpan<byte> text, string? previous) =>
        previous is not null && previous.Length == text.Length && System.Text.Ascii.Equals(text, previous.AsSpan())
            ? previous : WidenAscii(ref MemoryMarshal.GetReference(text), text.Length);

    /// <summary>Checks longer property names and names near the end of the input.</summary>
    /// <param name="source">Bytes following the opening quote.</param>
    /// <param name="checkedBytes">The literal ASCII prefix already checked by the caller.</param>
    /// <returns>The name length in bytes, or minus one for a miss.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadLongAsciiProperty(ReadOnlySpan<byte> source, int checkedBytes)
    {
        ReadOnlySpan<byte> tail = source.Slice(checkedBytes);
        int length = FindUtf8StringSpecial(tail, out bool ascii);
        if (length < 0 || length > tail.Length - 3 || tail[length] != '"' || tail[length + 1] != ':' ||
            (!ascii && !System.Text.Ascii.IsValid(tail.Slice(0, length))))
            return -1;
        return checkedBytes + length;
    }

    /// <summary>Checks a complete UTF-16 property head without consuming a partial separator or a name escape.</summary>
    /// <typeparam name="TOptions">The admitted UTF-16 profile.</typeparam>
    /// <param name="seed">A possible exact name match.</param>
    /// <param name="key">The literal name on success.</param>
    /// <returns>Whether the value head has been selected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadCompactUtf16Property<TOptions>(string? seed, out string key) where TOptions : struct, ILuminPackOptions
    {
        key = null!;
        if (!TryGetUtf16PropertyHead<TOptions>(out var text, out int end, out _))
            return false;
        key = seed is not null && text.SequenceEqual(seed.AsSpan()) ? seed : new string(text);
        CompleteValue();
        if (IsBuiltInStrictJson<TOptions>())
            GrammarState = JsonStateValue;
        return SelectPropertyValue<TOptions>(Position + end * sizeof(char));
    }

    /// <summary>Consumes two adjacent literal strings with a single cursor update.</summary>
    /// <typeparam name="TOptions">The admitted JSON profile.</typeparam>
    /// <param name="seed">The possible key at this position.</param>
    /// <param name="key">The decoded key on success.</param>
    /// <param name="value">The prior value to retain on a match and the decoded value on success.</param>
    /// <param name="selected">Whether the reader already selected the opening quote of the first name.</param>
    /// <returns>False without moving the reader when either string needs the regular decoder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadLiteralPropertyPair<TOptions>(string? seed, out string key, ref string value, bool selected = false)
        where TOptions : struct, ILuminPackOptions
    {
        key = null!;
        if (!TryGetUtf16Pair<TOptions>(selected, out var name, out var payload, out int width))
            return false;
        key = seed is not null && name.SequenceEqual(seed.AsSpan()) ? seed : new string(name);
        if (value is null || !payload.SequenceEqual(value.AsSpan()))
            value = new string(payload);
        Advance(width);
        if (IsBuiltInStrictJson<TOptions>())
            GrammarState = JsonStateAfterValue;
        CompleteValue();
        return true;
    }

    /// <summary>Checks two UTF-16 literals without deciding which existing strings to reuse.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="selected">Whether the first name token has already been selected.</param>
    /// <param name="name">The checked name characters.</param>
    /// <param name="payload">The checked value characters.</param>
    /// <param name="width">The complete property width in bytes, including any leading separator.</param>
    /// <returns>Whether both strings and the separator were verified without advancing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetUtf16Pair<TOptions>(bool selected, out ReadOnlySpan<char> name, out ReadOnlySpan<char> payload, out int width)
        where TOptions : struct, ILuminPackOptions
    {
        name = payload = default;
        width = 0;
        if (!CanUseUtf16Runs<TOptions>() || Depth <= 0 || !IsCurrentContainerObject() ||
            !TryGetUtf16PropertyHead<TOptions>(out name, out int end, out int available, selected) || end >= available - 1)
            return false;
        ref char quote = ref Unsafe.Add(ref Unsafe.As<byte, char>(ref Current), end);
        if (quote != '"')
            return false;
        ref char start = ref Unsafe.Add(ref quote, 1);
        int size = LuminPackJsonStringScan.Utf16Stop(ref start, available - end - 1);
        if (size < 0 || Unsafe.Add(ref start, size) != '"')
            return false;

        payload = MemoryMarshal.CreateReadOnlySpan(ref start, size);
        width = (end + size + 2) * sizeof(char);
        return true;
    }

    /// <summary>Checks separators and locates a complete name, colon and value head without advancing.</summary>
    /// <typeparam name="TOptions">The admitted UTF-16 profile.</typeparam>
    /// <param name="text">The bounded literal name.</param>
    /// <param name="end">The offset of the selected value in UTF-16 code units.</param>
    /// <param name="available">The number of complete code units from the current cursor.</param>
    /// <param name="selected">Whether the property name token is already current.</param>
    /// <returns>Whether the property has a verified value head.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetUtf16PropertyHead<TOptions>(out ReadOnlySpan<char> text, out int end, out int available,
        bool selected = false)
        where TOptions : struct, ILuminPackOptions
    {
        text = default;
        end = available = 0;
        bool first = selected || CurrentTokenType == JsonTokenType.ObjectStart;
        if ((selected && CurrentTokenType != JsonTokenType.String) ||
            (IsBuiltInStrictJson<TOptions>() && GrammarState != (selected ? JsonStateColon : first ? JsonStateNameOrEnd : JsonStateAfterValue)))
            return false;

        int prefix = first ? 1 : 2;
        long remaining = Remaining;
        if (remaining < (prefix + 3) * sizeof(char) || remaining > Buffer.Length)
            return false;
        available = (int)(remaining >> 1);
        ref char start = ref Unsafe.As<byte, char>(ref Current);
        if (first ? start != '"' : Unsafe.ReadUnaligned<uint>(ref Current) != 0x0022002Cu)
        {
            if (!first && start != ',')
                return false;
            while (IsJsonWhitespace(Unsafe.Add(ref start, prefix - 1)))
            {
                if (++prefix > available - 3)
                    return false;
            }
            if (Unsafe.Add(ref start, prefix - 1) != '"')
                return false;
        }

        ref char name = ref Unsafe.Add(ref start, prefix);
        int length = LuminPackJsonStringScan.Utf16Stop(ref name, available - prefix);
        // Leave a closing quote, a colon and at least one complete value code unit.
        if ((uint)length > (uint)(available - prefix - 3) ||
            Unsafe.ReadUnaligned<uint>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref name, length))) != 0x003a0022u)
            return false;
        end = prefix + length + 2;
        if (Unsafe.Add(ref start, end) == ' ' && ++end == available)
            return false;
        if (!IsCompactValueHead(Unsafe.Add(ref start, end)))
            return false;

        text = MemoryMarshal.CreateReadOnlySpan(ref name, length);
        return true;
    }

    /// <summary>Leaves missing values and nonstandard token heads to the ordinary dictionary reader.</summary>
    /// <param name="head">The first complete code unit after the property separator.</param>
    /// <returns>Whether the normal selector can begin a JSON value here.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCompactValueHead(char head) =>
        head == '"' || (uint)(head - '0') <= 9u || head is '-' or '{' or '[' or 'n' or 't' or 'f';
}
#endif
