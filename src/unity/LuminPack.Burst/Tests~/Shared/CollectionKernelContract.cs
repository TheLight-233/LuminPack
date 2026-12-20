using System;
using LuminPack.Code;

namespace LuminPack.Burst.Tests
{
    /// <summary>Checks projected storage operations against independently indexed element copies.</summary>
    public static unsafe class CollectionKernelContract
    {
        /// <summary>Checks every vector tail, alignment and output guard, including nonzero entry metadata.</summary>
        /// <param name="transfer">Managed projection or compiled native entry.</param><returns>Number of requests checked.</returns>
        public static int Verify(BurstBackend.CollectionFunction transfer)
        {
            var input = new byte[24 * 129 + 64];
            var actual = new byte[input.Length];
            var expected = new byte[input.Length];
            var random = new Random(154747);
            random.NextBytes(input);
            var original = (byte[])input.Clone();
            int cases = 0;
            fixed (byte* source = input)
            fixed (byte* output = actual)
            {
                foreach (int operation in new[] { 0, 1, 2, 3, -1, -2, -4, -8, -16 })
                {
                    if (transfer(source, source + 1, 32, operation) != 0 ||
                        transfer(source + 1, source, 32, operation) != 0 ||
                        transfer(source, output, int.MaxValue, operation) != 0 ||
                        !input.AsSpan().SequenceEqual(original))
                        LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid collection range accepted.");
                }
                foreach (int operation in new[] { 0, 1, 2, 3, -1, -2, -4, -8, -16, -3, 4 })
                for (int count = 0; count <= 129; count++)
                for (int offset = 0; offset < 16; offset++)
                {
                    int start = 1 + offset, target = 17 - offset;
                    random.NextBytes(expected);
                    Array.Copy(expected, actual, actual.Length);
                    bool supported = count > 0 && operation != -3 && operation != 4;
                    if (supported)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            if (operation == 0)
                                Array.Copy(input, start + 16 * i + 8, expected, target + 8 * i, 8);
                            else if (operation == 1)
                            {
                                Array.Clear(expected, target + 16 * i, 8);
                                Array.Copy(input, start + 8 * i, expected, target + 16 * i + 8, 8);
                            }
                            else if (operation == 2 && i < count - 1)
                            {
                                Array.Copy(input, start + 24 * i, expected, target + 12 * i, 4);
                                Array.Copy(input, start + 24 * i + 8, expected, target + 12 * i + 4, 8);
                            }
                            else if (operation == 3)
                                Array.Copy(input, start + 12 * i + 8, expected, target + 4 * i, 4);
                            else if (operation < 0)
                                Array.Copy(input, start - operation * (count - 1 - i), expected, target - operation * i, -operation);
                        }
                    }
                    int result = transfer(source + start, output + target, count, operation);
                    // The next scalar pair overwrites four bytes of the final partial vector store.
                    if (operation == 2 && count > 1)
                        Array.Copy(actual, target + (count - 1) * 12, expected, target + (count - 1) * 12, 4);
                    if (result != (supported ? 1 : 0) || !expected.AsSpan().SequenceEqual(actual) ||
                        !input.AsSpan().SequenceEqual(original))
                        LuminPackExceptionHelper.ThrowInvalidOperationException(
                            "Collection operation " + operation + " failed at count " + count + " and offset " + offset);
                    cases++;
                }
            }
            return cases;
        }
    }
}
