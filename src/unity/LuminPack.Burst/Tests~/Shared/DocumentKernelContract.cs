using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks bounded Core document scans through managed and native Burst pointers.</summary>
    public static unsafe class DocumentKernelContract
    {
        /// <summary>Checks every stop, mismatch, high byte and truncated window at unaligned bases.</summary>
        /// <param name="scan">UTF-8 document scanner.</param><param name="match">UTF-16 prefix comparison.</param>
        /// <returns>Number of windows checked.</returns>
        public static int Verify(BurstBackend.Document8Function scan, BurstBackend.Match16Function match)
        {
            int cases = 0, high;
            if (scan(null, 0, &high) != -1 || high != 0 || scan(null, 1, &high) != -2 ||
                scan(null, 0, null) != -2 || match(null, null, 0) != 0 || match(null, null, 1) != -2)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid document window status.");

            const int length = 257;
            byte[] buffer = new byte[3 * length * 2 + 64];
            fixed (byte* storage = buffer)
            for (int offset = 0; offset < 16; offset++)
            {
                byte* source = storage + offset;
                ushort* name = (ushort*)(source + length + 1);
                ushort* query = (ushort*)((byte*)name + 2 * length + 1);
                for (int i = 0; i < length; i++)
                {
                    source[i] = 65;
                    query[i] = name[i] = (ushort)(i % 2 == 0 ? 0x015c : 0xff22);
                }
                for (int i = 0; i < length; i++)
                {
                    source[i] = (byte)(i % 3 == 0 ? 34 : i % 3 == 1 ? 92 : (i & 31));
                    name[i] = 92;
                    if (scan(source, i, &high) != -1 || high != 0 || scan(source, length, &high) != i || high != 0 ||
                        match(name, query, i) != i || match(name, query, length) != i)
                        LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid document stop.");
                    source[i] = 0xff;
                    name[i] = 0xd800;
                    if (scan(source, length, &high) != -1 || high != 1 || match(name, query, length) != -1)
                        LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid mismatch or high byte.");
                    source[i] = 65;
                    name[i] = query[i];
                    cases += 6;
                }
            }
            return cases;
        }
    }
}
