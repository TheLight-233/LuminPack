#if NET8_0_OR_GREATER
using System.Buffers;
#endif
using System.Globalization;
using System.Runtime.CompilerServices;

namespace LuminPack.Code;

/// <summary>Removes the established assembly qualifier pattern without materializing replacement strings.</summary>
internal static class LuminPackTypeNameText
{
#if NET8_0_OR_GREATER
    private static readonly SearchValues<char> TokenDigits = SearchValues.Create("0123456789abcdef");
#endif
#if NET8_0_OR_GREATER
    [ThreadStatic]
    private static (string Source, int Length) _previousSuffix;
#endif

    /// <summary>Locates the first qualifier, reusing an exact bounded string with a terminal suffix.</summary>
    /// <param name="name">The immutable assembly-qualified name.</param>
    /// <param name="start">The beginning of the matched qualifier.</param>
    /// <param name="end">The end of the matched qualifier.</param>
    /// <returns>Whether the ordinary compacting grammar found a qualifier.</returns>
    internal static bool LocateQualifier(string name, out int start, out int end)
    {
#if NET8_0_OR_GREATER
        if (name is not null && ReferenceEquals(name, _previousSuffix.Source))
        {
            start = _previousSuffix.Length;
            end = name.Length;
            return true;
        }
        if (!FindRemoval(name.AsSpan(), out start, out end))
            return false;
        if (name is { Length: <= 512 } && end == name.Length)
            _previousSuffix = (name, start);
        return true;
#else
        return FindRemoval(name.AsSpan(), out start, out end);
#endif
    }

    /// <summary>Copies the unchanged name fragments around every complete qualifier match.</summary>
    /// <param name="source">The complete assembly-qualified name.</param>
    /// <param name="destination">Scratch with at least the source character count.</param>
    /// <param name="start">The first removal start already located by the caller.</param>
    /// <param name="end">The first removal end already located by the caller.</param>
    /// <returns>The compacted character count.</returns>
    internal static int Compact(ReadOnlySpan<char> source, Span<char> destination, int start, int end)
    {
        int written = 0;
        do
        {
            source.Slice(0, start).CopyTo(destination.Slice(written));
            written += start;
            source = source.Slice(end);
        } while (FindRemoval(source, out start, out end));
        source.CopyTo(destination.Slice(written));
        return written + source.Length;
    }

    /// <summary>Finds the next leftmost complete match of the original qualifier pattern.</summary>
    /// <param name="source">The remaining name.</param>
    /// <param name="start">Receives the first removed character.</param>
    /// <param name="end">Receives the first retained character after the match.</param>
    /// <returns>Whether a complete qualifier can be removed.</returns>
    internal static bool FindRemoval(ReadOnlySpan<char> source, out int start, out int end)
    {
        int offset = 0;
        while (offset < source.Length)
        {
            int match = source.Slice(offset).IndexOf(", Version=".AsSpan());
            if (match < 0)
                break;
            start = offset + match;
            int version = start + 10;
            if (TryVersion(source, version, out end))
                return true;
            offset = start + 1;
        }
        start = end = 0;
        return false;
    }

    /// <summary>Recognizes four nonempty Unicode digit runs separated by the original non-newline wildcards.</summary>
    /// <param name="source">The name containing the candidate.</param>
    /// <param name="offset">The first version character.</param>
    /// <param name="end">Receives the complete qualifier end.</param>
    /// <returns>Whether the version and following qualifier fields match.</returns>
    private static bool TryVersion(ReadOnlySpan<char> source, int offset, out int end)
    {
        end = 0;
        if (offset >= source.Length || !char.IsDigit(source[offset]))
            return false;
        // Even bits retain digit runs; odd bits require a digit after a wildcard.
        // Parallel states preserve greedy-regex acceptance when the wildcard is itself a digit.
        int states = 1;
        for (int index = offset + 1; index < source.Length; index++)
        {
            char value = source[index];
            if (char.IsDigit(value))
                // A digit can extend any digit run or advance any nonfinal state.
                states = (states & 0b1010101) | ((states & 0b0111111) << 1);
            else
            {
                if (value == ',' && (states & 64) != 0 && TrySuffix(source, index, out end))
                    return true;
                states = (states & 0b0010101) << 1;
                if (states == 0 || value == '\n')
                    return false;
            }
        }
        return false;
    }

    /// <summary>Matches the culture word run and the original null or lowercase hexadecimal token alternatives.</summary>
    /// <param name="source">The name containing the candidate.</param>
    /// <param name="offset">The first comma after a complete version.</param>
    /// <param name="end">Receives the complete qualifier end.</param>
    /// <returns>Whether both remaining fields match.</returns>
    private static bool TrySuffix(ReadOnlySpan<char> source, int offset, out int end)
    {
        end = 0;
        if (!source.Slice(offset).StartsWith(", Culture=".AsSpan()))
            return false;
        int first = offset += 10;
        while (offset < source.Length && IsCultureCharacter(source[offset]))
            offset++;
        if (first == offset || !source.Slice(offset).StartsWith(", PublicKeyToken=".AsSpan()))
            return false;
        offset += 17;
        var token = source.Slice(offset);
        if (token.StartsWith("null".AsSpan()))
        {
            end = offset + 4;
            return true; }
        if (token.Length < 16)
            return false;
#if NET8_0_OR_GREATER
        if (token.Slice(0, 16).ContainsAnyExcept(TokenDigits))
            return false;
#else
        for (int i = 0; i < 16; i++)
            if ((uint)(token[i] - '0') > 9 && (uint)(token[i] - 'a') > 5)
                return false;
#endif
        end = offset + 16;
        return true;
    }

    /// <summary>Recognizes the original Unicode word-character categories plus a literal hyphen.</summary>
    /// <param name="value">The UTF-16 code unit.</param>
    /// <returns>Whether the character belongs to the culture run.</returns>
    private static bool IsCultureCharacter(char value)
    {
        if (value <= 127)
            return (uint)(value - '0') <= 9 || ((uint)value | 32) - 'a' <= 25 || value is '_' or '-';
        var category = char.GetUnicodeCategory(value);
        return category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
            UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or
            UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;
    }
}

#if NET8_0_OR_GREATER
/// <summary>Retains a bounded set of canonical non-generic core library names per thread.</summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class LuminPackCoreTypeName
{
    [ThreadStatic]
    private static (string Name, Type Value) _last;
    [ThreadStatic]
    private static (string Name, Type Value)[]? _recent;
    [ThreadStatic]
    private static int _next;

    /// <summary>Offers the last name for comparison by a checked string reader.</summary>
    /// <returns>The previous canonical name, if any.</returns>
    public static string? Seed() => _last.Name;

    /// <summary>Gets a matching core library type outside contextual reflection.</summary>
    /// <param name="name">A name decoded by the ordinary string reader.</param>
    /// <returns>The previously resolved type for an exact name match, or null to use ordinary resolution.</returns>
    public static Type? Match(string name)
    {
        if (System.Runtime.Loader.AssemblyLoadContext.CurrentContextualReflectionContext is not null)
            return null;
        if (ReferenceEquals(name, _last.Name))
            return _last.Value;
        return Lookup(name);
    }

    /// <summary>Searches the small rotation of previously resolved framework names.</summary>
    /// <param name="name">The complete input name.</param>
    /// <returns>The matching type or null.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type? Lookup(string name)
    {
        if (_recent is not { } entries)
            return null;
        foreach (var pair in entries)
        {
            if (pair.Name is null)
                break;
            if (pair.Name == name)
            {
                _last = pair;
                return pair.Value;
            }
        }
        return null;
    }

    /// <summary>Checks the runtime type and its exact shortened name before remembering a resolution.</summary>
    /// <param name="name">The input supplied to the original calling assembly's name resolution.</param>
    /// <param name="value">The resolved runtime type.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Remember(string name, Type value)
    {
        if (name.Length > 256 || value.GetType() != typeof(object).GetType() || value.IsGenericType || value.HasElementType ||
            value.IsGenericParameter || value.IsFunctionPointer || value.IsCollectible || value.Assembly != typeof(object).Assembly ||
            System.Runtime.Loader.AssemblyLoadContext.CurrentContextualReflectionContext is not null)
            return;
        string? qualified = value.AssemblyQualifiedName;
        if (qualified != null && LuminPackTypeNameText.FindRemoval(qualified.AsSpan(), out int prefix, out int end) &&
            end == qualified.Length && name.AsSpan().SequenceEqual(qualified.AsSpan(0, prefix)))
        {
            var entries = _recent ??= new (string, Type)[16];
            _last = entries[_next] = (name, value);
            _next = (_next + 1) & (entries.Length - 1);
        }
    }
}
#endif
