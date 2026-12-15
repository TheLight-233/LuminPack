#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Buffers;
using System.Collections.Immutable;
using System.IO;
using System.Text;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks detached binary reads of array-backed read-only string slices.</summary>
public sealed class ReadOnlyStringMemoryReuseTest
{
    /// <summary>Reuses matching strings while keeping the new read-only memory detached from the old array.</summary>
    [Fact]
    public void MemoryReusesStringsWithoutReusingArrayStorage()
    {
        string first = new string('a', 12);
        string second = new string('b', 13);
        string?[] backing = ["prefix", first, second, null, "suffix"];
        ReadOnlyMemory<string?> target = backing.AsMemory(1, 3);
        ReadOnlyMemory<string?> source = new string?[] { new string('a', 12), new string('b', 13), null };
        byte[] bytes = LuminPackSerializer.Serialize(source);

        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Same(first, target.Span[0]);
        Assert.Same(second, target.Span[1]);
        Assert.Null(target.Span[2]);
        backing[1] = "changed";
        Assert.Same(first, target.Span[0]);
    }

    /// <summary>Reads the existing slice in order and publishes no result on truncation.</summary>
    [Fact]
    public void SequenceKeepsThePreviousResultOnTruncation()
    {
        string first = new string('\u65E5', 12);
        string second = new string('\u00DF', 13);
        string?[] backing = ["prefix", first, second, "suffix"];
        var target = new ReadOnlySequence<string?>(backing, 1, 2);
        var previous = target;
        var source = new ReadOnlySequence<string?>(new string?[] { new string('\u65E5', 12), new string('\u00DF', 13) });
        byte[] bytes = LuminPackSerializer.Serialize(source);

        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref target));
        Assert.Equal(previous, target);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Same(first, target.FirstSpan[0]);
        Assert.Same(second, target.FirstSpan[1]);
        backing[2] = "changed";
        Assert.Same(second, target.FirstSpan[1]);
    }

    /// <summary>Reuses matching JSON strings in a new read-only backing with one changed element.</summary>
    /// <param name="utf8">Whether the JSON document uses UTF-8.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JsonReadOnlySlicesReuseMatchingStringsInDetachedStorage(bool utf8)
    {
        string first = new string('a', 12);
        string second = new string('\u65E5', 13);
        string?[] backing = ["prefix", first, second, "previous", "suffix"];
        ReadOnlyMemory<string?> memory = backing.AsMemory(1, 3);
        ReadOnlySequence<string?> sequence = new(backing, 1, 3);
        string json = $"[\"{first}\",\"{second}\",\"replacement\"]";
        int memoryBytes;
        int sequenceBytes;
        byte[] document = (utf8 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(json);
        if (utf8)
        {
            memoryBytes = LuminPackSerializer.DeserializeJson<ReadOnlyMemory<string?>, LuminPackUtf8LengthOptions>(document, ref memory);
            sequenceBytes = LuminPackSerializer.DeserializeJson<ReadOnlySequence<string?>, LuminPackUtf8LengthOptions>(document, ref sequence);
        }
        else
        {
            memoryBytes = LuminPackSerializer.DeserializeJson<ReadOnlyMemory<string?>, LuminPackUtf16LengthOptions>(document, ref memory);
            sequenceBytes = LuminPackSerializer.DeserializeJson<ReadOnlySequence<string?>, LuminPackUtf16LengthOptions>(document, ref sequence);
        }

        Assert.Equal(document.Length, memoryBytes);
        Assert.Equal(document.Length, sequenceBytes);
        Assert.Equal("previous", backing[3]);
        backing[1] = backing[2] = backing[3] = "overwritten";
        Assert.Same(first, memory.Span[0]);
        Assert.Same(second, memory.Span[1]);
        Assert.Same(first, sequence.FirstSpan[0]);
        Assert.Same(second, sequence.FirstSpan[1]);

        Assert.Equal(new string?[] { first, second, "replacement" }, memory.ToArray());
        Assert.Equal(new string?[] { first, second, "replacement" }, sequence.FirstSpan.ToArray());
    }

    /// <summary>Checks detached slices and immutable array identity on both sides of the text prefix.</summary>
    [Fact]
    public void BinaryProfilesValidateTheWholePrefixBeforeSeedingTheSuffix()
    {
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8VarIntOptions>();
        Check<LuminPackUtf16VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            string[] source = Enumerable.Range(0, 33).Select(i => "slot-" + i + "-\u65e5").ToArray();
            string[] backing = ["before", .. source, "after"];
            ReadOnlyMemory<string> memory = backing.AsMemory(1, source.Length);
            var sequence = new ReadOnlySequence<string>(backing, 1, source.Length);
            var immutable = ImmutableArray.CreateRange(source);
            var previous = immutable;
            byte[] bytes = LuminPackSerializer.Serialize<string[], TOptions>(source);
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ReadOnlyMemory<string>, TOptions>(bytes, ref memory));
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ReadOnlySequence<string>, TOptions>(bytes, ref sequence));
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ImmutableArray<string>, TOptions>(bytes, ref immutable));
            Assert.True(immutable.Equals(previous));
            Array.Fill(backing, "changed");
            for (int index = 0; index < source.Length; index++)
            {
                Assert.Same(source[index], memory.Span[index]);
                Assert.Same(source[index], sequence.FirstSpan[index]);
            }
            foreach (int changed in new[] { 1, 15, 16, 32 })
            {
                source[changed] += "-new";
                bytes = LuminPackSerializer.Serialize<string[], TOptions>(source);
                var last = memory;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<ReadOnlyMemory<string>, TOptions>(
                    bytes.AsSpan(0, bytes.Length - 1), ref memory));
                Assert.True(memory.Equals(last));
                LuminPackSerializer.Deserialize<ReadOnlyMemory<string>, TOptions>(bytes, ref memory);
                LuminPackSerializer.Deserialize<ReadOnlySequence<string>, TOptions>(bytes, ref sequence);
                LuminPackSerializer.Deserialize<ImmutableArray<string>, TOptions>(bytes, ref immutable);
                Assert.Equal(source, memory.ToArray());
                Assert.Equal(source, sequence.FirstSpan.ToArray());
                Assert.Equal(source, immutable.ToArray());
                Assert.NotEqual(immutable[changed], previous[changed]);
            }
        }
    }

    /// <summary>Enforces the enclosing string quota even when a prior value is available.</summary>
    [Fact]
    public void EnclosingQuotaStillChecksTheSeededPrefix()
    {
        string overLimit = new string('x', 17);
        ReadOnlyMemory<string?> original = new string?[] { overLimit, "safe" };
        var target = new ReadOnlyStringMemoryQuotaEnvelope { Values = original };
        byte[] bytes = LuminPackSerializer.Serialize(target);

        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.True(original.Equals(target.Values));
    }
}

/// <summary>A bounded root whose read-only memory member can supply prior strings.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed partial class ReadOnlyStringMemoryQuotaEnvelope
{
    public ReadOnlyMemory<string?> Values;
}
#endif
