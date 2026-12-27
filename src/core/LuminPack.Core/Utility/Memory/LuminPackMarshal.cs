using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Utility;

namespace LuminPack.Code;

/// <summary>Provides lumin pack marshal functionality.</summary>
public static partial class LuminPackMarshal
{

    /// <summary>Proves the first pair of an adjacent native-field batch on layouts eligible for bulk transfer.</summary>
    /// <param name="first">The first field's actual address.</param>
    /// <param name="next">The next field's actual address.</param>
    /// <param name="width">The wire width of the first field.</param>
    /// <returns>Whether both fields can participate in the proposed bulk copy.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanBatchFields(ref byte first, ref byte next, int width) =>
        Unsafe.SizeOf<IntPtr>() == 8 && Unsafe.ByteOffset(ref first, ref next) == (nint)width;

    /// <summary>Tests whether the validated native entry layout can be populated directly for this dictionary.</summary>
    /// <typeparam name="TKey">The dictionary key type.</typeparam>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <returns>Whether the runtime supports direct population of this entry layout.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanPopulateDictionaryEntries<TKey, TValue>() where TKey : notnull =>
        Unsafe.SizeOf<IntPtr>() == 8 && DictionaryView<TKey, TValue>.Recognized;

    /// <summary>Obtains the native entry view used by dense dictionary traversals.</summary>
    /// <typeparam name="TKey">The dictionary key type.</typeparam>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <param name="dictionary">The dictionary to traverse.</param>
    /// <param name="view">The validated entry view.</param>
    /// <returns>Whether the entry view is available.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetDenseDictionaryView<TKey, TValue>(Dictionary<TKey, TValue> dictionary, out DictionaryView<TKey, TValue> view)
        where TKey : notnull
    {
        if (CanPopulateDictionaryEntries<TKey, TValue>())
        {
            view = new DictionaryView<TKey, TValue>(dictionary);
            return true;
        }
        view = default;
        return false;
    }

    // List, Stack and Queue storage is reached through the offsets probed by LuminCollectionLayouts; see that type for the
    // probe and its fallback. The offsets are constants in optimized code, as the former compiled views' fields were.

    /// <summary>Selects an existing Union value for reuse when its runtime type is exactly a case type.</summary>
    /// <typeparam name="T">The concrete case type.</typeparam>
    /// <param name="value">The existing Union value, or null.</param>
    /// <returns>The value as <typeparamref name="T"/>, or null for null or any other runtime type, including a derived one.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T? AsExact<T>(object? value)
        where T : class
        => value is not null && value.GetType() == typeof(T) ? Unsafe.As<T>(value) : null;

    /// <summary>Gets the array storage of memory whose owner is exactly an array of <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="memory">The memory, including default.</param>
    /// <param name="array">Receives the owning array, or null.</param>
    /// <param name="start">Receives the memory's first index in the array.</param>
    /// <param name="length">Receives the memory's length.</param>
    /// <returns>Whether the memory is a slice of an exact <typeparamref name="T"/> array; managers, strings and covariant
    /// arrays return false.</returns>
    /// <remarks>Reads the memory's owner, index and length through a layout checked once against the public constructors,
    /// instead of the manager and array queries; an unrecognized layout uses those queries.</remarks>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetExactArray<T>(Memory<T> memory, out T[]? array, out int start, out int length)
    {
        if (MemoryStorage.Available)
        {
#if NET10_0_OR_GREATER
            // Keep the verified owner and slice fields in registers when the memory arrives by value.
            var view = Unsafe.BitCast<Memory<T>, MemoryView>(memory);
#else
            ref var view = ref Unsafe.As<Memory<T>, MemoryView>(ref memory);
#endif
            object? owner = view.Owner;
            if (owner is not null && owner.GetType() == typeof(T[]))
            {
                array = Unsafe.As<T[]>(owner);
                // The high bit marks a pre-pinned array.
                start = view.Index & int.MaxValue;
                length = view.Length;
                return true;
            }

            array = null;
            start = length = 0;
            return false;
        }

        if (!MemoryMarshal.TryGetMemoryManager<T, System.Buffers.MemoryManager<T>>(memory, out _) &&
            MemoryMarshal.TryGetArray((ReadOnlyMemory<T>)memory, out var segment) && segment.Array is not null && segment.Array.GetType() == typeof(T[]))
        {
            array = segment.Array;
            start = segment.Offset;
            length = segment.Count;
            return true;
        }

        array = null;
        start = length = 0;
        return false;
    }

    /// <summary>Mirrors the owner, index and length fields of <see cref="Memory{T}"/>.</summary>
    private struct MemoryView
    {
        internal object? Owner;
        internal int Index;
        internal int Length;
    }

#if NET8_0_OR_GREATER
    /// <summary>Validates exact array layouts before a generated mutable memory reader is compiled.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void InitializeMemoryStorage()
    {
        if (RuntimeFeature.IsDynamicCodeCompiled)
            RuntimeHelpers.RunClassConstructor(typeof(MemoryStorage).TypeHandle);
    }
#endif

    /// <summary>Holds the one-time check of the memory field layout.</summary>
    private static class MemoryStorage
    {
        internal static readonly bool Available = Check();

        /// <summary>Checks the mirrored fields against plain and pre-pinned array memory.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool Check()
        {
            try
            {
                if (Unsafe.SizeOf<Memory<int>>() != Unsafe.SizeOf<MemoryView>())
                    return false;
                var items = new int[8];
                var plain = new Memory<int>(items, 3, 4);
                var view = Unsafe.As<Memory<int>, MemoryView>(ref plain);
                if (!ReferenceEquals(view.Owner, items) || (view.Index & int.MaxValue) != 3 || view.Length != 4)
                    return false;
#if NET5_0_OR_GREATER
                var pinned = MemoryMarshal.CreateFromPinnedArray(GC.AllocateArray<int>(8, pinned: true), 2, 5);
                var pinnedView = Unsafe.As<Memory<int>, MemoryView>(ref pinned);
                if ((pinnedView.Index & int.MaxValue) != 2 || pinnedView.Length != 5)
                    return false;
#endif
                var empty = default(Memory<int>);
                return Unsafe.As<Memory<int>, MemoryView>(ref empty).Owner is null;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Exposes the active elements when the runtime supplies a span or the list layout is known.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The source list.</param>
    /// <param name="values">The active storage, or an empty span if the layout is unavailable.</param>
    /// <returns>Whether the caller can use the contiguous storage instead of enumerating the list.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetListSpan<T>(List<T> list, out ReadOnlySpan<T> values) where T : unmanaged
    {
#if !NET8_0_OR_GREATER
        if (LuminCollectionLayouts.ListLayout.Items < 0 || LuminCollectionLayouts.ListLayout.Size < 0)
        {
            values = default;
            return false;
        }
#endif
        values = GetListSpan(list);
        return true;
    }

    /// <summary>Obtains the list span for the supplied input.</summary>
    /// <param name="list">The list used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetListSpan<T>(List<T?>? list)
    {
        if (list is null)
        {
            return Span<T?>.Empty;
        }

#if NET8_0_OR_GREATER
        return CollectionsMarshal.AsSpan(list);
#else
        return ListItems(list).AsSpan(0, ListSize(list));
#endif
    }

    /// <summary>Obtains the list span for the supplied input.</summary>
    /// <param name="list">The list used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetListSpan<T>(List<T?>? list, int length)
    {
        if (list is null)
        {
            return Span<T?>.Empty;
        }

#if NET8_0_OR_GREATER
        if (list.Count == length && LuminCollectionLayouts.ListLayout.Version >= 0)
            LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Version)++;
        else if (length > 0 && list.Capacity == 0 && list.GetType() == typeof(List<T>) &&
            (LuminCollectionLayouts.ListLayout.Items | LuminCollectionLayouts.ListLayout.Size |
                LuminCollectionLayouts.ListLayout.Version) >= 0)
        {
            // Constructors often initialize list members with zero capacity. Install their first
            // array once and publish the same count and version as exact growth followed by SetCount.
            var entries = new T?[length];
            LuminFieldLayout.Field<T?[]>(list, LuminCollectionLayouts.ListLayout.Items) = entries;
            LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Size) = length;
            LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Version)++;
            return entries;
        }
        else
            ResizeList(list, length);
        // AsSpan still validates the existing backing array.
        return CollectionsMarshal.AsSpan(list);
#else
        if (list.Capacity < length)
            list.Capacity = length;
        SetListSize(list, length);
        return ListItems(list).AsSpan(0, length);
#endif
    }

    /// <summary>
    /// Sets the logical size and exposes the backing storage of a newly constructed list.
    /// The caller must own a fresh list whose capacity is at least <paramref name="length"/>.
    /// </summary>
    /// <param name="list">The list used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static T[] DangerousGetFreshListArray<T>(List<T> list, int length)
    {
#if NET8_0_OR_GREATER
        CollectionsMarshal.SetCount(list, length);
        return ListItems(list)!;
#else
        ListSize(list) = length;
        return ListItems(list)!;
#endif
    }

    /// <summary>Updates the list size used by the current operation.</summary>
    /// <param name="list">The list used by this operation.</param>
    /// <param name="size">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetListSize<T>(List<T?>? list, int size)
    {
        if (list is null)
            return;

#if NET8_0_OR_GREATER
        if (list.Count == size)
        {
            // SetCount still invalidates enumerators when the size is unchanged.
            // A valid List already has sufficient capacity for its current count.
            LuminCollectionLayouts.Require(LuminCollectionLayouts.ListLayout.Version, "List<T>");
            LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Version)++;
            return;
        }

        ResizeList(list, size);
        return;
#else
        if (list.Capacity < size)
            list.Capacity = size;
        ref int current = ref ListSize(list);
        if (current == size)
            return;

        if (size < current && RuntimeHelpers.IsReferenceOrContainsReferences<T?>())
            Array.Clear(ListItems(list)!, size, current - size);
        current = size;
        LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Version)++;
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Initializes the exact backing array and logical size of a fresh list before returning it.</summary>
    /// <typeparam name="T">The decoded element type.</typeparam>
    /// <param name="count">The positive element count.</param>
    /// <param name="list">The fresh list, assigned only when its layout is available.</param>
    /// <param name="items">The zeroed storage to be filled by the reader.</param>
    /// <returns>Whether the framework field offsets are verified.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryCreateFreshList<T>(int count, out List<T> list, out T[] items)
    {
        if ((LuminCollectionLayouts.ListLayout.Items | LuminCollectionLayouts.ListLayout.Size |
            LuminCollectionLayouts.ListLayout.Version) < 0)
        {
            list = null!;
            items = null!;
            return false;
        }

        items = new T[count];
        var fresh = new List<T>();
        LuminFieldLayout.Field<T[]>(fresh, LuminCollectionLayouts.ListLayout.Items) = items;
        LuminFieldLayout.Field<int>(fresh, LuminCollectionLayouts.ListLayout.Size) = count;
        LuminFieldLayout.Field<int>(fresh, LuminCollectionLayouts.ListLayout.Version)++;
        list = fresh;
        return true;
    }

    /// <summary>Assigns a private backing array on the verified consecutive list layout.</summary>
    /// <remarks>Only called after checking <see cref="LuminCollectionLayouts.ListLayout.ConsecutiveFields"/>.</remarks>
    /// <typeparam name="T">The list element type.</typeparam>
    /// <param name="items">The complete new array.</param>
    /// <param name="count">The exact element count.</param>
    /// <returns>The newly initialized list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static List<T> WrapDirectList<T>(T[] items, int count)
    {
        var list = new List<T>();
        LuminFieldLayout.Field<T[]>(list, 0) = items;
        LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>()) = count;
        LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>() + sizeof(int)) = 1;
        return list;
    }

    /// <summary>Fills a large first backing array privately before publishing it to an empty list.</summary>
    /// <typeparam name="T">The callback-free native element type.</typeparam>
    /// <param name="reader">The input at the start of the element block.</param>
    /// <param name="list">The empty framework list backing an unobserved collection.</param>
    /// <param name="count">The element count from the collection header.</param>
    /// <returns>Whether the complete block was read. A declined block leaves both arguments unchanged.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadInitialListBlock<T>(scoped ref LuminPackReader reader, List<T> list, int count) where T : unmanaged
    {
        if (count <= 0 || (ulong)(uint)count * (uint)Unsafe.SizeOf<T>() < MemoryProfile.ZeroedArrayLimit ||
            list.Capacity != 0 || list.GetType() != typeof(List<T>) || LuminCollectionLayouts.ListLayout.Items < 0)
            return false;

        int bytes = checked(count * Unsafe.SizeOf<T>());
        reader.EnsureReadable(bytes);
        var array = GC.AllocateUninitializedArray<T>(count);
        reader.Read(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(array)), bytes);
        ListItems(list) = array;
        CollectionsMarshal.SetCount(list, count);
        return true;
    }

    /// <summary>Publishes a fully checked JSON scalar run to an exact list or a new replacement.</summary>
    /// <typeparam name="T">The scalar element type.</typeparam>
    /// <param name="list">A possible exact mutable destination.</param>
    /// <param name="source">The complete validated run, possibly overlapping the old storage.</param>
    /// <returns>The retained exact list or a new list with one count publication.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static List<T> CommitJsonList<T>(List<T>? list, scoped ReadOnlySpan<T> source)
    {
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<T>() && LuminCollectionLayouts.ListLayout.ConsecutiveFields)
        {
            int count = source.Length;
            if (list is null || list.GetType() != typeof(List<T>))
                return WrapDirectList(source.ToArray(), count);

            var items = LuminFieldLayout.Field<T[]>(list, 0);
            // Fill the replacement before publishing it. Capacity growth through the
            // list API would also copy old elements that the run fully overwrites.
            if (items.Length < count)
            {
                var replacement = GC.AllocateUninitializedArray<T>(count);
                source.CopyTo(replacement);
                LuminFieldLayout.Field<T[]>(list, 0) = replacement;
            }
            else
                source.CopyTo(MemoryMarshal.CreateSpan(ref MemoryMarshal.GetArrayDataReference(items), count));
            LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>()) = count;
            LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>() + sizeof(int))++;
            return list;
        }
        return CommitJsonListFallback(list, source);
    }

    /// <summary>Retains the platform resize and clearing behavior for references and unverified layouts.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The previous destination, if present.</param>
    /// <param name="source">The complete validated run.</param>
    /// <returns>An exact list containing the staged values.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<T> CommitJsonListFallback<T>(List<T>? list, scoped ReadOnlySpan<T> source)
    {
        if (list is null || list.GetType() != typeof(List<T>))
            list = new List<T>(source.Length);
        else if (RuntimeHelpers.IsReferenceOrContainsReferences<T>() && source.Length < list.Count &&
            source.Overlaps(CollectionsMarshal.AsSpan(list)))
            source = source.ToArray();
        ResizeList(list, source.Length);
        source.CopyTo(CollectionsMarshal.AsSpan(list));
        return list;
    }

    /// <summary>Publishes the requested count with the existing exact-capacity growth policy.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The list whose size is being published.</param>
    /// <param name="size">The new logical count.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ResizeList<T>(List<T> list, int size)
    {
        // An empty list's own growth is exact from the default capacity on.
        int capacity = list.Capacity;
        if (capacity < size && (capacity != 0 || size < 4))
            list.Capacity = size;
        CollectionsMarshal.SetCount(list, size);
    }
#endif

    /// <summary>Gets the backing array of a list.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The list.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref T[]? ListItems<T>(List<T> list)
    {
        LuminCollectionLayouts.Require(LuminCollectionLayouts.ListLayout.Items, "List<T>");
        return ref LuminFieldLayout.Field<T[]?>(list, LuminCollectionLayouts.ListLayout.Items);
    }

    /// <summary>Gets the size of a list.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="list">The list.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref int ListSize<T>(List<T> list)
    {
        LuminCollectionLayouts.Require(LuminCollectionLayouts.ListLayout.Size, "List<T>");
        return ref LuminFieldLayout.Field<int>(list, LuminCollectionLayouts.ListLayout.Size);
    }

    /// <summary>Obtains the stack span for the supplied input.</summary>
    /// <param name="stack">The stack used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetStackSpan<T>(Stack<T?>? stack)
    {
        if (stack is null)
        {
            return Span<T?>.Empty;
        }

        SetStackSize(stack, stack.Count);
        return StackArray(stack).AsSpan(0, stack.Count);
    }

    /// <summary>Obtains the stack span for the supplied input.</summary>
    /// <param name="stack">The stack used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetStackSpan<T>(Stack<T?>? stack, int length)
    {
        if (stack is null)
        {
            return Span<T?>.Empty;
        }

        SetStackSize(stack, length);
        return StackArray(stack).AsSpan(0, length);
    }

    /// <summary>Updates the stack size used by the current operation.</summary>
    /// <param name="stack">The stack used by this operation.</param>
    /// <param name="size">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetStackSize<T>(Stack<T?>? stack, int size)
    {
        if (stack is null)
            return;

        ref T?[] items = ref StackArray(stack);
        if (items.Length < size)
            items = new T?[size];
        LuminCollectionLayouts.Require(LuminCollectionLayouts.StackLayout.Size, "Stack<T>");
        LuminFieldLayout.Field<int>(stack, LuminCollectionLayouts.StackLayout.Size) = size;
    }

    /// <summary>Gets the backing array of a stack.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="stack">The stack.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref T[] StackArray<T>(Stack<T> stack)
    {
        LuminCollectionLayouts.Require(LuminCollectionLayouts.StackLayout.Array, "Stack<T>");
        return ref LuminFieldLayout.Field<T[]>(stack, LuminCollectionLayouts.StackLayout.Array);
    }

    /// <summary>Obtains the queue span for the supplied input.</summary>
    /// <param name="queue">The queue used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetQueueSpan<T>(Queue<T?>? queue)
    {
        if (queue is null)
        {
            return Span<T?>.Empty;
        }

        return QueueArray(queue).AsSpan();
    }

    /// <summary>Obtains the queue span for the supplied input.</summary>
    /// <param name="queue">The queue used by this operation.</param>
    /// <param name="size">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T?> GetQueueSpan<T>(Queue<T?>? queue, int size)
    {
        if (queue is null)
        {
            return Span<T?>.Empty;
        }

        ref T?[] items = ref QueueArray(queue);
        if (items.Length < size)
            items = new T?[size];
        return items.AsSpan(0, size);
    }

    /// <summary>Obtains the queue size for the supplied input.</summary>
    /// <param name="queue">The queue used by this operation.</param>
    /// <param name="tail">Receives the tail produced by the operation.</param>
    /// <param name="head">Receives the head produced by the operation.</param>
    /// <param name="size">Receives the size produced by the operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void GetQueueSize<T>(Queue<T?>? queue, out int tail, out int head, out int size)
    {
        if (queue is null)
        {
            tail = 0;
            head = 0;
            size = 0;

            return;
        }

        LuminCollectionLayouts.Require(LuminCollectionLayouts.QueueLayout.Size, "Queue<T>");
        head = LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Head);
        tail = LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Tail);
        size = LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Size);

    }

    /// <summary>Updates the queue size used by the current operation.</summary>
    /// <param name="queue">The queue used by this operation.</param>
    /// <param name="tail">The tail used by this operation.</param>
    /// <param name="head">The head used by this operation.</param>
    /// <param name="size">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetQueueSize<T>(Queue<T?>? queue, int tail, int head, int size)
    {
        if (queue is null)
            return;

        ref T?[] items = ref QueueArray(queue);

        if (items.Length < size)
        {
            items = new T[size];
        }


        LuminCollectionLayouts.Require(LuminCollectionLayouts.QueueLayout.Size, "Queue<T>");
        LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Head) = head;
        LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Tail) = tail;
        LuminFieldLayout.Field<int>(queue, LuminCollectionLayouts.QueueLayout.Size) = size;

    }

    /// <summary>Gets the backing array of a queue.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="queue">The queue.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref T[] QueueArray<T>(Queue<T> queue)
    {
        LuminCollectionLayouts.Require(LuminCollectionLayouts.QueueLayout.Array, "Queue<T>");
        return ref LuminFieldLayout.Field<T[]>(queue, LuminCollectionLayouts.QueueLayout.Array);
    }

    /// <summary>Obtains the dictionary view for the supplied input.</summary>
    /// <param name="dict">The dict used by this operation.</param>
    /// <typeparam name="TKey">The type represented by <c>TKey</c>.</typeparam>
    /// <typeparam name="TValue">The type represented by <c>TValue</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="PlatformNotSupportedException">The runtime's dictionary storage is not recognized.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DictionaryView<TKey, TValue?> GetDictionaryView<TKey, TValue>(Dictionary<TKey, TValue?>? dict) where TKey : notnull
    {
        if (!DictionaryView<TKey, TValue?>.Recognized)
            LuminCollectionLayouts.Require(LuminFieldLayout.Unavailable, "Dictionary<TKey, TValue>");
        return new DictionaryView<TKey, TValue?>(dict!);
    }

    /// <summary>Obtains a dictionary view when the runtime storage is recognized.</summary>
    /// <param name="dictionary">The exact framework dictionary.</param>
    /// <param name="view">The validated layout view.</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <returns>Whether the runtime layout supports direct entry access.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetDictionaryView<TKey, TValue>(Dictionary<TKey, TValue> dictionary, out DictionaryView<TKey, TValue> view)
        where TKey : notnull
    {
        if (DictionaryView<TKey, TValue>.Recognized)
        {
            view = new DictionaryView<TKey, TValue>(dictionary);
            return true;
        }

        view = default;
        return false;
    }

    private static readonly bool UsesLegacyHashTableFreeEntryEncoding =
        string.Equals(typeof(object).Assembly.GetName().Name, "mscorlib", StringComparison.Ordinal);

    /// <summary>
    /// Returns whether a Dictionary/HashSet entry represents a live item on the
    /// current runtime. Unity/Mono and .NET Framework mark free entries with a
    /// negative hash code; modern CoreCLR encodes the free list in <paramref name="next"/>.
    /// </summary>
    /// <param name="hashCode">The hash code used by this operation.</param>
    /// <param name="next">The next used by this operation.</param>
    /// <returns>Whether the requested condition or operation succeeded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsHashTableEntryActive(uint hashCode, int next)
    {
        return UsesLegacyHashTableFreeEntryEncoding
            ? hashCode != uint.MaxValue
            : next >= -1;
    }

    /// <summary>Obtains the hash set view for the supplied input.</summary>
    /// <param name="set">The set used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="PlatformNotSupportedException">The runtime's hash set storage is not recognized.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static HashSetView<T?> GetHashSetView<T>(HashSet<T?>? set)
    {
        if (!HashSetView<T?>.Recognized)
            LuminCollectionLayouts.Require(LuminFieldLayout.Unavailable, "HashSet<T>");
        return new HashSetView<T?>(set!);
    }

    /// <summary>Writes a hash set of raw elements as the count followed by its live entries in entry order, the enumeration order.</summary>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    /// <typeparam name="T">The raw element type, written as its storage.</typeparam>
    /// <remarks>A set without removed entries holds its live elements in the first <c>Count</c> entries, which are copied without
    /// testing each entry. Each element uses the architecture-aware scalar core, so 32-bit targets keep block copies for values
    /// wider than four bytes. The writes stay inside the reserved record even if the set changes concurrently.</remarks>
    public static void WriteHashSetRaw<T>(ref global::LuminPack.Core.LuminPackWriter writer, HashSet<T> set) where T : unmanaged =>
        WriteReferenceFreeHashSet(ref writer, set);

    /// <summary>Writes the native storage of each reference-free nullable element in set enumeration order.</summary>
    /// <typeparam name="T">The unmanaged underlying element type.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void WriteNullableHashSetRaw<T>(ref LuminPackWriter writer, HashSet<T?> set) where T : unmanaged =>
        WriteReferenceFreeHashSet(ref writer, set);

    /// <summary>Writes live entries whose reference-free storage is guaranteed by the public entry points.</summary>
    /// <typeparam name="T">The physical set element type.</typeparam>
    /// <param name="writer">The writer receiving the record.</param>
    /// <param name="set">The non-null set.</param>
    private static void WriteReferenceFreeHashSet<T>(ref LuminPackWriter writer, HashSet<T> set)
    {
        int count = set.Count;
        int bytes = checked(count * Unsafe.SizeOf<T>());
        writer.EnsureAdditionalCapacity(checked(sizeof(int) + bytes));
        ref byte cursor = ref writer.CurrentReference;
        LuminPackWriter.Write(ref cursor, in count);
        if (count != 0)
        {
            ref byte destination = ref Unsafe.Add(ref cursor, sizeof(int));
            var view = GetHashSetView(set);
            var entries = view._entries;
            int used = view._count;
            if (entries is null || (uint)used > (uint)entries.Length || used < count || set.Count != count)
                LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
            ref var entry = ref GetArrayReference(entries);
            if (used == count)
            {
                if (TryWriteDenseHashSetInt32(ref destination, ref entry, count, entries.Length))
                {
                    writer.AdvanceSafe(sizeof(int) + bytes);
                    return;
                }
                // Cursors instead of an index: the indexed form scaled the element width and recomputed
                // both addresses every iteration, which the JIT lowered to a sign extension and an extra
                // scaled address per element.
                ref var entryCursor = ref entry;
                ref byte at = ref destination;
                int width = Unsafe.SizeOf<T>();
                if (Unsafe.SizeOf<IntPtr>() == 8 && width is 4 or 8)
                {
                    // Keep both scalar transfers in entry order while advancing the cursors once per pair.
                    int pairs = count >> 1;
                    if (pairs != 0)
                    {
                        do
                        {
                            CopyHashSetValue(ref at, ref entryCursor.Value);
                            CopyHashSetValue(ref Unsafe.Add(ref at, (nint)(uint)width), ref Unsafe.Add(ref entryCursor, 1).Value);
                            entryCursor = ref Unsafe.Add(ref entryCursor, 2);
                            at = ref Unsafe.Add(ref at, (nint)(uint)(2 * width));
                        } while (--pairs != 0);
                    }
                    if ((count & 1) != 0)
                        CopyHashSetValue(ref at, ref entryCursor.Value);
                }
                else
                {
                    int left = count;
                    do
                    {
                        CopyHashSetValue(ref at, ref entryCursor.Value);
                        entryCursor = ref Unsafe.Add(ref entryCursor, 1);
                        at = ref Unsafe.Add(ref at, (nint)(uint)width);
                    } while (--left != 0);
                }
            }
            else
            {
                WriteSparseHashSetEntries(ref destination, ref entry, used, count);
            }
        }
        writer.AdvanceSafe(sizeof(int) + bytes);
    }

    /// <summary>Copies a native reference-free element, including any representation padding.</summary>
    /// <typeparam name="T">The physical set element type.</typeparam>
    /// <param name="destination">The first output byte.</param>
    /// <param name="value">The value in its original storage.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyHashSetValue<T>(scoped ref byte destination, scoped ref T value) =>
        CopyHashSetStorage(ref destination, ref Unsafe.As<T, byte>(ref value), Unsafe.SizeOf<T>());

    /// <summary>Copies a raw set value with the fixed unaligned access limits of the current target.</summary>
    /// <param name="destination">The first output byte.</param>
    /// <param name="source">The first input byte.</param>
    /// <param name="width">The element's native width.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyHashSetStorage(scoped ref byte destination, scoped ref byte source, int width)
    {
        switch (width)
        {
            case 1:
                destination = source;
                break;
            case 2:
                Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<ushort>(ref source));
                break;
            case 4:
                Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<uint>(ref source));
                break;
            case 8 when Unsafe.SizeOf<IntPtr>() == 8:
                Unsafe.WriteUnaligned(ref destination, Unsafe.ReadUnaligned<ulong>(ref source));
                break;
            default:
                CopyBlockUnaligned(ref destination, ref source, (uint)width);
                break;
        }
    }

    /// <summary>Writes live entries from the used prefix into the reserved element region.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    /// <param name="destination">The first payload byte.</param>
    /// <param name="entry">The first entry in the captured storage.</param>
    /// <param name="used">The number of entries to inspect, including holes.</param>
    /// <param name="count">The number of elements reserved for output.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteSparseHashSetEntries<T>(scoped ref byte destination, scoped ref HashSetView<T>.Entry entry, int used, int count)
    {
        while (used > 0 && count > 0)
        {
            if (IsHashTableEntryActive(entry.HashCode, entry.Next))
            {
                CopyHashSetValue(ref destination, ref entry.Value);
                destination = ref Unsafe.Add(ref destination, Unsafe.SizeOf<T>());
                count--;
            }
            entry = ref Unsafe.Add(ref entry, 1);
            used--;
        }
        if (count != 0)
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
    }

    /// <summary>Copies the raw key and value storage of a dense dictionary's first <paramref name="count"/> entries into the reserved record.</summary>
    /// <param name="writer">The writer whose capacity for the pairs is already reserved.</param>
    /// <param name="dictionary">A dictionary without removed entries, so its first entries are its live pairs in enumeration order.</param>
    /// <param name="count">The number of pairs.</param>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <remarks>On 64-bit targets, a key and value stored next to each other in eight bytes move as one load and store, addressed by
    /// index with one advance for the record. Other pairs and 32-bit targets use the architecture-aware scalar core per member.</remarks>
    public static void WriteDenseRawPairs<TKey, TValue>(ref global::LuminPack.Core.LuminPackWriter writer, Dictionary<TKey, TValue> dictionary, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        if (count == 0)
            return;
        CopyDenseRawPairs(ref writer.CurrentReference, dictionary, count);
        writer.Advance(count * (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>()));
    }

    /// <summary>Writes a small dictionary of dense Int32 pairs in a proven retained output window.</summary>
    /// <param name="writer">The writer positioned at the collection header.</param>
    /// <param name="dictionary">The concrete dictionary candidate.</param>
    /// <returns>Whether the complete record was written and committed.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWriteSmallDenseInt32Dictionary(ref LuminPackWriter writer, Dictionary<int, int> dictionary)
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || dictionary.GetType() != typeof(Dictionary<int, int>))
            return false;

        int count = dictionary.Count;
        if ((uint)(count - 1) >= 8)
            return false;

        int bytes = sizeof(int) + count * (2 * sizeof(int));
        Span<byte> window = writer.Buffer;
        ref byte destination = ref writer.CurrentReference;
        nint position = Unsafe.ByteOffset(ref MemoryMarshal.GetReference(window), ref destination);
        if ((nuint)position > (nuint)(uint)window.Length || bytes > writer.RecordRoom() ||
            !TryGetDictionaryView(dictionary, out var view) || view._count != count || view._freeCount != 0 ||
            view._entries is not { } entries || count > entries.Length)
            return false;

        ref var entry = ref GetArrayReference(entries);
        ref byte source = ref Unsafe.As<DictionaryView<int, int>.Entry, byte>(ref entry);
        nint displacement = Unsafe.ByteOffset(ref source, ref destination);
        if (displacement > -bytes && displacement < count * Unsafe.SizeOf<DictionaryView<int, int>.Entry>())
            return false;

        int version = view._version;
        CopyDenseRawPairEntries(ref Unsafe.Add(ref destination, sizeof(int)), ref entry, count);
        if (view._version != version || view._count != count || view._freeCount != 0 || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();

        LuminPackWriter.Write(ref destination, count);
        writer.CompleteRun(bytes);
        return true;
    }

    /// <summary>Writes a version-framed dictionary as one bounded raw record when the dense layout is proven.</summary>
    /// <typeparam name="TValue">The selected primitive value type.</typeparam>
    /// <param name="writer">The writer at the uncommitted outer length prefix.</param>
    /// <param name="dictionary">The concrete dictionary whose pairs occupy the member.</param>
    /// <returns>Whether the complete framed member was written.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryWriteVersionDenseRawDictionary<TValue>(scoped ref LuminPackWriter writer, Dictionary<int, TValue>? dictionary)
        where TValue : unmanaged
    {
        if (Unsafe.SizeOf<IntPtr>() != 8 || (typeof(TValue) != typeof(byte) && typeof(TValue) != typeof(double) && typeof(TValue) != typeof(long)) ||
            dictionary is null || dictionary.GetType() != typeof(Dictionary<int, TValue>))
            return false;
        int count = dictionary.Count;
        if (count == 0)
            return false;

        long bytes = 2 * sizeof(int) + (long)count * (sizeof(int) + Unsafe.SizeOf<TValue>());
        Span<byte> window = writer.Buffer;
        ref byte destination = ref writer.CurrentReference;
        nint position = Unsafe.ByteOffset(ref MemoryMarshal.GetReference(window), ref destination);
        if ((nuint)position > (uint)window.Length || bytes > writer.RecordRoom() ||
            !TryGetDictionaryView(dictionary, out var view) || view._count != count || view._freeCount != 0 ||
            view._entries is not { } entries || count > entries.Length)
            return false;

        ref var entry = ref GetArrayReference(entries);
        ref byte source = ref Unsafe.As<DictionaryView<int, TValue>.Entry, byte>(ref entry);
        nint displacement = Unsafe.ByteOffset(ref source, ref destination);
        long sourceBytes = (long)count * Unsafe.SizeOf<DictionaryView<int, TValue>.Entry>();
        if (displacement > -bytes && displacement < sourceBytes)
            return false;

        int version = view._version;
        // The existing owner commits only the outer reservation if collection mutation throws.
        writer.CompleteRun(sizeof(int));
        ref byte collection = ref Unsafe.Add(ref destination, sizeof(int));
        ref byte payload = ref Unsafe.Add(ref collection, sizeof(int));
        int copied = CopyVersionDensePairPrefix(ref payload, ref entry, count);
        CopyDenseRawPairEntries(ref Unsafe.Add(ref payload, (nint)(uint)copied * (sizeof(int) + Unsafe.SizeOf<TValue>())),
            ref Unsafe.Add(ref entry, (nint)(uint)copied), count - copied);
        if (view._version != version || view._count != count || view._freeCount != 0 || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();

        int payloadLength = (int)bytes - sizeof(int);
        LuminPackWriter.Write(ref collection, count);
        LuminPackWriter.Write(ref destination, LuminPackEndian.LittleEndian(unchecked((uint)payloadLength)));
        writer.CompleteRun(payloadLength);
        return true;
    }

    /// <summary>Writes the packed pairs of an exact dictionary if the complete dense payload fits the current output window.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The writer positioned after the collection header.</param>
    /// <param name="dictionary">The exact framework dictionary selected by the caller.</param>
    /// <param name="count">The number of pairs written when the dense path succeeds.</param>
    /// <returns>Whether the bounded dense path wrote the payload.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteBoundedDenseRawPairs<TKey, TValue>(ref LuminPackWriter writer,
        Dictionary<TKey, TValue> dictionary, out int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        count = dictionary.Count;
        return Unsafe.SizeOf<IntPtr>() == 8 && count >= 16 && TryWriteDenseRawPairPayload(ref writer, dictionary, count);
    }

    /// <summary>Validates the complete raw payload and copies it without a capacity operation inside the traversal.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="writer">The writer positioned after the collection header.</param>
    /// <param name="dictionary">The exact framework dictionary selected by the caller.</param>
    /// <param name="count">The captured count of dictionary pairs.</param>
    /// <returns>Whether the whole dense payload fit and was written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWriteDenseRawPairPayload<TKey, TValue>(ref LuminPackWriter writer,
        Dictionary<TKey, TValue> dictionary, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        long bytes = (long)count * (Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>());
        if (bytes > writer.RecordRoom() ||
            !TryGetDictionaryView(dictionary, out var view) || view._count != count || view._freeCount != 0 ||
            view._entries is not { } entries || count > entries.Length)
            return false;

        ref var entry = ref GetArrayReference(entries);
        ref byte source = ref Unsafe.As<DictionaryView<TKey, TValue>.Entry, byte>(ref entry);
        ref byte destination = ref writer.CurrentReference;
        nint displacement = Unsafe.ByteOffset(ref source, ref destination);
        long sourceBytes = (long)count * Unsafe.SizeOf<DictionaryView<TKey, TValue>.Entry>();
        if (displacement > -bytes && displacement < sourceBytes)
            return false;

        int version = view._version;
        CopyDenseRawPairEntries(ref destination, ref entry, count);
        writer.CompleteRun((int)bytes);
        if (view._version != version || view._count != count || view._freeCount != 0 || !ReferenceEquals(view._entries, entries))
            LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();
        return true;
    }

    /// <summary>Copies the raw key and value storage of a dense dictionary's first <paramref name="count"/> entries.</summary>
    /// <param name="destination">Writable room for <paramref name="count"/> packed pairs.</param>
    /// <param name="dictionary">A dictionary without removed entries, so its first entries are its live pairs in enumeration order.</param>
    /// <param name="count">The positive number of pairs.</param>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CopyDenseRawPairs<TKey, TValue>(ref byte destination, Dictionary<TKey, TValue> dictionary, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        var view = GetDictionaryView(dictionary);
        ref var entry = ref GetArrayReference(view._entries);
        CopyDenseRawPairEntries(ref destination, ref entry, count);
    }

    /// <summary>Copies packed pairs from the captured first entry of the proven dense range.</summary>
    /// <typeparam name="TKey">The raw key type.</typeparam>
    /// <typeparam name="TValue">The raw value type.</typeparam>
    /// <param name="destination">The already reserved packed output.</param>
    /// <param name="entry">The first entry of the captured dense array.</param>
    /// <param name="count">The number of complete live entries in that array.</param>
    private static void CopyDenseRawPairEntries<TKey, TValue>(ref byte destination,
        ref DictionaryView<TKey, TValue>.Entry entry, int count)
        where TKey : unmanaged where TValue : unmanaged
    {
        int pair = Unsafe.SizeOf<TKey>() + Unsafe.SizeOf<TValue>();
        if (Unsafe.SizeOf<IntPtr>() == 8 && pair == 8 && AdjacentPair<TKey, TValue>.Value)
        {
            // Only the proven upper-half layout can use the same kernel on all targets.
            if (Unsafe.SizeOf<DictionaryView<TKey, TValue>.Entry>() == 16 && AdjacentPair<TKey, TValue>.UpperHalf)
            {
                ref ulong entries = ref Unsafe.As<DictionaryView<TKey, TValue>.Entry, ulong>(ref entry);
#if NETSTANDARD2_1
                if (LuminPackBurst.TryTransferCollection(ref Unsafe.As<ulong, byte>(ref entries), ref destination, count, 0))
                    return;
#endif
                CopyPackedDensePairLanes(ref entries, ref Unsafe.As<byte, ulong>(ref destination), count);
                return;
            }
            for (int i = 0; i < count; i++)
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, (nint)i * 8),
                    Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<TKey, byte>(ref Unsafe.Add(ref entry, (nint)i).Key)));
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                ref var current = ref Unsafe.Add(ref entry, (nint)i);
                ref byte target = ref Unsafe.Add(ref destination, (nint)i * pair);
                LuminPackWriter.Write(ref target, in current.Key);
                LuminPackWriter.Write(ref Unsafe.Add(ref target, unchecked((nint)(uint)(Unsafe.SizeOf<TKey>()))), in current.Value);
            }
        }
    }

    /// <summary>Whether an entry stores its value directly after its key.</summary>
    private static class AdjacentPair<TKey, TValue>
    {
        internal static readonly bool Value = Measure();

        /// <summary>Whether the pair occupies the upper eight bytes of a sixteen-byte entry.</summary>
        internal static readonly bool UpperHalf = MeasureUpperHalf();

        /// <summary>Measures the adjacency of the entry's key and value.</summary>
        /// <returns>Whether the condition holds.</returns>
        private static bool Measure()
        {
            DictionaryView<TKey, TValue>.Entry entry = default;
            return Unsafe.ByteOffset(ref Unsafe.As<TKey, byte>(ref entry.Key), ref Unsafe.As<TValue, byte>(ref entry.Value)) == (nint)Unsafe.SizeOf<TKey>();
        }

        /// <summary>Measures whether the pair occupies the entry's upper half.</summary>
        /// <returns>Whether the condition holds.</returns>
        private static bool MeasureUpperHalf()
        {
            DictionaryView<TKey, TValue>.Entry entry = default;
            return Unsafe.ByteOffset(ref Unsafe.As<DictionaryView<TKey, TValue>.Entry, byte>(ref entry), ref Unsafe.As<TKey, byte>(ref entry.Key)) == (nint)8;
        }
    }

    /// <summary>Gets the occupied entry range through the current runtime's HashSet storage layout.</summary>
    /// <param name="view">The existing storage view, including sparse entry slots.</param>
    /// <typeparam name="T">The set element type.</typeparam>
    /// <returns>The number of occupied or free entry slots to inspect, not the public live count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetHashSetEntryCount<T>(HashSetView<T> view) => view._count;

    /// <summary>Obtains the non null pinnable reference for the supplied input.</summary>
    /// <param name="span">The buffer used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T GetNonNullPinnableReference<T>(Span<T> span)
    {
        return ref span.Length == 0
            ? ref Unsafe.AddByteOffset(ref Unsafe.NullRef<T>(), (nint)1)
            : ref Unsafe.AsRef(in span.GetPinnableReference());
    }

    /// <summary>Obtains the non null pinnable reference for the supplied input.</summary>
    /// <param name="span">The buffer used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T GetNonNullPinnableReference<T>(ReadOnlySpan<T> span)
    {
        return ref span.Length == 0
            ? ref Unsafe.AddByteOffset(ref Unsafe.NullRef<T>(), (nint)1)
            : ref Unsafe.AsRef(in span.GetPinnableReference());
    }

    /// <summary>Gets the numeric address of a reference without an unsafe context.</summary>
    /// <param name="reference">The reference whose current address is sampled. Keep the storage stationary when retaining the address.</param>
    /// <typeparam name="T">The referenced type.</typeparam>
    /// <returns>The address, which stays meaningful only while the storage cannot move.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static nint AddressOf<T>(ref T reference) => Unsafe.ByteOffset(ref Unsafe.NullRef<T>(), ref reference);

    /// <summary>Reinterprets an address produced by <see cref="AddressOf{T}"/> as a reference.</summary>
    /// <param name="address">The nonzero address of live stationary storage.</param>
    /// <typeparam name="T">The referenced type.</typeparam>
    /// <returns>A reference to the storage at <paramref name="address"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref T RefAt<T>(nint address) => ref Unsafe.AddByteOffset(ref Unsafe.NullRef<T>(), address);

    /// <summary>
    /// Reinterprets the span as bytes.
    /// </summary>
    /// <param name="span"></param>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<byte> AsRawBytes<T>(this Span<T> span) where T : unmanaged
    {
        return MemoryMarshal.AsBytes(span);
    }

    /// <summary>
    /// Reinterprets memory through the supplied generic types.
    /// </summary>
    /// <param name="span">The buffer used by this operation.</param>
    /// <typeparam name="TIn">The type represented by <c>TIn</c>.</typeparam>
    /// <typeparam name="TOut">The type represented by <c>TOut</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<TOut> ReinterpretCast<TIn, TOut>(this Span<TIn> span)
        where TIn : unmanaged
        where TOut : unmanaged
    {
        return MemoryMarshal.Cast<TIn, TOut>(span);
    }

    /// <summary>
    /// Returns a reference to the underlying span storage.
    /// </summary>
    /// <param name="span">The buffer used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The first element reference, including the address of an empty span.</returns>
    /// <remarks>Validate the accessed range before dereferencing the result.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T GetUnderlyingReference<T>(this Span<T> span) where T : unmanaged
        => ref MemoryMarshal.GetReference(span);

    /// <summary>
    /// Create a span from a reference without additional safety checks.
    /// </summary>
    /// <param name="data">The metadata describing the serializable type.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T> CreateSpanFromRef<T>(ref T data, int length)
    {
        return MemoryMarshal.CreateSpan(ref data, length);
    }

    /// <summary>
    /// Copies a struct's storage representation directly to a byte array.
    /// </summary>
    /// <param name="value">The value consumed or produced by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] StructureToByteArray<T>(ref T value) where T : unmanaged
    {
        byte[] result = new byte[Unsafe.SizeOf<T>()];
        CopyBlockUnaligned(ref MemoryMarshal.GetReference(result.AsSpan()), ref Unsafe.As<T, byte>(ref value), (uint)result.Length);
        return result;
    }

    /// <summary>
    /// Compares complete byte spans without pinning their storage.
    /// </summary>
    /// <param name="a">The first byte range.</param>
    /// <param name="b">The second byte range.</param>
    /// <returns>Whether the two ranges have identical lengths and bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MemoryCompare(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length)
            return false;
#if NETSTANDARD2_1
        if (a.Length >= 256 && LuminPackBurst.TryEqual(a, b, out bool equal))
            return equal;
#endif
        return CompareBytes(a, b);
    }

    /// <summary>Compares equal-length ranges using bounded vector groups or native words.</summary>
    /// <param name="a">First input.</param><param name="b">Second input of the same size.</param>
    /// <returns>Whether all bytes match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CompareBytes(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        ref byte left = ref MemoryMarshal.GetReference(a);
        ref byte right = ref MemoryMarshal.GetReference(b);
        int i = 0;
#if NET8_0_OR_GREATER
        if (AdvSimd.Arm64.IsSupported && a.Length >= 16)
        {
            if (a.Length > 128)
                return EqualBlocks(ref left, ref right, (nuint)a.Length);
            // The first and last windows together cover every byte, including an unaligned tail.
            if (a.Length <= 32)
            {
                nuint end = (nuint)(a.Length - 16);
                var head = Vector128.LoadUnsafe(ref left) ^ Vector128.LoadUnsafe(ref right);
                var tail = Vector128.LoadUnsafe(ref left, end) ^ Vector128.LoadUnsafe(ref right, end);
                return (head | tail) == Vector128<byte>.Zero;
            }
            // A 256-bit operation splits into two NEON vectors on ARM64.
            nuint last = (nuint)(a.Length - 32);
            var a0 = Vector256.LoadUnsafe(ref left) ^ Vector256.LoadUnsafe(ref right);
            var b0 = Vector256.LoadUnsafe(ref left, last) ^ Vector256.LoadUnsafe(ref right, last);
            if (a.Length <= 64)
                return BothHalvesZero(a0 | b0);
            var a1 = Vector256.LoadUnsafe(ref left, 32) ^ Vector256.LoadUnsafe(ref right, 32);
            var b1 = Vector256.LoadUnsafe(ref left, last - 32) ^ Vector256.LoadUnsafe(ref right, last - 32);
            return BothHalvesZero((a0 | b0) | (a1 | b1));
        }
        if (a.Length >= 256 && Vector256.IsHardwareAccelerated && !Vector512.IsHardwareAccelerated)
            return EqualBlocks(ref left, ref right, (nuint)a.Length);
        if (Vector512.IsHardwareAccelerated)
        {
            while (i <= a.Length - Vector512<byte>.Count)
            {
                if (!Vector512.EqualsAll(Vector512.LoadUnsafe(ref left, (nuint)i), Vector512.LoadUnsafe(ref right, (nuint)i)))
                    return false;
                i += Vector512<byte>.Count;
            }
        }
        if (Vector256.IsHardwareAccelerated)
        {
            while (i <= a.Length - Vector256<byte>.Count)
            {
                if (!Vector256.EqualsAll(Vector256.LoadUnsafe(ref left, (nuint)i), Vector256.LoadUnsafe(ref right, (nuint)i)))
                    return false;
                i += Vector256<byte>.Count;
            }
        }
        if (Vector128.IsHardwareAccelerated)
        {
            while (i <= a.Length - Vector128<byte>.Count)
            {
                if (!Vector128.EqualsAll(Vector128.LoadUnsafe(ref left, (nuint)i), Vector128.LoadUnsafe(ref right, (nuint)i)))
                    return false;
                i += Vector128<byte>.Count;
            }
        }
#endif
        while (i <= a.Length - Unsafe.SizeOf<IntPtr>())
        {
            if (Unsafe.ReadUnaligned<nuint>(ref Unsafe.Add(ref left, i)) !=
                Unsafe.ReadUnaligned<nuint>(ref Unsafe.Add(ref right, i)))
                return false;
            i += Unsafe.SizeOf<IntPtr>();
        }
        while (i < a.Length)
        {
            if (Unsafe.Add(ref left, i) != Unsafe.Add(ref right, i))
                return false;
            i++;
        }
        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Compares bounded 128-byte groups, including an overlapping final group for an incomplete tail.</summary>
    /// <param name="a">The first input.</param>
    /// <param name="b">The second input.</param>
    /// <param name="length">The shared validated byte count, greater than 128.</param>
    /// <returns>Whether every byte matches.</returns>
    private static bool EqualBlocks(ref byte a, ref byte b, nuint length)
    {
        if (Unsafe.AreSame(ref a, ref b))
            return true;
        nuint last = length - 128;
        if (AdvSimd.Arm64.IsSupported && length <= 512)
        {
            // Accumulate complete groups before a single reduction. The final 64 bytes
            // may overlap the preceding group. No load can cross either end of the span.
            var bits = Difference128(ref a, ref b, 0);
            nuint at = 128;
            while (at < last)
            {
                bits |= Difference128(ref a, ref b, at);
                at += 128;
            }
            if (length - at > 64)
                bits |= Difference64(ref a, ref b, at);
            return BothHalvesZero(bits | Difference64(ref a, ref b, length - 64));
        }

        nuint i = 0;
        do
        {
            if (!EqualBlock(ref a, ref b, i))
                return false;
            i += 128;
        } while (i < last);
        return EqualBlock(ref a, ref b, last);
    }

    /// <summary>Combines the differences from two complete 32-byte windows.</summary>
    /// <param name="a">First range.</param><param name="b">Second range.</param>
    /// <param name="offset">Start of the validated group in both ranges.</param>
    /// <returns>Zero if and only if every corresponding byte matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> Difference64(ref byte a, ref byte b, nuint offset)
    {
        var lo = Vector256.LoadUnsafe(ref a, offset) ^ Vector256.LoadUnsafe(ref b, offset);
        var hi = Vector256.LoadUnsafe(ref a, offset + 32) ^ Vector256.LoadUnsafe(ref b, offset + 32);
        return lo | hi;
    }

    /// <summary>Combines the differences across a complete 128-byte group.</summary>
    /// <param name="a">First range.</param><param name="b">Second range.</param>
    /// <param name="offset">Start of the validated group in both ranges.</param>
    /// <returns>Zero if and only if every corresponding byte matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> Difference128(ref byte a, ref byte b, nuint offset) =>
        Difference64(ref a, ref b, offset) | Difference64(ref a, ref b, offset + 64);

    /// <summary>Folds the two NEON vectors before the horizontal zero test.</summary>
    /// <param name="bits">Accumulated differences.</param>
    /// <returns>Whether every bit is zero.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool BothHalvesZero(Vector256<byte> bits) =>
        (bits.GetLower() | bits.GetUpper()) == Vector128<byte>.Zero;

    /// <summary>Compares one complete group with a single combined equality test.</summary>
    /// <param name="a">The first input.</param>
    /// <param name="b">The second input.</param>
    /// <param name="i">The start of this group in both inputs.</param>
    /// <returns>Whether the group matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool EqualBlock(ref byte a, ref byte b, nuint i)
    {
        var bits = Difference128(ref a, ref b, i);
        return AdvSimd.Arm64.IsSupported ? BothHalvesZero(bits) : bits == Vector256<byte>.Zero;
    }
#endif

    /// <summary>Creates span from the supplied input.</summary>
    /// <param name="reference">The reference used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Span<T> CreateSpan<T>(scoped ref T reference, int length)
    {
        return MemoryMarshal.CreateSpan(ref reference, length);
    }

    /// <summary>Creates read only span from the supplied input.</summary>
    /// <param name="reference">The reference used by this operation.</param>
    /// <param name="length">The number of bytes or elements to process.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<T> CreateReadOnlySpan<T>(scoped ref T reference, int length)
    {
        return MemoryMarshal.CreateReadOnlySpan(ref reference, length);
    }

    /// <summary>Performs the as step for the current operation.</summary>
    /// <param name="form">The form used by this operation.</param>
    /// <typeparam name="TForm">The type represented by <c>TForm</c>.</typeparam>
    /// <typeparam name="TTo">The type represented by <c>TTo</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref TTo As<TForm, TTo>(ref TForm form)
    {
        return ref Unsafe.As<TForm, TTo>(ref form);
    }

#if NET8_0_OR_GREATER
    /// <summary>Gets the existing storage address for generated layout views in older C# consumers.</summary>
    /// <typeparam name="T">The type of the addressed value.</typeparam>
    /// <param name="value">The value whose storage is addressed.</param>
    /// <returns>A managed reference to the value's storage.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T AsRef<T>(scoped in T value) => ref Unsafe.AsRef(in value);

    /// <summary>Gets the existing nullable payload address for generated layouts in older C# consumers.</summary>
    /// <typeparam name="T">The nullable value's payload type.</typeparam>
    /// <param name="value">The nullable storage.</param>
    /// <returns>A read-only managed reference to the nullable payload.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly T GetNullableValueRef<T>(in T? value) where T : struct => ref Nullable.GetValueRefOrDefaultRef(in value);
#endif

    /// <summary>Performs the as memory step for the current operation.</summary>
    /// <param name="memory">The memory used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Memory<T> AsMemory<T>(ReadOnlyMemory<T> memory)
    {
        return Unsafe.As<ReadOnlyMemory<T>, Memory<T>>(ref memory);
    }

    /// <summary>Obtains the not null array reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T GetNotNullArrayReference<T>(T[] array)
    {
#if NET8_0_OR_GREATER
        return ref MemoryMarshal.GetArrayDataReference(array);
#else
        return ref DangerousGetArrayDataReference(array!);
#endif
    }

    /// <summary>Obtains the not null array reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte GetNotNullArrayReference<T>(Array array)
    {
#if NET8_0_OR_GREATER
        return ref MemoryMarshal.GetArrayDataReference(array);
#else
        return ref DangerousGetArrayDataReference<T>(array!);
#endif
    }

    /// <summary>Obtains the array reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T GetArrayReference<T>(T[]? array)
    {
        if (array is null)
            return ref Unsafe.NullRef<T>();

#if NET8_0_OR_GREATER
        return ref MemoryMarshal.GetArrayDataReference(array);
#else
        return ref DangerousGetArrayDataReference(array!);
#endif

    }

    /// <summary>Obtains the array reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte GetArrayReference<T>(Array? array)
    {
        if (array is null)
            return ref Unsafe.NullRef<byte>();

#if NET8_0_OR_GREATER
        return ref MemoryMarshal.GetArrayDataReference(array);
#else
        return ref DangerousGetArrayDataReference<T>(array!);
#endif
    }

    /// <summary>Obtains the array data reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte GetArrayDataReference<T>(T[] array)
    {
        ref var elementRef = ref GetArrayReference(array);
        return ref Unsafe.As<T, byte>(ref elementRef);
    }

    /// <summary>Obtains the array data reference for the supplied input.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte GetArrayDataReference<T>(Array array)
    {
        ref var elementRef = ref GetArrayReference<T>(array);
        return ref elementRef;
    }

    /// <summary>Obtains the reference for the supplied input.</summary>
    /// <param name="value">The value consumed or produced by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte GetReference<T>(ref T value)
    {
        return ref Unsafe.As<T, byte>(ref value);
    }

    /// <summary>Performs the dangerous get array data reference step for the current operation.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T DangerousGetArrayDataReference<T>(T[] array)
    {
#if NETSTANDARD2_1
        // Use the runtime's own array header; null yields a null reference without a separate validation load.
        return ref MemoryMarshal.GetReference(new ReadOnlySpan<T>(array));
#else
        return ref GetArrayReference(array);
#endif
    }

    /// <summary>Performs the dangerous get array data reference step for the current operation.</summary>
    /// <param name="array">The array used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref byte DangerousGetArrayDataReference<T>(Array array)
    {
#if NETSTANDARD2_1
        ref var src = ref Unsafe.As<T, byte>(ref Unsafe.As<byte, T>(ref Unsafe.As<LuminRawArrayData>(array).Data));
        return ref Unsafe.Add(ref src, unchecked((nint)(uint)(Unsafe.SizeOf<UIntPtr>())));
#else
        return ref GetArrayReference<T>(array);
#endif
    }


    /// <summary>Calculates the serialized size contribution of string byte count.</summary>
    /// <param name="s">The s used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CalculateStringByteCount(string s)
    {
        return s.Length > 5 ? Encoding.UTF8.GetByteCount(s) : CountReplacingUtf8Bytes(s);
    }

    /// <summary>Counts UTF-8 bytes with one replacement for each isolated surrogate, without a fallback buffer.</summary>
    /// <param name="s">The complete string.</param>
    /// <returns>The byte count including replacement characters.</returns>
    internal static int CountReplacingUtf8Bytes(string s)
    {
        // Every code unit contributes its first byte; only non-ASCII units update the extra count.
        int total = s.Length;
        for (int index = 0; index < s.Length; index++)
        {
            char c = s[index];
            if (c <= 0x7F)
                continue;
            if (c <= 0x7FF)
                total = checked(total + 1);
            else
            {
                total = checked(total + 2);
                // The low surrogate's first byte is already counted, so a valid pair needs no second update.
                if (char.IsHighSurrogate(c) && index + 1 < s.Length && char.IsLowSurrogate(s[index + 1]))
                    index++;
            }
        }
        return total;
    }

    /// <summary>Performs the allocate uninitialized object step for the current operation.</summary>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T AllocateUninitializedObject<T>()
    {
        return (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }

    // Zeroed-array thresholds, measured by LuminPack's own CI 57 allocation probes (.NET 10 FullOpts, four reported
    // processors). Each call allocated a byte array and overwrote every byte, as the callers of this helper do; values are
    // uninitialized-allocation time / zeroed-allocation time, median of nine rounds, ranges over the hosts of a class.
    //
    // Round 5 (run 44216361325; 30 sizes from 1 KiB to 4 MiB), Server GC:
    //   processor                    4 KiB      5 KiB      6 KiB      8 KiB      12 KiB     16 KiB
    //   Zen 5 (EPYC 9V45, 4 hosts)   0.91-1.03  0.83-0.97  0.83-0.92  0.85-0.89  0.81-0.90  0.76-0.88
    //   Zen 4 (EPYC 9V74)            1.01       1.00       0.95       0.91       0.92       0.96
    //   Zen 3 (EPYC 7763, 4 hosts)   0.97-1.03  0.93-0.95  0.86-0.91  0.88-0.89  0.84-0.90  0.85-0.88
    //   Coffee Lake (i7-8700B)       1.04       0.98       0.92       0.89       0.86       0.87
    //   Neoverse N2 (2 hosts)        1.04-1.08  0.97-0.98  0.90-0.94  0.90       0.85-0.86  0.84-0.87
    //   Cobalt 100                   1.04       0.96       0.95       0.92       0.92       0.90
    //   Apple M1                     0.92       0.87       1.02       0.98       0.81       0.89
    // Workstation GC crossed over at the same size (5 KiB: 0.80 to 1.03; 8 KiB: 0.73 to 0.91, Apple M1 1.05). From 2 KiB
    // through 4 KiB the uninitialized request leaves the runtime's inline allocation path and was slower on almost every
    // host (2 KiB: 1.15 to 1.61), so arrays below 5 KiB are zeroed.
    //
    // Intel servers cross over later. Round 4 (run 44205342061) on the Xeon 6975P-C: 1.28 at 4 KiB, 1.11 at 8 KiB, 1.03 at
    // 16 KiB and 0.79 at 32 KiB; a local i7-13650HX took 1.03 at 8 KiB and 0.95 at 16 KiB. Intel processors therefore zero
    // below 16 KiB; the Coffee Lake client (0.86 to 0.89 from 8 to 16 KiB) is the cost of that choice.
    //
    // End to end (matrix raw-collection rows, round 5): zeroing only below 2 KiB slowed most 4 KiB write rows (up to 1.12),
    // and zeroing below 32 KiB slowed every 16 KiB write row (1.07 to 1.24), bracketing both thresholds.

    /// <summary>Allocates an array that the caller overwrites completely before exposing it.</summary>
    /// <param name="length">The number of elements.</param>
    /// <typeparam name="T">The element type.</typeparam>
    /// <returns>A zeroed array below the processor's threshold (16 KiB on Intel, otherwise 5 KiB), otherwise an array whose
    /// reference-free contents may be uninitialized.</returns>
    /// <remarks>The thresholds come from the measurements above.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T[] AllocateUninitializedArray<T>(int length)
    {
#if NET8_0_OR_GREATER
        // A negative length fails the comparison and reaches the runtime, which rejects it exactly as before.
        if ((ulong)(uint)length * (ulong)Unsafe.SizeOf<T>() < MemoryProfile.ZeroedArrayLimit)
            return new T[length];
        return GC.AllocateUninitializedArray<T>(length);
#else
        return new T[length];
#endif
    }

    /// <summary>
    /// Encodes the string as UTF-8 into the destination span.
    /// </summary>
    /// <param name="source">The input string.</param>
    /// <param name="destination">The destination span.</param>
    /// <returns>The number of bytes written, or -1 if the destination is too small.</returns>
    public static int GetBytes(ReadOnlySpan<char> source, Span<byte> destination)
        => EncodeCore(source, destination);

    /// <summary>Encodes UTF-8 while preserving completed prefixes and legacy replacement boundaries.</summary>
    /// <param name="source">The complete input characters.</param>
    /// <param name="destination">The writable output range.</param>
    /// <returns>The completed byte count, or minus one for insufficient capacity.</returns>
    /// <remarks>Every store is covered by a preceding remaining-capacity check, so the references stay inside both spans.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int EncodeCore(ReadOnlySpan<char> source, Span<byte> destination)
    {
        ref char src = ref MemoryMarshal.GetReference(source);
        ref byte dst = ref MemoryMarshal.GetReference(destination);
        nint inputLength = source.Length, outputLength = destination.Length;
        nint input = 0, output = 0;

        // ASCII prefix.
        while (input < inputLength && output < outputLength)
        {
            char ascii = Unsafe.Add(ref src, input);
            if (ascii > 0x7F)
                break;
            Unsafe.Add(ref dst, output++) = (byte)ascii;
            input++;
        }

        while (input < inputLength)
        {
            if (output >= outputLength)
                return -1;
            uint c = Unsafe.Add(ref src, input++);
            if (c <= 0x7F)
            {
                Unsafe.Add(ref dst, output++) = (byte)c;
                continue;
            }
            if (c <= 0x7FF)
            {
                if (outputLength - output < 2)
                    return -1;
                Unsafe.Add(ref dst, output) = (byte)(0xC0 | (c >> 6));
                Unsafe.Add(ref dst, output + 1) = (byte)(0x80 | (c & 0x3F));
                output += 2;
                continue;
            }
            if (char.IsHighSurrogate((char)c))
            {
                if (input >= inputLength || outputLength - output < 4)
                    return WriteReplacementChar(ref dst, output, outputLength);
                uint low = Unsafe.Add(ref src, input++);
                if (!char.IsLowSurrogate((char)low))
                    return WriteReplacementChar(ref dst, output, outputLength);
                uint codePoint = ((c - 0xD800U) << 10) + (low - 0xDC00U) + 0x10000U;
                Unsafe.Add(ref dst, output) = (byte)(0xF0 | (codePoint >> 18));
                Unsafe.Add(ref dst, output + 1) = (byte)(0x80 | ((codePoint >> 12) & 0x3F));
                Unsafe.Add(ref dst, output + 2) = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                Unsafe.Add(ref dst, output + 3) = (byte)(0x80 | (codePoint & 0x3F));
                output += 4;
                continue;
            }
            if (outputLength - output < 3)
                return -1;
            Unsafe.Add(ref dst, output) = (byte)(0xE0 | (c >> 12));
            Unsafe.Add(ref dst, output + 1) = (byte)(0x80 | ((c >> 6) & 0x3F));
            Unsafe.Add(ref dst, output + 2) = (byte)(0x80 | (c & 0x3F));
            output += 3;
        }
        return (int)output;
    }

    /// <summary>Writes the legacy replacement sequence within the complete validated output range.</summary>
    /// <param name="destination">The first byte of the writable output range.</param>
    /// <param name="offset">The prefix already written.</param>
    /// <param name="length">The complete output length.</param>
    /// <returns>The completed byte count, or minus one for insufficient capacity.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteReplacementChar(ref byte destination, nint offset, nint length)
    {
        if (length - offset < 3)
            return -1;
        Unsafe.Add(ref destination, offset) = 0xEF;
        Unsafe.Add(ref destination, offset + 1) = 0xBF;
        Unsafe.Add(ref destination, offset + 2) = 0xBD;
        return (int)(offset + 3);
    }

    /// <summary>Obtains the method table for the supplied input.</summary>
    /// <param name="obj">The obj used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntPtr GetMethodTable(object obj)
    {
#if NET8_0_OR_GREATER
        return Unsafe.Add(ref Unsafe.As<byte, IntPtr>(ref Unsafe.As<RawData>(obj).Data), -1);
#else
        return GetMethodTable(obj.GetType());
#endif
    }

    /// <summary>Obtains the method table for the supplied input.</summary>
    /// <param name="obj">The obj used by this operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntPtr GetMethodTable<T>(T obj) where T : class
    {
#if NET8_0_OR_GREATER
        return Unsafe.Add(ref Unsafe.As<byte, IntPtr>(ref Unsafe.As<RawData>(obj).Data), -1);
#else
        return GetMethodTable(obj.GetType());
#endif

    }

    /// <summary>Obtains the method table for the supplied input.</summary>
    /// <param name="type">The type or symbol to analyze.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntPtr GetMethodTable(Type type)
    {
        return type.TypeHandle.Value;
    }

    /// <summary>Performs the align of step for the current operation.</summary>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static nuint AlignOf<T>() where T : unmanaged => (nuint)Unsafe.SizeOf<AlignHelper<T>>() - (nuint)Unsafe.SizeOf<T>();

    /// <summary>Provides raw data functionality.</summary>
    private sealed class RawData
    {
        /// <summary>Stores the data.</summary>
        public byte Data;
    }

    /// <summary>Provides method table functionality.</summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct MethodTable
    {
        /// <summary>Stores the component size.</summary>
        [FieldOffset(0)]
        public ushort ComponentSize;
        /// <summary>Stores the flags.</summary>
        [FieldOffset(0)]
        public uint Flags;
        /// <summary>Stores the base size.</summary>
        [FieldOffset(4)]
        public uint BaseSize;
        /// <summary>Stores the interface count.</summary>
        [FieldOffset(14)]
        public ushort InterfaceCount;
        /// <summary>Stores the parent method table.</summary>
        [FieldOffset(16 /*0x10*/)]
        public nint ParentMethodTable;
        /// <summary>Stores the auxiliary data.</summary>
        [FieldOffset(32 /*0x20*/)]
        public nint AuxiliaryData;
        /// <summary>Stores the element type.</summary>
        [FieldOffset(48 /*0x30*/)]
        public nint ElementType;
        /// <summary>Stores the interface map.</summary>
        [FieldOffset(56)]
        public nint InterfaceMap;

        /// <summary>Gets the has component size.</summary>
        public bool HasComponentSize => (this.Flags & 2147483648U /*0x80000000*/) > 0U;

        /// <summary>Gets the contains gc pointers.</summary>
        public bool ContainsGCPointers => (this.Flags & 16777216U /*0x01000000*/) > 0U;

        /// <summary>Gets the non trivial interface cast.</summary>
        public bool NonTrivialInterfaceCast => (this.Flags & 1347158016U /*0x504C0000*/) > 0U;

        /// <summary>Gets the has type equivalence.</summary>
        public bool HasTypeEquivalence => (this.Flags & 33554432U /*0x02000000*/) > 0U;

        /// <summary>Gets the has finalizer.</summary>
        public bool HasFinalizer => (this.Flags & 1048576U /*0x100000*/) > 0U;

        /// <summary>Gets the has default constructor.</summary>
        public bool HasDefaultConstructor
        {
            get => ((int)this.Flags & -2147483136 /*0x80000200*/) == 512 /*0x0200*/;
        }

        /// <summary>Gets the is multi dimensional array.</summary>
        public bool IsMultiDimensionalArray
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => this.BaseSize > (uint)(3 * 8);
        }

        /// <summary>Gets the multi dimensional array rank.</summary>
        public int MultiDimensionalArrayRank
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return (int)((this.BaseSize - (uint)(3 * 8)) / 8U);
            }
        }

        /// <summary>Gets the is interface.</summary>
        public bool IsInterface => ((int)this.Flags & 983040 /*0x0F0000*/) == 786432 /*0x0C0000*/;

        /// <summary>Gets the is value type.</summary>
        public bool IsValueType => ((int)this.Flags & 786432 /*0x0C0000*/) == 262144 /*0x040000*/;

        /// <summary>Gets the is nullable.</summary>
        public bool IsNullable => ((int)this.Flags & 983040 /*0x0F0000*/) == 327680 /*0x050000*/;

        /// <summary>Gets the is by ref like.</summary>
        public bool IsByRefLike => ((int)this.Flags & -2147479552 /*0x80001000*/) == 4096 /*0x1000*/;

        /// <summary>Gets the is primitive.</summary>
        public bool IsPrimitive
        {
            get
            {
                bool isPrimitive;
                switch (this.Flags & 983040U /*0x0F0000*/)
                {
                    case 393216 /*0x060000*/:
                    case 458752 /*0x070000*/:
                        isPrimitive = true;
                        break;
                    default:
                        isPrimitive = false;
                        break;
                }
                return isPrimitive;
            }
        }

        /// <summary>Gets the is true primitive.</summary>
        public bool IsTruePrimitive => ((int)this.Flags & 983040 /*0x0F0000*/) == 458752 /*0x070000*/;

        /// <summary>Gets the has instantiation.</summary>
        public bool HasInstantiation
        {
            get => ((int)this.Flags & int.MinValue) == 0 && (this.Flags & 48U /*0x30*/) > 0U;
        }

        /// <summary>Gets the is generic type definition.</summary>
        public bool IsGenericTypeDefinition
        {
            get => ((int)this.Flags & -2147483600 /*0x80000030*/) == 48 /*0x30*/;
        }

        /// <summary>Gets the is constructed generic type.</summary>
        public bool IsConstructedGenericType
        {
            get
            {
                uint num = this.Flags & 2147483696U /*0x80000030*/;
                return num == 16U /*0x10*/ || num == 32U /*0x20*/;
            }
        }

        /// <summary>Gets the contains generic variables.</summary>
        public bool ContainsGenericVariables => (this.Flags & 536870912U /*0x20000000*/) > 0U;

        /// <summary>Performs the p invoke step for the current operation.</summary>
        /// <param name="__pMTa_native">The p m ta native used by this operation.</param>
        /// <param name="__pMTb_native">The p m tb native used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [DllImport("QCall", EntryPoint = "MethodTable_AreTypesEquivalent")]
        public static extern int __PInvoke(ref MethodTable __pMTa_native, ref MethodTable __pMTb_native);

        /// <summary>Obtains the num instance field bytes for the supplied input.</summary>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.InternalCall)]
        public extern uint GetNumInstanceFieldBytes();

    }

    /// <summary>Performs the round up to power of2 step for the current operation.</summary>
    /// <param name="value">The value consumed or produced by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint RoundUpToPowerOf2(uint value)
    {
        if (value == 0)
            return 1;
        value--;
        value |= value >> 1;
        value |= value >> 2;
        value |= value >> 4;
        value |= value >> 8;
        value |= value >> 16;
        return value + 1;
    }

    /// <summary>Computes the reciprocal multiplier used by the fast remainder calculation.</summary>
    /// <param name="divisor">The divisor used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong GetFastModMultiplier(uint divisor)
    {
        return ulong.MaxValue / divisor + 1;
    }

    /// <summary>Calculates the remainder using the precomputed reciprocal multiplier.</summary>
    /// <param name="value">The value consumed or produced by this operation.</param>
    /// <param name="divisor">The divisor used by this operation.</param>
    /// <param name="multiplier">The multiplier used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint FastMod(uint value, uint divisor, ulong multiplier)
    {
#if NET8_0_OR_GREATER
        // The upper half of the unsigned product directly recovers the remainder from
        // the low half of the reciprocal product. ARM64 has a dedicated UMULH instruction.
        if (System.Runtime.Intrinsics.Arm.ArmBase.Arm64.IsSupported)
            return (uint)Math.BigMul(unchecked(multiplier * value), (ulong)divisor, out _);
#endif
        // Equivalent to value % divisor.
        // The divisor is invariant throughout Rebuild, so compute the multiplier once.
        return (uint)(((((multiplier * value) >> 32) + 1) * divisor) >> 32);
    }

    /// <summary>Obtains the bucket index for the supplied input.</summary>
    /// <param name="hashCode">The hash code used by this operation.</param>
    /// <param name="bucketCount">The bucket count used by this operation.</param>
    /// <param name="fastModMultiplier">The fast mod multiplier used by this operation.</param>
    /// <returns>The result of the operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetBucketIndex(
        uint hashCode,
        uint bucketCount,
        ulong fastModMultiplier)
    {
        // A hash already inside the bucket range is its own remainder.
        if (hashCode < bucketCount)
            return hashCode;

        // Unsafe.SizeOf<IntPtr>() is a platform constant for JIT and AOT compilation,
        // The JIT normally folds this condition outside the loop.
        if (Unsafe.SizeOf<IntPtr>() == 8)
            return FastMod(hashCode, bucketCount, fastModMultiplier);

        return hashCode % bucketCount;
    }

    /// <summary>
    /// Rebuilds Dictionary buckets and count after deserialization writes directly to entries.
    /// Bypasses Dictionary.Add hashing, duplicate-key checks, and capacity growth.
    /// Only valid after input validation has established that no duplicate keys exist.
    /// </summary>
    /// <param name="view">The view used by this operation.</param>
    /// <param name="count">The number of entries involved in the operation.</param>
    /// <typeparam name="TKey">The type represented by <c>TKey</c>.</typeparam>
    /// <typeparam name="TValue">The type represented by <c>TValue</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RebuildDictionaryBuckets<TKey, TValue>(
        DictionaryView<TKey, TValue?> view,
        int count)
        where TKey : notnull
    {
#if !NETSTANDARD2_1
        if (Unsafe.SizeOf<IntPtr>() != 8)
            LuminPackExceptionHelper.ThrowPlatformNotSupportedException(
                "Direct Dictionary bucket rebuilding requires the modern 64-bit Dictionary layout.");
#endif

        ref var entriesRef = ref GetArrayReference(view._entries);
        ref var bucketsRef = ref GetArrayReference(view._buckets);

        uint bucketCount = (uint)view._buckets.Length;

        // Use FastMod on 64-bit platforms.
        // Perform one integer division outside the loop.
#if NETSTANDARD2_1
        ulong fastModMultiplier = Unsafe.SizeOf<IntPtr>() == 8
            ? GetFastModMultiplier(bucketCount)
            : 0;
#else
        // Dictionary already computed this value when it allocated _buckets.
        ulong fastModMultiplier = view._fastModMultiplier;
#endif

        /*
         * For unmanaged keys with the default comparer, Dictionary can directly invoke
         * TKey.GetHashCode()。
         *
         * For closed unmanaged generic types:
         *
         * Dictionary<int, ...>
         * Dictionary<long, ...>
         * Dictionary<float, ...>
         * Dictionary<MyEnum, ...>
         *
         * The JIT can fold typeof(TKey).IsValueType and
         * devirtualize and inline constrained GetHashCode calls.
         *
         * This avoids IEqualityComparer<TKey>.GetHashCode interface calls in hot loops.
         */
        if (typeof(TKey).IsValueType && view._comparer is null)
        {
            for (int i = 0; i < count; i++)
            {
                ref var entry =
                    ref Unsafe.Add(
                        ref entriesRef,
                        (nint)(uint)i);

                uint hashCode =
                    unchecked((uint)entry.Key.GetHashCode());

#if NETSTANDARD2_1
                // Preserve the existing NETSTANDARD2_1 and Unity behavior.
                hashCode &= 0x7FFFFFFF;
#endif

                entry.HashCode = hashCode;

                uint bucketIndex =
                    GetBucketIndex(
                        hashCode,
                        bucketCount,
                        fastModMultiplier);

                ref int bucket =
                    ref Unsafe.Add(
                        ref bucketsRef,
                        (nint)bucketIndex);

                entry.Next = bucket - 1;
                bucket = i + 1;
            }

            view._count = count;
            return;
        }

        /*
         * Reference types and custom comparers must preserve comparer semantics.
         *
         * In particular, never bypass the configured comparer for string or other reference keys.
         */
        var comparer =
            view._comparer ??
            EqualityComparer<TKey>.Default;

        for (int i = 0; i < count; i++)
        {
            ref var entry =
                ref Unsafe.Add(
                    ref entriesRef,
                    (nint)(uint)i);

#if NETSTANDARD2_1
            uint hashCode =
                unchecked(
                    (uint)(
                        comparer.GetHashCode(entry.Key) &
                        0x7FFFFFFF));
#else
            uint hashCode =
                unchecked(
                    (uint)comparer.GetHashCode(entry.Key));
#endif

            entry.HashCode = hashCode;

            uint bucketIndex =
                GetBucketIndex(
                    hashCode,
                    bucketCount,
                    fastModMultiplier);

            ref int bucket =
                ref Unsafe.Add(
                    ref bucketsRef,
                    (nint)bucketIndex);

            entry.Next = bucket - 1;
            bucket = i + 1;
        }

        view._count = count;
    }

    /// <summary>Empties a dictionary for a sequential refill of <paramref name="count"/> entries, keeping its storage.</summary>
    /// <param name="dictionary">The default-comparer dictionary to refill.</param>
    /// <param name="count">The number of entries the caller stores next.</param>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <returns>A view whose entries have room for <paramref name="count"/> pairs and whose buckets are empty.</returns>
    /// <remarks>When the pairs hold no references, entries past the new count are never read and need no clearing, so
    /// only the buckets are reset; otherwise, or when the storage is too small, the public Clear and EnsureCapacity apply.
    /// The caller then stores the pairs and runs <see cref="TryRebuildFreshDictionaryBuckets{TKey, TValue}"/>.</remarks>
    public static DictionaryView<TKey, TValue?> PrepareDictionaryRefill<TKey, TValue>(Dictionary<TKey, TValue?> dictionary, int count)
        where TKey : notnull
    {
        var view = GetDictionaryView(dictionary);
        var entries = view._entries;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TKey>() || RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() ||
            entries is null || entries.Length < count)
        {
            dictionary.Clear();
            dictionary.EnsureCapacity(count);
            return GetDictionaryView(dictionary);
        }

        view._buckets.AsSpan().Clear();
        view._count = 0;
        view._freeList = -1;
        view._freeCount = 0;
        return view;
    }

    /// <summary>
    /// Builds the buckets of a newly allocated dictionary whose entries were populated sequentially.
    /// Returns <see langword="false"/> when the normal <see cref="Dictionary{TKey,TValue}.Add"/>
    /// path is required to preserve null-key, duplicate-key, or collision-randomization behavior.
    /// </summary>
    /// <param name="view">The view used by this operation.</param>
    /// <param name="count">The number of entries involved in the operation.</param>
    /// <typeparam name="TKey">The type represented by <c>TKey</c>.</typeparam>
    /// <typeparam name="TValue">The type represented by <c>TValue</c>.</typeparam>
    /// <returns>Whether the requested condition or operation succeeded.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryRebuildFreshDictionaryBuckets<TKey, TValue>(
        DictionaryView<TKey, TValue?> view,
        int count)
        where TKey : notnull
    {
#if !NETSTANDARD2_1
        // CoreCLR x86 omits Dictionary._fastModMultiplier. DictionaryView models
        // the modern 64-bit layout, so every field after _entries is shifted on
        // x86. Return before reading any such field; generated callers already
        // rebuild through the public Dictionary.Add path when this returns false.
        if (Unsafe.SizeOf<IntPtr>() != 8)
            return false;
#endif

        ref var entriesRef = ref GetArrayReference(view._entries);
        ref var bucketsRef = ref GetArrayReference(view._buckets);
        uint bucketCount = (uint)view._buckets.Length;
#if NETSTANDARD2_1
        ulong fastModMultiplier = Unsafe.SizeOf<IntPtr>() == 8
            ? GetFastModMultiplier(bucketCount)
            : 0;
#else
        // Dictionary already computed this value when it allocated _buckets.
        ulong fastModMultiplier = view._fastModMultiplier;
#endif

        // Generated callers construct the dictionary with the default comparer.
        // Value-type keys can therefore use their constrained hash/equality path even
        // on runtimes that materialize EqualityComparer<TKey>.Default in _comparer.
        if (typeof(TKey).IsValueType)
        {
            ref var entry = ref entriesRef;
            for (int i = 0; i < count; i++)
            {
                if (entry.Key is null)
                    return false;

                uint hashCode = unchecked((uint)entry.Key.GetHashCode());
#if NETSTANDARD2_1
                hashCode &= 0x7FFFFFFF;
#endif
                uint bucketIndex = GetBucketIndex(hashCode, bucketCount, fastModMultiplier);
                ref int bucket = ref Unsafe.Add(ref bucketsRef, (nint)bucketIndex);
                int previous = bucket - 1;
                int collisionCount = 0;

                while ((uint)previous < (uint)i)
                {
                    ref var candidate = ref Unsafe.Add(ref entriesRef, (nint)(uint)previous);
                    // Keep the default comparer in the collision path so primitive
                    // specializations can fold equality without retaining its instance.
                    if (candidate.HashCode == hashCode && EqualityComparer<TKey>.Default.Equals(candidate.Key, entry.Key))
                        return false;

                    previous = candidate.Next;
                    if (++collisionCount > 100)
                        return false;
                }

                entry.HashCode = hashCode;
                entry.Next = bucket - 1;
                bucket = i + 1;
                entry = ref Unsafe.Add(ref entry, 1);
            }
        }
        else
        {
            var comparer = view._comparer ?? EqualityComparer<TKey>.Default;
            ref var entry = ref entriesRef;
            for (int i = 0; i < count; i++)
            {
                if (entry.Key is null)
                    return false;

#if NETSTANDARD2_1
                uint hashCode = unchecked((uint)(comparer.GetHashCode(entry.Key) & 0x7FFFFFFF));
#else
                uint hashCode = unchecked((uint)comparer.GetHashCode(entry.Key));
#endif
                uint bucketIndex = GetBucketIndex(hashCode, bucketCount, fastModMultiplier);
                ref int bucket = ref Unsafe.Add(ref bucketsRef, (nint)bucketIndex);
                int previous = bucket - 1;
                int collisionCount = 0;

                while ((uint)previous < (uint)i)
                {
                    ref var candidate = ref Unsafe.Add(ref entriesRef, (nint)(uint)previous);
                    if (candidate.HashCode == hashCode && comparer.Equals(candidate.Key, entry.Key))
                        return false;

                    previous = candidate.Next;
                    if (++collisionCount > 100)
                        return false;
                }

                entry.HashCode = hashCode;
                entry.Next = bucket - 1;
                bucket = i + 1;
                entry = ref Unsafe.Add(ref entry, 1);
            }
        }

        view._count = count;
        view._version = count;
        return true;
    }

#if NET8_0_OR_GREATER
    /// <summary>Reads a complete fixed-width payload into a cleared default-comparer set and builds its buckets.</summary>
    /// <typeparam name="T">The fixed primitive or enum whose default hash has no callbacks.</typeparam>
    /// <param name="reader">The binary state positioned at the start of the payload.</param>
    /// <param name="set">The cleared default-comparer set with enough entry slots.</param>
    /// <param name="count">The declared count of fixed-width elements.</param>
    /// <remarks>The first occurrence of each value is retained in wire order.</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ReadRawHashSet<T>(scoped ref LuminPackReader reader, HashSet<T> set, int count) where T : unmanaged =>
        ReadReferenceFreeHashSet(ref reader, set, count);

    /// <summary>Loads the unchanged native representation of nullable elements and links the set's buckets.</summary>
    /// <typeparam name="T">The unmanaged underlying element type.</typeparam>
    /// <param name="reader">The reader positioned after the collection header.</param>
    /// <param name="set">A cleared default-comparer set with enough entry slots.</param>
    /// <param name="count">The declared count of fixed-width elements.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ReadNullableHashSetRaw<T>(scoped ref LuminPackReader reader, HashSet<T?> set, int count) where T : unmanaged =>
        ReadReferenceFreeHashSet(ref reader, set, count);

    /// <summary>Reads a validated native range into entries and rebuilds the bucket links during the same traversal.</summary>
    /// <typeparam name="T">The reference-free element type.</typeparam>
    /// <param name="reader">The reader positioned after the collection header.</param>
    /// <param name="set">A cleared default-comparer set with enough entry slots.</param>
    /// <param name="count">The declared count of fixed-width elements.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadReferenceFreeHashSet<T>(scoped ref LuminPackReader reader, HashSet<T> set, int count)
    {
        var view = GetHashSetView(set);
        var entries = view._entries;
        var buckets = view._buckets;
        if (count <= 0 || entries is null || (uint)count > (uint)entries.Length || buckets is null || buckets.Length == 0 ||
            view._count != 0 || view._comparer is not null)
        {
            LuminPackExceptionHelper.ThrowInvalidCollectionLength(count);
            return;
        }

        uint bucketCount = (uint)buckets.Length;
        ulong multiplier = Unsafe.SizeOf<IntPtr>() == 8 ? GetFastModMultiplier(bucketCount) : 0;
        int width = Unsafe.SizeOf<T>();
        int bytes = checked(count * width);
        reader.EnsureReadable(reader.Position, bytes);
        ref byte source = ref reader.PeekInput(0, out _);
        reader.Advance(bytes);
        ref var firstEntry = ref GetArrayReference(entries);
        ref var entry = ref firstEntry;
        ref int firstBucket = ref GetArrayReference(buckets);
        // On modern runtimes these framework hashes carry all 32 bits of the value.
        bool hashDefinesEquality = typeof(T) == typeof(int) || typeof(T) == typeof(uint);
        int uniqueCount = 0;
        int index = 0;
        if (hashDefinesEquality && Unsafe.SizeOf<IntPtr>() == 8)
        {
            // Compute four independent bucket addresses before the first dependent load. Each
            // successful reservation started at zero, so a collision (even within this group)
            // can undo just those reservations and replay the same inputs in the scalar loop.
            while (index <= count - 4)
            {
                uint a = LuminPackReader.Read<uint>(ref source);
                uint b = LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, 4));
                uint c = LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, 8));
                uint d = LuminPackReader.Read<uint>(ref Unsafe.Add(ref source, 12));
                ref int first = ref Unsafe.Add(ref firstBucket, (int)FastMod(a, bucketCount, multiplier));
                ref int second = ref Unsafe.Add(ref firstBucket, (int)FastMod(b, bucketCount, multiplier));
                ref int third = ref Unsafe.Add(ref firstBucket, (int)FastMod(c, bucketCount, multiplier));
                ref int fourth = ref Unsafe.Add(ref firstBucket, (int)FastMod(d, bucketCount, multiplier));
                if (first != 0)
                    break;
                first = index + 1;
                if (second != 0)
                {
                    first = 0;
                    break;
                }
                second = index + 2;
                if (third != 0)
                {
                    first = second = 0;
                    break;
                }
                third = index + 3;
                if (fourth != 0)
                {
                    first = second = third = 0;
                    break;
                }
                fourth = index + 4;
                Store(ref entry, a);
                Store(ref Unsafe.Add(ref entry, 1), b);
                Store(ref Unsafe.Add(ref entry, 2), c);
                Store(ref Unsafe.Add(ref entry, 3), d);
                entry = ref Unsafe.Add(ref entry, 4);
                source = ref Unsafe.Add(ref source, 16);
                index += 4;
            }
            uniqueCount = index;
        }
        while (index < count)
        {
            // Hash the value from a register; storing it first and reloading it lengthens every element's dependency chain.
            T item = LuminPackReader.Read<T>(ref source);
            uint hashCode = unchecked((uint)item!.GetHashCode());
            // The divisor is constant for this refill. Avoid a range branch on each full-width integer.
            uint slot = hashDefinesEquality && Unsafe.SizeOf<IntPtr>() == 8
                ? FastMod(hashCode, bucketCount, multiplier)
                : GetBucketIndex(hashCode, bucketCount, multiplier);
            ref int bucket = ref Unsafe.Add(ref firstBucket, (int)slot);
            int previous = bucket - 1;
            if (previous < 0 || !ContainsHashSetEntry(ref firstEntry, previous, hashCode, item, null, hashDefinesEquality))
            {
                entry.Value = item;
                entry.HashCode = hashCode;
                entry.Next = previous;
                bucket = ++uniqueCount;
                entry = ref Unsafe.Add(ref entry, 1);
            }
            source = ref Unsafe.Add(ref source, (nint)(uint)width);
            index++;
        }
        view._count = uniqueCount;
        // Direct entry publication bypasses Add, and Clear alone can leave enumerators live.
        if (LuminCollectionLayouts.HashSetLayout.Version >= 0)
            view._version = unchecked(view._version + uniqueCount);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Store(ref HashSetView<T>.Entry current, uint value)
        {
            current.HashCode = value;
            current.Next = -1;
            Unsafe.As<T, uint>(ref current.Value) = value;
        }
    }
#endif

    /// <summary>
    /// Rebuilds HashSet buckets and count after deserialization writes directly to entries.
    /// Reuses the reserved entry array, keeping the first occurrence of each value in wire order.
    /// </summary>
    /// <param name="view">The view used by this operation.</param>
    /// <param name="count">The number of entries involved in the operation.</param>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RebuildHashSetBuckets<T>(
        HashSetView<T?> view,
        int count)
    {
        var entries = view._entries;
        ref var entriesRef = ref GetArrayReference(entries);
        var buckets = view._buckets;
        ref var bucketsRef = ref GetArrayReference(buckets);

        uint bucketCount = (uint)buckets.Length;

        ulong fastModMultiplier =
            Unsafe.SizeOf<IntPtr>() == 8
                ? GetFastModMultiplier(bucketCount)
                : 0;

        var comparer = view._comparer;
        if (!typeof(T).IsValueType)
            comparer ??= EqualityComparer<T?>.Default;
        int uniqueCount = 0;
        try
        {
            for (int index = 0; index < count; index++)
            {
                T? item = Unsafe.Add(ref entriesRef, (nint)(uint)index).Value;
                uint hashCode = typeof(T).IsValueType && comparer is null
                    ? unchecked((uint)item!.GetHashCode())
                    : item is null ? 0 : unchecked((uint)(comparer ?? EqualityComparer<T?>.Default).GetHashCode(item));
#if NETSTANDARD2_1
                hashCode &= 0x7FFFFFFF;
#endif
                // Reference hashes normally need reduction. Avoid a range branch before the multiply.
                uint position = Unsafe.SizeOf<IntPtr>() == 8 && !typeof(T).IsValueType
                    ? FastMod(hashCode, bucketCount, fastModMultiplier)
                    : GetBucketIndex(hashCode, bucketCount, fastModMultiplier);
                ref int bucket = ref Unsafe.Add(ref bucketsRef, (int)position);
                int previous = bucket - 1;
                if (previous >= 0 && ContainsHashSetEntry(ref entriesRef, previous, hashCode, item, comparer))
                    continue;

                ref var entry = ref Unsafe.Add(ref entriesRef, (nint)(uint)uniqueCount);
                if (uniqueCount != index)
                    entry.Value = item;
                entry.HashCode = hashCode;
                entry.Next = previous;
                bucket = ++uniqueCount;
            }
        }
        finally
        {
            if (uniqueCount != count && RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                Array.Clear(entries, uniqueCount, count - uniqueCount);
            view._count = uniqueCount;
            // Direct entry publication bypasses Add, and Clear alone can leave enumerators live.
            if (LuminCollectionLayouts.HashSetLayout.Version >= 0)
                view._version = unchecked(view._version + uniqueCount);
#if NETSTANDARD2_1
            view._lastIndex = uniqueCount;
#endif
        }
    }

    /// <summary>Checks the entries linked to a nonempty bucket without recomputing any hashes.</summary>
    /// <typeparam name="T">The set element type.</typeparam>
    /// <param name="first">The first entry in the cleared and refilled set.</param>
    /// <param name="index">The zero-based index of the latest entry in the bucket.</param>
    /// <param name="hashCode">The candidate's computed hash code.</param>
    /// <param name="item">The candidate element.</param>
    /// <param name="comparer">The set's comparer when stored explicitly.</param>
    /// <param name="hashDefinesEquality">Whether the framework hash preserves every bit that participates in equality.</param>
    /// <returns>Whether the bucket already contains an equal element.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ContainsHashSetEntry<T>(ref HashSetView<T>.Entry first, int index, uint hashCode, T item,
        IEqualityComparer<T>? comparer, bool hashDefinesEquality = false)
    {
        do
        {
            ref var entry = ref Unsafe.Add(ref first, (nint)(uint)index);
            if (entry.HashCode == hashCode && (hashDefinesEquality || (comparer ?? EqualityComparer<T>.Default).Equals(entry.Value, item)))
                return true;
            index = entry.Next;
        } while (index >= 0);
        return false;
    }

    /// <summary>Presents the storage fields of a <see cref="Dictionary{TKey, TValue}"/> at their probed offsets.</summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    /// <remarks>The view holds only the dictionary reference, so reinterpreting a dictionary reference as the view is valid.
    /// Each member returns a reference to the dictionary's own field; see <see cref="LuminCollectionLayouts"/>.</remarks>
    public readonly struct DictionaryView<TKey, TValue>
    {
        private readonly object _dictionary;

        /// <summary>Whether the runtime's entry storage matches <see cref="Entry"/>.</summary>
        internal static readonly bool Recognized = LuminCollectionLayouts.DictionaryLayout.Entries >= 0 && CheckEntries();

        /// <summary>Creates a view of a dictionary.</summary>
        /// <param name="dictionary">The dictionary.</param>
        internal DictionaryView(object dictionary) => _dictionary = dictionary;

        /// <summary>Gets the buckets.</summary>
        public ref int[] _buckets
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int[]>(_dictionary, LuminCollectionLayouts.DictionaryLayout.Buckets);
        }

        /// <summary>Gets the entries, viewed as <see cref="Entry"/> storage.</summary>
        public ref Entry[] _entries
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<Entry[]>(_dictionary, LuminCollectionLayouts.DictionaryLayout.Entries);
        }

        /// <summary>Gets the cached bucket multiplier, which modern 64-bit runtimes store.</summary>
        public ref ulong _fastModMultiplier
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                LuminCollectionLayouts.Require(LuminCollectionLayouts.DictionaryLayout.FastMod, "Dictionary<TKey, TValue>");
                return ref LuminFieldLayout.Field<ulong>(_dictionary, LuminCollectionLayouts.DictionaryLayout.FastMod);
            }
        }

        /// <summary>Gets the entry count.</summary>
        public ref int _count
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_dictionary, LuminCollectionLayouts.DictionaryLayout.Count);
        }

        /// <summary>Gets the free-list head.</summary>
        public ref int _freeList
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_dictionary, LuminCollectionLayouts.DictionaryLayout.FreeList);
        }

        /// <summary>Gets the free count.</summary>
        public ref int _freeCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_dictionary, LuminCollectionLayouts.DictionaryLayout.FreeCount);
        }

        /// <summary>Gets the version.</summary>
        public ref int _version
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_dictionary, LuminCollectionLayouts.DictionaryLayout.Version);
        }

        /// <summary>Gets the comparer.</summary>
        public ref IEqualityComparer<TKey> _comparer
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<IEqualityComparer<TKey>>(_dictionary, LuminCollectionLayouts.DictionaryLayout.Comparer);
        }

        /// <summary>Checks the probed entry fields and stride against <see cref="Entry"/>.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool CheckEntries()
        {
            Entry entry = default;
            ref byte start = ref Unsafe.As<Entry, byte>(ref entry);
            return LuminEntryLayout<Entry>.Matches(LuminFieldLayout.FieldType(typeof(Dictionary<TKey, TValue>), "_entries")?.GetElementType(),
                ("hashCode|HashCode", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<uint, byte>(ref entry.HashCode))),
                ("next|Next", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<int, byte>(ref entry.Next))),
                ("key|Key", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<TKey, byte>(ref entry.Key))),
                ("value|Value", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<TValue, byte>(ref entry.Value))));
        }

        /// <summary>Provides entry functionality.</summary>
        public struct Entry
        {
            /// <summary>Stores the hash code.</summary>
            public uint HashCode;
            /// <summary>Stores the next.</summary>
            public int Next;
            /// <summary>Stores the key.</summary>
            public TKey Key;
            /// <summary>Stores the value.</summary>
            public TValue Value;
        }
    }

    /// <summary>Presents the storage fields of a <see cref="HashSet{T}"/> at their probed offsets.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <remarks>The view holds only the set reference, so reinterpreting a set reference as the view is valid. Each member
    /// returns a reference to the set's own field; see <see cref="LuminCollectionLayouts"/>.</remarks>
    public readonly struct HashSetView<T>
    {
        private readonly object _set;

        /// <summary>Whether the runtime's entry storage matches <see cref="Entry"/>.</summary>
        internal static readonly bool Recognized = LuminCollectionLayouts.HashSetLayout.Entries >= 0 && CheckEntries();

        /// <summary>Creates a view of a set.</summary>
        /// <param name="set">The set.</param>
        internal HashSetView(object set) => _set = set;

        /// <summary>Gets the buckets.</summary>
        public ref int[] _buckets
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int[]>(_set, LuminCollectionLayouts.HashSetLayout.Buckets);
        }

        /// <summary>Gets the entries, viewed as <see cref="Entry"/> storage.</summary>
        public ref Entry[] _entries
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<Entry[]>(_set, LuminCollectionLayouts.HashSetLayout.Entries);
        }

        /// <summary>Gets the number of used entry slots.</summary>
        public ref int _count
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_set, LuminCollectionLayouts.HashSetLayout.Count);
        }

        /// <summary>Gets the free-list head.</summary>
        public ref int _freeList
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_set, LuminCollectionLayouts.HashSetLayout.FreeList);
        }

        /// <summary>Gets the free count, which modern runtimes store.</summary>
        public ref int _freeCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                LuminCollectionLayouts.Require(LuminCollectionLayouts.HashSetLayout.FreeCount, "HashSet<T>");
                return ref LuminFieldLayout.Field<int>(_set, LuminCollectionLayouts.HashSetLayout.FreeCount);
            }
        }

        /// <summary>Gets the last used index, which the legacy set stores.</summary>
        public ref int _lastIndex
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                LuminCollectionLayouts.Require(LuminCollectionLayouts.HashSetLayout.LastIndex, "HashSet<T>");
                return ref LuminFieldLayout.Field<int>(_set, LuminCollectionLayouts.HashSetLayout.LastIndex);
            }
        }

        /// <summary>Gets the version.</summary>
        public ref int _version
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<int>(_set, LuminCollectionLayouts.HashSetLayout.Version);
        }

        /// <summary>Gets the comparer.</summary>
        public ref IEqualityComparer<T> _comparer
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref LuminFieldLayout.Field<IEqualityComparer<T>>(_set, LuminCollectionLayouts.HashSetLayout.Comparer);
        }

        /// <summary>Checks the probed entry fields and stride against <see cref="Entry"/>.</summary>
        /// <returns>Whether the storage behaves as the public API does.</returns>
        private static bool CheckEntries()
        {
            Entry entry = default;
            ref byte start = ref Unsafe.As<Entry, byte>(ref entry);
            return LuminEntryLayout<Entry>.Matches(LuminFieldLayout.FieldType(typeof(HashSet<T>), "_entries")?.GetElementType() ??
                                                   LuminFieldLayout.FieldType(typeof(HashSet<T>), "_slots")?.GetElementType(),
                ("HashCode|hashCode", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<uint, byte>(ref entry.HashCode))),
                ("Next|next", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<int, byte>(ref entry.Next))),
                ("Value|value", (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<T, byte>(ref entry.Value))));
        }

        /// <summary>Provides entry functionality.</summary>
        public struct Entry
        {
            /// <summary>Stores the hash code.</summary>
            public uint HashCode;
            /// <summary>Stores the next.</summary>
            public int Next;
            /// <summary>Stores the value.</summary>
            public T Value;
        }
    }

    /// <summary>Provides align helper functionality.</summary>
    /// <typeparam name="T">The type represented by <c>T</c>.</typeparam>
    [StructLayout(LayoutKind.Sequential)]
    private struct AlignHelper<T> where T : unmanaged
    {
        private byte _dummy;
        private T _data;
    }

    /// <summary>Opens modern hash entries whose live slots use the framework free-list encoding.</summary>
    /// <typeparam name="T">The set element type.</typeparam>
    /// <param name="set">The non-null source set.</param>
    /// <param name="view">The entry range and live version of the set.</param>
    /// <returns>Whether this exact type has all the fields required for checked traversal.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryGetHashSetTraversal<T>(HashSet<T> set, out HashSetView<T> view)
    {
        view = new HashSetView<T>(set);
        return set.GetType() == typeof(HashSet<T>) && HashSetView<T>.Recognized &&
            (LuminCollectionLayouts.HashSetLayout.Count | LuminCollectionLayouts.HashSetLayout.FreeCount | LuminCollectionLayouts.HashSetLayout.Version) >= 0 &&
            view._entries is { } entries && (uint)view._count <= (uint)entries.Length;
    }

    /// <summary>Writes the original raw hash-set record with grouped small dense stores where 64-bit access permits.</summary>
    /// <typeparam name="T">The raw element storage.</typeparam>
    /// <param name="writer">The complete output state.</param>
    /// <param name="set">The original non-null set.</param>
    /// <remarks>Only one- or two-byte dense elements are grouped; other widths, sparse entries and 32-bit targets retain scalar storage.</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void WriteSmallHashSetRaw<T>(ref global::LuminPack.Core.LuminPackWriter writer, HashSet<T> set) where T : unmanaged
    {
        int count = set.Count;
        int bytes = checked(count * Unsafe.SizeOf<T>());
        writer.EnsureAdditionalCapacity(checked(sizeof(int) + bytes));
        ref byte cursor = ref writer.CurrentReference;
        LuminPackWriter.Write(ref cursor, in count);
        if (count != 0)
        {
            ref byte destination = ref Unsafe.Add(ref cursor, sizeof(int));
            var view = GetHashSetView(set);
            ref var entry = ref GetArrayReference(view._entries);
            int used = view._count;
            if (used == count)
            {
                int index = 0;
                if (Unsafe.SizeOf<IntPtr>() == 8 && Unsafe.SizeOf<T>() == 1)
                {
                    for (; index <= count - 4; index += 4)
                    {
                        uint packed = Unsafe.As<T, byte>(ref Unsafe.Add(ref entry, (nint)(uint)index).Value) |
                            (uint)Unsafe.As<T, byte>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 1)).Value) << 8 |
                            (uint)Unsafe.As<T, byte>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 2)).Value) << 16 |
                            (uint)Unsafe.As<T, byte>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 3)).Value) << 24;
                        LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)index), in packed);
                    }
                }
                else if (Unsafe.SizeOf<IntPtr>() == 8 && Unsafe.SizeOf<T>() == 2)
                {
                    for (; index <= count - 4; index += 4)
                    {
                        ulong packed = Unsafe.As<T, ushort>(ref Unsafe.Add(ref entry, (nint)(uint)index).Value) |
                            (ulong)Unsafe.As<T, ushort>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 1)).Value) << 16 |
                            (ulong)Unsafe.As<T, ushort>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 2)).Value) << 32 |
                            (ulong)Unsafe.As<T, ushort>(ref Unsafe.Add(ref entry, (nint)(uint)(index + 3)).Value) << 48;
                        LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)index * 2), in packed);
                    }
                }
                for (; index < count; index++)
                    LuminPackWriter.Write(ref Unsafe.Add(ref destination, (nint)(uint)index * Unsafe.SizeOf<T>()), in Unsafe.Add(ref entry, (nint)(uint)index).Value);
            }
            else
            {
                WriteSparseHashSetEntries(ref destination, ref entry, used, count);
            }
        }
        writer.AdvanceSafe(sizeof(int) + bytes);
    }

}
