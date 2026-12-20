#if LUMINPACK_BURST
using System.Runtime.InteropServices;
using AOT;
using Unity.Burst;

namespace LuminPack.Burst
{
    public static unsafe partial class BurstBackend
    {
        /// <summary>Transfers complete records between two disjoint, validated ranges.</summary>
        /// <param name="source">First input byte.</param><param name="destination">First output byte.</param>
        /// <param name="count">Complete records.</param><param name="operation">Layout operation or negative element width.</param>
        /// <returns>One for completion, zero for decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CollectionFunction(byte* source, byte* destination, int count, int operation);

        private static readonly CollectionFunction CollectionRoot = BurstKernels.TransferCollection;
    }

    public static unsafe partial class BurstKernels
    {
        /// <summary>Dispatches validated collection ranges to the projected Core storage operations.</summary>
        /// <param name="source">First input byte.</param><param name="destination">First output byte.</param>
        /// <param name="count">Complete records.</param><param name="operation">Layout operation or negative element width.</param>
        /// <returns>One for completion, zero without writes for an unsupported request.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CollectionFunction))]
        public static int TransferCollection(byte* source, byte* destination, int count, int operation)
        {
            if (count <= 0 || source == null || destination == null)
                return 0;
            switch (operation)
            {
                case 0:
                    CoreCollections.CopyPackedDensePairLanes(ref *(ulong*)source, ref *(ulong*)destination, count);
                    break;
                case 1:
                    CoreCollections.ExpandPairs(ref *(ulong*)source, ref *(ulong*)destination, count);
                    break;
                case 2:
                    CoreCollections.CopyVersionPairLanes(ref *source, ref *destination, count);
                    break;
                case 3:
                    CoreCollections.WriteDenseHashSetInt32(ref *destination, ref *source, count);
                    break;
                case -1:
                case -2:
                case -4:
                case -8:
                case -16:
                    CoreCollections.ReverseElements(ref *source, ref *destination, count, -operation);
                    break;
                default:
                    return 0;
            }
            return 1;
        }
    }
}
#endif
