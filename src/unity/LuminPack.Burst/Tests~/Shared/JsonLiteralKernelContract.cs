using System;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks bounded JSON string scans through managed or compiled native pointers.</summary>
    public static unsafe class JsonLiteralKernelContract
    {
        /// <summary>Exercises every lane, misaligned bases, all control units and short final windows.</summary>
        /// <param name="utf8">The byte scanner.</param><param name="utf16">The code-unit scanner.</param>
        /// <returns>The number of literal windows checked.</returns>
        public static int Verify(BurstBackend.JsonLiteral8Function utf8, BurstBackend.JsonLiteral16Function utf16)
        {
            if (utf8(null, 0) != 0 || utf16(null, 0) != 0 || utf8(null, 1) != -1 || utf16(null, 1) != -1 ||
                utf8(null, -1) != -1 || utf16(null, -1) != -1)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect empty or invalid window result.");

            int cases = 0;
            byte[] bytes = new byte[192];
            byte[] wide = new byte[384];
            fixed (byte* p = bytes)
            fixed (byte* q = wide)
            for (int alignment = 0; alignment < 16; alignment++)
            {
                byte* b = p + alignment;
                ushort* w = (ushort*)(q + alignment);
                for (int i = 0; i < 162; i++)
                {
                    b[i] = (byte)(i % 2 == 0 ? 0x20 : 0xff);
                    w[i] = (ushort)(i % 2 == 0 ? 0x0122 : 0xff5c);
                }
                for (int stop = 0; stop <= 160; stop++)
                {
                    byte original = b[stop];
                    ushort originalWide = w[stop];
                    for (int kind = 0; kind < 3; kind++)
                    {
                        byte special = (byte)(kind == 0 ? stop % 32 : kind == 1 ? '"' : '\\');
                        b[stop] = special;
                        w[stop] = special;
                        if (utf8(b, stop) != stop || utf16(w, stop) != stop ||
                            utf8(b, stop + 1) != stop || utf16(w, stop + 1) != stop ||
                            utf8(b, 162) != stop || utf16(w, 162) != stop ||
                            b[stop] != special || w[stop] != special)
                            LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect JSON literal boundary.");
                        cases += 6;
                    }
                    b[stop] = original;
                    w[stop] = originalWide;
                }
                for (int i = 0; i < 162; i++)
                    if (b[i] != (i % 2 == 0 ? 0x20 : 0xff) || w[i] != (i % 2 == 0 ? 0x0122 : 0xff5c))
                        LuminPackExceptionHelper.ThrowInvalidOperationException("A JSON scanner modified its input.");
            }
            return cases;
        }
    }
}
