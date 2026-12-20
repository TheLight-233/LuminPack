#if LUMINPACK_BURST
using System;
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Stores a 128-bit vector with typed lanes.</summary>
    /// <typeparam name="T">Lane type.</typeparam>
    internal unsafe struct Vector128<T> where T : unmanaged
    {
        internal v128 Value;

        internal static int Count => 16 / sizeof(T);

        internal static Vector128<T> Zero => default;

        /// <summary>Maps one vector XOR instruction.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The XOR result.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator ^(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<T>
                {
                    Value = X86.Sse2.xor_si128(left.Value, right.Value)
                };
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<T>
                {
                    Value = Arm.Neon.veorq_u8(left.Value, right.Value)
                };
            return new Vector128<T>
            {
                Value = new v128(left.Value.ULong0 ^ right.Value.ULong0, left.Value.ULong1 ^ right.Value.ULong1)
            };
        }

        /// <summary>Tests complete vector bits for equality.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether every lane matches.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(Vector128<T> left, Vector128<T> right) => Vector128.EqualsAll(left, right);

        /// <summary>Tests complete vector bits for inequality.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether a lane differs.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(Vector128<T> left, Vector128<T> right) => !Vector128.EqualsAll(left, right);

        /// <summary>Combines vector bits.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator &(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<T>
                {
                    Value = X86.Sse2.and_si128(left.Value, right.Value)
                };
            var result = new v128(
                left.Value.ULong0 & right.Value.ULong0,
                left.Value.ULong1 & right.Value.ULong1);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Combines vector bits.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator |(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<T>
                {
                    Value = X86.Sse2.or_si128(left.Value, right.Value)
                };
            var result = new v128(
                left.Value.ULong0 | right.Value.ULong0,
                left.Value.ULong1 | right.Value.ULong1);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Shifts unsigned integer lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="count">Shift count.</param>
        /// <returns>The shifted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator <<(Vector128<T> value, int count)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sll_epi16(value.Value, new v128((ulong)(count & 15), 0UL))
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sll_epi32(value.Value, new v128((ulong)(count & 31), 0UL))
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sll_epi64(value.Value, new v128((ulong)(count & 63), 0UL))
                    };
            }

            if (Arm.Neon.IsNeonSupported)
            {
                int amount = (count & (sizeof(T) * 8 - 1));
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u16(value.Value, new v128((short)amount))
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u32(value.Value, new v128(amount))
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u64(value.Value, new v128((long)amount))
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&value.Value + i, sizeof(T)) << count);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Shifts unsigned integer lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="count">Shift count.</param>
        /// <returns>The shifted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator >>(Vector128<T> value, int count)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.srl_epi16(value.Value, new v128((ulong)(count & 15), 0UL))
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.srl_epi32(value.Value, new v128((ulong)(count & 31), 0UL))
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.srl_epi64(value.Value, new v128((ulong)(count & 63), 0UL))
                    };
            }

            if (Arm.Neon.IsNeonSupported)
            {
                int amount = -(count & (sizeof(T) * 8 - 1));
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u16(value.Value, new v128((short)amount))
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u32(value.Value, new v128(amount))
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vshlq_u64(value.Value, new v128((long)amount))
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&value.Value + i, sizeof(T)) >> count);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Complements all lane bits.</summary>
        /// <param name="value">Input bits.</param>
        /// <returns>The inverted bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator ~(Vector128<T> value) => new Vector128<T>
        {
            Value = new v128(~value.Value.ULong0, ~value.Value.ULong1)
        };

        /// <summary>Performs wrapping integer addition.</summary>
        /// <param name="left">First operand.</param>
        /// <param name="right">Second operand.</param>
        /// <returns>The lane results.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator +(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.add_epi8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.add_epi16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.add_epi32(left.Value, right.Value)
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.add_epi64(left.Value, right.Value)
                    };
            }

            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vaddq_u8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vaddq_u16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vaddq_u32(left.Value, right.Value)
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vaddq_u64(left.Value, right.Value)
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&left.Value + i,
                    sizeof(T)) + LaneBits.Read((byte*)&right.Value + i, sizeof(T))));
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Performs wrapping integer subtraction.</summary>
        /// <param name="left">First operand.</param>
        /// <param name="right">Second operand.</param>
        /// <returns>The lane results.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator -(Vector128<T> left, Vector128<T> right)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sub_epi8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sub_epi16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sub_epi32(left.Value, right.Value)
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.sub_epi64(left.Value, right.Value)
                    };
            }

            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vsubq_u8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vsubq_u16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vsubq_u32(left.Value, right.Value)
                    };
                if (sizeof(T) == 8)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vsubq_u64(left.Value, right.Value)
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&left.Value + i,
                    sizeof(T)) - LaneBits.Read((byte*)&right.Value + i, sizeof(T))));
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Multiplies integer lanes modulo the lane width.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Low product bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector128<T> operator *(Vector128<T> a, Vector128<T> b)
        {
            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = Arm.Neon.vmulq_u8(a.Value, b.Value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = Arm.Neon.vmulq_u32(a.Value, b.Value) };
            }
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 8)
                {
                    var low = X86.Sse2.mul_epu32(a.Value, b.Value);
                    var ab = X86.Sse2.mul_epu32(X86.Sse2.srli_epi64(a.Value, 32), b.Value);
                    var ba = X86.Sse2.mul_epu32(X86.Sse2.srli_epi64(b.Value, 32), a.Value);
                    var high = X86.Sse2.slli_epi64(X86.Sse2.add_epi64(ab, ba), 32);
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.add_epi64(low, high)
                    };
                }
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), unchecked(LaneBits.Read((byte*)&a.Value + i,
                    sizeof(T)) * LaneBits.Read((byte*)&b.Value + i, sizeof(T))));
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<byte> AsByte() => new Vector128<byte>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<short> AsInt16() => new Vector128<short>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<int> AsInt32() => new Vector128<int>
        {
            Value = Value
        };

        /// <summary>Reinterprets integer lanes as signed bytes.</summary>
        /// <returns>The same bits.</returns>
        internal Vector128<sbyte> AsSByte() => new Vector128<sbyte>
        {
            Value = Value
        };

        /// <summary>Views the same bits as single precision lanes.</summary>
        /// <returns>Unchanged storage.</returns>
        internal Vector128<float> AsSingle() => new Vector128<float>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<ushort> AsUInt16() => new Vector128<ushort>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<uint> AsUInt32() => new Vector128<uint>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<ulong> AsUInt64() => new Vector128<ulong>
        {
            Value = Value
        };

        /// <summary>Reads a lane from an already loaded complete vector.</summary>
        /// <param name="index">Lane index.</param>
        /// <returns>The lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T GetElement(int index)
        {
            v128 copy = Value;
            return KernelMemory.ReadUnaligned<T>((byte*)&copy + index * sizeof(T));
        }

        /// <summary>Gets a managed diagnostic hash.</summary>
        /// <returns>The first word's hash.</returns>
        public override int GetHashCode() => (int)Value.UInt0;

        /// <summary>Extracts the low eight bytes.</summary>
        /// <returns>The low half.</returns>
        internal Vector64<T> GetLower() => new Vector64<T>
        {
            Value = Value.ULong0
        };

        /// <summary>Extracts the high eight bytes.</summary>
        /// <returns>The high half.</returns>
        internal Vector64<T> GetUpper() => new Vector64<T>
        {
            Value = Value.ULong1
        };

        /// <summary>Stores a complete vector at a native address.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store(T* destination)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                X86.Sse2.storeu_si128(destination, Value);
                return;
            }

            if (Arm.Neon.IsNeonSupported)
            {
                Arm.Neon.vst1q_u8((byte*)destination, Value);
                return;
            }

            KernelMemory.WriteUnaligned(destination, Value);
        }

        /// <summary>Stores one complete lane at the first output byte.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref byte destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores one complete lane at an explicit byte offset without native-sized optional metadata.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Byte offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref byte destination, nuint offset) =>
            Vector128.StoreUnsafe(new Vector128<byte> { Value = Value }, ref destination, offset);

        /// <summary>Stores a complete vector at a typed reference.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete vector at an element offset.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Element offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination, nuint offset)
        {
            fixed (T* p = &destination)
                Store(p + offset);
        }

        /// <summary>Compares boxed values in managed diagnostic execution.</summary>
        /// <param name="other">Candidate.</param>
        /// <returns>Whether equal.</returns>
        public override bool Equals(object other) => other is Vector128<T> vector && this == vector;

        /// <summary>Extracts sign bits for the Core comparison-mask operation.</summary>
        /// <returns>The low lane sign bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint ExtractMostSignificantBits() => Vector128.ExtractMostSignificantBits(this);

        /// <summary>Extracts the first lane.</summary>
        /// <returns>The first lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T ToScalar() => GetElement(0);
    }

    /// <summary>Maps 128-bit Core operations to the available Burst primitives.</summary>
    internal static unsafe class Vector128
    {
        /// <summary>Clears the bits selected by the second input.</summary>
        /// <param name="left">Data.</param><param name="right">Mask.</param><returns>Unmasked bits.</returns>
        internal static Vector128<byte> AndNot(Vector128<byte> left, Vector128<byte> right) => left & ~right;

        #region Construction

        internal static bool IsHardwareAccelerated => X86.Sse2.IsSse2Supported || Arm.Neon.IsNeonSupported;

        /// <summary>Broadcasts a lane.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Lane.</param>
        /// <returns>The broadcast vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Create<T>(T value)
            where T : unmanaged
        {
            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = Arm.Neon.vdupq_n_u8(*(byte*)&value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = Arm.Neon.vdupq_n_u16(*(ushort*)&value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = Arm.Neon.vdupq_n_u32(*(uint*)&value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = Arm.Neon.vdupq_n_u64(KernelMemory.ReadUnaligned<ulong>(&value)) };
            }
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T> { Value = X86.Sse2.set1_epi8(*(sbyte*)&value) };
                if (sizeof(T) == 2)
                    return new Vector128<T> { Value = X86.Sse2.set1_epi16(*(short*)&value) };
                if (sizeof(T) == 4)
                    return new Vector128<T> { Value = X86.Sse2.set1_epi32(*(int*)&value) };
                if (sizeof(T) == 8)
                    return new Vector128<T> { Value = X86.Sse2.set1_epi64x(KernelMemory.ReadUnaligned<long>(&value)) };
            }
            v128 result = default;
            for (int i = 0; i < 16 / sizeof(T); i++)
                KernelMemory.WriteUnaligned((byte*)&result + i * sizeof(T), value);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <param name="a4">Lane 4.</param>
        /// <param name="a5">Lane 5.</param>
        /// <param name="a6">Lane 6.</param>
        /// <param name="a7">Lane 7.</param>
        /// <param name="a8">Lane 8.</param>
        /// <param name="a9">Lane 9.</param>
        /// <param name="a10">Lane 10.</param>
        /// <param name="a11">Lane 11.</param>
        /// <param name="a12">Lane 12.</param>
        /// <param name="a13">Lane 13.</param>
        /// <param name="a14">Lane 14.</param>
        /// <param name="a15">Lane 15.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Create(
            byte a0, byte a1, byte a2, byte a3, byte a4, byte a5, byte a6, byte a7,
            byte a8, byte a9, byte a10, byte a11, byte a12, byte a13, byte a14, byte a15)
        {
            v128 result = default;
            ((byte*)&result)[0] = a0;
            ((byte*)&result)[1] = a1;
            ((byte*)&result)[2] = a2;
            ((byte*)&result)[3] = a3;
            ((byte*)&result)[4] = a4;
            ((byte*)&result)[5] = a5;
            ((byte*)&result)[6] = a6;
            ((byte*)&result)[7] = a7;
            ((byte*)&result)[8] = a8;
            ((byte*)&result)[9] = a9;
            ((byte*)&result)[10] = a10;
            ((byte*)&result)[11] = a11;
            ((byte*)&result)[12] = a12;
            ((byte*)&result)[13] = a13;
            ((byte*)&result)[14] = a14;
            ((byte*)&result)[15] = a15;
            return new Vector128<byte>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <param name="a4">Lane 4.</param>
        /// <param name="a5">Lane 5.</param>
        /// <param name="a6">Lane 6.</param>
        /// <param name="a7">Lane 7.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> Create(ushort a0, ushort a1, ushort a2, ushort a3, ushort a4, ushort a5, ushort a6, ushort a7)
        {
            v128 result = default;
            ((ushort*)&result)[0] = a0;
            ((ushort*)&result)[1] = a1;
            ((ushort*)&result)[2] = a2;
            ((ushort*)&result)[3] = a3;
            ((ushort*)&result)[4] = a4;
            ((ushort*)&result)[5] = a5;
            ((ushort*)&result)[6] = a6;
            ((ushort*)&result)[7] = a7;
            return new Vector128<ushort>
            {
                Value = result
            };
        }

        /// <summary>Creates four signed integer lanes in memory order.</summary>
        /// <param name="a0">First.</param><param name="a1">Second.</param>
        /// <param name="a2">Third.</param><param name="a3">Fourth.</param>
        /// <returns>The four lanes.</returns>
        internal static Vector128<int> Create(int a0, int a1, int a2, int a3) =>
            Create((uint)a0, (uint)a1, (uint)a2, (uint)a3).AsInt32();

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Create(uint a0, uint a1, uint a2, uint a3)
        {
            v128 result = default;
            ((uint*)&result)[0] = a0;
            ((uint*)&result)[1] = a1;
            ((uint*)&result)[2] = a2;
            ((uint*)&result)[3] = a3;
            return new Vector128<uint>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ulong> Create(ulong a0, ulong a1)
        {
            var result = new v128(a0, a1);
            return new Vector128<ulong>
            {
                Value = result
            };
        }

        /// <summary>Loads the complete sixteen-byte Core mask.</summary>
        /// <param name="source">Complete input.</param>
        /// <returns>The mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Create(ReadOnlySpan<byte> source)
        {
            fixed (byte* p = source)
                return Load(p);
        }

        /// <summary>Joins two eight-byte primitives.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="low">Low half.</param>
        /// <param name="high">High half.</param>
        /// <returns>The joined vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Create<T>(Vector64<T> low, Vector64<T> high)
            where T : unmanaged => new Vector128<T>
        {
            Value = new v128(low.Value, high.Value)
        };

        /// <summary>Places a scalar in the low bytes without reading beyond its storage.</summary>
        /// <typeparam name="T">Scalar type.</typeparam>
        /// <param name="value">Scalar.</param>
        /// <returns>The vector with defined low lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> CreateScalarUnsafe<T>(T value)
            where T : unmanaged
        {
            v128 result = default;
            KernelMemory.WriteUnaligned(&result, value);
            return new Vector128<T>
            {
                Value = result
            };
        }

        #endregion

        #region Loads and stores

        /// <summary>Stores a complete vector at an offset measured in elements.</summary>
        /// <typeparam name="T">Lane type.</typeparam><param name="value">Input register.</param>
        /// <param name="destination">Output base.</param><param name="offset">Element offset.</param>
        internal static void StoreUnsafe<T>(Vector128<T> value, ref T destination, nuint offset)
            where T : unmanaged => value.StoreUnsafe(ref destination, offset);

        /// <summary>Loads a complete unaligned 128-bit vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ReadUnaligned<T>(void* source)
            where T : unmanaged => Vector128.Load((T*)source);

        /// <summary>Loads a complete unaligned 128-bit vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ReadUnaligned<T>(ref byte source)
            where T : unmanaged
        {
            fixed (byte* p = &source)
                return ReadUnaligned<T>(p);
        }

        /// <summary>Loads a complete typed lane.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Load<T>(T* source)
            where T : unmanaged
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<T>
                {
                    Value = X86.Sse2.loadu_si128(source)
                };
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<T>
                {
                    Value = Arm.Neon.vld1q_u8((byte*)source)
                };
            return new Vector128<T>
            {
                Value = KernelMemory.ReadUnaligned<v128>(source)
            };
        }

        /// <summary>Loads a complete unaligned lane from the first input byte.</summary>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> LoadUnsafe(ref byte source) => LoadUnsafe(ref source, 0);

        /// <summary>Loads one complete unaligned lane.</summary>
        /// <param name="source">Input.</param>
        /// <param name="offset">Byte offset.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> LoadUnsafe(ref byte source, nuint offset)
        {
            fixed (byte* p = &source)
            {
                if (X86.Sse2.IsSse2Supported)
                    return new Vector128<byte>
                    {
                        Value = X86.Sse2.loadu_si128(p + offset)
                    };
                if (Arm.Neon.IsNeonSupported)
                    return new Vector128<byte>
                    {
                        Value = Arm.Neon.vld1q_u8(p + offset)
                    };
            }

            return new Vector128<byte>
            {
                Value = KernelMemory.ReadUnaligned<v128>(ref KernelMemory.Add(ref source, offset))
            };
        }

        /// <summary>Loads a complete typed lane.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> LoadUnsafe<T>(ref T source)
            where T : unmanaged => LoadUnsafe(ref source, 0);

        /// <summary>Loads a complete typed lane at an element offset.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> LoadUnsafe<T>(ref T source, nuint offset)
            where T : unmanaged
        {
            fixed (T* p = &source)
                return Load(p + offset);
        }

        /// <summary>Stores a complete unaligned lane at the first output byte.</summary>
        /// <param name="value">Vector.</param>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreUnsafe(Vector128<byte> value, ref byte destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores one complete unaligned lane.</summary>
        /// <param name="value">Vector.</param>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Byte offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreUnsafe(Vector128<byte> value, ref byte destination, nuint offset)
        {
            fixed (byte* p = &destination)
            {
                if (X86.Sse2.IsSse2Supported)
                {
                    X86.Sse2.storeu_si128(p + offset, value.Value);
                    return;
                }

                if (Arm.Neon.IsNeonSupported)
                {
                    Arm.Neon.vst1q_u8(p + offset, value.Value);
                    return;
                }
            }

            KernelMemory.WriteUnaligned(ref KernelMemory.Add(ref destination, offset), value.Value);
        }

        /// <summary>Stores two complete words.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        internal static void StoreUnsafe(Vector128<ulong> value, ref ulong destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores two complete words.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        /// <param name="offset">Word offset.</param>
        internal static void StoreUnsafe(Vector128<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        /// <summary>Stores all packed 32-bit lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">First writable lane.</param>
        internal static void StoreUnsafe(Vector128<uint> value, ref uint destination) => value.StoreUnsafe(ref destination);

        #endregion

        #region Selection and comparisons

        /// <summary>Selects bits using a lane mask.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="mask">Mask.</param>
        /// <param name="left">Set bits.</param>
        /// <param name="right">Clear bits.</param>
        /// <returns>The selected vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ConditionalSelect<T>(Vector128<T> mask, Vector128<T> left, Vector128<T> right)
            where T : unmanaged => right ^ (mask & (left ^ right));

        /// <summary>Maps one lane byte comparison.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The byte equality mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Equals(Vector128<byte> left, Vector128<byte> right)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<byte>
                {
                    Value = X86.Sse2.cmpeq_epi8(left.Value, right.Value)
                };
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<byte>
                {
                    Value = Arm.Neon.vceqq_u8(left.Value, right.Value)
                };
            v128 a = left.Value, b = right.Value, result = default;
            for (int index = 0; index < 16; index++)
                ((byte*)&result)[index] = ((byte*)&a)[index] == ((byte*)&b)[index] ? (byte)255 : (byte)0;
            return new Vector128<byte>
            {
                Value = result
            };
        }

        /// <summary>Compares integer lanes for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> Equals<T>(Vector128<T> left, Vector128<T> right)
            where T : unmanaged
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpeq_epi8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpeq_epi16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpeq_epi32(left.Value, right.Value)
                    };
            }

            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vceqq_u8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vceqq_u16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vceqq_u32(left.Value, right.Value)
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&left.Value + i, sizeof(T)) == LaneBits.Read((byte*)&right.Value + i, sizeof(T))
                        ? ulong.MaxValue
                        : 0);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Tests every lane for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether all lanes match.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool EqualsAll<T>(Vector128<T> left, Vector128<T> right)
            where T : unmanaged
        {
            if (X86.Sse2.IsSse2Supported)
                return X86.Sse2.movemask_epi8(X86.Sse2.cmpeq_epi8(left.Value, right.Value)) == 0xFFFF;
            v128 a = left.Value, b = right.Value;
            return a.ULong0 == b.ULong0 &&
                a.ULong1 == b.ULong1;
        }

        /// <summary>Compares lanes for equality.</summary>
        /// <param name="left">First operand.</param>
        /// <param name="right">Second operand.</param>
        /// <returns>Whether any lane is equal.</returns>
        internal static bool EqualsAny(Vector128<uint> left, Vector128<uint> right) => Equals(left, right) != Vector128<uint>.Zero;

        /// <summary>Extracts integer lane sign bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Input.</param>
        /// <returns>The sign bit mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint ExtractMostSignificantBits<T>(Vector128<T> value)
            where T : unmanaged
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                    return (uint)X86.Sse2.movemask_epi8(value.Value);
                if (sizeof(T) == 2)
                {
                    uint bits = (uint)X86.Sse2.movemask_epi8(X86.Sse2.packs_epi16(value.Value, value.Value));
                    return bits & 255u;
                }
            }

            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 2)
                {
                    ulong signs = Arm.Neon.vshrn_n_u16(value.Value, 8).ULong0;
                    return (uint)(((signs & 0x8080808080808080UL) * 0x0002040810204081UL) >> 56);
                }
            }

            v128 copy = value.Value;
            uint mask = 0;
            for (int i = 0; i < 16 / sizeof(T); i++)
                mask |= (uint)(((byte*)&copy)[(i + 1) * sizeof(T) - 1] >> 7) << i;
            return mask;
        }

        /// <summary>Compares unsigned lanes.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="a">Left vector.</param>
        /// <param name="b">Right vector.</param>
        /// <returns>The greater-than mask.</returns>
        internal static Vector128<T> GreaterThan<T>(Vector128<T> a, Vector128<T> b)
            where T : unmanaged => LessThan(b, a);

        /// <summary>Tests whether any unsigned lane is greater.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether a lane is greater.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool GreaterThanAny<T>(Vector128<T> left, Vector128<T> right)
            where T : unmanaged
        {
            var mask = LessThan(right, left);
            if (X86.Sse2.IsSse2Supported)
                return X86.Sse2.movemask_epi8(mask.Value) != 0;
            return !EqualsAll(mask, Vector128<T>.Zero);
        }

        /// <summary>Compares unsigned bytes.</summary>
        /// <param name="a">Left vector.</param>
        /// <param name="b">Right vector.</param>
        /// <returns>The greater-than-or-equal mask.</returns>
        internal static Vector128<byte> GreaterThanOrEqual(Vector128<byte> a, Vector128<byte> b) => ~LessThan(a, b);

        /// <summary>Compares unsigned lanes.</summary>
        /// <param name="left">First operand.</param>
        /// <param name="right">Second operand.</param>
        /// <returns>Whether no first operand is smaller.</returns>
        internal static bool GreaterThanOrEqualAll(Vector128<uint> left, Vector128<uint> right) =>
            LessThan(left, right) == Vector128<uint>.Zero;

        /// <summary>Compares signed byte lanes, including saturated non-ASCII input.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>The comparison mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<sbyte> LessThan(Vector128<sbyte> a, Vector128<sbyte> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<sbyte>
                {
                    Value = Arm.Neon.vcltq_s8(a.Value, b.Value)
                };
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<sbyte>
                {
                    Value = X86.Sse2.cmpgt_epi8(b.Value, a.Value)
                };
            var sign = Create((byte)128);
            return LessThan(a.AsByte() ^ sign, b.AsByte() ^ sign).AsSByte();
        }

        /// <summary>Compares unsigned integer lanes.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> LessThan<T>(Vector128<T> left, Vector128<T> right)
            where T : unmanaged
        {
            if (X86.Sse2.IsSse2Supported)
            {
                if (sizeof(T) == 1)
                {
                    var sign = Create((byte)128);
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpgt_epi8(X86.Sse2.xor_si128(right.Value,
                            sign.Value), X86.Sse2.xor_si128(left.Value, sign.Value))
                    };
                }

                if (sizeof(T) == 2)
                {
                    var sign = Create((ushort)0x8000);
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpgt_epi16(X86.Sse2.xor_si128(right.Value,
                            sign.Value), X86.Sse2.xor_si128(left.Value, sign.Value))
                    };
                }

                if (sizeof(T) == 4)
                {
                    var sign = Create(0x80000000u);
                    return new Vector128<T>
                    {
                        Value = X86.Sse2.cmpgt_epi32(X86.Sse2.xor_si128(right.Value,
                            sign.Value), X86.Sse2.xor_si128(left.Value, sign.Value))
                    };
                }
            }

            if (Arm.Neon.IsNeonSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vcltq_u8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vcltq_u16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector128<T>
                    {
                        Value = Arm.Neon.vcltq_u32(left.Value, right.Value)
                    };
            }

            v128 result = default;
            for (int i = 0; i < 16; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&left.Value + i, sizeof(T)) < LaneBits.Read((byte*)&right.Value + i, sizeof(T))
                        ? ulong.MaxValue
                        : 0);
            return new Vector128<T>
            {
                Value = result
            };
        }

        /// <summary>Compares unsigned lanes.</summary>
        /// <param name="left">First operand.</param>
        /// <param name="right">Second operand.</param>
        /// <returns>Whether every first operand is smaller.</returns>
        internal static bool LessThanAll(Vector128<uint> left, Vector128<uint> right) => LessThan(left, right) == Create(uint.MaxValue);

        /// <summary>Computes signed byte minima.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>The smaller lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<sbyte> Min(Vector128<sbyte> a, Vector128<sbyte> b)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<sbyte>
                {
                    Value = Arm.Neon.vminq_s8(a.Value, b.Value)
                };
            return ConditionalSelect(LessThan(a, b), a, b);
        }

        #endregion

        #region Conversion and shuffling

        /// <summary>Reinterprets a complete register without accessing caller storage.</summary>
        /// <typeparam name="TFrom">Input lane type.</typeparam><typeparam name="TTo">Result lane type.</typeparam>
        /// <param name="value">Input register.</param><returns>The same bits with new lane boundaries.</returns>
        internal static Vector128<TTo> As<TFrom, TTo>(this Vector128<TFrom> value)
            where TFrom : unmanaged where TTo : unmanaged =>
            new Vector128<TTo> { Value = value.Value };

        /// <summary>Narrows unsigned words with the Core primitive's truncating semantics.</summary>
        /// <param name="low">Low words.</param>
        /// <param name="high">High words.</param>
        /// <returns>The bytes in logical lane order.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> Narrow(Vector128<ushort> low, Vector128<ushort> high)
        {
            if (X86.Sse2.IsSse2Supported)
            {
                var mask = Create((ushort)255);
                var packed = Sse2.PackUnsignedSaturate((low & mask).AsInt16(), (high & mask).AsInt16());
                return packed;
            }

            if (Arm.Neon.IsNeonSupported)
                return new Vector128<byte>
                {
                    Value = Arm.Neon.vcombine_u8(Arm.Neon.vmovn_u16(low.Value), Arm.Neon.vmovn_u16(high.Value))
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
            {
                ((byte*)&result)[i] = (byte)low.GetElement(i);
                ((byte*)&result)[i + 8] = (byte)high.GetElement(i);
            }

            return new Vector128<byte>
            {
                Value = result
            };
        }

        /// <summary>Truncates unsigned words to their low halves.</summary>
        /// <param name="low">First group.</param>
        /// <param name="high">Second group.</param>
        /// <returns>The packed lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> Narrow(Vector128<uint> low, Vector128<uint> high)
        {
            // Burst needs a separate feature branch to recognize Neon in unoptimized Editor IL.
            if (Arm.Neon.IsNeonSupported)
            {
                if (KernelMemory.Is64Bit)
                    return new Vector128<ushort>
                    {
                        Value = Arm.Neon.vuzp1q_u16(low.Value, high.Value)
                    };
            }
            if (X86.Sse2.IsSse2Supported)
            {
                var a = X86.Sse2.srai_epi32(X86.Sse2.slli_epi32(low.Value, 16), 16);
                var b = X86.Sse2.srai_epi32(X86.Sse2.slli_epi32(high.Value, 16), 16);
                return new Vector128<ushort>
                {
                    Value = X86.Sse2.packs_epi32(a, b)
                };
            }

            return Create((ushort)low.Value.UInt0, (ushort)low.Value.UInt1, (ushort)low.Value.UInt2,
                (ushort)low.Value.UInt3, (ushort)high.Value.UInt0, (ushort)high.Value.UInt1, (ushort)high.Value.UInt2, (ushort)high.Value.UInt3);
        }

        /// <summary>Truncates unsigned double words to their low halves.</summary>
        /// <param name="low">First group.</param>
        /// <param name="high">Second group.</param>
        /// <returns>The packed lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Narrow(Vector128<ulong> low, Vector128<ulong> high)
        {
            if (Arm.Neon.IsNeonSupported)
            {
                if (KernelMemory.Is64Bit)
                    return new Vector128<uint>
                    {
                        Value = Arm.Neon.vuzp1q_u32(low.Value, high.Value)
                    };
            }
            return Create(low.Value.UInt0, low.Value.UInt2, high.Value.UInt0, high.Value.UInt2);
        }

        /// <summary>Shifts integer lanes logically.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">Input.</param>
        /// <param name="count">Bit count.</param>
        /// <returns>The shifted lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<T> ShiftRightLogical<T>(Vector128<T> a, byte count)
            where T : unmanaged => a >> count;

        /// <summary>Permutes words with zero for out-of-bounds selectors.</summary>
        /// <param name="source">Input.</param>
        /// <param name="indices">Word selectors.</param>
        /// <returns>The selected words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<uint> Shuffle(Vector128<uint> source, Vector128<uint> indices)
        {
            if (indices == Create(2u, 3, 0, 1))
            {
                if (Arm.Neon.IsNeonSupported)
                    return new Vector128<uint>
                    {
                        Value = Arm.Neon.vextq_u32(source.Value, source.Value, 2)
                    };
                return Sse2.Shuffle(source, 0x4e);
            }

            if (X86.Sse2.IsSse2Supported)
            {
                if (indices == Create(1u, 0, 3, 0))
                    return new Vector128<uint>
                    {
                        Value = X86.Sse2.shuffle_epi32(source.Value, 0x31)
                    };
            }
            v128 result = default;
            for (int i = 0; i < 4; i++)
            {
                uint index = indices.GetElement(i);
                if (index < 4)
                    ((uint*)&result)[i] = source.GetElement((int)index);
            }

            return new Vector128<uint>
            {
                Value = result
            };
        }

        /// <summary>Widens each logical half in order.</summary>
        /// <param name="source">Bytes.</param>
        /// <returns>The low and high word vectors.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static (Vector128<ushort>, Vector128<ushort>) Widen(Vector128<byte> source) => (WidenLower(source), WidenUpper(source));

        /// <summary>Sign extends the lower byte lanes.</summary>
        /// <param name="value">Input masks.</param>
        /// <returns>Eight signed words.</returns>
        internal static Vector128<short> WidenLower(Vector128<sbyte> value) => WidenSigned(value.GetLower());

        /// <summary>Widens one half of a byte vector.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The widened words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> WidenLower(Vector128<byte> value)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<ushort>
                {
                    Value = X86.Sse2.unpacklo_epi8(value.Value, default)
                };
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<ushort>
                {
                    Value = Arm.Neon.vmovl_u8(Arm.Neon.vget_low_u8(value.Value))
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
                ((ushort*)&result)[i] = value.GetElement(i);
            return new Vector128<ushort>
            {
                Value = result
            };
        }

        /// <summary>Widens signed byte lanes.</summary>
        /// <param name="value">Eight bytes.</param>
        /// <returns>Eight signed words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> WidenSigned(Vector64<sbyte> value)
        {
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<short>
                {
                    Value = Arm.Neon.vmovl_s8(new v64(value.Value))
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
                ((short*)&result)[i] = (sbyte)(value.Value >> (8 * i));
            return new Vector128<short>
            {
                Value = result
            };
        }

        /// <summary>Sign extends the upper byte lanes.</summary>
        /// <param name="value">Input masks.</param>
        /// <returns>Eight signed words.</returns>
        internal static Vector128<short> WidenUpper(Vector128<sbyte> value) => WidenSigned(value.GetUpper());

        /// <summary>Widens one half of a byte vector.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The widened words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<ushort> WidenUpper(Vector128<byte> value)
        {
            if (X86.Sse2.IsSse2Supported)
                return new Vector128<ushort>
                {
                    Value = X86.Sse2.unpackhi_epi8(value.Value, default)
                };
            if (Arm.Neon.IsNeonSupported)
                return new Vector128<ushort>
                {
                    Value = Arm.Neon.vmovl_u8(Arm.Neon.vget_high_u8(value.Value))
                };
            v128 result = default;
            for (int i = 0; i < 8; i++)
                ((ushort*)&result)[i] = value.GetElement(i + 8);
            return new Vector128<ushort>
            {
                Value = result
            };
        }

        #endregion

        /// <summary>Loads the first complete register from bounded stack storage.</summary>
        /// <typeparam name="T">Element type.</typeparam><param name="values">At least one register of elements.</param>
        /// <returns>The first register.</returns>
        internal static Vector128<T> Create<T>(System.ReadOnlySpan<T> values) where T : unmanaged =>
            LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(values));
    }

    #region Half registers for narrowing and widening

    /// <summary>Holds a half register used by 128-bit narrowing and widening instructions.</summary>
    /// <typeparam name="T">Lane type.</typeparam>
    internal unsafe struct Vector64<T> where T : unmanaged
    {
        internal ulong Value;

        /// <summary>Reinterprets the stored bits as bytes.</summary>
        /// <returns>The same eight bytes.</returns>
        internal Vector64<byte> AsByte() => new Vector64<byte>
        {
            Value = Value
        };

        /// <summary>Views the low half as signed bytes.</summary>
        /// <returns>The same bits.</returns>
        internal Vector64<sbyte> AsSByte() => new Vector64<sbyte>
        {
            Value = Value
        };

        /// <summary>Views all eight bytes as one mask.</summary>
        /// <returns>The original bits.</returns>
        internal Vector64<ulong> AsUInt64() => new Vector64<ulong>
        {
            Value = Value
        };

        /// <summary>Stores a complete eight-byte group.</summary>
        /// <param name="destination">Output base.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete eight-byte group.</summary>
        /// <param name="destination">Output base.</param>
        /// <param name="offset">Offset in elements.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination, nuint offset) =>
            KernelMemory.WriteUnaligned(ref KernelMemory.As<T, byte>(ref KernelMemory.Add(ref destination, offset)), Value);

        /// <summary>Returns the low lane.</summary>
        /// <returns>The first lane value.</returns>
        internal T ToScalar()
        {
            ulong bits = Value;
            return KernelMemory.ReadUnaligned<T>(&bits);
        }
    }

    /// <summary>Creates and loads half registers for 128-bit operations.</summary>
    internal static unsafe class Vector64
    {
        /// <summary>Creates one complete 64-bit lane.</summary>
        /// <param name="value">Bits.</param>
        /// <returns>One lane.</returns>
        internal static Vector64<ulong> Create(ulong value) => new Vector64<ulong>
        {
            Value = value
        };

        /// <summary>Loads eight bytes.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector64<T> LoadUnsafe<T>(ref T source)
            where T : unmanaged => LoadUnsafe(ref source, 0);

        /// <summary>Loads eight bytes at an element offset.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The loaded bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector64<T> LoadUnsafe<T>(ref T source, nuint offset)
            where T : unmanaged
        {
            fixed (T* p = &source)
                return new Vector64<T>
                {
                    Value = KernelMemory.ReadUnaligned<ulong>(p + offset)
                };
        }
    }

    #endregion
}
#endif
