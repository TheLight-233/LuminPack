#if LUMINPACK_BURST
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    internal static class Sse
    {
        internal static bool IsSupported => X86.Sse.IsSseSupported;

        /// <summary>Shuffles two pairs of single precision bit patterns.</summary>
        /// <param name="a">Low input.</param>
        /// <param name="b">High input.</param>
        /// <param name="control">Lane selectors.</param>
        /// <returns>Selected lanes.</returns>
        internal static Vector128<float> Shuffle(Vector128<float> a, Vector128<float> b, byte control)
        {
            if (X86.Sse.IsSseSupported)
            {
                if (control == 0xCC)
                    return new Vector128<float>
                    {
                        Value = X86.Sse.shuffle_ps(a.Value, b.Value, 0xCC)
                    };
            }
            var x = a.AsUInt32();
            var y = b.AsUInt32();
            return Vector128.Create(x.GetElement(control & 3), x.GetElement((control >> 2) & 3),
                y.GetElement((control >> 4) & 3), y.GetElement(control >> 6)).AsSingle();
        }

        /// <summary>Orders preceding streaming stores before subsequent memory operations.</summary>
        internal static void StoreFence() => System.Threading.Thread.MemoryBarrier();
    }
}
#endif
