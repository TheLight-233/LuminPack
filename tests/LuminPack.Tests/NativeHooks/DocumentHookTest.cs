using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks document and comparison dispatch against the portable Core asset.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class DocumentHookTest : IDisposable
{
    private static int _scans, _matches, _comparisons;
    private static bool _invalid;

    /// <summary>Removes the test table.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Confirms that legacy and invalid results leave literal validation and cursors intact.</summary>
    /// <param name="version">ABI version.</param><param name="invalid">Return invalid native offsets.</param>
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(8, true)]
    public void DocumentSlotsAreBounded(int version, bool invalid)
    {
        _scans = _matches = _comparisons = 0;
        _invalid = invalid;
        LuminPackBurst.Register(new()
        {
            Version = (uint)version,
            JsonDocumentUtf8 = &Scan,
            JsonMatchUtf16 = &Match,
            Equal = &Equal
        });
        string prefix = new string('x', 173);
        byte[] source = Encoding.UTF8.GetBytes(prefix + "\u4e2d\"");
        Assert.Equal(source.Length + 1, LuminPackJsonReader.DocumentStringSize(source));
        Assert.True(LuminPackJsonReader.DocumentTextEqualsUtf16(prefix + @"\u4e2d", prefix + "\u4e2d"));
        Assert.False(LuminPackJsonReader.DocumentTextEqualsUtf16(prefix + @"\u4e2d", prefix[..^1] + "z\u4e2d"));
        Assert.Equal(version >= 8, _scans > 0);
        Assert.Equal(version >= 8, _matches > 0);
        int calls = _scans + _matches;
        Assert.Equal(3, LuminPackJsonReader.DocumentStringSize("x\""u8));
        Assert.True(LuminPackJsonReader.DocumentTextEqualsUtf16(@"x\u4e2d", "x\u4e2d"));
        Assert.Equal(calls, _scans + _matches);

        byte[] a = new byte[257], b = new byte[257];
        Assert.True(LuminPackMarshal.MemoryCompare(a.AsSpan(0, 255), b.AsSpan(0, 255)));
        Assert.False(LuminPackMarshal.MemoryCompare(a, b.AsSpan(0, 256)));
        Assert.Equal(0, _comparisons);
        Assert.True(LuminPackMarshal.MemoryCompare(a, b));
        b[^1] = 1;
        Assert.False(LuminPackMarshal.MemoryCompare(a, b));
        Assert.Equal(2, _comparisons);
    }

    /// <summary>Scans an ordinary UTF-8 prefix.</summary><param name="p">Input.</param><param name="n">Bytes.</param>
    /// <param name="high">Possible non-ASCII input.</param><returns>Stop offset.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Scan(byte* p, int n, int* high)
    {
        _scans++;
        *high = 1;
        if (_invalid) return n + 1;
        int i = 0;
        while (i < n && p[i] >= 32 && p[i] != '"' && p[i] != '\\') i++;
        return i == n ? -1 : i;
    }

    /// <summary>Compares literal code units.</summary><param name="p">Input.</param><param name="q">Query.</param>
    /// <param name="n">Units.</param><returns>Length or mismatch.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Match(char* p, char* q, int n)
    {
        _matches++;
        if (_invalid) return 0;
        for (int i = 0; i < n; i++)
        {
            if (p[i] == '\\') return i;
            if (p[i] != q[i]) return -1;
        }
        return n;
    }

    /// <summary>Compares two equal-length byte windows.</summary><param name="p">Input.</param><param name="q">Query.</param>
    /// <param name="n">Bytes.</param><returns>One on equality.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Equal(byte* p, byte* q, uint n)
    {
        _comparisons++;
        return new ReadOnlySpan<byte>(p, (int)n).SequenceEqual(new ReadOnlySpan<byte>(q, (int)n)) ? 1 : 0;
    }
}
