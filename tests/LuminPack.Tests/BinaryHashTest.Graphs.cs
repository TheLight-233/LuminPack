#if LUMINPACK_NEXT_GENERATOR
using System.Runtime.InteropServices;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

public partial class BinaryHashTest
{
#if NET11_0_OR_GREATER
    /// <summary>Compiler unions use an ordinal, including zero for their first non-null case.</summary>
    [Fact]
    public void CompilerUnionUsesAnIndex()
    {
        var value = new BinaryCompilerChoice(new BinaryPadded { Kind = 1, Number = 23 });
        byte[] data = LuminPackSerializer.Serialize(value);
        byte[] copy = data.ToArray();
        copy[2] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryCompilerChoice>(data),
            LuminPackSerializer.BinaryHash<BinaryCompilerChoice>(copy));
        copy[5] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCompilerChoice>(data),
            LuminPackSerializer.BinaryHash<BinaryCompilerChoice>(copy));
        Assert.Equal(0x95634172A60B7544UL, LuminPackSerializer.BinaryHash<BinaryCompilerChoice>([255]));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryCompilerChoice>([250, 0, 0]));
    }
#endif

    /// <summary>Hashes the actual Next case tag and the headerless body of the selected class.</summary>
    [Fact]
    public void UnionCasesShareFieldsButKeepTheirIdentity()
    {
        BinaryChoice choice = new BinaryChoiceA { Data = new BinaryPadded { Kind = 2, Number = 9 } };
        byte[] first = LuminPackSerializer.Serialize(choice);
        byte[] second = first.ToArray();
        second[5] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryChoice>(first), LuminPackSerializer.BinaryHash<BinaryChoice>(second));
        second[8] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryChoice>(first), LuminPackSerializer.BinaryHash<BinaryChoice>(second));
        BinaryChoice other = new BinaryChoiceB { Data = ((BinaryChoiceA)choice).Data };
        byte[] different = LuminPackSerializer.Serialize(other);
        Assert.True(first.AsSpan(4).SequenceEqual(different.AsSpan(4)));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryChoice>(first), LuminPackSerializer.BinaryHash<BinaryChoice>(different));
        byte[] array = LuminPackSerializer.Serialize(new BinaryChoice?[] { choice, null, other });
        _ = LuminPackSerializer.BinaryHash<BinaryChoice[]>(array);
        Assert.Equal(0x3AEFA6FD5CF2DEB4UL, LuminPackSerializer.BinaryHash<BinaryChoice>(new byte[4]));
        second.AsSpan(0, 4).Fill(0xff);
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryChoice>(second));
        for (int i = 0; i < first.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryChoice>(first.AsSpan(0, i)));
    }

    /// <summary>A recursive element re-enters the same hash method and leaves the parent cursor at its next member.</summary>
    [Fact]
    public void RecursiveBranchesResumeAtParentFields()
    {
        var tree = new BinaryBranch { Value = new BinaryPadded { Number = 123 } };
        for (int i = 0; i < 32; i++)
            tree = new BinaryBranch { Branches = [tree, null, new BinaryBranch()] };
        byte[] first = LuminPackSerializer.Serialize(tree);
        byte[] second = first.ToArray();
        int number = second.AsSpan().IndexOf(BitConverter.GetBytes(123));
        Assert.True(number > 32);
        second[number - 1] ^= 1;
        second[^1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryBranch>(first), LuminPackSerializer.BinaryHash<BinaryBranch>(second));
        second[number] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryBranch>(first), LuminPackSerializer.BinaryHash<BinaryBranch>(second));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryBranch>(first[..^1]));
    }

    /// <summary>Checks the enclosing id, the repeated positional count and multi-byte reference identifiers.</summary>
    [Fact]
    public void PositionalReferencesValidateHistory()
    {
        var nodes = Enumerable.Range(0, 131).Select(i => new BinaryLink { Id = i }).ToArray();
        nodes[128].Next = nodes[128];
        nodes[130] = nodes[128];
        byte[] first = LuminPackSerializer.Serialize(nodes);
        _ = LuminPackSerializer.BinaryHash<BinaryLink[]>(first);
        byte[] copy = first.ToArray();
        copy[^2] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryLink[]>(first), LuminPackSerializer.BinaryHash<BinaryLink[]>(copy));
        copy[^1] = 1;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryLink[]>(copy));
        byte[] alias = LuminPackSerializer.Serialize(new[] { nodes[0], nodes[0] });
        byte[] distinct = LuminPackSerializer.Serialize(new[] { nodes[0], new BinaryLink() });
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryLink[]>(alias), LuminPackSerializer.BinaryHash<BinaryLink[]>(distinct));
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryLink>([250, 0]));
        distinct[5] = 1;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryLink[]>(distinct));
    }

    /// <summary>Verifies registration before a cycle, short tables, null markers and field boundaries.</summary>
    [Fact]
    public void VersionedCyclesAndSharedReferences()
    {
        var root = new BinaryTracked { Data = new BinaryPadded { Number = 0x12345678 } };
        root.Next = root;
        byte[] first = LuminPackSerializer.Serialize(new BinaryTracked?[] { root, root, null, new() { Next = root } });
        byte[] second = first.ToArray();
        int number = second.AsSpan().IndexOf(BitConverter.GetBytes(0x12345678));
        Assert.True(number > 0);
        second[number - 1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryTracked[]>(first), LuminPackSerializer.BinaryHash<BinaryTracked[]>(second));
        second[number] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryTracked[]>(first), LuminPackSerializer.BinaryHash<BinaryTracked[]>(second));
        int shortHeader = second.AsSpan().IndexOf(new byte[] { 251, 0x52, 0 });
        Assert.True(shortHeader > number);
        second[shortHeader + 2] = 1;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryTracked[]>(second));
        first[^1] = 9;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryTracked[]>(first));
        Assert.Equal(0x95634172A60B7544UL, LuminPackSerializer.BinaryHash<BinaryTracked>([255]));
    }

    /// <summary>An older sender's common table can reorder and omit members, with short ordinals scoped per field.</summary>
    [Fact]
    public void VersionDescriptorsFollowTheSenderAndStayScoped()
    {
        var old = new BinaryEarlier { Data = new BinaryPadded { Number = 17 }, Name = "N" };
        byte[] first = LuminPackSerializer.Serialize(new[] { old, old });
        byte[] copy = first.ToArray();
        copy[4 + 11 + 16 + 1] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryCurrent[]>(first), LuminPackSerializer.BinaryHash<BinaryCurrent[]>(copy));
        copy[^1] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCurrent[]>(first), LuminPackSerializer.BinaryHash<BinaryCurrent[]>(copy));
        var group = new BinaryGroup { First = [old, old], Second = [old, old] };
        byte[] data = LuminPackSerializer.Serialize(group);
        _ = LuminPackSerializer.BinaryHash<BinaryGroup>(data);
        int last = data.AsSpan().LastIndexOf(new byte[] { 251, 0x52, 1 });
        Assert.True(last > 0);
        data[last + 2] = 2;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryGroup>(data));
        foreach (int offset in new[] { 4, 5, 6, 7, 15, 22 })
        {
            first[offset] ^= 1;
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryCurrent[]>(first));
            first[offset] ^= 1;
        }
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryEarlier>([251, 0x52, 0]));
    }

    /// <summary>Different lengths of a versioned tagged block must not shift the following nullable or tail field.</summary>
    [Fact]
    public void VersionedFieldLengthsAreIndependent()
    {
        var value = new BinaryBatch { Items = [new BinaryVariant { Kind = 1, Number = 2 }], Tail = 36 };
        byte[] local = LuminPackSerializer.Serialize(value);
        const int header = 11 + 3 * 8;
        int tail = header + sizeof(int) + BitConverter.ToInt32(local, header);
        byte[] block = Convert.FromHexString("010000000201EEEEEE0200000000000000");
        byte[] narrow = [.. local.AsSpan(0, header), .. BitConverter.GetBytes(block.Length), .. block, .. local.AsSpan(tail)];
        ulong snapshot = LuminPackSerializer.BinaryHash<BinaryBatch>(local);
        Assert.Equal(snapshot, LuminPackSerializer.BinaryHash<BinaryBatch>(narrow));
        narrow.AsSpan(narrow.Length - 16, 12).Fill(0xAB);
        Assert.Equal(snapshot, LuminPackSerializer.BinaryHash<BinaryBatch>(narrow));
        narrow[^1] ^= 1;
        Assert.NotEqual(snapshot, LuminPackSerializer.BinaryHash<BinaryBatch>(narrow));
        narrow[header]++;
        Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryBatch>(narrow));
        value.Optional = new BinaryPadded { Number = 74 };
        byte[] present = LuminPackSerializer.Serialize(value);
        byte[] copy = present.ToArray();
        copy[^5] ^= 1;
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryBatch>(present), LuminPackSerializer.BinaryHash<BinaryBatch>(copy));
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryBatch>(present), LuminPackSerializer.BinaryHash<BinaryBatch>(local));
        for (int i = 0; i < local.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryBatch>(local.AsSpan(0, i)));
    }

    /// <summary>Distinct compressed frames can decode to equal fields with different gaps.</summary>
    [Fact]
    public void CompressedBlocksHashDecodedFieldsAndPreserveTheTail()
    {
        var items = new BinaryPadded[64];
        var value = new BinaryCompressed { Items = items, List = items.ToList(), Codes = [1, 2, 3], Rows = [[1, 2], []], Tail = 9 };
        byte[] first = LuminPackSerializer.Serialize(value);
        Span<byte> storage = MemoryMarshal.AsBytes(items.AsSpan());
        for (int i = 0; i < items.Length; i++)
            storage[i * 12 + 1] = (byte)(i + 1);
        value.List = items.ToList();
        byte[] second = LuminPackSerializer.Serialize(value);
        Assert.NotEqual(first.Length, second.Length);
        Assert.Equal(LuminPackSerializer.BinaryHash<BinaryCompressed>(first), LuminPackSerializer.BinaryHash<BinaryCompressed>(second));
        second[^1] ^= 1;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCompressed>(first), LuminPackSerializer.BinaryHash<BinaryCompressed>(second));
        value.Rows[0][1]++;
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCompressed>(first),
            LuminPackSerializer.BinaryHash<BinaryCompressed>(LuminPackSerializer.Serialize(value)));
        value.Rows[0][1]--;
        value.List[0] = new BinaryPadded { Number = 1 };
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCompressed>(first),
            LuminPackSerializer.BinaryHash<BinaryCompressed>(LuminPackSerializer.Serialize(value)));
        foreach (int offset in new[] { 1, 5, 9, 13, 17 })
        {
            first[offset] ^= 0xff;
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryCompressed>(first));
            first[offset] ^= 0xff;
        }
        for (int i = 0; i < first.Length; i++)
            Assert.Throws<InvalidDataException>(() => LuminPackSerializer.BinaryHash<BinaryCompressed>(first.AsSpan(0, i)));
        var empty = LuminPackSerializer.Serialize(new BinaryCompressed { Items = [], List = [] });
        _ = LuminPackSerializer.BinaryHash<BinaryCompressed>(empty);
        Assert.NotEqual(LuminPackSerializer.BinaryHash<BinaryCompressed>(empty),
            LuminPackSerializer.BinaryHash<BinaryCompressed>(LuminPackSerializer.Serialize(new BinaryCompressed())));
    }
}

#if NET11_0_OR_GREATER
/// <summary>Compiler-generated discriminated union.</summary>
[LuminPackable]
public union BinaryCompilerChoice(BinaryPadded, string);
#endif

/// <summary>Two equal-width Union cases with distinct identifiers.</summary>
[LuminPackable, LuminPackUnion(0, typeof(BinaryChoiceA)), LuminPackUnion(300, typeof(BinaryChoiceB))]
public abstract partial class BinaryChoice { }

/// <summary>The first Union case.</summary>
[LuminPackable]
public sealed partial class BinaryChoiceA : BinaryChoice { public BinaryPadded Data; }

/// <summary>The second Union case.</summary>
[LuminPackable]
public sealed partial class BinaryChoiceB : BinaryChoice { public BinaryPadded Data; }

/// <summary>A branching positional contract.</summary>
[LuminPackable]
public sealed partial class BinaryBranch { public List<BinaryBranch?>? Branches; public BinaryPadded Value; }

/// <summary>A positional tracked node.</summary>
[LuminPackable, LuminPackOption(TrackReferences = true)]
public sealed partial class BinaryLink { public int Id; public BinaryLink? Next; }

/// <summary>A versioned tracked node.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
public sealed partial class BinaryTracked { public BinaryPadded Data; public BinaryTracked? Next; }

/// <summary>The sending version of a padded object.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public sealed partial class BinaryEarlier { public BinaryPadded Data; public string? Name; }

/// <summary>A receiving model with an added member, a renamed member and a different order.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public sealed partial class BinaryCurrent
{
    public int Added;
    [LuminPackOldName("Name")] public string? Title;
    public BinaryPadded Data;
}

/// <summary>Two independent schema registration scopes.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public sealed partial class BinaryGroup { public BinaryEarlier[]? First; public BinaryEarlier[]? Second; }

/// <summary>Both variable- and fixed-width fields in a versioned contract.</summary>
[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)]
public sealed partial class BinaryBatch { public BinaryVariant[]? Items; public BinaryPadded? Optional; public int Tail; }

/// <summary>Compressed scalar and padded blocks followed by an ordinary field.</summary>
[LuminPackable]
public sealed partial class BinaryCompressed
{
    [LuminPackCompress] public BinaryPadded[]? Items;
    [LuminPackCompress] public List<BinaryPadded>? List;
    [LuminPackCompress] public int[]? Codes;
    [LuminPackableObject, LuminPackCompress] public int[][]? Rows;
    public int Tail;
}
#endif
