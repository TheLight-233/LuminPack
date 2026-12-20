using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Security;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Verifies version masking, count validation and fallback in the portable asset.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class SimdHookTest : IDisposable
{
    private static int _unicode, _guid, _flags, _zero, _invert, _hash;

    /// <summary>Clears the process-wide table after a test.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Older registrations cannot invoke appended slots. Invalid counts resume the scalar reader.</summary>
    /// <param name="version">The advertised table version.</param>
    [Theory]
    [InlineData(2u)]
    [InlineData(5u)]
    [InlineData(6u)]
    [InlineData(7u)]
    public void DeclinedOperationsKeepOriginalResults(uint version)
    {
        _unicode = _guid = _flags = _zero = _invert = _hash = 0;
        LuminPackBurst.Register(new LuminPackBurst.KernelTable
        {
            Version = version, JsonUnicode = &Unicode, JsonGuid = &GuidToken,
            ValidateBooleans = &Flags, IsZeroMagnitude = &Zero, ComplementMagnitude = &Invert, XxHash3Accumulate = &Hash
        });
        const string escaped = "\"\\u0041\\u0042\\u0043\\u0044\"";
        const string token = "00112233-4455-6677-8899-aabbccddeeff";
        using var state = new LuminPackReaderOptionalState();
        ReadOnlySpan<byte> input = Encoding.UTF8.GetBytes(escaped);
        var reader = new LuminPackJsonReader(ref input, state);
        Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
        Assert.Equal("ABCD", Encoding.UTF8.GetString(reader.ReadStringUtf8<LuminPackUtf8LengthOptions>()));
        input = Encoding.Unicode.GetBytes(escaped);
        reader = new LuminPackJsonReader(ref input, state);
        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
        Assert.Equal("ABCD", new string(reader.ReadStringUtf16<LuminPackUtf16LengthOptions>()));
        input = Encoding.UTF8.GetBytes("\"" + token + "\"");
        reader = new LuminPackJsonReader(ref input, state);
        Assert.True(reader.Read<LuminPackUtf8LengthOptions>());
        Assert.Equal(new Guid(token), reader.ReadCommonQuotedScalar<Guid, LuminPackUtf8LengthOptions>());
        input = Encoding.Unicode.GetBytes("\"" + token + "\"");
        reader = new LuminPackJsonReader(ref input, state);
        Assert.True(reader.Read<LuminPackUtf16LengthOptions>());
        Assert.Equal(new Guid(token), reader.ReadCommonQuotedScalar<Guid, LuminPackUtf16LengthOptions>());

        byte[] storage = new byte[513];
        Assert.True(LuminPackInputPolicy.AreCanonicalBooleans(storage.AsSpan(0, 127)));
        Assert.Equal(0, _flags);
        Assert.True(LuminPackInputPolicy.AreCanonicalBooleans(storage));
        storage[^1] = 255;
        Assert.False(LuminPackInputPolicy.AreCanonicalBooleans(storage));
        LuminPackMarshal.ReadBigInteger(storage, out BigInteger power);
        Assert.Equal(new BigInteger(storage), power);
        storage[0] = 42;
        LuminPackMarshal.ReadBigInteger(storage, out BigInteger number);
        Assert.Equal(new BigInteger(storage), number);

        byte[] data = new byte[1026];
        for (int i = 0; i < data.Length; i++)
            data[i] = unchecked((byte)(i * 109 + (i >> 3)));
        Assert.Equal(0x8BCB7A0863EF91CFUL, LuminPack.Internal.XxHash3.Hash64Utf8(data.AsSpan(1, 240)));
        Assert.Equal(0, _hash);
        Assert.Equal(0xEFFD0DAE7A6E74B4UL, LuminPack.Internal.XxHash3.Hash64Utf8(data.AsSpan(1)));

        int active = version >= 7 ? 1 : 0;
        Assert.Equal(2 * active, _unicode);
        Assert.Equal(2 * active, _guid);
        Assert.Equal(2 * active, _flags);
        Assert.Equal(active, _zero);
        Assert.Equal(active, _invert);
        Assert.Equal(active, _hash);
    }

    private static uint _decodeFlags;

    /// <summary>Only new tables can see the private-output bit, and only for fresh string storage.</summary>
    /// <param name="version">Table version.</param>
    [Theory]
    [InlineData(6u)]
    [InlineData(7u)]
    public void PrivateDecodeIsRestrictedToExactStrings(uint version)
    {
        LuminPackBurst.Register(new LuminPackBurst.KernelTable { Version = version, Utf8Decode = &DeclineDecode });
        string value = new string('x', 50) + "\u4e2d\ud83d\ude04";
        byte[] input = Encoding.UTF8.GetBytes(value);
        _decodeFlags = 0;
        Assert.Equal(value, LuminPack.Utility.StringSerializer.DeserializeUtf8(ref input[0], input.Length, value.Length));
        Assert.Equal(version == 7 ? 6u : 2u, _decodeFlags);
        _decodeFlags = 0;
        char[] output = new char[value.Length];
        Assert.False(LuminPackBurst.TryDecodeUtf8(input, output, false, true, out _, out _, out _));
        Assert.Equal(2u, _decodeFlags);
    }

    /// <summary>Reports the exact flags and declines before touching the destination.</summary>
    /// <param name="input">Input.</param><param name="length">Bytes.</param>
    /// <param name="output">Destination.</param><param name="capacity">Characters.</param>
    /// <param name="read">Bytes read.</param><param name="written">Characters written.</param>
    /// <param name="flags">Requested policy bits.</param><returns>Minus one.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DeclineDecode(byte* input, int length, char* output, int capacity, int* read, int* written, uint flags)
    {
        _decodeFlags = flags;
        *read = *written = 0;
        return -1;
    }

    /// <summary>Returns an impossible count without modifying the output.</summary>
    /// <param name="source">Input.</param><param name="length">Units.</param><param name="output">Scratch.</param>
    /// <param name="capacity">Available units.</param><param name="step">Unit width.</param><param name="written">Result count.</param>
    /// <returns>The claimed input length.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Unicode(byte* source, int length, byte* output, int capacity, int step, int* written)
    {
        _unicode++;
        *written = step == 1 ? capacity + 1 : 5;
        return 24;
    }

    /// <summary>Declines a GUID.</summary><param name="source">Input.</param><param name="length">Length.</param>
    /// <param name="step">Unit width.</param><param name="output">Result.</param><returns>Zero.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int GuidToken(byte* source, int length, int step, byte* output) { _guid++; return 0; }

    /// <summary>Declines a Boolean check.</summary><param name="source">Input.</param><param name="length">Bytes.</param><returns>Minus one.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Flags(byte* source, int length) { _flags++; return -1; }

    /// <summary>Declines a magnitude check.</summary><param name="source">Input.</param><param name="length">Bytes.</param><returns>Minus one.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Zero(byte* source, int length) { _zero++; return -1; }

    /// <summary>Declines a complement.</summary><param name="source">Input.</param><param name="output">Output.</param>
    /// <param name="length">Bytes.</param><returns>Zero.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Invert(byte* source, byte* output, int length) { _invert++; return 0; }

    /// <summary>Declines a long input without changing the initialized lanes.</summary>
    /// <param name="input">Input.</param><param name="length">Bytes.</param><param name="secret">Secret.</param>
    /// <param name="lanes">Initial accumulators.</param><returns>Zero.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Hash(byte* input, uint length, byte* secret, ulong* lanes) { _hash++; return 0; }
}
