#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.Wasm;
using System.Runtime.Intrinsics.X86;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises JSON equality probes at every byte boundary of a mixed array.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringMatchTest
{
    /// <summary>Requires complete literals, complete nulls and verified separators for both candidate representations.</summary>
    [Fact]
    public void EveryPrefixConsumesOnlyProvedMatches()
    {
        Check<TestStrictUtf8Length>(Encoding.UTF8);
        Check<TestStrictUtf16Token>(Encoding.Unicode);
        Check<LuminPackUtf8TokenOptions>(Encoding.UTF8);
        Check<LuminPackUtf16LengthOptions>(Encoding.Unicode);

        static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
        {
            string[] values = [null!, "", "one", "two", null!, "s-\u4E2D\u00E9\uD83D\uDE03", new string('a', 15),
                new string('b', 16), new string('\u4E2D', 80), "tail", null!];
            bool supported = BitConverter.IsLittleEndian && (encoding == Encoding.UTF8 ?
                PackedSimd.IsSupported || Unsafe.SizeOf<IntPtr>() == 8 && (Sse2.IsSupported || AdvSimd.Arm64.IsSupported) :
                Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated);
            var chain = ImmutableStack.CreateRange(Enumerable.Reverse(values));
            int unit = encoding.GetByteCount("[");
            string json = "[";
            int[] ends = new int[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                    json += ",";
                json += values[i] is null ? "null" : "\"" + values[i] + "\"";
                ends[i] = encoding.GetByteCount(json);
            }
            var bytes = encoding.GetBytes(json + "]");
            var buffer = new byte[bytes.Length + 2];
            bytes.CopyTo(buffer, 1);
            for (int length = unit; length <= bytes.Length; length++)
            {
                int count = 0;
                var rest = chain;
                while (supported && count < ends.Length && ends[count] + (values[count] is null ? unit : 0) <= length)
                {
                    count++;
                    rest = rest.Pop();
                }
                int position = count == 0 ? unit : ends[count - 1];
                ReadOnlySpan<byte> window = buffer.AsSpan(1, length);
                var contiguous = new LuminPackJsonReader(ref window, null!);
                contiguous.TryConsumeArrayStart<TOptions>();
                Assert.Equal(count, contiguous.ReadMatchingStringRun<TOptions>(values));
                Assert.Equal(position, contiguous.Position);
                Assert.Equal(1, contiguous.Depth);

                var linked = new LuminPackJsonReader(ref window, null!);
                linked.TryConsumeArrayStart<TOptions>();
                ImmutableStack<string>? remaining = chain;
                Assert.Equal(count, linked.ReadMatchingStackRun<TOptions>(ref remaining));
                Assert.Same(rest, remaining);
                Assert.Equal(position, linked.Position);
                Assert.Equal(contiguous.CurrentTokenType, linked.CurrentTokenType);
                if (length == bytes.Length && supported)
                {
                    Assert.True(linked.Read<TOptions>());
                    Assert.Equal(LuminPackJsonReader.JsonTokenType.ArrayEnd, linked.CurrentTokenType);
                    Assert.Equal(0, linked.Depth);
                }
            }
        }
    }

    /// <summary>Rejects content that happens to have the same width or bytes but is not a literal.</summary>
    [Fact]
    public void MismatchesLeaveTheFirstUnprovedValueUnread()
    {
        foreach (var (value, token) in new (string?, string)[]
                 {
                     ("abc", "\"abd\""), ("abc", "\"ab\""), ("ab", "\"abc\""), ("xy", "\"x\\u0079\""),
                     ("\\t", "\"\\t\""), ("abc\"xyz", "\"abc\"xyz\""), ("\t", "\"\t\""), ("", "\""),
                     (null, "nullx"), (null, "null"), (null, "nUll]"), ("", "null]"), (null, "\"\"")
                 })
        {
            string[] prior = [value!];
            Check<TestStrictUtf8Token>(Encoding.UTF8.GetBytes("[" + token), 1, prior);
            Check<TestStrictUtf16Length>(Encoding.Unicode.GetBytes("[" + token), 2, prior);
        }

        Check<TestUtf8Length>(Encoding.UTF8.GetBytes("[\"valid\"]"), 1, ["valid"]);
        Check<TestUtf16Token>(Encoding.Unicode.GetBytes("[\"valid\"]"), 2, ["valid"]);
        Check<TestStrictUtf8Length>([91, 34, 0xC0, 0xAF, 34, 93], 1, ["/"]);
        Check<TestStrictUtf8Length>([91, 34, 0xED, 0xA0, 0x80, 34, 93], 1, ["\uD800"]);
        Check<TestStrictUtf8Length>([91, 34, 0xFF, 34, 93], 1, ["\uFFFD"]);

        static void Check<TOptions>(ReadOnlySpan<byte> data, int start, string[] prior) where TOptions : struct, ILuminPackOptions
        {
            var reader = new LuminPackJsonReader(ref data, null!);
            reader.TryConsumeArrayStart<TOptions>();
            var token = reader.CurrentTokenType;
            var original = ImmutableStack.CreateRange(prior);
            ImmutableStack<string>? chain = original;
            Assert.Equal(0, reader.ReadMatchingStringRun<TOptions>(prior));
            Assert.Equal(0, reader.ReadMatchingStackRun<TOptions>(ref chain));
            Assert.Same(original, chain);
            Assert.Equal(token, reader.CurrentTokenType);
            Assert.Equal(start, reader.Position);
        }
    }
}
#endif
