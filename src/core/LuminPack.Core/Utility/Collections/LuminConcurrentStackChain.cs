using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
#if NET10_0_OR_GREATER
using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using LuminPack.Core;
#endif

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Pushes a staged range as one detached chain with the framework's <c>PushRange</c> publication.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    /// <param name="stack">The nonnull destination stack.</param>
    /// <param name="items">The staged elements, bottom first.</param>
    /// <param name="count">The number of staged elements to push.</param>
    /// <remarks>On verified x64 and ARM64 .NET 10 and 11 layouts the chain is built by a JIT-compiled copy of the framework
    /// loop that calls the actual node constructor, links the nodes in the same order and publishes them with the same
    /// compare-exchange and private contention path. Other runtimes and layouts call <c>PushRange</c>.</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void PushConcurrentStackRange<T>(ConcurrentStack<T> stack, T[] items, int count)
    {
#if NET10_0_OR_GREATER
        if (count > 0 && (uint)count <= (uint)items.Length && ConcurrentStackChain<T>.Factory is { } push)
        {
            push(stack, items, count);
            return;
        }
#endif
        stack.PushRange(items, 0, count);
    }

#if NET10_0_OR_GREATER
    /// <summary>Publishes a validated top-first native block as one detached chain in push order.</summary>
    /// <typeparam name="T">The unmanaged element whose wire layout is the native layout.</typeparam>
    /// <param name="reader">The input immediately after the checked count.</param>
    /// <param name="stack">The destination stack, already cleared when reused.</param>
    /// <param name="count">The number of complete elements to push.</param>
    /// <returns>False without consuming the input if the runtime requires the staged path.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadConcurrentStackRange<T>(scoped ref LuminPackReader reader, ConcurrentStack<T> stack, int count)
        where T : unmanaged
    {
        if (count <= 1 || count > int.MaxValue / Unsafe.SizeOf<T>() || stack is null ||
            RawStackChain<T>.Factory is not { } push)
            return false;

        int bytes = count * Unsafe.SizeOf<T>();
        ref byte source = ref reader.Cursor;
        reader.Advance(bytes);
        push(stack, ref Unsafe.Add(ref source, bytes - Unsafe.SizeOf<T>()), count);
        return true;
    }

    /// <summary>Binds a separate reverse input traversal only for raw unmanaged stack readers.</summary>
    /// <typeparam name="T">The raw element type.</typeparam>
    private static class RawStackChain<T> where T : unmanaged
    {
        internal delegate void Push(ConcurrentStack<T> stack, ref byte bottom, int count);
        internal static readonly Push? Factory = Probe();

        /// <summary>Checks the emitted unaligned load order on a nonempty stack before using the new traversal.</summary>
        /// <returns>The raw transfer or null for the original staged path.</returns>
        private static Push? Probe()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled ||
                Unsafe.SizeOf<T>() > 256 || typeof(T) == typeof(bool) || ConcurrentStackChain<T>.Factory is null)
                return null;
            try
            {
                var push = ConcurrentStackChain<T>.Create<Push>(reverse: true);
                if (push is null)
                    return null;
                int size = Unsafe.SizeOf<T>();
                var stack = new ConcurrentStack<T>();
                stack.Push(default);
                byte[] input = new byte[1 + 3 * size];
                input[1] = 1;
                input[1 + size] = 2;
                input[1 + 2 * size] = 3;
                push(stack, ref input[1 + 2 * size], 3);
                for (int i = 1; i <= 3; ++i)
                    if (!stack.TryPop(out var value) || Unsafe.As<T, byte>(ref value) != i)
                        return null;
                return stack.TryPop(out _) && stack.IsEmpty ? push : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Emits the framework's range push over its actual private node type.</summary>
    /// <typeparam name="T">The stored element type.</typeparam>
    private static class ConcurrentStackChain<T>
    {
        internal delegate void Push(ConcurrentStack<T> stack, T[] items, int count);
        internal static readonly Push? Factory = Probe();

        /// <summary>Compares emitted chains with framework range pushes before publishing the builder.</summary>
        /// <returns>The verified builder, or null on unsupported runtimes or layouts.</returns>
        private static Push? Probe()
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || !RuntimeFeature.IsDynamicCodeCompiled ||
                RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ||
                Environment.Version.Major is not (10 or 11) || !ConcurrentStackStorage<T>.Available)
                return null;
            try
            {
                var push = Create<Push>(reverse: false);
                if (push is null)
                    return null;
                var items = new T[17];
                foreach (int count in new[] { 1, 2, 3, 16, 17 })
                {
                    var expected = new ConcurrentStack<T>();
                    var actual = new ConcurrentStack<T>();
                    expected.PushRange(items, 0, count);
                    push(actual, items, count);
                    if (!SameChain(actual, expected) || actual.Count != count)
                        return null;
                    expected.PushRange(items, 0, count);
                    push(actual, items, count);
                    if (!SameChain(actual, expected) || actual.Count != 2 * count)
                        return null;
                }
                return push;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Checks the node types and chain length against the framework result.</summary>
        /// <param name="actual">The emitted publication.</param>
        /// <param name="expected">The framework publication.</param>
        /// <returns>Whether both chains have the same node types and length.</returns>
        private static bool SameChain(ConcurrentStack<T> actual, ConcurrentStack<T> expected)
        {
            object? left = LuminFieldLayout.Field<object?>(actual, ConcurrentStackStorage<T>.Head);
            object? right = LuminFieldLayout.Field<object?>(expected, ConcurrentStackStorage<T>.Head);
            while (left is not null && right is not null)
            {
                if (left.GetType() != right.GetType())
                    return false;
                left = LuminFieldLayout.Field<object?>(left, ConcurrentStackStorage<T>.Next);
                right = LuminFieldLayout.Field<object?>(right, ConcurrentStackStorage<T>.Next);
            }
            return left is null && right is null;
        }

        /// <summary>Binds the closed framework node and emits the range push loop.</summary>
        /// <typeparam name="TDelegate">The staged or raw push signature.</typeparam>
        /// <param name="reverse">Whether the input starts at the final element of a checked top-first block.</param>
        /// <returns>The builder, or null when a closed framework signature differs.</returns>
        [RequiresDynamicCode("The verified chain builder emits a DynamicMethod.")]
        internal static TDelegate? Create<TDelegate>(bool reverse) where TDelegate : Delegate
        {
            var stackType = typeof(ConcurrentStack<T>);
            const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var head = stackType.GetField("_head", Instance);
            var node = head?.FieldType;
            var next = node?.GetField("_next", Instance);
            var value = node?.GetField("_value", Instance);
            if (head is null || node is null || next is null || value is null || next.FieldType != node || value.FieldType != typeof(T))
                return null;
            var constructors = node.GetConstructors(Instance);
            var pushCore = stackType.GetMethod("PushCore", Instance, [node, node]);
            if (constructors.Length != 1 || constructors[0].GetParameters() is not [{ } parameter] || parameter.ParameterType != typeof(T) ||
                pushCore is null || pushCore.ReturnType != typeof(void))
                return null;
            var exchange = typeof(Interlocked).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == nameof(Interlocked.CompareExchange) && m.IsGenericMethodDefinition)
                .MakeGenericMethod(node);

            var source = reverse ? typeof(byte).MakeByRefType() : typeof(T[]);
            var method = new DynamicMethod((reverse ? "LuminRawStackChain_" : "LuminConcurrentStackChain_") + typeof(T).Name, null,
                [stackType, source, typeof(int)], typeof(ConcurrentStackChain<T>).Module, true);
            var il = method.GetILGenerator();
            var first = il.DeclareLocal(node);
            var last = il.DeclareLocal(node);
            var current = il.DeclareLocal(node);
            var index = il.DeclareLocal(typeof(int));
            var expected = il.DeclareLocal(node);
            Label loop = il.DefineLabel(), condition = il.DefineLabel(), done = il.DefineLabel();

            // head = tail = new Node(items[0]);
            LoadItem(initial: true);
            il.Emit(OpCodes.Newobj, constructors[0]);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Stloc, first);
            il.Emit(OpCodes.Stloc, last);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stloc, index);
            il.Emit(OpCodes.Br, condition);

            // node = new Node(items[i]); node._next = head; head = node;
            il.MarkLabel(loop);
            LoadItem(initial: false);
            il.Emit(OpCodes.Newobj, constructors[0]);
            il.Emit(OpCodes.Stloc, current);
            il.Emit(OpCodes.Ldloc, current);
            il.Emit(OpCodes.Ldloc, first);
            il.Emit(OpCodes.Stfld, next);
            il.Emit(OpCodes.Ldloc, current);
            il.Emit(OpCodes.Stloc, first);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, index);
            il.MarkLabel(condition);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Blt, loop);

            // tail._next = _head; if (CompareExchange(ref _head, head, tail._next) == tail._next) return; PushCore(head, tail);
            il.Emit(OpCodes.Ldloc, last);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Volatile);
            il.Emit(OpCodes.Ldfld, head);
            il.Emit(OpCodes.Stfld, next);
            il.Emit(OpCodes.Ldloc, last);
            il.Emit(OpCodes.Ldfld, next);
            il.Emit(OpCodes.Stloc, expected);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldflda, head);
            il.Emit(OpCodes.Ldloc, first);
            il.Emit(OpCodes.Ldloc, expected);
            il.Emit(OpCodes.Call, exchange);
            il.Emit(OpCodes.Ldloc, expected);
            il.Emit(OpCodes.Beq, done);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, first);
            il.Emit(OpCodes.Ldloc, last);
            il.Emit(OpCodes.Call, pushCore);
            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);
            return method.CreateDelegate<TDelegate>();

            void LoadItem(bool initial)
            {
                il.Emit(OpCodes.Ldarg_1);
                if (!reverse)
                {
                    if (initial)
                        il.Emit(OpCodes.Ldc_I4_0);
                    else
                        il.Emit(OpCodes.Ldloc, index);
                    il.Emit(OpCodes.Ldelem, typeof(T));
                    return;
                }

                // The first load uses the bottom element. Each later node moves exactly one element
                // toward the start, so even the final iteration never forms an out-of-range byref.
                if (!initial)
                {
                    il.Emit(OpCodes.Sizeof, typeof(T));
                    il.Emit(OpCodes.Sub);
                    il.Emit(OpCodes.Dup);
                    il.Emit(OpCodes.Starg_S, (byte)1);
                }
                il.Emit(OpCodes.Unaligned, (byte)1);
                il.Emit(OpCodes.Ldobj, typeof(T));
            }
        }
    }
#endif
}
