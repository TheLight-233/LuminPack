#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks a reused string between fixed fields and the original incomplete-record boundaries.</summary>
public sealed class MatchedStringWindowTest
{
    /// <summary>Requires the marker, complete range, canonical header and every incoming character.</summary>
    [Fact]
    public void MatchingWindowChecksBothEndsBeforeAdvancing()
    {
        for (int length = 4; length <= 32; length++)
        {
            string text = new string('é', length);
            byte[] bytes = LuminPackSerializer.Serialize(new WindowStatus { Number = 25, Weight = 17, Name = text, Available = true });
            Assert.Equal(1 + 8 + 4 + length + 1, bytes.Length);
            for (int cut = 0; cut <= bytes.Length; cut++)
            {
                var span = bytes.AsSpan(0, cut);
                var reader = new LuminPackReader(ref span);
                bool matched = reader.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 4, 8, 1);
                Assert.Equal(cut == bytes.Length && IntPtr.Size == 8 &&
                    System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated, matched);
                Assert.Equal(matched ? bytes.Length : 0, reader.Position);
            }

            var all = bytes.AsSpan();
            var input = new LuminPackReader(ref all);
            Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf8LengthOptions>(text, 4, 8, 1));
            Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 5, 8, 1));
            Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 4, -1, 1));
            Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 4, 8, int.MaxValue));
            for (int index = 0; index < length; index++)
            {
                char[] old = text.ToCharArray();
                old[index] = (char)(old[index] ^ 256);
                Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(new string(old), 4, 8, 1));
                bytes[13 + index] ^= 1;
                Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 4, 8, 1));
                bytes[13 + index] ^= 1;
            }
            bytes[9] ^= 1;
            Assert.False(input.TryReadMatchedStringWindow<LuminPackUtf16LengthOptions>(text, 4, 8, 1));
            Assert.Equal(0, input.Position);
        }
    }

    /// <summary>Retains only equal immutable text while fixed fields change, and checks the final Boolean.</summary>
    [Fact]
    public void MatchedSlotStillReadsAllScalarsAndRejectsInvalidBooleans()
    {
        string kept = new string('x', 9);
        var item = new WindowStatus { Name = kept };
        WindowStatus[] target = [item, new()];
        WindowStatus[] source = [new() { Number = 31, Weight = 42, Name = new string('x', 9), Available = true }, null!];
        byte[] bytes = LuminPackSerializer.Serialize(source);
        Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Same(item, target[0]);
        Assert.Same(kept, item.Name);
        Assert.Equal((31, 42, true), (item.Number, item.Weight, item.Available));
        Assert.Null(target[1]);

        source[0].Name = "x\u0178xxxxxxx";
        bytes = LuminPackSerializer.Serialize(source);
        LuminPackSerializer.Deserialize(bytes, ref target);
        Assert.Equal(source[0].Name, item.Name);
        source[0].Name = item.Name = kept;
        item.Number = 0;
        item.Available = false;
        bytes = LuminPackSerializer.Serialize(source);
        bytes[^2] = 2;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
        Assert.Equal(31, item.Number);
        Assert.False(item.Available);
    }

    /// <summary>Retains a Union's discriminator, its trailing text and its checked scalar suffix.</summary>
    [Fact]
    public void FramedPayloadRejoinsFollowingMembers()
    {
        string kept = new string('p', 24);
        var prior = new WindowEvent { Summary = kept, Note = "old" };
        List<WindowEventBase> target = [prior];
        List<WindowEventBase> events = [new WindowEvent { Id = 80, Kind = 12, Summary = kept, Flag = true, Note = "new" }];
        byte[] wire = LuminPackSerializer.Serialize(events);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Same(prior, target[0]);
        Assert.Same(kept, prior.Summary);
        Assert.Equal((80L, 12, true, "new"), (prior.Id, prior.Kind, prior.Flag, prior.Note));
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire.AsSpan(0, wire.Length - 1), ref target));
    }
}

/// <summary>Stores a compact text field with a checked Boolean tail.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true)]
public sealed partial class WindowStatus
{
    public int Number;
    public int Weight;
    public string Name = "";
    public bool Available;
}

/// <summary>Provides a positional payload prefix after a Union discriminator.</summary>
[LuminPackable, LuminPackUnion(1, typeof(WindowEvent))]
public abstract partial class WindowEventBase
{
    public long Id;
    public int Kind;
    public string Summary = "";
}

/// <summary>Follows a fixed and string prefix with variable content.</summary>
[LuminPackable]
public sealed partial class WindowEvent : WindowEventBase
{
    public bool Flag;
    public string Note = "";
}
#endif
