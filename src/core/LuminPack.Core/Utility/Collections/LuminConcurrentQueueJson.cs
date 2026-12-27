#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Captures a queue once at the point where the JSON writer would obtain its enumerator.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="queue">The non-null source queue.</param>
    /// <returns>The preserved traversal or the ordinary queue enumerator.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static JsonQueueTraversal<T> EnumerateJsonConcurrentQueue<T>(ConcurrentQueue<T> queue) =>
        new(queue, null);

    /// <summary>Captures a queue-backed collection or obtains the collection's own enumerator.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="collection">The non-null source collection.</param>
    /// <returns>The preserved traversal or the ordinary collection enumerator.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static JsonQueueTraversal<T> EnumerateJsonBlockingCollection<T>(BlockingCollection<T> collection) =>
        new(BlockingQueue<T>.Get(collection), collection);

    /// <summary>Traverses a single observation while the generated formatter retains ownership of each element.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct JsonQueueTraversal<T> : IDisposable
    {
        private ConcurrentQueueSegments<T>.Observation.Cursor _cursor;
        private readonly IEnumerator<T>? _fallback;
        private T _current;

        /// <summary>Gets the value acquired before any separator or element callbacks.</summary>
        public readonly T Current => _current;

        /// <summary>Preserves the original public enumeration contract for derived or unsupported collections.</summary>
        /// <param name="queue">The queue or the optional producer of a blocking collection.</param>
        /// <param name="collection">The original blocking collection, when present.</param>
        internal JsonQueueTraversal(ConcurrentQueue<T>? queue, BlockingCollection<T>? collection)
        {
            _current = default!;
            if (queue is not null && queue.GetType() == typeof(ConcurrentQueue<T>) &&
                Unsafe.SizeOf<T>() <= 32 && ConcurrentQueueSegments<T>.Observation.Available)
                _cursor = new(queue);
            else
                _fallback = collection is null ? queue!.GetEnumerator() : ((IEnumerable<T>)collection).GetEnumerator();
        }

        /// <summary>Returns the observation without acquiring the live queue again.</summary>
        /// <returns>The captured traversal.</returns>
        public readonly JsonQueueTraversal<T> GetEnumerator() => this;

        /// <summary>Acquires the next published element in enumeration order.</summary>
        /// <returns>Whether the captured queue has another item.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_fallback is null)
                return _cursor.MoveNext(out _current);
            if (!_fallback.MoveNext())
                return false;
            _current = _fallback.Current;
            return true;
        }

        /// <summary>Releases the original public enumerator on normal and exceptional exits.</summary>
        public readonly void Dispose() => _fallback?.Dispose();
    }

    /// <summary>Writes integer elements from a blocking collection's verified queue after the public count check.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The stored integer type.</typeparam>
    /// <param name="writer">The writer after the array start.</param>
    /// <param name="collection">The non-null input.</param>
    /// <returns>False before capturing or writing if ordinary element formatting is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteIntegerBlockingCollectionJson<TOptions, T>(ref LuminPackJsonWriter writer, BlockingCollection<T> collection)
        where TOptions : struct, ILuminPackOptions where T : unmanaged =>
        writer.Owner is not null && (LuminPackJsonWriter.HasConstantGeneratedPropertyEncoding<TOptions>() ||
            LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) &&
        TryWriteIntegerConcurrentQueueJson<TOptions, T>(ref writer, BlockingQueue<T>.Get(collection));

    /// <summary>Writes an observed queue through the generated integer loop's separator and number primitive.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The stored integer type.</typeparam>
    /// <param name="writer">The writer after the array start.</param>
    /// <param name="queue">The source queue, if available.</param>
    /// <returns>False before capturing or writing if the public enumerator is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteIntegerConcurrentQueueJson<TOptions, T>(ref LuminPackJsonWriter writer, ConcurrentQueue<T>? queue)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        if ((typeof(T) != typeof(int) && typeof(T) != typeof(long)) || queue is null ||
            queue.GetType() != typeof(ConcurrentQueue<T>) || !ConcurrentQueueSegments<T>.Observation.Available)
            return false;
        ConcurrentQueueSegments<T>.Observation.WriteJsonIntegers<TOptions>(ref writer, queue);
        return true;
    }

    private static partial class ConcurrentQueueSegments<T>
    {
        internal static partial class Observation
        {
            /// <summary>Retains the preserved segment chain and the remaining range of the current ring.</summary>
            internal struct Cursor
            {
                private object _segment;
                private readonly object _tail;
                private readonly int _end;
                private Array _slots;
                private int _position;
                private int _remaining;

                /// <summary>Captures the same segments and positions as a framework queue enumerator.</summary>
                /// <param name="queue">An exact queue on a verified layout.</param>
                internal Cursor(ConcurrentQueue<T> queue)
                {
                    Capture(queue, out _segment, out _position, out _tail, out _end);
                    _slots = LuminFieldLayout.Field<Array>(_segment, Slots);
                    _remaining = CheckedLength(_segment, _position, _tail, _end, _slots.Length);
                }

                /// <summary>Checks the remaining range before acquiring the current slot.</summary>
                /// <param name="item">The value published at the observed position.</param>
                /// <returns>Whether an item was acquired.</returns>
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                internal bool MoveNext(out T item)
                {
                    if (_remaining == 0 && !NextRing())
                    {
                        item = default!;
                        return false;
                    }
                    int position = _position;
                    int mask = _slots.Length - 1;
                    item = Read(ref Slot(_slots, position & mask), position, mask);
                    _position = unchecked(position + 1);
                    _remaining--;
                    return true;
                }

                /// <summary>Skips empty rings without following links beyond the captured tail.</summary>
                /// <returns>Whether a nonempty preserved ring remains.</returns>
                [MethodImpl(MethodImplOptions.NoInlining)]
                private bool NextRing()
                {
                    while (_segment != _tail)
                    {
                        _segment = Volatile.Read(ref LuminFieldLayout.Field<object>(_segment, Next));
                        _position = 0;
                        _slots = LuminFieldLayout.Field<Array>(_segment, Slots);
                        _remaining = CheckedLength(_segment, 0, _tail, _end, _slots.Length);
                        if (_remaining != 0)
                            return true;
                    }
                    return false;
                }
            }

            /// <summary>Keeps the current ring and its validated length in locals across integer formatting.</summary>
            /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
            /// <param name="writer">The writer after the array start.</param>
            /// <param name="queue">An exact integer queue on a verified layout.</param>
            internal static void WriteJsonIntegers<TOptions>(ref LuminPackJsonWriter writer, ConcurrentQueue<T> queue)
                where TOptions : struct, ILuminPackOptions
            {
                Capture(queue, out object segment, out int start, out object tail, out int end);
                bool separate = false;
                while (true)
                {
                    var slots = LuminFieldLayout.Field<Array>(segment, Slots);
                    int length = CheckedLength(segment, start, tail, end, slots.Length);
                    int mask = slots.Length - 1;
                    for (int index = 0; index < length; index++)
                    {
                        int position = unchecked(start + index);
                        T item = Read(ref Slot(slots, position & mask), position, mask);
                        if (typeof(T) == typeof(int))
                            writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, int>(ref item), separate);
                        else
                            writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, long>(ref item), separate);
                        separate = true;
                    }
                    if (segment == tail)
                        return;
                    segment = Volatile.Read(ref LuminFieldLayout.Field<object>(segment, Next));
                    start = 0;
                }
            }
        }
    }
}
#endif
