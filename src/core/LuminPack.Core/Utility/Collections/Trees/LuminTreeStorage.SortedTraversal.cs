#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    // A red-black tree with n nodes has height at most 2 * log2(n + 1).
    // Store only ancestors with a left subtree still being visited, never the current node.
    private const int TraversalCountLimit = 4096;
    private const int TraversalDepthLimit = 24;

    /// <summary>Holds the bounded path of managed node references in the caller's traversal.</summary>
    [InlineArray(TraversalDepthLimit)]
    private struct SortedPath
    {
        private object? _first;
    }

    /// <summary>Starts an in-order traversal of an exact, layout-verified sorted set.</summary>
    /// <typeparam name="T">The stored item type.</typeparam>
    /// <param name="set">The source at the original enumeration point.</param>
    /// <param name="traversal">The local traversal, or a default value on failure.</param>
    /// <returns>Whether the generated writer can use the bounded traversal.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetSortedTraversal<T>(SortedSet<T> set, out SortedTraversal<T> traversal)
    {
        if (set?.GetType() == typeof(SortedSet<T>) && (uint)set.Count <= TraversalCountLimit && SortedSetLayout<T>.Available)
        {
            traversal = new SortedTraversal<T>(set);
            return true;
        }
        traversal = default;
        return false;
    }

    /// <summary>Starts an in-order traversal of an exact dictionary's verified backing tree.</summary>
    /// <typeparam name="TKey">The dictionary key type.</typeparam>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <param name="dictionary">The source at the original enumeration point.</param>
    /// <param name="traversal">The local traversal of complete pairs, or a default value on failure.</param>
    /// <returns>Whether the generated writer can use the bounded traversal.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetSortedTraversal<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary,
        out SortedTraversal<KeyValuePair<TKey, TValue>> traversal) where TKey : notnull
    {
        if (dictionary?.GetType() == typeof(SortedDictionary<TKey, TValue>) && (uint)dictionary.Count <= TraversalCountLimit &&
            SortedDictionaryLayout<TKey, TValue>.Available)
        {
            traversal = new SortedTraversal<KeyValuePair<TKey, TValue>>(
                Field<SortedSet<KeyValuePair<TKey, TValue>>>(dictionary, SortedDictionaryLayout<TKey, TValue>.Set));
            return true;
        }
        traversal = default;
        return false;
    }

    /// <summary>Captures one item per step and checks the original tree version even after the last callback.</summary>
    /// <typeparam name="T">The original set item or complete dictionary pair.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ref struct SortedTraversal<T>
    {
        private readonly SortedSet<T>? _tree;
        private readonly int _versionOffset;
        private readonly int _version;
        private readonly int _left;
        private readonly int _right;
        private readonly int _item;
        private object? _next;
        private int _remaining;
        private int _depth;
        private SortedPath _path;

        /// <summary>Captures the validated layout, initial version and first pending subtree.</summary>
        /// <param name="tree">The verified sorted set or dictionary backing set.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal SortedTraversal(SortedSet<T> tree)
        {
            _tree = tree;
            _versionOffset = SortedSetLayout<T>.Version;
            _version = Field<int>(tree, _versionOffset);
            _next = Field<object?>(tree, SortedSetLayout<T>.Root);
            _left = SortedSetLayout<T>.Nodes.Left;
            _right = SortedSetLayout<T>.Nodes.Right;
            _item = SortedSetLayout<T>.Nodes.Key;
            _remaining = Field<int>(tree, SortedSetLayout<T>.Count);
        }

        /// <summary>Checks the version before resuming and captures the next item before returning to user code.</summary>
        /// <param name="item">The next item in comparer order, or the default value at the end.</param>
        /// <returns>Whether an item is available to the original generated formatter.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryTake(out T item)
        {
            if (_tree is null)
            {
                item = default!;
                return false;
            }
            if (Field<int>(_tree, _versionOffset) != _version)
                LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();

            int depth = _depth;
            object? node = _next;
            if (node is null)
            {
                if (depth == 0)
                {
                    if (_remaining != 0)
                        LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
                    item = default!;
                    return false;
                }
                node = _path[--depth]!;
            }
            else
            {
                while (Field<object?>(node, _left) is { } child)
                {
                    if ((uint)depth >= TraversalDepthLimit)
                        LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
                    _path[depth++] = node;
                    node = child;
                }
            }

            if (_remaining-- <= 0)
                LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
            _depth = depth;
            _next = Field<object?>(node, _right);
            item = Field<T>(node, _item);
            return true;
        }
    }
}
#endif
