#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Implements integer lane representation operations shared by native vector adapters.</summary>
    internal static unsafe class LaneBits
    {
        /// <summary>Reads an unsigned integer lane.</summary>
        /// <param name="p">Lane address.</param>
        /// <param name="size">Lane width.</param>
        /// <returns>The lane bits.</returns>
        internal static ulong Read(byte* p, int size)
        {
            if (size == 1)
                return *p;
            if (size == 2)
                return KernelMemory.ReadUnaligned<ushort>(p);
            if (size == 4)
                return KernelMemory.ReadUnaligned<uint>(p);
            return KernelMemory.ReadUnaligned<ulong>(p);
        }

        /// <summary>Writes an integer lane.</summary>
        /// <param name="p">Lane address.</param>
        /// <param name="size">Lane width.</param>
        /// <param name="value">Lane bits.</param>
        internal static void Write(byte* p, int size, ulong value)
        {
            if (size == 1)
                *p = (byte)value;
            else if (size == 2)
                KernelMemory.WriteUnaligned(p, (ushort)value);
            else if (size == 4)
                KernelMemory.WriteUnaligned(p, (uint)value);
            else
                KernelMemory.WriteUnaligned(p, value);
        }
    }
}
#endif
