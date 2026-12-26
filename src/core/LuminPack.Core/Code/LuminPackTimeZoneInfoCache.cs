using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Code;

/// <summary>Shares immutable complete time-zone snapshots without retaining generated owners or thread-local entries.</summary>
/// <remarks>Readers share eight short entries of up to 256 UTF-16 units each and one entry of 257 to 4096 units.
/// These limits exclude parsed rule metadata and the separate weak-key writer table.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminPackTimeZoneInfoCache
{
    /// <summary>The binary marker followed by an operating-system time-zone identifier.</summary>
    public const byte SystemTimeZoneMarker = 1;

    // System marker, compact three-character length and three Latin-1 bytes in wire order.
    private const ulong UtcRecord = 0x4354550000000701;
    internal const int ShortTextLimit = 256;
    private const int ExtendedTextLimit = 4096;
    private static readonly ConditionalWeakTable<TimeZoneInfo, string> Texts = new();
    private static readonly string UtcText = TimeZoneInfo.Utc.ToSerializedString();
    private static readonly Entry?[] Entries = new Entry?[8];
    private static readonly int[] WriterAdmissionFingerprints = new int[64];
    private static int _victim;
    private static Entry? _extended;
#if NET8_0_OR_GREATER
    // ClearCachedData replaces Local along with the system catalog. Only a verified Local pair is retained.
    private static LocalCatalog? _localCatalog;
    private static readonly WeakReference<TimeZoneInfo> LastSnapshot = new(null!);

    /// <summary>Holds one verified local instance and its system counterpart from the same catalog.</summary>
    private sealed class LocalCatalog
    {
        internal readonly TimeZoneInfo Local;
        internal readonly TimeZoneInfo SystemZone;
        internal readonly ulong ShortRecord;

        /// <summary>Precomputes the complete record only for IDs that occupy exactly one word.</summary>
        /// <param name="local">The current local instance.</param>
        /// <param name="systemZone">The verified catalog instance.</param>
        internal LocalCatalog(TimeZoneInfo local, TimeZoneInfo systemZone)
        {
            Local = local;
            SystemZone = systemZone;
            string id = systemZone.Id;
            if (id.Length == 3 && (id[0] | id[1] | id[2]) <= byte.MaxValue)
                ShortRecord = SystemTimeZoneMarker | (ulong)(uint)StringSerializer.Latin1Header(3) << 8 |
                    (ulong)id[0] << 40 | (ulong)id[1] << 48 | (ulong)id[2] << 56;
        }
    }
#endif

    /// <summary>An atomically published complete text and its immutable parsed value.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class Entry
    {
        /// <summary>The complete snapshot text used for ordinal identity checks.</summary>
        public readonly string Text;
        /// <summary>The immutable time zone represented by <see cref="Text"/>.</summary>
        public readonly TimeZoneInfo Value;

        /// <summary>Pairs a successfully parsed zone with its complete snapshot.</summary>
        /// <param name="text">The complete validated text.</param>
        /// <param name="value">The immutable parsed zone.</param>
        internal Entry(string text, TimeZoneInfo value)
        {
            Text = text;
            Value = value; }
    }

    /// <summary>Gets the complete snapshot text while retaining writer keys weakly.</summary>
    /// <param name="value">The immutable source zone.</param>
    /// <returns>The existing complete sender-snapshot representation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string GetText(TimeZoneInfo value)
        => ReferenceEquals(value, TimeZoneInfo.Utc) ? UtcText : GetOtherText(value);

    /// <summary>Chooses the sender snapshot or a proven system zone's identifier for its binary record.</summary>
    /// <param name="value">The immutable source zone, or null.</param>
    /// <param name="marker">The selected nonnull record marker.</param>
    /// <returns>The snapshot, system identifier, or null.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? GetBinaryText(TimeZoneInfo? value, out byte marker)
    {
        marker = 0;
        if (value is null)
            return null;
        if (ReferenceEquals(value, TimeZoneInfo.Utc)
#if NET8_0_OR_GREATER
            || IsCurrentLocal(value) || IsSystemInstance(value)
#endif
           )
        {
            marker = SystemTimeZoneMarker;
            return value.Id;
        }
        return GetOtherText(value);
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks a verified local instance against the current catalog generation.</summary>
    /// <param name="value">The source zone.</param>
    /// <returns>Whether this instance still represents the verified local zone.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsCurrentLocal(TimeZoneInfo value)
    {
        var entry = Volatile.Read(ref _localCatalog);
        return entry is not null && ReferenceEquals(entry.Local, value) && ReferenceEquals(value, TimeZoneInfo.Local);
    }

    /// <summary>Pairs only the platform's own local instance with its identical catalog zone.</summary>
    /// <param name="local">The proposed local instance.</param>
    /// <param name="system">The catalog lookup result.</param>
    /// <returns>Whether the pair can share a system record.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool RememberLocal(TimeZoneInfo local, TimeZoneInfo system)
    {
        if (!ReferenceEquals(local, TimeZoneInfo.Local) || local.Id != system.Id ||
            local.BaseUtcOffset != system.BaseUtcOffset || !local.HasSameRules(system) ||
            local.DisplayName != system.DisplayName || local.StandardName != system.StandardName ||
            local.DaylightName != system.DaylightName)
            return false;
        Volatile.Write(ref _localCatalog, new LocalCatalog(local, system));
        return true;
    }

    /// <summary>Checks the current platform instance without treating same-name custom zones as system zones.</summary>
    /// <param name="value">The source zone.</param>
    /// <returns>Whether the current catalog resolves this exact immutable instance.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsSystemInstance(TimeZoneInfo value)
    {
        if (LastSnapshot.TryGetTarget(out var snapshot) && ReferenceEquals(snapshot, value))
            return false;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(value.Id, out var system))
            return false;
        if (ReferenceEquals(system, value) || RememberLocal(value, system))
            return true;
        // A distinct instance cannot be inserted into the system catalog by its caller. Missing zones
        // and transient lookup failures never populate the hint. The weak reference keeps neither zone alive.
        LastSnapshot.SetTarget(value);
        return false;
    }
#endif

    /// <summary>Resolves a validated binary identifier against the receiving machine's current catalog.</summary>
    /// <param name="id">The nonempty identifier carried by the record.</param>
    /// <returns>The receiver's immutable system zone.</returns>
    /// <remarks>A missing catalog entry propagates the platform lookup error before publishing a result.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static TimeZoneInfo ResolveSystemTimeZone(string? id)
    {
        if (string.IsNullOrEmpty(id))
            LuminPackExceptionHelper.ThrowFormatException("A system time-zone record requires a nonempty identifier.");
        if (string.Equals(id, TimeZoneInfo.Utc.Id, StringComparison.Ordinal))
            return TimeZoneInfo.Utc;
#if NET8_0_OR_GREATER
        var entry = Volatile.Read(ref _localCatalog);
        if (entry is not null && entry.SystemZone.Id == id && ReferenceEquals(entry.Local, TimeZoneInfo.Local))
            return entry.SystemZone;
        return Lookup(id);
#else
        return TimeZoneInfo.FindSystemTimeZoneById(id);
#endif
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks Local before and after the lookup to avoid caching across a catalog reset.</summary>
    /// <param name="id">The received identifier.</param>
    /// <returns>The catalog entry for this identifier.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TimeZoneInfo Lookup(string id)
    {
        TimeZoneInfo local = TimeZoneInfo.Local;
        var system = TimeZoneInfo.FindSystemTimeZoneById(id);
        if (local.Id == id)
            RememberLocal(local, system);
        return system;
    }
#endif

    /// <summary>Looks up repeated writers while avoiding weak-table registration for one-use instances.</summary>
    /// <param name="value">The immutable source zone.</param>
    /// <returns>The complete snapshot for the live weak key.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string GetOtherText(TimeZoneInfo value)
    {
        if (Texts.TryGetValue(value, out var text))
            return text;
        int hash = RuntimeHelpers.GetHashCode(value);
        ref int fingerprint = ref WriterAdmissionFingerprints[hash & 63];
        if (Volatile.Read(ref fingerprint) != hash)
        {
            // The fingerprint controls admission only; a collision never supplies another instance's text.
            Volatile.Write(ref fingerprint, hash);
            return value.ToSerializedString();
        }
        return Texts.GetValue(value, static zone => zone.ToSerializedString());
    }

    /// <summary>Returns the exact width of a snapshot record under the UTF-16 length profile: the object marker and the
    /// string record in its compact or raw form.</summary>
    /// <param name="text">The complete snapshot, or null for a null zone.</param>
    /// <returns>The complete record width.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static int Utf16SnapshotRecordLength(string? text) =>
        text is null ? 1 : checked(1 + sizeof(int) + (text.Length == 0 ? 0 : StringSerializer.Utf16RecordPayloadLength(text)));

    /// <summary>Writes the existing object marker and complete string through the normal string kernel.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="writer">The output state.</param>
    /// <param name="text">The complete snapshot, or null for a null zone.</param>
    /// <param name="capacityReserved">Whether the caller already reserved the complete record width.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteTimeZoneText<TOptions>(this ref LuminPackWriter writer, string? text, bool capacityReserved = false)
        where TOptions : struct, ILuminPackOptions => WriteTimeZoneText<TOptions>(ref writer, text, 0, capacityReserved);

    /// <summary>Writes a time-zone marker and its selected text through the normal string kernel.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="writer">The output state.</param>
    /// <param name="text">The complete snapshot, system identifier, or null.</param>
    /// <param name="marker">The nonnull record marker selected for the text.</param>
    /// <param name="capacityReserved">Whether the caller already reserved the complete record width.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteTimeZoneText<TOptions>(this ref LuminPackWriter writer, string? text, byte marker, bool capacityReserved = false)
        where TOptions : struct, ILuminPackOptions
    {
        if (text is null)
        {
            writer.WriteNullObjectHeader();
            return; }
        writer.WriteObjectHeader(marker);
        writer.Write<TOptions>(text, capacityReserved);
    }

    /// <summary>Writes a complete binary record for a snapshot or a proven system zone.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="writer">The output state.</param>
    /// <param name="value">The immutable zone, or null.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteBinaryTimeZone<TOptions>(this ref LuminPackWriter writer, TimeZoneInfo? value)
        where TOptions : struct, ILuminPackOptions
    {
        if (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) && BitConverter.IsLittleEndian &&
            ReferenceEquals(value, TimeZoneInfo.Utc))
        {
            ref byte cursor = ref writer.CurrentReference;
            if (writer.RecordRoom(ref cursor) >= sizeof(ulong))
            {
                ulong utcRecord = UtcRecord;
                writer.CommitRecords(ref LuminPackWriter.WriteReserved(ref cursor, in utcRecord));
                return;
            }
        }

        string? text = GetBinaryText(value, out byte marker);
        writer.WriteTimeZoneText<TOptions>(text, marker);
    }

    /// <summary>Checks an entire one-word system record before decoding a string or looking up its zone.</summary>
    /// <typeparam name="TOptions">The binary profile. Only the built-in UTF-16 length profile uses this path.</typeparam>
    /// <param name="reader">The input positioned at the object marker.</param>
    /// <param name="zone">The current catalog entry on a complete match, otherwise null.</param>
    /// <returns>Whether the complete catalog record was consumed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadShortSystemTimeZone<TOptions>(scoped ref LuminPackReader reader, out TimeZoneInfo? zone)
        where TOptions : struct, ILuminPackOptions
    {
        zone = null;
#if NET8_0_OR_GREATER
        if (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) && BitConverter.IsLittleEndian &&
            reader.CanReadRectangularRecord(sizeof(ulong)))
        {
            ulong record = LuminPackReader.Read<ulong>(ref reader.CurrentReference);
            if (record == UtcRecord)
                zone = TimeZoneInfo.Utc;
            else
            {
                if ((byte)record != SystemTimeZoneMarker)
                    return false;
                var entry = Volatile.Read(ref _localCatalog);
                if (entry is null || entry.ShortRecord != record || !ReferenceEquals(entry.Local, TimeZoneInfo.Local))
                    return false;
                zone = entry.SystemZone;
            }
            reader.Advance(sizeof(ulong));
            return true;
        }
#endif
        return false;
    }

    /// <summary>Selects an identifier hint for the string codec, which validates the complete text.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="reader">The input state positioned at the identifier.</param>
    /// <param name="current">The zone already stored by the caller.</param>
    /// <returns>A string candidate whose full content remains checked by the selected codec.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string GetCatalogIdentifierSeed<TOptions>(scoped ref LuminPackReader reader, TimeZoneInfo? current)
        where TOptions : struct, ILuminPackOptions
    {
#if NET8_0_OR_GREATER
        var entry = Volatile.Read(ref _localCatalog);
        if (entry is not null && (typeof(TOptions) == typeof(LuminPackUtf16LengthOptions) ||
            typeof(TOptions) == typeof(LuminPackDefaultOptions)))
            return entry.SystemZone.Id;
#endif
        TimeZoneInfo utc = TimeZoneInfo.Utc;
        if (current is null || ReferenceEquals(utc, current) ||
            (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) && typeof(TOptions) != typeof(LuminPackDefaultOptions)))
            return utc.Id;
        string fallback = utc.Id;
        if (!reader.TryPeekCharacterCount<char>(out int length) || length == fallback.Length)
            return fallback;
        string id = current.Id;
        return length == id.Length ? id : fallback;
    }

    /// <summary>Selects a reuse hint from a complete string-length prefix without changing the input cursor.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="reader">The input state positioned at the snapshot string.</param>
    /// <returns>A bounded candidate whose full content still needs validation, or null.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Entry? GetTimeZoneCandidate<TOptions>(this ref LuminPackReader reader)
        where TOptions : struct, ILuminPackOptions =>
        default(TOptions).TryPeekCharacterCount(ref reader, out int count) ? Find(count) : null;

    /// <summary>Reads a matching UTF-16 snapshot directly after validating its complete input range and content.</summary>
    /// <typeparam name="TOptions">The stateless binary profile.</typeparam>
    /// <param name="reader">The input state positioned at the snapshot string.</param>
    /// <param name="candidate">The previously selected immutable hint.</param>
    /// <param name="value">Receives the cached value only when all bytes match.</param>
    /// <returns>Whether the complete string was consumed without decoding a new string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryReadTimeZoneInfo<TOptions>(this ref LuminPackReader reader, Entry? candidate, out TimeZoneInfo? value)
        where TOptions : struct, ILuminPackOptions
    {
        value = null;
        if (candidate is null || !default(TOptions).TryPeekUtf16Payload(ref reader, candidate.Text.Length, out int bytes, out bool latin1))
            return false;
        int length = candidate.Text.Length;
        ref byte cursor = ref reader.CurrentReference;
        ref byte source = ref Unsafe.Add(ref cursor, sizeof(int));
        if (!Matches(ref source, bytes, latin1, candidate.Text))
        {
            if (length > ShortTextLimit)
                return false;
            int slot = Slot(length);
            var first = Volatile.Read(ref Entries[slot]);
            var other = ReferenceEquals(first, candidate) ? Volatile.Read(ref Entries[slot + 1]) : first;
            if (other is null || other.Text.Length != length || !Matches(ref source, bytes, latin1, other.Text))
                return false;
            candidate = other;
        }
        reader.Advance(bytes + sizeof(int));
        value = candidate.Value;
        return true;
    }

    /// <summary>Compares a validated snapshot payload with a same-length cached text.</summary>
    /// <param name="source">The first payload byte.</param>
    /// <param name="bytes">The payload width.</param>
    /// <param name="latin1">Whether the payload is the compact Latin-1 form.</param>
    /// <param name="text">The cached text.</param>
    /// <returns>Whether every character matches.</returns>
    private static bool Matches(ref byte source, int bytes, bool latin1, string text) =>
        latin1 ? StringSerializer.MatchesLatin1(ref source, text) : MemoryMarshal.CreateReadOnlySpan(ref source, bytes).SequenceEqual(MemoryMarshal.AsBytes(text.AsSpan()));

    /// <summary>Parses a complete snapshot or reuses an ordinally identical immutable cached value.</summary>
    /// <param name="text">The complete decoded snapshot.</param>
    /// <param name="candidate">An optional hint selected from the input header.</param>
    /// <returns>A zone preserving every rule and name in the sender snapshot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static TimeZoneInfo Parse(string text, Entry? candidate = null)
    {
        var cached = candidate ?? Find(text.Length);
        if (cached is not null && string.Equals(cached.Text, text, StringComparison.Ordinal))
            return cached.Value;
        if (text.Length > ShortTextLimit)
            return ParseSlow(text);
        int slot = Slot(text.Length);
        var second = Volatile.Read(ref Entries[slot + 1]);
        if (second is not null && string.Equals(second.Text, text, StringComparison.Ordinal))
            return second.Value;
        return ParseSlow(text);
    }

    /// <summary>Matches decoded characters against the existing table before materializing a snapshot string.</summary>
    /// <param name="text">The complete decoded snapshot.</param>
    /// <returns>The original cached or freshly parsed immutable zone.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static TimeZoneInfo ParseSnapshot(ReadOnlySpan<char> text)
    {
        var cached = Find(text.Length);
        if (cached is not null && text.SequenceEqual(cached.Text.AsSpan()))
            return cached.Value;
        if (text.Length > ShortTextLimit)
            return ParseSlow(new string(text));
        var second = Volatile.Read(ref Entries[Slot(text.Length) + 1]);
        if (second is not null && text.SequenceEqual(second.Text.AsSpan()))
            return second.Value;
        return ParseSlow(new string(text));
    }

#if NET8_0_OR_GREATER
    /// <summary>Checks a complete unescaped UTF-8 token without increasing the short decoder's stack buffer.</summary>
    /// <param name="utf8">The complete snapshot token.</param>
    /// <returns>The immutable zone for an exact canonical encoding, or null to use the normal decoder.</returns>
    internal static TimeZoneInfo? MatchExtendedUtf8(ReadOnlySpan<byte> utf8)
    {
        var entry = Volatile.Read(ref _extended);
        return entry is not null && utf8.Length >= entry.Text.Length && utf8.Length <= 3 * entry.Text.Length &&
            StringSerializer.MatchesUtf8Record(utf8, entry.Text) ? entry.Value : null;
    }
#endif

    /// <summary>Parses before publishing a bounded immutable entry; failures never change the table.</summary>
    /// <param name="text">The complete decoded snapshot.</param>
    /// <returns>The newly parsed immutable zone.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TimeZoneInfo ParseSlow(string text)
    {
        var value = TimeZoneInfo.FromSerializedString(text);
        if (text.Length <= ShortTextLimit)
        {
            int slot = Slot(text.Length);
            if (Volatile.Read(ref Entries[slot]) is not null)
                slot += Volatile.Read(ref Entries[slot + 1]) is null ? 1 : Interlocked.Increment(ref _victim) & 1;
            Volatile.Write(ref Entries[slot], new Entry(text, value));
        }
        else if (text.Length <= ExtendedTextLimit)
            Volatile.Write(ref _extended, new Entry(text, value));
        return value;
    }

    /// <summary>Selects one of the four two-way buckets using only the snapshot length.</summary>
    /// <param name="length">The UTF-16 code-unit count.</param>
    /// <returns>The first slot in the selected bucket.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Slot(int length) => (int)(unchecked((uint)length * 0x9E3779B9u) >> 30) * 2;

    /// <summary>Finds a bounded same-length hint whose complete text is checked by its caller.</summary>
    /// <param name="length">The UTF-16 code-unit count.</param>
    /// <returns>A possible immutable snapshot, or null.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Entry? Find(int length)
    {
        if (length > ShortTextLimit)
        {
            var entry = Volatile.Read(ref _extended);
            return entry is not null && entry.Text.Length == length ? entry : null;
        }
        int slot = Slot(length);
        var first = Volatile.Read(ref Entries[slot]);
        if (first is not null && first.Text.Length == length)
            return first;
        var second = Volatile.Read(ref Entries[slot + 1]);
        return second is not null && second.Text.Length == length ? second : null;
    }
}
