using System;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks padded pair transfers against independent field-by-field copies.</summary>
    public static unsafe class PaddedPairKernelContract
    {
        /// <summary>Checks both directions, every vector tail, nonzero padding and invalid windows.</summary>
        /// <param name="transfer">Managed or Burst-compiled callback.</param><returns>Number of valid calls.</returns>
        public static int Verify(BurstBackend.PaddedPairsFunction transfer)
        {
            const byte guard = 0xCD;
            var storage = new byte[16 * 257 + 64];
            var wire = new byte[storage.Length];
            var result = new byte[storage.Length];
            var random = new Random(9301);
            random.NextBytes(storage);
            var original = (byte[])storage.Clone();
            var empty = new byte[wire.Length];
            empty.AsSpan().Fill(guard);
            int cases = 0;
            fixed (byte* source = storage)
            fixed (byte* packed = wire)
            fixed (byte* expanded = result)
            {
                wire.AsSpan().Fill(guard);
                Check(transfer(source, packed, 0, 4, 0, 2, 2, 1, 0) == 0);
                Check(transfer(source, packed, int.MaxValue, 4, 0, 2, 2, 1, 1) == 0);
                Check(transfer(source, packed, 64, 4, 0, 2, 1, 1, 0) == 0);
                Check(transfer(source, packed, 64, 4, 0, 2, 4, 1, 0) == 0);
                Check(transfer(source, packed, 64, 4, 0, 2, 2, int.MaxValue, 0) == 0);
                Check(transfer(source, packed, 64, 4, 0, 2, 2, 1, 2) == 0);
                Check(transfer(source, source + 1, 64, 4, 0, 2, 2, 1, 0) == 0);
                Check(transfer(source + 1, source, 64, 4, 0, 2, 2, 1, 1) == 0);
                Check(wire.AsSpan().SequenceEqual(empty));
                foreach (int stride in new[] { 4, 8, 16 })
                for (int keyWidth = 1; keyWidth <= stride / 2; keyWidth++)
                for (int valueWidth = 1; valueWidth < stride - keyWidth; valueWidth++)
                for (int order = 0; order < 2; order++)
                for (int n = 1; n <= 67; n++)
                {
                    int count = n <= 64 ? n : 190 + n;
                    int width = keyWidth + valueWidth;
                    int key = order == 0 ? 0 : stride - keyWidth;
                    int value = order == 0 ? stride - valueWidth : 0;
                    int a = 1 + count % 16, b = 17 - count % 16;
                    wire.AsSpan().Fill(guard);
                    result.AsSpan().Fill(guard);
                    Check(transfer(source + a, packed + b, count, stride, key, keyWidth, value, valueWidth, 0) == 1);
                    Check(transfer(packed + b, expanded + a, count, stride, key, keyWidth, value, valueWidth, 1) == 1);
                    for (int i = 0; i < count; i++)
                    for (int j = 0; j < width; j++)
                    {
                        int index = a + i * stride + (j < keyWidth ? key + j : value + j - keyWidth);
                        Check(storage[index] == wire[b + i * width + j] && storage[index] == result[index]);
                    }
                    Check(wire.AsSpan(0, b).SequenceEqual(empty.AsSpan(0, b)));
                    Check(wire.AsSpan(b + count * width).SequenceEqual(empty.AsSpan(b + count * width)));
                    Check(result.AsSpan(0, a).SequenceEqual(empty.AsSpan(0, a)));
                    Check(result.AsSpan(a + count * stride).SequenceEqual(empty.AsSpan(a + count * stride)));
                    cases += 2;
                }
            }
            Check(original.AsSpan().SequenceEqual(storage));
            return cases;
        }

        /// <summary>Requires exact field order and unmodified guards.</summary>
        /// <param name="valid">Test result.</param>
        private static void Check(bool valid)
        {
            if (!valid)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect padded pair transfer.");
        }
    }
}
