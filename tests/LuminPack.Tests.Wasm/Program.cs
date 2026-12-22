using System.Runtime.CompilerServices;
using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Wasm;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Security;
using LuminPack.Utility;
using Strict = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions,
    LuminPack.Option.LuminPackGeneralFormat, LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

#if EXPECT_SIMD
const bool accelerated = true;
#else
const bool accelerated = false;
#endif
int checks = 0;
Check(RuntimeInformation.ProcessArchitecture == Architecture.Wasm && Unsafe.SizeOf<IntPtr>() == 4);
Check(PackedSimd.IsSupported == accelerated && Vector128.IsHardwareAccelerated == accelerated);
Check(Simd128.CanShuffle == accelerated);
Check(Simd128.CanScanText == accelerated);

// Force wide fixed values through the 32-bit unaligned storage helpers at every byte offset.
for (int offset = 1; offset <= 16; offset++)
{
    var storage = new byte[33];
    storage.AsSpan().Fill(0xA5);
    var wide = new Guid("00112233-4455-6677-8899-aabbccddeeff");
    Check(LuminPackWriter.Write(ref storage[offset], wide) == 16);
    Check(storage.AsSpan(offset, 16).SequenceEqual(wide.ToByteArray()));
    Check(LuminPackReader.Read<Guid>(ref storage[offset]) == wide);
    Check(storage[offset - 1] == 0xA5 && storage[offset + 16] == 0xA5);

    var record = storage.AsSpan(offset, 16);
    var reader = new LuminPackReader(ref record);
    byte[] raw = new byte[18];
    Check(!reader.ReadCanonicalBatch(ref raw[1], 16, 1, 0xFEUL));
    Check(reader.Position == 16 && raw.AsSpan(1, 16).SequenceEqual(record));
    Check(raw[0] == 0 && raw[17] == 0);
}

for (int n = 0; n < 128; n++)
{
    string prefix = new string('x', n);
    string json = "\"" + prefix + @"\uD800\uDC00\uD83D\uDE04\u1234\u3456\u5678\u89AB\n" + "\u4E2D\u65E5\u6587\"";
    string expected = prefix + "\uD800\uDC00\uD83D\uDE04\u1234\u3456\u5678\u89AB\n\u4E2D\u65E5\u6587";
    byte[] inputBytes = Encoding.UTF8.GetBytes(json);
    ReadOnlySpan<byte> bytes = inputBytes;
    ReadOnlySpan<byte> wide = Encoding.Unicode.GetBytes(json);
    using var state = new LuminPackReaderOptionalState();
    var utf8 = new LuminPackJsonReader(ref bytes, state);
    var utf16 = new LuminPackJsonReader(ref wide, state);
    Check(utf8.Read<Strict>() && utf16.Read<LuminPackUtf16LengthOptions>());
    Check(Encoding.UTF8.GetString(utf8.ReadStringUtf8<Strict>()) == expected);
    Check(new string(utf16.ReadStringUtf16<LuminPackUtf16LengthOptions>()) == expected);
    var fresh = new LuminPackJsonReader(ref bytes, state);
    Check(fresh.Read<Strict>());
    string value = null!;
    fresh.Read<Strict>(ref value);
    Check(value == expected);
    using var doc = LuminJsonDocument.ParseBorrowed(inputBytes);
    Check(doc.RootElement.GetString() == expected);

    string name = prefix + "\u4E2D";
    string named = "{\"" + prefix + @"\u4E2D" + "\":1}";
    using var byteDoc = LuminJsonDocument.ParseBorrowed(Encoding.UTF8.GetBytes(named));
    using var charDoc = LuminJsonDocument.Parse(named);
    Check(byteDoc.RootElement.GetProperty(name).GetInt32() == 1);
    Check(charDoc.RootElement.GetProperty(name).GetInt32() == 1);
    string mismatch = n == 0 ? "z" : prefix[..^1] + "z\u4E2D";
    Check(!byteDoc.RootElement.TryGetProperty(mismatch, out _));
    Check(!charDoc.RootElement.TryGetProperty(mismatch, out _));

    byte[] narrow = new byte[n + 8];
    char[] chars = new char[n + 8];
    narrow.AsSpan().Fill(0xff);
    chars.AsSpan().Fill(n % 2 == 0 ? '\u0122' : '\uff5c');
    Check(LuminPackJsonStringScan.IndexOfSpecial(narrow) == -1);
    Check(LuminPackJsonStringScan.IndexOfSpecial(chars) == -1);
    foreach (byte stop in new byte[] { (byte)(n % 32), (byte)'"', (byte)'\\' })
    {
        narrow[n] = stop;
        chars[n] = (char)stop;
        Check(LuminPackJsonStringScan.IndexOfSpecialInRun(narrow) == n);
        Check(LuminPackJsonStringScan.IndexOfSpecialInRun(chars) == n);
        Check(LuminPackJsonStringScan.IndexOfSpecial(narrow.AsSpan(0, n)) == -1);
        Check(LuminPackJsonStringScan.IndexOfSpecial(chars.AsSpan(0, n)) == -1);
    }

    byte[] flags = new byte[n + 1];
    Check(LuminPackInputPolicy.AreCanonicalBooleans(flags));
    flags[n] = 128;
    Check(!LuminPackInputPolicy.AreCanonicalBooleans(flags));

    if (n is >= 4 and <= 32)
    {
        var output = new byte[n];
        Check(ShortAsciiTranscoder.TryEncode(prefix, output, true));
        Check(output.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(prefix)));
        // The non-escaping branch uses two eight-byte stores for lengths 8 through 16.
        var shifted = new byte[n + 2];
        shifted.AsSpan().Fill(0xA5);
        Check(ShortAsciiTranscoder.TryEncode(prefix, shifted.AsSpan(1, n), false));
        Check(shifted[0] == 0xA5 && shifted[n + 1] == 0xA5 && shifted.AsSpan(1, n).SequenceEqual(output));
        shifted.AsSpan().Fill(0xA5);
        Check(!ShortAsciiTranscoder.TryEncode(prefix, shifted.AsSpan(1, n - 1), false));
        Check(shifted.AsSpan().IndexOfAnyExcept((byte)0xA5) < 0);
        foreach (char invalid in "\n\"\\\u00FF\u8000")
        {
            output.AsSpan().Fill(0xaa);
            Check(!ShortAsciiTranscoder.TryEncode(prefix[..^1] + invalid, output, true));
            Check(output.AsSpan().IndexOfAnyExcept((byte)0xaa) < 0);
        }
    }

    if (n > 0)
    {
        foreach (char ch in "x\u4E2D")
        {
            string record = new string(ch, n);
            byte[] payload = Encoding.UTF8.GetBytes(record);
            byte[] encoded = new byte[n * 3];
            Check(StringSerializer.EncodeUtf8Record(record, encoded, out int size) == System.Buffers.OperationStatus.Done);
            Check(encoded.AsSpan(0, size).SequenceEqual(payload));
            Check(StringSerializer.MatchesUtf8Record(payload, record));
            Check(StringSerializer.DeserializeUtf8(ref payload[0], payload.Length, n) == record);
        }
    }

    if (Simd128.CanShuffle && n >= 8)
    {
        string text = new string('\u4E2D', n);
        byte[] input = Encoding.UTF8.GetBytes(text);
        var decoded = new char[n];
        Check(Utf8Runs.DecodeTriples(input, decoded) == n && new string(decoded) == text);
        byte[] output = new byte[input.Length];
        Check(Utf8Runs.EncodeTriples(text, ref output[0]) == n && output.AsSpan().SequenceEqual(input));
        input[^1] = 0xff;
        Check(Utf8Runs.DecodeTriples(input, decoded) < n);
    }
}

string array = "[" + string.Join(",", System.Linq.Enumerable.Repeat("\"a\\\"b,{}[]\"", 129)) + "]";
ReadOnlySpan<byte> array8 = Encoding.UTF8.GetBytes(array);
ReadOnlySpan<byte> array16 = Encoding.Unicode.GetBytes(array);
var scan8 = new LuminPackJsonReader(ref array8, null!);
var scan16 = new LuminPackJsonReader(ref array16, null!);
Check(scan8.Read<LuminPackUtf8LengthOptions>() && scan8.GetArrayLengthHint<LuminPackUtf8LengthOptions>() == 129);
Check(scan16.Read<LuminPackUtf16LengthOptions>() && scan16.GetArrayLengthHint<LuminPackUtf16LengthOptions>() == 129);

var guid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
ReadOnlySpan<byte> narrowGuid = Encoding.UTF8.GetBytes("\"" + guid + "\"");
ReadOnlySpan<byte> wideGuid = Encoding.Unicode.GetBytes("\"" + guid + "\"");
using var guidState = new LuminPackReaderOptionalState();
var narrowReader = new LuminPackJsonReader(ref narrowGuid, guidState);
var wideReader = new LuminPackJsonReader(ref wideGuid, guidState);
Check(narrowReader.Read<LuminPackUtf8LengthOptions>() && wideReader.Read<LuminPackUtf16LengthOptions>());
Check(narrowReader.ReadQuotedScalar<Guid, LuminPackUtf8LengthOptions>() == guid);
Check(wideReader.ReadQuotedScalar<Guid, LuminPackUtf16LengthOptions>() == guid);

int[] from = [0, 1, 2, 3, 6, 7];
int[] to = [2, 3, 4, 5, 0, 1];
var layout = new LuminLayout(from, 8, to, 6);
var scalar = new LuminLayout(from, 8, to, 6, false);
for (int n = 1; n <= 250; n++)
{
    byte[] input = new byte[8 * n], actual = new byte[6 * n], expected = new byte[6 * n];
    new Random(n).NextBytes(input);
    layout.Convert(ref input[0], ref actual[0], n);
    scalar.Convert(ref input[0], ref expected[0], n);
    Check(expected.AsSpan().SequenceEqual(actual));
}
Console.WriteLine($"Passed {checks} browser-wasm checks with SIMD={PackedSimd.IsSupported}.");

void Check(bool passed)
{
    if (!passed)
        throw new InvalidOperationException($"Check {checks + 1} failed.");
    checks++;
}
