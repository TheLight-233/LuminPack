#if NET10_0_OR_GREATER
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Builds a balanced immutable list from a decoded array prefix.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The temporary element storage, never retained by the list.</param>
    /// <param name="count">The number of initialized items in the prefix.</param>
    /// <returns>The complete immutable list in input order.</returns>
    public static ImmutableList<T> CreateImmutableList<T>(T[] items, int count)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        return CreateImmutableList(new ReadOnlySpan<T>(items, 0, count));
    }

    /// <summary>Builds a balanced immutable list from a complete, validated native window.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The source values, never retained by the list.</param>
    /// <returns>The immutable list in input order.</returns>
    public static ImmutableList<T> CreateImmutableList<T>(ReadOnlySpan<T> items)
    {
        if (!items.IsEmpty && ListConstruction<T>.Available)
            return ListConstruction<T>.Build(items);
        return ImmutableList.Create(items);
    }

    /// <summary>Binds the framework list and frozen node constructors for a verified layout.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    private static class ListConstruction<T>
    {
        private const string Node = "System.Collections.Immutable.ImmutableList`1+Node[[!0]], System.Collections.Immutable";
        private static readonly object? Empty = ImmutableListLayout<T>.Available
            ? Field<object>(ImmutableList<T>.Empty, ImmutableListLayout<T>.Root) : null;
        internal static readonly bool Available = Empty is not null && RuntimeFeature.IsDynamicCodeCompiled &&
            Environment.Version is { Major: 10 or 11, Minor: 0 } && Check(Probe);

        /// <summary>Creates one frozen node with the framework's own height and subtree count.</summary>
        /// <param name="item">The node's item.</param>
        /// <param name="left">The preceding items.</param>
        /// <param name="right">The following items.</param>
        /// <param name="frozen">Whether a builder must copy this node before a mutation.</param>
        /// <returns>The root of the combined subtree.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        [return: UnsafeAccessorType(Node)]
        private static extern object New(T item, [UnsafeAccessorType(Node)] object left, [UnsafeAccessorType(Node)] object right, bool frozen);

        /// <summary>Wraps the completed immutable list root.</summary>
        /// <param name="root">The completed subtree.</param>
        /// <returns>The list.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        internal static extern ImmutableList<T> Wrap([UnsafeAccessorType(Node)] object root);

        /// <summary>Links the complete nonempty prefix without recursively visiting singleton subtrees.</summary>
        /// <param name="items">The staged items.</param>
        /// <returns>The immutable list.</returns>
        internal static ImmutableList<T> Build(ReadOnlySpan<T> items) =>
            Wrap(CompactTree<T, ListShape>.Available
                ? CompactTree<T, ListShape>.Link(items, 0, items.Length, Empty!)
                : items.Length == 1
                    ? New(items[0], Empty!, Empty!, true)
                    : Link(items, 0, items.Length, Empty!));

        /// <summary>Builds a subtree using the framework's median, with the extra item on the left.</summary>
        /// <param name="items">The staged prefix.</param>
        /// <param name="start">The first item in the subtree.</param>
        /// <param name="count">The number of items, at least two.</param>
        /// <param name="empty">The verified empty node.</param>
        /// <returns>The subtree root.</returns>
        private static object Link(ReadOnlySpan<T> items, int start, int count, object empty)
        {
            // Complete both leaves in the current frame for a full three-node subtree.
            if (count == 3)
                return New(items[start + 1],
                    New(items[start], empty, empty, true),
                    New(items[start + 2], empty, empty, true), true);
            int left = count >> 1;
            int middle = start + left;
            int right = count - left - 1;
            object before = left == 1 ? New(items[start], empty, empty, true) : Link(items, start, left, empty);
            object after = right == 0 ? empty : right == 1 ? New(items[middle + 1], empty, empty, true) : Link(items, middle + 1, right, empty);
            return New(items[middle], before, after, true);
        }

        /// <summary>Checks even and odd branches, item addresses and persistence after builder mutations.</summary>
        /// <returns>Whether the exact runtime layout and constructor bindings passed.</returns>
        private static bool Probe()
        {
            var list = Build(new T[10]);
            if (list.Count != 10)
                return false;
            var offsets = ImmutableListLayout<T>.Nodes;
            object root = Field<object>(list, ImmutableListLayout<T>.Root);
            if (!ProbeAvlHeight(root, in offsets) || !Unsafe.AreSame(ref Field<T>(root, offsets.Key), ref Unsafe.AsRef(in list.ItemRef(5))))
                return false;
            var builder = list.ToBuilder();
            builder.RemoveAt(3);
            builder.Add(default!);
            var changed = builder.ToImmutable();
            return changed.Count == 10 && list.Count == 10 && !ReferenceEquals(list, changed) &&
                ReferenceEquals(root, Field<object>(list, ImmutableListLayout<T>.Root)) &&
                Unsafe.AreSame(ref Field<T>(root, offsets.Key), ref Unsafe.AsRef(in list.ItemRef(5)));
        }
    }
}
#endif
