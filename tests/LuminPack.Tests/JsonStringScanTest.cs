using System.Runtime.InteropServices;
using LuminPack.Core;
using Xunit;

namespace LuminPackUnitTest;

/// <summary>Checks the shared SIMD string scan against scalar JSON sentinel positions.</summary>
public sealed class JsonStringScanTest
{
    /// <summary>Tests every position around complete and partial lanes with high bytes resembling punctuation.</summary>
    [Fact]
    public void LiteralScansStayInsideEachWindow()
    {
        byte[] bytes = new byte[240];
        char[] chars = new char[240];
        for (int alignment = 0; alignment < 16; alignment++)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i % 2 == 0 ? 0xff : 0x20);
                chars[i] = i % 2 == 0 ? '\u0122' : '\uff5c';
            }

            var narrow = bytes.AsSpan(alignment, 192);
            var wide = chars.AsSpan(alignment, 192);
            for (int stop = 0; stop < narrow.Length; stop++)
            {
                byte previous = narrow[stop];
                char previousWide = wide[stop];
                foreach (byte special in new byte[] { (byte)(stop % 32), (byte)'"', (byte)'\\' })
                {
                    narrow[stop] = special;
                    wide[stop] = (char)special;
                    Assert.Equal(-1, LuminPackJsonStringScan.IndexOfSpecial(narrow.Slice(0, stop)));
                    Assert.Equal(-1, LuminPackJsonStringScan.IndexOfSpecial(wide.Slice(0, stop)));
                    Assert.Equal(stop, LuminPackJsonStringScan.IndexOfSpecial(narrow.Slice(0, stop + 1)));
                    Assert.Equal(stop, LuminPackJsonStringScan.IndexOfSpecial(wide.Slice(0, stop + 1)));
                    Assert.Equal(stop, LuminPackJsonStringScan.IndexOfSpecial(narrow));
                    Assert.Equal(stop, LuminPackJsonStringScan.IndexOfSpecial(wide));
                    Assert.Equal(stop, LuminPackJsonStringScan.LiteralLength<ushort>(
                        MemoryMarshal.Cast<char, ushort>(wide), 34, 92, 32));
                }
                narrow[stop] = previous;
                wide[stop] = previousWide;
            }
        }
    }
}
