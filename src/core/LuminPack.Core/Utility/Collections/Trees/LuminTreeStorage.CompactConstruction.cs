#if NET10_0_OR_GREATER
using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using static LuminPack.Code.LuminFieldLayout;

namespace LuminPack.Utility;

public static partial class LuminTreeStorage
{
    /// <summary>Uses the list allocator and upper median.</summary>
    private readonly struct ListShape { }

    /// <summary>Uses the ordered set allocator and lower median.</summary>
    private readonly struct SetShape { }

    /// <summary>Links compact frozen nodes after verifying the exact allocator, fields and sentinels.</summary>
    /// <typeparam name="T">A small primitive key or a list element stored by reference.</typeparam>
    /// <typeparam name="TShape">Selects the framework allocator and median convention.</typeparam>
    private static class CompactTree<T, TShape> where TShape : struct
    {
        // A reference key precedes the two child references. A small scalar follows them.
        private static int Left => typeof(T).IsValueType ? CompactAvlNode.Left : 8;
        private static int Right => typeof(T).IsValueType ? CompactAvlNode.Right : 16;
        private static int Key => typeof(T).IsValueType ? CompactAvlNode.Key : 0;
        private static int Count => typeof(T).IsValueType ? 20 : 24;
        private static int Frozen => typeof(T).IsValueType ? 24 : 28;
        private static int Height => typeof(T).IsValueType ? CompactAvlNode.Height : 29;
        private static bool IsList => typeof(TShape) == typeof(ListShape);
        internal static readonly bool Available =
            (typeof(T).IsPrimitive && Unsafe.SizeOf<T>() <= 4 || IsList && !typeof(T).IsValueType) &&
            RuntimeFeature.IsDynamicCodeCompiled && Environment.Version is { Major: 10 or 11, Minor: 0 } &&
            RuntimeInformation.ProcessArchitecture is (Architecture.X64 or Architecture.Arm64) && Check(Probe);

        /// <summary>Links one or more items in the same order as the ordinary constructors.</summary>
        /// <param name="items">The completed prefix.</param>
        /// <param name="start">The first index of the subtree.</param>
        /// <param name="count">The subtree size.</param>
        /// <param name="empty">The framework's shared empty node.</param>
        /// <returns>The fully linked root.</returns>
        internal static object Link(ReadOnlySpan<T> items, int start, int count, object empty)
        {
            if (count == 7)
                return Node(items[start + 3], Three(items, start, empty), Three(items, start + 4, empty), 7);
            if (count == 3)
                return Three(items, start, empty);

            int before = (IsList ? count : count - 1) >> 1;
            int middle = start + before;
            int after = count - before - 1;
            object left = before == 0 ? empty : before == 1
                ? Node(items[start], empty, empty, 1) : Link(items, start, before, empty);
            object right = after == 0 ? empty : after == 1
                ? Node(items[middle + 1], empty, empty, 1) : Link(items, middle + 1, after, empty);
            return Node(items[middle], left, right, count);
        }

        /// <summary>Links the leaves of a three-item subtree.</summary>
        /// <param name="items">The initialized item storage.</param>
        /// <param name="start">The index of the left leaf.</param>
        /// <param name="empty">The framework's shared empty node.</param>
        /// <returns>The frozen parent and both leaves.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object Three(ReadOnlySpan<T> items, int start, object empty) =>
            Node(items[start + 1], Node(items[start], empty, empty, 1), Node(items[start + 2], empty, empty, 1), 3);

        /// <summary>Initializes an unpublished node and freezes it before the parent can observe it.</summary>
        /// <param name="value">The median item.</param>
        /// <param name="left">The completed left child.</param>
        /// <param name="right">The completed right child.</param>
        /// <param name="count">The subtree size.</param>
        /// <returns>A frozen framework node.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static object Node(T value, object left, object right, int count)
        {
            object node = IsList ? NodeAllocators.ImmutableListNode<T>.New() : BclTrees.ImmutableSortedSet<T>.Allocate();
            Field<object>(node, Left) = left;
            Field<object>(node, Right) = right;
            Field<T>(node, Key) = value;
            Field<int>(node, Count) = count;
            Field<byte>(node, Height) = (byte)(1 + BitOperations.Log2((uint)count));
            Field<bool>(node, Frozen) = true;
            return node;
        }

        /// <summary>Checks the complete writable layout and the closed framework allocation.</summary>
        /// <returns>Whether this runtime can build compact frozen nodes.</returns>
        private static bool Probe()
        {
            if (!(IsList ? ImmutableListLayout<T>.Available : ImmutableSortedSetLayout<T>.Available))
                return false;
            var offsets = IsList ? ImmutableListLayout<T>.Nodes : ImmutableSortedSetLayout<T>.Nodes;
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            if (offsets.Type?.GetFields(instance).Length != 6 || offsets.Type.BaseType != typeof(object) ||
                Unsafe.SizeOf<IntPtr>() != 8 || offsets.Left != Left || offsets.Right != Right ||
                offsets.Key != Key || offsets.Height != Height || offsets.Count != Count || offsets.Frozen != Frozen ||
                FieldType(offsets.Type, "_key") != typeof(T) || FieldType(offsets.Type, "_count") != typeof(int) ||
                FieldType(offsets.Type, "_frozen") != typeof(bool))
                return false;
            object blank = IsList ? NodeAllocators.ImmutableListNode<T>.New() : BclTrees.ImmutableSortedSet<T>.Allocate();
            if (blank.GetType() != offsets.Type)
                return false;
            object empty = IsList ? Field<object>(ImmutableList<T>.Empty, ImmutableListLayout<T>.Root) :
                Field<object>(ImmutableSortedSet<T>.Empty, ImmutableSortedSetLayout<T>.Root);
            object root = Link(new T[10], 0, 10, empty);
            if (!ProbeAvlHeight(root, in offsets) || Field<int>(root, Count) != 10 || !Field<bool>(root, Frozen) ||
                Field<int>(Field<object>(root, Left), Count) != (IsList ? 5 : 4))
                return false;
            if (IsList)
            {
                var list = ListConstruction<T>.Wrap(root);
                var builder = list.ToBuilder();
                builder.RemoveAt(4);
                return builder.Count == 9 && list.Count == 10 && Field<int>(root, Count) == 10 &&
                    Unsafe.AreSame(ref Field<T>(root, Key), ref Unsafe.AsRef(in list.ItemRef(5)));
            }
            // Use distinct integers to exercise the comparer and persistence once per node family.
            if (typeof(T) != typeof(int))
                return CompactTree<int, SetShape>.Available;
            int[] values = [-8, -5, -3, -1, 0, 1, 4, 5, 7, 9];
            object sorted = Link((T[])(object)values, 0, values.Length, empty);
            var set = BclTrees.ImmutableSortedSet<int>.Wrap(sorted, System.Collections.Generic.Comparer<int>.Default);
            var changed = set.ToBuilder();
            changed.Remove(0);
            return changed.Count == 9 && !changed.Contains(0) && set.Count == 10 && set.Contains(0) &&
                set[0] == -8 && set[4] == 0 && set[9] == 9;
        }
    }
}
#endif
