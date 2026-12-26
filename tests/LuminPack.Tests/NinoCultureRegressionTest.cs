#if LUMINPACK_NEXT_GENERATOR
using System.Globalization;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies untrusted binary reads resolve only platform-enumerated culture names.</summary>
[Collection(nameof(RuntimeStateCollection))]
public class NinoCultureRegressionTest
{
    /// <summary>Checks installed cultures and case-insensitive names through the concrete root.</summary>
    [Fact]
    public void UntrustedCultureReadsKeepPlatformCulturesAndAliases()
    {
        CultureInfo? target = null;
        foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.AllCultures).Append(CultureInfo.InvariantCulture))
        {
            byte[] bytes = LuminPackSerializer.Serialize(culture);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Equal(culture.Name, target!.Name);
        }

        foreach (string name in new[] { "en-us", "zh-CN", "zh-TW" })
        {
            var expected = CultureInfo.GetCultureInfo(name);
            byte[] bytes = NameRecord(name);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Same(expected, target);
        }
    }

    /// <summary>Rejects a non-enumerated name at both a concrete root and a generated member.</summary>
    [Fact]
    public void UntrustedCultureReadsRejectNonEnumeratedNames()
    {
        byte[] bytes = NameRecord("en-US-x-test");
        CultureInfo? target = CultureInfo.GetCultureInfo("en-US");
        var original = target;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Same(original, target);

        byte[] memberBytes = [1, .. bytes];
        CultureRecord? record = null;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(memberBytes, ref record));
    }

    /// <summary>Checks an accepted trusted name cannot be admitted to an untrusted read by caching it first.</summary>
    [Fact]
    public void TrustedCultureReadDoesNotAuthorizeTheNameForUntrustedInput()
    {
        byte[] bytes = NameRecord("en-US-x-test");
        byte[] memberBytes = [1, .. bytes];
        TrustedCultureRecord? trusted = null;
        if (Record.Exception(() => CultureInfo.GetCultureInfo("en-US-x-test")) is CultureNotFoundException)
            return;

        Assert.Equal(memberBytes.Length, LuminPackSerializer.Deserialize(memberBytes, ref trusted));
        Assert.Equal(CultureInfo.GetCultureInfo("en-US-x-test").Name, trusted!.Culture!.Name);

        var target = trusted.Culture;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
    }

    /// <summary>Checks changed names, every truncated window and nested string limits after repeated hits.</summary>
    [Fact]
    public void CachedCultureValidatesTheCompleteInput()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var bytes = NameRecord(culture.Name);
        for (int i = 0; i < 5; ++i)
            Assert.Same(culture, LuminPackSerializer.Deserialize<CultureInfo>(bytes));
        for (int end = 0; end < bytes.Length; ++end)
        {
            CultureInfo? destination = culture;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, end), ref destination));
            Assert.Same(culture, destination);
        }
        byte[] nested = [1, .. bytes];
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<LimitedCultureRecord>(nested));
        var other = CultureInfo.GetCultureInfo("en-GB");
        Assert.Same(other, LuminPackSerializer.Deserialize<CultureInfo>(NameRecord(other.Name)));
        Assert.Same(culture, LuminPackSerializer.Deserialize<CultureInfo>(bytes));
    }

#if NET10_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks that an unchecked warm name cannot satisfy a checked read or survive a framework reset.</summary>
    [Fact]
    public void CompactCultureProbeRequiresCheckedNameAndCurrentTable()
    {
        var bytes = NameRecord("en-US");
        _ = LuminPack.Code.LuminPackCultureInfoCache.ResolveCulture("fr-FR");
        var culture = LuminPack.Code.LuminPackCultureInfoCache.ResolveCulture("en-US");
        _ = LuminPack.Code.LuminPackCultureInfoCache.ResolveCulture("en-US");
        Assert.False(Matches(bytes, true));
        if (!Matches(bytes, false))
            return;

        _ = LuminPack.Code.LuminPackCultureInfoInput.ResolveCulture("en-US");
        Assert.True(Matches(bytes, true));
        for (int i = 0; i < bytes.Length; ++i)
        {
            bytes[i] ^= 0x40;
            Assert.False(Matches(bytes, true));
            bytes[i] ^= 0x40;
        }
        CultureInfo.InvariantCulture.ClearCachedData();
        Assert.False(Matches(bytes, true));
        Assert.Same(CultureInfo.GetCultureInfo("en-US"), LuminPackSerializer.Deserialize<CultureInfo>(bytes));

        bool Matches(Span<byte> span, bool check)
        {
            var reader = new LuminPack.Core.LuminPackReader(ref span);
            bool matched = LuminPack.Code.LuminPackCultureInfoCache.TryReadCachedCulture<LuminPack.Option.LuminPackUtf16LengthOptions>(
                ref reader, check, out var result);
            Assert.Equal(matched ? bytes.Length : 0, reader.Position);
            Assert.Same(matched ? culture : null, result);
            return matched;
        }
    }
#endif

    /// <summary>Constrains a culture's name below the width of a typical compact record.</summary>
    [LuminPackable, LuminPackOption(MaxStringLength = 3)]
    public sealed class LimitedCultureRecord
    {
        public CultureInfo? Culture;
    }

    /// <summary>Encodes a culture's present marker and its existing binary string wire value.</summary>
    /// <param name="name">The wire culture name.</param>
    /// <returns>The binary culture record.</returns>
    private static byte[] NameRecord(string name) => [0, .. LuminPackSerializer.Serialize(name)];

    /// <summary>Provides an implicitly untrusted culture member.</summary>
    [LuminPackable]
    public sealed class CultureRecord
    {
        public CultureInfo? Culture;
    }

    /// <summary>Provides an explicitly trusted culture member.</summary>
    [LuminPackable, LuminPackOption(UntrustedData = false)]
    public sealed class TrustedCultureRecord
    {
        public CultureInfo? Culture;
    }
}
#endif
