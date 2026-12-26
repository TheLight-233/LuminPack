#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LuminPack.Code;

public static partial class LuminPackMarshal
{
#if NET10_0_OR_GREATER
    /// <summary>Calls the runtime method used by the verified default comparer.</summary>
    /// <param name="key">The non-null dictionary key.</param>
    /// <returns>The same hash as the framework's forwarding method.</returns>
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetNonRandomizedHashCode")]
    private static extern int NonRandomizedHash(string key);

    /// <summary>Certifies the exact comparer and its forwarding method once per runtime.</summary>
    private static class StringMapHash
    {
        /// <summary>The verified comparer instance, or null to retain the usual hash dispatch.</summary>
        internal static readonly IEqualityComparer<string>? Comparer = Probe();

        /// <summary>Requires the stock implementation to call the same string method without changing its result.</summary>
        /// <returns>The framework comparer on success.</returns>
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "Missing or changed IL disables the direct hash call and keeps the dictionary comparer.")]
        private static IEqualityComparer<string>? Probe()
        {
            if (!RuntimeFeature.IsDynamicCodeCompiled || Environment.Version is not { Major: 10 or 11, Minor: 0 } ||
                RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64) ||
                !CanPopulateDictionaryEntries<string, int>())
                return null;
            try
            {
                var map = new Dictionary<string, int>(4);
                var view = GetDictionaryView<string, int>(map);
                var comparer = view._comparer;
                if (comparer is null || comparer.GetType().Assembly != typeof(string).Assembly ||
                    !ReferenceEquals(map.Comparer, EqualityComparer<string>.Default))
                    return null;
                Func<string, int> hash = comparer.GetHashCode;
                var target = typeof(string).GetMethod("GetNonRandomizedHashCode",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, Type.EmptyTypes);
                var method = hash.Method;
                // ldarg.1, callvirt String.GetNonRandomizedHashCode, ret. The method token is module-local.
                if (target is null || target.Module != method.Module ||
                    method.GetMethodBody()?.GetILAsByteArray() is not [0x03, 0x6f, _, _, _, _, 0x2a] il ||
                    System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(2)) != target.MetadataToken)
                    return null;
                const string sample = "a\0\u00e9\u4e2d";
                return NonRandomizedHash(sample) == comparer.GetHashCode(sample) ? comparer : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
#endif

    /// <summary>Uses the dictionary's comparer, with a direct binding for verified framework forwarding.</summary>
    /// <param name="comparer">The internal comparer of a newly allocated default dictionary.</param>
    /// <param name="key">The non-null string key.</param>
    /// <returns>The exact hash required by this table.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetStringMapHash(IEqualityComparer<string> comparer, string key)
    {
#if NET10_0_OR_GREATER
        if (ReferenceEquals(comparer, StringMapHash.Comparer))
            return unchecked((uint)NonRandomizedHash(key));
#endif
        return unchecked((uint)comparer.GetHashCode(key));
    }

    /// <summary>Links the verified prefix, changed keys and ordinary tail of an unpublished dictionary.</summary>
    /// <typeparam name="TValue">The decoded string or raw value type.</typeparam>
    /// <param name="view">An exact, preallocated default dictionary with empty buckets.</param>
    /// <param name="count">The complete number of decoded entries.</param>
    /// <param name="matched">The prefix with trustworthy links into earlier entries.</param>
    /// <param name="hashed">The prefix with trustworthy hashes, including matches after a change.</param>
    /// <returns>True after publishing the complete table, or false to replay ordinary insertion.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool LinkFreshStringMap<TValue>(DictionaryView<string, TValue?> view, int count, int matched, int hashed)
    {
        var comparer = view._comparer ?? EqualityComparer<string>.Default;
        ref var first = ref GetNotNullArrayReference(view._entries);
        ref var heads = ref GetNotNullArrayReference(view._buckets);
        uint width = (uint)view._buckets.Length;
        ulong multiplier = view._fastModMultiplier;
        int i = 0;
        // The unchanged prefix points only to earlier keys. Restore its heads in insertion order.
        for (; i < matched; i++)
        {
            ref var known = ref Unsafe.Add(ref first, i);
            Unsafe.Add(ref heads, (nint)FastMod(known.HashCode, width, multiplier)) = i + 1;
        }
        // A key change invalidates every following link even if a later key still matches.
        for (; i < hashed; ++i)
        {
            ref var known = ref Unsafe.Add(ref first, i);
            uint hash = known.HashCode;
            if (known.Key is null || !LinkFreshEntry(ref first, ref Unsafe.Add(ref heads, (nint)FastMod(hash, width, multiplier)), hash, i, comparer))
                return false;
        }
        // Hash independent keys together, but link each pair in its original order.
        for (; i < count - 1; i += 2)
        {
            string a = Unsafe.Add(ref first, i).Key;
            string b = Unsafe.Add(ref first, i + 1).Key;
            if (a is null || b is null)
                return false;
            uint one = GetStringMapHash(comparer, a);
            uint two = GetStringMapHash(comparer, b);
            if (!LinkFreshEntry(ref first, ref Unsafe.Add(ref heads, (nint)FastMod(one, width, multiplier)), one, i, comparer) ||
                !LinkFreshEntry(ref first, ref Unsafe.Add(ref heads, (nint)FastMod(two, width, multiplier)), two, i + 1, comparer))
                return false;
        }
        if (i < count)
        {
            string a = Unsafe.Add(ref first, i).Key;
            if (a is null)
                return false;
            uint one = GetStringMapHash(comparer, a);
            if (!LinkFreshEntry(ref first, ref Unsafe.Add(ref heads, (nint)FastMod(one, width, multiplier)), one, i, comparer))
                return false;
        }
        view._count = view._version = count;
        return true;
    }

    /// <summary>Checks one collision chain and appends its newest entry.</summary>
    /// <typeparam name="TValue">The decoded dictionary value.</typeparam>
    /// <param name="first">The first decoded entry.</param>
    /// <param name="head">The one-based head of this bucket.</param>
    /// <param name="hash">The hash produced by the dictionary's verified comparer.</param>
    /// <param name="i">The index of the new entry.</param>
    /// <param name="comparer">The dictionary's own comparer.</param>
    /// <returns>False for a duplicate or a chain requiring framework collision handling.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool LinkFreshEntry<TValue>(ref DictionaryView<string, TValue>.Entry first, ref int head, uint hash,
        int i, IEqualityComparer<string> comparer)
    {
        ref var entry = ref Unsafe.Add(ref first, i);
        if (!CanLinkStringKey(ref first, head - 1, i, hash, entry.Key, comparer))
            return false;
        entry.HashCode = hash;
        entry.Next = head - 1;
        head = i + 1;
        return true;
    }

    /// <summary>Checks a chain before either a streaming insertion or a private table rebuild.</summary>
    /// <typeparam name="TValue">The dictionary value type.</typeparam>
    /// <param name="first">The first entry of the dense prefix.</param>
    /// <param name="prior">The previous head index or minus one for an empty bucket.</param>
    /// <param name="count">The number of linked entries in the prefix.</param>
    /// <param name="hash">The incoming key's framework hash.</param>
    /// <param name="key">The incoming non-null key.</param>
    /// <param name="comparer">The dictionary's internal comparer.</param>
    /// <returns>Whether the key is unique and the chain stays within the framework collision limit.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanLinkStringKey<TValue>(ref DictionaryView<string, TValue>.Entry first, int prior,
        int count, uint hash, string key, IEqualityComparer<string> comparer)
    {
        int collisions = 0;
        while ((uint)prior < (uint)count)
        {
            ref var other = ref Unsafe.Add(ref first, prior);
            if (++collisions > 100 || (other.HashCode == hash && comparer.Equals(other.Key, key)))
                return false;
            prior = other.Next;
        }
        return prior == -1;
    }
}
#endif
