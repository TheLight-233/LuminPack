#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using LuminPack;
using LuminPack.Attribute;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the enclosing input limits at a direct record slot, including a retained equal string.</summary>
public sealed class ScopedObjectSlotTest
{
    /// <summary>Applies the same quota with a new destination and both kinds of occupied slot.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NestedSlotsUseTheEnclosingStringLimit(int kind)
    {
        const string LongText = "longer than four";
        var bytes = LuminPackSerializer.Serialize(Create(kind, LongText));
        foreach (string? seed in new[] { null, "", LongText })
        {
            var target = seed == null ? null : Create(kind, seed);
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.Deserialize(bytes, ref target));
        }

        var valid = Create(kind, "four");
        byte[] accepted = LuminPackSerializer.Serialize(valid);
        var reused = Create(kind, "four");
        Assert.Equal(accepted.Length, LuminPackSerializer.Deserialize(accepted, ref reused));
        Assert.Equal(accepted, LuminPackSerializer.Serialize(reused));
    }

    /// <summary>Clears an incoming null and preserves an equal non-null instance in the next slot.</summary>
    [Fact]
    public void CheckedSlotsPreserveNullAndReuseSemantics()
    {
        var kept = new LimitedSlot { Text = new string('a', 4) };
        var target = new SlotEnvelope { Items = [new(), kept] };
        var wire = LuminPackSerializer.Serialize(new SlotEnvelope
        {
            Items = [null!, new() { Number = 12, Text = new string('a', 4) }]
        });
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref target));
        Assert.Null(target.Items![0]);
        Assert.Same(kept, target.Items[1]);
        Assert.Equal(12, kept.Number);
    }

    /// <summary>Creates the same element under one of the direct slot owners.</summary>
    /// <param name="kind">The owner to populate.</param>
    /// <param name="text">The current or incoming text.</param>
    /// <returns>The bounded record holding one element.</returns>
    private static SlotEnvelope Create(int kind, string text)
    {
        var item = new LimitedSlot { Number = 9, Text = text };
        return kind switch
        {
            0 => new SlotEnvelope { Items = [item] },
            1 => new SlotEnvelope { List = [item] },
            2 => new SlotEnvelope { Observable = [item] },
            _ => new SlotEnvelope { Map = new() { [7] = item } }
        };
    }
}

/// <summary>Applies a short text quota to unbounded children in several storage types.</summary>
[LuminPackable, LuminPackOption(UntrustedData = true, MaxStringLength = 4)]
public sealed partial class SlotEnvelope
{
    public LimitedSlot[]? Items;
    public List<LimitedSlot>? List;
    public ObservableCollection<LimitedSlot>? Observable;
    public Dictionary<int, LimitedSlot>? Map;
}

/// <summary>Supplies a direct string field with no local quota.</summary>
[LuminPackable]
public sealed partial class LimitedSlot
{
    public int Number;
    public string Text = "";
}
#endif
