#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

    /// <summary>Only directly list-backed wrappers may copy a completed integer run into mutable storage.</summary>
    /// <param name="count">The short, boundary or pooled input length.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(513)]
    public void WrappersKeepTheirStorageAndPublicationRules(int count)
    {
        var items = Enumerable.Range(-4, count).ToArray();
        string json = LuminPackSerializer.SerializeJson(items);
        var backing = new List<int> { 77, 88 };
        var mutable = new Collection<int>(backing);
        var observed = new ObservableCollection<int> { 1 };
        var builder = new ReadOnlyCollectionBuilder<int> { 42 };
        var prior = (mutable, observed, builder);
        using var oldList = backing.GetEnumerator();
        using var oldObservable = observed.GetEnumerator();
        using var oldBuilder = builder.GetEnumerator();
        LuminPackSerializer.DeserializeJson(json, ref mutable);
        LuminPackSerializer.DeserializeJson<ObservableCollection<int>, TestStrictUtf8Length>(Encoding.UTF8.GetBytes(json), ref observed);
        LuminPackSerializer.DeserializeJson(json, ref builder);
        Assert.Same(prior.mutable, mutable);
        Assert.Same(prior.observed, observed);
        Assert.Same(prior.builder, builder);
        Assert.Equal(items, backing);
        Assert.Equal(items, observed);
        Assert.Equal(items, builder);
        Assert.Throws<InvalidOperationException>(() => oldList.MoveNext());
        Assert.Throws<InvalidOperationException>(() => oldObservable.MoveNext());
        Assert.Throws<InvalidOperationException>(() => oldBuilder.MoveNext());

        var readOnly = new ReadOnlyCollection<int>(new[] { 123 });
        var readOnlyObservable = new ReadOnlyObservableCollection<int>(new ObservableCollection<int> { 456 });
        var old = (readOnly, readOnlyObservable);
        LuminPackSerializer.DeserializeJson(json, ref readOnly);
        LuminPackSerializer.DeserializeJson(json, ref readOnlyObservable);
        Assert.NotSame(old.readOnly, readOnly);
        Assert.NotSame(old.readOnlyObservable, readOnlyObservable);
        Assert.Equal(items, readOnly);
        Assert.Equal(items, readOnlyObservable);
        Assert.Equal(123, Assert.Single(old.readOnly));
        Assert.Equal(456, Assert.Single(old.readOnlyObservable));
    }

    /// <summary>Notifications and derived overrides still run in the original clear and insert order.</summary>
    [Fact]
    public void IntegerWrappersRespectPublicMutations()
    {
        const string json = "[4,5,6,7]";
        var observed = new ObservableCollection<int> { 23 };
        var changes = new List<int>();
        observed.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
                changes.Add(-1);
            else
                changes.Add((int)args.NewItems![0]!);
        };
        LuminPackSerializer.DeserializeJson(json, ref observed);
        Assert.Equal(new[] { -1, 4, 5, 6, 7 }, changes);

        var properties = new ObservableCollection<int> { 23 };
        var counts = new List<int>();
        ((INotifyPropertyChanged)properties).PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(properties.Count))
                counts.Add(properties.Count);
        };
        LuminPackSerializer.DeserializeJson(json, ref properties);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, counts);
        Collection<int> specialized = new OffsetCollection();
        LuminPackSerializer.DeserializeJson(json, ref specialized);
        Assert.Equal(new[] { 14, 15, 16, 17 }, specialized);

        var inner = new List<int> { 91 };
        var nested = new Collection<int>(new ReadOnlyCollection<int>(inner));
        Assert.Throws<NotSupportedException>(() => LuminPackSerializer.DeserializeJson(json, ref nested));
        Assert.Equal(91, Assert.Single(inner));
    }

    /// <summary>A failed compact probe must retain each public insertion through the last complete value.</summary>
    [Fact]
    public void IntegerWrappersKeepFailurePrefixes()
    {
        const string json = "[1,2,3,4,5,6,7,8,9,10,11,2147483648]";
        var mutable = new Collection<int> { 93 };
        var observed = new ObservableCollection<int> { 94 };
        var builder = new ReadOnlyCollectionBuilder<int> { 95 };
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json, ref mutable));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json, ref observed));
        Assert.Throws<FormatException>(() => LuminPackSerializer.DeserializeJson(json, ref builder));
        var expected = Enumerable.Range(1, 11);
        Assert.Equal(expected, mutable);
        Assert.Equal(expected, observed);
        Assert.Equal(expected, builder);
    }

    /// <summary>An insertion hook that would be bypassed by writes to the underlying list.</summary>
    private sealed class OffsetCollection : Collection<int>
    {
        /// <inheritdoc/>
        protected override void InsertItem(int index, int item) => base.InsertItem(index, item + 10);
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
