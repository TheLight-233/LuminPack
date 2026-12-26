#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using LuminPack;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks both orders of mixed text and raw pairs through dictionary interfaces.</summary>
public sealed class DictionaryInterfaceWriteTest
{
    /// <summary>Compares small map roots with per-field records across count, capacity and storage boundaries.</summary>
    [Fact]
    public void StringKeyedRecordsRetainPairOrderAndCompleteTheTail()
    {
        foreach (int count in new[] { 0, 1, 8, 16, 64, 65 })
        {
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
                values.Add("Key-" + i.ToString("D5"), (i % 5) switch
                {
                    0 => null, 1 => "", 2 => "tiny", 3 => "Résumé", _ => "\u0100\u754C",
                });
            Check(values);
        }

        foreach (int length in new[] { 1200, 2024, 2035, 2036, 2037, 2048, 70_000 })
        {
            string text = new string('x', length);
            Check(new Dictionary<string, string?> { [""] = null, [text] = "", ["tail"] = "after" });
            Check(new Dictionary<string, string?> { ["a"] = "", ["middle"] = text + '\u0100', ["end"] = null });
            Check(new Dictionary<string, string?> { ["first"] = "", [text + '\u0100'] = text, ["end"] = "after" });
        }

        static void Check(Dictionary<string, string?> pairs)
        {
            byte[] expected = BitConverter.GetBytes(pairs.Count).Concat(pairs.SelectMany(pair =>
                LuminPackSerializer.Serialize(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();
            var wrapper = new ReadOnlyDictionary<string, string?>(pairs);
            Assert.Equal(expected, LuminPackSerializer.Serialize(pairs));
            Assert.Equal(expected, LuminPackSerializer.Serialize(wrapper));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IDictionary<string, string?>>(pairs));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, string?>>(wrapper));
            if (pairs.Count <= 64 && LuminPackMarshal.CanPopulateDictionaryEntries<string, string?>())
                Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringMapRecord(pairs));
            if (pairs.Count > 64)
                Assert.Null(LuminPackCollectionAccess.TryAllocateStringMapRecord(pairs));

            var numbers = pairs.Keys.Select((key, index) => (key, index)).ToDictionary(item => item.key, item => long.MinValue + item.index);
            expected = BitConverter.GetBytes(numbers.Count).Concat(numbers.SelectMany(pair =>
                LuminPackSerializer.Serialize(pair.Key).Concat(BitConverter.GetBytes(pair.Value)))).ToArray();
            Assert.Equal(expected, LuminPackSerializer.Serialize(numbers));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IDictionary<string, long>>(numbers));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, long>>(numbers));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyDictionary<string, long>(numbers)));
        }
    }

    /// <summary>Requires a known framework backing, plain values and the original enumeration order.</summary>
    [Fact]
    public void StringMapKeepsCustomEnumerationAndSparseStorage()
    {
        var source = new ReverseTextMap { ["a"] = 4, ["b"] = 7 };
        IReadOnlyDictionary<string, int> readOnly = source;
        var wrapper = new ReadOnlyDictionary<string, int>(source);
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringMapRecord(source));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringMapRecord(wrapper));
        Assert.Null(LuminPackCollectionAccess.TryAllocateStringMapRecord(new Dictionary<string, object> { ["a"] = new() }));
        var expected = LuminPackSerializer.Serialize(new Dictionary<string, int> { ["b"] = 7, ["a"] = 4 });
        Assert.Equal(expected, LuminPackSerializer.Serialize(readOnly));
        Assert.Equal(expected, LuminPackSerializer.Serialize(wrapper));

        var sparse = new Dictionary<string, int> { ["b"] = 7, ["removed"] = 5, ["a"] = 4 };
        sparse.Remove("removed");
        if (LuminPackMarshal.CanPopulateDictionaryEntries<string, int>())
            Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringMapRecord(sparse));
        Assert.Equal(expected, LuminPackSerializer.Serialize(sparse));
        Assert.Equal(expected, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, int>>(sparse));
    }

    /// <summary>Checks removed slots, replacement order and private writer growth across a sparse traversal.</summary>
    [Fact]
    public void SparseStringKeysPreserveOrderAndStorageAcrossGrowth()
    {
        foreach (int count in new[] { 8, 64, 65, 512, 4096 })
        {
            var pairs = new Dictionary<string, string?>(count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
                pairs.Add(i.ToString(), i % 5 == 0 ? null : new string((char)(i + 48), i % 32));
            string[] keys = pairs.Keys.ToArray();
            pairs.Remove(keys[0]);
            pairs.Remove(keys[count / 2]);
            pairs.Remove(keys[count - 1]);
            Check(pairs);
            for (int index = count / 4; index < count / 2; index++)
                pairs.Remove(keys[index]);
            pairs.Add("replacement", new string('a', 1400));
            pairs.Add("after", new string('\u0100', 70_000));
            Check(pairs);
            foreach (string key in keys)
                pairs.Remove(key);
            Check(pairs);
        }

        static void Check(Dictionary<string, string?> pairs)
        {
            var contents = pairs.ToArray();
            byte[] expected = BitConverter.GetBytes(contents.Length).Concat(contents.SelectMany(pair =>
                LuminPackSerializer.Serialize(pair.Key).Concat(LuminPackSerializer.Serialize(pair.Value)))).ToArray();
            var active = pairs.GetEnumerator();
            byte[] output = LuminPackSerializer.Serialize(pairs);
            Assert.Equal(expected, output);
            Assert.Equal(expected, LuminPackSerializer.Serialize<IDictionary<string, string?>>(pairs));
            Assert.Equal(expected, LuminPackSerializer.Serialize<IReadOnlyDictionary<string, string?>>(pairs));
            Assert.Equal(expected, LuminPackSerializer.Serialize(new ReadOnlyDictionary<string, string?>(pairs)));
            if (LuminPackMarshal.CanPopulateDictionaryEntries<string, string?>())
                Assert.Equal(expected, LuminPackCollectionAccess.TryAllocateStringMapRecord(pairs));

            foreach (var (key, value) in contents)
            {
                Assert.True(active.MoveNext());
                Assert.Same(key, active.Current.Key);
                Assert.Same(value, active.Current.Value);
            }
            Assert.False(active.MoveNext());
            var original = (byte[])output.Clone();
            _ = LuminPackSerializer.Serialize(new Dictionary<string, string?> { ["other"] = "data" });
            Assert.Equal(original, output);
        }
    }

    /// <summary>Exposes a reversed interface view of string keys.</summary>
    private sealed class ReverseTextMap : Dictionary<string, int>, IDictionary<string, int>, IReadOnlyDictionary<string, int>
    {
        /// <summary>Enumerates the two test pairs in reverse insertion order.</summary>
        /// <returns>The interface enumerator.</returns>
        IEnumerator<KeyValuePair<string, int>> IEnumerable<KeyValuePair<string, int>>.GetEnumerator()
        {
            yield return new KeyValuePair<string, int>("b", this["b"]);
            yield return new KeyValuePair<string, int>("a", this["a"]);
        }
    }

    /// <summary>Checks growth, sparse storage, nullable values and typed wrappers against the concrete writer.</summary>
    [Fact]
    public void MixedEntriesMatchTheirConcreteWriters()
    {
        var source = new Dictionary<long, string?>();
        var reverse = new Dictionary<string, Guid>();
        for (int index = 0; index <= 640; index++)
        {
            if (index is 0 or 1 or 2 or 16 or 256 or 640)
            {
                Check(source);
                CheckReverse(reverse);
            }
            string name = new string(index % 3 == 0 ? '\u0100' : '\u00E9', index % 53) + index;
            source.Add(long.MinValue + index, index % 7 == 0 ? null : index % 7 == 1 ? string.Empty : name);
            reverse.Add(name, new Guid(index, 2, 3, new byte[8]));
        }
        source.Remove(long.MinValue + 10);
        reverse.Remove(reverse.Keys.ElementAt(10));
        Check(source);
        CheckReverse(reverse);

        static void Check(Dictionary<long, string?> items)
        {
            var expected = LuminPackSerializer.Serialize(items);
            IDictionary<long, string?> mutable = items;
            IReadOnlyDictionary<long, string?> readOnly = items;
            IReadOnlyDictionary<long, string?> wrapped = new ReadOnlyDictionary<long, string?>(items);
            Assert.Equal(expected, LuminPackSerializer.Serialize(mutable));
            Assert.Equal(expected, LuminPackSerializer.Serialize(readOnly));
            Assert.Equal(expected, LuminPackSerializer.Serialize(wrapped));
            Assert.Equal(LuminPackSerializer.Serialize<Dictionary<long, string?>, LuminPackUtf8VarIntOptions>(items),
                LuminPackSerializer.Serialize<IReadOnlyDictionary<long, string?>, LuminPackUtf8VarIntOptions>(readOnly));
        }

        static void CheckReverse(Dictionary<string, Guid> items)
        {
            var expected = LuminPackSerializer.Serialize(items);
            IDictionary<string, Guid> mutable = items;
            IReadOnlyDictionary<string, Guid> readOnly = items;
            Assert.Equal(expected, LuminPackSerializer.Serialize(mutable));
            Assert.Equal(expected, LuminPackSerializer.Serialize(readOnly));
            Span<byte> exact = new byte[expected.Length];
            var writer = new LuminPackWriter(ref exact);
            LuminPackSerializer.Serialize(ref writer, in readOnly);
            Assert.Equal(expected.Length, writer.Position);
            Assert.True(exact.SequenceEqual(expected));
        }
    }

    /// <summary>Checks that interface enumeration of a derived dictionary remains observable.</summary>
    [Fact]
    public void DerivedEnumerationKeepsItsOwnOrder()
    {
        var source = new ReverseMap { [1] = "one", [2] = "two" };
        var expected = LuminPackSerializer.Serialize(new Dictionary<int, string> { [2] = "two", [1] = "one" });
        IDictionary<int, string> mutable = source;
        IReadOnlyDictionary<int, string> readOnly = source;
        Assert.Equal(expected, LuminPackSerializer.Serialize(mutable));
        Assert.Equal(expected, LuminPackSerializer.Serialize(readOnly));
    }

    /// <summary>Enumerates the same pairs as the base dictionary, in the opposite order.</summary>
    private sealed class ReverseMap : Dictionary<int, string>, IDictionary<int, string>, IReadOnlyDictionary<int, string>
    {
        /// <summary>Returns the reversed public sequence.</summary>
        /// <returns>The interface enumerator.</returns>
        IEnumerator<KeyValuePair<int, string>> IEnumerable<KeyValuePair<int, string>>.GetEnumerator()
        {
            yield return new KeyValuePair<int, string>(2, this[2]);
            yield return new KeyValuePair<int, string>(1, this[1]);
        }
    }
}
#endif
