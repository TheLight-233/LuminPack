#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using LuminPack;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises complete JSON validation before reusing immutable string sets.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonImmutableStringSetTest
{
    /// <summary>Matches exact hash sets and default set interfaces in the incoming enumeration order.</summary>
    [Fact]
    public void VerifiedEntriesRetainOnlyEligibleSets()
    {
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Token>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            foreach (int size in new[] { 1, 2, 4, 5, 33, 4096, 4097 })
            {
                var original = Enumerable.Range(0, size).Select(i => i switch
                {
                    0 => null!,
                    1 => "",
                    2 => "\t\n\\\"",
                    3 => "\u00E9\u4E2D\ud83d\ude00",
                    _ => "value-" + i
                }).ToImmutableHashSet();
                var entries = original.ToArray();
                var target = original;
                IImmutableSet<string> view = original;
                var data = encoding.GetBytes(LuminPackSerializer.SerializeJson(entries));
                LuminPackSerializer.DeserializeJson<ImmutableHashSet<string>, TOptions>(data, ref target);
                LuminPackSerializer.DeserializeJson<IImmutableSet<string>, TOptions>(data, ref view);
                Assert.Equal(entries, target.ToArray());
                Assert.Equal(entries, view.ToArray());
                if (size <= 4096)
                {
                    Assert.Same(original, target);
                    Assert.Same(original, view);
                }

                entries[size / 2] = "changed";
                data = encoding.GetBytes(LuminPackSerializer.SerializeJson(entries));
                LuminPackSerializer.DeserializeJson<ImmutableHashSet<string>, TOptions>(data, ref target);
                Assert.NotSame(original, target);
                Assert.True(target.SetEquals(entries));
                Assert.False(original.Contains("changed"));
                Assert.True(target.Add("new").Remove("changed").Contains("new"));
            }
        }
    }

    /// <summary>Ignores foreign comparers and handles duplicates, reordered equal sets, growth and shrinkage.</summary>
    [Fact]
    public void ReplacementsUseTheFrameworkDefaultAndEveryInputElement()
    {
        var old = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a");
        var concrete = old;
        IImmutableSet<string> view = ImmutableSortedSet.Create(StringComparer.OrdinalIgnoreCase, "a");
        const string data = "[\"a\",\"A\",\"a\",null,\"a\",null]";
        LuminPackSerializer.DeserializeJson(data, ref concrete);
        LuminPackSerializer.DeserializeJson(data, ref view);
        Assert.Same(EqualityComparer<string>.Default, concrete.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, Assert.IsType<ImmutableHashSet<string>>(view).KeyComparer);
        Assert.True(concrete.SetEquals(["a", "A", null!]));
        Assert.True(view.SetEquals(concrete));
        Assert.Single(old);

        var many = Enumerable.Range(0, 137).Select(i => "entry-" + i).ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(many), ref concrete);
        var previous = concrete;
        var changed = previous.Reverse().Append(previous.First()).ToArray();
        LuminPackSerializer.DeserializeJson(LuminPackSerializer.SerializeJson(changed), ref concrete);
        Assert.True(concrete.SetEquals(many));
        Assert.NotSame(previous, concrete);
        LuminPackSerializer.DeserializeJson("[\"entry-0\"]", ref concrete);
        Assert.Equal("entry-0", Assert.Single(concrete));
        LuminPackSerializer.DeserializeJson("[]", ref concrete);
        Assert.Same(ImmutableHashSet<string>.Empty, concrete);
    }

    /// <summary>Rechecks a default-comparer tree when identical text is no longer in the current culture's order.</summary>
    [Fact]
    public void SortedCandidatesAreRevalidatedInTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var source = ImmutableSortedSet.Create("a", "\u00E4", "d", "e", "f", "z");
            var value = source;
            var data = LuminPackSerializer.SerializeJson(source);
            LuminPackSerializer.DeserializeJson(data, ref value);
#if NET10_0_OR_GREATER
            Assert.Same(source, value);
#endif
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            LuminPackSerializer.DeserializeJson(data, ref value);
            Assert.NotSame(source, value);
            Assert.Equal(new[] { "a", "d", "e", "f", "z", "\u00E4" }, value);
            Assert.True(value.Contains("\u00E4"));
            Assert.Equal("z", value.Remove("\u00E4").Max);
            var custom = ImmutableSortedSet.Create(StringComparer.OrdinalIgnoreCase, "x");
            LuminPackSerializer.DeserializeJson("[\"x\",\"X\",\"x\"]", ref custom);
            Assert.Same(Comparer<string>.Default, custom.KeyComparer);
            Assert.Equal(2, custom.Count);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>Preserves the published value when the last string or the closing delimiter fails.</summary>
    [Fact]
    public void IncompleteOrInvalidSuffixDoesNotPublishStagedStorage()
    {
        var hash = Enumerable.Range(0, 131).Select(i => "text-" + i).ToImmutableHashSet();
        var sorted = hash.ToImmutableSortedSet();
        foreach (var ending in new[] { "", ",", "}", ",\"unfinished", ",\"\\u0ZZ1\"]", ",null,\"ok\",\"\\x\"]" })
        {
            var first = hash;
            var second = sorted;
            var input = Encoding.UTF8.GetBytes(LuminPackSerializer.SerializeJson(hash)[..^1] + ending);
            var other = Encoding.Unicode.GetBytes(LuminPackSerializer.SerializeJson(sorted)[..^1] + ending);
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<ImmutableHashSet<string>, TestStrictUtf8Length>(input, ref first));
            Assert.ThrowsAny<Exception>(() => LuminPackSerializer.DeserializeJson<ImmutableSortedSet<string>, TestStrictUtf16Token>(other, ref second));
            Assert.Same(hash, first);
            Assert.Same(sorted, second);
        }
    }
}
#endif
