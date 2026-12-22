#if !UNITY_5_3_OR_NEWER
using System;
using System.Runtime.CompilerServices;

namespace LuminPack.Burst.Tests
{
    /// <summary>Exercises both halves of the portable 512-bit mapping without simulating hardware support.</summary>
    internal static class WideVectorContract
    {
        /// <summary>Checks standalone .NET storage kernels that have no netstandard collection owner.</summary>
        private static void VerifyStorageKernels()
        {
            var source = new byte[1024];
            var target = new byte[1024];
            foreach (int stride in new[] { 2, 3, 4, 8, 16 })
            {
                for (int lane = 0; lane < stride; lane++)
                {
                    int count = 993 / stride;
                    int bytes = stride * count;
                    source.AsSpan().Fill(1);
                    if (!CoreCollections.ValidNullableFlags(ref source[1], count, stride, bytes, lane, -1))
                        global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Rejected canonical flags.");
                    source[1 + (count - 1) * stride + lane] = 2;
                    if (CoreCollections.ValidNullableFlags(ref source[1], count, stride, bytes, lane, -1))
                        global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Accepted a noncanonical flag.");
                }
            }

            source.AsSpan().Clear();
            for (int i = 0; i < 100; i++)
                source[1 + i * 8 + 4] = (byte)i;
            int accepted = CoreCollections.AcceptPackedInt32Children(ref source[1], ref target[3], 99);
            if (accepted != 96 || !source.AsSpan(9, accepted * 8).SequenceEqual(target.AsSpan(11, accepted * 8)))
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect heap prefix.");
            for (int n = 32; n < 224; n++)
            {
                CoreLiteralBytes.Copy(ref source[1], ref target[3], n);
                if (!CoreLiteralBytes.EqualPrefix(ref source[1], ref target[3], n))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect JSON literal.");
                target[3 + n / 2] ^= 1;
                if (CoreLiteralBytes.EqualPrefix(ref source[1], ref target[3], n))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Skipped a literal mismatch.");
            }
        }

        /// <summary>Checks lane order, masks, quarter-local packing, shuffles and unaligned stores.</summary>
        internal static void Verify()
        {
            if (Vector512.IsHardwareAccelerated || Avx512F.IsSupported || Avx512BW.IsSupported)
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Managed execution reported AVX-512 support.");
            VerifyUnalignedLanes();
            VerifyStorageKernels();
            var signs = Vector128.Create((ushort)0, 0x8000, 255, 65535, 0, 0, 0, 0x8000);
            if (signs.ExtractMostSignificantBits() != 0x8a ||
                Vector256.Create(signs, signs).ExtractMostSignificantBits() != 0x8a8a)
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect UTF-16 mask width.");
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

        /// <summary>Checks width selection and byte-exact reads and writes at every alignment.</summary>
        private static unsafe void VerifyUnalignedLanes()
        {
            if (KernelMemory.Is64Bit != (Unsafe.SizeOf<IntPtr>() == 8))
                global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect target pointer size.");
            const ulong bits = 0xFA89113C50C7E604UL;
            byte* memory = stackalloc byte[32];
            for (int width = 1; width <= 8; width *= 2)
            for (int offset = 1; offset <= 16; offset++)
            {
                new Span<byte>(memory, 32).Fill(0xCC);
                LaneBits.Write(memory + offset, width, bits);
                ulong mask = ulong.MaxValue >> (64 - width * 8);
                if (LaneBits.Read(memory + offset, width) != (bits & mask))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect lane read.");
                for (int i = 0; i < 32; i++)
                {
                    int index = i - offset;
                    byte expected = (uint)index < (uint)width ? (byte)(bits >> (8 * index)) : (byte)0xCC;
                    if (memory[i] != expected)
                        global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Unexpected lane store.");
                }
            }

            for (int bit = 0; bit <= 64; bit++)
            {
                ulong value = bit == 64 ? 0 : 1UL << bit;
                if (KernelBits.TrailingZeroCount(value) != bit || KernelBits.TrailingZeroCount((uint)value) != Math.Min(bit, 32))
                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidOperationException("Incorrect zero count.");
            }
        }
    }
}
#endif
