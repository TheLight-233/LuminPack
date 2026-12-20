using System;
using System.Text;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks bounded SIMD entry points through managed or native delegates.</summary>
    public static unsafe class SimdKernelContract
    {
        /// <summary>Checks grouped escapes, exact bounds, invalid digits and GUID field order.</summary>
        /// <param name="decode">Escape decoder.</param><param name="parse">GUID parser.</param>
        public static void VerifyJson(BurstBackend.JsonUnicodeFunction decode, BurstBackend.JsonGuidFunction parse)
        {
            string[] groups = { @"\u0000\u0022\u007F\u005c", @"\u07FF\u0080\u0100\u0700",
                @"\u1234\uabcd\u4E2D\uFFFF", @"\u0001\u1234\u00e9\u0062", @"\uD800\uDC00\uDBFF\uDFFF" };
            string[] decoded = { "\0\"\u007f\\", "\u07ff\u0080\u0100\u0700", "\u1234\uabcd\u4e2d\uffff",
                "\u0001\u1234\u00e9b", "\ud800\udc00\udbff\udfff" };
            for (int step = 1; step <= 2; step++)
            {
                Encoding encoding = step == 1 ? Encoding.UTF8 : Encoding.Unicode;
                const string token = "00112233-4455-6677-8899-aaBBccDDeeFF";
                byte[] guid = new Guid(token).ToByteArray();
                byte[] output = new byte[66];
                fixed (byte* target = output)
                {
                    for (int replace = -1; replace < token.Length; replace++)
                    {
                        char[] chars = token.ToCharArray();
                        if (replace >= 0)
                            chars[replace] = step == 1 ? 'z' : (char)(chars[replace] + 256);
                        byte[] input = encoding.GetBytes(chars);
                        output.AsSpan().Fill(0xcc);
                        bool success = replace < 0;
                        fixed (byte* source = input)
                        {
                            Check(parse(source, 35, step, target + 1) == 0);
                            Check(parse(source, 36, step, target + 1) == (success ? 1 : 0));
                        }
                        CheckOutput(output, success ? guid : Array.Empty<byte>());
                    }

                    // Cover all ASCII range boundaries and high-bit aliases in every word lane.
                    byte[] digits = encoding.GetBytes(token);
                    for (int lane = 0; lane < 4; lane++)
                    {
                        for (int code = 0; code <= byte.MaxValue; code++)
                        {
                            digits[lane * step] = (byte)code;
                            bool valid = (code >= '0' && code <= '9') || (code >= 'A' && code <= 'F') ||
                                (code >= 'a' && code <= 'f');
                            output.AsSpan().Fill(0xcc);
                            fixed (byte* source = digits)
                                Check(parse(source, 36, step, target + 1) == (valid ? 1 : 0));
                            CheckOutput(output, valid ? new Guid(encoding.GetString(digits)).ToByteArray() : Array.Empty<byte>());
                        }
                        digits[lane * step] = (byte)token[lane];
                    }

                    if (step == 2)
                    {
                        byte[] units = encoding.GetBytes(groups[0]);
                        for (int lane = 0; lane < 24; lane++)
                        {
                            units[lane * 2 + 1] = 1;
                            output.AsSpan().Fill(0xcc);
                            int produced = -1;
                            fixed (byte* source = units)
                                Check(decode(source, 24, target + 1, 4, step, &produced) == 0);
                            Check(produced == 0);
                            CheckOutput(output, Array.Empty<byte>());
                            units[lane * 2 + 1] = 0;
                        }
                    }

                    for (int i = 0; i < groups.Length; i++)
                    {
                        byte[] input = encoding.GetBytes(groups[i] + groups[i]);
                        for (int length = 23; length <= 48; length++)
                        for (int capacity = 0; capacity <= 24; capacity++)
                        {
                            output.AsSpan().Fill(0xcc);
                            int produced = -1;
                            int count = 0;
                            int size = encoding.GetByteCount(decoded[i]) / step;
                            while (count < length / 24 && capacity - count * size >= (step == 1 ? 12 : 4))
                                count++;
                            fixed (byte* source = input)
                                Check(decode(source, length, target + 1, capacity, step, &produced) == 24 * count);
                            Check(produced == count * size);
                            CheckOutput(output, encoding.GetBytes(count == 2 ? decoded[i] + decoded[i] : count == 1 ? decoded[i] : ""));
                        }
                    }
                    foreach (string invalid in new[] { @"\uD800\u0041\u0000\u0000", @"\u0000\u0000\u0000\uDC00",
                        @"\u0000\u0000\u0000\u000x", @"\u0000\t0000\u0000\u0000" })
                    {
                        byte[] input = encoding.GetBytes(groups[0] + invalid);
                        output.AsSpan().Fill(0xcc);
                        int written = -1;
                        fixed (byte* source = input)
                            Check(decode(source, 48, target + 1, 24, step, &written) == 24);
                        Check(written == 4);
                        CheckOutput(output, encoding.GetBytes(decoded[0]));
                    }
                }
            }
        }

        /// <summary>Checks unaligned complete storage and bounded tails.</summary>
        /// <param name="validate">Canonical Boolean check.</param><param name="zero">Zero check.</param>
        /// <param name="invert">Magnitude complement.</param>
        public static void VerifyStorage(BurstBackend.ValidateBooleansFunction validate, BurstBackend.IsZeroMagnitudeFunction zero,
            BurstBackend.ComplementMagnitudeFunction invert)
        {
            for (int n = 0; n <= 513; n++)
            {
                byte[] input = new byte[n + 2], output = new byte[n + 2];
                input[0] = input[n + 1] = 255;
                output.AsSpan().Fill(0xcc);
                fixed (byte* source = input, target = output)
                {
                    bool check = n >= 16;
                    bool words = check && n % 4 == 0;
                    Check(validate(source + 1, n) == (check ? 1 : -1));
                    Check(zero(source + 1, n) == (words && n >= 32 ? 1 : -1));
                    if (n > 0)
                    {
                        input[n] = 1;
                        Check(validate(source + 1, n) == (check ? 1 : -1));
                        Check(zero(source + 1, n) == (words && n >= 32 ? 0 : -1));
                        input[n] = 2;
                        Check(validate(source + 1, n) == (check ? 0 : -1));
                    }
                    Check(invert(source + 1, target + 1, n) == (words ? 1 : 0));
                    for (int i = 0; i <= n + 1; i++)
                        Check(output[i] == (words && i > 0 && i <= n ? 255 - input[i] : 0xcc));
                }
            }
        }

        /// <summary>Compares exact private record decoding and full-window encoding to the platform codec.</summary>
        /// <param name="encode">Bounded UTF-8 encoder.</param><param name="decode">Bounded UTF-8 decoder.</param>
        public static void VerifyMixed(BurstBackend.Utf8EncodeFunction encode, BurstBackend.Utf8DecodeFunction decode)
        {
            // Shift each scalar across every pair of 16-byte blocks, including split surrogate pairs.
            string[] patterns = { "ab\u0080\u07ff", "a\u00e9\u4e2d\ud83d\ude04", "\udbff\udfff\ud800\udc00z", "q\u0800\ue000" };
            foreach (string pattern in patterns)
            for (int offset = 0; offset < 32; offset++)
            {
                string text = new string('x', offset);
                for (int i = 0; i < 16; i++)
                    text += pattern;
                byte[] input = Encoding.UTF8.GetBytes(text);
                byte[] actual = new byte[3 * text.Length + 2];
                actual.AsSpan().Fill(0xa5);
                char[] chars = new char[text.Length + 2];
                chars.AsSpan().Fill('\ua5a5');
                fixed (char* source = text, output = chars)
                fixed (byte* bytes = input, encoded = actual)
                {
                    int consumed = 0, written = 0;
                    Check(encode((ushort*)source, text.Length, encoded + 1, actual.Length - 2, &consumed, &written, 2) == 0);
                    Check(consumed == text.Length && written == input.Length && actual.AsSpan(1, written).SequenceEqual(input));
                    Check(actual[0] == 0xa5 && actual[written + 1] == 0xa5);
                    Check(decode(bytes, input.Length, (ushort*)(output + 1), text.Length, &consumed, &written, 6) == 0);
                    Check(consumed == input.Length && written == text.Length && chars.AsSpan(1, written).SequenceEqual(text.AsSpan()));
                    for (int i = 0; i < input.Length; i++)
                    {
                        byte original = input[i];
                        input[i] = 0xff;
                        Check(decode(bytes, input.Length, (ushort*)(output + 1), text.Length, &consumed, &written, 6) == 3);
                        input[i] = original;
                        Check(chars[0] == '\ua5a5' && chars[chars.Length - 1] == '\ua5a5');
                    }
                }
            }
        }

        /// <summary>Checks the current backend across stripe and block boundaries using independent seed-zero vectors.</summary>
        public static void VerifyHash()
        {
            // Expected results from System.IO.Hashing 10.0.0 XxHash3.HashToUInt64.
            byte[] input = new byte[4098];
            for (int i = 0; i < input.Length; i++)
                input[i] = unchecked((byte)(i * 109 + (i >> 3)));
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 240)) == 0x8BCB7A0863EF91CFUL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 241)) == 0xEA904C6A6D4D7051UL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 255)) == 0x5AA5FAF60EF35E33UL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 256)) == 0x033C6D7B4F4F0F87UL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 257)) == 0x035E4DE27941AF8AUL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 1023)) == 0x1AC7B751A409984BUL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 1024)) == 0xF087F6ECE4DD951AUL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 1025)) == 0xEFFD0DAE7A6E74B4UL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 2049)) == 0xEE44E2206FBBB84FUL);
            Check(LuminPack.Internal.XxHash3.Hash64Utf8(new ReadOnlySpan<byte>(input, 1, 4097)) == 0xF63F04E067C43060UL);
        }

        /// <summary>Checks the exact contents and untouched bytes around an unaligned output.</summary>
        /// <param name="output">Output with canaries.</param><param name="expected">Expected data.</param>
        private static void CheckOutput(byte[] output, byte[] expected)
        {
            for (int i = 0; i < output.Length; i++)
                Check(output[i] == (i > 0 && i <= expected.Length ? expected[i - 1] : 0xcc));
        }

        /// <summary>Reports a contract failure.</summary><param name="success">Test result.</param>
        private static void Check(bool success)
        {
            if (!success)
                LuminPackExceptionHelper.ThrowInvalidOperationException("SIMD kernel contract failed.");
        }
    }
}
