#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.ObjectModel;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks both orders of mixed text and raw pairs through dictionary interfaces.</summary>
public sealed class DictionaryInterfaceWriteTest
{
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
