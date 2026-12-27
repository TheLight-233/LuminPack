#if NET10_0_OR_GREATER
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Captures the next immutable stack item in enumeration order and advances the local stack.</summary>
    /// <typeparam name="T">The original element type, including payloads with callbacks.</typeparam>
    /// <param name="remaining">The local stack, initially the source or one verified queue segment.</param>
    /// <param name="item">The captured head, or the default value at the empty sentinel.</param>
    /// <returns>Whether the generated loop should invoke its original element formatter.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryTakeImmutableStackItem<T>(ref ImmutableStack<T> remaining, out T item)
    {
        if (!ImmutableStackStorage<T>.Available)
            return TakePublicStackItem(ref remaining, out item);
        var next = ImmutableStackStorage<T>.Tail(remaining);
        if (next is null)
        {
            item = default!;
            return false;
        }
        item = ImmutableStackStorage<T>.Head(remaining);
        remaining = next;
        return true;
    }

    /// <summary>Uses the public stack contract when the head and tail fields could not be verified.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="remaining">The stack local owned by the generated loop.</param>
    /// <param name="item">The next public item, or the default value for an empty stack.</param>
    /// <returns>Whether the stack contained an item.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TakePublicStackItem<T>(ref ImmutableStack<T> remaining, out T item)
    {
        if (remaining.IsEmpty)
        {
            item = default!;
            return false;
        }
        remaining = remaining.Pop(out item);
        return true;
    }
}
#endif
