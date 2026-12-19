using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;

namespace LuminPack;

/// <summary>Splits a plain JSON Pointer into decoded reference tokens without allocating on ordinary paths.</summary>
internal ref struct LuminJsonPointer
{
    private ReadOnlySpan<char> _remaining;
    private Span<char> _scratch;
    private char[]? _rental;

    /// <summary>Starts a pointer walk with bounded caller-owned decoding space.</summary>
    /// <param name="path">An empty pointer or slash-prefixed tokens.</param>
    /// <param name="scratch">Scratch for escaped tokens.</param>
    internal LuminJsonPointer(ReadOnlySpan<char> path, Span<char> scratch)
    {
        _remaining = path;
        _scratch = scratch;
        _rental = null;
    }

    internal readonly bool End => _remaining.IsEmpty;

    /// <summary>Reads one reference token and decodes ~0 and ~1 exactly once.</summary>
    /// <param name="token">The decoded characters, valid until the next read.</param>
    /// <returns>Whether the pointer syntax was valid.</returns>
    internal bool Read(out ReadOnlySpan<char> token)
    {
        token = default;
        if (End || MemoryMarshal.GetReference(_remaining) != '/')
            return false;
        var tail = _remaining.Slice(1);
        int separator = tail.IndexOf('/');
        token = separator < 0 ? tail : tail.Slice(0, separator);
        _remaining = separator < 0 ? default : tail.Slice(separator);
        int escape = token.IndexOf('~');
        if (escape < 0)
            return true;
        if (token.Length > _scratch.Length)
        {
            Dispose();
            _rental = ArrayPool<char>.Shared.Rent(token.Length);
            _scratch = _rental;
        }
        token.Slice(0, escape).CopyTo(_scratch);
        ref char input = ref MemoryMarshal.GetReference(token);
        ref char output = ref MemoryMarshal.GetReference(_scratch);
        int written = escape;
        for (int i = escape; i < token.Length; i++)
        {
            char c = Unsafe.Add(ref input, i);
            if (c == '~')
            {
                if (++i == token.Length)
                    return false;
                char code = Unsafe.Add(ref input, i);
                if (code is not ('0' or '1'))
                    return false;
                c = code == '0' ? '~' : '/';
            }
            Unsafe.Add(ref output, written++) = c;
        }
        token = _scratch.Slice(0, written);
        return true;
    }

    /// <summary>Recognizes a canonical array subscript with a checked decimal accumulator.</summary>
    /// <param name="token">The decoded token.</param>
    /// <param name="length">The immediate item count.</param>
    /// <param name="index">The resulting subscript.</param>
    /// <returns>Whether the index is canonical and in range.</returns>
    internal static bool TryIndex(ReadOnlySpan<char> token, int length, out int index)
    {
        index = 0;
        if (token.IsEmpty || (token.Length > 1 && MemoryMarshal.GetReference(token) == '0'))
            return false;
        foreach (char c in token)
        {
            uint digit = (uint)(c - '0');
            if (digit > 9 || index > (int.MaxValue - digit) / 10)
                return false;
            index = index * 10 + (int)digit;
        }
        return index < length;
    }

    /// <summary>Releases scratch for unusually long escaped tokens.</summary>
    public void Dispose()
    {
        if (_rental is not null)
        {
            ArrayPool<char>.Shared.Return(_rental, true);
            _rental = null;
            _scratch = default;
        }
    }
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Follows a JSON Pointer such as <c>/items/0/name</c>. An empty pointer selects this value.</summary>
    /// <param name="pointer">A plain pointer, without a URI fragment prefix.</param>
    /// <returns>The selected element.</returns>
    public LuminJsonElement GetPointer(ReadOnlySpan<char> pointer) => TryGetPointer(pointer, out var value)
        ? value : LuminPackExceptionHelper.ThrowKeyNotFoundException<LuminJsonElement>("Unresolved JSON Pointer.");

    /// <summary>Traverses object properties and canonical array indices in a JSON Pointer.</summary>
    /// <param name="pointer">A plain JSON Pointer.</param>
    /// <param name="value">The selected element, or an undefined element.</param>
    /// <returns>Whether the syntax and every reference token resolved.</returns>
    public bool TryGetPointer(ReadOnlySpan<char> pointer, out LuminJsonElement value)
    {
        value = default;
        var current = this;
        _ = Document.Rows;
        var path = new LuminJsonPointer(pointer, stackalloc char[128]);
        try
        {
            while (!path.End)
            {
                if (!path.Read(out var token))
                    return false;
                if (current.ValueKind == LuminJsonValueKind.Object)
                {
                    if (!current.TryGetProperty(token, out var child))
                        return false;
                    current = child;
                }
                else if (current.ValueKind == LuminJsonValueKind.Array &&
                    LuminJsonPointer.TryIndex(token, current.GetArrayLength(), out int index))
                    current = current.Document.ArrayItem(current.Index, index);
                else
                    return false;
            }
            value = current;
            return true;
        }
        finally
        {
            path.Dispose();
        }
    }
}

public abstract partial class LuminJsonNode
{
    /// <summary>Gets the live node selected by a plain JSON Pointer.</summary>
    /// <param name="pointer">An empty pointer or slash-prefixed tokens.</param>
    /// <returns>The selected node.</returns>
    public LuminJsonNode GetPointer(ReadOnlySpan<char> pointer) => TryGetPointer(pointer, out var value)
        ? value : LuminPackExceptionHelper.ThrowKeyNotFoundException<LuminJsonNode>("Unresolved JSON Pointer.");

    /// <summary>Tries to locate a live node by JSON Pointer.</summary>
    /// <param name="pointer">An empty pointer or slash-prefixed tokens.</param>
    /// <param name="value">The selected node or null for an unresolved pointer.</param>
    /// <returns>Whether the complete path resolved.</returns>
    public bool TryGetPointer(ReadOnlySpan<char> pointer, [NotNullWhen(true)] out LuminJsonNode? value)
    {
        value = null;
        var path = new LuminJsonPointer(pointer, stackalloc char[128]);
        var current = this;
        try
        {
            while (!path.End)
            {
                if (!path.Read(out var token))
                    return false;
                if (current is LuminJsonObject obj)
                {
                    int position = obj.FindName(token);
                    if (position < 0)
                        return false;
                    current = obj.Child(position);
                }
                else if (current is LuminJsonArray array && LuminJsonPointer.TryIndex(token, array.Count, out int index))
                    current = array.Get(index);
                else
                    return false;
            }
            value = current;
            return true;
        }
        finally
        {
            path.Dispose();
        }
    }
}
