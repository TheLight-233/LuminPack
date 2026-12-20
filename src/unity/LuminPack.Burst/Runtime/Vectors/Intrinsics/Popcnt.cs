#if LUMINPACK_BURST
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Maps the x86 population count feature separately from the vector ISA.</summary>
    internal static class Popcnt
    {
        internal static bool IsSupported => X86.Popcnt.IsPopcntSupported;

        /// <summary>Counts the selected lanes.</summary>
        /// <param name="mask">Input bits.</param><returns>Set bit count.</returns>
        internal static uint PopCount(uint mask) => (uint)KernelBits.PopCount(mask);
    }
}
#endif
