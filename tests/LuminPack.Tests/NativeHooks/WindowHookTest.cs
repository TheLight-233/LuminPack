using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Core;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises ABI 11 publication, bounded results and fallback against netstandard Core.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class WindowHookTest : IDisposable
{
    private static int _calls;

    /// <summary>Releases native callbacks between tests.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Checks that older tables ignore appended pointers and invalid widths never move the cursor.</summary>
    /// <param name="version">Published table version.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public void InvalidWindowsKeepTheManagedResult(int version)
    {
        _calls = 0;
        var table = new LuminPackBurst.KernelTable
        {
            Version = (uint)version,
            Utf16Record = &Record,
            JsonShortString = &Short,
            JsonEscaped = &Escapes,
            JsonUnescape = &Unescape
        };
        LuminPackBurst.Register(table);
        table.Utf16Record = null;
        const string text = "compact Latin-1 record";
        byte[] output = new byte[2 * text.Length + 2];
        int header = StringSerializer.WriteUtf16RecordPayload(ref output[1], text);
        Assert.Equal(2 * text.Length + 1, header);
        Assert.Equal(text, System.Text.Encoding.ASCII.GetString(output, 1, text.Length));
        Assert.Equal(0, output[0]);
        Assert.Equal(0, output[text.Length + 1]);

        ReadOnlySpan<byte> body = "a sufficiently long string with a closing quote\""u8;
        Assert.Equal(0, LuminPackBurst.ShortDocumentToken(body, false));
        int probe = 16;
        Assert.Equal(0, LuminPackBurst.ScanEscapes(body, 1, ref probe));
        Assert.Equal(16, probe);
        Assert.Equal(0, LuminPackBurst.UnescapeJson(body, new byte[body.Length], out int written));
        Assert.Equal(0, written);
        Assert.Equal(version == 10 ? 0 : 4, _calls);
    }

    /// <summary>Simulates a callback returning a header for another string.</summary>
    /// <param name="input">Characters.</param><param name="length">Unit count.</param><param name="output">Payload.</param>
    /// <returns>An invalid header.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Record(ushort* input, int length, byte* output)
    {
        _calls++;
        return 2 * length + 3;
    }

    /// <summary>Reports a closing quote where the input contains a literal character.</summary>
    /// <param name="input">Input.</param><param name="length">Bytes.</param><param name="key">Key indicator.</param>
    /// <returns>A false quote position.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Short(byte* input, int length, int key)
    {
        _calls++;
        return 2;
    }

    /// <summary>Reports an out-of-range escape prefix.</summary>
    /// <param name="input">Input.</param><param name="length">Bytes.</param>
    /// <param name="step">Width.</param><param name="probe">Distance.</param><returns>Too many bytes.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Escapes(byte* input, int length, int step, int* probe)
    {
        _calls++;
        *probe = 0;
        return length + 1;
    }

    /// <summary>Reports an impossible decoded size.</summary>
    /// <param name="input">Input.</param><param name="length">Bytes.</param>
    /// <param name="output">Scratch.</param><param name="written">Claimed output.</param><returns>Bytes consumed.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Unescape(byte* input, int length, byte* output, int* written)
    {
        _calls++;
        *written = length + 1;
        return length;
    }
}
