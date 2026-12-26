#if NET10_0_OR_GREATER
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

/// <summary>Reuses one canonical read-only culture per thread while the framework's name cache is current.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminPackCultureInfoCache
{
    [ThreadStatic] private static CultureEntry _entry;

    /// <summary>Groups the name, policy and compact bytes in one thread-local slot.</summary>
    private struct CultureEntry
    {
        internal string? Name;
        internal bool Checked;
        internal CultureInfo? Culture;
        internal WeakReference<Dictionary<string, CultureInfo>>? Owner;
        internal ulong FirstWord;
        internal ulong LastWord;
        internal int Width;
    }

    private static readonly bool Available = Probe();

    private readonly struct TrustedName;
    private readonly struct CheckedName;

    /// <summary>Gets a bounded name candidate for the existing checked string reader.</summary>
    public static string? Name => _entry.Name;

    /// <summary>Checks the complete compact binary record and the current framework cache before reusing a culture.</summary>
    /// <typeparam name="TOptions">The binary profile selected by the generated owner.</typeparam>
    /// <param name="reader">The input at the culture object marker.</param>
    /// <param name="requireCheckedName">Whether the cached name must have passed platform validation.</param>
    /// <param name="culture">The current read-only culture on a complete match.</param>
    /// <returns>Whether the full record was consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadCachedCulture<TOptions>(scoped ref LuminPackReader reader, bool requireCheckedName, out CultureInfo? culture)
        where TOptions : struct, ILuminPackOptions
    {
        culture = null;
        if (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) || !BitConverter.IsLittleEndian)
            return false;
        ref var entry = ref _entry;
        // Only a successful framework probe and a confirmed table entry can set Culture.
        var cached = entry.Culture;
        int width = entry.Width;
        if (cached is null || (requireCheckedName && !entry.Checked) || width == 0 || !reader.CanReadRectangularRecord(width))
            return false;
        ref byte start = ref reader.Cursor;
        if (((LuminPackReader.Read<ulong>(ref start) ^ entry.FirstWord) |
            (LuminPackReader.Read<ulong>(ref Unsafe.Add(ref start, width - sizeof(ulong))) ^ entry.LastWord)) != 0 ||
            !entry.Owner!.TryGetTarget(out var owner) || !ReferenceEquals(owner, Volatile.Read(ref NameCache(null))))
            return false;
        reader.Advance(width);
        culture = cached;
        return true;
    }

    /// <summary>Stores the complete marker, compact header and ASCII payload when two overlapping words cover it.</summary>
    /// <param name="name">A canonical ASCII name verified against the framework table.</param>
    private static void RememberRecord(string name)
    {
        int width = 1 + sizeof(int) + name.Length;
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || width is < 8 or > 16)
        {
            _entry.Width = 0;
            return;
        }
        Span<byte> record = stackalloc byte[16];
        record[0] = 0;
        LuminPackWriter.Write(ref record[1], StringSerializer.Latin1Header(name.Length));
        for (int i = 0; i < name.Length; ++i)
            record[1 + sizeof(int) + i] = (byte)name[i];
        _entry.FirstWord = LuminPackReader.Read<ulong>(ref record[0]);
        _entry.LastWord = LuminPackReader.Read<ulong>(ref record[width - sizeof(ulong)]);
        _entry.Width = width;
    }

    /// <summary>Resolves a decoded name through the framework or its verified canonical cache entry.</summary>
    /// <param name="name">The decoded culture name.</param>
    /// <returns>The current read-only framework instance.</returns>
    public static CultureInfo ResolveCulture(string name) => Resolve<TrustedName>(name);

    /// <summary>Resolves a name after confirming it is allowed for untrusted input.</summary>
    /// <param name="name">The decoded culture name.</param>
    /// <returns>The current read-only framework instance.</returns>
    internal static CultureInfo ResolveCheckedCulture(string name) => Resolve<CheckedName>(name);

    /// <summary>Resolves the name using the specialized validation and cache path.</summary>
    /// <typeparam name="TNamePolicy">Whether the name must belong to the finite platform set.</typeparam>
    /// <param name="name">The decoded culture name.</param>
    /// <returns>The current read-only framework instance.</returns>
    private static CultureInfo Resolve<TNamePolicy>(string name) where TNamePolicy : struct
    {
        bool checkName = typeof(TNamePolicy) == typeof(CheckedName);
        if (!Available)
            return CultureInfo.GetCultureInfo(checkName ? LuminPackCultureInfoInput.AllowedName(name) : name);

        var table = Volatile.Read(ref NameCache(null));
        bool repeated = string.Equals(name, _entry.Name, StringComparison.Ordinal);
        if (repeated && (!checkName || _entry.Checked) && _entry.Culture is { } cached && table is not null &&
            _entry.Owner!.TryGetTarget(out var owner) && ReferenceEquals(table, owner))
            return cached;

        if (checkName && !(repeated && _entry.Checked))
        {
            name = LuminPackCultureInfoInput.AllowedName(name);
            if (repeated)
            {
                repeated = string.Equals(name, _entry.Name, StringComparison.Ordinal);
                _entry.Checked = repeated;
            }
        }
        var resolved = CultureInfo.GetCultureInfo(name);
        _entry.Culture = null;
        if (!repeated)
        {
            _entry.Name = name.Length <= 85 && name == resolved.Name ? resolved.Name : null;
            _entry.Checked = checkName;
            return resolved;
        }
        if (table is null || !ReferenceEquals(table, Volatile.Read(ref NameCache(null))))
            return resolved;
        foreach (char c in name)
            if (c > 127)
                return resolved;
        string key = name.ToLowerInvariant();
        // Concurrent first lookups can create competing instances. Retain only the instance actually stored by the BCL.
        lock (table)
        {
            if (!table.TryGetValue(key, out var canonical) || !ReferenceEquals(resolved, canonical))
                return resolved;
            if (_entry.Owner is null)
                _entry.Owner = new(table);
            else
                _entry.Owner.SetTarget(table);
            RememberRecord(name);
            _entry.Culture = canonical;
        }
        return resolved;
    }

    /// <summary>Checks the binding and canonical entry on the inspected CoreCLR implementations.</summary>
    /// <returns>Whether the BCL exposes the add-only table replaced by ClearCachedData.</returns>
    private static bool Probe()
    {
        if (Environment.Version.Major is not (10 or 11) || !RuntimeFeature.IsDynamicCodeCompiled)
            return false;
        try
        {
            var invariant = CultureInfo.GetCultureInfo(string.Empty);
            var table = Volatile.Read(ref NameCache(null));
            if (table is null)
                return false;
            lock (table)
                return table.TryGetValue(string.Empty, out var value) && ReferenceEquals(value, invariant);
        }
        catch
        {
            return false; }
    }

    /// <summary>Accesses the framework name cache that is replaced when globalization caches are cleared.</summary>
    /// <param name="owner">Identifies the declaring framework type.</param>
    /// <returns>The current cache slot.</returns>
    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "s_cachedCulturesByName")]
    private static extern ref Dictionary<string, CultureInfo>? NameCache(CultureInfo? owner);
}
#endif
