using LuminPack;
using LuminPack.Attribute;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Provides circle reference serialization test functionality.</summary>
public class CircleReferenceSerializationTest
{
    /// <summary>Checks exact reference-header bytes and rejects short buffers before publishing a prefix.</summary>
    /// <param name="referenceId">The registered identifier.</param>
    /// <param name="hex">The marker and encoded identifier.</param>
    [Theory]
    [InlineData(0u, "FA00")]
    [InlineData(1u, "FA01")]
    [InlineData(127u, "FA7F")]
    [InlineData(128u, "FA858000")]
    [InlineData(65535u, "FA85FFFF")]
    [InlineData(65536u, "FA8300000100")]
    [InlineData(uint.MaxValue, "FA83FFFFFFFF")]
    public void BinaryReferenceHeaderUsesOneCompleteReservation(uint referenceId, string hex)
    {
        byte[] expected = Convert.FromHexString(hex);
        Span<byte> storage = stackalloc byte[expected.Length];
        var writer = new LuminPackWriter(ref storage);
        writer.WriteObjectReferenceId(referenceId);
        Assert.Equal(expected.Length, writer.Position);
        Assert.Equal(expected, storage.ToArray());

        // A definition writes the same tagged id after its member count.
        storage.Fill(0xAA);
        var definition = new LuminPackWriter(ref storage);
        definition.WriteObjectHeader(3);
        definition.WriteVarInt(referenceId);
        Assert.Equal(expected.Length, definition.Position);
        Assert.Equal((byte)3, storage[0]);
        Assert.True(storage[1..].SequenceEqual(expected.AsSpan(1)));

        Span<byte> shortStorage = stackalloc byte[expected.Length - 1];
        shortStorage.Fill(0xAA);
        var shortWriter = new LuminPackWriter(ref shortStorage);
        Exception? failure = null;
        try
        {
            shortWriter.WriteObjectReferenceId(referenceId);
        }
        catch (Exception error)
        {
            failure = error;
        }
        Assert.Equal($"Span out of range with {expected.Length}.", failure?.Message);
        Assert.Equal(0, shortWriter.Position);
        Assert.All(shortStorage.ToArray(), value => Assert.Equal((byte)0xAA, value));
    }

    /// <summary>Checks a nonzero cursor, untouched tail bytes and the transition to an exact-width reservation.</summary>
    [Fact]
    public void AdjacentReferenceHeadersCommitOnlyTheirWireWidths()
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes.Fill(0xAA);
        var writer = new LuminPackWriter(ref bytes);
        writer.Write((byte)7);
        writer.WriteObjectReferenceId(127);
        Assert.Equal(3, writer.Position);
        Assert.Equal((byte)0xAA, bytes[3]);
        Assert.Equal((byte)0xAA, bytes[4]);
        writer.WriteObjectReferenceId(128);
        writer.WriteObjectReferenceId(65536);
        writer.WriteObjectReferenceId(1);
        Assert.Equal(15, writer.Position);
        Assert.True(bytes.SequenceEqual(Convert.FromHexString("07FA7FFA858000FA8300000100FA01AA")));
    }

    /// <summary>Verifies generated reference metadata and Unicode heads through both document encodings.</summary>
    [Fact]
    public void GeneratedJsonHeadsKeepReferenceIdentity()
    {
        var root = new JsonHeadNode { \u540d\u79f0 = 17 };
        root.Self = root;
        const string expected = "{\"$id\":0,\"\u540d\u79f0\":17,\"Self\":{\"$ref\":0}}";
        Assert.Equal(expected, LuminPackSerializer.SerializeJson<JsonHeadNode, LuminPackUtf8LengthOptions>(root));
        Assert.Equal(expected, LuminPackSerializer.SerializeJson<JsonHeadNode, LuminPackUtf16LengthOptions>(root));
        var value = LuminPackSerializer.DeserializeJson<JsonHeadNode, LuminPackUtf8LengthOptions>(expected);
        Assert.Equal(17, value.\u540d\u79f0);
        Assert.Same(value, value.Self);
    }

    /// <summary>Skips nested extension values in a reference wrapper before reading the enclosing object's next member.</summary>
    [Fact]
    public void JsonReferenceWrapperConsumesItsOwnObjectEnd()
    {
        const string json = """{"$id":0,"Self":{"$ref":0,"Extra":[{"Enabled":true}]},"\u540d\u79f0":17}""";
        var utf8 = LuminPackSerializer.DeserializeJson<JsonHeadNode, TestStrictUtf8Length>(json);
        var utf16 = LuminPackSerializer.DeserializeJson<JsonHeadNode, TestStrictUtf16Length>(json);
        Assert.Same(utf8, utf8.Self);
        Assert.Same(utf16, utf16.Self);
        Assert.Equal(17, utf8.\u540d\u79f0);
        Assert.Equal(17, utf16.\u540d\u79f0);
    }

    /// <summary>A reference-tracked node with a non-ASCII property name.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
    public sealed partial class JsonHeadNode
    {
        /// <summary>The scalar field in the reference-tracked payload.</summary>
        [LuminPackOrder(0)] public int \u540d\u79f0;

        /// <summary>A back reference to the owning instance.</summary>
        [LuminPackOrder(1)] public JsonHeadNode? Self;
    }

    /// <summary>Provides simple node functionality.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
    public class SimpleNode
    {
        /// <summary>Gets or sets the name.</summary>
        [LuminPackOrder(0)] public string Name { get; set; } = string.Empty;
        /// <summary>Gets or sets the parent.</summary>
        [LuminPackOrder(1)] public SimpleNode? Parent { get; set; }
    }

    /// <summary>Verifies test simple circle reference.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void TestSimpleCircleReference(List<string> output)
    {
        try
        {
            var node1 = new SimpleNode { Name = "Node1" };
            var node2 = new SimpleNode { Name = "Node2" };

            node1.Parent = node2;
            node2.Parent = node1;

            var buf = LuminPackSerializer.Serialize(node1);
            var deserializedNode1 = global::LuminPackUnitTest.ConcreteReads.Read<SimpleNode>(buf, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleNode concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

            if (deserializedNode1?.Parent?.Parent != null &&
                ReferenceEquals(deserializedNode1.Parent.Parent, deserializedNode1))
            {
                output.Add("✓ TestSimpleCircleReference - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleCircleReference - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleCircleReference - ERROR: {ex.Message}");
        }

        try
        {
            var node1 = new SimpleNode { Name = "Node1" };
            var node2 = new SimpleNode { Name = "Node2" };

            node1.Parent = node2;
            node2.Parent = node1;

            var buf = LuminPackSerializer.SerializeJson(node1);
            var deserializedNode1 = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleNode>(buf, static (string concreteReadInput, ref SimpleNode concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

            if (deserializedNode1?.Parent?.Parent != null &&
                ReferenceEquals(deserializedNode1.Parent.Parent, deserializedNode1))
            {
                output.Add("✓ TestSimpleCircleReference [JSON] - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleCircleReference [JSON] - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleCircleReference [JSON] - ERROR: {ex.Message}");
        }
    }

    /// <summary>Verifies test simple reference.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void TestSimpleReference(List<string> output)
    {
        try
        {
            var parent = new SimpleNode { Name = "Parent" };
            var child = new SimpleNode { Name = "Child", Parent = parent };

            var buf = LuminPackSerializer.Serialize(child);
            var deserializedChild = global::LuminPackUnitTest.ConcreteReads.Read<SimpleNode>(buf, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref SimpleNode concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

            if (deserializedChild?.Parent != null && deserializedChild.Parent.Name == "Parent")
            {
                output.Add("✓ TestSimpleReference - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleReference - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleReference - ERROR: {ex.Message}");
        }

        try
        {
            var parent = new SimpleNode { Name = "Parent" };
            var child = new SimpleNode { Name = "Child", Parent = parent };

            var buf = LuminPackSerializer.SerializeJson(child);
            var deserializedChild = global::LuminPackUnitTest.ConcreteReads.ReadJson<SimpleNode>(buf, static (string concreteReadInput, ref SimpleNode concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

            if (deserializedChild?.Parent != null && deserializedChild.Parent.Name == "Parent")
            {
                output.Add("✓ TestSimpleReference [JSON] - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleReference [JSON] - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleReference [JSON] - ERROR: {ex.Message}");
        }
    }

    /// <summary>Provides tree node functionality.</summary>
    [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
    public class TreeNode
    {
        /// <summary>Gets or sets the name.</summary>
        [LuminPackOrder(0)] public string Name { get; set; } = string.Empty;
        /// <summary>Gets or sets the parent.</summary>
        [LuminPackOrder(1)] public TreeNode? Parent { get; set; }
        /// <summary>Gets or sets the first child.</summary>
        [LuminPackOrder(2)] public TreeNode? FirstChild { get; set; }
        /// <summary>Gets or sets the sibling.</summary>
        [LuminPackOrder(3)] public TreeNode? Sibling { get; set; }
    }

    /// <summary>Verifies test complex circle reference.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void TestComplexCircleReference(List<string> output)
    {
        try
        {
            var root = new TreeNode { Name = "Root" };
            var child1 = new TreeNode { Name = "Child1" };
            var child2 = new TreeNode { Name = "Child2" };

            // Represent the tree with FirstChild and Sibling links instead of a List.
            root.FirstChild = child1;
            child1.Sibling = child2;
            child1.Parent = root;
            child2.Parent = root;
            child1.Sibling = child2;
            child2.Sibling = child1;

            var buf = LuminPackSerializer.Serialize(root);
            var deserializedRoot = global::LuminPackUnitTest.ConcreteReads.Read<TreeNode>(buf, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

            var deserializedChild1 = deserializedRoot?.FirstChild;
            var deserializedChild2 = deserializedRoot?.FirstChild?.Sibling;

            if (deserializedRoot != null &&
                deserializedChild1 != null &&
                deserializedChild2 != null &&
                ReferenceEquals(deserializedChild1.Sibling, deserializedChild2) &&
                ReferenceEquals(deserializedChild2.Sibling, deserializedChild1) &&
                ReferenceEquals(deserializedChild1.Parent, deserializedRoot) &&
                ReferenceEquals(deserializedChild2.Parent, deserializedRoot))
            {
                output.Add("✓ TestComplexCircleReference - PASSED");
            }
            else
            {
                output.Add("✗ TestComplexCircleReference - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestComplexCircleReference - ERROR: {ex.Message}");
        }

        try
        {
            var root = new TreeNode { Name = "Root" };
            var child1 = new TreeNode { Name = "Child1" };
            var child2 = new TreeNode { Name = "Child2" };

            // Represent the tree with FirstChild and Sibling links instead of a List.
            root.FirstChild = child1;
            child1.Sibling = child2;
            child1.Parent = root;
            child2.Parent = root;
            child1.Sibling = child2;
            child2.Sibling = child1;

            var buf = LuminPackSerializer.SerializeJson(root);
            var deserializedRoot = global::LuminPackUnitTest.ConcreteReads.ReadJson<TreeNode>(buf, static (string concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

            var deserializedChild1 = deserializedRoot?.FirstChild;
            var deserializedChild2 = deserializedRoot?.FirstChild?.Sibling;

            if (deserializedRoot != null &&
                deserializedChild1 != null &&
                deserializedChild2 != null &&
                ReferenceEquals(deserializedChild1.Sibling, deserializedChild2) &&
                ReferenceEquals(deserializedChild2.Sibling, deserializedChild1) &&
                ReferenceEquals(deserializedChild1.Parent, deserializedRoot) &&
                ReferenceEquals(deserializedChild2.Parent, deserializedRoot))
            {
                output.Add("✓ TestComplexCircleReference [JSON] - PASSED");
            }
            else
            {
                output.Add("✗ TestComplexCircleReference [JSON] - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestComplexCircleReference [JSON] - ERROR: {ex.Message}");
        }
    }

    /// <summary>Verifies test ring circle reference.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void TestRingCircleReference(List<string> output)
    {
        try
        {
            var node1 = new TreeNode { Name = "Node1" };
            var node2 = new TreeNode { Name = "Node2" };
            var node3 = new TreeNode { Name = "Node3" };

            node1.Sibling = node2;
            node2.Sibling = node3;
            node3.Sibling = node1;

            var buf = LuminPackSerializer.Serialize(node1);
            var deserializedNode1 = global::LuminPackUnitTest.ConcreteReads.Read<TreeNode>(buf, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

            // Traverse circular references safely.
            if (deserializedNode1?.Sibling?.Sibling?.Sibling != null &&
                ReferenceEquals(deserializedNode1.Sibling.Sibling.Sibling, deserializedNode1) &&
                deserializedNode1.Name == "Node1" &&
                deserializedNode1.Sibling.Name == "Node2" &&
                deserializedNode1.Sibling.Sibling.Name == "Node3")
            {
                output.Add("✓ TestRingCircleReference - PASSED");
            }
            else
            {
                output.Add("✗ TestRingCircleReference - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestRingCircleReference - ERROR: {ex.Message}");
        }

        try
        {
            var node1 = new TreeNode { Name = "Node1" };
            var node2 = new TreeNode { Name = "Node2" };
            var node3 = new TreeNode { Name = "Node3" };

            node1.Sibling = node2;
            node2.Sibling = node3;
            node3.Sibling = node1;

            var buf = LuminPackSerializer.SerializeJson(node1);
            var deserializedNode1 = global::LuminPackUnitTest.ConcreteReads.ReadJson<TreeNode>(buf, static (string concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

            // Traverse circular references safely.
            if (deserializedNode1?.Sibling?.Sibling?.Sibling != null &&
                ReferenceEquals(deserializedNode1.Sibling.Sibling.Sibling, deserializedNode1) &&
                deserializedNode1.Name == "Node1" &&
                deserializedNode1.Sibling.Name == "Node2" &&
                deserializedNode1.Sibling.Sibling.Name == "Node3")
            {
                output.Add("✓ TestRingCircleReference [JSON] - PASSED");
            }
            else
            {
                output.Add("✗ TestRingCircleReference [JSON] - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestRingCircleReference [JSON] - ERROR: {ex.Message}");
        }
    }

    // Add a simple tree-shaped test case.
    /// <summary>Verifies test simple tree.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void TestSimpleTree(List<string> output)
    {
        try
        {
            var root = new TreeNode { Name = "Root" };
            var child = new TreeNode { Name = "Child" };

            root.FirstChild = child;
            child.Parent = root;

            var buf = LuminPackSerializer.Serialize(root);

            var deserializedRoot = global::LuminPackUnitTest.ConcreteReads.Read<TreeNode>(buf, static (global::System.ReadOnlySpan<byte> concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.Deserialize(concreteReadInput, ref concreteReadTarget));

            if (deserializedRoot?.FirstChild?.Parent != null &&
                ReferenceEquals(deserializedRoot.FirstChild.Parent, deserializedRoot))
            {
                output.Add("✓ TestSimpleTree - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleTree - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleTree - ERROR: {ex.Message}");
        }

        try
        {
            var root = new TreeNode { Name = "Root" };
            var child = new TreeNode { Name = "Child" };

            root.FirstChild = child;
            child.Parent = root;

            var buf = LuminPackSerializer.SerializeJson(root);

            var deserializedRoot = global::LuminPackUnitTest.ConcreteReads.ReadJson<TreeNode>(buf, static (string concreteReadInput, ref TreeNode concreteReadTarget) => LuminPackSerializer.DeserializeJson(concreteReadInput, ref concreteReadTarget));

            if (deserializedRoot?.FirstChild?.Parent != null &&
                ReferenceEquals(deserializedRoot.FirstChild.Parent, deserializedRoot))
            {
                output.Add("✓ TestSimpleTree [JSON] - PASSED");
            }
            else
            {
                output.Add("✗ TestSimpleTree [JSON] - FAILED");
            }
        }
        catch (Exception ex)
        {
            output.Add($"✗ TestSimpleTree [JSON] - ERROR: {ex.Message}");
        }
    }

    /// <summary>Verifies run all tests.</summary>
    /// <param name="output">The destination receiving the result.</param>
    public static void RunAllTests(List<string> output)
    {

        TestSimpleTree(output);

    }
}
