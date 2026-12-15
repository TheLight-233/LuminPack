#if LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises shared object and Union payloads with fixed prefixes and variable tails.</summary>
public sealed class GeneratedPrefixRecordTest
{
    /// <summary>Checks both framing modes and bounded string reservations with each common profile.</summary>
    [Fact]
    public void SeparateTagAndObjectMarkerPrecedeTheSamePayload()
    {
        CheckPrefix<LuminPackDefaultOptions>();
        CheckPrefix<LuminPackUtf16LengthOptions>();
        CheckPrefix<LuminPackUtf8LengthOptions>();
        CheckPrefix<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Checks the complete tag and first scalar batch before touching a short destination.</summary>
    [Fact]
    public void ShortUnionPrefixFailsBeforeTheTag()
    {
        PrefixEnvelope input = new PrefixMessage { Sequence = 7, Flags = 23 };
        const int width = sizeof(uint) + sizeof(short) + sizeof(byte);
        for (int length = 0; length < width; length++)
        {
            byte[] guarded = Enumerable.Repeat((byte)0xCC, 32).ToArray();
            Span<byte> window = guarded.AsSpan(1, length);
            var writer = new LuminPackWriter(ref window);
            Exception? failure = null;
            try { LuminPackSerializer.Serialize<PrefixEnvelope, LuminPackDefaultOptions>(ref writer, in input); }
            catch (Exception error) { failure = error; }
            Assert.NotNull(failure);
            Assert.Equal(0, writer.Position);
            Assert.All(guarded, item => Assert.Equal(0xCC, item));
        }
    }

    /// <summary>Compares the tag-free payload with the object payload, including a nested reference record.</summary>
    /// <typeparam name="TOptions">The bound serialization profile.</typeparam>
    private static void CheckPrefix<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        foreach (var info in new PrefixDetail?[] { null, new() { Key = "detail" } })
        {
            var input = new PrefixMessage { Sequence = -331, Flags = 211, Info = info, Checksum = 0x35 };
            PrefixEnvelope envelope = input;
            byte[] standalone = LuminPackSerializer.Serialize<PrefixMessage, TOptions>(input);
            byte[] tagged = LuminPackSerializer.Serialize<PrefixEnvelope, TOptions>(envelope);
            Assert.Equal(4, standalone[0]);
            Assert.Equal(standalone.AsSpan(1).ToArray(), tagged.AsSpan(sizeof(uint)).ToArray());
            Assert.Equal(input.Sequence, BitConverter.ToInt16(tagged, sizeof(uint)));
            Assert.Equal(input.Flags, tagged[sizeof(uint) + sizeof(short)]);
            Assert.Equal(input.Checksum, tagged[^1]);

            PrefixEnvelope decoded = null!;
            LuminPackSerializer.Deserialize<PrefixEnvelope, TOptions>(tagged, ref decoded);
            var result = Assert.IsType<PrefixMessage>(decoded);
            Assert.Equal(info?.Key, result.Info?.Key);
            Assert.Equal(input.Checksum, result.Checksum);
        }
    }

    /// <summary>Checks captured nulls and compact or wide strings against sequential writes.</summary>
    [Fact]
    public void CapturedWidthsPreserveStringAndFieldOrder()
    {
        CheckText<LuminPackDefaultOptions>();
        CheckText<LuminPackUtf16LengthOptions>();
        CheckText<LuminPackUtf8LengthOptions>();
        CheckText<LuminPackUtf16VarIntOptions>();
    }

    /// <summary>Compares one whole record with its constituent fields for a closed profile.</summary>
    /// <typeparam name="TOptions">The bound serialization profile.</typeparam>
    private static void CheckText<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        foreach (string? first in new[] { null, "", "short", new string('\u00ff', 129) })
        foreach (string? second in new[] { null, "tail", new string('\u4e2d', 65) })
        {
            var input = new PrefixText { Title = first, Part = 123, Order = 7, Value = second, Items = [] };
            Span<byte> buffer = new byte[4096];
            var writer = new LuminPackWriter(ref buffer);
            writer.WriteObjectHeader(5);
            writer.Write<TOptions>(first);
            writer.Write(input.Part);
            writer.Write(input.Order);
            writer.Write<TOptions>(second);
            writer.Write(0);
            byte[] expected = buffer[..writer.Position].ToArray();
            byte[] encoded = LuminPackSerializer.Serialize<PrefixText, TOptions>(input);
            Assert.Equal(expected, encoded);
            PrefixText result = null!;
            LuminPackSerializer.Deserialize<PrefixText, TOptions>(encoded, ref result);
            Assert.Equal(first, result.Title);
            Assert.Equal(second, result.Value);
            Assert.Empty(result.Items);
        }
    }
}

/// <summary>Provides the inherited fields of a variable-width payload.</summary>
[LuminPackable, LuminPackUnion(17, typeof(PrefixMessage))]
public abstract partial class PrefixEnvelope
{
    /// <summary>Identifies the message in its sequence.</summary>
    public short Sequence;
    /// <summary>Supplies an unaligned flag field.</summary>
    public byte Flags;
}

/// <summary>Follows a fixed prefix with a tracked record and a trailing scalar.</summary>
[LuminPackable]
public sealed partial class PrefixMessage : PrefixEnvelope
{
    /// <summary>Identifies an optional shared detail.</summary>
    public PrefixDetail? Info;
    /// <summary>Marks the end of the record.</summary>
    public byte Checksum;
}

/// <summary>Supplies a variable-width versioned member.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
public sealed partial class PrefixDetail
{
    /// <summary>Names this detail.</summary>
    [LuminPackOrder(0)] public string Key = "";
}

/// <summary>Supplies a captured text run followed by a separate container.</summary>
[LuminPackable]
public sealed partial class PrefixText
{
    /// <summary>Supplies the first captured string.</summary>
    public string? Title;
    /// <summary>Supplies the first fixed field.</summary>
    public int Part;
    /// <summary>Supplies the second fixed field.</summary>
    public short Order;
    /// <summary>Supplies the second captured string.</summary>
    public string? Value;
    /// <summary>Terminates the reserved segment.</summary>
    public List<string> Items = [];
}
#endif
