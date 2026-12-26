using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Preserves complete time-zone snapshot semantics and bounded immutable cache ownership.</summary>
[Collection(nameof(RuntimeStateCollection))]
public class TimeZoneInfoCacheTest
{
    /// <summary>Reads persisted UTF-16 snapshots and retains exact bytes for zones written as snapshots.</summary>
    [Fact]
    public void LegacySnapshotsAndExactSnapshotBytesRemainSupported()
    {
        foreach (var zone in new[] { TimeZoneInfo.Local, TimeZoneInfo.Utc, CreateZone("Bytes"), CreateDaylightZone() })
        {
            string text = zone.ToSerializedString();
            // A raw UTF-16 snapshot written before the compact Latin-1 form must stay readable.
            byte[] raw = new byte[5 + text.Length * sizeof(char)];
            WireBytes.Write<int>(raw.AsSpan(1), text.Length * sizeof(char));
            for (int i = 0; i < text.Length; i++) WireBytes.Write<ushort>(raw.AsSpan(5 + i * 2), text[i]);
            TimeZoneInfo? fromRaw = null;
            Assert.Equal(raw.Length, LuminPackSerializer.Deserialize(raw.AsSpan(), ref fromRaw));
            Assert.Equal(text, fromRaw!.ToSerializedString());
#if LUMINPACK_NEXT_GENERATOR
            if (ReferenceEquals(zone, TimeZoneInfo.Utc) ||
                TimeZoneInfo.TryFindSystemTimeZoneById(zone.Id, out var system) && (ReferenceEquals(zone, system) ||
                    ReferenceEquals(zone, TimeZoneInfo.Local) && zone.Id == system.Id && zone.HasSameRules(system) &&
                    zone.DisplayName == system.DisplayName && zone.StandardName == system.StandardName && zone.DaylightName == system.DaylightName))
            {
                Assert.Equal((byte[])[1, ..LuminPackSerializer.Serialize(zone.Id)], LuminPackSerializer.Serialize(zone));
                continue;
            }
#endif
            byte[] expected = raw;
            if (text.All(character => character <= 'ÿ'))
            {
                expected = new byte[5 + text.Length];
                WireBytes.WriteInt32LittleEndian(expected.AsSpan(1), (text.Length << 1) | 1);
                for (int i = 0; i < text.Length; i++) expected[5 + i] = (byte)text[i];
            }
            Assert.Equal(expected, LuminPackSerializer.Serialize(zone));
            TimeZoneInfo? copy = null;
            Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(expected.AsSpan(), ref copy));
            Assert.Equal(text, copy!.ToSerializedString());
            // Local time-zone data can include historical details absent from the framework snapshot.
            var expectedRules = ReferenceEquals(zone, TimeZoneInfo.Local) ? TimeZoneInfo.FromSerializedString(text) : zone;
            Assert.True(copy.HasSameRules(expectedRules));
        }
    }

    /// <summary>Reads all four binary profiles and both JSON document encodings without changing the sender's rules.</summary>
    [Fact]
    public void ExplicitProfilesPreserveFullRules()
    {
        var zone = CreateDaylightZone();
        VerifyProfile<LuminPackUtf16LengthOptions>(zone);
        VerifyProfile<LuminPackUtf16TokenOptions>(zone);
        VerifyProfile<LuminPackUtf8LengthOptions>(zone);
        VerifyProfile<LuminPackUtf8TokenOptions>(zone);
        VerifyProfile<LuminPackUtf16LengthOptions>(TimeZoneInfo.Utc);
        VerifyProfile<LuminPackUtf16TokenOptions>(TimeZoneInfo.Utc);
        VerifyProfile<LuminPackUtf8LengthOptions>(TimeZoneInfo.Utc);
        VerifyProfile<LuminPackUtf8TokenOptions>(TimeZoneInfo.Utc);
    }

#if LUMINPACK_NEXT_GENERATOR
    /// <summary>Uses the catalog for its own instances while preserving a same-ID custom snapshot.</summary>
    [Fact]
    public void BinaryCatalogKeepsSystemAndCustomZonesDistinct()
    {
        byte[] utc = LuminPackSerializer.Serialize(TimeZoneInfo.Utc);
        Assert.Equal(new byte[] { 1, 7, 0, 0, 0, (byte)'U', (byte)'T', (byte)'C' }, utc);
        TimeZoneInfo? copy = null;
        Assert.Equal(utc.Length, LuminPackSerializer.Deserialize(utc, ref copy));
        Assert.Same(TimeZoneInfo.Utc, copy);
        using var retained = new LuminBufferWriter(true);
        LuminPackSerializer.Serialize(TimeZoneInfo.Utc, retained);
        Assert.Equal(utc, retained.ToArrayAndReset());

        var custom = TimeZoneInfo.CreateCustomTimeZone(TimeZoneInfo.Utc.Id, TimeSpan.Zero, "Custom display", "Custom standard");
        byte[] customBytes = LuminPackSerializer.Serialize(custom);
        Assert.Equal((byte)0, customBytes[0]);
        Assert.Equal(customBytes.Length, LuminPackSerializer.Deserialize(customBytes, ref copy));
        Assert.Equal(custom.ToSerializedString(), copy!.ToSerializedString());

        var system = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(zone => zone.Id != TimeZoneInfo.Utc.Id &&
            TimeZoneInfo.TryFindSystemTimeZoneById(zone.Id, out var found) && ReferenceEquals(zone, found));
        if (system is not null)
        {
            byte[] bytes = LuminPackSerializer.Serialize(system);
            Assert.Equal((byte)1, bytes[0]);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref copy));
            Assert.Same(system, copy);
        }
    }

    /// <summary>Checks full-record matching, cursor ownership and invalidation of a verified local pair.</summary>
    [Fact]
    public void LocalCatalogTracksClearCachedDataAndRejectsCustomInstances()
    {
        var local = TimeZoneInfo.Local;
        var custom = TimeZoneInfo.CreateCustomTimeZone(local.Id, local.BaseUtcOffset, local.DisplayName, local.StandardName);
        byte[] bytes = LuminPackSerializer.Serialize(local);
        Assert.Equal((byte)0, LuminPackSerializer.Serialize(custom)[0]);
        if (bytes[0] != LuminPackTimeZoneInfoCache.SystemTimeZoneMarker)
            return;

        Assert.Equal((byte[])[1, ..LuminPackSerializer.Serialize(local.Id)], bytes);
        var system = TimeZoneInfo.FindSystemTimeZoneById(local.Id);
        TimeZoneInfo? target = custom;
        byte[] window = [9, ..bytes, 11];
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(window.AsSpan(1), ref target));
        Assert.Same(system, target);
        for (int length = 0; length < bytes.Length; ++length)
        {
            target = custom;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(window.AsSpan(1, length), ref target));
            Assert.Same(custom, target);
        }

        TimeZoneInfo.ClearCachedData();
        var current = TimeZoneInfo.FindSystemTimeZoneById(local.Id);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref target));
        Assert.Same(current, target);
        Assert.Equal((byte)0, LuminPackSerializer.Serialize(custom)[0]);
        if (!ReferenceEquals(local, TimeZoneInfo.Local) && !ReferenceEquals(local, current) &&
            !ReferenceEquals(local, TimeZoneInfo.Utc))
            Assert.Equal((byte)0, LuminPackSerializer.Serialize(local)[0]);
    }

    /// <summary>Checks every byte of a compact one-word record before committing the input cursor.</summary>
    [Fact]
    public void ShortSystemProbeRequiresTheWholeCanonicalRecord()
    {
        byte[] bytes = LuminPackSerializer.Serialize(TimeZoneInfo.Utc);
        for (int index = 0; index < bytes.Length; ++index)
        {
            byte[] changed = (byte[])bytes.Clone();
            changed[index] ^= 0x80;
            Span<byte> buffer = changed;
            var reader = new LuminPackReader(ref buffer);
            Assert.False(LuminPackTimeZoneInfoCache.TryReadShortSystemTimeZone<LuminPackUtf16LengthOptions>(ref reader, out _));
            Assert.Equal(0, reader.Position);
        }
        Span<byte> input = bytes;
        var other = new LuminPackReader(ref input);
        Assert.False(LuminPackTimeZoneInfoCache.TryReadShortSystemTimeZone<LuminPackUtf8LengthOptions>(ref other, out _));
        Assert.Equal(0, other.Position);
        TimeZoneInfo? otherZone = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes.AsSpan(), ref otherZone));
        Assert.Same(TimeZoneInfo.Utc, otherZone);
    }

    /// <summary>Leaves the caller's zone intact when a catalog reference cannot be resolved.</summary>
    [Fact]
    public void InvalidCatalogReferencesLeaveTheTargetUntouched()
    {
        var sentinel = CreateZone("CatalogSentinel");
        TimeZoneInfo? copy = sentinel;
        byte[] missing = [1, ..LuminPackSerializer.Serialize("LuminPack/Missing-Catalog-Zone-79b21bfd")];
        Assert.Throws<TimeZoneNotFoundException>(() => LuminPackSerializer.Deserialize(missing, ref copy));
        Assert.Same(sentinel, copy);
        byte[] empty = [1, ..LuminPackSerializer.Serialize(string.Empty)];
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(empty, ref copy));
        Assert.Same(sentinel, copy);
    }
#endif

    /// <summary>Distinguishes same-ID snapshots with different offsets and names, including equal-length collisions.</summary>
    [Fact]
    public void CompleteContentDeterminesCacheIdentity()
    {
        string id = "Cache/SameId";
        var first = TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(2), "Display A", "Standard A");
        var second = TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(3), "Display B", "Standard B");
        Assert.Equal(first.ToSerializedString().Length, second.ToSerializedString().Length);
        byte[] a = LuminPackSerializer.Serialize(first), b = LuminPackSerializer.Serialize(second);
        for (int i = 0; i < 20; i++)
        {
            TimeZoneInfo? copy = null;
            LuminPackSerializer.Deserialize(a.AsSpan(), ref copy);
            Assert.Equal(first.ToSerializedString(), copy!.ToSerializedString());
            LuminPackSerializer.Deserialize(b.AsSpan(), ref copy);
            Assert.Equal(second.ToSerializedString(), copy!.ToSerializedString());
        }
    }

    /// <summary>Checks cached publication after every truncated prefix and malformed snapshot.</summary>
    [Fact]
    public void TruncatedRecordsNeverPublishCachedValues()
    {
        var zone = CreateZone("Truncated");
        byte[] bytes = LuminPackSerializer.Serialize(zone);
        TimeZoneInfo? warm = null;
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref warm);
        var sentinel = CreateZone("Sentinel");
        for (int length = 0; length < bytes.Length; length++)
        {
            TimeZoneInfo? destination = sentinel;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, length), ref destination));
            Assert.Same(sentinel, destination);
        }
        byte[] malformed = [0, 3, 0, 0, 0, 1, 2, 3];
        TimeZoneInfo? result = sentinel;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(malformed.AsSpan(), ref result));
        Assert.Same(sentinel, result);
        for (int i = 0; i < 2; i++)
            Assert.Throws<System.Runtime.Serialization.SerializationException>(() => LuminPackTimeZoneInfoCache.Parse("invalid snapshot"));
    }

    /// <summary>Retains null framing, null publication and a present object's immutable sharing.</summary>
    [Fact]
    public void NullAndImmutableReuseRemainDistinct()
    {
        TimeZoneInfo? absent = null;
        Assert.Equal(new byte[] { 255 }, LuminPackSerializer.Serialize(absent!));
        TimeZoneInfo? destination = TimeZoneInfo.Utc;
        Assert.Equal(1, LuminPackSerializer.Deserialize(new byte[] { 255 }.AsSpan(), ref destination));
        Assert.Null(destination);
        var zone = CreateZone("Shared");
        byte[] bytes = LuminPackSerializer.Serialize(zone);
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref destination);
        TimeZoneInfo? second = null;
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref second);
        Assert.Same(destination, second);
        string json = LuminPackSerializer.SerializeJson(absent!);
        LuminPackSerializer.DeserializeJson(json, ref second);
        Assert.Null(second);
    }

    /// <summary>Checks both cache boundaries, collisions, eviction and reuse across the three input encodings.</summary>
    [Fact]
    public void ExtendedSnapshotsShareOneIndependentSlot()
    {
        var shortZone = CreateSizedZone(256, 's');
        var first = CreateSizedZone(257, 'a');
        var second = CreateSizedZone(257, 'b');
        var wide = CreateSizedZone(4096, '\u754c');
        var oversized = CreateSizedZone(4097, 'x');
        var small = ReadSharedSnapshot(shortZone);
        var original = ReadSharedSnapshot(first);
        var distinct = ReadSharedSnapshot(second);
        Assert.NotSame(original, distinct);
        Assert.NotSame(original, ReadSharedSnapshot(first));
        var retained = ReadSharedSnapshot(wide);
        Assert.NotSame(LuminPackTimeZoneInfoCache.Parse(oversized.ToSerializedString()),
            LuminPackTimeZoneInfoCache.Parse(oversized.ToSerializedString()));
        Assert.Throws<System.Runtime.Serialization.SerializationException>(() =>
            LuminPackTimeZoneInfoCache.Parse(new string('x', 4096)));

        byte[] bytes = LuminPackSerializer.Serialize(wide);
        TimeZoneInfo? target = small;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
        Assert.Same(small, target);
        Assert.Same(retained, ReadSharedSnapshot(wide));
        Assert.Same(small, ReadSharedSnapshot(shortZone));
    }

    /// <summary>Checks that repeated binary and JSON reads share the complete immutable snapshot.</summary>
    /// <param name="source">The custom zone with known text.</param>
    /// <returns>The cached instance.</returns>
    private static TimeZoneInfo ReadSharedSnapshot(TimeZoneInfo source)
    {
        byte[] record = LuminPackSerializer.Serialize(source);
        TimeZoneInfo? binary = null, chars = null, bytes = null;
        Assert.Equal(record.Length, LuminPackSerializer.Deserialize(record.AsSpan(), ref binary));
        Assert.Equal(source.ToSerializedString(), binary!.ToSerializedString());
        string json = LuminPackSerializer.SerializeJson(source);
        LuminPackSerializer.DeserializeJson(json, ref chars);
        Assert.Same(binary, chars);
        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        LuminPackSerializer.DeserializeJson<TimeZoneInfo, LuminPackUtf8LengthOptions>(utf8, ref bytes);
        Assert.Same(binary, bytes);
        return binary;
    }

    /// <summary>Creates a custom zone of a precise serialized length, differing near the end of its text.</summary>
    /// <param name="length">The total UTF-16 length of the record text.</param>
    /// <param name="suffix">A character distinguishing equal-length snapshots.</param>
    /// <returns>A source with a long display name and a fixed identifier.</returns>
    private static TimeZoneInfo CreateSizedZone(int length, char suffix)
    {
        const string id = "Cache/Sized";
        const string standard = "Standard";
        int prefix = TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.Zero, "x", standard).ToSerializedString().Length;
        var zone = TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.Zero,
            new string(suffix > 255 ? suffix : 'x', length - prefix) + suffix, standard);
        Assert.Equal(length, zone.ToSerializedString().Length);
        return zone;
    }

    /// <summary>Parses oversized values completely while keeping their text out of the bounded read cache.</summary>
    [Fact]
    public void OversizedSnapshotsAreNotAdmitted()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Cache/Large", TimeSpan.Zero, new string('x', 9000), "Standard");
        byte[] bytes = LuminPackSerializer.Serialize(zone);
        TimeZoneInfo? first = null, second = null;
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref first);
        LuminPackSerializer.Deserialize(bytes.AsSpan(), ref second);
        Assert.NotSame(first, second);
        Assert.Equal(zone.ToSerializedString(), second!.ToSerializedString());
        var entries = (Array)typeof(LuminPackTimeZoneInfoCache).GetField("Entries", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.Equal(8, entries.Length);
        foreach (LuminPackTimeZoneInfoCache.Entry? entry in entries) if (entry is not null) Assert.InRange(entry.Text.Length, 0, 256);
        Assert.DoesNotContain(typeof(LuminPackTimeZoneInfoCache).GetFields(BindingFlags.Static | BindingFlags.NonPublic),
            field => field.IsDefined(typeof(ThreadStaticAttribute), false));
    }

    /// <summary>Does not keep a source instance alive through its writer-text cache.</summary>
    [Fact]
    public void WriterKeysAreWeak()
    {
        WeakReference source = CreateWeakWriterKey();
        for (int i = 0; i < 10 && source.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        Assert.False(source.IsAlive);
    }

    /// <summary>Delays weak-table admission without trusting a fingerprint as snapshot identity.</summary>
    [Fact]
    public void WriterAdmissionDoesNotTrustFingerprints()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var table = (ConditionalWeakTable<TimeZoneInfo, string>)typeof(LuminPackTimeZoneInfoCache).GetField("Texts", flags)!.GetValue(null)!;
        var fingerprints = (int[])typeof(LuminPackTimeZoneInfoCache).GetField("WriterAdmissionFingerprints", flags)!.GetValue(null)!;
        Assert.Equal(64, fingerprints.Length);
        var first = CreateZone("Admission");
        int hash = RuntimeHelpers.GetHashCode(first);
        fingerprints[hash & 63] = hash ^ 1;
        byte[] once = LuminPackSerializer.Serialize(first);
        Assert.False(table.TryGetValue(first, out _));
        Assert.Equal(once, LuminPackSerializer.Serialize(first));
        Assert.True(table.TryGetValue(first, out string? stored));
        Assert.Same(stored, LuminPackTimeZoneInfoCache.GetText(first));
        var other = CreateZone("OtherAdmission");
        int otherHash = RuntimeHelpers.GetHashCode(other);
        fingerprints[otherHash & 63] = otherHash;
        Assert.Equal(other.ToSerializedString(), LuminPackTimeZoneInfoCache.GetText(other));
        Assert.True(table.TryGetValue(other, out _));
    }

    /// <summary>Publishes complete entries under concurrent misses, eviction and repeated reads.</summary>
    [Fact]
    public void ConcurrentEvictionPreservesExactSnapshots()
    {
        Parallel.For(0, 8, worker =>
        {
            var zone = worker < 4 ? CreateZone("Worker" + worker) : CreateSizedZone(512, (char)('a' + worker));
            byte[] record = LuminPackSerializer.Serialize(zone);
            string expected = zone.ToSerializedString();
            for (int i = 0; i < 500; i++)
            {
                TimeZoneInfo? value = null;
                Assert.Equal(record.Length, LuminPackSerializer.Deserialize(record.AsSpan(), ref value));
                Assert.Equal(expected, value!.ToSerializedString());
            }
        });
    }

    /// <summary>Creates a custom snapshot distinct from the platform's registered zones.</summary>
    /// <param name="suffix">The unique fixture identity.</param>
    /// <returns>An immutable custom zone.</returns>
    private static TimeZoneInfo CreateZone(string suffix)
        => TimeZoneInfo.CreateCustomTimeZone("Cache/" + suffix, TimeSpan.FromMinutes(345), "Custom Display", "Custom Standard");

    /// <summary>Creates a snapshot containing a floating transition rule and a non-hour daylight delta.</summary>
    /// <returns>An immutable custom daylight-saving zone.</returns>
    private static TimeZoneInfo CreateDaylightZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 11, 1, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromMinutes(45), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("Cache/DST", TimeSpan.FromHours(2), "Display", "Standard", "Daylight", [rule]);
    }

    /// <summary>Warms a weak writer key outside the collecting test's stack frame.</summary>
    /// <returns>The source key's weak observation.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateWeakWriterKey()
    {
        var zone = CreateZone("Weak");
        for (int i = 0; i < 3; i++) _ = LuminPackSerializer.Serialize(zone);
        return new WeakReference(zone);
    }

    /// <summary>Verifies a complete snapshot through a stateless binary and JSON profile.</summary>
    /// <typeparam name="TProfile">The compile-time encoding and recording policy.</typeparam>
    /// <param name="zone">The complete source snapshot.</param>
    private static void VerifyProfile<TProfile>(TimeZoneInfo zone) where TProfile : struct, ILuminPackOptions
    {
        byte[] bytes = LuminPackSerializer.Serialize<TimeZoneInfo, TProfile>(zone);
        TimeZoneInfo? copy = null;
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<TimeZoneInfo, TProfile>(bytes.AsSpan(), ref copy));
        Assert.Equal(zone.ToSerializedString(), copy!.ToSerializedString());
        string json = LuminPackSerializer.SerializeJson<TimeZoneInfo, TProfile>(zone);
        copy = null;
        LuminPackSerializer.DeserializeJson<TimeZoneInfo, TProfile>(json, ref copy);
        Assert.Equal(zone.ToSerializedString(), copy!.ToSerializedString());
    }
}
