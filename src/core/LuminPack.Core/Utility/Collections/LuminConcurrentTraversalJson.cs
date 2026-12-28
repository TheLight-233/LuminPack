#if NET8_0_OR_GREATER
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
#if NET10_0_OR_GREATER
    /// <summary>Completes a single string or matches the remaining stack strings after the owner has read the top.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The reader immediately after the first string.</param>
    /// <param name="stack">The new or cleared destination.</param>
    /// <param name="snapshot">The original traversal, still positioned before the retained top.</param>
    /// <param name="first">The string decoded for the first element.</param>
    /// <param name="matched">The number of additional verified strings consumed, including on a partial match.</param>
    /// <returns>Whether the closing bracket was consumed and the complete chain was published.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool TryReadConcurrentStackTail<TOptions>(scoped ref LuminPackJsonReader reader,
        ConcurrentStack<string> stack, scoped in ConcurrentStackTraversal<string> snapshot, string first, out int matched)
        where TOptions : struct, ILuminPackOptions
    {
        matched = 0;
        if (!LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true))
            return false;
        var tail = snapshot;
        bool retain = snapshot.CapturedHead is not null && stack.GetType() == typeof(ConcurrentStack<string>) &&
            tail.MoveNext() && ReferenceEquals(tail.Current, first) && ConcurrentStackChain<string>.Factory is not null;
        if (!reader.TryMatchConcurrentStackTail<TOptions>(retain ? tail : default, out matched))
            return false;

        // Preserve both successful clears. Only an unchanged, complete chain can be published again.
        stack.Clear();
        if (retain)
            PublishMatchingStack(stack, in snapshot, matched + 1);
        else
            stack.Push(first);
        return true;
    }

    /// <summary>Publishes an immutable chain over an empty head or pushes a separate chain above a competing writer.</summary>
    /// <param name="stack">The verified stack immediately after the second clear.</param>
    /// <param name="snapshot">The original complete chain on the verified layout.</param>
    /// <param name="count">The exact number of matched strings including the first one.</param>
    internal static void PublishMatchingStack(ConcurrentStack<string> stack, scoped in ConcurrentStackTraversal<string> snapshot, int count)
    {
        ref object? head = ref LuminFieldLayout.Field<object?>(stack, ConcurrentStackStorage<string>.Head);
        if (Interlocked.CompareExchange(ref head, snapshot.CapturedHead, null) is null)
            return;

        // Never link the old bottom to the new head. Live enumerators can still observe every captured link.
        var items = ArrayPool<string>.Shared.Rent(count);
        try
        {
            var prior = snapshot;
            for (int i = count; i > 0; i--)
            {
                prior.MoveNext();
                items[i - 1] = prior.Current;
            }
            PushConcurrentStackRange(stack, items, count);
        }
        finally
        {
            ArrayPool<string>.Shared.Return(items, clearArray: true);
        }
    }
#endif

    /// <summary>Writes the scalar items of a single captured stack chain in top-first order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The closed scalar element type.</typeparam>
    /// <param name="writer">The writer immediately after the opening bracket.</param>
    /// <param name="stack">The stack whose published head starts the enumeration.</param>
    /// <returns>True after all items, or false before any output if the generated loop is required.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteConcurrentStackJson<TOptions, T>(scoped ref LuminPackJsonWriter writer, ConcurrentStack<T> stack)
        where TOptions : struct, ILuminPackOptions
    {
        if ((typeof(T) != typeof(int) && typeof(T) != typeof(long) && typeof(T) != typeof(string)) ||
            stack is null || !ConcurrentStackStorage<T>.Available)
            return false;

        int valueOffset = ConcurrentStackStorage<T>.Value;
        int nextOffset = ConcurrentStackStorage<T>.Next;
        object? node = Volatile.Read(ref LuminFieldLayout.Field<object?>(stack, ConcurrentStackStorage<T>.Head));
        bool separate = false;
        while (node is not null)
        {
            T item = LuminFieldLayout.Field<T>(node, valueOffset);
            node = LuminFieldLayout.Field<object?>(node, nextOffset);
            if (typeof(T) == typeof(int))
                writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, int>(ref item), separate);
            else if (typeof(T) == typeof(long))
                writer.WriteEnumerationElement<TOptions>(Unsafe.As<T, long>(ref item), separate);
            else
                writer.WriteEnumerationString<TOptions>(Unsafe.As<T, string?>(ref item), separate);
            separate = true;
        }
        return true;
    }

    /// <summary>Writes captured scalar properties in the framework's published bucket order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The closed scalar property value type.</typeparam>
    /// <param name="writer">The writer immediately after the opening brace.</param>
    /// <param name="dictionary">The dictionary to observe at the first enumeration step.</param>
    /// <returns>True after all properties, or false before output if layout or timing was not verified.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryWriteConcurrentDictionaryJson<TOptions, T>(scoped ref LuminPackJsonWriter writer, ConcurrentDictionary<string, T> dictionary)
        where TOptions : struct, ILuminPackOptions
    {
        if ((typeof(T) != typeof(int) && typeof(T) != typeof(string)) || dictionary is null || Unsafe.SizeOf<IntPtr>() != 8 ||
            !ConcurrentDictionaryStorage<string, T>.Available || !ConcurrentDictionaryTiming.Available)
            return false;

        object tables = Volatile.Read(ref LuminFieldLayout.Field<object>(dictionary, ConcurrentBucketStorage<string, T>.Tables));
        var buckets = LuminFieldLayout.Field<Array>(tables, ConcurrentBucketStorage<string, T>.Buckets);
        ref byte first = ref MemoryMarshal.GetArrayDataReference(buckets);
        for (int index = 0; index < buckets.Length; index++)
        {
            ref byte slot = ref Unsafe.AddByteOffset(ref first, (nint)index * Unsafe.SizeOf<IntPtr>());
            object? node = Volatile.Read(ref Unsafe.As<byte, object?>(ref slot));
            while (node is not null)
            {
                // A segment request may mutate the chain. Capture both operands and follow the probed yield timing.
                string key = LuminFieldLayout.Field<string>(node, ConcurrentDictionaryStorage<string, T>.Key);
                T item = LuminFieldLayout.Field<T>(node, ConcurrentDictionaryStorage<string, T>.Value);
                object? next = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<string, T>.Next))
                    : null;
                WriteCapturedJsonProperty<TOptions, T>(ref writer, key, item);
                node = ConcurrentDictionaryTiming.ReadNextBeforeYield
                    ? next
                    : Volatile.Read(ref LuminFieldLayout.Field<object?>(node, ConcurrentDictionaryStorage<string, T>.Next));
            }
        }
        return true;
    }

    /// <summary>Uses the generated scalar property operations on values already captured together.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The verified integer or string value type.</typeparam>
    /// <param name="writer">The current property writer.</param>
    /// <param name="key">The captured property name.</param>
    /// <param name="item">The value observed before writing the name.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteCapturedJsonProperty<TOptions, T>(scoped ref LuminPackJsonWriter writer, string key, T item)
        where TOptions : struct, ILuminPackOptions
    {
        if (typeof(T) == typeof(int))
        {
            int value = Unsafe.As<T, int>(ref item);
            if (writer.TryWriteStringKeyProperty<TOptions>(key, value))
                return;
            writer.WritePropertyName<TOptions>(key);
            writer.Write<TOptions>(value);
        }
        else
        {
            string? value = Unsafe.As<T, string?>(ref item);
            if (writer.TryWriteStringKeyProperty<TOptions>(key, value))
                return;
            writer.WritePropertyName<TOptions>(key);
            writer.Write<TOptions>(value);
        }
    }
}
#endif
