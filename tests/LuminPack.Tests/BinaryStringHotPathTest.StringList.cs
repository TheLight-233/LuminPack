using LuminPack;
using LuminPack.Code;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

[Collection(nameof(RuntimeStateCollection))]
public partial class BinaryStringHotPathTest
{
    /// <summary>Token writers must never split one value into multiple records.</summary>
    /// <param name="text">A string containing a zero code unit.</param>
    [Theory]
    [InlineData("\0")]
    [InlineData("\0first")]
    [InlineData("a\0b")]
    [InlineData("last\0")]
    public void TokenWritersRejectEmbeddedTerminators(string text)
    {
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Serialize<string[], LuminPackUtf8TokenOptions>([text, "next"]));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Serialize<string[], LuminPackUtf16TokenOptions>([text, "next"]));
        CheckTokenWrites<LuminPackUtf8TokenOptions>(text);
        CheckTokenWrites<LuminPackUtf16TokenOptions>(text);
    }

    /// <summary>Checks direct, reserved and snapshot writes before any part of the invalid record is published.</summary>
    /// <typeparam name="TOptions">The binary token profile.</typeparam>
    /// <param name="text">A value containing the terminator.</param>
    private static void CheckTokenWrites<TOptions>(string text) where TOptions : struct, ILuminPackOptions
    {
        using var owner = new LuminPack.Utility.LuminBufferWriter(true);
        var writer = new LuminPackWriter(owner);
        writer.Write<TOptions>("prefix");
        int start = writer.Position;
        for (int mode = 0; mode < 3; mode++)
        {
            Exception? failure = null;
            try
            {
                if (mode == 2)
                    default(TOptions).WriteText(ref writer, text.AsSpan());
                else
                    writer.Write<TOptions>(text, capacityReserved: mode == 1);
            }
            catch (ArgumentException exception) { failure = exception; }
            Assert.NotNull(failure);
            Assert.Equal(start, writer.Position);
        }
    }

    /// <summary>Checks UTF-8 token boundaries, immutable reuse and replacement decoding at each short width.</summary>
    [Fact]
    public void Utf8TokensKeepTheirBoundariesAndReuseSemantics()
    {
        foreach (int length in new[] { 0, 1, 3, 4, 7, 8, 15, 16, 17, 31, 32, 33, 128 })
        foreach (bool malformed in new[] { false, true })
        {
            byte[] bytes = new byte[length + 3];
            bytes.AsSpan(1, length).Fill((byte)'x');
            if (malformed && length > 0)
                bytes[length] = 0xFF;
            bytes[^1] = (byte)'!';
            string expected = System.Text.Encoding.UTF8.GetString(bytes.AsSpan(1, length));
            foreach (string? current in new[] { null, "other", new string(expected.AsSpan()) })
            {
                ReadOnlySpan<byte> input = bytes;
                var reader = new LuminPackReader(ref input) { Position = 1 };
                string? result = reader.Read<LuminPackUtf8TokenOptions>(current);
                Assert.Equal(expected, result);
                Assert.Equal(length + 2, reader.Position);
                Assert.Equal((byte)'!', reader.Read<byte>());
                if (length != 0 && current == expected)
                {
                    if (malformed)
                        Assert.NotSame(current, result);
                    else
                        Assert.Same(current, result);
                }

                input = bytes.AsSpan(0, length + 1);
                reader = new LuminPackReader(ref input) { Position = 1 };
                Exception? error = null;
                try { reader.Read<LuminPackUtf8TokenOptions>(current); }
                catch (Exception failure) { error = failure; }
                Assert.NotNull(error);
                Assert.Contains("terminator", error!.Message);
                Assert.Equal(1, reader.Position);
            }
        }
    }

    /// <summary>Preserves UTF-16 token decoding, reuse and failure positions on unaligned input.</summary>
    [Fact]
    public void Utf16TokensPreserveReuseAndTerminatorBoundaries()
    {
        const string pair = "\U0001F687";
        string pairs = string.Concat(Enumerable.Repeat(pair, 8));
        foreach (int count in new[] { 0, 1, 7, 13, 15, 16, 17, 31, 32, 63, 64 })
        {
            string run = new('a', count);
            foreach (string text in new[] { run, pairs, pair + run + pair, pair + run + pairs,
                pair + run + "\uD800", run + "\uDC00", pair + run + "\uDC00" + pairs })
            {
                byte[] bytes = new byte[1 + text.Length * sizeof(char) + sizeof(char) + 1];
                for (int i = 0; i < text.Length; i++)
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1 + i * sizeof(char)), text[i]);
                bytes[^1] = 42;
                string expected = System.Text.Encoding.Unicode.GetString(bytes.AsSpan(1, text.Length * sizeof(char)));
                foreach (string? current in new[] { null, "previous", new string(text.AsSpan()) })
                {
                    ReadOnlySpan<byte> input = bytes;
                    var reader = new LuminPackReader(ref input) { Position = 1 };
                    string? result = reader.Read<LuminPackUtf16TokenOptions>(current);
                    Assert.Equal(expected, result);
                    Assert.Equal(bytes.Length - 1, reader.Position);
                    Assert.Equal((byte)42, reader.Read<byte>());
                    if (BitConverter.IsLittleEndian && current is not null && text.Length != 0)
                        Assert.Equal(current == text && current == expected, ReferenceEquals(current, result));

                    input = bytes.AsSpan(0, bytes.Length - 2);
                    reader = new LuminPackReader(ref input) { Position = 1 };
                    Exception? error = null;
                    try { reader.Read<LuminPackUtf16TokenOptions>(current); }
                    catch (Exception failure) { error = failure; }
                    Assert.NotNull(error);
                    Assert.Contains("terminator", error!.Message);
                    Assert.Equal(1, reader.Position);
                }
            }
        }
    }

    /// <summary>Reuses well-formed UTF-16 tokens and replaces isolated surrogates in matching list slots.</summary>
    [Fact]
    public void Utf16TokenListReusePreservesSurrogateDecoding()
    {
        var source = new List<string>();
        foreach (int length in new[] { 0, 7, 15, 16, 31, 32, 63, 64, 511 })
        {
            string prefix = new('x', length);
            foreach (string suffix in new[] { "\uD7FF\uE000", "\uD800\uDC00", "\uDBFF\uDFFF",
                "\uD800", "\uDFFF", "\uD800x", "\uDC00\uD800", "\uD800\uDC00\uDBFF" })
                source.Add(prefix + suffix);
        }

        var bytes = LuminPackSerializer.Serialize<List<string>, LuminPackUtf16TokenOptions>(source);
        var target = source.Select(text => new string(text.AsSpan())).ToList();
        string[] candidates = target.ToArray();
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<List<string>, LuminPackUtf16TokenOptions>(bytes, ref target));
        for (int i = 0; i < candidates.Length; i++)
        {
            var raw = System.Runtime.InteropServices.MemoryMarshal.AsBytes(candidates[i].AsSpan());
            string decoded = System.Text.Encoding.Unicode.GetString(raw);
            Assert.Equal(decoded, target[i]);
            if (decoded == candidates[i])
                Assert.Same(candidates[i], target[i]);
            else
                Assert.NotSame(candidates[i], target[i]);
        }
    }

    /// <summary>Checks the generated list reader against the generated producer under all compiled string profiles.</summary>
    [Fact]
    public void GeneratedStringListProfilesKeepWireAndReusableStorage()
    {
        CheckStringListProfile<LuminPackDefaultOptions>();
        CheckStringListProfile<LuminPackUtf8LengthOptions>();
        CheckStringListProfile<LuminPackUtf16LengthOptions>();
        CheckStringListProfile<LuminPackUtf8TokenOptions>();
        CheckStringListProfile<LuminPackUtf16TokenOptions>();
        CheckStringListProfile<LuminPackUtf8VarIntOptions>();
        CheckStringListProfile<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Exercises fresh reads, equal and changed strings, resize and null framing.</summary>
    /// <typeparam name="TOptions">The producer and consumer's shared compiled profile.</typeparam>
    private static void CheckStringListProfile<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        List<string?> source = [null, "", "ascii", "\u00e9\u00ff", "\u4e2d\u6587", "\ud83d\ude03", new('x', 4096)];
        var bytes = LuminPackSerializer.Serialize<List<string?>, TOptions>(source);
        List<string?>? expected = null, actual = null;
        expected = source.Select(text => text is null && default(TOptions).StringRecording == LuminPackStringRecording.Token ? "" : text).ToList();
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<List<string?>, TOptions>(bytes, ref actual));
        Assert.Equal(expected, actual);
        var original = actual;
        var strings = actual!.ToArray();
        LuminPackSerializer.Deserialize<List<string?>, TOptions>(bytes, ref actual);
        Assert.Same(original, actual);
        for (int i = 0; i < strings.Length; i++) Assert.Same(strings[i], actual![i]);
        foreach (int count in new[] { 1, 16, 0, 256 })
        {
            source = Enumerable.Range(0, count).Select(i => (string?) ("changed-" + i)).ToList();
            bytes = LuminPackSerializer.Serialize<List<string?>, TOptions>(source);
            expected = source;
            LuminPackSerializer.Deserialize<List<string?>, TOptions>(bytes, ref actual);
            Assert.Same(original, actual);
            Assert.Equal(expected, actual);
        }
        source = null!;
        bytes = LuminPackSerializer.Serialize<List<string?>, TOptions>(source);
        LuminPackSerializer.Deserialize<List<string?>, TOptions>(bytes, ref actual);
        Assert.Null(actual);
    }

    /// <summary>Matches generated list cursor and partial heap publication at every truncated input boundary.</summary>
    [Fact]
    public void GeneratedStringListFailuresKeepGeneratedPublication()
    {
        List<string?> source = [null, "", "ascii", "\u4e2d\u6587", "\ud83d\ude03"];
        var bytes = LuminPackSerializer.Serialize(source);
        for (int cut = 0; cut <= bytes.Length; cut++)
        foreach (bool reuse in new[] { false, true })
        {
            List<string?>? actual = reuse ? new(source) : null;
            Span<byte> input = bytes.AsSpan(0, cut);
            var candidate = new LuminPackReader(ref input);
            Exception? second = null;
            try { LuminPackSerializer.Deserialize(ref candidate, ref actual); } catch (Exception error) { second = error; }
            if (cut < bytes.Length)
            {
                Assert.NotNull(second);
                Assert.Equal(0, candidate.Position);
                if (reuse) Assert.Equal(source, actual);
            }
            else
            {
                Assert.Null(second);
                Assert.Equal(bytes.Length, candidate.Position);
                Assert.Equal(source, actual);
            }
        }
        List<string?> changed = ["new-first", "new-second"];
        List<string?>? partial = ["old-first", "old-second"];
        var original = partial;
        var changedBytes = LuminPackSerializer.Serialize(changed);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(changedBytes.AsSpan(0, changedBytes.Length - 1), ref partial));
        Assert.Same(original, partial);
        Assert.Equal(new[] { "new-first", "old-second" }, partial);
        foreach (int invalid in new[] { -2, int.MinValue, int.MaxValue })
        {
            var malformed = BitConverter.GetBytes(invalid);
            List<string?>? target = null;
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(malformed, ref target));
            Assert.Null(target);
        }
        // A failed facade lease must not contaminate the following independent read.
        List<string?>? recovered = null;
        LuminPackSerializer.Deserialize(bytes, ref recovered);
        Assert.Equal(source, recovered);
    }

    /// <summary>Keeps warmed stable-content reads allocation-free and reports only the leading record's width.</summary>
    [Fact]
    public void GeneratedStringListStableReadsAllocateNothingAndConsumeOneRecord()
    {
        List<string?> source = Enumerable.Range(0, 256).Select(i => (string?) ("value-" + i)).ToList();
        var bytes = LuminPackSerializer.Serialize(source);
        var appended = bytes.Concat(bytes).ToArray();
        List<string?>? target = null;
        for (int i = 0; i < 100; i++) LuminPackSerializer.Deserialize(bytes, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(appended, ref target));
        Assert.Equal(source, target);
    }

    /// <summary>Applies the same generated list rule to fields, auto-properties and nested packable objects.</summary>
    [Fact]
    public void GeneratedStringListsReuseNestedFieldsAndProperties()
    {
        var source = new StringListFieldRoot
        {
            Prefix = 17, Names = ["first", "\u4e2d\u6587"],
            Child = new() { Names = ["nested"] }, Tail = ["last"]
        };
        var bytes = LuminPackSerializer.Serialize(source);
        StringListFieldRoot target = null!;
        LuminPackSerializer.Deserialize(bytes, ref target);
        var names = target.Names;
        var child = target.Child;
        var tail = target.Tail;
        string? first = names[0], nested = child.Names[0], last = tail[0];
        for (int i = 0; i < 100; i++) LuminPackSerializer.Deserialize(bytes, ref target);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Same(names, target.Names); Assert.Same(child, target.Child); Assert.Same(tail, target.Tail);
        Assert.Same(first, target.Names[0]); Assert.Same(nested, target.Child.Names[0]); Assert.Same(last, target.Tail[0]);
        source.Names = ["changed"]; source.Child.Names = []; source.Tail = [null, "new"];
        bytes = LuminPackSerializer.Serialize(source);
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Same(names, target.Names); Assert.Same(tail, target.Tail);
        Assert.Equal(source.Names, target.Names); Assert.Empty(target.Child.Names); Assert.Equal(source.Tail, target.Tail);
    }
}

/// <summary>Exercises ordinary fields, a nested object and auto-property storage with string lists.</summary>
[LuminPackable]
public sealed partial class StringListFieldRoot
{
    public int Prefix;
    public List<string?> Names = [];
    public StringListFieldChild Child = new();
    public List<string?> Tail { get; set; } = [];
}

/// <summary>Exercises a string list reached through a nested packable field.</summary>
[LuminPackable]
public sealed partial class StringListFieldChild
{
    public List<string?> Names = [];
}
