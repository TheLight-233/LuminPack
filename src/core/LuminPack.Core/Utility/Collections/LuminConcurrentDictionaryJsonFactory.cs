#if NET10_0_OR_GREATER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

public static partial class LuminPackCollectionAccess
{
    /// <summary>Creates the destination for a fresh JSON object while retaining automatic lock growth.</summary>
    /// <typeparam name="TValue">The generated dictionary value type.</typeparam>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="reader">The reader at the container start, left unchanged.</param>
    /// <param name="records">Whether to estimate object values from their closing braces.</param>
    /// <returns>An empty concurrent dictionary using the default string comparer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ConcurrentDictionary<string, TValue> CreateJsonConcurrentDictionary<TValue, TOptions>(
        scoped ref LuminPackJsonReader reader, bool records) where TOptions : struct, ILuminPackOptions
    {
        // A capacity scan rarely pays for a small map. Longer text and object values
        // need a larger input window to suggest the same number of entries.
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectStart ||
            (!LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true) && !LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) ||
            !reader.HasArrayCapacityInput<TOptions>(records ? 1280 : typeof(TValue) == typeof(string) ? 768 : 384))
            return new ConcurrentDictionary<string, TValue>();
        return CreateSizedJsonConcurrentDictionary<TValue, TOptions>(ref reader, records);
    }

    /// <summary>Reserves bounded space for complete properties without reading application values.</summary>
    /// <typeparam name="TValue">The generated dictionary value type.</typeparam>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="reader">The reader on the opening brace.</param>
    /// <param name="records">Whether values are generated objects.</param>
    /// <returns>A fresh destination for ordinary TryAdd calls.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ConcurrentDictionary<string, TValue> CreateSizedJsonConcurrentDictionary<TValue, TOptions>(
        scoped ref LuminPackJsonReader reader, bool records) where TOptions : struct, ILuminPackOptions
    {
        int size = records ? reader.GetObjectRecordCapacityHint<TOptions>() : reader.GetObjectCapacityHint<TOptions>(64);
        if (size < 24 || !JsonMapConstructor<string, TValue>.Available)
            return new ConcurrentDictionary<string, TValue>();
        // One busy stripe can trigger a resize before the map fills. Allow for
        // uneven distribution while bounding the effect of punctuation inside strings.
        int capacity = size + Math.Min(size * 2, (int)Math.Sqrt((double)size * Environment.ProcessorCount) * 3);
        return JsonMapConstructor<string, TValue>.Create(Environment.ProcessorCount, Math.Min(8192, capacity), true, null);
    }

    /// <summary>Checks the default lock policy and the constructor binding once per closed dictionary.</summary>
    /// <typeparam name="TKey">The framework key type.</typeparam>
    /// <typeparam name="TValue">The framework value type.</typeparam>
    private static class JsonMapConstructor<TKey, TValue> where TKey : notnull
    {
        /// <summary>Whether a requested capacity can be supplied without fixing the lock count.</summary>
        internal static readonly bool Available;

        /// <summary>Compares a small probe with a normally constructed empty dictionary.</summary>
        static JsonMapConstructor()
        {
            if (!RuntimeFeature.IsDynamicCodeCompiled || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ||
                Environment.Version.Major is not (10 or 11))
                return;
            try
            {
                var type = typeof(ConcurrentDictionary<TKey, TValue>);
                var grow = LuminFieldLayout.Find(type, "_growLockArray");
                var initial = LuminFieldLayout.Find(type, "_initialCapacity");
                if (grow?.FieldType != typeof(bool) || initial?.FieldType != typeof(int))
                    return;
                var empty = new ConcurrentDictionary<TKey, TValue>();
                var probe = Create(Environment.ProcessorCount, 131, true, null);
                Available = grow.GetValue(empty) is true && grow.GetValue(probe) is true &&
                    (int)initial.GetValue(probe)! >= 131 && ReferenceEquals(probe.Comparer, empty.Comparer) &&
                    probe.IsEmpty;
            }
            catch
            {
                // A missing private member or trimmed metadata leaves the default constructor in use.
                Available = false;
            }
        }

        /// <summary>Invokes the framework constructor with the default concurrency and lock policy.</summary>
        /// <param name="concurrencyLevel">The initial number of locks.</param>
        /// <param name="capacity">The bounded initial bucket request.</param>
        /// <param name="growLockArray">Whether the framework may increase the number of locks.</param>
        /// <param name="comparer">The comparer, or null for the framework default.</param>
        /// <returns>The newly initialized empty dictionary.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        internal static extern ConcurrentDictionary<TKey, TValue> Create(int concurrencyLevel, int capacity, bool growLockArray,
            IEqualityComparer<TKey>? comparer);
    }
}
#endif
