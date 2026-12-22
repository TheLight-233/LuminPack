using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Retains detached red-black nodes only for the cleared owner and its observed version.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly ref struct SortedRefill
    {
        private readonly object? _owner;
        private readonly object? _root;
        private readonly int _version;
        private readonly int _count;

        /// <summary>Records the detached tree and the version after clearing its owner.</summary>
        /// <param name="owner">The verified framework tree.</param>
        /// <param name="root">The detached root.</param>
        /// <param name="version">The empty tree version.</param>
        /// <param name="count">The exact number of nodes.</param>
        internal SortedRefill(object owner, object? root, int version, int count)
        {
            _owner = owner;
            _root = root;
            _version = version;
            _count = count;
        }

        /// <summary>Seeds a staging array from the original in-order nodes before replacement.</summary>
        /// <typeparam name="T">The exact stored element or pair type.</typeparam>
        /// <param name="items">The caller's leased array.</param>
        /// <param name="count">One for the first entry or the full previous count.</param>
        /// <returns>Whether the requested entries were copied.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool TryCopyTo<T>(T[] items, int count)
        {
            if (_root is null || (count != _count && count != 1) || (uint)count > (uint)items.Length || _owner is not SortedSet<T> set ||
                Field<int>(set, SortedSetLayout<T>.Version) != _version || set.Count != 0)
                return false;
            if (count == 1)
            {
                ref readonly var nodes = ref SortedSetLayout<T>.Nodes;
                object node = _root;
                while (Field<object?>(node, nodes.Left) is { } left)
                    node = left;
                items[0] = Field<T>(node, nodes.Key);
                return true;
            }
            int index = 0;
            WalkRedBlack(_root, in SortedSetLayout<T>.Nodes, items.AsSpan(0, count), ref index);
            return index == count;
        }

        /// <summary>Overwrites a detached tree after ordering and identity have both been checked.</summary>
        /// <typeparam name="T">The actual item type of the verified sorted set.</typeparam>
        /// <param name="set">The destination tree.</param>
        /// <param name="items">The complete, strictly ordered replacement items.</param>
        /// <param name="count">The checked number of entries.</param>
        /// <param name="increment">The version change of the corresponding direct construction.</param>
        /// <returns>Whether the old nodes were reused.</returns>
        internal bool TryRestore<T>(object set, T[] items, int count, int increment)
        {
            if (_root is null || !ReferenceEquals(set, _owner) || count != _count)
                return false;
            ref int version = ref Field<int>(set, SortedSetLayout<T>.Version);
            ref object? root = ref Field<object?>(set, SortedSetLayout<T>.Root);
            if (version != _version || root is not null || Field<int>(set, SortedSetLayout<T>.Count) != 0)
                return false;

            int written = ReplaceRedBlackItems<T>(_root, in SortedSetLayout<T>.Nodes, items.AsSpan(0, count), 0);
            if (written != count)
                return false;
            root = _root;
            Field<int>(set, SortedSetLayout<T>.Count) = count;
            version = unchecked(version + increment);
            return true;
        }

        /// <summary>Whether there is a detached tree to consider for this refill.</summary>
        internal bool Present => _root is not null;
    }

    /// <summary>Clears a reused sorted set and retains only a verified same-size tree.</summary>
    /// <typeparam name="T">The sorted set element type.</typeparam>
    /// <param name="set">The original destination.</param>
    /// <param name="count">The declared incoming count.</param>
    /// <returns>The detached storage, or an empty handle when unavailable.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static SortedRefill ClearSortedSet<T>(SortedSet<T> set, int count)
    {
        if (Unsafe.SizeOf<IntPtr>() == 8 && count >= 8 && set.Count == count && CanRebuildSortedSet(set) && CanRetainOrder<T>())
        {
            object? root = Field<object?>(set, SortedSetLayout<T>.Root);
            set.Clear();
            return new SortedRefill(set, root, Field<int>(set, SortedSetLayout<T>.Version), count);
        }
        set.Clear();
        return default;
    }

    /// <summary>Clears a reused sorted dictionary and retains its verified tree of framework pairs.</summary>
    /// <typeparam name="TKey">The ordered key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <param name="dictionary">The original destination.</param>
    /// <param name="count">The declared incoming count.</param>
    /// <returns>The detached storage, or an empty handle when unavailable.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static SortedRefill ClearSortedDictionary<TKey, TValue>(SortedDictionary<TKey, TValue> dictionary, int count) where TKey : notnull
    {
        if (Unsafe.SizeOf<IntPtr>() == 8 && count >= 8 && dictionary.GetType() == typeof(SortedDictionary<TKey, TValue>) &&
            dictionary.Count == count && ReferenceEquals(dictionary.Comparer, Comparer<TKey>.Default) &&
            CanRetainOrder<TKey>() && SortedDictionaryLayout<TKey, TValue>.Available)
        {
            object set = Field<object>(dictionary, SortedDictionaryLayout<TKey, TValue>.Set);
            object? root = Field<object?>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Root);
            dictionary.Clear();
            return new SortedRefill(set, root, Field<int>(set, SortedSetLayout<KeyValuePair<TKey, TValue>>.Version), count);
        }
        dictionary.Clear();
        return default;
    }

    /// <summary>Restricts node reuse to an ordinary culture or callback-free key ordering.</summary>
    /// <typeparam name="T">The compared type.</typeparam>
    /// <returns>Whether comparison can use a built-in order.</returns>
    private static bool CanRetainOrder<T>() =>
        typeof(T) == typeof(string) ? CultureInfo.CurrentCulture.GetType() == typeof(CultureInfo) :
        DefaultOrdering<T>.CallbackFree;

    /// <summary>Replaces only the item slots in left-to-right order, keeping all child links and colors.</summary>
    /// <typeparam name="T">The actual item type of the probed tree.</typeparam>
    /// <param name="node">The detached subtree.</param>
    /// <param name="offsets">The verified node layout.</param>
    /// <param name="source">The validated ascending elements.</param>
    /// <param name="index">The index of the next item.</param>
    /// <returns>The first unread element index.</returns>
    private static int ReplaceRedBlackItems<T>(object? node, in NodeOffsets offsets, ReadOnlySpan<T> source, int index)
    {
        int left = offsets.Left, right = offsets.Right, item = offsets.Key;
        while (node is not null)
        {
            object? child = Field<object?>(node, left);
            if (child is not null)
                index = ReplaceRedBlackItems(child, in offsets, source, index);
            Field<T>(node, item) = source[index++];
            node = Field<object?>(node, right);
        }
        return index;
    }

    /// <summary>Allows enums and non-generic comparable CoreLib values whose comparison cannot invoke user code.</summary>
    /// <typeparam name="T">The closed element type.</typeparam>
    private static class DefaultOrdering<T>
    {
        internal static readonly bool CallbackFree = typeof(T).IsEnum || typeof(T).IsValueType && !typeof(T).IsGenericType &&
            typeof(T).Assembly == typeof(object).Assembly && typeof(IComparable<T>).IsAssignableFrom(typeof(T));
    }
}
