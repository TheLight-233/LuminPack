using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks that numeric readers retain their bounds and their portable word decoder.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class JsonDigitsHookTest : IDisposable
{
    private static int _windows;

    /// <summary>Removes the temporary registration.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Checks exact input widths and rejection of an impossible sixteen-digit result.</summary>
    /// <param name="version">Registered ABI version.</param>
    /// <param name="expected">Expected window bit mask.</param>
    [Theory]
    [InlineData(8, 0)]
    [InlineData(9, 7)]
    public void ReadsBoundedNumbersWithOptionalBackend(int version, int expected)
    {
        _windows = 0;
        LuminPackBurst.Register(new() { Version = (uint)version, JsonDigits = &Probe });
        const string digits = "1234567890123456";
        byte[] utf8 = Encoding.ASCII.GetBytes(digits);
        Assert.True(LuminPackJsonReader.TryDocumentNumber<byte, long>(utf8, out long number));
        Assert.Equal(1234567890123456L, number);
        Assert.True(LuminPackJsonReader.TryDocumentNumber<char, long>(digits.AsSpan(), out long wide));
        Assert.Equal(number, wide);
        byte[] fraction = Encoding.ASCII.GetBytes("12345.67890123456");
        Assert.True(LuminPackJsonReader.TryReadDecimalBlock(ref fraction[0], 5, out ulong result));
        Assert.Equal((ulong)number, result);
        Assert.Equal(expected, _windows);
        _windows = 0;
        Assert.True(LuminPackJsonReader.TryDocumentNumber<byte, long>(utf8.AsSpan(0, 15), out _));
        Assert.Equal(0, _windows);
        fraction[16] = 0xff;
        Assert.False(LuminPackJsonReader.TryReadDecimalBlock(ref fraction[0], 5, out _));
        Assert.False(LuminPackJsonReader.TryDocumentNumber<char, long>("123456789012345\u0136".AsSpan(), out _));
        Assert.True(LuminPackJsonReader.TryDocumentNumber<char, ulong>("18446744073709551615".AsSpan(), out ulong maximum));
        Assert.Equal(ulong.MaxValue, maximum);
        Assert.False(LuminPackJsonReader.TryDocumentNumber<char, ulong>("18446744073709551616".AsSpan(), out _));
    }

    /// <summary>Records the input shape and returns an out-of-range magnitude.</summary>
    /// <param name="input">Input window.</param><param name="length">Bytes.</param>
    /// <param name="point">Point position.</param><param name="result">Output magnitude.</param>
    /// <returns>A nominal success that Core must reject.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Probe(byte* input, int length, int point, ulong* result)
    {
        _windows |= (length, point) switch
        {
            (16, -1) => 1,
            (32, -1) => 2,
            (17, 5) when input[point] == '.' => 4,
            _ => 8
        };
        *result = 10000000000000000UL;
        return 1;
    }
}
