#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using LuminPack;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the complete quoted integer property windows and their untouched fallback state.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonIntegerKeyPropertyTest
{
    /// <summary>Checks signed minima, unsigned maxima, mixed widths and both separator states.</summary>
    [Fact]
    public void NumericAndTextWindowsRespectBothBounds()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Check<LuminPackUtf8LengthOptions>(Encoding.UTF8);
            Check<LuminPackUtf16TokenOptions>(Encoding.Unicode);
            Check<TestStrictUtf8Length>(Encoding.UTF8);
            Check<TestStrictUtf16Length>(Encoding.Unicode);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    /// <summary>Verifies both successful operations and misses at progressively tighter offsets.</summary>
    /// <typeparam name="TOptions">The built-in JSON profile.</typeparam>
    /// <param name="encoding">The selected code unit encoding.</param>
    private static void Check<TOptions>(Encoding encoding) where TOptions : struct, ILuminPackOptions
    {
        Pair(sbyte.MinValue, byte.MaxValue);
        Pair(byte.MaxValue, sbyte.MinValue);
        Pair(short.MinValue, ushort.MaxValue);
        Pair(ushort.MaxValue, short.MinValue);
        Pair(int.MinValue, uint.MaxValue);
        Pair(uint.MaxValue, int.MinValue);
        Pair(long.MinValue, ulong.MaxValue);
        Pair(ulong.MaxValue, long.MinValue);
        Pair(0, -1L);
        Pair(-7L, 4);

        void Pair<TKey, TValue>(TKey key, TValue value) where TKey : unmanaged where TValue : unmanaged
        {
            foreach (bool first in new[] { true, false })
            foreach (int kind in new[] { 0, 1, 2, 3, 4, 5 })
            {
                string? str = kind switch { 2 => null, 3 => "", 4 => "literal", _ => "a\n\"b\\\u4E2D" };
                string expected = (first ? "" : ",") + "\"" + key + "\":" + (kind switch
                {
                    0 => "",
                    1 => value.ToString(),
                    2 => "null",
                    3 => "\"\"",
                    4 => "\"literal\"",
                    _ => "\"a\\n\\\"b\\\\\u4E2D\""
                });
                byte[] bytes = encoding.GetBytes(expected);
                foreach (int room in new[] { 0, 1, bytes.Length - 1, bytes.Length, bytes.Length + 1, 32, 64, 129, 256 })
                {
                    using var owner = new LuminBufferWriter(true);
                    ((System.Buffers.IBufferWriter<byte>)owner).GetSpan(room + 2);
                    var writer = new LuminPackJsonWriter(owner) { IsFirstElement = first };
                    int offset = writer.Buffer.Length - room;
                    writer.Buffer.Slice(offset - 1).Fill(0xbd);
                    writer.Advance(offset);
                    bool ok = kind switch
                    {
                        0 => writer.TryWriteIntegerPropertyName<TOptions, TKey>(key),
                        1 => writer.TryWriteIntegerKeyProperty<TOptions, TKey, TValue>(key, value),
                        _ => writer.TryWriteIntegerKeyProperty<TOptions, TKey>(key, str)
                    };
                    Assert.Equal(0xbd, writer.Buffer[offset - 1]);
                    Assert.Equal(0, writer.Depth);
                    if (!ok)
                    {
                        Assert.Equal(first, writer.IsFirstElement);
                        Assert.Equal(offset, writer.Position);
                        Assert.False(writer.Buffer.Slice(offset).ContainsAnyExcept((byte)0xbd));
                        if (Environment.Is64BitProcess && BitConverter.IsLittleEndian &&
                            (kind < 2 || Vector128.IsHardwareAccelerated) && room >= 129)
                            Assert.Fail("A supported integer property did not fit an ample window.");
                        continue;
                    }
                    Assert.Equal(kind == 0, writer.IsFirstElement);
                    Assert.Equal(bytes.Length, writer.Position - offset);
                    Assert.True(writer.GetSpan().Slice(offset).SequenceEqual(bytes));
                }
            }
        }
    }

    /// <summary>Custom negative signs, observable profiles, unsupported scalars and external output use the original owners.</summary>
    [Fact]
    public void MissesPreservePositionAndProfileCalls()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackJsonWriter(owner);
        var saved = CultureInfo.CurrentCulture;
        var queue = new Queue<string?>(["untouched"]);
        QueueJsonObserverProfile.Target = queue;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "minus";
            CultureInfo.CurrentCulture = culture;
            Assert.False(writer.TryWriteIntegerPropertyName<LuminPackUtf16LengthOptions, int>(-5));
            Assert.False(writer.TryWriteIntegerKeyProperty<LuminPackUtf16LengthOptions, long, int>(2, -7));
            Assert.False(writer.TryWriteIntegerKeyProperty<LuminPackUtf16LengthOptions, long>(-2, "s"));
            Assert.False(writer.TryWriteIntegerKeyProperty<QueueJsonObserverProfile, int, int>(-3, 19));
            Assert.False(writer.TryWriteIntegerPropertyName<QueueJsonObserverProfile, int>(3));
            Assert.False(writer.TryWriteIntegerKeyProperty<QueueJsonObserverProfile, int>(3, "ok"));
            Assert.Same(queue, QueueJsonObserverProfile.Target);
            Assert.False(writer.TryWriteIntegerPropertyName<LuminPackUtf8LengthOptions, float>(1f));
            Assert.False(writer.TryWriteIntegerKeyProperty<LuminPackUtf8LengthOptions, int, double>(1, 2));
            Assert.False(writer.TryWriteIntegerKeyProperty<LuminPackUtf8LengthOptions, uint>(1, new string('x', 33)));
            Assert.Equal(0, writer.Position);
            Assert.True(writer.IsFirstElement);
            var map = new Dictionary<int, int> { [-3] = -4, [5] = -9 };
            Assert.Equal("{\"minus3\":minus4,\"5\":minus9}", LuminPackSerializer.SerializeJson(map));
        }
        finally
        {
            QueueJsonObserverProfile.Target = null;
            CultureInfo.CurrentCulture = saved;
        }

        ref byte start = ref MemoryMarshal.GetReference(writer.Buffer);
        writer.Cursor = ref Unsafe.Subtract(ref start, 1);
        Assert.False(writer.TryWriteIntegerKeyProperty<LuminPackUtf8LengthOptions, int, int>(1, 2));
        Span<byte> bytes = new byte[256];
        var external = new LuminPackJsonWriter(ref bytes, default!);
        Assert.False(external.TryWriteIntegerKeyProperty<LuminPackUtf16LengthOptions, uint>(8, "a"));
        Assert.False(external.TryWriteIntegerPropertyName<LuminPackUtf8LengthOptions, short>(9));
        Assert.False(bytes.ContainsAnyExcept((byte)0));
    }
}
#endif
