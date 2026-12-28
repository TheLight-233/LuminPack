#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR
using System.Collections.Immutable;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises complete checked reads against earlier immutable text sequences.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class ImmutableTextSequenceTest
{
#if NET10_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks that a null element is distinct from the empty sentinel and the original root remains intact.</summary>
    [Fact]
    public void StackCursorOnlyConsumesItsLocal()
    {
        var expected = new object();
        var root = ImmutableStack<object?>.Empty.Push(expected).Push(null);
        var local = root;
        Assert.True(global::LuminPack.Code.LuminPackCollectionAccess.TryTakeImmutableStackItem(ref local, out var item));
        Assert.Null(item);
        Assert.Same(root.Pop(), local);
        Assert.True(global::LuminPack.Code.LuminPackCollectionAccess.TryTakeImmutableStackItem(ref local, out item));
        Assert.Same(expected, item);
        Assert.False(global::LuminPack.Code.LuminPackCollectionAccess.TryTakeImmutableStackItem(ref local, out item));
        Assert.Null(item);
        Assert.Same(ImmutableStack<object?>.Empty, local);
        Assert.Null(root.Peek());
        Assert.Same(expected, root.Pop().Peek());
    }
#endif

    /// <summary>Checks captured stack order before and after the queue caches a reverse traversal.</summary>
    [Fact]
    public void JsonStackAndQueueSegmentsKeepTheirOwnOrder()
    {
        string[] values = ["front", null!, "", "a\nb", "\u4e2d", "tail", new string('x', 65)];
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(values));
        var queue = ImmutableQueue.CreateRange(values.Take(2));
        foreach (string item in values.Skip(2))
            queue = queue.Enqueue(item);

        string expected = LuminPackSerializer.SerializeJson(values);
        Assert.Equal(expected, LuminPackSerializer.SerializeJson(stack));
        Assert.Equal(expected, LuminPackSerializer.SerializeJson<IImmutableStack<string>>(stack));
        Assert.Equal(expected, LuminPackSerializer.SerializeJson(queue));
        Assert.Equal(expected, LuminPackSerializer.SerializeJson<IImmutableQueue<string>>(queue));
        Assert.Equal(values, queue.ToArray());
        Assert.Equal(expected, LuminPackSerializer.SerializeJson(queue));
        Assert.Equal(expected, LuminPackSerializer.SerializeJson<IImmutableQueue<string>>(queue));
        Assert.Equal(values, stack.ToArray());
        Assert.Equal("[]", LuminPackSerializer.SerializeJson(ImmutableStack<string>.Empty));
    }

    /// <summary>Exercises the concrete and interface readers with every built-in string framing.</summary>
    [Fact]
    public void EqualBinarySequencesReuseOnlyVerifiedInstances()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8VarIntOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8TokenOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            var source = Values();
            byte[] wire = LuminPackSerializer.Serialize<string[], TOptions>(source);
            ImmutableList<string> list = null!;
            ImmutableQueue<string> queue = null!;
            ImmutableStack<string> stack = null!;
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableList<string>, TOptions>(wire, ref list));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableQueue<string>, TOptions>(wire, ref queue));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<ImmutableStack<string>, TOptions>(wire, ref stack));
            Assert.Equal(source, list);
            Assert.Equal(source, queue);
            Assert.Equal(source, stack);

            IImmutableList<string> sameList = list;
            IImmutableQueue<string> sameQueue = queue;
            IImmutableStack<string> sameStack = stack;
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<IImmutableList<string>, TOptions>(wire, ref sameList));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<IImmutableQueue<string>, TOptions>(wire, ref sameQueue));
            Assert.Equal(wire.Length, LuminPackSerializer.Deserialize<IImmutableStack<string>, TOptions>(wire, ref sameStack));
            Assert.Same(list, sameList);
            Assert.Same(stack, sameStack);
            Assert.Equal(source, sameQueue);
            if (global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out _, out var back, out _) && back!.IsEmpty)
                Assert.Same(queue, sameQueue);

            var prefix = wire.AsSpan(0, wire.Length - 1).ToArray();
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<ImmutableList<string>, TOptions>(prefix, ref list));
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize<ImmutableStack<string>, TOptions>(prefix, ref stack));
            Assert.Same(list, sameList);
            Assert.Same(stack, sameStack);
        }
    }

    /// <summary>Checks mismatches, shorter prefixes, extra elements and null slots against old results.</summary>
    /// <param name="json">Whether to use JSON instead of the binary length profile.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedSequencesKeepOrderAndDoNotMutateTheCandidate(bool json)
    {
        string?[] source = Values();
        source[2] = null;
        foreach (int index in new[] { 0, 1, 2, 24, source.Length - 1 })
        {
            string?[] changed = (string?[])source.Clone();
            changed[index] = "replacement";
            Check(changed);
        }
        Check(source[..16]);
        Check(source[..1]);
        Check([]);
        Check([.. source, "extra"]);
        Check([.. source, .. source, .. source]);

        void Check(string?[] input)
        {
            var list = ImmutableList.CreateRange(source);
            var queue = ImmutableQueue.CreateRange(source);
            var stack = ImmutableStack.CreateRange(Enumerable.Reverse(source));
            var previous = (list, queue, stack);
            if (json)
            {
                string text = LuminPackSerializer.SerializeJson(input);
                LuminPackSerializer.DeserializeJson(text, ref list);
                LuminPackSerializer.DeserializeJson(text, ref queue);
                LuminPackSerializer.DeserializeJson(text, ref stack);
            }
            else
            {
                byte[] wire = LuminPackSerializer.Serialize(input);
                Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref list));
                Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref queue));
                Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref stack));
            }
            Assert.Equal(input, list);
            Assert.Equal(input, queue);
            Assert.Equal(input, stack);
            Assert.Equal(source, previous.list);
            Assert.Equal(source, previous.queue);
            Assert.Equal(source, previous.stack);
        }
    }

    /// <summary>Checks staged prefixes, single replacements, input failures and the pooled suffix.</summary>
    [Fact]
    public void BinaryListEditsShareOnlyVerifiedReferences()
    {
        Check<LuminPackUtf16LengthOptions>();
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16TokenOptions>();
        Check<LuminPackUtf8TokenOptions>();
        Check<LuminPackUtf16VarIntOptions>();
        Check<LuminPackUtf8VarIntOptions>();

        static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            // Token framing represents a null string with the same terminator as an empty string.
            string? nullRecord = typeof(TOptions) == typeof(LuminPackUtf16TokenOptions) ||
                typeof(TOptions) == typeof(LuminPackUtf8TokenOptions) ? string.Empty : null;
            string?[] source = Values();
            source[2] = nullRecord;
            var original = ImmutableList.CreateRange(source);
            foreach (int index in new[] { 0, 1, 2, 3, 24, source.Length - 1 })
            {
                string?[] edits = (string?[])source.Clone();
                edits[index] = index == 0 ? null : "edited";
                byte[] bytes = LuminPackSerializer.Serialize<string?[], TOptions>(edits);
                IImmutableList<string?> result = original;
                Assert.ThrowsAny<Exception>(() =>
                    LuminPackSerializer.Deserialize<IImmutableList<string?>, TOptions>(bytes[..^1], ref result));
                Assert.Same(original, result);
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<IImmutableList<string?>, TOptions>(bytes, ref result));
                Assert.NotSame(original, result);
                for (int i = 0; i < edits.Length; i++)
                {
                    Assert.Same(source[i], original[i]);
                    if (i == index)
                        Assert.Equal(edits[i] ?? nullRecord, result[i]);
                    else
                        Assert.Same(source[i], result[i]);
                }
            }

            foreach (int[] changes in new[] { new[] { 0, 1 }, new[] { 0, 2 }, new[] { 1, 2 }, new[] { 2, 3 }, new[] { 3, 17, 48 } })
            {
                string?[] edits = (string?[])source.Clone();
                foreach (int index in changes)
                    edits[index] = "edit-" + index;
                var result = original;
                byte[] bytes = LuminPackSerializer.Serialize<string?[], TOptions>(edits);
                Assert.Equal(bytes.Length, LuminPackSerializer.Deserialize<ImmutableList<string?>, TOptions>(bytes, ref result));
                Assert.Equal(edits, result.ToArray());
                Assert.Equal(source, original.ToArray());
            }
        }

        string?[] large = Enumerable.Range(0, 4097).Select(i => i % 7 == 0 ? null : $"large-{i}").ToArray();
        var before = ImmutableList.CreateRange(large);
        large[0] = "changed";
        large[3] = null;
        var after = before;
        byte[] wire = LuminPackSerializer.Serialize(large);
        Assert.ThrowsAny<Exception>(() => LuminPackSerializer.Deserialize(wire[..^1], ref after));
        Assert.Same(before, after);
        Assert.Equal(wire.Length, LuminPackSerializer.Deserialize(wire, ref after));
        Assert.Equal(large, after.ToArray());
        Assert.Same(before[4096], after[4096]);
    }

    /// <summary>Checks JSON seed limits and escaped versus raw text in concrete and interface readers.</summary>
    [Fact]
    public void JsonRequiresAnEqualSequenceThroughTheClosingToken()
    {
        string?[] items = Values();
        items[7] = null;
        var list = ImmutableList.CreateRange(items);
        var queue = ImmutableQueue.CreateRange(items);
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(items));
        string document = LuminPackSerializer.SerializeJson(items).Replace("first", "\\u0066irst");
        IImmutableList<string?> existingList = list;
        IImmutableQueue<string?> existingQueue = queue;
        IImmutableStack<string?> existingStack = stack;
        LuminPackSerializer.DeserializeJson(document, ref existingList);
        LuminPackSerializer.DeserializeJson(document, ref existingQueue);
        LuminPackSerializer.DeserializeJson(document, ref existingStack);
        Assert.Same(list, existingList);
        Assert.Same(stack, existingStack);
        Assert.Equal(items, existingQueue);

        string longDocument = LuminPackSerializer.SerializeJson(Enumerable.Repeat("first", 4097).ToArray());
        LuminPackSerializer.DeserializeJson(longDocument, ref list);
        Assert.Equal(4097, list.Count);
        LuminPackSerializer.DeserializeJson("[\"first\",null]", ref list);
        Assert.Equal(new string?[] { "first", null }, list);
    }

    /// <summary>Checks exact lengths, prefix replay, list seeding and valid suffixes through both encodings.</summary>
    [Fact]
    public void JsonTextEditsPreserveTheCandidateAndOnlyShareVerifiedNodes()
    {
        Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<LuminPackUtf16TokenOptions>(Encoding.Unicode);
        Check<LuminPackOptions<LuminPackUtf16LengthStrings, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>(Encoding.Unicode);
        Check<LuminPackOptions<LuminPackUtf8LengthStrings, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>>(Encoding.UTF8);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            foreach (int length in new[] { 1, 2, 8, 15, 16, 257, 4096, 4097 })
            {
                string?[] source = Enumerable.Range(0, length).Select(i => i % 11 == 5 ? null : $"s-{i}").ToArray();
                var list = ImmutableList.CreateRange(source);
                var stack = ImmutableStack.CreateRange(Enumerable.Reverse(source));
                var queue = ImmutableQueue.CreateRange(source);

                string?[] first = source.ToArray();
                first[0] = "change-\u4e2d";
                string?[] two = first.ToArray();
                two[Math.Min(length - 1, 1)] = "second-\\\"";
                string?[] middle = source.ToArray();
                middle[length / 2] = "";
                foreach (var text in new[] { source, first, two, middle, source[..^1], [.. source, null], [.. first, "more"] })
                {
                    var data = encoding.GetBytes(LuminPackSerializer.SerializeJson(text));
                    IImmutableList<string?> resultList = list;
                    IImmutableStack<string?> resultStack = stack;
                    IImmutableQueue<string?> resultQueue = queue;
                    LuminPackSerializer.DeserializeJson<IImmutableList<string?>, TOptions>(data, ref resultList);
                    LuminPackSerializer.DeserializeJson<IImmutableStack<string?>, TOptions>(data, ref resultStack);
                    LuminPackSerializer.DeserializeJson<IImmutableQueue<string?>, TOptions>(data, ref resultQueue);
                    Assert.Equal(text, resultList);
                    Assert.Equal(text, resultStack);
                    Assert.Equal(text, resultQueue);
                    if (ReferenceEquals(text, source) && length <= 4096)
                    {
                        Assert.Same(list, resultList);
                        Assert.Same(stack, resultStack);
                    }
                    if (ReferenceEquals(text, first) && length > 1)
                    {
                        Assert.Same(stack.Pop(), resultStack.Pop());
                        if (length <= 4096)
                            Assert.Same(list[1], resultList[1]);
                    }
                }
                Assert.Equal(source, list);
                Assert.Equal(source, stack);
                Assert.Equal(source, queue);
            }
        }
    }

    /// <summary>Exercises replay on early close and rejects incomplete edits before publishing a result.</summary>
    [Fact]
    public void JsonFailuresLeaveTheOriginalSequencePublished()
    {
        var source = Values();
        var list = ImmutableList.CreateRange(source);
        var stack = ImmutableStack.CreateRange(Enumerable.Reverse(source));
        var queue = ImmutableQueue.CreateRange(source);
        foreach (var prefix in new[] { source, [.. source.Take(24)], ["x", "y", .. source.Skip(2)] })
        {
            string unfinished = LuminPackSerializer.SerializeJson(prefix)[..^1];
            foreach (string document in new[] { unfinished, unfinished + ",\"bad\\u00XZ\"]", unfinished + ",\"unfinished" })
            {
                var currentList = list;
                var currentQueue = queue;
                var currentStack = stack;
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(document, ref currentList));
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(document, ref currentStack));
                Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson(document, ref currentQueue));
                Assert.Same(list, currentList);
                Assert.Same(stack, currentStack);
                Assert.Same(queue, currentQueue);
            }
        }
    }

#if NET10_0_OR_GREATER && !LUMINPACK_TEST_NETSTANDARD_CORE
    /// <summary>Checks the front-only queue path separately from ordinary split queue enumeration.</summary>
    [Fact]
    public void JsonQueueRetainsTheForwardTailOnlyAtExactLength()
    {
        var source = Values();
        var queue = global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableQueue(source, source.Length);
        if (!global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(queue, out var before, out var back, out _) ||
            !back!.IsEmpty)
            return;
        var changed = source.ToArray();
        changed[0] = "new";
        var result = queue;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(changed), ref result);
        Assert.Equal(changed, result);
        Assert.Equal(source, queue);
        if (global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(result, out var after, out back, out _) &&
            back!.IsEmpty && global::System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled)
            Assert.Same(before!.Pop(), after!.Pop());
        result = queue;
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(changed[..^1]), ref result);
        Assert.Equal(changed[..^1], result);
        result = queue.Enqueue("back");
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(source), ref result);
        Assert.Equal(source, result);
    }
#endif

    /// <summary>Builds a mixed text prefix with repeated, compact and non-Latin characters.</summary>
    /// <returns>A top-first wire sequence.</returns>
    private static string[] Values()
    {
        var values = Enumerable.Range(0, 49).Select(i => $"item-\u00ff-\u4e2d\ud83d\ude03-{i}").ToArray();
        values[0] = "first";
        values[1] = "";
        values[17] = values[16];
        return values;
    }
}
#endif
