using System;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack.Burst.Tests
{
    /// <summary>Verifies native ABI storage at every byte offset relative to an eight-byte boundary.</summary>
    public static unsafe class UnalignedKernelContract
    {
        /// <summary>Checks unaligned accumulators, descriptors and the bytes surrounding each output.</summary>
        /// <param name="hash">The hash stripe entry.</param><param name="layout">The planned layout entry.</param>
        public static void Verify(BurstBackend.XxHash3Function hash, BurstBackend.LayoutPlannedFunction layout)
        {
            const int count = 513;
            byte* input = stackalloc byte[4 * count + 1];
            byte* secret = stackalloc byte[193];
            byte* expected = stackalloc byte[4 * count + 2];
            byte* actual = stackalloc byte[4 * count + 2];
            for (int i = 0; i <= 4 * count; i++)
                input[i] = unchecked((byte)(29 * i + 71));
            for (int i = 0; i < 193; i++)
                secret[i] = unchecked((byte)(17 * i + 63));

            ulong* aligned = stackalloc ulong[8];
            byte* scratch = stackalloc byte[80];
            foreach (uint length in new uint[] { 241, 1024, 1025, 2048 })
            {
                for (int i = 0; i < 64; i++)
                    ((byte*)aligned)[i] = input[i];
                Check(hash(input + 1, length, secret + 1, aligned) == 1);
                for (int offset = 1; offset <= 8; offset++)
                {
                    new Span<byte>(scratch, 80).Fill(0xA5);
                    new ReadOnlySpan<byte>(input, 64).CopyTo(new Span<byte>(scratch + offset, 64));
                    Check(hash(input + 1, length, secret + 1, (ulong*)(scratch + offset)) == 1);
                    for (int i = 0; i < 80; i++)
                        Check(scratch[i] == ((uint)(i - offset) < 64 ? ((byte*)aligned)[i - offset] : (byte)0xA5));
                }
            }

            var plan = LuminLayoutPlan.Create(new[] { 0, 2, 3 }, 4, new[] { 0, 1, 2 }, 3, 2);
            byte* description = stackalloc byte[sizeof(LuminLayoutPlan) + 8];
            var reference = new Span<byte>(expected, 4 * count + 2);
            var output = new Span<byte>(actual, reference.Length);
            reference.Fill(0xCC);
            Check(layout(input + 1, actual + 1, int.MaxValue, &plan) == 0);
            Check(layout(actual + 1, actual + 2, count, &plan) == 0);
            // Corrupt one field at a time in an unaligned copy, leaving the typed plan untouched.
            foreach (string field in new[] { nameof(plan.PerBlock), nameof(plan.Reserve), nameof(plan.InputVectors) })
            {
                new ReadOnlySpan<byte>(&plan, sizeof(LuminLayoutPlan)).CopyTo(new Span<byte>(description + 1, sizeof(LuminLayoutPlan)));
                int position = (int)System.Runtime.InteropServices.Marshal.OffsetOf<LuminLayoutPlan>(field);
                new Span<byte>(description + 1 + position, sizeof(int)).Clear();
                output.Fill(0xCC);
                Check(layout(input + 1, actual + 1, count, (LuminLayoutPlan*)(description + 1)) == 0);
                Check(reference.SequenceEqual(output));
            }
            int prefix = layout(input + 1, expected + 1, count, &plan);
            for (int offset = 1; offset <= 8; offset++)
            {
                output.Fill(0xCC);
                new ReadOnlySpan<byte>(&plan, sizeof(LuminLayoutPlan)).CopyTo(new Span<byte>(description + offset, sizeof(LuminLayoutPlan)));
                Check(layout(input + 1, actual + 1, count, (LuminLayoutPlan*)(description + offset)) == prefix);
                Check(reference.SequenceEqual(output));
            }
        }

        /// <summary>Requires identical results and intact surrounding bytes.</summary>
        /// <param name="valid">Comparison result.</param>
        private static void Check(bool valid)
        {
            if (!valid)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Unaligned ABI storage differed from aligned storage.");
        }
    }
}
