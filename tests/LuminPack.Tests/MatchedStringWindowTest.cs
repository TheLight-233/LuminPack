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

    /// <summary>Checks the actual byte width of every short record before reading or replacing the field.</summary>
    [Fact]
    public void ReplacementRequiresTheWholeWindow()
    {
        bool supported = IntPtr.Size == 8 && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated;
        for (int length = 4; length <= 32; length++)
        {
            foreach (char code in new[] { 'é', '\u4E2D' })
            {
                string text = new string(code, length);
                byte[] bytes = LuminPackSerializer.Serialize(new WindowStatus { Number = 25, Weight = 17, Name = text, Available = true });
                Assert.Equal(14 + length * (code > 255 ? 2 : 1), bytes.Length);
                foreach (byte marker in new byte[] { 0, 4 })
                {
                    int start = marker == 0 ? 1 : 0;
                    for (int cut = start; cut <= bytes.Length; cut++)
                    {
                        var span = bytes.AsSpan(start, cut - start);
                        var reader = new LuminPackReader(ref span);
                        string prior = new string('x', 4);
                        string? field = prior;
                        bool read = reader.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, marker, 8, 1);
                        Assert.Equal(supported && cut == bytes.Length, read);
                        Assert.Equal(read ? bytes.Length - start : 0, reader.Position);
                        if (read)
                            Assert.Equal(text, field);
                        else
                            Assert.Same(prior, field);
                    }
                }

                var all = bytes.AsSpan();
                for (int i = -1; i < length; i++)
                {
                    var chars = text.ToCharArray();
                    if (i >= 0)
                        chars[i] ^= (char)256;
                    string prior = new string(chars);
                    string? field = prior;
                    var input = new LuminPackReader(ref all);
                    Assert.Equal(supported, input.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, 4, 8, 1));
                    Assert.Equal(supported ? text : prior, field);
                    Assert.Equal(!supported || i < 0, ReferenceEquals(prior, field));
                }
            }
        }
    }

    /// <summary>Rejects invalid offsets, framing, profiles and unsupported headers without publishing a change.</summary>
    [Fact]
    public void UnrecognizedWindowLeavesFieldAndCursorUntouched()
    {
        string prior = new string('a', 8);
        string? field = prior;
        var bytes = LuminPackSerializer.Serialize(new WindowStatus { Name = new string('k', 20) });
        var all = bytes.AsSpan();
        var reader = new LuminPackReader(ref all);
        Assert.False(reader.TryReadShortStringWindow<LuminPackUtf8LengthOptions>(ref field, 4, 8, 1));
        Assert.False(reader.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, 5, 8, 1));
        Assert.False(reader.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, 4, -1, 1));
        Assert.False(reader.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, 4, 8, int.MaxValue));
        foreach (int header in new[] { int.MinValue, -2, -1, 0, 1, 7, 66, 67, int.MaxValue })
        {
            BitConverter.TryWriteBytes(all.Slice(9, sizeof(int)), header);
            Assert.False(reader.TryReadShortStringWindow<LuminPackUtf16LengthOptions>(ref field, 4, 8, 1));
            Assert.Equal(0, reader.Position);
            Assert.Same(prior, field);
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
        foreach (string incoming in new[] { kept, "compacté", "a \u4E2D name" })
        {
            item.Name = kept;
            source[0].Name = incoming;
            item.Number = 0;
            item.Available = false;
            bytes = LuminPackSerializer.Serialize(source);
            bytes[^2] = 2;
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
            Assert.Equal(31, item.Number);
            Assert.Equal(incoming, item.Name);
            Assert.False(item.Available);
        }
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
        ((WindowEvent)events[0]).Summary = "a different summary";
        wire = LuminPackSerializer.Serialize(events);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Same(prior, target[0]);
        Assert.Equal("a different summary", prior.Summary);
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
