#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    internal unsafe partial struct Vector128<T> where T : unmanaged
    {
        /// <summary>Reinterprets integer lanes as signed bytes.</summary><returns>The same bits.</returns>
        internal Vector128<sbyte> AsSByte() => new Vector128<sbyte> { Value = Value };
    }

    internal static unsafe partial class Vector128
    {
        /// <summary>Computes signed byte minima.</summary>
        /// <param name="a">First vector.</param><param name="b">Second vector.</param><returns>The smaller lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<sbyte> Min(Vector128<sbyte> a, Vector128<sbyte> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<sbyte> { Value = Arm.Neon.vminq_s8(a.Value, b.Value) };
            return ConditionalSelect(LessThan(a, b), a, b);
        }

        /// <summary>Compares signed byte lanes, including saturated non-ASCII input.</summary>
        /// <param name="a">First vector.</param><param name="b">Second vector.</param><returns>The comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<sbyte> LessThan(Vector128<sbyte> a, Vector128<sbyte> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<sbyte> { Value = Arm.Neon.vcltq_s8(a.Value, b.Value) };
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<sbyte> { Value = X86.Sse2.cmpgt_epi8(b.Value, a.Value) };
            var sign = Create((byte)128);
            return LessThan(a.AsByte() ^ sign, b.AsByte() ^ sign).AsSByte();
        }
    }

    internal static partial class AdvSimd
    {
        /// <summary>Appends eight unsigned words saturated to bytes.</summary>
        /// <param name="low">First eight bytes.</param><param name="high">Last eight words.</param>
        /// <returns>Sixteen packed bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> ExtractNarrowingSaturateUpper(Vector64<byte> low, Vector128<ushort> high) =>
            Vector128.Create(low, ExtractNarrowingSaturateLower(high));

        internal static unsafe partial class Arm64
        {
            /// <summary>Reduces adjacent pairs in each input and concatenates the results.</summary>
            /// <param name="a">First sixteen bytes.</param><param name="b">Next sixteen bytes.</param>
            /// <returns>Sixteen pairwise sums.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<byte> AddPairwise(Vector128<byte> a, Vector128<byte> b)
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                    return new Vector128<byte> { Value = Arm.Neon.vpaddq_u8(a.Value, b.Value) };
                v128 result = default;
                for (int i = 0; i < 8; i++)
                {
                    ((byte*)&result)[i] = unchecked((byte)(a.GetElement(i * 2) + a.GetElement(i * 2 + 1)));
                    ((byte*)&result)[8 + i] = unchecked((byte)(b.GetElement(i * 2) + b.GetElement(i * 2 + 1)));
                }
                return new Vector128<byte> { Value = result };
            }
        }
    }
}
#endif
