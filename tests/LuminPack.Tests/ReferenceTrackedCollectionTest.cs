#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks reference envelopes around positional records that otherwise admit a single reservation.</summary>
public sealed class ReferenceTrackedCollectionTest
{
    /// <summary>Exercises both first occurrences and back references in the owned binary writer.</summary>
    [Fact]
    public void InlineListFieldsDoNotBypassReferenceHeaders()
    {
        var item = new Entry { Number = 137, Text = "first", Values = new() { 1, 2, 3 } };
        var input = new List<Entry?> { item, null, item };
        var expected = LuminPackSerializer.Serialize(input.ToArray());

        IList<Entry?> list = input;
        var listBytes = LuminPackSerializer.Serialize(list);
        Assert.Equal(expected, listBytes);
        list = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(listBytes, ref list));
        Check(list);

        IReadOnlyList<Entry?> readOnly = input;
        var readOnlyBytes = LuminPackSerializer.Serialize(readOnly);
        Assert.Equal(expected, readOnlyBytes);
        readOnly = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(readOnlyBytes, ref readOnly));
        Check(readOnly);

        IEnumerable<Entry?> sequence = input;
        var sequenceBytes = LuminPackSerializer.Serialize(sequence);
        Assert.Equal(expected, sequenceBytes);
        sequence = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(sequenceBytes, ref sequence));
        Check(sequence);

        ICollection<Entry?> collection = input;
        var collectionBytes = LuminPackSerializer.Serialize(collection);
        Assert.Equal(expected, collectionBytes);
        collection = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(collectionBytes, ref collection));
        Check(collection);

        IReadOnlyCollection<Entry?> view = input;
        var viewBytes = LuminPackSerializer.Serialize(view);
        Assert.Equal(expected, viewBytes);
        view = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(viewBytes, ref view));
        Check(view);

        Stack<Entry?> stack = new(input);
        var stackBytes = LuminPackSerializer.Serialize(stack);
        Assert.Equal(expected, stackBytes);
        stack = null!;
        Assert.Equal(expected.Length, LuminPackSerializer.Deserialize(stackBytes, ref stack));
        Check(stack);

        static void Check(IEnumerable<Entry?> sequence)
        {
            var entries = sequence.ToArray();
            Assert.Equal(3, entries.Length);
            var first = Assert.IsType<Entry>(entries[0]);
            Assert.Null(entries[1]);
            Assert.Same(first, entries[2]);
            Assert.Equal(137, first.Number);
            Assert.Equal("first", first.Text);
            Assert.Equal(new[] { 1, 2, 3 }, first.Values);
        }
    }

    /// <summary>Combines identity tracking with inline scalar, string and list storage.</summary>
    [LuminPackable, LuminPackOption(TrackReferences = true)]
    public sealed partial class Entry
    {
        /// <summary>The scalar prefix.</summary>
        public int Number;

        /// <summary>The text field.</summary>
        public string Text = string.Empty;

        /// <summary>The reservable raw list.</summary>
        public List<int> Values = new();
    }
}
#endif
