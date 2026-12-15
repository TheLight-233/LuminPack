#if NET8_0_OR_GREATER
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace LuminPack.Code;

/// <summary>Provides bounded traversal of verified framework lookup storage.</summary>
public static partial class LuminPackCollectionAccess
{
    /// <summary>Views the occupied prefix of an exact framework grouping after verifying its array field.</summary>
    /// <typeparam name="TKey">The grouping key type.</typeparam>
    /// <typeparam name="TElement">The type of an element in the group.</typeparam>
    /// <param name="source">The non-null source being serialized.</param>
    /// <param name="items">The stable elements in enumeration order on success.</param>
    /// <returns>Whether the complete group is available without a copy.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryGetFrameworkGroupingSpan<TKey, TElement>(IGrouping<TKey, TElement> source, out ReadOnlySpan<TElement> items)
    {
        items = default;
        if (!RuntimeFeature.IsDynamicCodeSupported || source is not ICollection<TElement> group)
            return false;

        var type = source.GetType();
        if (type != GroupingLayout<TKey, TElement>.Owner && !GroupingLayout<TKey, TElement>.Match(type))
            return false;
        int offset = GroupingLayout<TKey, TElement>.Elements;
        if (offset < 0)
            return false;
        var elements = LuminFieldLayout.Field<TElement[]?>(source, offset);
        int count = group.Count;
        if (elements is null || (uint)count > (uint)elements.Length)
            return false;

        items = new ReadOnlySpan<TElement>(elements, 0, count);
        return true;
    }

    /// <summary>Publishes the measured offset only for the one exact closed LINQ grouping type.</summary>
    /// <typeparam name="TKey">The key type at the serialization site.</typeparam>
    /// <typeparam name="TElement">The exact element type at the serialization site.</typeparam>
    private static class GroupingLayout<TKey, TElement>
    {
        internal static volatile Type? Owner;
        internal static int Elements = -1;

        /// <summary>Checks identity and field storage before publishing the grouping type to other threads.</summary>
        /// <param name="type">The actual source type.</param>
        /// <returns>Whether this exact grouping can share this cache.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Match(Type type)
        {
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != FrameworkGrouping.Definition)
                return false;
            var arguments = type.GetGenericArguments();
            if (arguments.Length != 2 || arguments[0] != typeof(TKey) || arguments[1] != typeof(TElement))
                return false;
            Elements = LuminFieldLayout.FieldType(type, "_elements") == typeof(TElement[])
                ? LuminFieldLayout.ObjectField(type, "_elements", Array.Empty<TElement>()) : -1;
            Owner = type;
            return true;
        }
    }

    /// <summary>Opens an exact LINQ lookup in its public group order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TElement">The element type.</typeparam>
    /// <param name="source">The non-null lookup to serialize.</param>
    /// <param name="entries">The count-bounded group cursor on success.</param>
    /// <returns>Whether the framework shape is available and verified.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryGetFrameworkLookupEntries<TKey, TElement>(ILookup<TKey, TElement> source,
        out FrameworkLookupEntries<TKey, TElement> entries)
    {
        entries = default;
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return false;
        var type = source.GetType();
        if (ReferenceEquals(source, LookupLayout<TKey, TElement>.Empty))
            return true;
        var layout = LookupLayout<TKey, TElement>.Known;
        if (layout is null)
        {
            layout = LookupLayout<TKey, TElement>.Discover(source, type);
            if (layout is null)
                return false;
        }
        if (type != layout.Owner || layout.Last < 0)
            return false;

        var last = LuminFieldLayout.Field<IGrouping<TKey, TElement>?>(source, layout.Last);
        int count = source.Count;
        if (last is null)
            return count == 0;
        entries = new FrameworkLookupEntries<TKey, TElement>(last, count, layout.Next);
        return true;
    }

    /// <summary>A value cursor over the immutable LINQ grouping ring in first-key order.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TElement">The element type.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct FrameworkLookupEntries<TKey, TElement>
    {
        private IGrouping<TKey, TElement> _group;
        private int _remaining;
        private readonly int _next;

        /// <summary>Starts at the last group so that the first advance visits the first key.</summary>
        /// <param name="last">The verified final group.</param>
        /// <param name="count">The number of groups.</param>
        /// <param name="next">The verified offset of the group link.</param>
        internal FrameworkLookupEntries(IGrouping<TKey, TElement> last, int count, int next)
        {
            _group = last;
            _remaining = count;
            _next = next;
        }

        /// <summary>Advances once, including for a group with a null key.</summary>
        /// <returns>The next group or null at the count limit.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IGrouping<TKey, TElement>? Next()
        {
            if (_remaining <= 0)
                return null;
            _remaining--;
            _group = LuminFieldLayout.Field<IGrouping<TKey, TElement>>(_group, _next);
            return _group;
        }
    }

    /// <summary>Matches the closed lookup layout and checks its ring against public enumeration once.</summary>
    /// <typeparam name="TKey">The exact key type.</typeparam>
    /// <typeparam name="TElement">The exact element type.</typeparam>
    private sealed class LookupLayout<TKey, TElement>
    {
        // Only an identical framework singleton can bypass public enumeration.
        internal static readonly ILookup<TKey, TElement> Empty =
            Array.Empty<TKey>().ToLookup(static key => key, static _ => default(TElement)!);
        internal static volatile LookupLayout<TKey, TElement>? Known;
        internal readonly Type Owner;
        internal readonly int Last;
        internal readonly int Next;

        /// <summary>Records both offsets as one immutable publication.</summary>
        /// <param name="owner">The matched framework type.</param>
        /// <param name="last">The offset of its last group or a negative value when unavailable.</param>
        /// <param name="next">The offset of a group's next link.</param>
        private LookupLayout(Type owner, int last, int next)
        {
            Owner = owner;
            Last = last;
            Next = next;
        }

        /// <summary>Checks a closed lookup without invoking any custom implementation or key callbacks.</summary>
        /// <param name="source">The original lookup.</param>
        /// <param name="type">Its runtime type.</param>
        /// <returns>The cache entry for the exact type, or null on a type miss.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static LookupLayout<TKey, TElement>? Discover(ILookup<TKey, TElement> source, Type type)
        {
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != LookupIdentity.Definition)
                return null;
            var args = type.GetGenericArguments();
            if (args.Length != 2 || args[0] != typeof(TKey) || args[1] != typeof(TElement))
                return null;
            var group = LuminFieldLayout.FieldType(type, "_lastGrouping");
            int last = -1;
            int next = -1;
            if (group is { IsGenericType: true } && group.GetGenericTypeDefinition() == FrameworkGrouping.Definition &&
                typeof(IGrouping<TKey, TElement>).IsAssignableFrom(group) && LuminFieldLayout.FieldType(group, "_next") == group)
            {
                last = LuminFieldLayout.ObjectField(type, "_lastGrouping");
                next = LuminFieldLayout.ObjectField(group, "_next");
            }
            if (last >= 0 && next >= 0)
            {
                if (source.Count == 0)
                    return null;
                if (!Matches(source, last, next))
                    last = -1;
            }
            else
                last = -1;
            var layout = new LookupLayout<TKey, TElement>(type, last, next);
            Known = layout;
            return layout;
        }

        /// <summary>Compares every reference in the initial ring with the runtime's public order.</summary>
        /// <param name="source">The exact nonempty framework lookup.</param>
        /// <param name="last">The probed final group offset.</param>
        /// <param name="next">The probed link offset.</param>
        /// <returns>Whether the ring exactly matches the count and group identities.</returns>
        private static bool Matches(ILookup<TKey, TElement> source, int last, int next)
        {
            var end = LuminFieldLayout.Field<IGrouping<TKey, TElement>?>(source, last);
            var current = end;
            int remaining = source.Count;
            foreach (var group in source)
            {
                if (remaining-- <= 0 || current is null)
                    return false;
                current = LuminFieldLayout.Field<IGrouping<TKey, TElement>?>(current, next);
                if (!ReferenceEquals(current, group))
                    return false;
            }
            return remaining == 0 && ReferenceEquals(current, end);
        }
    }

    /// <summary>Identifies a nonempty LINQ lookup without hard-coded framework type names.</summary>
    private static class LookupIdentity
    {
        internal static readonly Type? Definition = Find();

        /// <summary>Discovers the current runtime's closed implementation.</summary>
        /// <returns>The generic definition when available.</returns>
        private static Type? Find()
        {
            var type = new byte[1].ToLookup(static x => x).GetType();
            return type.IsGenericType ? type.GetGenericTypeDefinition() : null;
        }
    }
}
#endif
