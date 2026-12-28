using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthStrings, LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackUnitTest;

/// <summary>Checks the JSON literal slots on the portable Core asset.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed unsafe class JsonLiteralHookTest : IDisposable
{
    private static int _calls;
    private static int? _result;
    private static bool _collect;

    /// <summary>Resets the global registration before each probe.</summary>
    public JsonLiteralHookTest()
    {
        LuminPackBurst.Clear();
        _calls = 0;
        _result = null;
        _collect = false;
    }

    /// <summary>Releases the test registration.</summary>
    public void Dispose() => LuminPackBurst.Clear();

    /// <summary>Checks version masking, short tokens in large windows, failures and escape resumption.</summary>
    /// <param name="wide">Whether to read UTF-16.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadersKeepValidationAndExactBoundaries(bool wide)
    {
        var encoding = wide ? Encoding.Unicode : Encoding.UTF8;
        string literal = new string('x', 256);
        byte[] json = encoding.GetBytes("\"" + literal + @"\n" + literal + "\"");
        byte[] original = (byte[])json.Clone();
        for (uint version = 2; version <= 6; version++)
        {
            _calls = 0;
            Register(version);
            Assert.Equal(literal + "\n" + literal, Read(json, wide));
            Assert.Equal(version == 6 ? 2 : 0, _calls);
        }
        foreach (int invalid in new[] { -1, -2, int.MaxValue, 1 })
        {
            _result = invalid;
            Assert.Equal(literal + "\n" + literal, Read(json, wide));
        }
        _result = null;
        _collect = true;
        Assert.Equal(literal + "\n" + literal, Read(json, wide));
        Assert.Equal(original, json);
        _collect = false;
        _calls = 0;
        Assert.Equal("abc", Read(encoding.GetBytes("\"abc\"" + literal), wide));
        Assert.Equal(0, _calls);
        foreach (string end in new[] { "", "\u001f\"", "\\", "\\q\"", "\\uD800\"" })
            Assert.Throws<FormatException>(() => Read(encoding.GetBytes("\"" + literal + end), wide));
        if (!wide)
        {
            byte[] invalid = encoding.GetBytes("\"" + literal + "\"");
            invalid[145] = 0xff;
            Assert.Throws<FormatException>(() => Read(invalid, false));
        }
    }

    /// <summary>Checks the exact writer threshold, escaping and fallback for each slot.</summary>
    /// <param name="wide">Whether to write UTF-16 content instead of a UTF-8 property.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritersScanOnlyCompleteWindows(bool wide)
    {
        int minimum = wide ? 64 : 128;
        Register(6);
        string prefix = new string('a', minimum - 1);
        Assert.Equal("\"" + prefix + "\"" + (wide ? "" : ":"), Write(prefix, wide));
        Assert.Equal(0, _calls);
        foreach (int? result in new int?[] { null, -1, int.MaxValue, 0 })
        {
            _calls = 0;
            _result = result;
            Assert.Equal("\"" + prefix + "\\n\"" + (wide ? "" : ":"), Write(prefix + "\n", wide));
            Assert.True(_calls > 0);
        }
    }

    /// <summary>Publishes a copy, then mutates the caller's table.</summary>
    /// <param name="version">Requested ABI.</param>
    private static void Register(uint version)
    {
        var table = new LuminPackBurst.KernelTable { Version = version, JsonLiteralUtf8 = &Scan8, JsonLiteralUtf16 = &Scan16 };
        LuminPackBurst.Register(table);
        table.JsonLiteralUtf8 = null;
        table.JsonLiteralUtf16 = null;
    }

    /// <summary>Reads one string and leaves following input untouched.</summary>
    /// <param name="bytes">Input.</param><param name="wide">Encoding selector.</param><returns>Decoded text.</returns>
    private static string Read(byte[] bytes, bool wide)
    {
        using var state = new LuminPackReaderOptionalState();
        using (bytes.AsMemory().Pin())
        {
            ReadOnlySpan<byte> input = bytes;
            var reader = new LuminPackJsonReader(ref input, state);
            if (wide)
            {
                reader.Read<LuminPackUtf16LengthOptions>();
                return new string(reader.ReadStringUtf16<LuminPackUtf16LengthOptions>());
            }
            reader.Read<StrictUtf8>();
            return Encoding.UTF8.GetString(reader.ReadStringUtf8<StrictUtf8>());
        }
    }

    /// <summary>Writes to a fixed output window.</summary>
    /// <param name="value">Content.</param><param name="wide">Encoding selector.</param><returns>Encoded token.</returns>
    private static string Write(string value, bool wide)
    {
        using var state = new LuminPackWriterOptionalState();
        Span<byte> output = stackalloc byte[512];
        var writer = new LuminPackJsonWriter(ref output, state);
        if (wide)
            writer.Write<LuminPackUtf16LengthOptions>(value);
        else
            writer.WritePropertyName<LuminPackUtf8LengthOptions>(Encoding.UTF8.GetBytes(value));
        return (wide ? Encoding.Unicode : Encoding.UTF8).GetString(output.Slice(0, writer.Position));
    }

    /// <summary>Scans pinned bytes.</summary>
    /// <param name="p">Input.</param><param name="n">Bytes.</param><returns>Prefix or forced result.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Scan8(byte* p, int n)
    {
        _calls++;
        if (_collect) GC.Collect(2, GCCollectionMode.Forced, true, true);
        int i = 0;
        while (i < n && p[i] >= 32 && p[i] != '"' && p[i] != '\\') i++;
        return _result ?? i;
    }

    /// <summary>Scans pinned characters.</summary>
    /// <param name="p">Input.</param><param name="n">Characters.</param><returns>Prefix or forced result.</returns>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Scan16(char* p, int n)
    {
        _calls++;
        if (_collect) GC.Collect(2, GCCollectionMode.Forced, true, true);
        int i = 0;
        while (i < n && p[i] >= 32 && p[i] != '"' && p[i] != '\\') i++;
        return _result ?? i;
    }
}
