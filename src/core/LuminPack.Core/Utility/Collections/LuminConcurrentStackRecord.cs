#if NET10_0_OR_GREATER
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using LuminPack.Utility;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Writes a complete raw stack in the enumeration order of one acquired head.</summary>
    /// <typeparam name="T">The callback-free scalar item.</typeparam>
    /// <param name="stack">The source stack.</param>
    /// <returns>The complete record or null before capture for the ordinary formatter.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[]? TryAllocateStackRecord<T>(ConcurrentStack<T>? stack) where T : unmanaged =>
        Unsafe.SizeOf<IntPtr>() == 8 && Unsafe.SizeOf<T>() <= 32 && stack is not null &&
            stack.GetType() == typeof(ConcurrentStack<T>) && ConcurrentStackStorage<T>.Available
                ? AllocateStackChain<T>(Volatile.Read(ref LuminFieldLayout.Field<object?>(stack, ConcurrentStackStorage<T>.Head)))
                : null;

    /// <summary>Fills a bounded local prefix of a captured stack and retains the first remaining node.</summary>
    /// <typeparam name="T">The raw scalar element.</typeparam>
    /// <param name="node">The current top of the captured immutable chain.</param>
    /// <returns>The complete counted record.</returns>
    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] AllocateStackChain<T>(object? node) where T : unmanaged
    {
        Span<byte> window = stackalloc byte[512];
        int used = FillStackWindow<T>(ref node, window);
        return node is null ? FinishStackRecord<T>(window, used, window.Length) : ContinueStackChain<T>(window[..used], node);
    }

    /// <summary>Transfers complete values from the same acquired chain.</summary>
    /// <typeparam name="T">The raw scalar element.</typeparam>
    /// <param name="node">The next unconsumed node at entry and exit.</param>
    /// <param name="window">The remaining payload window.</param>
    /// <returns>The byte count of complete values stored.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FillStackWindow<T>(ref object? node, Span<byte> window) where T : unmanaged
    {
        int capacity = window.Length / Unsafe.SizeOf<T>();
        ref T items = ref Unsafe.As<byte, T>(ref MemoryMarshal.GetReference(window));
        return FillStackItems(ref node, ref items, capacity) * Unsafe.SizeOf<T>();
    }

    /// <summary>Continues the captured chain in a private growing lease without another head read.</summary>
    /// <typeparam name="T">The raw scalar element.</typeparam>
    /// <param name="prefix">The complete elements staged locally.</param>
    /// <param name="node">The first remaining node.</param>
    /// <returns>The complete counted record.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] ContinueStackChain<T>(ReadOnlySpan<byte> prefix, object? node) where T : unmanaged
    {
        var owner = LuminBufferWriterPool.Rent();
        try
        {
            int used = prefix.Length;
            owner.EnsureCapacity(checked(used + Unsafe.SizeOf<T>()));
            Span<byte> window = owner.GetFullSpan();
            prefix.CopyTo(window);
            while (true)
            {
                used += FillStackWindow<T>(ref node, window[used..]);
                if (node is null)
                    return FinishStackRecord<T>(window, used, window.Length);
                owner.SetWrittenCount(used);
                owner.EnsureCapacity(checked(used + Unsafe.SizeOf<T>()));
                window = owner.GetFullSpan();
            }
        }
        finally
        {
            LuminBufferWriterPool.Return(owner);
        }
    }
}
#endif
