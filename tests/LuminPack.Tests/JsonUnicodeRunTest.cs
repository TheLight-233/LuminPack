using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks grouped Unicode escapes against scalar decoding and raw token boundaries.</summary>
public sealed class JsonUnicodeRunTest
{
    /// <summary>Exercises all UTF-8 widths, adjacent surrogate pairs and partial final groups.</summary>
    [Fact]
    public void UnicodeGroupsPreserveScalarsAndRawText()
    {
        string[] runs =
        {
            @"\u0000\u0022\u005c\u007F",
            @"\u0080\u00fF\u07Fe\u07ff",
            @"\u0800\ud7FF\uE000\uffff",
            @"\uD800\uDC00\uDbFf\uDfFf",
            @"\u0020\u00a0\u4e2d\u000a",
            @"\u0061\uD83D\uDE01\uD83D\uDE02\u0062",
        };
        for (int prefix = 0; prefix < 32; prefix++)
        {
            foreach (string run in runs)
                Check(new string('x', prefix) + run + run + @"\n\u0041" + "\u5C3E");
        }
        foreach (int count in new[] { 20, 21, 22, 5462 })
            Check(string.Concat(Enumerable.Repeat(runs[2], count)) + runs[3]);
    }

    /// <summary>Rejects bad digits, tags and split surrogates before committing a grouped result.</summary>
    [Fact]
    public void InvalidGroupResumesAtTheFirstUncommittedEscape()
    {
        const string group = @"\uABcd\u00ff\uD7FF\u1234";
        for (int i = 0; i < group.Length; i++)
        {
            var damaged = group.ToCharArray();
            if (i % 6 != 0)
            {
                damaged[i] = 'g';
                Reject(group + new string(damaged) + group);
                damaged[i] = (char)(group[i] + 256);
                Reject(group + new string(damaged) + group);
            }
            else
            {
                // A non-backslash is legal literal text and must not be consumed as a tag.
                damaged[i] = (char)(group[i] + 256);
                Check(group + new string(damaged) + group);
                foreach (string invalid in new[] { @"\ud800", @"\udc00" })
                    Reject(group + group.Remove(i, 6).Insert(i, invalid) + group);
            }
        }
        for (int i = 1; i < group.Length; i++)
        {
            if (i % 6 != 0)
                Reject(group + group.Substring(0, i));
        }
    }

    /// <summary>Compares fresh strings, forward-overlapping scratch and borrowed DOM storage.</summary>
    /// <param name="body">The raw JSON string without quotes.</param>
    private static void Check(string body)
    {
        string json = "\"" + body + "\"";
        string expected = JsonSerializer.Deserialize<string>(json)!;
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        Assert.Equal(expected, LuminPackSerializer.DeserializeJson<string, TestStrictUtf8Length>(bytes));
        Assert.Equal(expected, LuminPackSerializer.DeserializeJson<string, TestStrictUtf16Length>(Encoding.Unicode.GetBytes(json)));
        using (var doc = LuminJsonDocument.ParseBorrowed(bytes))
        {
            Assert.Equal(expected, doc.RootElement.GetString());
            Assert.Equal(json, doc.RootElement.GetRawText());
        }

        using var state = new LuminPackReaderOptionalState();
        Span<byte> input = bytes;
        var reader = new LuminPackJsonReader(ref input, state);
        reader.Utf8StringScratch = bytes;
        Assert.True(reader.Read<TestStrictUtf8Length>());
        Assert.Equal(expected, Encoding.UTF8.GetString(reader.ReadStringUtf8<TestStrictUtf8Length>()));
        Assert.Equal(bytes.Length, reader.Position);

        char[] chars = json.ToCharArray();
        Span<byte> utf16 = MemoryMarshal.AsBytes(chars.AsSpan());
        var wide = new LuminPackJsonReader(ref utf16, state);
        wide.Utf16StringScratch = chars;
        Assert.True(wide.Read<TestStrictUtf16Length>());
        Assert.Equal(expected, new string(wide.ReadStringUtf16<TestStrictUtf16Length>()));
        Assert.Equal(utf16.Length, wide.Position);
    }

    /// <summary>Checks the strict failure paths for both source encodings.</summary>
    /// <param name="body">A malformed string body.</param>
    private static void Reject(string body)
    {
        string json = "\"" + body + "\"";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string, TestStrictUtf8Length>(bytes));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson<string, TestStrictUtf16Length>(Encoding.Unicode.GetBytes(json)));
        Assert.Throws<FormatException>(() => LuminJsonDocument.ParseBorrowed(bytes));
    }
}
