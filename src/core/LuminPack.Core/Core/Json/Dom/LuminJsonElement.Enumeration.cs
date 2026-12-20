using System.Runtime.CompilerServices;
using LuminPack.Code;

namespace LuminPack;

/// <summary>A JSON property with an indexed name and a borrowed value.</summary>
public readonly struct LuminJsonProperty
{
    private readonly LuminJsonElement _name;

    /// <summary>Creates a view of a property name and its adjacent value.</summary>
    /// <param name="document">The document owner.</param>
    /// <param name="index">The name row.</param>
    internal LuminJsonProperty(LuminJsonDocument document, int index)
    {
        _name = new LuminJsonElement(document, index);
    }

    /// <summary>Gets the decoded name.</summary>
    public string Name => NameElement.GetString()!;

    /// <summary>Gets the name as an indexed string token, preserving the original escaping.</summary>
    public LuminJsonElement NameElement => _name;

    /// <summary>Gets the property value.</summary>
    public LuminJsonElement Value => new(_name.Document, _name.Index + 1);

    /// <summary>Compares the name without allocating a string.</summary>
    /// <param name="name">The decoded name.</param>
    /// <returns>Whether the ordinal names match.</returns>
    public bool NameEquals(ReadOnlySpan<char> name) => NameElement.ValueEquals(name);

    /// <summary>Compares the name without allocating a string.</summary>
    /// <param name="utf8Name">The decoded UTF-8 name.</param>
    /// <returns>Whether the ordinal names match.</returns>
    public bool NameEquals(ReadOnlySpan<byte> utf8Name) => NameElement.ValueEquals(utf8Name);
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Enumerates direct items without creating an iterator object.</summary>
    public struct ArrayEnumerator
    {
        private readonly LuminJsonDocument _document;
        private readonly uint _version;
        private readonly int _end;
        private int _nextMixed;
        private int _current;
        private bool _positioned;

        /// <summary>Starts immediately after the container header.</summary>
        /// <param name="document">The document owner.</param>
        /// <param name="index">The container row.</param>
        /// <param name="link">The array header with its width and count.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ArrayEnumerator(LuminJsonDocument document, int index, LuminJsonDocument.Row link)
        {
            _document = document;
            _version = document.Version;
            _nextMixed = index + 1;
            // A complemented end denotes a mixed array whose subtrees must be skipped.
            int end = index + link.Width;
            _end = link.Width == link.UnpackedCount + 1 ? end : ~end;
            _current = index;
            _positioned = false;
        }

        /// <summary>Gets the current item.</summary>
        public readonly LuminJsonElement Current
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                if (!_positioned)
                    LuminPackExceptionHelper.ThrowInvalidOperationException("The enumerator is not positioned on a value.");
                _document.EnsureVersion(_version);
                _ = _document.Rows;
                return new LuminJsonElement(_document, _current);
            }
        }

        /// <summary>Provides the allocation-free foreach pattern.</summary>
        /// <returns>This iterator by value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ArrayEnumerator GetEnumerator() => this;

        /// <summary>Advances to the next direct item.</summary>
        /// <returns>Whether a value is available.</returns>
#if NET8_0_OR_GREATER
        // Mixed and flat arrays exercise opposite branches of the same iterator.
        [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
#else
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public bool MoveNext()
        {
            if (_document is null)
                return false;
            _document.EnsureVersion(_version);
            var rows = _document.Rows;
            int next = _current + 1;
            if (next < _end)
                _current = next;
            else if (_nextMixed < ~_end)
            {
                _current = _nextMixed;
                _nextMixed = LuminJsonDocument.Next(rows, _current);
            }
            else
            {
                _positioned = false;
                return false;
            }
            _positioned = true;
            return true;
        }
    }

    /// <summary>Enumerates direct properties without creating an iterator object.</summary>
    public struct ObjectEnumerator
    {
        private readonly LuminJsonDocument _document;
        private readonly uint _version;
        private readonly int _end;
        private int _next;
        private int _current;

        /// <summary>Starts immediately after the container header.</summary>
        /// <param name="document">The document owner.</param>
        /// <param name="index">The container row.</param>
        /// <param name="end">The exclusive subtree end.</param>
        internal ObjectEnumerator(LuminJsonDocument document, int index, int end)
        {
            _document = document;
            _version = document.Version;
            _end = end;
            _next = index + 1;
            _current = -1;
        }

        /// <summary>Gets the current property.</summary>
        public readonly LuminJsonProperty Current
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                if (_document is null || _current < 0)
                    LuminPackExceptionHelper.ThrowInvalidOperationException("The enumerator is not positioned on a value.");
                _document.EnsureVersion(_version);
                _ = _document.Rows;
                return new LuminJsonProperty(_document, _current);
            }
        }

        /// <summary>Provides the allocation-free foreach pattern.</summary>
        /// <returns>This iterator by value.</returns>
        public readonly ObjectEnumerator GetEnumerator() => this;

        /// <summary>Advances to the next direct property.</summary>
        /// <returns>Whether a value is available.</returns>
        public bool MoveNext()
        {
            if (_document is null)
                return false;
            _document.EnsureVersion(_version);
            var rows = _document.Rows;
            if (_next >= _end)
            {
                _current = -1;
                return false;
            }
            _current = _next;
            _next = LuminJsonDocument.Next(rows, _current + 1);
            return true;
        }
    }
}
