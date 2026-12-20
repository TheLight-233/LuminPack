using System;
using System.Text;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks the pinned-window ABI against independent scalar results and guard bytes.</summary>
    public static unsafe class WindowKernelContract
    {
        /// <summary>Tests varying lengths and alignments through managed or native entry points.</summary>
        /// <param name="utf16Run">Entry for Utf16Run.</param>
        /// <param name="utf16Token">Entry for Utf16Token.</param>
        /// <param name="jsonShortString">Entry for JsonShortString.</param>
        /// <param name="jsonMixedUtf8">Entry for JsonMixedUtf8.</param>
        /// <param name="copyPayload">Entry for CopyPayload.</param>
        /// <param name="utf16Record">Entry for Utf16Record.</param>
        /// <param name="utf16Equal">Entry for Utf16Equal.</param>
        /// <param name="maskedEqual">Entry for MaskedEqual.</param>
        /// <param name="copyRows">Entry for CopyRows.</param>
        /// <param name="jsonEscaped">Entry for JsonEscaped.</param>
        /// <param name="jsonWriteUtf8">Entry for JsonWriteUtf8.</param>
        /// <param name="jsonUnescape">Entry for JsonUnescape.</param>
        /// <param name="groupedLayout">Entry for GroupedLayout.</param>
        /// <param name="portableLayout">Entry for PortableLayout.</param>
        /// <returns>Number of accepted native operations.</returns>
        public static int Verify(
            BurstBackend.Utf16RunFunction utf16Run,
            BurstBackend.Utf16TokenFunction utf16Token,
            BurstBackend.JsonShortStringFunction jsonShortString,
            BurstBackend.JsonMixedUtf8Function jsonMixedUtf8,
            BurstBackend.CopyPayloadFunction copyPayload,
            BurstBackend.Utf16RecordFunction utf16Record,
            BurstBackend.Utf16EqualFunction utf16Equal,
            BurstBackend.MaskedEqualFunction maskedEqual,
            BurstBackend.CopyRowsFunction copyRows,
            BurstBackend.JsonEscapedFunction jsonEscaped,
            BurstBackend.JsonWriteUtf8Function jsonWriteUtf8,
            BurstBackend.JsonUnescapeFunction jsonUnescape,
            BurstBackend.GroupedLayoutFunction groupedLayout,
            BurstBackend.PortableLayoutFunction portableLayout)
        {
            int accepted = 0;
            var bytes = new byte[32768 + 16];
            var target = new byte[bytes.Length];
            var mask = new byte[bytes.Length];
            var random = new Random(9282);
            random.NextBytes(bytes);
            random.NextBytes(mask);
            fixed (byte* src = bytes)
            fixed (byte* dst = target)
            fixed (byte* select = mask)
            {
                target.AsSpan().Fill(0xA5);
                int untouched = 71;
                Check(maskedEqual(null, null, null, 0) == 1 && utf16Equal(null, null, 0) == 1);
                Check(copyPayload(dst + 1, dst, 256, 1) == 0);
                Check(copyRows((int*)(dst + 1), (int*)(dst + 2), 32, 3) == 0);
                Check(copyRows((int*)(src + 1), (int*)(dst + 2), int.MaxValue, 3) == 0);
                Check(utf16Run((ushort*)dst, 16, null, 0, dst + 1, 36) == 0);
                Check(utf16Run((ushort*)src, 8, (ushort*)dst, 8, dst + 1, 24) == 0);
                Check(utf16Record((ushort*)dst, 32, dst + 1) == 0);
                Check(jsonUnescape(dst, 128, dst + 1, &untouched) == 0 && untouched == 71);
                Check(jsonMixedUtf8(dst, 128, (ushort*)(dst + 2), 64, &untouched) == 0 && untouched == 71);
                int fromOffset = 0, toOffset = 1;
                Check(groupedLayout(src, dst, int.MaxValue, 8, 4, &fromOffset, &toOffset, 1) == 0);
                Check(groupedLayout(dst, dst + 1, 513, 8, 4, &fromOffset, &toOffset, 1) == 0);
                var small = LuminLayoutPlan.Create(new[] { 0, 2 }, 4, new[] { 0, 1 }, 2, 2);
                Check(portableLayout(dst, dst + 1, 513, &small, 0) == 0);
                Check(portableLayout(src, dst, int.MaxValue, &small, 0) == 0);
                for (int i = 0; i < target.Length; i++)
                    Check(target[i] == 0xA5);

                foreach (int n in new[] { 32, 33, 63, 64, 65, 79, 80, 127, 128, 191, 255, 256, 257, 8191, 32768 })
                {
                    target.AsSpan().Fill(0xa5);
                    if (copyPayload(dst + 1, src + 3, (uint)n, 1) == 1)
                    {
                        Check(target.AsSpan(1, n).SequenceEqual(bytes.AsSpan(3, n)));
                        accepted++;
                    }
                    Check(dst[0] == 0xa5 && dst[1 + n] == 0xa5);
                    for (int i = 0; i < n; i++)
                        dst[i + 1] = (byte)(src[i + 3] & select[i]);
                    Check(maskedEqual(src + 3, dst + 1, select, n) == 1);
                    dst[n] ^= 1;
                    Check(maskedEqual(src + 3, dst + 1, select, n) == 0);
                    accepted++;
                }
                for (int n = 1; n <= 137; n++)
                {
                    foreach (var text in new[] { new string('\xe9', n), new string('a', n - 1) + "\u6f22" })
                    fixed (char* chars = text)
                    {
                        target.AsSpan().Fill(0xa5);
                        bool narrow = text[n - 1] <= 255;
                        int header = utf16Record((ushort*)chars, n, dst + 1);
                        Check(header == 2 * n + (narrow ? 1 : 0));
                        int size = narrow ? n : 2 * n;
                        Check(dst[0] == 0xa5 && dst[size + 1] == 0xa5);
                        for (int i = 0; i < size; i++)
                            Check(dst[i + 1] == (narrow ? (byte)text[i] : ((byte*)chars)[i]));
                        if (n >= 8 && n <= 32)
                        {
                            target.AsSpan().Fill(0xa5);
                            uint room = (uint)(4 + 2 * n);
                            int width = utf16Run((ushort*)chars, n, null, 0, dst + 1, room);
                            if (width != 0)
                            {
                                Check(width == 4 + size && BitConverter.ToInt32(target, 1) == header);
                                for (int i = 0; i < size; i++)
                                    Check(dst[i + 5] == (narrow ? (byte)text[i] : ((byte*)chars)[i]));
                                accepted++;
                            }
                            Check(dst[0] == 0xa5 && dst[room + 1] == 0xa5);
                            if (n <= 16)
                            {
                                target.AsSpan().Fill(0xa5);
                                int pair = utf16Run((ushort*)chars, n, (ushort*)chars, n, dst + 1, room + 4);
                                if (pair != 0)
                                {
                                    Check(narrow && pair == room + 4);
                                    Check(BitConverter.ToInt32(target, 1) == header && BitConverter.ToInt32(target, 5 + n) == header);
                                    for (int i = 0; i < n; i++)
                                        Check(dst[i + 5] == 233 && dst[i + 9 + n] == 233);
                                    accepted++;
                                }
                                Check(dst[0] == 0xa5 && dst[room + 5] == 0xa5);
                            }
                            if (!narrow)
                                Encoding.Unicode.GetBytes(text).CopyTo(target, 1);
                        }
                        if (!narrow)
                        {
                            Check(utf16Equal(dst + 1, (ushort*)chars, n) == 1);
                            dst[n] ^= 1;
                            Check(utf16Equal(dst + 1, (ushort*)chars, n) == 0);
                        }
                        accepted++;
                    }

                    target.AsSpan().Fill(0xa5);
                    int rows = copyRows((int*)(src + 3), (int*)(dst + 1), n, 273);
                    Check(rows == 0 || rows == n);
                    for (int i = 0; i < rows; i++)
                    {
                        int offset = i * 16;
                        Check(BitConverter.ToInt32(target, offset + 1) == unchecked(BitConverter.ToInt32(bytes, offset + 3) + 273));
                        Check(bytes.AsSpan(offset + 7, 12).SequenceEqual(target.AsSpan(offset + 5, 12)));
                    }
                    Check(dst[0] == 0xa5 && dst[1 + n * 16] == 0xa5);
                }

                for (int i = 0; i < 48; i++)
                {
                    string prefix = new string('a', i);
                    string valid = prefix + "\ud83d\ude42" + new string('b', 48);
                    string invalid = prefix + "\ud83d" + new string('b', 48);
                    fixed (char* good = valid)
                    fixed (char* bad = invalid)
                    {
                        int status = utf16Token((ushort*)good, valid.Length);
                        if (status >= 0)
                        {
                            Check(status == 1 && utf16Token((ushort*)bad, invalid.Length) == 0);
                            accepted++;
                        }
                    }
                }

                foreach (var pattern in new[] { "abc", "abc\xe9", "a\u6f22\xe9", "\u6f22\u5b57", "\U0001f642x", "\u6f22\xe9\U0001f642a", "a\\b\"c\t\n\r", "\u0001a" })
                for (int n = 16; n <= 158; n++)
                {
                    var text = new StringBuilder();
                    while (text.Length < n)
                        text.Append(pattern);
                    string value = text.ToString();
                    string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t")
                        .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\u0001", "\\u0001");
                    byte[] expected = Encoding.UTF8.GetBytes(escaped);
                    fixed (char* input = value)
                    {
                        foreach (int room in new[] { value.Length, 3 * value.Length, 6 * value.Length })
                        {
                            dst[0] = dst[room + 1] = 0xa5;
                            int written = jsonWriteUtf8((ushort*)input, value.Length, dst + 1, room);
                            Check(dst[0] == 0xa5 && dst[room + 1] == 0xa5);
                            if (written == 0)
                                continue;
                            Check(written == expected.Length && target.AsSpan(1, written).SequenceEqual(expected));
                            accepted++;
                        }
                    }
                    byte[] literal = Encoding.UTF8.GetBytes(escaped + "\"");
                    fixed (byte* raw = literal)
                    {
                        for (int key = 0; key <= 1; key++)
                        {
                            int width = jsonShortString(raw, literal.Length, key);
                            int slash = Array.IndexOf(literal, (byte)'\\');
                            Check(width == 0 || width == (slash < 0 ? literal.Length + 1 : ~slash));
                        }
                        int chars = 0;
                        int read = jsonMixedUtf8(raw, literal.Length, (ushort*)(dst + 2), 512, &chars);
                        if (read != 0)
                        {
                            Check(read == literal.Length && new string((char*)(dst + 2), 0, chars) == value);
                            accepted++;
                        }
                    }
                    byte[] body = Encoding.UTF8.GetBytes("\\u0041\\n\\uD83D\\uDE42" + escaped);
                    fixed (byte* input = body)
                    {
                        int written = 0;
                        dst[0] = dst[body.Length + 1] = 0xa5;
                        int consumed = jsonUnescape(input, body.Length, dst + 1, &written);
                        if (consumed != 0)
                        {
                            Check(consumed == body.Length && Encoding.UTF8.GetString(target, 1, written) == "A\n\U0001f642" + value);
                            accepted++;
                        }
                        Check(dst[0] == 0xa5 && dst[body.Length + 1] == 0xa5);
                    }
                }

                for (int step = 1; step <= 2; step++)
                for (int n = 1; n < 133; n++)
                {
                    string content = new string('\\', n) + (n % 2 == 0 ? "\"" : "\"\"") + new string('x', 64);
                    byte[] body = (step == 1 ? Encoding.UTF8 : Encoding.Unicode).GetBytes(content);
                    fixed (byte* input = body)
                    {
                        int next = 16;
                        int offset = jsonEscaped(input, body.Length, step, &next);
                        Check(offset == 0 || offset == (n + n % 2) * step);
                    }
                }

                const int count = 513;
                foreach (int stride in new[] { 4, 8, 12, 16, 20, 24, 32, 48 })
                foreach (int width in new[] { 1, 3, 4, 8, 12, 16, 20 })
                {
                    if (width >= stride)
                        continue;
                    int[] from = new int[width], to = new int[width];
                    for (int i = 0; i < width; i++)
                    {
                        from[i] = i + stride - width;
                        to[i] = i;
                    }
                    fixed (int* a = from)
                    fixed (int* b = to)
                    for (int expand = 0; expand <= 1; expand++)
                    for (int grouped = 0; grouped <= 1; grouped++)
                    {
                        int sourceStride = expand == 0 ? stride : width;
                        int targetStride = expand == 0 ? width : stride;
                        int* x = expand == 0 ? a : b;
                        int* y = expand == 0 ? b : a;
                        int done;
                        target.AsSpan().Fill(0xa5);
                        if (grouped != 0)
                            done = groupedLayout(src + 1, dst + 3, count, sourceStride, targetStride, x, y, width);
                        else
                        {
                            if (stride > 16)
                                continue;
                            var plan = LuminLayoutPlan.Create(expand == 0 ? from : to, sourceStride,
                                expand == 0 ? to : from, targetStride, width);
                            if (plan.Mode != 1)
                                continue;
                            done = portableLayout(src + 1, dst + 3, count, &plan, expand);
                        }
                        Check((uint)done <= count && dst[2] == 0xa5 && dst[3 + count * targetStride] == 0xa5);
                        for (int i = 0; i < done; i++)
                            for (int j = 0; j < width; j++)
                                Check(dst[3 + i * targetStride + y[j]] == src[1 + i * sourceStride + x[j]]);
                        if (done != 0)
                            accepted++;
                    }
                }
            }
            return accepted;
        }

        /// <summary>Fails on incorrect payloads, guard changes or invalid prefix counts.</summary>
        /// <param name="valid">Whether the result matches the reference.</param>
        private static void Check(bool valid)
        {
            if (!valid)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect bounded kernel result.");
        }
    }
}
