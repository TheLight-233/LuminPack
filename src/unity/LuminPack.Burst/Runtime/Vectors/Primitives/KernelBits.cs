#if LUMINPACK_BURST
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps Core bit primitives independently of its matching/traversal algorithms.</summary>
    internal static class KernelBits
    {
        /// <summary>Counts set bits without requiring optional CPU features.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The population count.</returns>
        internal static int PopCount(ulong value)
        {
            if (X86.Popcnt.IsPopcntSupported)
            {
                if (KernelMemory.Is64Bit)
                    return X86.Popcnt.popcnt_u64(value);
                return PopCount((uint)value) + PopCount((uint)(value >> 32));
            }

            value -= (value >> 1) & 0x5555555555555555UL;
            value = (value & 0x3333333333333333UL) + ((value >> 2) & 0x3333333333333333UL);
            return (int)((((value + (value >> 4)) & 0x0F0F0F0F0F0F0F0FUL) * 0x0101010101010101UL) >> 56);
        }

        /// <summary>Counts set bits in a four-byte word without requiring optional CPU features.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The population count.</returns>
        internal static int PopCount(uint value)
        {
            if (X86.Popcnt.IsPopcntSupported)
                return X86.Popcnt.popcnt_u32(value);
            value -= (value >> 1) & 0x55555555;
            value = (value & 0x33333333) + ((value >> 2) & 0x33333333);
            return (int)((((value + (value >> 4)) & 0x0F0F0F0F) * 0x01010101) >> 24);
        }

        /// <summary>Counts low zero bits.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The count including 64 for zero.</returns>
        internal static int TrailingZeroCount(ulong value)
        {
            if (X86.Bmi1.IsBmi1Supported)
            {
                if (KernelMemory.Is64Bit)
                    return (int)X86.Bmi1.tzcnt_u64(value);
                uint low = (uint)value;
                return low != 0 ? (int)X86.Bmi1.tzcnt_u32(low) : 32 + (int)X86.Bmi1.tzcnt_u32((uint)(value >> 32));
            }
            if (value == 0)
                return 64;
            int count = 0;
            while ((value & 1) == 0)
            {
                value >>= 1;
                count++;
            }

            return count;
        }

        /// <summary>Counts low zero bits.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The count including 32 for zero.</returns>
        internal static int TrailingZeroCount(uint value) =>
            X86.Bmi1.IsBmi1Supported ? (int)X86.Bmi1.tzcnt_u32(value) : value == 0 ? 32 : TrailingZeroCount((ulong)value);
    }
}
#endif
