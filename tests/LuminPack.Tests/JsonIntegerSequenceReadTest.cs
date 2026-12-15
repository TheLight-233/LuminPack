#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks publication and aliasing of validated integer sequences.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonIntegerSequenceReadTest
{
    /// <summary>Verifies exact list and array destinations through all five sequence interfaces.</summary>
    [Fact]
    public void InterfaceRefillsRetainOnlyExactMutableStorage()
    {
        int[] values = Enumerable.Range(-8, 64).ToArray();
        string json = System.Text.Json.JsonSerializer.Serialize(values);
        var exact = new List<int>(new int[values.Length]);
        var live = exact.GetEnumerator();
        IEnumerable<int> enumerable = exact;
        LuminPackSerializer.DeserializeJson(json, ref enumerable);
        Assert.Same(exact, enumerable);
        Assert.Equal(values, exact);
        Assert.Throws<InvalidOperationException>(() => live.MoveNext());

        int[] backing = new int[values.Length];
        ICollection<int> collection = backing;
        LuminPackSerializer.DeserializeJson(json, ref collection);
        Assert.Same(backing, collection);
        Assert.Equal(values, backing);
        var bytes = Encoding.UTF8.GetBytes(json);
        Array.Clear(backing);
        IReadOnlyList<int> readOnlyList = backing;
        Assert.Equal(bytes.Length, LuminPackSerializer.DeserializeJson<IReadOnlyList<int>, LuminPackUtf8LengthOptions>(bytes, ref readOnlyList));
        Assert.Same(backing, readOnlyList);
        Assert.Equal(values, backing);

        var derived = new SpecializedList { 9 };
        IList<int> list = derived;
        LuminPackSerializer.DeserializeJson(json, ref list);
        Assert.IsType<List<int>>(list);
        Assert.Equal(values, list);
        Assert.Equal(9, Assert.Single(derived));
        IReadOnlyCollection<int> shorter = new int[3];
        LuminPackSerializer.DeserializeJson(json, ref shorter);
        Assert.IsType<List<int>>(shorter);
        Assert.Equal(values, shorter);
    }

    /// <summary>Verifies wrapped queue and linked node identity under growth, equal size and trimming.</summary>
    /// <param name="size">The new number of items.</param>
    [Theory]
    [InlineData(18)]
    [InlineData(40)]
    [InlineData(64)]
    public void MutableStoragePreservesOrderAndInvalidatesEnumeration(int size)
    {
        var queue = new Queue<int>(40);
        for (int i = 0; i < 40; i++) queue.Enqueue(i);
        for (int i = 0; i < 13; i++) queue.Enqueue(queue.Dequeue());
        var linked = new LinkedList<int>(queue);
        var priorFirst = linked.First;
        var priorLast = linked.Last;
        var values = Enumerable.Range(-3, size).Reverse().ToArray();
        var json = System.Text.Json.JsonSerializer.Serialize(values);
        var priorQueue = queue;
        var priorLinked = linked;
        var queueIterator = queue.GetEnumerator();
        var linkedIterator = linked.GetEnumerator();
        LuminPackSerializer.DeserializeJson(json, ref queue);
        LuminPackSerializer.DeserializeJson(json, ref linked);
        Assert.Same(priorQueue, queue);
        Assert.Same(priorLinked, linked);
        Assert.Same(priorFirst, linked.First);
        if (size < 40)
            Assert.Null(priorLast!.List);
        else
            Assert.Same(linked, priorLast!.List);
        Assert.Equal(values, queue);
        Assert.Equal(values, linked);
        Assert.Throws<InvalidOperationException>(() => queueIterator.MoveNext());
        Assert.Throws<InvalidOperationException>(() => linkedIterator.MoveNext());

        var previous = new Stack<int>([1, 2]);
        var stack = previous;
        LuminPackSerializer.DeserializeJson(json, ref stack);
        Assert.NotSame(previous, stack);
        Assert.Equal(new[] { 2, 1 }, previous);
        Assert.Equal(values, stack);
    }

    /// <summary>Checks duplicate handling, independent set interfaces and nondefault equality.</summary>
    [Fact]
    public void SetContractsKeepTheirComparerAndPublicationRules()
    {
        var values = Enumerable.Range(0, 128).Select(i => i * 17 % 101).ToArray();
        var json = System.Text.Json.JsonSerializer.Serialize(values);
        var set = new HashSet<int> { 500 };
        var live = set.GetEnumerator();
        var prior = set;
        LuminPackSerializer.DeserializeJson(json, ref set);
        Assert.Same(prior, set);
        Assert.Equal(values.Distinct(), set);
        Assert.Throws<InvalidOperationException>(() => live.MoveNext());
        var custom = new HashSet<int>(new ParityComparer());
        var comparer = custom.Comparer;
        LuminPackSerializer.DeserializeJson(json, ref custom);
        Assert.Same(comparer, custom.Comparer);
        Assert.Equal(new[] { 0, 17 }, custom);

        ISet<int> writable = custom;
        IReadOnlySet<int> readOnly = custom;
        LuminPackSerializer.DeserializeJson(json, ref writable);
        LuminPackSerializer.DeserializeJson(json, ref readOnly);
        Assert.NotSame(custom, writable);
        Assert.NotSame(custom, readOnly);
        Assert.Equal(values.Distinct(), writable);
        Assert.Equal(values.Distinct(), readOnly);
        Assert.Equal(new[] { 0, 17 }, custom);
        var sorted = new SortedSet<int>(Enumerable.Range(0, 128));
        var identity = sorted;
        LuminPackSerializer.DeserializeJson(json, ref sorted);
        Assert.Same(identity, sorted);
        Assert.Equal(values.Distinct().OrderBy(x => x), sorted);
    }

    /// <summary>Checks an oversized duplicate run cannot reserve thousands of unused buckets.</summary>
    [Fact]
    public void DuplicateInterfacesDeclineExcessCapacity()
    {
        string json = "[" + string.Join(",", Enumerable.Repeat("42", 4097)) + "]";
        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        ISet<long> set = null!;
        IReadOnlySet<int> view = null!;
        LuminPackSerializer.DeserializeJson<ISet<long>, LuminPackUtf8LengthOptions>(utf8, ref set);
        LuminPackSerializer.DeserializeJson(json, ref view);
        Assert.Equal(42L, Assert.Single(set));
        Assert.Equal(42, Assert.Single(view));
        Assert.InRange(Assert.IsType<HashSet<long>>(set).EnsureCapacity(0), 1, 16);
        Assert.InRange(Assert.IsType<HashSet<int>>(view).EnsureCapacity(0), 1, 16);
    }

    /// <summary>Preserves the prefix of completed values when the scalar fallback fails.</summary>
    [Fact]
    public void OverflowRetainsTheOriginalStreamingFailureBoundary()
    {
        var queue = new Queue<long>([97, 98]);
        var prior = queue;
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson("[3,4,5,6,9223372036854775808]", ref queue));
        Assert.Same(prior, queue);
        Assert.Equal(new long[] { 3, 4, 5, 6 }, queue);
    }

    /// <summary>A derived list must not enter the exact list path.</summary>
    private sealed class SpecializedList : List<int> { }

    /// <summary>Identifies all even values and all odd values.</summary>
    private sealed class ParityComparer : IEqualityComparer<int>
    {
        /// <inheritdoc/>
        public bool Equals(int x, int y) => (x & 1) == (y & 1);

        /// <inheritdoc/>
        public int GetHashCode(int obj) => obj & 1;
    }
}
#endif
