#if NET8_0_OR_GREATER && LUMINPACK_NEXT_GENERATOR && !LUMINPACK_TEST_NETSTANDARD_CORE
using System.Globalization;
using System.Runtime.Intrinsics;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Exercises bounded JSON properties and their original scalar operations at the same cursor.</summary>
[Collection(nameof(RuntimeStateCollection))]
public sealed class JsonStringKeyPropertyTest
{
    /// <summary>Checks empty names, nulls, controls, mixed text, integer widths and tight output bounds.</summary>
    [Fact]
    public void PropertyWindowsMatchScalarWriters()
    {
        Check<LuminPackUtf8LengthOptions>();
        Check<LuminPackUtf16LengthOptions>();
        Check<TestStrictUtf8Length>();
        Check<TestStrictUtf16Length>();
    }

    /// <summary>Varies the available space on both sides of every separator and payload boundary.</summary>
    /// <typeparam name="TOptions">The document profile under test.</typeparam>
    private static void Check<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        string[] names = ["", "a", "ab", "abc", "abcd", "\u0001\t\\\"", "caf\u00e9\U0001F680", new string('x', 16),
            new string('\n', 17), new string('\0', 32), new string('a', 31) + "\\", new string('z', 32), new string('b', 33),
            new string('q', 63) + "\u4e2d", new string('t', 64) + "\n", new string('a', 127) + "\U0001F680"];
        Span<byte> buffer = new byte[4096];
        using var state = new LuminPackWriterOptionalState();
        foreach (bool first in new[] { true, false })
        foreach (string key in names)
        foreach (string? value in names.Append(null))
        {
            int number = key.Length % 3 == 0 ? int.MinValue : value is null ? 0 : int.MaxValue;
            foreach (bool integer in new[] { true, false })
            {
                var scalar = new LuminPackJsonWriter(ref buffer, state) { IsFirstElement = first };
                scalar.WritePropertyName<TOptions>(key);
                if (integer)
                    scalar.Write<TOptions>(number);
                else
                    scalar.Write<TOptions>(value);
                int written = scalar.Position;
                foreach (int room in new[] { 0, 1, written - 1, written, written + 1, written + 23, 1024 })
                {
                    using var owner = new LuminBufferWriter(true);
                    ((System.Buffers.IBufferWriter<byte>)owner).GetSpan(room + 2);
                    var actual = new LuminPackJsonWriter(owner) { IsFirstElement = first };
                    int offset = actual.Buffer.Length - room;
                    actual.Buffer.Slice(offset - 1).Fill(0xbd);
                    actual.Advance(offset);
                    bool success = integer
                        ? actual.TryWriteStringKeyProperty<TOptions>(key, number)
                        : actual.TryWriteStringKeyProperty<TOptions>(key, value);
                    if (!success)
                    {
                        Assert.Equal(offset, actual.Position);
                        Assert.Equal(first, actual.IsFirstElement);
                        Assert.False(actual.Buffer.Slice(offset).ContainsAnyExcept((byte)0xbd));
                        if (Vector128.IsHardwareAccelerated && Environment.Is64BitProcess && BitConverter.IsLittleEndian &&
                            room >= 1024 && key == "a" && value == "abc")
                            Assert.Fail("The owned literal pair was not admitted.");
                        continue;
                    }
                    Assert.Equal(0xbd, actual.Buffer[offset - 1]);
                    Assert.Equal(scalar.IsFirstElement, actual.IsFirstElement);
                    Assert.Equal(scalar.Depth, actual.Depth);
                    Assert.True(scalar.GetSpan().SequenceEqual(actual.GetSpan().Slice(offset)));
                }
            }
        }
    }

    /// <summary>Checks that declined properties perform no profile calls, culture formatting or stores.</summary>
    [Fact]
    public void CallbacksRemainOnTheOriginalPath()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackJsonWriter(owner);
        var saved = CultureInfo.CurrentCulture;
        var observed = new Queue<string?>(["keep"]);
        QueueJsonObserverProfile.Target = observed;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "minus";
            CultureInfo.CurrentCulture = culture;
            Assert.False(writer.TryWriteStringKeyProperty<QueueJsonObserverProfile>("name", -7));
            Assert.False(writer.TryWriteStringKeyProperty<QueueJsonObserverProfile>("text", "value"));
            Assert.Same(observed, QueueJsonObserverProfile.Target);
            Assert.False(writer.TryWriteStringKeyProperty<LuminPackUtf16LengthOptions>("name", -7));
            Assert.True(writer.IsFirstElement);
            Assert.Equal(0, writer.Position);
            writer.WritePropertyName<LuminPackUtf16LengthOptions>("name");
            writer.Write<LuminPackUtf16LengthOptions>(-7);
            Assert.Equal("\"name\":minus7", System.Text.Encoding.Unicode.GetString(writer.GetSpan()));
        }
        finally
        {
            QueueJsonObserverProfile.Target = null;
            CultureInfo.CurrentCulture = saved;
        }
    }

    /// <summary>Rejects an invalid public cursor and externally supplied storage before touching bytes.</summary>
    [Fact]
    public void RejectsInvalidAndExternalWindows()
    {
        using var owner = new LuminBufferWriter(true);
        var writer = new LuminPackJsonWriter(owner);
        ref byte start = ref System.Runtime.InteropServices.MemoryMarshal.GetReference(writer.Buffer);
        writer.Cursor = ref System.Runtime.CompilerServices.Unsafe.Subtract(ref start, 1);
        Assert.False(writer.TryWriteStringKeyProperty<LuminPackUtf8LengthOptions>("key", 1));
        Assert.False(writer.TryWriteStringKeyProperty<LuminPackUtf16LengthOptions>("key", "val"));
        Span<byte> bytes = new byte[128];
        var external = new LuminPackJsonWriter(ref bytes, default!);
        Assert.False(external.TryWriteStringKeyProperty<LuminPackUtf8LengthOptions>("key", "val"));
        Assert.False(external.TryWriteStringKeyProperty<LuminPackUtf16LengthOptions>("key", 1));
        Assert.False(bytes.ContainsAnyExcept((byte)0));
    }
}
#endif
