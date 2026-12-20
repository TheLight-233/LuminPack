#if LUMINPACK_BURST
using System.Runtime.CompilerServices;

namespace LuminPack.Burst
{
    internal static partial class AdvSimd
    {
        internal static unsafe partial class Arm64
        {
            /// <summary>Reads three interleaved vectors with exactly three bounded loads.</summary>
            /// <param name="input">Forty-eight readable bytes.</param><returns>The three streams in lane order.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static (Vector128<byte>, Vector128<byte>, Vector128<byte>) Load3xVector128AndUnzip(byte* input)
            {
                var a = Vector128.LoadUnsafe(ref *input);
                var b = Vector128.LoadUnsafe(ref *input, 16);
                var c = Vector128.LoadUnsafe(ref *input, 32);
                var indices = Vector128.Create((byte)0, 3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45);
                return (Lookup3(a, b, c, indices), Lookup3(a, b, c, indices + Vector128.Create((byte)1)),
                    Lookup3(a, b, c, indices + Vector128.Create((byte)2)));
            }

            /// <summary>Looks up a byte from three adjacent tables with zero outside their combined range.</summary>
            /// <param name="a">First table.</param><param name="b">Second table.</param><param name="c">Third table.</param>
            /// <param name="indices">Byte indices.</param><returns>Selected bytes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static Vector128<byte> Lookup3(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, Vector128<byte> indices) =>
                VectorTableLookup(a, indices) | VectorTableLookup(b, indices - Vector128.Create((byte)16)) |
                VectorTableLookup(c, indices - Vector128.Create((byte)32));

            /// <summary>Interleaves three byte streams into exactly three adjacent stores.</summary>
            /// <param name="output">Forty-eight writable bytes.</param><param name="data">Three byte vectors.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static void StoreVectorAndZip(byte* output, (Vector128<byte>, Vector128<byte>, Vector128<byte>) data)
            {
                var low = Vector128.Create((byte)0, 16, 32, 1, 17, 33, 2, 18, 34, 3, 19, 35, 4, 20, 36, 5);
                var mid = Vector128.Create((byte)21, 37, 6, 22, 38, 7, 23, 39, 8, 24, 40, 9, 25, 41, 10, 26);
                var high = Vector128.Create((byte)42, 11, 27, 43, 12, 28, 44, 13, 29, 45, 14, 30, 46, 15, 31, 47);
                Lookup3(data.Item1, data.Item2, data.Item3, low).StoreUnsafe(ref *output);
                Lookup3(data.Item1, data.Item2, data.Item3, mid).StoreUnsafe(ref *output, 16);
                Lookup3(data.Item1, data.Item2, data.Item3, high).StoreUnsafe(ref *output, 32);
            }
        }
    }
}
#endif
