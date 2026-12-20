#if !UNITY_5_3_OR_NEWER
using System;

namespace LuminPack.Burst.Tests
{
    /// <summary>Exercises both halves of the portable 512-bit mapping without simulating hardware support.</summary>
    internal static class WideVectorContract
    {
        /// <summary>Checks lane order, masks, quarter-local packing, shuffles and unaligned stores.</summary>
        internal static void Verify()
        {
            if (Vector512.IsHardwareAccelerated || Avx512F.IsSupported || Avx512BW.IsSupported)
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Managed execution reported AVX-512 support.");
            var bytes = new byte[66];
            var output = new byte[66];
            var indices = new byte[64];
            var words = new short[32];
            for (int i = 0; i < 64; i++)
            {
                bytes[i + 1] = (byte)(i + 32);
                indices[i] = (byte)(15 - (i & 15));
                if (i < 32)
                    words[i] = (short)(12 * i - 20);
            }
            var vector = Vector512.LoadUnsafe(ref bytes[0], 1);
            var mask = Vector512.LoadUnsafe(ref indices[0]);
            var reverse = Avx512BW.Shuffle(vector, mask);
            reverse.StoreUnsafe(ref output[0], 1);
            var packed = Avx512BW.PackUnsignedSaturate(Vector512.LoadUnsafe(ref words[0]), Vector512<short>.Zero);
            if (output[0] != 0 || output[^1] != 0 || !Vector512.EqualsAll(Avx512BW.Shuffle(reverse, mask), vector))
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid shuffle round trip or store boundary.");
            for (int i = 0; i < 64; i++)
            {
                var equal = Vector512.Equals(vector, Vector512.Create((byte)(i + 32)));
                if (Vector512.ExtractMostSignificantBits(equal) != (1UL << i) ||
                    output[i + 1] != bytes[(i ^ 15) + 1] ||
                    packed.GetElement(i) != (i % 16 < 8 ? Math.Clamp((int)words[i / 16 * 8 + i % 16], 0, 255) : 0))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid 512-bit mask, packing or quarter order.");
            }
            for (int i = 0; i < 32; i++)
            {
                var wide = Vector512.LoadUnsafe(ref words[0]);
                var equal = Vector512.Equals(wide, Vector512.Create(words[i]));
                if (Vector512.ExtractMostSignificantBits(equal) != (1UL << i))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Invalid 512-bit word mask.");
            }
        }
    }
}
#endif
