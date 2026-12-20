using System.Runtime.CompilerServices;
using LuminPack.Code;
using Row = LuminPack.LuminJsonDocument.Row;

namespace LuminPack;

public readonly partial struct LuminJsonElement
{
    /// <summary>Visits a flat array of signed 32-bit integers in source order.</summary>
    /// <returns>An allocation-free iterator with the same conversion rules as GetInt32.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NumberEnumerator<int> EnumerateInt32Array() => new(Document, Index);

    /// <summary>Visits a flat array of numbers in source order.</summary>
    /// <returns>An allocation-free iterator with the same conversion rules as GetDouble.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NumberEnumerator<double> EnumerateDoubleArray() => new(Document, Index);

    /// <summary>Reads numeric payloads directly from contiguous array slots.</summary>
    /// <typeparam name="T">A supported result type chosen by the corresponding array method.</typeparam>
    public struct NumberEnumerator<T> where T : unmanaged
    {
        private readonly LuminJsonDocument _document;
        private readonly uint _version;
        private readonly int _end;
        private int _index;
        private T _current;
        private bool _positioned;

        /// <summary>Checks that all values occupy one slot.</summary>
        /// <param name="document">The live owner.</param>
        /// <param name="index">The array header.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal NumberEnumerator(LuminJsonDocument document, int index)
        {
            Row row = document.ContainerAtValidated(index, LuminJsonValueKind.Array);
            if (row.Width != row.UnpackedCount + 1)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Expected an array of JSON numbers.");
            _document = document;
            _version = document.Version;
            _end = index + row.Width;
            _index = index;
            _current = default;
            _positioned = false;
        }

        /// <summary>Provides the allocation-free foreach pattern.</summary>
        /// <returns>This iterator by value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly NumberEnumerator<T> GetEnumerator() => this;

        /// <summary>Advances to the next numeric slot.</summary>
        /// <returns>Whether a value is available.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_document is null)
                return false;
            _document.EnsureVersion(_version);
            _ = _document.Rows;
            int next = _index + 1;
            _positioned = false;
            if (next < _end)
            {
                ref readonly Row row = ref _document.RowAtValidated(next);
                if (typeof(T) == typeof(int))
                {
                    int value = AsInt32(in row);
                    _current = Unsafe.As<int, T>(ref value);
                }
                else if (typeof(T) == typeof(double))
                {
                    double value = AsDouble(in row);
                    _current = Unsafe.As<double, T>(ref value);
                }
                else
                    LuminPackExceptionHelper.ThrowInvalidOperationException("Unsupported numeric result type.");
                _index = next;
                _positioned = true;
                return true;
            }
            return false;
        }

        /// <summary>Gets the current numeric value.</summary>
        public readonly T Current
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                if (!_positioned)
                    LuminPackExceptionHelper.ThrowInvalidOperationException("The enumerator is not positioned on a value.");
                _document.EnsureVersion(_version);
                _ = _document.Rows;
                return _current;
            }
        }
    }
}
