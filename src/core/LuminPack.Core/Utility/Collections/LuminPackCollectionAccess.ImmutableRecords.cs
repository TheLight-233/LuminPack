#if NET10_0_OR_GREATER
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Attempts to allocate a counted, native immutable stack record in enumeration order.</summary>
    /// <typeparam name="T">The raw scalar selected by the generator.</typeparam>
    /// <param name="value">The stack supplied to the serializer.</param>
    /// <returns>A complete record, or null for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? TryAllocateImmutableRecord<T>(IImmutableStack<T>? value) where T : unmanaged =>
        value is ImmutableStack<T> stack && ImmutableStackStorage<T>.Available
            ? AllocateImmutableStacks(stack, null, false)
            : null;

    /// <summary>Attempts to allocate a counted, native queue record without populating a lazy reversal.</summary>
    /// <typeparam name="T">The raw scalar selected by the generator.</typeparam>
    /// <param name="value">The queue supplied to the serializer.</param>
    /// <returns>A complete record, or null for the ordinary writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? TryAllocateImmutableRecord<T>(IImmutableQueue<T>? value) where T : unmanaged
    {
        if (value is not ImmutableQueue<T> queue || !ImmutableStackStorage<T>.Available ||
            !TryGetImmutableQueueTraversal(queue, out var front, out var back, out bool reverse))
            return null;
        return AllocateImmutableStacks(front!, back, reverse);
    }

    /// <summary>Stages the two stack directions at opposite ends of a bounded local window.</summary>
    /// <typeparam name="T">The raw scalar type.</typeparam>
    /// <param name="first">The first stack in wire order.</param>
    /// <param name="second">An optional second stack.</param>
    /// <param name="reverse">Whether the second stack runs from newest to oldest.</param>
    /// <returns>The complete counted record.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AllocateImmutableStacks<T>(ImmutableStack<T> first, ImmutableStack<T>? second, bool reverse)
        where T : unmanaged
    {
        Span<byte> window = stackalloc byte[512];
        int left = 0, right = window.Length;
        if (FillImmutableWindow(window, ref left, ref right, ref first, ref second, reverse))
            return FinishImmutableRecord<T>(window, left, right);
        return ContinueImmutableStacks(window[..left], window[right..], first, second, reverse);
    }

    /// <summary>Fills a contiguous prefix and an optional reverse suffix without visiting a node twice.</summary>
    /// <typeparam name="T">The raw scalar type.</typeparam>
    /// <param name="window">Exclusive storage for complete elements.</param>
    /// <param name="left">The first free byte.</param>
    /// <param name="right">The exclusive end of free space.</param>
    /// <param name="first">The remaining stack in wire order.</param>
    /// <param name="second">The remaining second stack, if any.</param>
    /// <param name="reverse">Whether the second stack runs from newest to oldest.</param>
    /// <returns>True when both stacks have been completely written.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool FillImmutableWindow<T>(Span<byte> window, ref int left, ref int right,
        ref ImmutableStack<T> first, ref ImmutableStack<T>? second, bool reverse) where T : unmanaged
    {
        ref byte start = ref MemoryMarshal.GetReference(window);
        int width = Unsafe.SizeOf<T>();
        if (reverse && second is not null)
        {
            // The chains are independent. Consume both while there is room for a complete pair.
            while (width <= (right - left) / 2 && ImmutableStackStorage<T>.Tail(first) is { } front &&
                ImmutableStackStorage<T>.Tail(second) is { } back)
            {
                right -= width;
                LuminPackWriter.Write(ref Unsafe.Add(ref start, left), in ImmutableStackStorage<T>.Head(first));
                LuminPackWriter.Write(ref Unsafe.Add(ref start, right), in ImmutableStackStorage<T>.Head(second));
                left += width;
                first = front;
                second = back;
            }
        }
        while (true)
        {
            while (ImmutableStackStorage<T>.Tail(first) is { } next)
            {
                if (right - left < width)
                    return false;
                LuminPackWriter.Write(ref Unsafe.Add(ref start, left), in ImmutableStackStorage<T>.Head(first));
                left += width;
                first = next;
            }
            if (second is null)
                return true;
            if (reverse)
                break;
            first = second;
            second = null;
        }
        while (ImmutableStackStorage<T>.Tail(second) is { } next)
        {
            if (right - left < width)
                return false;
            right -= width;
            LuminPackWriter.Write(ref Unsafe.Add(ref start, right), in ImmutableStackStorage<T>.Head(second));
            second = next;
        }
        return true;
    }

    /// <summary>Publishes the complete record from the two initialized ends of a window.</summary>
    /// <typeparam name="T">The raw scalar type.</typeparam>
    /// <param name="window">The private payload window.</param>
    /// <param name="left">The prefix length.</param>
    /// <param name="right">The suffix start.</param>
    /// <returns>The complete counted record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] FinishImmutableRecord<T>(Span<byte> window, int left, int right) where T : unmanaged
    {
        int tail = window.Length - right;
        int used = left + tail;
        int count = used / Unsafe.SizeOf<T>();
        byte[] record = LuminPackMarshal.AllocateUninitializedArray<byte>(checked(sizeof(int) + used));
        ref byte destination = ref MemoryMarshal.GetArrayDataReference(record);
        ref byte source = ref MemoryMarshal.GetReference(window);
        LuminPackWriter.Write(ref destination, in count);
        if (left != 0)
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, sizeof(int)), ref source, (uint)left, destinationIsNew: true);
        if (tail != 0)
            LuminPackMarshal.CopyBlockUnaligned(ref Unsafe.Add(ref destination, sizeof(int) + left),
                ref Unsafe.Add(ref source, right), (uint)tail, destinationIsNew: true);
        return record;
    }

    /// <summary>Continues a partial window in a private writer lease without replaying its nodes.</summary>
    /// <typeparam name="T">The raw scalar type.</typeparam>
    /// <param name="prefix">The complete elements already in wire order.</param>
    /// <param name="suffix">The newer queue elements staged in reverse.</param>
    /// <param name="first">The remaining prefix stack.</param>
    /// <param name="second">The remaining second stack.</param>
    /// <param name="reverse">Whether to prepend the second stack to the suffix.</param>
    /// <returns>The complete counted record.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] ContinueImmutableStacks<T>(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> suffix,
        ImmutableStack<T> first, ImmutableStack<T>? second, bool reverse) where T : unmanaged
    {
        var owner = LuminBufferWriterPool.Rent();
        try
        {
            int left = prefix.Length;
            owner.EnsureCapacity(checked(left + suffix.Length + Unsafe.SizeOf<T>()));
            Span<byte> window = owner.GetFullSpan();
            int right = window.Length - suffix.Length;
            prefix.CopyTo(window);
            suffix.CopyTo(window[right..]);
            while (!FillImmutableWindow(window, ref left, ref right, ref first, ref second, reverse))
            {
                // Preserve the suffix across growth, including when the storage is replaced.
                int tail = window.Length - right;
                window[right..].CopyTo(window[left..]);
                owner.SetWrittenCount(left + tail);
                owner.EnsureCapacity(checked(left + tail + Unsafe.SizeOf<T>()));
                window = owner.GetFullSpan();
                right = window.Length - tail;
                window.Slice(left, tail).CopyTo(window[right..]);
            }
            return FinishImmutableRecord<T>(window, left, right);
        }
        finally
        {
            LuminBufferWriterPool.Return(owner);
        }
    }
}
#endif
