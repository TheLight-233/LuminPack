#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Frozen;
using LuminPack;
using LuminPack.Attribute;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks independent object values, key changes and streaming publication on a fresh dictionary.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class FreshPayloadMapTest
{
    /// <summary>Checks the transition from a scalar index to object values and back to a different ordered key set.</summary>
    [Fact]
    public void EqualKeysNeverShareObjectsOrBuckets()
    {
        string[] keys = ["", "long\u00E9", "\u96EA", "\U0001F320", "\u00F8\0", "abcdef", new('z', 64), "k7", "k8", "k9"];
        var numbers = keys.ToDictionary(k => k, k => k.Length);
        byte[] scalar = LuminPackSerializer.Serialize(numbers);
        for (int i = 0; i < 5; ++i)
            _ = LuminPackSerializer.Deserialize<Dictionary<string, int>>(scalar);
        var source = keys.ToDictionary(k => k, k => new FreshMapRecord { Number = k.Length, Text = k, Values = [k.Length] });
        source["k7"] = null!;
        var bytes = LuminPackSerializer.Serialize(source);
        for (int round = 0; round < 6; ++round)
        {
            var map = LuminPackSerializer.Deserialize<Dictionary<string, FreshMapRecord>>(bytes);
            Assert.Equal(keys, map.Keys);
            Assert.Null(map["k7"]);
            foreach (string key in keys.Where(k => k != "k7"))
            {
                Assert.Equal(key, map[key].Text);
                Assert.Equal(key.Length, map[key].Values[0]);
                map[key].Text = "changed";
                map[key].Values[0] = -1;
            }
            map.Clear();
            map["changed"] = new FreshMapRecord();
        }

        var reordered = source.ToArray();
        (reordered[6], reordered[9]) = (reordered[9], reordered[6]);
        reordered[4] = new("ó\0", new FreshMapRecord { Number = 800 });
        var changed = reordered.ToDictionary(p => p.Key, p => p.Value);
        var result = LuminPackSerializer.Deserialize<Dictionary<string, FreshMapRecord>>(LuminPackSerializer.Serialize(changed));
        Assert.Equal(changed.Keys.ToArray(), result.Keys);
        Assert.Equal(800, result["ó\0"].Number);
        Assert.Equal(64, result[keys[6]].Number);
        Assert.Equal(numbers.ToArray(), LuminPackSerializer.Deserialize<Dictionary<string, int>>(scalar).ToArray());
    }

    /// <summary>Checks independent object graphs, callback order and late publication on an indexed frozen builder.</summary>
    /// <param name="change">Whether to change a key in the middle of the input.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrozenBuilderChecksEachPayloadBeforePublishing(bool change)
    {
        byte[] bytes = Warm();
        var result = LuminPackSerializer.Deserialize<FrozenDictionary<string, FreshMapRecord>>(bytes);
        var original = result;
        original["id-002"].Values[0] = -1;
        if (change)
            "zz-005"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("id-005"u8)));
        int calls = 0;
        bool fail = true;
        FreshMapRecord.Observer = i =>
        {
            Assert.Same(original, result);
            Assert.Equal(calls++, i);
            if (fail && i == 7)
                throw new InvalidOperationException();
        };
        try
        {
            Assert.Throws<InvalidOperationException>(() => LuminPackSerializer.Deserialize(bytes, ref result));
            Assert.Equal(8, calls);
            Assert.Same(original, result);
            fail = false;
            calls = 0;
            Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize(bytes, ref result));
            Assert.Equal(12, calls);
        }
        finally
        {
            FreshMapRecord.Observer = null;
        }
        Assert.NotSame(original, result);
        Assert.Equal(-1, original["id-002"].Values[0]);
        Assert.Equal(2, result["id-002"].Values[0]);
        Assert.Equal(5, result[change ? "zz-005" : "id-005"].Number);
        Assert.Equal(5, original["id-005"].Number);
        var prior = result;
        "id-002"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().LastIndexOf("id-011"u8)));
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes, ref result));
        Assert.Same(prior, result);
    }

    /// <summary>Ensures that malformed records expose only completed entries and never poison a later successful read.</summary>
    [Fact]
    public void InvalidSuffixPreservesThePublishedPrefix()
    {
        byte[] bytes = Warm();
        byte[] duplicate = (byte[])bytes.Clone();
        int offset = duplicate.AsSpan().LastIndexOf("id-011"u8);
        Assert.True(offset >= 0);
        "id-000"u8.CopyTo(duplicate.AsSpan(offset));
        Dictionary<string, FreshMapRecord> destination = null!;
        Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(duplicate, ref destination));
        CheckPrefix(destination);
        destination = null!;
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(bytes.AsSpan(0, bytes.Length - 1), ref destination));
        CheckPrefix(destination);
        destination = null!;
        var nullKey = bytes[..(offset - sizeof(int))].Concat(new byte[] { 255, 255, 255, 255 }).Concat(bytes[(offset + 6)..]).ToArray();
        Assert.Throws<ArgumentNullException>(() => LuminPackSerializer.Deserialize(nullKey, ref destination));
        CheckPrefix(destination);
        Assert.Equal(11, LuminPackSerializer.Deserialize<Dictionary<string, FreshMapRecord>>(bytes)["id-011"].Number);

        static void CheckPrefix(Dictionary<string, FreshMapRecord> map)
        {
            Assert.Equal(11, map.Count);
            for (int i = 0; i < 11; ++i)
                Assert.Equal(i, map[$"id-{i:D3}"].Number);
            Assert.False(map.ContainsKey("id-011"));
        }
    }

    /// <summary>Checks the original add order and avoids running a callback twice when it mutates the destination.</summary>
    /// <param name="action">The mutation applied during the fifth record.</param>
    /// <param name="miss">Whether to change the first key before reading the callback-bearing values.</param>
    [Theory]
    [InlineData("resize", false)]
    [InlineData("clear", false)]
    [InlineData("remove", false)]
    [InlineData("replace", false)]
    [InlineData("throw", false)]
    [InlineData("resize", true)]
    [InlineData("clear", true)]
    [InlineData("remove", true)]
    [InlineData("replace", true)]
    [InlineData("throw", true)]
    public void CallbacksCanChangeTheDictionaryDuringAnEntry(string action, bool miss)
    {
        byte[] bytes = Warm();
        if (miss)
            "zz-000"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("id-000"u8)));
        int calls = 0;
        Dictionary<string, FreshMapRecord> destination = null!;
        FreshMapRecord.Observer = number =>
        {
            Assert.Equal(calls++, number);
            if (number != 4)
                return;
            Assert.Equal(4, destination.Count);
            Assert.Equal(3, destination["id-003"].Number);
            switch (action)
            {
                case "resize": destination.EnsureCapacity(500); break;
                case "clear": destination.Clear(); break;
                case "remove": destination.Remove("id-001"); break;
                case "replace": destination = new(StringComparer.OrdinalIgnoreCase); break;
                case "throw": throw new FormatException();
            }
        };
        try
        {
            if (action == "throw")
            {
                Assert.Throws<FormatException>(() => LuminPackSerializer.Deserialize(bytes, ref destination));
                Assert.Equal(4, destination.Count);
                Assert.Equal(5, calls);
                return;
            }
            LuminPackSerializer.Deserialize(bytes, ref destination);
            Assert.Equal(12, calls);
            Assert.Equal(action switch { "clear" or "replace" => 8, "remove" => 11, _ => 12 }, destination.Count);
            for (int i = 4; i < 12; ++i)
                Assert.Equal(i, destination[$"id-{i:D3}"].Number);
            if (action == "replace")
                Assert.Equal(5, destination["ID-005"].Number);
        }
        finally
        {
            FreshMapRecord.Observer = null;
        }
    }

    /// <summary>Checks lookups, version changes and duplicate detection after an index miss.</summary>
    [Fact]
    public void ChangedKeysPublishOnlyAfterReadingEachValue()
    {
        byte[] bytes = Warm();
        "zz-000"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("id-000"u8)));
        "zz-000"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().LastIndexOf("id-011"u8)));
        Dictionary<string, FreshMapRecord> destination = null!;
        Dictionary<string, FreshMapRecord>.Enumerator enumerator = default;
        int calls = 0;
        FreshMapRecord.Observer = number =>
        {
            Assert.Equal(calls++, number);
            Assert.Equal(number, destination.Count);
            if (number == 0)
                enumerator = destination.GetEnumerator();
            else
            {
                Assert.Equal(0, destination["zz-000"].Number);
                if (number == 1)
                    Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
            }
        };
        try
        {
            Assert.Throws<ArgumentException>(() => LuminPackSerializer.Deserialize(bytes, ref destination));
            Assert.Equal(12, calls);
            Assert.Equal(11, destination.Count);
            Assert.Equal(10, destination["id-010"].Number);
            destination.Add("last", new FreshMapRecord());
            Assert.True(destination.Remove("zz-000"));
            Assert.Equal("last", destination.Keys.Last());
        }
        finally
        {
            FreshMapRecord.Observer = null;
            enumerator.Dispose();
        }
    }

    /// <summary>Rejects unsupported modes and existing destinations without changing the caller's state.</summary>
    [Fact]
    public void UnsupportedCallsLeaveTheInputUntouched()
    {
        Span<byte> bytes = Warm();
        var reader = new LuminPackReader(ref bytes);
        reader.Advance(sizeof(int));
        Dictionary<string, int> result = null!;
        Assert.False(LuminPackMarshal.TryReadFreshPayloadMap<int, UnusedReader, LuminPackUtf8LengthOptions>(ref reader, 12, ref result));
        Assert.False(LuminPackMarshal.TryReadFreshPayloadMap<int, UnusedReader, LuminPackUtf16LengthOptions>(ref reader, 4097, ref result));
        Assert.Null(result);
        result = new() { ["keep"] = 88 };
        Assert.False(LuminPackMarshal.TryReadFreshPayloadMap<int, UnusedReader, LuminPackUtf16LengthOptions>(ref reader, 12, ref result));
        Assert.Equal(88, result["keep"]);
        Assert.Equal(sizeof(int), reader.Position);
    }

    private readonly struct UnusedReader : ILuminPackReader<int>
    {
        /// <inheritdoc/>
        public void Read<TOptions>(scoped ref LuminPackReader reader, scoped ref int value)
            where TOptions : struct, ILuminPackOptions => throw new InvalidOperationException();
    }

    /// <summary>Exercises the cold and repeated paths before changing a later record.</summary>
    /// <returns>A complete dictionary of twelve distinct object values.</returns>
    private static byte[] Warm()
    {
        var source = Enumerable.Range(0, 12).ToDictionary(i => $"id-{i:D3}", i => new FreshMapRecord { Number = i, Values = [i] });
        byte[] bytes = LuminPackSerializer.Serialize(source);
        for (int i = 0; i < 6; ++i)
            Assert.Equal(11, LuminPackSerializer.Deserialize<Dictionary<string, FreshMapRecord>>(bytes)["id-011"].Number);
        return bytes;
    }
}

/// <summary>Provides mutable nested storage and a callback that can observe the incoming dictionary.</summary>
[LuminPackable]
public sealed class FreshMapRecord
{
    [ThreadStatic] internal static Action<int>? Observer;
    public int Number;
    public string? Text;
    public int[] Values = [];

    /// <summary>Signals completion before insertion of the associated key.</summary>
    [LuminPackOnDeserialized]
    public void Completed() => Observer?.Invoke(Number);
}
#endif
