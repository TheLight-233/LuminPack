#if NET10_0_OR_GREATER
using System;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Builds a queue from a validated front-first scalar window.</summary>
    /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
    /// <param name="items">The complete input, which is never retained.</param>
    /// <returns>A queue in the original element order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ImmutableQueue<T> CreateImmutableQueue<T>(scoped ReadOnlySpan<T> items) where T : unmanaged
    {
        if (items.IsEmpty)
            return ImmutableQueue<T>.Empty;
        if (!ImmutableFrontQueue<T>.Available)
            return ImmutableQueue.Create(items);
        return ImmutableFrontQueue<T>.Wrap(CreateImmutableStack(items), ImmutableStack<T>.Empty);
    }

    /// <summary>Creates a distinct queue root over a previously verified immutable forward chain.</summary>
    /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
    /// <param name="source">The queue that matched the entire incoming record.</param>
    /// <returns>A new queue, or null when the caller must use its ordinary root copy.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableQueue<T>? RewrapImmutableQueue<T>(ImmutableQueue<T> source) where T : unmanaged
    {
        if (!ImmutableFrontQueue<T>.Available || source is null ||
            !TryGetImmutableQueueStacks(source, out var front, out var back) ||
            front is not { IsEmpty: false } || back is not { IsEmpty: true })
            return null;
        return ImmutableFrontQueue<T>.Wrap(front, ImmutableStack<T>.Empty);
    }

    /// <summary>Builds the immutable forward chain from a validated top-first scalar window.</summary>
    /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
    /// <param name="items">The complete input, which may be unaligned.</param>
    /// <returns>A stack that enumerates the supplied elements in input order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ImmutableStack<T> CreateImmutableStack<T>(scoped ReadOnlySpan<T> items) where T : unmanaged
    {
        var result = ImmutableStack<T>.Empty;
        ref T first = ref MemoryMarshal.GetReference(items);
        int offset = items.Length;
        // A front chain links the input from the end. Consume only complete
        // groups and leave at most three elements at the start of the span.
        while (offset >= 4)
        {
            offset -= 4;
            result = result.Push(Read(ref first, offset + 3));
            result = result.Push(Read(ref first, offset + 2));
            result = result.Push(Read(ref first, offset + 1));
            result = result.Push(Read(ref first, offset));
        }
        while (offset != 0)
            result = result.Push(Read(ref first, --offset));
        return result;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static T Read(ref T first, int index) =>
            LuminPackReader.Read<T>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref first, index)));
    }

    /// <summary>Checks the queue constructor and its two stack arguments for each closed element type.</summary>
    /// <typeparam name="T">The queue element type.</typeparam>
    private static class ImmutableFrontQueue<T>
    {
        internal static readonly bool Available = Probe();

        /// <summary>Wraps an immutable forward chain with the verified constructor.</summary>
        /// <param name="forwards">The complete forward chain.</param>
        /// <param name="backwards">The empty stack.</param>
        /// <returns>The new immutable queue.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        internal static extern ImmutableQueue<T> Wrap(ImmutableStack<T> forwards, ImmutableStack<T> backwards);

        /// <summary>Checks the closed binding before using it with application data.</summary>
        /// <returns>Whether forward storage and public dequeue order agree.</returns>
        private static bool Probe()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
                return false;
            try
            {
                var front = ImmutableStack<T>.Empty.Push(default!).Push(default!);
                var queue = Wrap(front, ImmutableStack<T>.Empty);
                return TryGetImmutableQueueStacks(queue, out var forwards, out var backwards) &&
                    ReferenceEquals(front, forwards) && backwards is { IsEmpty: true } &&
                    !queue.IsEmpty && !queue.Dequeue().IsEmpty && queue.Dequeue().Dequeue().IsEmpty;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Builds a queue from the completed prefix of a staging array.</summary>
    /// <typeparam name="T">The queue element type.</typeparam>
    /// <param name="items">The staging array, which is neither changed nor retained.</param>
    /// <param name="count">The number of decoded elements.</param>
    /// <returns>A queue in the original element order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableQueue<T> CreateImmutableQueue<T>(T[] items, int count)
    {
        if ((uint)count > (uint)items.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
        if (count == 0)
            return ImmutableQueue<T>.Empty;
        if (ImmutableQueueConstructor<T>.Build is { } build)
            return build(items, count);
        return ImmutableQueue.Create(new ReadOnlySpan<T>(items, 0, count));
    }

    /// <summary>Links the changed prefix of a text queue to a verified forward suffix when supported.</summary>
    /// <param name="items">All decoded strings in queue order.</param>
    /// <param name="count">The number of decoded strings.</param>
    /// <param name="prefix">The number of strings through the last changed slot.</param>
    /// <param name="suffix">A fully verified immutable tail of the same length, or null to rebuild.</param>
    /// <returns>A queue in input order that never retains the staging array.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ImmutableQueue<string> CreateImmutableTextQueue(string[] items, int count, int prefix, ImmutableStack<string>? suffix)
    {
        if (prefix <= 0 || prefix >= count || count > items.Length || suffix is not { IsEmpty: false } ||
            !ImmutableFrontQueue<string>.Available)
            return CreateImmutableQueue(items, count);

        while (prefix != 0)
            suffix = suffix.Push(items[--prefix]);
        return ImmutableFrontQueue<string>.Wrap(suffix, ImmutableStack<string>.Empty);
    }

    /// <summary>Binds one loop over the private stack and queue constructors for each closed element type.</summary>
    /// <typeparam name="T">The queue element type.</typeparam>
    private static class ImmutableQueueConstructor<T>
    {
        internal static readonly Func<T[], int, ImmutableQueue<T>>? Build;

        /// <summary>Attempts the optional binding where dynamic code is compiled.</summary>
        static ImmutableQueueConstructor()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled)
                return;
            try
            {
                Build = Bind();
            }
            catch
            {
                Build = null;
            }
        }

        /// <summary>Emits the reverse stack build and checks the resulting queue through its public operations.</summary>
        /// <returns>The bound constructor loop, or null when the framework does not match.</returns>
        [RequiresDynamicCode("The verified constructors are called from a DynamicMethod.")]
        private static Func<T[], int, ImmutableQueue<T>>? Bind()
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type stack = typeof(ImmutableStack<T>);
            Type queue = typeof(ImmutableQueue<T>);
            var push = stack.GetConstructor(privateInstance, [typeof(T), stack]);
            var wrap = queue.GetConstructor(privateInstance, [stack, stack]);
            var empty = stack.GetProperty(nameof(ImmutableStack<T>.Empty))?.GetMethod;
            if (push is null || wrap is null || empty is null)
                return null;

            var method = new DynamicMethod("LuminImmutableQueueBuild_" + typeof(T).Name, queue,
                [typeof(T[]), typeof(int)], typeof(ImmutableQueueConstructor<T>).Module, true);
            var il = method.GetILGenerator();
            il.DeclareLocal(stack);
            Label loop = il.DefineLabel(), test = il.DefineLabel();
            il.Emit(OpCodes.Call, empty);
            il.Emit(OpCodes.Stloc_0);
            il.Emit(OpCodes.Br_S, test);

            // stack = new ImmutableStack<T>(items[--count], stack);
            il.MarkLabel(loop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Sub);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Starg_S, (byte)1);
            il.Emit(OpCodes.Ldelem, typeof(T));
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Newobj, push);
            il.Emit(OpCodes.Stloc_0);

            il.MarkLabel(test);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Brtrue_S, loop);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Call, empty);
            il.Emit(OpCodes.Newobj, wrap);
            il.Emit(OpCodes.Ret);

            var build = method.CreateDelegate<Func<T[], int, ImmutableQueue<T>>>();
            return Probe(build) ? build : null;
        }

        /// <summary>Checks the closed queue's publication and the integer constructor's element order.</summary>
        /// <param name="build">The private constructor loop.</param>
        /// <returns>Whether the queue accepts the constructed front chain.</returns>
        private static bool Probe(Func<T[], int, ImmutableQueue<T>> build)
        {
            T[] items = typeof(T) == typeof(int) ? (T[])(object)new[] { 2, 7, 11, 13 } : new T[4];
            var queue = build(items, 3);
            for (int index = 0; index < 3; index++)
            {
                if (queue.IsEmpty)
                    return false;
                if (typeof(T) == typeof(int))
                {
                    T item = queue.Peek();
                    if (Unsafe.As<T, int>(ref item) != Unsafe.As<T, int>(ref items[index]))
                        return false;
                }
                queue = queue.Dequeue();
            }
            return queue.IsEmpty;
        }
    }
}
#endif
