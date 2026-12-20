#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    internal unsafe partial struct Vector64<T> where T : unmanaged
    {
        /// <summary>Returns the low lane.</summary><returns>The first lane value.</returns>
        internal T ToScalar()
        {
            ulong bits = Value;
            return *(T*)&bits;
        }

        /// <summary>Views all eight bytes as one mask.</summary><returns>The original bits.</returns>
        internal Vector64<ulong> AsUInt64() => new Vector64<ulong> { Value = Value };

        /// <summary>Views the low half as signed bytes.</summary><returns>The same bits.</returns>
        internal Vector64<sbyte> AsSByte() => new Vector64<sbyte> { Value = Value };
    }

    internal static unsafe partial class Vector128
    {
        /// <summary>Compares unsigned lanes.</summary><typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="a">Left vector.</param><param name="b">Right vector.</param><returns>The greater-than mask.</returns>
        internal static Vector128<T> GreaterThan<T>(Vector128<T> a, Vector128<T> b) where T : unmanaged => LessThan(b, a);

        /// <summary>Compares unsigned bytes.</summary><param name="a">Left vector.</param><param name="b">Right vector.</param>
        /// <returns>The greater-than-or-equal mask.</returns>
        internal static Vector128<byte> GreaterThanOrEqual(Vector128<byte> a, Vector128<byte> b) => ~LessThan(a, b);

        /// <summary>Sign extends the lower byte lanes.</summary><param name="value">Input masks.</param><returns>Eight signed words.</returns>
        internal static Vector128<short> WidenLower(Vector128<sbyte> value) => WidenSigned(value.GetLower());

        /// <summary>Sign extends the upper byte lanes.</summary><param name="value">Input masks.</param><returns>Eight signed words.</returns>
        internal static Vector128<short> WidenUpper(Vector128<sbyte> value) => WidenSigned(value.GetUpper());

        /// <summary>Widens signed byte lanes.</summary><param name="value">Eight bytes.</param><returns>Eight signed words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> WidenSigned(Vector64<sbyte> value)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<short> { Value = Arm.Neon.vmovl_s8(new v64(value.Value)) };
            v128 result = default;
            for (int i = 0; i < 8; i++)
                ((short*)&result)[i] = (sbyte)(value.Value >> (8 * i));
            return new Vector128<short> { Value = result };
        }
    }

    internal static partial class AdvSimd
    {
        /// <summary>Extracts a window across two registers.</summary><typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="a">First vector.</param><param name="b">Second vector.</param><param name="index">First lane.</param>
        /// <returns>The sixteen-byte window.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe Vector128<T> ExtractVector128<T>(Vector128<T> a, Vector128<T> b, int index) where T : unmanaged
        {
            int start = sizeof(T) * index;
            if (Arm.Neon.IsNeonSupported)
            {
                if (start == 13)
                    return new Vector128<T> { Value = Arm.Neon.vextq_u8(a.Value, b.Value, 13) };
                if (start == 14)
                    return new Vector128<T> { Value = Arm.Neon.vextq_u8(a.Value, b.Value, 14) };
                if (start == 15)
                    return new Vector128<T> { Value = Arm.Neon.vextq_u8(a.Value, b.Value, 15) };
            }
            var both = new v256(a.Value, b.Value);
            return KernelMemory.ReadUnaligned<Vector128<T>>((byte*)&both + start);
        }

        /// <summary>Shifts words and keeps their low bytes.</summary>
        /// <param name="a">Input words.</param><param name="shift">Bit count.</param><returns>Eight bytes.</returns>
        internal static Vector64<byte> ShiftRightLogicalNarrowingLower(Vector128<ushort> a, byte shift) =>
            Vector128.Narrow(a >> shift, default).GetLower();

        /// <summary>Appends the low bytes of shifted words.</summary>
        /// <param name="low">Initial bytes.</param><param name="b">Input words.</param><param name="shift">Bit count.</param>
        /// <returns>Sixteen bytes.</returns>
        internal static Vector128<byte> ShiftRightLogicalNarrowingUpper(Vector64<byte> low, Vector128<ushort> b, byte shift) =>
            Vector128.Create(low, ShiftRightLogicalNarrowingLower(b, shift));

        internal static unsafe partial class Arm64
        {
            /// <summary>Collects even byte lanes in input order.</summary>
            /// <param name="a">First vector.</param><param name="b">Second vector.</param><returns>Sixteen bytes.</returns>
            internal static Vector128<byte> UnzipEven(Vector128<byte> a, Vector128<byte> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<byte> { Value = Arm.Neon.vuzp1q_u8(a.Value, b.Value) }
                    : Vector128.Narrow(a.AsUInt16(), b.AsUInt16());

            /// <summary>Collects odd byte lanes in input order.</summary>
            /// <param name="a">First vector.</param><param name="b">Second vector.</param><returns>Sixteen bytes.</returns>
            internal static Vector128<byte> UnzipOdd(Vector128<byte> a, Vector128<byte> b) =>
                Arm.Neon.IsNeonSupported ? new Vector128<byte> { Value = Arm.Neon.vuzp2q_u8(a.Value, b.Value) }
                    : Vector128.Narrow(a.AsUInt16() >> 8, b.AsUInt16() >> 8);

            /// <summary>Interleaves the low lanes.</summary><typeparam name="T">Byte or word.</typeparam>
            /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<T> ZipLow<T>(Vector128<T> a, Vector128<T> b) where T : unmanaged => Zip(a, b, false);

            /// <summary>Interleaves the high lanes.</summary><typeparam name="T">Byte or word.</typeparam>
            /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<T> ZipHigh<T>(Vector128<T> a, Vector128<T> b) where T : unmanaged => Zip(a, b, true);

            /// <summary>Interleaves the selected halves.</summary><typeparam name="T">Byte or word.</typeparam>
            /// <param name="a">Even lanes.</param><param name="b">Odd lanes.</param><param name="high">Use upper halves.</param>
            /// <returns>Interleaved lanes.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static Vector128<T> Zip<T>(Vector128<T> a, Vector128<T> b, bool high) where T : unmanaged
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                {
                    if (sizeof(T) == 1)
                        return new Vector128<T> { Value = high ? Arm.Neon.vzip2q_u8(a.Value, b.Value) : Arm.Neon.vzip1q_u8(a.Value, b.Value) };
                    if (sizeof(T) == 2)
                        return new Vector128<T> { Value = high ? Arm.Neon.vzip2q_u16(a.Value, b.Value) : Arm.Neon.vzip1q_u16(a.Value, b.Value) };
                }
                v128 result = default;
                int start = high ? 8 / sizeof(T) : 0;
                for (int i = 0; i < 8 / sizeof(T); i++)
                {
                    ((T*)&result)[2 * i] = a.GetElement(start + i);
                    ((T*)&result)[2 * i + 1] = b.GetElement(start + i);
                }
                return new Vector128<T> { Value = result };
            }

            /// <summary>Adds adjacent word pairs.</summary><param name="a">First vector.</param>
            /// <param name="b">Second vector.</param><returns>Eight sums.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static Vector128<ushort> AddPairwise(Vector128<ushort> a, Vector128<ushort> b)
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                    return new Vector128<ushort> { Value = Arm.Neon.vpaddq_u16(a.Value, b.Value) };
                v128 result = default;
                for (int i = 0; i < 4; i++)
                {
                    ((ushort*)&result)[i] = unchecked((ushort)(a.GetElement(2 * i) + a.GetElement(2 * i + 1)));
                    ((ushort*)&result)[4 + i] = unchecked((ushort)(b.GetElement(2 * i) + b.GetElement(2 * i + 1)));
                }
                return new Vector128<ushort> { Value = result };
            }

            /// <summary>Sums unsigned word lanes.</summary><param name="value">Eight words.</param><returns>Low word of the sum.</returns>
            internal static Vector64<ushort> AddAcross(Vector128<ushort> value)
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                    return new Vector64<ushort> { Value = Arm.Neon.vaddvq_u16(value.Value) };
                uint sum = 0;
                for (int i = 0; i < 8; i++)
                    sum += value.GetElement(i);
                return new Vector64<ushort> { Value = unchecked((ushort)sum) };
            }

            /// <summary>Sums signed byte lanes.</summary><param name="value">Eight bytes.</param><returns>Low byte of the sum.</returns>
            internal static Vector64<sbyte> AddAcross(Vector64<sbyte> value)
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                    return new Vector64<sbyte> { Value = unchecked((byte)Arm.Neon.vaddv_s8(new v64(value.Value))) };
                int sum = 0;
                for (int i = 0; i < 8; i++)
                    sum += (sbyte)(value.Value >> (i * 8));
                return new Vector64<sbyte> { Value = unchecked((byte)sum) };
            }

            /// <summary>Sums signed byte lanes.</summary><param name="value">Sixteen bytes.</param><returns>Low byte of the sum.</returns>
            internal static Vector64<sbyte> AddAcross(Vector128<sbyte> value)
            {
                if (Arm.Neon.IsNeonSupported && sizeof(void*) == 8)
                    return new Vector64<sbyte> { Value = unchecked((byte)Arm.Neon.vaddvq_s8(value.Value)) };
                return new Vector64<sbyte> { Value = unchecked((byte)(AddAcross(value.GetLower()).Value + AddAcross(value.GetUpper()).Value)) };
            }
        }
    }
}
#endif
