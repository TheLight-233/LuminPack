using System;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks sixteen-digit reduction against scalar indexing for every byte and position.</summary>
    public static unsafe class JsonDigitsKernelContract
    {
        /// <summary>Exercises integer, decimal, UTF-16 and invalid windows with unaligned storage.</summary>
        /// <param name="read">Compiled or managed kernel.</param>
        /// <returns>Number of tested windows.</returns>
        public static int Verify(BurstBackend.JsonDigitsFunction read)
        {
            byte* buffer = stackalloc byte[64];
            byte* result = stackalloc byte[10];
            int cases = 0;
            for (int mode = -2; mode < 16; mode++)
            {
                int point = Math.Max(mode, -1);
                int step = mode == -2 ? 2 : 1;
                int length = point < 0 ? 16 * step : 17;
                for (int index = 0; index < length; index++)
                {
                    byte* input = buffer + 1 + (index & 15);
                    for (int i = 0; i < length; i++)
                        input[i] = i == point ? (byte)'.' : (byte)(i % step == 0 ? '0' + (i * 7 + 3) % 10 : 0);
                    for (int data = 0; data < 256; data++)
                    {
                        input[index] = (byte)data;
                        bool valid = true;
                        ulong expected = 0;
                        for (int i = 0; i < length; i += step)
                        {
                            if (i == point)
                            {
                                valid &= input[i] == '.';
                                continue;
                            }
                            uint digit = (uint)(input[i] - '0');
                            valid &= digit <= 9 && (step == 1 || input[i + 1] == 0);
                            expected = unchecked(expected * 10 + digit);
                        }
                        for (int i = 0; i < 10; i++)
                            result[i] = 0xA5;
                        int status = read(input, length, point, (ulong*)(result + 1));
                        bool equal = status == (valid ? 1 : 0) && result[0] == 0xA5 && result[9] == 0xA5;
                        for (int i = 0; i < 8; i++)
                            equal &= result[i + 1] == (valid ? (byte)(expected >> (8 * i)) : 0xA5);
                        if (!equal)
                            LuminPackExceptionHelper.ThrowInvalidOperationException(
                                "Digit reduction failed at mode " + mode + ", byte " + index + ", data " + data);
                        cases++;
                    }
                }
            }
            for (int length = -1; length < 34; length++)
            {
                if (length == 16 || length == 32)
                    continue;
                if (read(buffer, length, -1, (ulong*)result) != 0 || read(buffer, length, 16, (ulong*)result) != 0)
                    LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid digit window accepted.");
                cases += 2;
            }
            return cases;
        }
    }
}
