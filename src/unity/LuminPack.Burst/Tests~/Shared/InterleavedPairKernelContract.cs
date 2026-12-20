using System;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks the order, bounds and prefix counts of both equal-width pair operations.</summary>
    public static unsafe class InterleavedPairKernelContract
    {
        /// <summary>Compares both prefixes with a byte-by-byte reference for every supported width.</summary>
        /// <param name="transfer">Managed or native entry.</param><returns>Number of valid requests.</returns>
        public static int Verify(BurstBackend.InterleavedPairsFunction transfer)
        {
            const int size = 8 * 257 + 32;
            var source = new byte[size * 2];
            new Random(674625).NextBytes(source);
            var original = (byte[])source.Clone();
            var expected = new byte[size * 2];
            var actual = new byte[size * 2];
            int cases = 0;
            fixed (byte* input = source)
            fixed (byte* output = actual)
            {
                Check(transfer(input, output, output + 2, 64, 4, 1) == 0);
                Check(transfer(input, output, input + 1, 64, 4, 1) == 0);
                Check(transfer(output, output + 1, input, 64, 4, 0) == 0);
                Check(transfer(input, output, output + size, 64, 3, 1) == 0);
                Check(transfer(input, output, output + size, int.MaxValue, 8, 1) == 0);
                Check(transfer(input, output, output + size, 64, 2, -1) == 0);
                Check(actual.AsSpan().SequenceEqual(expected));
                foreach (int width in new[] { 1, 2, 4, 8 })
                for (int count = 0; count <= 257; count++)
                for (int offset = 1; offset <= 8; offset++)
                for (int split = 0; split <= 1; split++)
                {
                    int wire = 9 - offset, keys = offset, values = size + wire;
                    actual.AsSpan().Fill(0xCC);
                    expected.AsSpan().Fill(0xCC);
                    int done = split == 1
                        ? transfer(input + wire, output + keys, output + values, count, width, split)
                        : transfer(output + wire, input + keys, input + values, count, width, split);
                    Check(done >= 0 && done <= count && count - done < 16 / width);
                    for (int i = 0; i < done * width; i++)
                    {
                        int key = wire + i + i / width * width;
                        if (split == 1)
                        {
                            expected[keys + i] = source[key];
                            expected[values + i] = source[key + width];
                        }
                        else
                        {
                            expected[key] = source[keys + i];
                            expected[key + width] = source[values + i];
                        }
                    }
                    Check(actual.AsSpan().SequenceEqual(expected));
                    cases++;
                }
            }
            Check(original.AsSpan().SequenceEqual(source));
            return cases;
        }

        /// <summary>Requires exact lane order, untouched tails and no source writes.</summary>
        /// <param name="valid">Comparison result.</param>
        private static void Check(bool valid)
        {
            if (!valid)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect interleaved pair prefix.");
        }
    }
}
